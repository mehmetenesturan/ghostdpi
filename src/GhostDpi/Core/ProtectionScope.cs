using System;
using System.Collections.Generic;

namespace GhostDpi
{
    /// <summary>Which connections protection changes.</summary>
    internal enum ProtectionScope
    {
        /// <summary>Discord's host names, in every program.</summary>
        Discord,

        /// <summary>Discord's host names in every program, plus every site opened in a browser.</summary>
        Browser,

        /// <summary>Every site, in every program.</summary>
        General,
    }

    internal static class ScopeCatalog
    {
        /// <summary>In the order shown in the settings window.</summary>
        public static readonly IReadOnlyList<ProtectionScope> All = new[]
        {
            ProtectionScope.Discord, ProtectionScope.Browser, ProtectionScope.General,
        };

        public static string Name(ProtectionScope scope)
        {
            switch (scope)
            {
                case ProtectionScope.Browser:
                    return "Discord + tarayıcı";
                case ProtectionScope.General:
                    return "Tüm internet";
                default:
                    return "Sadece Discord";
            }
        }

        /// <summary>The value stored in settings.txt ("mode="). v3.1 reads "browser" as Discord only.</summary>
        public static string Id(ProtectionScope scope)
        {
            switch (scope)
            {
                case ProtectionScope.Browser:
                    return "browser";
                case ProtectionScope.General:
                    return "general";
                default:
                    return "discord";
            }
        }

        /// <summary>Unknown values mean the narrowest scope.</summary>
        public static ProtectionScope Parse(string id)
        {
            foreach (var scope in All)
            {
                if (string.Equals(Id(scope), (id ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return scope;
                }
            }
            return ProtectionScope.Discord;
        }
    }
}
