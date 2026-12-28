using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Security.Credentials.UI;
using WinRT;

namespace TouchMeNot.Services;

public sealed record WindowsHelloStatus(bool IsAvailable, string Code, string Label);

public sealed record WindowsHelloResult(bool Success, string Code, string Message);

public sealed class WindowsHelloService
{
    public async Task<WindowsHelloStatus> GetAvailabilityAsync(string? language = null)
    {
        try
        {
            var availability = await UserConsentVerifier.CheckAvailabilityAsync();
            return availability switch
            {
                UserConsentVerifierAvailability.Available =>
                    new WindowsHelloStatus(true, "available", Localizer.Get(language, "hello.status.available")),
                UserConsentVerifierAvailability.DeviceNotPresent =>
                    new WindowsHelloStatus(false, "device_not_present", Localizer.Get(language, "hello.status.device_not_present")),
                UserConsentVerifierAvailability.NotConfiguredForUser =>
                    new WindowsHelloStatus(false, "not_configured", Localizer.Get(language, "hello.status.not_configured")),
                UserConsentVerifierAvailability.DisabledByPolicy =>
                    new WindowsHelloStatus(false, "disabled_by_policy", Localizer.Get(language, "hello.status.disabled_by_policy")),
                UserConsentVerifierAvailability.DeviceBusy =>
                    new WindowsHelloStatus(false, "device_busy", Localizer.Get(language, "hello.status.device_busy")),
                _ =>
                    new WindowsHelloStatus(false, "unknown", Localizer.Get(language, "hello.status.unknown"))
            };
        }
        catch
        {
            return new WindowsHelloStatus(false, "unavailable", Localizer.Get(language, "hello.status.unavailable"));
        }
    }

    public async Task<WindowsHelloResult> VerifyAsync(IntPtr ownerHwnd, string promptMessage, string? language = null)
    {
        try
        {
            UserConsentVerificationResult result;

            if (ownerHwnd != IntPtr.Zero)
            {
                try
                {
                    result = await RequestVerificationForWindowAsync(ownerHwnd, promptMessage);
                }
                catch
                {
                    result = await UserConsentVerifier.RequestVerificationAsync(promptMessage);
                }
            }
            else
            {
                result = await UserConsentVerifier.RequestVerificationAsync(promptMessage);
            }

            return result switch
            {
                UserConsentVerificationResult.Verified =>
                    new WindowsHelloResult(true, "verified", Localizer.Get(language, "hello.result.verified")),
                UserConsentVerificationResult.Canceled =>
                    new WindowsHelloResult(false, "canceled", Localizer.Get(language, "hello.result.canceled")),
                UserConsentVerificationResult.DeviceNotPresent =>
                    new WindowsHelloResult(false, "device_not_present", Localizer.Get(language, "hello.result.device_not_present")),
                UserConsentVerificationResult.NotConfiguredForUser =>
                    new WindowsHelloResult(false, "not_configured", Localizer.Get(language, "hello.result.not_configured")),
                UserConsentVerificationResult.DisabledByPolicy =>
                    new WindowsHelloResult(false, "disabled_by_policy", Localizer.Get(language, "hello.result.disabled_by_policy")),
                UserConsentVerificationResult.DeviceBusy =>
                    new WindowsHelloResult(false, "device_busy", Localizer.Get(language, "hello.result.device_busy")),
                UserConsentVerificationResult.RetriesExhausted =>
                    new WindowsHelloResult(false, "retries_exhausted", Localizer.Get(language, "hello.result.retries_exhausted")),
                _ =>
                    new WindowsHelloResult(false, "failed", Localizer.Get(language, "hello.result.failed"))
            };
        }
        catch (Exception ex)
        {
            return new WindowsHelloResult(false, "error", Localizer.Format(language, "hello.result.error", ex.Message));
        }
    }

    private static async Task<UserConsentVerificationResult> RequestVerificationForWindowAsync(
        IntPtr hwnd,
        string message)
    {
        var factory = ActivationFactory.Get(
            "Windows.Security.Credentials.UI.UserConsentVerifier",
            typeof(IUserConsentVerifierInterop).GUID);

        try
        {
            var asyncOpPtr = InvokeRequestForWindow(factory.ThisPtr, hwnd, message);
            var asyncOp = MarshalInterface<IAsyncOperation<UserConsentVerificationResult>>.FromAbi(asyncOpPtr);
            if (asyncOpPtr != IntPtr.Zero)
            {
                Marshal.Release(asyncOpPtr);
            }

            if (asyncOp is null)
            {
                throw new InvalidOperationException("Failed to create Windows Hello verification operation.");
            }

            return await asyncOp;
        }
        finally
        {
            factory.Dispose();
        }
    }

    [Guid("39E050C3-4E74-441A-8DC0-B81104DF949C")]
    private interface IUserConsentVerifierInterop
    {
    }

    // IUserConsentVerifierInterop inherits IInspectable (6 vtable slots: QI, AddRef, Release, GetIids, GetRuntimeClassName, GetTrustLevel).
    // Slot 6 = RequestVerificationForWindowAsync(HWND appWindow, HSTRING message, REFIID riid, void** asyncOperation)
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int RequestVerificationForWindowDelegate(
        IntPtr thisPtr,
        IntPtr appWindow,
        IntPtr messageHString,
        ref Guid riid,
        out IntPtr asyncOperation);

    private static IntPtr InvokeRequestForWindow(IntPtr interopPtr, IntPtr hwnd, string message)
    {
        var vtable = Marshal.ReadIntPtr(interopPtr);
        var methodPtr = Marshal.ReadIntPtr(vtable, 6 * IntPtr.Size);
        var fn = Marshal.GetDelegateForFunctionPointer<RequestVerificationForWindowDelegate>(methodPtr);

        var hstring = MarshalString.FromManaged(message);
        try
        {
            // IID of IAsyncOperation<UserConsentVerificationResult>
            var riid = GuidGenerator.GetIID(typeof(IAsyncOperation<UserConsentVerificationResult>));
            var hr = fn(interopPtr, hwnd, hstring, ref riid, out var asyncOpPtr);
            Marshal.ThrowExceptionForHR(hr);
            return asyncOpPtr;
        }
        finally
        {
            MarshalString.DisposeAbi(hstring);
        }
    }
}
