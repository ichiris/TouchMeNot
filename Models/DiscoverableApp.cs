namespace TouchMeNot.Models;

public sealed class DiscoverableApp
{
    public string Name { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string? IconDataUrl { get; set; }
    public bool IsRunning { get; set; }
    public bool AlreadyAdded { get; set; }
}
