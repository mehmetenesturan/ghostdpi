using System;
using System.Threading.Tasks;

namespace GhostDpi
{
    /// <summary>Applies bypass methods and auto-detects a working one.</summary>
    internal static class Tuner
    {
        private const int SettleDelayMs = 1500;

        /// <summary>Installs/configures the service with the given method and starts it.</summary>
        public static void ApplyMethodAndStart(bool generalMode, int methodIndex)
        {
            var state = ServiceManager.QueryState();
            if (state == SvcState.Running)
            {
                ServiceManager.Stop();
            }
            if (state == SvcState.NotInstalled)
            {
                ServiceManager.Install(generalMode, methodIndex);
            }
            else
            {
                ServiceManager.Reconfigure(generalMode, methodIndex);
            }
            ServiceManager.Start();
        }

        /// <summary>Reconfigures the installed service; restarts it if it was running.</summary>
        public static void Reapply(bool generalMode, int methodIndex)
        {
            var state = ServiceManager.QueryState();
            if (state == SvcState.NotInstalled)
            {
                return;
            }
            var wasRunning = state == SvcState.Running;
            if (wasRunning)
            {
                ServiceManager.Stop();
            }
            ServiceManager.Reconfigure(generalMode, methodIndex);
            if (wasRunning)
            {
                ServiceManager.Start();
            }
        }

        /// <summary>
        /// Tries each method in order; returns the index of the first method
        /// with which discord.com is reachable, or -1 if none work.
        /// </summary>
        public static async Task<int> TryEachMethodAsync(bool generalMode, Action<int, string> progress)
        {
            for (var i = 0; i < ServiceManager.MethodNames.Length; i++)
            {
                progress(i, ServiceManager.MethodNames[i]);
                var index = i;
                await Task.Run(() => ApplyMethodAndStart(generalMode, index));
                await Task.Delay(SettleDelayMs);
                var reachable = await Task.Run(() => NetCheck.DiscordReachable());
                Logger.Append("auto-tune: " + ServiceManager.MethodNames[i]
                    + " -> " + (reachable ? "OK" : "failed"));
                if (reachable)
                {
                    return i;
                }
            }
            return -1;
        }
    }
}
