using System;
using System.Collections.Generic;
using System.IO;

namespace GhostDpi
{
    /// <summary>User preferences: %APPDATA%\GhostDPI\settings.txt (key=value).</summary>
    internal sealed class Settings
    {
        public bool LightTheme;
        public bool GeneralMode;
        public bool AutoMode;
        public int MethodIndex;
        public bool MethodVerified;

        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GhostDPI", "settings.txt");

        public static Settings Load()
        {
            var settings = new Settings();
            try
            {
                if (!File.Exists(FilePath))
                {
                    return settings;
                }
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    var parts = line.Split(new[] { '=' }, 2);
                    if (parts.Length != 2)
                    {
                        continue;
                    }
                    ApplyEntry(settings, parts[0].Trim(), parts[1].Trim());
                }
            }
            catch (IOException)
            {
                // fall back to defaults if unreadable
            }
            return settings;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var lines = new List<string>
                {
                    "theme=" + (LightTheme ? "light" : "dark"),
                    "mode=" + (GeneralMode ? "general" : "discord"),
                    "auto=" + (AutoMode ? "1" : "0"),
                    "method=" + MethodIndex,
                    "verified=" + (MethodVerified ? "1" : "0"),
                };
                File.WriteAllLines(FilePath, lines);
            }
            catch (IOException)
            {
                // failing to persist preferences is not critical
            }
        }

        private static void ApplyEntry(Settings settings, string key, string value)
        {
            switch (key)
            {
                case "theme":
                    settings.LightTheme = value == "light";
                    break;
                case "mode":
                    settings.GeneralMode = value == "general";
                    break;
                case "auto":
                    settings.AutoMode = value == "1";
                    break;
                case "method":
                    int method;
                    if (int.TryParse(value, out method))
                    {
                        settings.MethodIndex = method;
                    }
                    break;
                case "verified":
                    settings.MethodVerified = value == "1";
                    break;
            }
        }
    }
}
