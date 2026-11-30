using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace GhostDpi
{
    internal sealed class DiagnosticsData
    {
        public string AppVersion;
        public string WindowsVersion;
        public bool Is64BitOs;
        public string InstallDir;
        public IReadOnlyList<string> MissingFiles = new string[0];
        public string ServiceState;
        public string ServiceBinaryPath;
        public string ServiceStartMode;
        public string ExpectedBinaryPath;
        public string WinDivertState;
        public string Profile;
        public bool MethodVerified;
        public string Policy;
        public bool SelfHeal;
        public bool StartupTask;
        public bool HasIPv6;
        public IReadOnlyList<string> DnsProviders = new string[0];
        public IReadOnlyList<ConflictInfo> Conflicts = new ConflictInfo[0];
        public ProbeSet Baseline;
        public ProbeSet Targets;
        public IReadOnlyList<string> LogTail = new string[0];
    }

    /// <summary>Plain-text report users can paste into an issue. Contains no personal data.</summary>
    internal static class DiagnosticsReport
    {
        public static string Render(DiagnosticsData d)
        {
            var b = new StringBuilder();
            b.AppendLine("GhostDPI tanılama raporu");
            b.AppendLine("========================");
            Line(b, "Sürüm", d.AppVersion);
            Line(b, "Windows", d.WindowsVersion + (d.Is64BitOs ? " (64 bit)" : " (32 bit)"));
            Line(b, "Kurulum", d.InstallDir);
            Line(b, "Eksik dosya", d.MissingFiles.Count == 0 ? "yok" : string.Join(", ", d.MissingFiles));
            b.AppendLine();
            Line(b, "Servis", d.ServiceState);
            Line(b, "Servis komutu", d.ServiceBinaryPath ?? "-");
            Line(b, "Beklenen komut", d.ExpectedBinaryPath ?? "-");
            Line(b, "Komut güncel", d.ServiceBinaryPath == null ? "-"
                : BinPathBuilder.Equivalent(d.ServiceBinaryPath, d.ExpectedBinaryPath) ? "evet" : "HAYIR");
            Line(b, "Başlangıç türü", d.ServiceStartMode ?? "-");
            Line(b, "WinDivert", d.WinDivertState);
            b.AppendLine();
            Line(b, "Profil", d.Profile);
            Line(b, "Yöntem doğrulandı", d.MethodVerified ? "evet" : "hayır");
            Line(b, "Başlatma", d.Policy);
            Line(b, "Kendini onarma", d.SelfHeal ? "açık" : "kapalı");
            Line(b, "Oturumla başlat", d.StartupTask ? "açık" : "kapalı");
            Line(b, "IPv6", d.HasIPv6 ? "var" : "yok");
            Line(b, "DNS sunucuları", d.DnsProviders.Count == 0 ? "-" : string.Join("; ", d.DnsProviders));
            Line(b, "Çakışan araç", d.Conflicts.Count == 0 ? "yok" : string.Join(", ", d.Conflicts));
            b.AppendLine();
            Line(b, "İnternet", d.Baseline == null ? "-" : (d.Baseline.Ok ? "var" : "YOK") + " - " + d.Baseline.Summary);
            Line(b, "Discord", d.Targets == null ? "-" : (d.Targets.Ok ? "açık" : "KAPALI") + " - " + d.Targets.Summary);
            b.AppendLine();
            b.AppendLine("Son günlük kayıtları:");
            foreach (var line in d.LogTail)
            {
                b.Append("  ").AppendLine(line);
            }
            return b.ToString();
        }

        /// <summary>Removes user name, machine name and profile path (they may appear in paths or errors).</summary>
        public static string Sanitize(string text, string userName, string machineName, string userProfile)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }
            var result = text;
            if (!string.IsNullOrEmpty(userProfile))
            {
                result = Regex.Replace(result, Regex.Escape(userProfile), "%USERPROFILE%", RegexOptions.IgnoreCase);
            }
            foreach (var pair in new[] { Tuple.Create(machineName, "%COMPUTERNAME%"), Tuple.Create(userName, "%USERNAME%") })
            {
                if (!string.IsNullOrEmpty(pair.Item1) && pair.Item1.Length >= 2)
                {
                    result = Regex.Replace(result, @"(?<![\p{L}\p{N}])" + Regex.Escape(pair.Item1) + @"(?![\p{L}\p{N}])",
                        pair.Item2, RegexOptions.IgnoreCase);
                }
            }
            // local IPv4/IPv6 addresses of this machine are not needed for support
            result = Regex.Replace(result, @"\b(10|192\.168|172\.(1[6-9]|2\d|3[01]))(\.\d{1,3}){2,3}\b", "<yerel-ip>");
            return result;
        }

        private static void Line(StringBuilder b, string label, string value)
        {
            b.Append(label.PadRight(18)).Append(": ").AppendLine(value ?? "-");
        }
    }

    /// <summary>
    /// Command-line self test: tries every method on this network and reports which work,
    /// then restores the service exactly as it was. Settings are not changed.
    /// </summary>
    internal static class SelfTest
    {
        public static async System.Threading.Tasks.Task<int> RunAsync(IProtection protection, IConnectivity net,
            IDnsSelector dnsSelector, Settings settings, System.IO.TextWriter output,
            Func<TimeSpan, System.Threading.CancellationToken, System.Threading.Tasks.Task> delay,
            System.Threading.CancellationToken ct)
        {
            output.WriteLine("GhostDPI " + AppInfo.Version + " kendi kendini test");
            output.WriteLine("Kapsam: " + (settings.GeneralMode ? "Tüm internet" : "Sadece Discord"));
            var snapshot = protection.Snapshot();
            var working = new List<string>();
            try
            {
                if (snapshot.Running)
                {
                    protection.Stop();
                }
                var baseline = await net.CheckBaselineAsync(ct);
                output.WriteLine("İnternet: " + (baseline.Ok ? "var" : "YOK") + " - " + baseline.Summary);
                if (!baseline.Ok)
                {
                    return 2;
                }
                var bare = await net.CheckTargetsAsync(ct);
                output.WriteLine("Korumasız Discord: " + (bare.Ok ? "açık (engel yok)" : "kapalı") + " - " + bare.Summary);

                var dns = await dnsSelector.SelectAsync(settings.DnsChoice, ct);
                output.WriteLine("DNS: " + dns.Describe());
                foreach (var round in dns.IsNone ? new[] { dns } : new[] { dns, DnsSelection.None })
                {
                    foreach (var method in MethodCatalog.OrderForTuning(null))
                    {
                        var profile = new ServiceProfile(method, settings.GeneralMode, round);
                        string line;
                        try
                        {
                            protection.Restart(profile, false);
                            await delay(TimeSpan.FromSeconds(1), ct);
                            var targets = await net.CheckTargetsAsync(ct);
                            line = (targets.Ok ? "OK      " : "BAŞARISIZ") + " - " + targets.Summary;
                            if (targets.Ok)
                            {
                                working.Add(profile.Describe());
                            }
                        }
                        catch (ProtectionException ex)
                        {
                            line = "HATA     - " + ex.Message;
                        }
                        output.WriteLine("  " + profile.Method.Name.PadRight(32) + " DNS " + round.Describe().PadRight(8) + " " + line);
                    }
                }
            }
            finally
            {
                protection.Restore(snapshot);
                output.WriteLine("Servis eski durumuna getirildi (" + (snapshot.Running ? "çalışıyor" : "durmuş") + ").");
            }
            output.WriteLine();
            output.WriteLine(working.Count == 0
                ? "Sonuç: çalışan yöntem yok"
                : "Sonuç: " + working.Count + " çalışan profil, ilki: " + working.First());
            return working.Count > 0 ? 0 : 1;
        }
    }
}
