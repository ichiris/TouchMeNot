using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace TouchMeNot.Services;

public sealed record PhoneUnlockResult(bool Success, string Code, string Message);

/// <summary>
/// Asks a paired phone for a fingerprint / face check through the HelloBridge service
/// (https://github.com/yytw21/HelloBridge). Only a yes/no answer crosses the pipe.
/// </summary>
public sealed class PhoneUnlockService
{
    private const string DefaultPipeName = "HelloBridgeService";
    private const int ConnectTimeoutMs = 1000;
    private const int PhoneTimeoutSeconds = 30;

    private readonly string _pipeName;
    private readonly bool _requireSystemSession;

    public PhoneUnlockService()
        : this(DefaultPipeName, requireSystemSession: true)
    {
    }

    /// <summary>For tests, which cannot run a server in session 0.</summary>
    internal PhoneUnlockService(string pipeName, bool requireSystemSession)
    {
        _pipeName = pipeName;
        _requireSystemSession = requireSystemSession;
    }

    /// <summary>Whether the HelloBridge service is running. Does not wait when it is not.</summary>
    public bool IsAvailable()
    {
        try
        {
            return Directory.EnumerateFiles(@"\\.\pipe\")
                .Any(p => string.Equals(Path.GetFileName(p), _pipeName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    public async Task<PhoneUnlockResult> VerifyAsync(string actionName, string language, CancellationToken cancellationToken = default)
    {
        PhoneUnlockResult Result(bool success, string code) =>
            new(success, code, Localizer.Get(language, $"phone.result.{code}"));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(PhoneTimeoutSeconds + 5));

        try
        {
            using var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(ConnectTimeoutMs, timeout.Token);

            // Any program can create a pipe with this name, but only services run in session 0.
            if (_requireSystemSession
                && (!GetNamedPipeServerSessionId(pipe.SafePipeHandle, out var sessionId) || sessionId != 0))
            {
                return Result(false, "untrusted");
            }

            var request = JsonSerializer.Serialize(new
            {
                cmd = "verify_action",
                action_name = actionName,
                timeout_secs = PhoneTimeoutSeconds
            });
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(request + "\n"), timeout.Token);

            using var reader = new StreamReader(pipe, Encoding.UTF8);
            var line = await reader.ReadLineAsync(timeout.Token);
            if (string.IsNullOrEmpty(line))
            {
                return Result(false, "error");
            }

            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.TryGetProperty("approved", out var approved) && approved.ValueKind == JsonValueKind.True)
            {
                return Result(true, "verified");
            }

            return Result(false, root.GetProperty("status").GetString() switch
            {
                "denied" => "denied",
                "not_configured" => "not_configured",
                // Older HelloBridge versions reject the request as unknown.
                "error" => "unsupported",
                _ => "error"
            });
        }
        catch (OperationCanceledException)
        {
            return Result(false, cancellationToken.IsCancellationRequested ? "canceled" : "denied");
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return Result(false, "unavailable");
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return Result(false, "error");
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerSessionId(SafePipeHandle pipe, out uint serverSessionId);
}
