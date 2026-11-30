using System;
using System.Collections.Generic;
using System.Linq;

namespace GhostDpi
{
    /// <summary>A GoodbyeDPI argument preset.</summary>
    internal sealed class BypassMethod
    {
        public BypassMethod(string id, string name, string args, int legacyIndex, string hint)
        {
            Id = id;
            Name = name;
            Args = args;
            LegacyIndex = legacyIndex;
            Hint = hint;
        }

        /// <summary>Stable id stored in settings.</summary>
        public string Id { get; }

        public string Name { get; }

        /// <summary>goodbyedpi.exe arguments (without blacklist and DNS options).</summary>
        public string Args { get; }

        /// <summary>Index used by v3.0 (settings "method=N"), or -1 for methods added later.</summary>
        public int LegacyIndex { get; }

        public string Hint { get; }

        public override string ToString()
        {
            return Name;
        }
    }

    /// <summary>
    /// All bypass methods. Arguments follow the GoodbyeDPI-Turkey presets
    /// (service_install_dnsredir_turkey*.cmd) plus the remaining upstream modesets.
    /// </summary>
    internal static class MethodCatalog
    {
        /// <summary>Display order. The first four keep their v3.0 positions.</summary>
        public static readonly IReadOnlyList<BypassMethod> All = new List<BypassMethod>
        {
            new BypassMethod("ttl5", "Standart - TTL 5", "-5 --set-ttl 5", 0,
                "Türkiye için varsayılan; çoğu ağda çalışır"),
            new BypassMethod("auto", "Auto-TTL", "-5", 1,
                "Sahte paket TTL'ini bağlantıya göre kendisi ayarlar"),
            new BypassMethod("wseq", "Wrong-SEQ (Superonline)", "-6", 2,
                "Sahte paket eski sıra numarasıyla gönderilir"),
            new BypassMethod("legacy", "Agresif (eski yöntem)", "-4 --set-ttl 5", 3,
                "Eski tip DPI cihazları için"),
            new BypassMethod("ttl3", "TTL 3 (Superonline alternatif)", "--set-ttl 3", -1,
                "Parçalamasız, kısa ömürlü sahte paket"),
            new BypassMethod("mod9", "Mod 9 (QUIC kapalı)", "-9", -1,
                "Wrong-SEQ + checksum, QUIC/HTTP3 engellenir"),
            new BypassMethod("wchk", "Wrong-Checksum", "-7", -1,
                "Sahte paket bozuk checksum ile gönderilir"),
            new BypassMethod("mod8", "Wrong-SEQ + Checksum", "-8", -1,
                "İki farklı sahte paket gönderilir"),
        }.AsReadOnly();

        /// <summary>Order in which auto-tuning tries the methods (most likely first).</summary>
        public static readonly IReadOnlyList<string> TuningOrder = new[]
        {
            "ttl5", "ttl3", "auto", "mod9", "wseq", "wchk", "mod8", "legacy",
        };

        public static BypassMethod Default => All[0];

        public static BypassMethod Find(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }
            var trimmed = id.Trim();
            return All.FirstOrDefault(m => string.Equals(m.Id, trimmed, StringComparison.OrdinalIgnoreCase));
        }

        public static BypassMethod FindOrDefault(string id)
        {
            return Find(id) ?? Default;
        }

        /// <summary>Maps a v3.0 "method=N" value; null when unknown.</summary>
        public static BypassMethod FromLegacyIndex(int index)
        {
            return index < 0 ? null : All.FirstOrDefault(m => m.LegacyIndex == index);
        }

        public static int IndexOf(string id)
        {
            var method = Find(id);
            return method == null ? -1 : IndexOf(method);
        }

        public static int IndexOf(BypassMethod method)
        {
            for (var i = 0; i < All.Count; i++)
            {
                if (ReferenceEquals(All[i], method))
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>Every method exactly once: the preferred one first, then <see cref="TuningOrder"/>.</summary>
        public static IReadOnlyList<BypassMethod> OrderForTuning(string preferredId)
        {
            var result = new List<BypassMethod>();
            var preferred = Find(preferredId);
            if (preferred != null)
            {
                result.Add(preferred);
            }
            foreach (var id in TuningOrder)
            {
                var method = Find(id);
                if (method != null && !result.Contains(method))
                {
                    result.Add(method);
                }
            }
            foreach (var method in All)
            {
                if (!result.Contains(method))
                {
                    result.Add(method);
                }
            }
            return result;
        }
    }
}
