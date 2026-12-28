using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Microsoft.Win32;
using TouchMeNot.Models;

namespace TouchMeNot.Services;

public sealed record LockPromptRequest(
    LockedAppEntry App,
    IntPtr TargetHwnd,
    bool WasMaximized);

public sealed class AppLockMonitorService : IDisposable
{
    private readonly ConfigService _configService;
    private readonly Dispatcher _dispatcher;

    private readonly ConcurrentDictionary<string, DateTime> _unlockedApps = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _lastFocusedUtc = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _cancelCooldownUntil = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastGlobalUnlockUtc = DateTime.MinValue;

    private readonly NativeMethods.WinEventDelegate _winEventCallback;
    private IntPtr _foregroundHook = IntPtr.Zero;
    private IntPtr _minimizeEndHook = IntPtr.Zero;
    private IntPtr _showHook = IntPtr.Zero;

    private DispatcherTimer? _pollTimer;
    private bool _disposed;
    private bool _isPromptActive;
    private string? _activePromptAppId;

    public event Action<LockPromptRequest>? LockRequested;
    public event Action? StateChanged;

    public AppLockMonitorService(ConfigService configService, Dispatcher dispatcher)
    {
        _configService = configService;
        _dispatcher = dispatcher;
        _winEventCallback = OnWinEvent;
    }

