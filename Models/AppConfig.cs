namespace TouchMeNot.Models;

public sealed class AppConfig
{
    public string? PasswordHash { get; set; }
    public string? PasswordSalt { get; set; }
    public int PasswordIterations { get; set; } = 210_000;

    public bool ProtectionEnabled { get; set; } = true;
    public bool WindowsHelloEnabled { get; set; } = false;
    public bool AutoPromptWindowsHello { get; set; } = true;
    public bool PhoneUnlockEnabled { get; set; } = false;

    /// <summary>
    /// One of: "on_close", "immediate", "1m", "5m", "15m"
    /// </summary>
    public string RelockPolicy { get; set; } = "on_close";

    public bool UnlockAllTogether { get; set; } = true;
    public bool RelockOnSessionLock { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool ProtectSelf { get; set; } = true;

    /// <summary>
    /// One of: "light", "dark", "catppuccin-latte", "catppuccin-frappe",
    /// "catppuccin-macchiato", "catppuccin-mocha", "citrus-light", "citrus-dark",
    /// "tokyo-night", "rose-pine"
    /// </summary>
    public string Theme { get; set; } = "light";

    /// <summary>
    /// One of: "zh-CN", "zh-TW", "en", "ja"
    /// </summary>
    public string Language { get; set; } = "zh-CN";

    public List<LockedAppEntry> LockedApps { get; set; } = new();
}
