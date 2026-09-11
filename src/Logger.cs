using System;
using System.IO;

namespace GhostDpi
{
    /// <summary>Simple operation log: %APPDATA%\GhostDPI\ghostdpi.log</summary>
    internal static class Logger
    {
        public static readonly string LogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GhostDPI", "ghostdpi.log");

        public static void Append(string message)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                File.AppendAllText(LogPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine);
            }
            catch (IOException)
            {
                // logging must never break the app
            }
        }
    }
}
