using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace GhostDpi
{
    /// <summary>Everything that determines the service command line.</summary>
    internal sealed class ServiceProfile
    {
        public ServiceProfile(BypassMethod method, bool generalMode, DnsSelection dns)
        {
            Method = method ?? throw new ArgumentNullException(nameof(method));
            GeneralMode = generalMode;
            Dns = dns ?? DnsSelection.None;
        }

        public BypassMethod Method { get; }
        public bool GeneralMode { get; }
        public DnsSelection Dns { get; }

        public string ScopeName => GeneralMode ? "Tüm internet" : "Sadece Discord";

        public ServiceProfile WithMethod(BypassMethod method)
        {
            return new ServiceProfile(method, GeneralMode, Dns);
        }

        public ServiceProfile WithDns(DnsSelection dns)
        {
            return new ServiceProfile(Method, GeneralMode, dns);
        }

        public string Describe()
        {
            return Method.Name + " · " + ScopeName + " · DNS: " + Dns.Describe();
        }

        public override string ToString()
        {
            return Describe();
        }
    }

    /// <summary>Builds the goodbyedpi.exe service command line.</summary>
    internal static class BinPathBuilder
    {
        public const string ExeRelativePath = @"x86_64\goodbyedpi.exe";
        public const string BlacklistFileName = "discord-blacklist.txt";

        private static readonly Regex Whitespace = new Regex(@"\s+", RegexOptions.CultureInvariant);

        public static string Build(string installDir, ServiceProfile profile)
        {
            if (string.IsNullOrEmpty(installDir))
            {
                throw new ArgumentException("Kurulum klasörü boş olamaz.", nameof(installDir));
            }
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }

            var builder = new StringBuilder();
            builder.Append(Quote(Path.Combine(installDir, ExeRelativePath)));
            builder.Append(' ').Append(profile.Method.Args);
            if (!profile.GeneralMode)
            {
                builder.Append(" --blacklist ").Append(Quote(Path.Combine(installDir, BlacklistFileName)));
            }
            // goodbyedpi requires each --dns*-port to come after its --dns*-addr
            var v4 = profile.Dns.V4;
            if (v4 != null)
            {
                builder.Append(" --dns-addr ").Append(v4.V4Address)
                    .Append(" --dns-port ").Append(v4.V4Port);
            }
            var v6 = profile.Dns.V6;
            if (v6 != null)
            {
                builder.Append(" --dnsv6-addr ").Append(v6.V6Address)
                    .Append(" --dnsv6-port ").Append(v6.V6Port);
            }
            return builder.ToString();
        }

        /// <summary>True when two command lines are the same apart from case and spacing.</summary>
        public static bool Equivalent(string a, string b)
        {
            if (a == null || b == null)
            {
                return a == b;
            }
            return string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);
        }

        private static string Normalize(string commandLine)
        {
            return Whitespace.Replace(commandLine.Trim(), " ");
        }

        private static string Quote(string path)
        {
            return "\"" + path + "\"";
        }
    }
}
