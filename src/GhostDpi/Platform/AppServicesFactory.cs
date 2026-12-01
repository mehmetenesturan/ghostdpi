using System;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GhostDpi
{
    internal static class AppServicesFactory
    {
        public static AppServices CreateDefault()
        {
            var installDir = Application.StartupPath;
            var control = new WindowsServiceControl(AppInfo.ServiceName, AppInfo.Title, AppInfo.ServiceDescription);
            var protection = new ServiceManager(control, installDir, flushDns: DnsCache.Flush);
            var connectivity = ConnectivityProber.CreateDefault(DnsCache.Flush);
            var dns = new DnsSelector(new UdpDnsClient(), NetworkInfo.HasGlobalIPv6);
            var conflicts = new ConflictDetector(new SystemInspector(), AppInfo.ServiceName, installDir);
            var services = new AppServices
            {
                Settings = Settings.Load(),
                Protection = protection,
                Connectivity = connectivity,
                Dns = dns,
                Discord = new DiscordDetector(),
                Conflicts = conflicts,
                Startup = StartupManager.CreateDefault(),
                NetworkFingerprint = NetworkInfo.Fingerprint,
                SanitizeReport = text => DiagnosticsReport.Sanitize(text, Environment.UserName,
                    Environment.MachineName, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
            };
            services.CollectDiagnostics = ct => DiagnosticsCollector.CollectAsync(services, installDir, ct);
            return services;
        }
    }

    internal static class DiagnosticsCollector
    {
        public static async Task<DiagnosticsData> CollectAsync(AppServices s, string installDir, CancellationToken ct)
        {
            var settings = s.Settings;
            var profile = settings.Profile;
            var data = new DiagnosticsData
            {
                AppVersion = AppInfo.Version,
                WindowsVersion = Environment.OSVersion.VersionString,
                Is64BitOs = Environment.Is64BitOperatingSystem,
                InstallDir = installDir,
                Profile = profile.Describe(),
                MethodVerified = settings.MethodVerified,
                Policy = Settings.PolicyName(settings.Policy),
                SelfHeal = settings.SelfHeal,
                LogTail = Logger.Tail(30),
            };

            await Task.Run(() =>
            {
                data.MissingFiles = s.Protection.MissingFiles(profile);
                data.ServiceState = s.Protection.State.ToString();
                data.ExpectedBinaryPath = s.Protection.ExpectedBinaryPath(profile);
                try
                {
                    var config = s.Protection.ReadConfig();
                    data.ServiceBinaryPath = config?.BinaryPath;
                    data.ServiceStartMode = config?.StartMode.ToString();
                }
                catch (ProtectionException ex)
                {
                    data.ServiceBinaryPath = "okunamadı: " + ex.Message;
                }
                data.WinDivertState = DescribeService("WinDivert");
                data.StartupTask = s.Startup != null && s.Startup.IsEnabled();
                data.HasIPv6 = NetworkInfo.HasGlobalIPv6();
                data.Conflicts = s.Conflicts?.Find() ?? new ConflictInfo[0];
            }, ct);

            var client = new UdpDnsClient();
            var answers = await Task.WhenAll(DnsCatalog.Providers.Select(async p =>
                p.Name + " " + (await client.AnswersAsync(p.V4Endpoint, "discord.com", TimeSpan.FromSeconds(2.5), ct)
                    ? "yanıt veriyor" : "YANIT YOK")));
            data.DnsProviders = answers;
            data.Baseline = await s.Connectivity.CheckBaselineAsync(ct);
            data.Targets = await s.Connectivity.CheckTargetsAsync(ct);
            return data;
        }

        private static string DescribeService(string name)
        {
            try
            {
                using (var controller = new ServiceController(name))
                {
                    return controller.Status + " / " + controller.StartType;
                }
            }
            catch (InvalidOperationException)
            {
                // WinDivert removes its driver service once nothing uses it
                return "yüklü değil (koruma kapalıyken normal)";
            }
        }
    }
}
