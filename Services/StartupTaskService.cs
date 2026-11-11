using System;
using System.Threading.Tasks;
using Windows.ApplicationModel;

namespace AnchorWindows.Services;

/// <summary>
/// Startup control for the packaged (MSIX) build. Packaged apps cannot rely on
/// HKCU\...\CurrentVersion\Run, so the startup task declared in
/// Package.appxmanifest is the supported mechanism.
/// </summary>
internal static class StartupTaskService
{
    public const string TaskId = "AnchorStartup";

    public static async Task<bool> IsEnabledAsync()
    {
        try
        {
            var task = await StartupTask.GetAsync(TaskId);
            return task.State == StartupTaskState.Enabled;
        }
        catch (Exception ex)
        {
            App.Log($"startup task read failed: {ex.Message}");
            return false;
        }
    }

    public static async Task<bool> SetEnabledAsync(bool enable)
    {
        try
        {
            var task = await StartupTask.GetAsync(TaskId);

            if (!enable)
            {
                if (task.State == StartupTaskState.Enabled)
                {
                    task.Disable();
                }
                return true;
            }

            if (task.State == StartupTaskState.Enabled)
            {
                return true;
            }

            // DisabledByUser / DisabledByPolicy cannot be re-enabled from code;
            // the user has to do it in Settings -> Apps -> Startup.
            if (task.State is StartupTaskState.DisabledByUser or StartupTaskState.DisabledByPolicy)
            {
                return false;
            }

            var result = await task.RequestEnableAsync();
            return result == StartupTaskState.Enabled;
        }
        catch (Exception ex)
        {
            App.Log($"startup task write failed: {ex.Message}");
            return false;
        }
    }
}
