using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using TouchMeNot.Services;

namespace TouchMeNot.Windows;

public partial class LockWindow : Window
{
    private const string VirtualHostName = "touchmenot.local";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly ConfigService _configService;
    private readonly WindowsHelloService _windowsHelloService;
    private readonly PhoneUnlockService _phoneUnlockService;
    private readonly AppLockMonitorService _monitorService;
    private readonly CoreWebView2Environment _environment;

    private bool _initialized;
    private bool _forceClosing;
    private bool _helloInProgress;
    private CancellationTokenSource? _phoneCts;

    private string _mode = "app"; // "app" or "quit"
    private LockPromptRequest? _currentRequest;
    private Action? _quitCallback;

    public LockWindow(
        ConfigService configService,
        WindowsHelloService windowsHelloService,
        PhoneUnlockService phoneUnlockService,
        AppLockMonitorService monitorService,
        CoreWebView2Environment environment)
    {
        InitializeComponent();

        _configService = configService;
        _windowsHelloService = windowsHelloService;
        _phoneUnlockService = phoneUnlockService;
        _monitorService = monitorService;
        _environment = environment;

        var cfg = _configService.GetSnapshot();
        ApplyNativeTheme(cfg.Theme, updateWebViewDefault: true);
    }

    public void ApplyAppearance(string theme, string language)
    {
        var normTheme = Localizer.NormalizeTheme(theme);
        var normLang = Localizer.NormalizeLanguage(language);
        ApplyNativeTheme(normTheme, updateWebViewDefault: false);

        if (_initialized && WebView.CoreWebView2 is not null)
        {
            var json = JsonSerializer.Serialize(new { type = "appearance", theme = normTheme, language = normLang }, JsonOptions);
            WebView.CoreWebView2.PostWebMessageAsJson(json);
        }
    }

    private void ApplyNativeTheme(string? theme, bool updateWebViewDefault = false)
    {
        var (_, lockHex) = Localizer.GetNativeBackgroundHex(theme);
        try
        {
            var mediaColor = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(lockHex);
            Background = new SolidColorBrush(mediaColor);
            if (updateWebViewDefault && WebView.CoreWebView2 is null)
            {
                WebView.DefaultBackgroundColor = System.Drawing.ColorTranslator.FromHtml(lockHex);
            }
        }
        catch
        {
            // Ignore color parse issues.
        }
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        // Pre-warm offscreen without stealing focus so WebView2 navigation completes reliably
        ShowActivated = false;
        Left = -32000;
        Top = -32000;
        Width = 320;
        Height = 240;
        Show();

        await WebView.EnsureCoreWebView2Async(_environment);
        var core = WebView.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
#if !DEBUG
        core.Settings.AreDevToolsEnabled = false;
#endif

        var wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        core.SetVirtualHostNameToFolderMapping(
            VirtualHostName,
            wwwroot,
            CoreWebView2HostResourceAccessKind.Allow);

        var tcs = new TaskCompletionSource<bool>();
        void OnNavCompleted(object? s, CoreWebView2NavigationCompletedEventArgs args)
        {
            core.NavigationCompleted -= OnNavCompleted;
            tcs.TrySetResult(true);
        }

        core.NavigationCompleted += OnNavCompleted;
        core.WebMessageReceived += OnWebMessageReceived;
        core.Navigate($"https://{VirtualHostName}/lock.html?v=103");

        await tcs.Task;
        Hide();
        ShowActivated = true;
        _initialized = true;

        var cfg = _configService.GetSnapshot();
        ApplyAppearance(cfg.Theme, cfg.Language);
    }

    public async void ShowForApp(LockPromptRequest request)
    {
        // If already prompting for this exact app, just refocus without wiping user password input
        if (IsVisible && _mode == "app" && _currentRequest is not null
            && string.Equals(_currentRequest.App.Id, request.App.Id, StringComparison.OrdinalIgnoreCase))
        {
            _currentRequest = request;
            Topmost = true;
            Activate();
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ForceForegroundWindow(hwnd);
            return;
        }

        _mode = "app";
        _currentRequest = request;
        _quitCallback = null;

        await ShowPromptCoreAsync(
            title: request.App.Name,
            subtitle: $"{request.App.ProcessName}.exe",
            iconDataUrl: NativeMethods.ExtractIconDataUrl(request.App.ExecutablePath),
            targetHwnd: request.TargetHwnd);
    }

