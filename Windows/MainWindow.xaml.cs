using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using TouchMeNot.Models;
using TouchMeNot.Services;

namespace TouchMeNot.Windows;

public partial class MainWindow : Window
{
    private const string VirtualHostName = "touchmenot.local";
    private const string ProjectUrl = "https://github.com/ichiris/TouchMeNot";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly ConfigService _configService;
    private readonly WindowsHelloService _windowsHelloService;
    private readonly PhoneUnlockService _phoneUnlockService;
    private readonly AppDiscoveryService _discoveryService;
    private readonly StartupService _startupService;
    private readonly AppLockMonitorService _monitorService;
    private readonly CoreWebView2Environment _environment;

    private Task? _webViewInitTask;
    private bool _forceClosing;
    private bool _selfUnlocked;

    public event Action<string, string>? AppearanceChanged;

    public MainWindow(
        ConfigService configService,
        WindowsHelloService windowsHelloService,
        PhoneUnlockService phoneUnlockService,
        AppDiscoveryService discoveryService,
        StartupService startupService,
        AppLockMonitorService monitorService,
        CoreWebView2Environment environment)
    {
        InitializeComponent();

        _configService = configService;
        _windowsHelloService = windowsHelloService;
        _phoneUnlockService = phoneUnlockService;
        _discoveryService = discoveryService;
        _startupService = startupService;
        _monitorService = monitorService;
        _environment = environment;

        ApplyNativeTheme(_configService.GetSnapshot().Theme, updateWebViewDefault: true);
        Loaded += OnLoaded;
    }

    private void ApplyNativeTheme(string? theme, bool updateWebViewDefault = false)
    {
        var (mainHex, _) = Localizer.GetNativeBackgroundHex(theme);
        try
        {
            var mediaColor = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(mainHex);
            Background = new SolidColorBrush(mediaColor);
            if (updateWebViewDefault && WebView.CoreWebView2 is null)
            {
                WebView.DefaultBackgroundColor = System.Drawing.ColorTranslator.FromHtml(mainHex);
            }
        }
        catch
        {
            // Ignore color parse issues.
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await EnsureWebViewInitializedAsync();
    }

    private Task EnsureWebViewInitializedAsync()
    {
        _webViewInitTask ??= InitializeWebViewCoreAsync();
        return _webViewInitTask;
    }

    private async Task InitializeWebViewCoreAsync()
    {
        await WebView.EnsureCoreWebView2Async(_environment);

        var core = WebView.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsNonClientRegionSupportEnabled = true;
#if !DEBUG
        core.Settings.AreDevToolsEnabled = false;
#endif

        var wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        core.SetVirtualHostNameToFolderMapping(
            VirtualHostName,
            wwwroot,
            CoreWebView2HostResourceAccessKind.Allow);

        try
        {
            await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache);
        }
        catch
        {
            // Ignore cache clear issues on older runtimes.
        }

        core.WebMessageReceived += OnWebMessageReceived;
        core.NavigationCompleted += async (_, _) => await PushFullStateAsync();
        core.Navigate($"https://{VirtualHostName}/index.html?v=103");
    }

    public async void Reveal()
    {
        var cfg = _configService.GetSnapshot();
        if (!_configService.HasPassword || !cfg.ProtectSelf)
        {
            _selfUnlocked = true;
        }

        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.ForceForegroundWindow(hwnd);
        }

