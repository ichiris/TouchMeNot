using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using TouchMeNot.Services;
using TouchMeNot.Windows;
using Forms = System.Windows.Forms;

namespace TouchMeNot;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = "TouchMeNot_SingleInstance_Mutex_v1";
    private const string ShowWindowEventName = "TouchMeNot_ShowMainWindow_Event_v1";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showWindowEvent;
    private Thread? _activationListenerThread;

    private ConfigService _configService = null!;
    private WindowsHelloService _windowsHelloService = null!;
    private PhoneUnlockService _phoneUnlockService = null!;
    private AppDiscoveryService _discoveryService = null!;
    private StartupService _startupService = null!;
    private AppLockMonitorService _monitorService = null!;

    private CoreWebView2Environment? _webViewEnvironment;
    private MainWindow _mainWindow = null!;
    private LockWindow _lockWindow = null!;
    private Forms.NotifyIcon? _trayIcon;
    private Forms.ToolStripMenuItem? _trayOpenItem;
    private Forms.ToolStripMenuItem? _trayRelockItem;
    private Forms.ToolStripMenuItem? _trayQuitItem;
    private bool _isExiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(true, SingleInstanceMutexName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(ShowWindowEventName);
                existingEvent.Set();
            }
            catch
            {
                // Ignore if unable to signal.
            }

            Shutdown();
            return;
        }

        _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
        StartActivationListener();

        _configService = new ConfigService();
        _windowsHelloService = new WindowsHelloService();
        _phoneUnlockService = new PhoneUnlockService();
        _discoveryService = new AppDiscoveryService();
        _startupService = new StartupService();
        _monitorService = new AppLockMonitorService(_configService, Dispatcher);

        // Sync registry startup state with config
        var actualStartup = _startupService.IsEnabled();
        var cfg = _configService.GetSnapshot();
        if (cfg.StartWithWindows != actualStartup)
        {
            _configService.Update(c => c.StartWithWindows = actualStartup);
        }

        var userDataFolder = Path.Combine(ConfigService.GetDataDirectory(), "WebView2");
        Directory.CreateDirectory(userDataFolder);
        _webViewEnvironment = await CoreWebView2Environment.CreateAsync(null, userDataFolder);

        _mainWindow = new MainWindow(
            _configService,
            _windowsHelloService,
            _phoneUnlockService,
            _discoveryService,
            _startupService,
            _monitorService,
            _webViewEnvironment);

        _lockWindow = new LockWindow(
            _configService,
            _windowsHelloService,
            _phoneUnlockService,
            _monitorService,
            _webViewEnvironment);

        _mainWindow.AppearanceChanged += OnAppearanceChanged;

        // Pre-warm LockWindow so interception is instantaneous
        await _lockWindow.InitializeAsync();

        _monitorService.LockRequested += OnLockRequested;
        _monitorService.StateChanged += OnMonitorStateChanged;
        _monitorService.Start();

        SetupTrayIcon();

        var startMinimized = e.Args.Any(a =>
            string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        if (!startMinimized)
        {
            ShowMainWindow();
        }
    }

    private void StartActivationListener()
    {
        _activationListenerThread = new Thread(() =>
        {
            while (!_isExiting && _showWindowEvent is not null)
            {
                try
                {
                    if (_showWindowEvent.WaitOne(500) && !_isExiting)
                    {
                        Dispatcher.BeginInvoke(ShowMainWindow);
                    }
                }
                catch
                {
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "TouchMeNot-SingleInstanceListener"
        };
        _activationListenerThread.Start();
    }

    private void SetupTrayIcon()
    {
        Icon? icon = null;
        var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(icoPath))
        {
            icon = new Icon(icoPath);
        }
        else
        {
            icon = SystemIcons.Shield;
        }

        var lang = Localizer.NormalizeLanguage(_configService.GetSnapshot().Language);
        var menu = new Forms.ContextMenuStrip();
        _trayOpenItem = new Forms.ToolStripMenuItem(Localizer.Get(lang, "tray.open"), null, (_, _) => Dispatcher.Invoke(ShowMainWindow));
        _trayRelockItem = new Forms.ToolStripMenuItem(Localizer.Get(lang, "tray.relockAll"), null, (_, _) => Dispatcher.Invoke(() =>
        {
            _monitorService.RelockAll();
            _mainWindow.NotifyStateUpdated();
        }));
        _trayQuitItem = new Forms.ToolStripMenuItem(Localizer.Get(lang, "tray.quit"), null, (_, _) => Dispatcher.Invoke(RequestExit));

        menu.Items.Add(_trayOpenItem);
        menu.Items.Add(_trayRelockItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_trayQuitItem);

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = icon,
            Text = "TouchMeNot",
            Visible = true,
            ContextMenuStrip = menu
        };

        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowMainWindow);
    }

    private void OnAppearanceChanged(string theme, string language)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_trayOpenItem is not null) _trayOpenItem.Text = Localizer.Get(language, "tray.open");
            if (_trayRelockItem is not null) _trayRelockItem.Text = Localizer.Get(language, "tray.relockAll");
            if (_trayQuitItem is not null) _trayQuitItem.Text = Localizer.Get(language, "tray.quit");
            _lockWindow.ApplyAppearance(theme, language);
        });
    }

    private void ShowMainWindow()
    {
        _mainWindow.Reveal();
    }

    private void OnLockRequested(LockPromptRequest request)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_isExiting)
            {
                return;
            }

            _lockWindow.ShowForApp(request);
        });
    }

    private void OnMonitorStateChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            _mainWindow.NotifyStateUpdated();
        });
    }

    public void RequestExit()
    {
        var cfg = _configService.GetSnapshot();
        if (_configService.HasPassword && cfg.ProtectionEnabled && cfg.ProtectSelf)
        {
            _lockWindow.ShowForQuit(PerformExit);
            return;
        }

        PerformExit();
    }

    private void PerformExit()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;

        try
        {
            _monitorService.Dispose();
        }
        catch
        {
            // Ignore shutdown cleanup errors.
        }

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        try
        {
            _lockWindow.ForceClose();
            _mainWindow.ForceClose();
        }
        catch
        {
            // Ignore window close errors during shutdown.
        }

        _showWindowEvent?.Dispose();
        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();

        Shutdown();
    }
}