    public async void ShowForQuit(Action onVerified)
    {
        _mode = "quit";
        _currentRequest = null;
        _quitCallback = onVerified;

        var lang = Localizer.NormalizeLanguage(_configService.GetSnapshot().Language);
        await ShowPromptCoreAsync(
            title: Localizer.Get(lang, "quit.title"),
            subtitle: string.Empty,
            iconDataUrl: null,
            targetHwnd: IntPtr.Zero);
    }

    private async Task ShowPromptCoreAsync(string title, string subtitle, string? iconDataUrl, IntPtr targetHwnd)
    {
        // An answer to the previous prompt must never unlock this one.
        CancelPhoneVerification();

        if (!_initialized)
        {
            await InitializeAsync();
        }

        PositionOnMonitor(targetHwnd);

        var cfg = _configService.GetSnapshot();
        var theme = Localizer.NormalizeTheme(cfg.Theme);
        var language = Localizer.NormalizeLanguage(cfg.Language);
        ApplyNativeTheme(theme);

        var helloStatus = await _windowsHelloService.GetAvailabilityAsync(language);
        var helloEnabled = cfg.WindowsHelloEnabled && helloStatus.IsAvailable;

        var payload = new
        {
            type = "prompt",
            mode = _mode,
            theme,
            language,
            title,
            subtitle,
            iconDataUrl,
            helloEnabled,
            autoPromptHello = helloEnabled && cfg.AutoPromptWindowsHello,
            phoneEnabled = cfg.PhoneUnlockEnabled && _phoneUnlockService.IsAvailable()
        };

        WebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload, JsonOptions));

        if (!IsVisible)
        {
            Show();
        }

        Topmost = true;
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.ForceForegroundWindow(hwnd);
        WebView.Focus();

        if (helloEnabled && cfg.AutoPromptWindowsHello && !_helloInProgress)
        {
            await TriggerWindowsHelloAsync();
        }
    }

    private void PositionOnMonitor(IntPtr targetHwnd)
    {
        var refHwnd = targetHwnd != IntPtr.Zero ? targetHwnd : NativeMethods.GetForegroundWindow();
        var monitor = NativeMethods.MonitorFromWindow(refHwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);

        var info = new NativeMethods.MONITORINFO
        {
            cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>()
        };

        if (monitor != IntPtr.Zero && NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            var dpiScale = GetDpiScaleForWindow(refHwnd);
            Left = info.rcMonitor.Left / dpiScale;
            Top = info.rcMonitor.Top / dpiScale;
            Width = (info.rcMonitor.Right - info.rcMonitor.Left) / dpiScale;
            Height = (info.rcMonitor.Bottom - info.rcMonitor.Top) / dpiScale;
        }
        else
        {
            Left = 0;
            Top = 0;
            Width = SystemParameters.PrimaryScreenWidth;
            Height = SystemParameters.PrimaryScreenHeight;
        }
    }

    private double GetDpiScaleForWindow(IntPtr refHwnd)
    {
        try
        {
            if (refHwnd != IntPtr.Zero)
            {
                var dpi = NativeMethods.GetDpiForWindow(refHwnd);
                if (dpi >= 96)
                {
                    return dpi / 96.0;
                }
            }

            var dpiInfo = VisualTreeHelper.GetDpi(this);
            return dpiInfo.DpiScaleX > 0 ? dpiInfo.DpiScaleX : 1.0;
        }
        catch
        {
            return 1.0;
        }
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
            switch (action)
            {
                case "verifyPassword":
                    var password = root.TryGetProperty("password", out var p) ? p.GetString() ?? string.Empty : string.Empty;
                    if (_configService.VerifyPassword(password))
                    {
                        CompleteUnlock();
                    }
                    else
                    {
                        var lang = Localizer.NormalizeLanguage(_configService.GetSnapshot().Language);
                        PostStatus("error", Localizer.Get(lang, "err.pwdWrong"));
                    }
                    return;

                case "verifyHello":
                    await TriggerWindowsHelloAsync();
                    return;

                case "verifyPhone":
                    await TriggerPhoneUnlockAsync();
                    return;

                case "cancel":
                    CancelPrompt();
                    return;
            }
        }
        catch
        {
            // Ignore malformed messages.
        }
    }

    private async Task TriggerWindowsHelloAsync()
    {
        if (_helloInProgress || !IsVisible)
        {
            return;
        }

        var lang = Localizer.NormalizeLanguage(_configService.GetSnapshot().Language);
        _helloInProgress = true;
        PostStatus("hello_busy", Localizer.Get(lang, "hello.waiting"));

        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var promptText = _mode == "quit"
                ? Localizer.Get(lang, "hello.prompt.quit")
                : Localizer.Format(lang, "hello.prompt.unlockApp", _currentRequest?.App.Name ?? Localizer.Get(lang, "lock.defaultAppName"));

            var result = await _windowsHelloService.VerifyAsync(hwnd, promptText, lang);
            if (!IsVisible)
            {
                return;
            }

            if (result.Success)
            {
                CompleteUnlock();
            }
            else if (result.Code == "canceled")
            {
                PostStatus("idle", string.Empty);
                Activate();
                WebView.Focus();
            }
            else
            {
                PostStatus("error", result.Message);
                Activate();
                WebView.Focus();
            }
        }
        finally
        {
            _helloInProgress = false;
        }
    }

    private async Task TriggerPhoneUnlockAsync()
    {
        var cfg = _configService.GetSnapshot();
        if (_phoneCts is not null || !IsVisible || !cfg.PhoneUnlockEnabled)
        {
            return;
        }

        var lang = Localizer.NormalizeLanguage(cfg.Language);
        var promptText = _mode == "quit"
            ? Localizer.Get(lang, "phone.prompt.quit")
            : Localizer.Format(lang, "phone.prompt.unlockApp", _currentRequest?.App.Name ?? Localizer.Get(lang, "lock.defaultAppName"));

        using var cts = new CancellationTokenSource();
        _phoneCts = cts;
        PostStatus("phone_busy", Localizer.Get(lang, "phone.waiting"));

        var result = await _phoneUnlockService.VerifyAsync(promptText, lang, cts.Token);

        // Canceled, unlocked another way, or replaced by another prompt in the meantime.
        if (_phoneCts != cts)
        {
            return;
        }

        _phoneCts = null;
        if (result.Success)
        {
            CompleteUnlock();
        }
        else
        {
            PostStatus("error", result.Message);
            Activate();
            WebView.Focus();
        }
    }

    private void CancelPhoneVerification()
    {
        var cts = _phoneCts;
        _phoneCts = null;
        cts?.Cancel();
    }

    private void CompleteUnlock()
    {
        CancelPhoneVerification();
        var mode = _mode;
        var req = _currentRequest;
        var quitCb = _quitCallback;

        _currentRequest = null;
        _quitCallback = null;

        Hide();
        _monitorService.SetPromptState(false);

        if (mode == "quit")
        {
            quitCb?.Invoke();
            return;
        }

        if (req is not null)
        {
            _monitorService.MarkUnlocked(req.App.Id);

            if (req.TargetHwnd != IntPtr.Zero && NativeMethods.IsWindow(req.TargetHwnd))
            {
                var showCmd = req.WasMaximized ? NativeMethods.SW_SHOWMAXIMIZED : NativeMethods.SW_RESTORE;
                NativeMethods.ShowWindow(req.TargetHwnd, showCmd);
                NativeMethods.ForceForegroundWindow(req.TargetHwnd);
            }
        }
    }

    private void CancelPrompt()
    {
        CancelPhoneVerification();
        var req = _currentRequest;
        _currentRequest = null;
        _quitCallback = null;

        Hide();
        _monitorService.SetPromptState(false);

        if (req is not null)
        {
            _monitorService.MarkPromptCanceled(req.App.Id);
            if (req.TargetHwnd != IntPtr.Zero && NativeMethods.IsWindow(req.TargetHwnd))
            {
                NativeMethods.ShowWindowAsync(req.TargetHwnd, NativeMethods.SW_MINIMIZE);
            }
        }
    }

    private void PostStatus(string status, string message)
    {
        if (!_initialized || WebView.CoreWebView2 is null)
        {
            return;
        }

        var json = JsonSerializer.Serialize(new { type = "status", status, message }, JsonOptions);
        WebView.CoreWebView2.PostWebMessageAsJson(json);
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
            CancelPrompt();
            return;
        }

        base.OnClosing(e);
    }
}