        await EnsureWebViewInitializedAsync();
        await PushFullStateAsync();
    }

    public void NotifyStateUpdated()
    {
        if (WebView.CoreWebView2 is not null && IsVisible)
        {
            _ = PushFullStateAsync();
        }
    }

    public void ForceClose()
    {
        _forceClosing = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_forceClosing)
        {
            e.Cancel = true;
            _selfUnlocked = false;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("action", out var actionProp))
            {
                return;
            }

            var action = actionProp.GetString() ?? string.Empty;
            var requestId = root.TryGetProperty("requestId", out var ridProp) ? ridProp.GetString() : null;

            switch (action)
            {
                case "windowDrag":
                    var dragHwnd = new WindowInteropHelper(this).Handle;
                    NativeMethods.BeginWindowDrag(dragHwnd);
                    return;
                case "windowMinimize":
                    WindowState = WindowState.Minimized;
                    return;
                case "windowMaximizeToggle":
                    WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                    return;
                case "windowClose":
                    _selfUnlocked = false;
                    Hide();
                    return;
                case "getState":
                    await RespondAsync(requestId, await BuildStatePayloadAsync());
                    return;
                case "setLanguage":
                    if (root.TryGetProperty("language", out var earlyLangProp))
                    {
                        var lang = Localizer.NormalizeLanguage(earlyLangProp.GetString());
                        _configService.Update(c => c.Language = lang);
                        var snap = _configService.GetSnapshot();
                        AppearanceChanged?.Invoke(Localizer.NormalizeTheme(snap.Theme), lang);
                        await RespondAsync(requestId, await BuildStatePayloadAsync());
                    }
                    return;
                case "setupPassword":
                    await HandleSetupPasswordAsync(root, requestId);
                    return;
                case "unlockSelfPassword":
                    await HandleUnlockSelfPasswordAsync(root, requestId);
                    return;
                case "unlockSelfHello":
                    await HandleUnlockSelfHelloAsync(requestId);
                    return;
                case "unlockSelfPhone":
                    await HandleUnlockSelfPhoneAsync(requestId);
                    return;
                case "changePassword":
                    await HandleChangePasswordAsync(root, requestId);
                    return;
                case "setProtectionEnabled":
                    if (EnsureAuthorized(requestId))
                    {
                        var enabled = root.GetProperty("enabled").GetBoolean();
                        _configService.Update(c => c.ProtectionEnabled = enabled);
                        if (!enabled)
                        {
                            _monitorService.RelockAll();
                        }
                        await RespondAsync(requestId, await BuildStatePayloadAsync());
                    }
                    return;
                case "relockAll":
                    if (EnsureAuthorized(requestId))
                    {
                        _monitorService.RelockAll();
                        await RespondAsync(requestId, await BuildStatePayloadAsync());
                    }
                    return;
                case "relockApp":
                    if (EnsureAuthorized(requestId))
                    {
                        var appId = root.GetProperty("id").GetString() ?? string.Empty;
                        _monitorService.RelockApp(appId);
                        await RespondAsync(requestId, await BuildStatePayloadAsync());
                    }
                    return;
                case "toggleApp":
                    if (EnsureAuthorized(requestId))
                    {
                        var id = root.GetProperty("id").GetString() ?? string.Empty;
                        var enabled = root.GetProperty("enabled").GetBoolean();
                        _configService.Update(c =>
                        {
                            var item = c.LockedApps.FirstOrDefault(a => a.Id == id);
                            if (item is not null)
                            {
                                item.Enabled = enabled;
                            }
                        });
                        if (!enabled)
                        {
                            _monitorService.RelockApp(id);
                        }
                        await RespondAsync(requestId, await BuildStatePayloadAsync());
                    }
                    return;
                case "removeApp":
                    if (EnsureAuthorized(requestId))
                    {
                        var id = root.GetProperty("id").GetString() ?? string.Empty;
                        _configService.Update(c => c.LockedApps.RemoveAll(a => a.Id == id));
                        _monitorService.RelockApp(id);
                        await RespondAsync(requestId, await BuildStatePayloadAsync());
                    }
                    return;
                case "addApps":
                    if (EnsureAuthorized(requestId))
                    {
                        await HandleAddAppsAsync(root, requestId);
                    }
                    return;
                case "browseExecutable":
                    if (EnsureAuthorized(requestId))
                    {
                        await HandleBrowseExecutableAsync(requestId);
                    }
                    return;
                case "discoverApps":
                    if (EnsureAuthorized(requestId))
                    {
                        var scope = root.TryGetProperty("scope", out var scProp) ? scProp.GetString() : "running";
                        var existing = _configService.GetSnapshot().LockedApps;
                        var list = await Task.Run(() =>
                            string.Equals(scope, "installed", StringComparison.OrdinalIgnoreCase)
                                ? _discoveryService.GetInstalledApps(existing)
                                : _discoveryService.GetRunningApps(existing));
                        await RespondAsync(requestId, new { ok = true, apps = list });
                    }
                    return;
                case "updateSettings":
                    if (EnsureAuthorized(requestId))
                    {
                        await HandleUpdateSettingsAsync(root, requestId);
                    }
                    return;
                case "openProjectUrl":
                    Process.Start(new ProcessStartInfo(ProjectUrl) { UseShellExecute = true });
                    await RespondAsync(requestId, new { ok = true });
                    return;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"MainWindow message error: {ex}");
        }
    }

    private string CurrentLanguage => Localizer.NormalizeLanguage(_configService.GetSnapshot().Language);

    private bool EnsureAuthorized(string? requestId)
    {
        var cfg = _configService.GetSnapshot();
        if (!_configService.HasPassword || !cfg.ProtectSelf || _selfUnlocked)
        {
            return true;
        }

        _ = RespondAsync(requestId, new { ok = false, error = Localizer.Get(cfg.Language, "err.authRequired") });
        return false;
    }

    private async Task HandleSetupPasswordAsync(JsonElement root, string? requestId)
    {
        var lang = CurrentLanguage;
        if (_configService.HasPassword)
        {
            await RespondAsync(requestId, new { ok = false, error = Localizer.Get(lang, "err.pwdAlreadySet") });
            return;
        }

        var password = root.TryGetProperty("password", out var p) ? p.GetString() ?? string.Empty : string.Empty;
        var enableHello = root.TryGetProperty("enableHello", out var h) && h.GetBoolean();

        if (password.Length < 4)
        {
            await RespondAsync(requestId, new { ok = false, error = Localizer.Get(lang, "err.pwdTooShort") });
            return;
        }

        _configService.SetPassword(password);
        if (enableHello)
        {
            var helloStatus = await _windowsHelloService.GetAvailabilityAsync(lang);
            _configService.Update(c => c.WindowsHelloEnabled = helloStatus.IsAvailable);
        }

        _selfUnlocked = true;
        await RespondAsync(requestId, await BuildStatePayloadAsync());
    }

    private async Task HandleUnlockSelfPasswordAsync(JsonElement root, string? requestId)
    {
        var password = root.TryGetProperty("password", out var p) ? p.GetString() ?? string.Empty : string.Empty;
        if (_configService.VerifyPassword(password))
        {
            _selfUnlocked = true;
            await RespondAsync(requestId, await BuildStatePayloadAsync());
        }
        else
        {
            await RespondAsync(requestId, new { ok = false, error = Localizer.Get(CurrentLanguage, "err.pwdWrong") });
        }
    }

    private async Task HandleUnlockSelfHelloAsync(string? requestId)
    {
        var cfg = _configService.GetSnapshot();
        var lang = Localizer.NormalizeLanguage(cfg.Language);
        if (!cfg.WindowsHelloEnabled)
        {
            await RespondAsync(requestId, new { ok = false, error = Localizer.Get(lang, "hello.notEnabled") });
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        var result = await _windowsHelloService.VerifyAsync(hwnd, Localizer.Get(lang, "hello.prompt.openSelf"), lang);
        if (result.Success)
        {
            _selfUnlocked = true;
            await RespondAsync(requestId, await BuildStatePayloadAsync());
        }
        else
        {
            await RespondAsync(requestId, new { ok = false, error = result.Message, code = result.Code });
        }
    }

    private async Task HandleUnlockSelfPhoneAsync(string? requestId)
    {
        var cfg = _configService.GetSnapshot();
        var lang = Localizer.NormalizeLanguage(cfg.Language);
        if (!cfg.PhoneUnlockEnabled)
        {
            await RespondAsync(requestId, new { ok = false, error = Localizer.Get(lang, "phone.notEnabled") });
            return;
        }

        var result = await _phoneUnlockService.VerifyAsync(Localizer.Get(lang, "phone.prompt.openSelf"), lang);

        // The window may have been closed while the phone was asked; it must stay locked then.
        if (result.Success && IsVisible)
        {
            _selfUnlocked = true;
            await RespondAsync(requestId, await BuildStatePayloadAsync());
        }
        else
        {
            await RespondAsync(requestId, new { ok = false, error = result.Message, code = result.Code });
        }
    }

    private async Task HandleChangePasswordAsync(JsonElement root, string? requestId)
    {
        if (!EnsureAuthorized(requestId))
        {
            return;
        }

        var lang = CurrentLanguage;
        var current = root.TryGetProperty("currentPassword", out var c) ? c.GetString() ?? string.Empty : string.Empty;
        var next = root.TryGetProperty("newPassword", out var n) ? n.GetString() ?? string.Empty : string.Empty;

        if (!_configService.VerifyPassword(current))
        {
            await RespondAsync(requestId, new { ok = false, error = Localizer.Get(lang, "err.currentPwdWrong") });
            return;
        }

        if (next.Length < 4)
        {
            await RespondAsync(requestId, new { ok = false, error = Localizer.Get(lang, "err.newPwdTooShort") });
            return;
        }

        _configService.SetPassword(next);
        await RespondAsync(requestId, new { ok = true });
    }

    private async Task HandleAddAppsAsync(JsonElement root, string? requestId)
    {
        if (!root.TryGetProperty("apps", out var appsProp) || appsProp.ValueKind != JsonValueKind.Array)
        {
            await RespondAsync(requestId, new { ok = false, error = Localizer.Get(CurrentLanguage, "err.invalidParam") });
            return;
        }

        var toAdd = new List<LockedAppEntry>();
        foreach (var item in appsProp.EnumerateArray())
        {
            var name = item.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
            var exePath = item.TryGetProperty("executablePath", out var p) ? p.GetString() ?? string.Empty : string.Empty;
            var processName = item.TryGetProperty("processName", out var pn) ? pn.GetString() ?? string.Empty : string.Empty;

            if (string.IsNullOrWhiteSpace(processName) && !string.IsNullOrWhiteSpace(exePath))
            {
                processName = Path.GetFileNameWithoutExtension(exePath);
            }

            if (AppDiscoveryService.IsProtectedSystemProcess(processName, exePath))
            {
                continue;
            }

            toAdd.Add(new LockedAppEntry
            {
                Name = string.IsNullOrWhiteSpace(name) ? processName : name.Trim(),
                ExecutablePath = exePath,
                ProcessName = processName,
                Enabled = true,
                AddedAtUtc = DateTime.UtcNow
            });
        }

        _configService.Update(cfg =>
        {
            foreach (var entry in toAdd)
            {
                var normPath = AppDiscoveryService.NormalizePath(entry.ExecutablePath);
                var exists = cfg.LockedApps.Any(existing =>
                    (!string.IsNullOrEmpty(normPath)
                     && string.Equals(AppDiscoveryService.NormalizePath(existing.ExecutablePath), normPath, StringComparison.OrdinalIgnoreCase))
                    || string.Equals(existing.ProcessName, entry.ProcessName, StringComparison.OrdinalIgnoreCase));

                if (!exists)
                {
                    cfg.LockedApps.Add(entry);
                }
            }
        });

        await RespondAsync(requestId, await BuildStatePayloadAsync());
    }

    private async Task HandleBrowseExecutableAsync(string? requestId)
    {
        var lang = CurrentLanguage;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Localizer.Get(lang, "dialog.selectApp"),
            Filter = Localizer.Get(lang, "dialog.exeFilter"),
            Multiselect = true,
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != true)
        {
            await RespondAsync(requestId, new { ok = true, canceled = true });
            return;
        }

        var addedCount = 0;

        _configService.Update(cfg =>
        {
            foreach (var file in dialog.FileNames)
            {
                var info = _discoveryService.InspectExecutable(file, cfg.LockedApps);
                if (info is null || info.AlreadyAdded)
                {
                    continue;
                }

                cfg.LockedApps.Add(new LockedAppEntry
                {
                    Name = info.Name,
                    ExecutablePath = info.ExecutablePath,
                    ProcessName = info.ProcessName,
                    Enabled = true,
                    AddedAtUtc = DateTime.UtcNow
                });
                addedCount++;
            }
        });

        var state = await BuildStatePayloadAsync();
        await RespondAsync(requestId, new { ok = true, addedCount, state });
    }

    private async Task HandleUpdateSettingsAsync(JsonElement root, string? requestId)
    {
        var lang = CurrentLanguage;
        var appearanceUpdated = false;

        if (root.TryGetProperty("theme", out var themeProp))
        {
            var nextTheme = Localizer.NormalizeTheme(themeProp.GetString());
            _configService.Update(c => c.Theme = nextTheme);
            ApplyNativeTheme(nextTheme);
            appearanceUpdated = true;
        }

        if (root.TryGetProperty("language", out var langProp))
        {
            var nextLang = Localizer.NormalizeLanguage(langProp.GetString());
            _configService.Update(c => c.Language = nextLang);
            lang = nextLang;
            appearanceUpdated = true;
        }

        if (appearanceUpdated)
        {
            var snap = _configService.GetSnapshot();
            AppearanceChanged?.Invoke(Localizer.NormalizeTheme(snap.Theme), Localizer.NormalizeLanguage(snap.Language));
        }

        if (root.TryGetProperty("windowsHelloEnabled", out var helloProp))
        {
            var wantEnable = helloProp.GetBoolean();
            if (wantEnable)
            {
                var status = await _windowsHelloService.GetAvailabilityAsync(lang);
                if (!status.IsAvailable)
                {
                    await RespondAsync(requestId, new { ok = false, error = Localizer.Format(lang, "hello.unavailablePrefix", status.Label) });
                    return;
                }

                // Require a live Windows Hello check when turning it on
                var hwnd = new WindowInteropHelper(this).Handle;
                var verified = await _windowsHelloService.VerifyAsync(hwnd, Localizer.Get(lang, "hello.prompt.enable"), lang);
                if (!verified.Success)
                {
                    await RespondAsync(requestId, new { ok = false, error = verified.Message });
                    return;
                }
            }

            _configService.Update(c => c.WindowsHelloEnabled = wantEnable);
        }

        if (root.TryGetProperty("autoPromptWindowsHello", out var autoHelloProp))
        {
            _configService.Update(c => c.AutoPromptWindowsHello = autoHelloProp.GetBoolean());
        }

        if (root.TryGetProperty("phoneUnlockEnabled", out var phoneProp))
        {
            var wantPhone = phoneProp.GetBoolean();
            if (wantPhone)
            {
                // Require a live phone check when turning it on
                var verified = await _phoneUnlockService.VerifyAsync(Localizer.Get(lang, "phone.prompt.enable"), lang);
                if (!verified.Success)
                {
                    await RespondAsync(requestId, new { ok = false, error = verified.Message });
                    return;
                }
            }

            _configService.Update(c => c.PhoneUnlockEnabled = wantPhone);
        }

        if (root.TryGetProperty("relockPolicy", out var policyProp))
        {
            var val = policyProp.GetString() ?? "on_close";
            if (val is "on_close" or "immediate" or "1m" or "5m" or "15m")
            {
                _configService.Update(c => c.RelockPolicy = val);
            }
        }

        if (root.TryGetProperty("unlockAllTogether", out var unlockAllProp))
        {
            _configService.Update(c => c.UnlockAllTogether = unlockAllProp.GetBoolean());
        }

        if (root.TryGetProperty("relockOnSessionLock", out var lockSessionProp))
        {
            _configService.Update(c => c.RelockOnSessionLock = lockSessionProp.GetBoolean());
        }

        if (root.TryGetProperty("startWithWindows", out var startupProp))
        {
            var enableStartup = startupProp.GetBoolean();
            if (_startupService.SetEnabled(enableStartup))
            {
                _configService.Update(c => c.StartWithWindows = enableStartup);
            }
        }

        if (root.TryGetProperty("protectSelf", out var selfProp))
        {
            _configService.Update(c => c.ProtectSelf = selfProp.GetBoolean());
        }

        await RespondAsync(requestId, await BuildStatePayloadAsync());
    }

    private async Task<object> BuildStatePayloadAsync()
    {
        var cfg = _configService.GetSnapshot();
        var theme = Localizer.NormalizeTheme(cfg.Theme);
        var language = Localizer.NormalizeLanguage(cfg.Language);
        var hello = await _windowsHelloService.GetAvailabilityAsync(language);
        var phoneAvailable = _phoneUnlockService.IsAvailable();
        var hasPassword = _configService.HasPassword;
        var requiresAuth = hasPassword && cfg.ProtectSelf && !_selfUnlocked;

        var unlockedIds = new HashSet<string>(_monitorService.GetUnlockedAppIds(), StringComparer.OrdinalIgnoreCase);

        var apps = requiresAuth
            ? Array.Empty<object>()
            : cfg.LockedApps.Select(a => new
            {
                id = a.Id,
                name = a.Name,
                executablePath = a.ExecutablePath,
                processName = a.ProcessName,
                enabled = a.Enabled,
                unlocked = unlockedIds.Contains(a.Id),
                iconDataUrl = NativeMethods.ExtractIconDataUrl(a.ExecutablePath)
            }).ToArray<object>();

        return new
        {
            ok = true,
            hasPassword,
            requiresAuth,
            protectionEnabled = cfg.ProtectionEnabled,
            theme,
            language,
            windowsHello = new
            {
                available = hello.IsAvailable,
                code = hello.Code,
                label = hello.Label,
                enabled = cfg.WindowsHelloEnabled && hello.IsAvailable,
                autoPrompt = cfg.AutoPromptWindowsHello
            },
            phoneUnlock = new
            {
                available = phoneAvailable,
                label = Localizer.Get(language, phoneAvailable ? "phone.status.available" : "phone.status.unavailable"),
                enabled = cfg.PhoneUnlockEnabled
            },
            settings = new
            {
                relockPolicy = cfg.RelockPolicy,
                unlockAllTogether = cfg.UnlockAllTogether,
                relockOnSessionLock = cfg.RelockOnSessionLock,
                startWithWindows = cfg.StartWithWindows,
                protectSelf = cfg.ProtectSelf
            },
            about = new
            {
                name = "TouchMeNot",
                version = "1.0.0",
                developer = "ichiris",
                repository = "github.com/ichiris/TouchMeNot"
            },
            lockedApps = apps,
            stats = new
            {
                total = cfg.LockedApps.Count,
                enabled = cfg.LockedApps.Count(a => a.Enabled),
                unlocked = cfg.LockedApps.Count(a => a.Enabled && unlockedIds.Contains(a.Id))
            }
        };
    }

    private async Task PushFullStateAsync()
    {
        if (WebView.CoreWebView2 is null)
        {
            return;
        }

        var payload = await BuildStatePayloadAsync();
        var message = JsonSerializer.Serialize(new { type = "state", data = payload }, JsonOptions);
        WebView.CoreWebView2.PostWebMessageAsJson(message);
    }

    private Task RespondAsync(string? requestId, object data)
    {
        if (WebView.CoreWebView2 is null)
        {
            return Task.CompletedTask;
        }

        var message = JsonSerializer.Serialize(new { type = "response", requestId, data }, JsonOptions);
        WebView.CoreWebView2.PostWebMessageAsJson(message);
        return Task.CompletedTask;
    }
}
