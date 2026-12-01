using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Text;

namespace GhostDpi
{
    /// <summary>When protection starts by itself.</summary>
    internal enum StartPolicy
    {
        /// <summary>Only with the START button.</summary>
        Manual,

        /// <summary>The service starts with Windows, even without the panel.</summary>
        Boot,

        /// <summary>The panel starts it when Discord opens and stops it when Discord closes.</summary>
        Discord,
    }

    /// <summary>User preferences: %APPDATA%\GhostDPI\settings.txt (key=value).</summary>
    internal sealed class Settings
    {
        public static readonly string DefaultPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GhostDPI", "settings.txt");

        public bool LightTheme;
        public bool GeneralMode;
        public StartPolicy Policy = StartPolicy.Manual;

        /// <summary>False when the policy was not stored (new install) and may be derived from the service.</summary>
        public bool PolicyStored;

        public string MethodId = MethodCatalog.Default.Id;
        public bool MethodVerified;

        /// <summary>"auto", "none" or a provider id.</summary>
        public string DnsChoice = DnsCatalog.Auto;

        /// <summary>Providers picked by the last automatic DNS selection ("none" = no redirect).</summary>
        public string DnsV4 = DnsCatalog.Default.Id;
        public string DnsV6 = DnsCatalog.Default.Id;

        public bool SelfHeal = true;

        public BypassMethod Method => MethodCatalog.FindOrDefault(MethodId);

        /// <summary>The DNS redirect the service should use right now.</summary>
        public DnsSelection Dns
        {
            get
            {
                var choice = DnsCatalog.NormalizeChoice(DnsChoice);
                if (choice == DnsCatalog.Off)
                {
                    return DnsSelection.None;
                }
                if (choice == DnsCatalog.Auto)
                {
                    return DnsSelection.FromIds(DnsV4, DnsV6);
                }
                return DnsSelection.Of(DnsCatalog.Find(choice));
            }
        }

        public ServiceProfile Profile => new ServiceProfile(Method, GeneralMode, Dns);

        public Settings Clone()
        {
            var copy = new Settings();
            copy.Assign(this);
            return copy;
        }

        /// <summary>Copies every value from <paramref name="other"/> (used to roll back a failed change).</summary>
        public void Assign(Settings other)
        {
            LightTheme = other.LightTheme;
            GeneralMode = other.GeneralMode;
            Policy = other.Policy;
            PolicyStored = other.PolicyStored;
            MethodId = other.MethodId;
            MethodVerified = other.MethodVerified;
            DnsChoice = other.DnsChoice;
            DnsV4 = other.DnsV4;
            DnsV6 = other.DnsV6;
            SelfHeal = other.SelfHeal;
        }

        public static Settings Load()
        {
            return Load(DefaultPath);
        }

        /// <summary>Reads the file; any problem yields defaults (never throws).</summary>
        public static Settings Load(string path)
        {
            try
            {
                return File.Exists(path) ? Parse(File.ReadAllLines(path, Encoding.UTF8)) : new Settings();
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Logger.Error("settings load", ex);
                return new Settings();
            }
        }

        public static Settings Parse(IEnumerable<string> lines)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines ?? new string[0])
            {
                if (line == null)
                {
                    continue;
                }
                var parts = line.Split(new[] { '=' }, 2);
                if (parts.Length != 2 || parts[0].Trim().Length == 0)
                {
                    continue;
                }
                values[parts[0].Trim()] = parts[1].Trim();
            }

            var settings = new Settings();
            string value;
            if (values.TryGetValue("theme", out value))
            {
                settings.LightTheme = Is(value, "light");
            }
            if (values.TryGetValue("mode", out value))
            {
                settings.GeneralMode = Is(value, "general");
            }

            if (values.TryGetValue("policy", out value) && TryParsePolicy(value, out var policy))
            {
                settings.Policy = policy;
                settings.PolicyStored = true;
            }
            else if (values.TryGetValue("auto", out value) && value == "1")
            {
                // v3.0: "Discord açılınca otomatik başlat"
                settings.Policy = StartPolicy.Discord;
                settings.PolicyStored = true;
            }

