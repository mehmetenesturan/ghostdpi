using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Windows.Forms;

namespace GhostDpi
{
    internal enum SvcState
    {
        NotInstalled,
        Running,
        Stopped,
        Busy,
    }

    /// <summary>Manages the GhostDPI Windows service (wrapper around goodbyedpi.exe).</summary>
    internal static class ServiceManager
    {
        public const string ServiceName = "GhostDPI";
        private const int WaitSeconds = 15;

        /// <summary>DPI bypass methods; same order as shown in the UI.</summary>
        public static readonly string[] MethodNames =
        {
            "Standart - TTL 5",
            "Auto-TTL",
            "Wrong-SEQ (Superonline)",
            "Agresif (eski yöntem)",
        };

        private static readonly string[] MethodArgs =
        {
            "-5 --set-ttl 5",
            "-5",
            "-6",
            "-4 --set-ttl 5",
        };

        public static SvcState QueryState()
        {
            var installed = ServiceController.GetServices()
                .Any(s => s.ServiceName.Equals(ServiceName, StringComparison.OrdinalIgnoreCase));
            if (!installed)
            {
                return SvcState.NotInstalled;
            }

            using (var sc = new ServiceController(ServiceName))
            {
                switch (sc.Status)
                {
                    case ServiceControllerStatus.Running:
                        return SvcState.Running;
                    case ServiceControllerStatus.Stopped:
                        return SvcState.Stopped;
                    default:
                        return SvcState.Busy;
                }
            }
        }

        public static void Start()
        {
            using (var sc = new ServiceController(ServiceName))
            {
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(WaitSeconds));
            }
            FlushDns();
            Logger.Append("service started");
        }

        public static void Stop()
        {
            using (var sc = new ServiceController(ServiceName))
            {
                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(WaitSeconds));
            }
            Logger.Append("service stopped");
        }

        public static void Install(bool generalMode, int methodIndex)
        {
            RunSc("create " + ServiceName + " binPath= "
                + QuoteForSc(BuildBinPath(generalMode, methodIndex)) + " start= demand");
            RunSc("description " + ServiceName + " \"GhostDPI - DPI bypass servisi\"");
            Logger.Append("service installed: " + MethodNames[SafeIndex(methodIndex)]
                + (generalMode ? " / general mode" : " / discord mode"));
        }

        public static void Reconfigure(bool generalMode, int methodIndex)
        {
            RunSc("config " + ServiceName + " binPath= "
                + QuoteForSc(BuildBinPath(generalMode, methodIndex)));
            Logger.Append("service reconfigured: " + MethodNames[SafeIndex(methodIndex)]
                + (generalMode ? " / general mode" : " / discord mode"));
        }

        public static void Remove()
        {
            if (QueryState() == SvcState.Running)
            {
                Stop();
            }
            RunSc("delete " + ServiceName);
            Logger.Append("service removed");
        }

        private static int SafeIndex(int methodIndex)
        {
            return methodIndex >= 0 && methodIndex < MethodArgs.Length ? methodIndex : 0;
        }

        private static string BuildBinPath(bool generalMode, int methodIndex)
        {
            methodIndex = SafeIndex(methodIndex);
            var appDir = Application.StartupPath;
            var exe = Path.Combine(appDir, "x86_64", "goodbyedpi.exe");
            var args = MethodArgs[methodIndex];
            if (!generalMode)
            {
                var blacklist = Path.Combine(appDir, "discord-blacklist.txt");
                args += " --blacklist \"" + blacklist + "\"";
            }
            args += " --dns-addr 77.88.8.8 --dns-port 1253"
                + " --dnsv6-addr 2a02:6b8::feed:0ff --dnsv6-port 1253";
            return "\"" + exe + "\" " + args;
        }

        private static string QuoteForSc(string binPath)
        {
            return "\"" + binPath.Replace("\"", "\\\"") + "\"";
        }

        private static void RunSc(string arguments)
        {
            var exitCode = ProcessRunner.RunHidden("sc.exe", arguments);
            if (exitCode != 0)
            {
                throw new InvalidOperationException(
                    "sc.exe returned exit code " + exitCode + " (" + arguments.Split(' ')[0] + ")");
            }
        }

        private static void FlushDns()
        {
            ProcessRunner.RunHidden("ipconfig.exe", "/flushdns");
        }
    }

    /// <summary>Runs an external command with a hidden window.</summary>
    internal static class ProcessRunner
    {
        public static int RunHidden(string fileName, string arguments)
        {
            var info = new ProcessStartInfo(fileName, arguments)
            {
                WindowStyle = ProcessWindowStyle.Hidden,
                CreateNoWindow = true,
                UseShellExecute = false,
            };
            using (var proc = Process.Start(info))
            {
                proc.WaitForExit();
                return proc.ExitCode;
            }
        }
    }
}
