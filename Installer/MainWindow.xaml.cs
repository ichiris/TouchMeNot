using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace TouchMeNot.Setup;

public partial class MainWindow : Window
{
    private const string AppVersion = "1.0.0";
    private const string PayloadResourceName = "TouchMeNot.Setup.payload.zip";

    private string _lang = "zh-CN";
    private bool _installing;
    private bool _installed;
    private string _installedDir = string.Empty;

    private static readonly Dictionary<string, Dictionary<string, string>> Strings = new()
    {
        ["zh-CN"] = new()
        {
            ["winTitle"] = "TouchMeNot 安装程序",
            ["pathLabel"] = "安装位置",
            ["browse"] = "浏览",
            ["desktop"] = "创建桌面快捷方式",
            ["startMenu"] = "创建开始菜单快捷方式",
            ["launch"] = "安装完成后启动 TouchMeNot",
            ["install"] = "安装",
            ["cancel"] = "取消",
            ["finish"] = "完成",
            ["installing"] = "正在安装 TouchMeNot",
            ["complete"] = "安装完成",
            ["errNoPayload"] = "安装包缺少应用文件。",
            ["errPathEmpty"] = "请选择有效的安装目录。",
            ["errFailed"] = "安装失败：{0}",
            ["uninstallPrompt"] = "确定要卸载 TouchMeNot 吗？",
            ["uninstallDone"] = "TouchMeNot 已卸载。"
        },
        ["zh-TW"] = new()
        {
            ["winTitle"] = "TouchMeNot 安裝程式",
            ["pathLabel"] = "安裝位置",
            ["browse"] = "瀏覽",
            ["desktop"] = "建立桌面捷徑",
            ["startMenu"] = "建立開始功能表捷徑",
            ["launch"] = "安裝完成後啟動 TouchMeNot",
            ["install"] = "安裝",
            ["cancel"] = "取消",
            ["finish"] = "完成",
            ["installing"] = "正在安裝 TouchMeNot",
            ["complete"] = "安裝完成",
            ["errNoPayload"] = "安裝套件缺少應用程式檔案。",
            ["errPathEmpty"] = "請選擇有效的安裝目錄。",
            ["errFailed"] = "安裝失敗：{0}",
            ["uninstallPrompt"] = "確定要解除安裝 TouchMeNot 嗎？",
            ["uninstallDone"] = "已解除安裝 TouchMeNot。"
        },
        ["en"] = new()
        {
            ["winTitle"] = "TouchMeNot Setup",
            ["pathLabel"] = "Install Location",
            ["browse"] = "Browse",
            ["desktop"] = "Create desktop shortcut",
            ["startMenu"] = "Create Start Menu shortcut",
            ["launch"] = "Launch TouchMeNot after setup",
            ["install"] = "Install",
            ["cancel"] = "Cancel",
            ["finish"] = "Finish",
            ["installing"] = "Installing TouchMeNot",
            ["complete"] = "Installation Complete",
            ["errNoPayload"] = "Embedded application payload is missing.",
            ["errPathEmpty"] = "Please choose a valid install directory.",
            ["errFailed"] = "Installation failed: {0}",
            ["uninstallPrompt"] = "Uninstall TouchMeNot?",
            ["uninstallDone"] = "TouchMeNot has been uninstalled."
        },
        ["ja"] = new()
        {
            ["winTitle"] = "TouchMeNot セットアップ",
            ["pathLabel"] = "インストール先",
            ["browse"] = "参照",
            ["desktop"] = "デスクトップにショートカットを作成",
            ["startMenu"] = "スタートメニューにショートカットを作成",
            ["launch"] = "完了後に TouchMeNot を起動",
            ["install"] = "インストール",
            ["cancel"] = "キャンセル",
            ["finish"] = "完了",
            ["installing"] = "TouchMeNot をインストール中",
            ["complete"] = "インストール完了",
            ["errNoPayload"] = "インストール用パッケージが見つかりません。",
            ["errPathEmpty"] = "有効なインストール先を選択してください。",
            ["errFailed"] = "インストールに失敗しました：{0}",
            ["uninstallPrompt"] = "TouchMeNot をアンインストールしますか？",
            ["uninstallDone"] = "TouchMeNot をアンインストールしました。"
        }
    };

    public MainWindow()
    {
        InitializeComponent();

        var defaultDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "TouchMeNot");
        InstallPathBox.Text = defaultDir;