            var methodKnown = false;
            if (values.TryGetValue("method_id", out value))
            {
                var method = MethodCatalog.Find(value);
                if (method != null)
                {
                    settings.MethodId = method.Id;
                    methodKnown = true;
                }
            }
            else if (values.TryGetValue("method", out value) && int.TryParse(value, out var legacyIndex))
            {
                var method = MethodCatalog.FromLegacyIndex(legacyIndex);
                if (method != null)
                {
                    settings.MethodId = method.Id;
                    methodKnown = true;
                }
            }
            else
            {
                methodKnown = true; // nothing stored: the default is fine
            }

            if (values.TryGetValue("verified", out value))
            {
                // an unknown method (e.g. written by a newer version) must be tuned again
                settings.MethodVerified = value == "1" && methodKnown;
            }

            if (values.TryGetValue("dns", out value))
            {
                settings.DnsChoice = DnsCatalog.NormalizeChoice(value);
            }
            if (values.TryGetValue("dns_v4", out value))
            {
                settings.DnsV4 = NormalizeProviderId(value);
            }
            if (values.TryGetValue("dns_v6", out value))
            {
                settings.DnsV6 = NormalizeProviderId(value);
            }
            if (values.TryGetValue("heal", out value))
            {
                settings.SelfHeal = value != "0";
            }
            return settings;
        }

        public IList<string> Serialize()
        {
            var method = Method;
            return new List<string>
            {
                "theme=" + (LightTheme ? "light" : "dark"),
                "mode=" + (GeneralMode ? "general" : "discord"),
                "policy=" + PolicyName(Policy),
                "method_id=" + method.Id,
                "verified=" + (MethodVerified ? "1" : "0"),
                "dns=" + DnsCatalog.NormalizeChoice(DnsChoice),
                "dns_v4=" + NormalizeProviderId(DnsV4),
                "dns_v6=" + NormalizeProviderId(DnsV6),
                "heal=" + (SelfHeal ? "1" : "0"),
                // read by v3.0 if the user ever downgrades
                "auto=" + (Policy == StartPolicy.Discord ? "1" : "0"),
                "method=" + Math.Max(0, method.LegacyIndex),
            };
        }

        public bool Save()
        {
            return Save(DefaultPath);
        }

        /// <summary>Atomic write (temp file + replace). Returns false instead of throwing.</summary>
        public bool Save(string path)
        {
            var temp = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllLines(temp, Serialize(), new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(temp, path, null, true);
                    }
                    catch (IOException)
                    {
                        File.Copy(temp, path, true);
                        File.Delete(temp);
                    }
                }
                else
                {
                    File.Move(temp, path);
                }
                return true;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Logger.Error("settings save", ex);
                try
                {
                    File.Delete(temp);
                }
                catch (Exception cleanup) when (IsFileError(cleanup))
                {
                    // nothing more to do
                }
                return false;
            }
        }

        public static string PolicyName(StartPolicy policy)
        {
            switch (policy)
            {
                case StartPolicy.Boot:
                    return "boot";
                case StartPolicy.Discord:
                    return "discord";
                default:
                    return "manual";
            }
        }

        public static bool TryParsePolicy(string text, out StartPolicy policy)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "manual":
                    policy = StartPolicy.Manual;
                    return true;
                case "boot":
                    policy = StartPolicy.Boot;
                    return true;
                case "discord":
                    policy = StartPolicy.Discord;
                    return true;
                default:
                    policy = StartPolicy.Manual;
                    return false;
            }
        }

        internal static bool IsFileError(Exception ex)
        {
            return ex is IOException
                || ex is UnauthorizedAccessException
                || ex is SecurityException
                || ex is NotSupportedException
                || ex is ArgumentException;
        }

        private static string NormalizeProviderId(string value)
        {
            var provider = DnsCatalog.Find(value);
            return provider == null ? DnsCatalog.Off : provider.Id;
        }

        private static bool Is(string value, string expected)
        {
            return string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
        }
    }
}
