namespace TouchMeNot.Models;

public sealed class LockedAppEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public DateTime AddedAtUtc { get; set; } = DateTime.UtcNow;
}
