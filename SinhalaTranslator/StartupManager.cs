using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace SinhalaTranslator;

/// <summary>
/// Turns "start when I sign in to Windows" on and off.
/// The Microsoft Store version uses the startup task declared in its package manifest;
/// a plain .exe uses the per-user Run key in the registry.
/// </summary>
public static class StartupManager
{
    private const string TaskId = "SinhalaTranslatorStartup";     // must match AppxManifest.xml
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "SinhalaScreenTranslator";

    private const string BackgroundArg = "--background";

    /// <summary>
    /// True when Windows started the app at sign-in, so it should wait in the tray instead of opening the dashboard.
    /// </summary>
    public static bool WasStartedAtSignIn(string[] args)
    {
        if (args.Any(a => string.Equals(a, BackgroundArg, StringComparison.OrdinalIgnoreCase))) return true;
        if (!IsPackaged) return false;
        try
        {
            return AppInstance.GetActivatedEventArgs()?.Kind == Windows.ApplicationModel.Activation.ActivationKind.StartupTask;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>True when the app was installed as a package (Microsoft Store / MSIX).</summary>
    public static bool IsPackaged { get; } = DetectPackaged();

    public static async Task<bool> IsEnabledAsync()
    {
        try
        {
            if (IsPackaged)
            {
                var task = await StartupTask.GetAsync(TaskId);
                return task.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            }

            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is string;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Returns the state afterwards. It can stay off when the user (or their school) has switched
    /// the app off in Windows' own Startup settings; only they can switch it back on there.
    /// </summary>
    public static async Task<bool> SetEnabledAsync(bool enabled)
    {
        try
        {
            if (IsPackaged)
            {
                var task = await StartupTask.GetAsync(TaskId);
                if (enabled)
                {
                    var state = await task.RequestEnableAsync();
                    return state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
                }
                task.Disable();
                return false;
            }

            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe)) return false;
                key.SetValue(RunValue, $"\"{exe}\" {BackgroundArg}");
                return true;
            }
            key.DeleteValue(RunValue, throwOnMissingValue: false);
            return false;
        }
        catch (Exception)
        {
            return await IsEnabledAsync();
        }
    }

    private static bool DetectPackaged()
    {
        const int AppModelErrorNoPackage = 15700;
        try
        {
            var length = 0;
            return GetCurrentPackageFullName(ref length, IntPtr.Zero) != AppModelErrorNoPackage;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, IntPtr packageFullName);
}
