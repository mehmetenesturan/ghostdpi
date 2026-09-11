using System.Windows.Forms;

namespace GhostDpi
{
    /// <summary>
    /// Run-at-startup handling. A scheduled task is used (instead of a registry
    /// Run entry) because the app requires admin; a /RL HIGHEST task starts
    /// without a UAC prompt.
    /// </summary>
    internal static class StartupManager
    {
        private const string TaskName = "GhostDPI-Startup";

        public static bool IsEnabled()
        {
            return ProcessRunner.RunHidden("schtasks.exe", "/Query /TN \"" + TaskName + "\"") == 0;
        }

        public static void Enable()
        {
            var exe = Application.ExecutablePath;
            var action = "\\\"" + exe + "\\\" --tray";
            ProcessRunner.RunHidden("schtasks.exe",
                "/Create /TN \"" + TaskName + "\" /TR \"" + action + "\""
                + " /SC ONLOGON /RL HIGHEST /F");
        }

        public static void Disable()
        {
            ProcessRunner.RunHidden("schtasks.exe", "/Delete /TN \"" + TaskName + "\" /F");
        }
    }
}