        _lang = DetectInitialLanguage();
        SelectComboLanguage(_lang);
        ApplyLanguage();
    }

    private static string DetectInitialLanguage()
    {
        var name = CultureInfo.CurrentUICulture.Name;
        if (name.StartsWith("zh-TW", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("zh-HK", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase))
        {
            return "zh-TW";
        }

        if (name.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            return "zh-CN";
        }

        if (name.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
        {
            return "ja";
        }

        return "en";
    }

    private void SelectComboLanguage(string code)
    {
        foreach (ComboBoxItem item in LangCombo.Items)
        {
            if (string.Equals(item.Tag as string, code, StringComparison.Ordinal))
            {
                LangCombo.SelectedItem = item;
                break;
            }
        }
    }

    private string T(string key) =>
        Strings.TryGetValue(_lang, out var d) && d.TryGetValue(key, out var val) ? val : key;

    private void ApplyLanguage()
    {
        Title = T("winTitle");
        PathLabel.Text = T("pathLabel");
        BrowseBtn.Content = T("browse");
        DesktopShortcutCheck.Content = T("desktop");
        StartMenuShortcutCheck.Content = T("startMenu");
        LaunchAfterCheck.Content = T("launch");
        CancelBtn.Content = T("cancel");
        ActionBtn.Content = _installed ? T("finish") : T("install");
        ProgressStatusText.Text = T("installing");
        CompleteTitleText.Text = T("complete");
    }

    private void LangCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LangCombo.SelectedItem is ComboBoxItem item && item.Tag is string code)
        {
            _lang = code;
            ApplyLanguage();
        }
    }

    private void BrowseBtn_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            SelectedPath = Directory.Exists(InstallPathBox.Text) ? InstallPathBox.Text : string.Empty,
            ShowNewFolderButton = true
        };

        if (dialog.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            var chosen = dialog.SelectedPath;
            if (!string.Equals(Path.GetFileName(chosen.TrimEnd('\\')), "TouchMeNot", StringComparison.OrdinalIgnoreCase))
            {
                chosen = Path.Combine(chosen, "TouchMeNot");
            }

            InstallPathBox.Text = chosen;
        }
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_installing)
        {
            Close();
        }
    }

    private async void ActionBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_installed)
        {
            if (LaunchAfterCheck.IsChecked == true)
            {
                var exe = Path.Combine(_installedDir, "TouchMeNot.exe");
                if (File.Exists(exe))
                {
                    Process.Start(new ProcessStartInfo(exe)
                    {
                        WorkingDirectory = _installedDir,
                        UseShellExecute = true
                    });
                }
            }

            Close();
            return;
        }

        var targetDir = InstallPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            ShowError(T("errPathEmpty"));
            return;
        }

        var createDesktop = DesktopShortcutCheck.IsChecked == true;
        var createStartMenu = StartMenuShortcutCheck.IsChecked == true;

        ErrorText.Visibility = Visibility.Collapsed;
        _installing = true;
        OptionsPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        ActionBtn.IsEnabled = false;
        CancelBtn.IsEnabled = false;
        LangCombo.IsEnabled = false;

        try
        {
            var fullTargetDir = Path.GetFullPath(targetDir);
            await Task.Run(() => PerformInstall(fullTargetDir, createDesktop, createStartMenu));

            _installed = true;
            _installedDir = fullTargetDir;
            ProgressPanel.Visibility = Visibility.Collapsed;
            CompletePanel.Visibility = Visibility.Visible;
            CompletePathText.Text = fullTargetDir;
            CancelBtn.Visibility = Visibility.Collapsed;
            ActionBtn.Content = T("finish");
            ActionBtn.IsEnabled = true;
        }
        catch (Exception ex)
        {
            ProgressPanel.Visibility = Visibility.Collapsed;
            OptionsPanel.Visibility = Visibility.Visible;
            ActionBtn.IsEnabled = true;
            CancelBtn.IsEnabled = true;
            LangCombo.IsEnabled = true;
            ShowError(string.Format(T("errFailed"), ex.Message));
        }
        finally
        {
            _installing = false;
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void PerformInstall(string targetDir, bool createDesktopShortcut, bool createStartMenuShortcut)
    {
        // 1. Stop any running TouchMeNot instances so binaries can be replaced cleanly
        foreach (var proc in Process.GetProcessesByName("TouchMeNot"))
        {
            try
            {
                proc.Kill();
                proc.WaitForExit(3000);
            }
            catch
            {
                // Ignore if already exited.
            }
            finally
            {
                proc.Dispose();
            }
        }

        // 2. Open embedded payload.zip
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName)
            ?? throw new InvalidOperationException(T("errNoPayload"));

        Directory.CreateDirectory(targetDir);

        // Remove portable flag if upgrading over a portable folder
        var portableFlag = Path.Combine(targetDir, "portable.mode");
        if (File.Exists(portableFlag))
        {
            File.Delete(portableFlag);
        }

        long totalBytes = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            var entries = archive.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
            var total = Math.Max(1, entries.Count);

            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var destPath = Path.GetFullPath(Path.Combine(targetDir, entry.FullName));
                if (!destPath.StartsWith(targetDir, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var destParent = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(destParent))
                {
                    Directory.CreateDirectory(destParent);
                }

                entry.ExtractToFile(destPath, overwrite: true);
                totalBytes += entry.Length;

                var pct = (int)Math.Round((i + 1) * 100.0 / total);
                Dispatcher.Invoke(() =>
                {
                    InstallProgress.Value = pct;
                    ProgressDetailText.Text = $"{pct}%";
                });
            }
        }

        var exePath = Path.Combine(targetDir, "TouchMeNot.exe");
        var iconPath = Path.Combine(targetDir, "Assets", "app.ico");
        if (!File.Exists(iconPath))
        {
            iconPath = exePath;
        }

        // 3. Create shortcuts according to user options
        var desktopShortcut = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            "TouchMeNot.lnk");

        if (createDesktopShortcut)
        {
            ShortcutHelper.CreateShortcut(desktopShortcut, exePath, targetDir, iconPath);
        }

        var startMenuDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            "TouchMeNot");
        var startMenuShortcut = Path.Combine(startMenuDir, "TouchMeNot.lnk");

        if (createStartMenuShortcut)
        {
            Directory.CreateDirectory(startMenuDir);
            ShortcutHelper.CreateShortcut(startMenuShortcut, exePath, targetDir, iconPath);
        }

        // 4. Write clean uninstaller script & register in Windows Installed Apps
        var uninstallScriptPath = Path.Combine(targetDir, "uninstall.ps1");
        WriteUninstallScript(uninstallScriptPath, targetDir, desktopShortcut, startMenuDir);
        RegisterUninstaller(targetDir, exePath, uninstallScriptPath, (int)Math.Max(1, totalBytes / 1024));
    }

    private void WriteUninstallScript(string scriptPath, string installDir, string desktopLnk, string startMenuDir)
    {
        var prompt = T("uninstallPrompt").Replace("'", "''");
        var done = T("uninstallDone").Replace("'", "''");
        var escInstall = installDir.Replace("'", "''");
        var escDesktop = desktopLnk.Replace("'", "''");
        var escStart = startMenuDir.Replace("'", "''");

        var script = $@"Add-Type -AssemblyName System.Windows.Forms
$res = [System.Windows.Forms.MessageBox]::Show('{prompt}', 'TouchMeNot', [System.Windows.Forms.MessageBoxButtons]::YesNo, [System.Windows.Forms.MessageBoxIcon]::Question)
if ($res -ne [System.Windows.Forms.DialogResult]::Yes) {{ exit 0 }}

Get-Process -Name 'TouchMeNot' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400

Remove-Item -LiteralPath '{escDesktop}' -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath '{escStart}' -Recurse -Force -ErrorAction SilentlyContinue
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'TouchMeNot' -ErrorAction SilentlyContinue
Remove-Item -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\TouchMeNot' -Recurse -Force -ErrorAction SilentlyContinue

[System.Windows.Forms.MessageBox]::Show('{done}', 'TouchMeNot', [System.Windows.Forms.MessageBoxButtons]::OK, [System.Windows.Forms.MessageBoxIcon]::Information) | Out-Null

Start-Process -FilePath 'cmd.exe' -ArgumentList '/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q ""{installDir}""' -WindowStyle Hidden
";
        File.WriteAllText(scriptPath, script, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static void RegisterUninstaller(string installDir, string exePath, string uninstallScriptPath, int estimatedSizeKb)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\TouchMeNot");
        if (key is null)
        {
            return;
        }

        key.SetValue("DisplayName", "TouchMeNot");
        key.SetValue("DisplayVersion", AppVersion);
        key.SetValue("Publisher", "ichiris");
        key.SetValue("URLInfoAbout", "https://github.com/ichiris/TouchMeNot");
        key.SetValue("InstallLocation", installDir);
        key.SetValue("DisplayIcon", $"{exePath},0");
        key.SetValue("UninstallString", $"powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"{uninstallScriptPath}\"");
        key.SetValue("EstimatedSize", estimatedSizeKb, RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }
}