    public void Start()
    {
        _dispatcher.Invoke(() =>
        {
            if (_foregroundHook == IntPtr.Zero)
            {
                _foregroundHook = NativeMethods.SetWinEventHook(
                    NativeMethods.EVENT_SYSTEM_FOREGROUND,
                    NativeMethods.EVENT_SYSTEM_FOREGROUND,
                    IntPtr.Zero,
                    _winEventCallback,
                    0,
                    0,
                    NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
            }

            if (_minimizeEndHook == IntPtr.Zero)
            {
                _minimizeEndHook = NativeMethods.SetWinEventHook(
                    NativeMethods.EVENT_SYSTEM_MINIMIZEEND,
                    NativeMethods.EVENT_SYSTEM_MINIMIZEEND,
                    IntPtr.Zero,
                    _winEventCallback,
                    0,
                    0,
                    NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
            }

            if (_showHook == IntPtr.Zero)
            {
                _showHook = NativeMethods.SetWinEventHook(
                    NativeMethods.EVENT_OBJECT_SHOW,
                    NativeMethods.EVENT_OBJECT_SHOW,
                    IntPtr.Zero,
                    _winEventCallback,
                    0,
                    0,
                    NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
            }

            _pollTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Background, OnPollTick, _dispatcher);
            _pollTimer.Start();
        });

        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    public bool IsAppUnlocked(string appId) => _unlockedApps.ContainsKey(appId);

    public IReadOnlyCollection<string> GetUnlockedAppIds() => _unlockedApps.Keys.ToList();

    public void SetPromptState(bool active, string? appId = null)
    {
        _isPromptActive = active;
        _activePromptAppId = active ? appId : null;
    }

    public void MarkUnlocked(string appId)
    {
        var now = DateTime.UtcNow;
        var config = _configService.GetSnapshot();

        if (config.UnlockAllTogether)
        {
            _lastGlobalUnlockUtc = now;
            foreach (var entry in config.LockedApps)
            {
                if (!entry.Enabled)
                {
                    continue;
                }

                _unlockedApps[entry.Id] = now;
                _lastFocusedUtc[entry.Id] = now;
                _cancelCooldownUntil.TryRemove(entry.Id, out _);
            }
        }
        else
        {
            _unlockedApps[appId] = now;
            _lastFocusedUtc[appId] = now;
            _cancelCooldownUntil.TryRemove(appId, out _);
        }

        StateChanged?.Invoke();
    }

    public void MarkPromptCanceled(string appId)
    {
        _cancelCooldownUntil[appId] = DateTime.UtcNow.AddMilliseconds(450);
    }

    public void RelockApp(string appId)
    {
        var removed = _unlockedApps.TryRemove(appId, out _);
        _lastFocusedUtc.TryRemove(appId, out _);
        if (removed)
        {
            StateChanged?.Invoke();
        }
    }

    public void RelockAll()
    {
        var hadAny = !_unlockedApps.IsEmpty;
        _unlockedApps.Clear();
        _lastFocusedUtc.Clear();
        if (hadAny)
        {
            StateChanged?.Invoke();
        }
    }

    public void CheckForegroundNow()
    {
        var fg = NativeMethods.GetForegroundWindow();
        if (fg != IntPtr.Zero)
        {
            EvaluateWindow(fg, onlyIfForeground: true);
        }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (hwnd == IntPtr.Zero || idObject != 0 || idChild != 0)
        {
            return;
        }

        if (eventType == NativeMethods.EVENT_OBJECT_SHOW)
        {
            var fg = NativeMethods.GetForegroundWindow();
            if (fg != hwnd && NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT) != fg)
            {
                return;
            }
        }

        EvaluateWindow(hwnd, onlyIfForeground: false);
    }

    private void OnPollTick(object? sender, EventArgs e)
    {
        var config = _configService.GetSnapshot();
        if (!config.ProtectionEnabled || !_configService.HasPassword)
        {
            return;
        }

        var fg = NativeMethods.GetForegroundWindow();
        string? fgAppId = null;

        if (fg != IntPtr.Zero && NativeMethods.IsWindowVisible(fg) && !NativeMethods.IsIconic(fg))
        {
            var matched = MatchWindowToLockedApp(fg, config);
            if (matched is not null)
            {
                fgAppId = matched.Id;
                if (_unlockedApps.ContainsKey(matched.Id))
                {
                    _lastFocusedUtc[matched.Id] = DateTime.UtcNow;
                }
                else
                {
                    EvaluateWindow(fg, onlyIfForeground: true);
                }
            }
        }

        EnforceRelockPolicies(config, fg, fgAppId);
    }

    private void EvaluateWindow(IntPtr hwnd, bool onlyIfForeground)
    {
        var config = _configService.GetSnapshot();
        if (!config.ProtectionEnabled || !_configService.HasPassword)
        {
            return;
        }

        var rootHwnd = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        if (rootHwnd != IntPtr.Zero)
        {
            hwnd = rootHwnd;
        }

        if (!NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
        {
            return;
        }

        if (onlyIfForeground && NativeMethods.GetForegroundWindow() != hwnd)
        {
            return;
        }

        var matched = MatchWindowToLockedApp(hwnd, config);
        if (matched is null)
        {
            return;
        }

        if (_unlockedApps.ContainsKey(matched.Id))
        {
            _lastFocusedUtc[matched.Id] = DateTime.UtcNow;
            return;
        }

        if (_cancelCooldownUntil.TryGetValue(matched.Id, out var cooldownUntil)
            && DateTime.UtcNow < cooldownUntil)
        {
            return;
        }

        var wasMaximized = NativeMethods.IsZoomed(hwnd);

        // Immediately hide/minimize the protected window so private contents are not exposed.
        NativeMethods.ShowWindowAsync(hwnd, NativeMethods.SW_MINIMIZE);

        if (_isPromptActive && string.Equals(_activePromptAppId, matched.Id, StringComparison.OrdinalIgnoreCase))
        {
            // Prompt is already showing for this exact app; keep it minimized and refocus prompt.
            LockRequested?.Invoke(new LockPromptRequest(matched, hwnd, wasMaximized));
            return;
        }

        _isPromptActive = true;
        _activePromptAppId = matched.Id;
        LockRequested?.Invoke(new LockPromptRequest(matched, hwnd, wasMaximized));
    }

    private static LockedAppEntry? MatchWindowToLockedApp(IntPtr hwnd, AppConfig config)
    {
        var enabledApps = config.LockedApps.Where(a => a.Enabled).ToList();
        if (enabledApps.Count == 0)
        {
            return null;
        }

        var pid = NativeMethods.ResolveRealProcessId(hwnd);
        if (pid == 0 || pid == (uint)Environment.ProcessId)
        {
            return null;
        }

        var exePath = NativeMethods.GetProcessExecutablePath(pid);
        string? processName = null;
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            processName = Path.GetFileNameWithoutExtension(exePath);
        }
        else
        {
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                processName = proc.ProcessName;
            }
            catch
            {
                return null;
            }
        }

        if (AppDiscoveryService.IsProtectedSystemProcess(processName, exePath))
        {
            return null;
        }

        var normalizedExe = AppDiscoveryService.NormalizePath(exePath);

        // 1. Exact executable path match
        if (!string.IsNullOrEmpty(normalizedExe))
        {
            foreach (var app in enabledApps)
            {
                if (!string.IsNullOrEmpty(app.ExecutablePath)
                    && string.Equals(AppDiscoveryService.NormalizePath(app.ExecutablePath), normalizedExe, StringComparison.OrdinalIgnoreCase))
                {
                    return app;
                }
            }
        }

        // 2. Process name match (handles versioned install folders like WeChat/Discord/QQ updates)
        if (!string.IsNullOrWhiteSpace(processName))
        {
            foreach (var app in enabledApps)
            {
                if (!string.IsNullOrWhiteSpace(app.ProcessName)
                    && string.Equals(app.ProcessName, processName, StringComparison.OrdinalIgnoreCase))
                {
                    return app;
                }
            }
        }

        return null;
    }

    private void EnforceRelockPolicies(AppConfig config, IntPtr currentForegroundHwnd, string? currentFgAppId)
    {
        if (_unlockedApps.IsEmpty)
        {
            return;
        }

        // Do not trigger leave-relock while Windows Hello or TouchMeNot itself holds foreground.
        if (IsForegroundSelfOrCredentialUi(currentForegroundHwnd))
        {
            return;
        }

        var policy = config.RelockPolicy;
        var now = DateTime.UtcNow;
        var changed = false;

        if (string.Equals(policy, "on_close", StringComparison.OrdinalIgnoreCase))
        {
            HashSet<string> runningProcessNames;
            try
            {
                runningProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        runningProcessNames.Add(p.ProcessName);
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }
            }
            catch
            {
                return;
            }

            if (config.UnlockAllTogether)
            {
                // Keep shared unlock session alive as long as any enabled protected app is still running
                // (or during a brief 2s grace window right after unlocking).
                if (now - _lastGlobalUnlockUtc < TimeSpan.FromSeconds(2))
                {
                    return;
                }

                var anyRunning = false;
                foreach (var unlockedId in _unlockedApps.Keys.ToList())
                {
                    var entry = config.LockedApps.FirstOrDefault(a => a.Id == unlockedId);
                    if (entry is null || !entry.Enabled)
                    {
                        _unlockedApps.TryRemove(unlockedId, out _);
                        _lastFocusedUtc.TryRemove(unlockedId, out _);
                        changed = true;
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(entry.ProcessName) && runningProcessNames.Contains(entry.ProcessName))
                    {
                        anyRunning = true;
                    }
                }

                if (!anyRunning && !_unlockedApps.IsEmpty)
                {
                    _unlockedApps.Clear();
                    _lastFocusedUtc.Clear();
                    changed = true;
                }
            }
            else
            {
                foreach (var unlockedId in _unlockedApps.Keys.ToList())
                {
                    var entry = config.LockedApps.FirstOrDefault(a => a.Id == unlockedId);
                    if (entry is null || !entry.Enabled)
                    {
                        _unlockedApps.TryRemove(unlockedId, out _);
                        _lastFocusedUtc.TryRemove(unlockedId, out _);
                        changed = true;
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(entry.ProcessName) && !runningProcessNames.Contains(entry.ProcessName))
                    {
                        _unlockedApps.TryRemove(unlockedId, out _);
                        _lastFocusedUtc.TryRemove(unlockedId, out _);
                        changed = true;
                    }
                }
            }
        }
        else
        {
            var timeout = policy switch
            {
                "immediate" => TimeSpan.FromMilliseconds(900),
                "1m" => TimeSpan.FromMinutes(1),
                "5m" => TimeSpan.FromMinutes(5),
                "15m" => TimeSpan.FromMinutes(15),
                _ => TimeSpan.FromMinutes(5)
            };

            if (config.UnlockAllTogether && !string.IsNullOrEmpty(currentFgAppId) && _unlockedApps.ContainsKey(currentFgAppId))
            {
                foreach (var unlockedId in _unlockedApps.Keys)
                {
                    _lastFocusedUtc[unlockedId] = now;
                }
            }

            foreach (var unlockedId in _unlockedApps.Keys.ToList())
            {
                if (string.Equals(unlockedId, currentFgAppId, StringComparison.OrdinalIgnoreCase))
                {
                    _lastFocusedUtc[unlockedId] = now;
                    continue;
                }

                var lastSeen = _lastFocusedUtc.GetValueOrDefault(unlockedId, _unlockedApps.GetValueOrDefault(unlockedId, now));
                if (now - lastSeen >= timeout)
                {
                    _unlockedApps.TryRemove(unlockedId, out _);
                    _lastFocusedUtc.TryRemove(unlockedId, out _);
                    changed = true;
                }
            }
        }

        if (changed)
        {
            StateChanged?.Invoke();
        }
    }

    private static bool IsForegroundSelfOrCredentialUi(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var pid = NativeMethods.ResolveRealProcessId(hwnd);
        if (pid == (uint)Environment.ProcessId)
        {
            return true;
        }

        var exe = NativeMethods.GetProcessExecutablePath(pid);
        var name = !string.IsNullOrWhiteSpace(exe) ? Path.GetFileNameWithoutExtension(exe) : null;
        return string.Equals(name, "CredentialUIBroker", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "TouchMeNot", StringComparison.OrdinalIgnoreCase);
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            var config = _configService.GetSnapshot();
            if (config.RelockOnSessionLock)
            {
                RelockAll();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.SessionSwitch -= OnSessionSwitch;

        _dispatcher.Invoke(() =>
        {
            _pollTimer?.Stop();

            if (_foregroundHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(_foregroundHook);
                _foregroundHook = IntPtr.Zero;
            }

            if (_minimizeEndHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(_minimizeEndHook);
                _minimizeEndHook = IntPtr.Zero;
            }

            if (_showHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(_showHook);
                _showHook = IntPtr.Zero;
            }
        });
    }
}
