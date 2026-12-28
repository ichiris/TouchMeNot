using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using TouchMeNot.Models;

namespace TouchMeNot.Services;

public sealed class AppDiscoveryService
{
    private static readonly HashSet<string> ExcludedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "touchmenot",
        "explorer",
        "dwm",
        "csrss",
        "winlogon",
        "lsass",
        "services",
        "svchost",
        "sihost",
        "ctfmon",
        "conhost",
        "taskhostw",
        "runtimebroker",
        "searchhost",
        "searchapp",
        "startmenuexperiencehost",
        "shellexperiencehost",
        "lockapp",
        "textinputhost",
        "systemsettingsbroker",
        "credentialuibroker",
        "pickerhost",
        "applicationframehost",
        "dllhost",
        "werfault",
        "smartscreen",
        "securityhealthsystray",
        "msedgewebview2"
    };

    private static readonly string[] ExcludedFileNameFragments =
    {
        "unins",
        "uninstall",
        "setup",
        "installer",
        "updater",
        "update",
        "crashhandler",
        "crashreporter",
        "redist",
        "vcredist",
        "helper"
    };

    public static bool IsProtectedSystemProcess(string? processName, string? exePath)
    {
        var name = !string.IsNullOrWhiteSpace(processName)
            ? Path.GetFileNameWithoutExtension(processName)
            : (!string.IsNullOrWhiteSpace(exePath) ? Path.GetFileNameWithoutExtension(exePath) : string.Empty);

        if (string.IsNullOrWhiteSpace(name))
        {
            return true;
        }

        if (ExcludedProcessNames.Contains(name))
        {
            return true;
        }

        var selfPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(selfPath) && !string.IsNullOrWhiteSpace(exePath))
        {
            if (string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public List<DiscoverableApp> GetRunningApps(IReadOnlyCollection<LockedAppEntry> existing)
    {
        var existingPaths = new HashSet<string>(
            existing.Select(x => NormalizePath(x.ExecutablePath)).Where(x => !string.IsNullOrEmpty(x)),
            StringComparer.OrdinalIgnoreCase);
        var existingNames = new HashSet<string>(
            existing.Select(x => x.ProcessName).Where(x => !string.IsNullOrEmpty(x)),
            StringComparer.OrdinalIgnoreCase);

        var discovered = new Dictionary<string, DiscoverableApp>(StringComparer.OrdinalIgnoreCase);
        var currentPid = (uint)Environment.ProcessId;

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsToolWindow(hwnd))
            {
                return true;
            }

            var title = NativeMethods.GetWindowTitle(hwnd);
            if (string.IsNullOrWhiteSpace(title))
            {
                return true;
            }

            var pid = NativeMethods.ResolveRealProcessId(hwnd);
            if (pid == 0 || pid == currentPid)
            {
                return true;
            }

            var exePath = NativeMethods.GetProcessExecutablePath(pid);
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                return true;
            }

            var processName = Path.GetFileNameWithoutExtension(exePath);
            if (IsProtectedSystemProcess(processName, exePath))
            {
                return true;
            }

            var normalized = NormalizePath(exePath);
            if (discovered.ContainsKey(normalized))
            {
                return true;
            }

            var displayName = ResolveFriendlyName(exePath, processName);
            discovered[normalized] = new DiscoverableApp
            {
                Name = displayName,
                ExecutablePath = exePath,
                ProcessName = processName,
                IconDataUrl = NativeMethods.ExtractIconDataUrl(exePath),
                IsRunning = true,
                AlreadyAdded = existingPaths.Contains(normalized) || existingNames.Contains(processName)
            };

            return true;
        }, IntPtr.Zero);

        return discovered.Values
            .OrderBy(a => a.AlreadyAdded)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public List<DiscoverableApp> GetInstalledApps(IReadOnlyCollection<LockedAppEntry> existing)
    {
        var runningSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    runningSet.Add(p.ProcessName);
                }
                finally
                {
                    p.Dispose();
                }
            }
        }
        catch
        {
            // Ignore process enumeration issues.
        }

        var existingPaths = new HashSet<string>(
            existing.Select(x => NormalizePath(x.ExecutablePath)).Where(x => !string.IsNullOrEmpty(x)),
            StringComparer.OrdinalIgnoreCase);
        var existingNames = new HashSet<string>(
            existing.Select(x => x.ProcessName).Where(x => !string.IsNullOrEmpty(x)),
            StringComparer.OrdinalIgnoreCase);

        var discovered = new Dictionary<string, DiscoverableApp>(StringComparer.OrdinalIgnoreCase);

        // 1. Scan Start Menu shortcuts (all users + current user)
        var shortcutRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };

        foreach (var root in shortcutRoots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            IEnumerable<string> links;
            try
            {
                links = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories);
            }
            catch
            {
                continue;
            }

            foreach (var lnk in links)
            {
                var target = NativeMethods.ResolveShortcutTarget(lnk);
                if (string.IsNullOrWhiteSpace(target)
                    || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    || !File.Exists(target))
                {
                    continue;
                }

                var shortcutName = Path.GetFileNameWithoutExtension(lnk);
                TryAddCandidate(discovered, target, shortcutName, runningSet, existingPaths, existingNames);
            }
        }

        // 2. Scan Uninstall registry keys for additional desktop apps
        ScanUninstallKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", discovered, runningSet, existingPaths, existingNames);
        ScanUninstallKey(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", discovered, runningSet, existingPaths, existingNames);
        ScanUninstallKey(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", discovered, runningSet, existingPaths, existingNames);

        return discovered.Values
            .OrderByDescending(a => a.IsRunning)
            .ThenBy(a => a.AlreadyAdded)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public DiscoverableApp? InspectExecutable(string exePath, IReadOnlyCollection<LockedAppEntry> existing)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return null;
        }

        var fullPath = Path.GetFullPath(exePath);
        var processName = Path.GetFileNameWithoutExtension(fullPath);
        if (IsProtectedSystemProcess(processName, fullPath))
        {
            return null;
        }

        var normalized = NormalizePath(fullPath);
        var alreadyAdded = existing.Any(x =>
            string.Equals(NormalizePath(x.ExecutablePath), normalized, StringComparison.OrdinalIgnoreCase)
            || string.Equals(x.ProcessName, processName, StringComparison.OrdinalIgnoreCase));

        return new DiscoverableApp
        {
            Name = ResolveFriendlyName(fullPath, processName),
            ExecutablePath = fullPath,
            ProcessName = processName,
            IconDataUrl = NativeMethods.ExtractIconDataUrl(fullPath),
            IsRunning = false,
            AlreadyAdded = alreadyAdded
        };
    }

    private static void ScanUninstallKey(
        RegistryKey root,
        string subKeyPath,
        Dictionary<string, DiscoverableApp> discovered,
        HashSet<string> runningSet,
        HashSet<string> existingPaths,
        HashSet<string> existingNames)
    {
        try
        {
            using var key = root.OpenSubKey(subKeyPath, writable: false);
            if (key is null)
            {
                return;
            }

            foreach (var name in key.GetSubKeyNames())
            {
                try
                {
                    using var sub = key.OpenSubKey(name, writable: false);
                    if (sub is null)
                    {
                        continue;
                    }

                    var displayName = sub.GetValue("DisplayName") as string;
                    var displayIcon = sub.GetValue("DisplayIcon") as string;
                    if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(displayIcon))
                    {
                        continue;
                    }

                    var exePath = ExtractExeFromDisplayIcon(displayIcon);
                    if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                    {
                        continue;
                    }

                    TryAddCandidate(discovered, exePath, displayName, runningSet, existingPaths, existingNames);
                }
                catch
                {
                    // Skip unreadable entry.
                }
            }
        }
        catch
        {
            // Skip unreadable registry branch.
        }
    }

    private static void TryAddCandidate(
        Dictionary<string, DiscoverableApp> discovered,
        string exePath,
        string? preferredName,
        HashSet<string> runningSet,
        HashSet<string> existingPaths,
        HashSet<string> existingNames)
    {
        var normalized = NormalizePath(exePath);
        if (string.IsNullOrEmpty(normalized) || discovered.ContainsKey(normalized))
        {
            return;
        }

        var fileName = Path.GetFileNameWithoutExtension(exePath);
        if (IsProtectedSystemProcess(fileName, exePath))
        {
            return;
        }

        if (IsInstallerOrHelper(fileName, preferredName))
        {
            return;
        }

        var name = !string.IsNullOrWhiteSpace(preferredName)
            ? CleanDisplayName(preferredName)
            : ResolveFriendlyName(exePath, fileName);

        if (string.IsNullOrWhiteSpace(name))
        {
            name = fileName;
        }

        discovered[normalized] = new DiscoverableApp
        {
            Name = name,
            ExecutablePath = Path.GetFullPath(exePath),
            ProcessName = fileName,
            IconDataUrl = NativeMethods.ExtractIconDataUrl(exePath),
            IsRunning = runningSet.Contains(fileName),
            AlreadyAdded = existingPaths.Contains(normalized) || existingNames.Contains(fileName)
        };
    }

    private static bool IsInstallerOrHelper(string fileName, string? displayName)
    {
        foreach (var frag in ExcludedFileNameFragments)
        {
            if (fileName.Contains(frag, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (!string.IsNullOrWhiteSpace(displayName))
        {
            if (displayName.Contains("卸载", StringComparison.OrdinalIgnoreCase)
                || displayName.Contains("Uninstall", StringComparison.OrdinalIgnoreCase)
                || displayName.Contains("Redistributable", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ExtractExeFromDisplayIcon(string displayIcon)
    {
        var cleaned = displayIcon.Trim();
        var commaIdx = cleaned.LastIndexOf(',');
        if (commaIdx > 0)
        {
            cleaned = cleaned[..commaIdx];
        }

        cleaned = cleaned.Trim().Trim('"');
        if (cleaned.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return cleaned;
        }

        return null;
    }

    private static string ResolveFriendlyName(string exePath, string fallbackProcessName)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exePath);
            if (!string.IsNullOrWhiteSpace(info.FileDescription))
            {
                return CleanDisplayName(info.FileDescription);
            }

            if (!string.IsNullOrWhiteSpace(info.ProductName))
            {
                return CleanDisplayName(info.ProductName);
            }
        }
        catch
        {
            // Ignore version info errors.
        }

        return fallbackProcessName;
    }

    private static string CleanDisplayName(string raw)
    {
        return raw.Trim();
    }

    public static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        try
        {
            return Path.GetFullPath(path).TrimEnd('\\').ToLowerInvariant();
        }
        catch
        {
            return path.Trim().ToLowerInvariant();
        }
    }
}
