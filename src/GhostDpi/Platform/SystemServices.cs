using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

namespace GhostDpi
{
    internal interface IDiscordDetector
    {
        bool IsRunning();
    }

    internal sealed class DiscordDetector : IDiscordDetector
    {
        internal static readonly string[] ProcessNames =
        {
            "Discord", "DiscordPTB", "DiscordCanary", "DiscordDevelopment",
        };

        public bool IsRunning()
        {
            foreach (var name in ProcessNames)
            {
                var processes = Process.GetProcessesByName(name);
                foreach (var process in processes)
                {
                    process.Dispose();
                }
                if (processes.Length > 0)
                {
                    return true;
                }
            }
            return false;
        }
    }

    internal static class DnsCache
    {
        [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
        private static extern uint DnsFlushResolverCacheNative();

        /// <summary>Forget cached (possibly hijacked) answers so the next lookup goes through the redirect.</summary>
        public static void Flush()
        {
            try
            {
                if (DnsFlushResolverCacheNative() != 0)
                {
                    return;
                }
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException)
            {
                // fall back to ipconfig
            }
            try
            {
                using (var process = Process.Start(new ProcessStartInfo("ipconfig.exe", "/flushdns")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden,
                }))
                {
                    process?.WaitForExit(5000);
                }
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                Logger.Error("flush dns", ex);
            }
        }
    }

    internal static class NetworkInfo
    {
        /// <summary>
        /// Identifies the current network by its default gateways. NetworkAddressChanged also fires
        /// for IPv6 address rotation, DHCP renewals and gateway-less virtual adapters (WSL, Hyper-V);
        /// those leave this value unchanged, a real switch (Wi-Fi, cable, VPN, hotspot) changes it.
        /// </summary>
        public static string Fingerprint()
        {
            try
            {
                var gateways = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(n => n.GetIPProperties().GatewayAddresses.Select(g => n.Id + "/" + g.Address))
                    .OrderBy(x => x, StringComparer.Ordinal);
                return string.Join("|", gateways);
            }
            catch (NetworkInformationException)
            {
                return null;
            }
        }

        /// <summary>True when some interface that is up has a global (routable) IPv6 address.</summary>
        public static bool HasGlobalIPv6()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                        && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                    .Any(a => a.Address.AddressFamily == AddressFamily.InterNetworkV6
                        && !a.Address.IsIPv6LinkLocal
                        && !a.Address.IsIPv6SiteLocal
                        && !a.Address.IsIPv6Teredo
                        && (a.Address.GetAddressBytes()[0] & 0xE0) == 0x20); // 2000::/3
            }
            catch (NetworkInformationException)
            {
                return false;
            }
        }
    }

    /// <summary>Opens links in the user's (non-elevated) browser.</summary>
    internal static class Shell
    {
        /// <summary>
        /// The app runs elevated; Process.Start(url) would start the browser as administrator.
        /// explorer.exe hands the URL to the user's shell instead.
        /// </summary>
        public static bool OpenTrustedUrl(string url)
        {
            if (!UpdateChecker.IsTrustedReleaseUrl(url) && !string.Equals(url, AppInfo.RepoUrl, StringComparison.Ordinal))
            {
                Logger.Append("blocked url: " + url);
                return false;
            }
            try
            {
                using (Process.Start(new ProcessStartInfo("explorer.exe", "\"" + url + "\"") { UseShellExecute = false }))
                {
                }
                return true;
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                Logger.Error("open url", ex);
                return false;
            }
        }

        public static void OpenInNotepad(string path)
        {
            try
            {
                using (Process.Start(new ProcessStartInfo("notepad.exe", "\"" + path + "\"") { UseShellExecute = false }))
                {
                }
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                Logger.Error("open notepad", ex);
            }
        }
    }

    /// <summary>
    /// One panel per session. A second launch asks the first one to show its window and exits.
    /// </summary>
    internal sealed class SingleInstance : IDisposable
    {
        private readonly Mutex _mutex;
        private readonly EventWaitHandle _showEvent;
        private readonly bool _owned;
        private RegisteredWaitHandle _registration;

        public SingleInstance(string name)
        {
            _mutex = new Mutex(true, name, out _owned);
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-show");
        }

        public bool IsFirst => _owned;

        /// <summary>Called on a thread-pool thread whenever another instance asks to show the window.</summary>
        public void ListenForShowRequests(Action onShow)
        {
            _registration = ThreadPool.RegisterWaitForSingleObject(_showEvent, (state, timedOut) => onShow(),
                null, Timeout.Infinite, false);
        }

        public void SignalFirstInstance()
        {
            _showEvent.Set();
        }

        public void Dispose()
        {
            _registration?.Unregister(null);
            if (_owned)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                    // released by another thread already
                }
            }
            _mutex.Dispose();
            _showEvent.Dispose();
        }
    }
}
