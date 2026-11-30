using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace GhostDpi
{
    /// <summary>
    /// A public resolver reachable on a non-standard port. GoodbyeDPI redirects
    /// the system's DNS queries there, which bypasses ISP DNS interception on port 53.
    /// </summary>
    internal sealed class DnsProvider
    {
        public DnsProvider(string id, string name, string v4Address, int v4Port, string v6Address, int v6Port)
        {
            Id = id;
            Name = name;
            V4Address = v4Address;
            V4Port = v4Port;
            V6Address = v6Address;
            V6Port = v6Port;
        }

        public string Id { get; }
        public string Name { get; }
        public string V4Address { get; }
        public int V4Port { get; }
        public string V6Address { get; }
        public int V6Port { get; }

        public IPEndPoint V4Endpoint => new IPEndPoint(IPAddress.Parse(V4Address), V4Port);

        public IPEndPoint V6Endpoint => V6Address == null ? null : new IPEndPoint(IPAddress.Parse(V6Address), V6Port);

        public override string ToString()
        {
            return Name;
        }
    }

    internal static class DnsCatalog
    {
        public const string Auto = "auto";
        public const string Off = "none";

        /// <summary>
        /// Order = auto-selection preference. Every IPv4 endpoint here was verified
        /// to answer on its alternate port; Yandex is the GoodbyeDPI-Turkey default.
        /// </summary>
        public static readonly IReadOnlyList<DnsProvider> Providers = new List<DnsProvider>
        {
            new DnsProvider("yandex", "Yandex", "77.88.8.8", 1253, "2a02:6b8::feed:0ff", 1253),
            new DnsProvider("opendns", "OpenDNS", "208.67.222.222", 5353, "2620:119:35::35", 5353),
            new DnsProvider("quad9", "Quad9", "9.9.9.9", 9953, "2620:fe::fe", 9953),
            new DnsProvider("adguard", "AdGuard", "94.140.14.140", 5353, "2a10:50c0::1:ff", 5353),
        }.AsReadOnly();

        /// <summary>Values offered in the settings window, in display order.</summary>
        public static readonly IReadOnlyList<string> Choices = new[] { Auto, "yandex", "opendns", "quad9", "adguard", Off };

        public static DnsProvider Default => Providers[0];

        public static DnsProvider Find(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }
            var trimmed = id.Trim();
            return Providers.FirstOrDefault(p => string.Equals(p.Id, trimmed, StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsValidChoice(string choice)
        {
            return string.Equals(choice, Auto, StringComparison.OrdinalIgnoreCase)
                || string.Equals(choice, Off, StringComparison.OrdinalIgnoreCase)
                || Find(choice) != null;
        }

        /// <summary>Lower-case valid choice; unknown values fall back to automatic.</summary>
        public static string NormalizeChoice(string choice)
        {
            return IsValidChoice(choice) ? choice.Trim().ToLowerInvariant() : Auto;
        }

        public static string ChoiceLabel(string choice)
        {
            var normalized = NormalizeChoice(choice);
            if (normalized == Auto)
            {
                return "Otomatik (önerilen)";
            }
            if (normalized == Off)
            {
                return "Kapalı (sistem DNS'i)";
            }
            return Find(normalized).Name;
        }
    }

    /// <summary>Which providers the service redirects IPv4 and IPv6 DNS to (null = not redirected).</summary>
    internal sealed class DnsSelection
    {
        public static readonly DnsSelection None = new DnsSelection(null, null);

        public DnsSelection(DnsProvider v4, DnsProvider v6)
        {
            V4 = v4;
            V6 = v6 != null && v6.V6Address != null ? v6 : null;
        }

        public DnsProvider V4 { get; }
        public DnsProvider V6 { get; }

        public bool IsNone => V4 == null && V6 == null;

        public static DnsSelection Of(DnsProvider provider)
        {
            return provider == null ? None : new DnsSelection(provider, provider);
        }

        /// <summary>Builds a selection from stored ids; unknown ids and "none" mean no redirect.</summary>
        public static DnsSelection FromIds(string v4Id, string v6Id)
        {
            return new DnsSelection(DnsCatalog.Find(v4Id), DnsCatalog.Find(v6Id));
        }

        public string Describe()
        {
            if (IsNone)
            {
                return "Kapalı";
            }
            if (V4 == null)
            {
                return V6.Name + " (yalnız IPv6)";
            }
            if (V6 == null || ReferenceEquals(V4, V6))
            {
                return V4.Name;
            }
            return V4.Name + " / IPv6: " + V6.Name;
        }

        public override string ToString()
        {
            return Describe();
        }
    }
}
