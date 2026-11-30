using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GhostDpi
{
    /// <summary>
    /// Operation log: %APPDATA%\GhostDPI\ghostdpi.log, rotated to ghostdpi.log.1
    /// once it reaches <see cref="DefaultRotateBytes"/>. Logging never throws.
    /// </summary>
    internal static class Logger
    {
        public const long DefaultRotateBytes = 512 * 1024;

        private static readonly object Gate = new object();
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        private static string _path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GhostDPI", "ghostdpi.log");

        private static long _rotateBytes = DefaultRotateBytes;

        public static string LogPath
        {
            get
            {
                lock (Gate)
                {
                    return _path;
                }
            }
        }

        /// <summary>Redirects the log (used by tests).</summary>
        public static void Configure(string path, long rotateBytes = DefaultRotateBytes)
        {
            lock (Gate)
            {
                _path = path;
                _rotateBytes = Math.Max(1024, rotateBytes);
            }
        }

        public static void Append(string message)
        {
            var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + (message ?? "") + Environment.NewLine;
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_path));
                    RotateIfNeeded();
                    File.AppendAllText(_path, line, Utf8);
                }
                catch (Exception ex) when (Settings.IsFileError(ex))
                {
                    // logging must never break the app
                }
            }
        }

        public static void Error(string context, Exception ex)
        {
            if (ex == null)
            {
                Append(context);
                return;
            }
            var root = ex is AggregateException aggregate && aggregate.InnerExceptions.Count == 1
                ? aggregate.InnerExceptions[0]
                : ex;
            Append(context + " - " + root.GetType().Name + ": " + root.Message);
        }

        /// <summary>The last <paramref name="count"/> lines (both files), oldest first.</summary>
        public static IReadOnlyList<string> Tail(int count)
        {
            lock (Gate)
            {
                try
                {
                    var lines = new List<string>();
                    var rotated = _path + ".1";
                    if (File.Exists(rotated))
                    {
                        lines.AddRange(File.ReadAllLines(rotated, Utf8));
                    }
                    if (File.Exists(_path))
                    {
                        lines.AddRange(File.ReadAllLines(_path, Utf8));
                    }
                    return lines.Skip(Math.Max(0, lines.Count - count)).ToList();
                }
                catch (Exception ex) when (Settings.IsFileError(ex))
                {
                    return new string[0];
                }
            }
        }

        private static void RotateIfNeeded()
        {
            var info = new FileInfo(_path);
            if (!info.Exists || info.Length < _rotateBytes)
            {
                return;
            }
            var rotated = _path + ".1";
            if (File.Exists(rotated))
            {
                File.Delete(rotated);
            }
            File.Move(_path, rotated);
        }
    }
}
