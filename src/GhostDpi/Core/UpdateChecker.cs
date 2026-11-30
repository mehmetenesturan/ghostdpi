using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace GhostDpi
{
    internal enum UpdateStatus
    {
        UpToDate,
        Available,
        Failed,
    }

    internal sealed class UpdateCheckResult
    {
        private UpdateCheckResult(UpdateStatus status, string tag, string url, string error)
        {
            Status = status;
            Tag = tag;
            Url = url;
            Error = error;
        }

        public UpdateStatus Status { get; }
        public string Tag { get; }
        public string Url { get; }
        public string Error { get; }

        public static UpdateCheckResult UpToDate(string tag)
        {
            return new UpdateCheckResult(UpdateStatus.UpToDate, tag, null, null);
        }

        public static UpdateCheckResult Available(string tag, string url)
        {
            return new UpdateCheckResult(UpdateStatus.Available, tag, url, null);
        }

        public static UpdateCheckResult Failed(string error)
        {
            return new UpdateCheckResult(UpdateStatus.Failed, null, null, error);
        }
    }

    /// <summary>New-version check via the GitHub Releases API.</summary>
    internal static class UpdateChecker
    {
        private const int TimeoutMs = 8000;

        public static UpdateCheckResult Check()
        {
            return Check(FetchLatestReleaseJson, AppInfo.Version);
        }

        public static UpdateCheckResult Check(Func<string> fetch, string currentVersion)
        {
            string json;
            try
            {
                json = fetch();
            }
            catch (Exception ex) when (ex is WebException || ex is IOException || ex is InvalidOperationException
                || ex is NotSupportedException || ex is UriFormatException)
            {
                return UpdateCheckResult.Failed(ex.Message);
            }
            return Evaluate(json, currentVersion);
        }

        internal static UpdateCheckResult Evaluate(string json, string currentVersion)
        {
            if (string.IsNullOrEmpty(json))
            {
                return UpdateCheckResult.Failed("GitHub boş yanıt verdi");
            }
            var tag = ExtractStrings(json, "tag_name").FirstOrNull();
            if (tag == null)
            {
                return UpdateCheckResult.Failed("Sürüm bilgisi okunamadı");
            }
            if (IsPrerelease(tag) || Regex.IsMatch(json, "\"(prerelease|draft)\"\\s*:\\s*true"))
            {
                return UpdateCheckResult.UpToDate(tag);
            }
            if (!IsNewer(tag, currentVersion))
            {
                return UpdateCheckResult.UpToDate(tag);
            }
            foreach (var url in ExtractStrings(json, "html_url"))
            {
                if (IsTrustedReleaseUrl(url))
                {
                    return UpdateCheckResult.Available(tag, url);
                }
            }
            return UpdateCheckResult.Available(tag, AppInfo.ReleasesUrl + "/latest");
        }

        /// <summary>Only release pages of this repository may be opened.</summary>
        internal static bool IsTrustedReleaseUrl(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                return false;
            }
            return uri.Scheme == Uri.UriSchemeHttps
                && string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
                && uri.AbsolutePath.StartsWith("/" + AppInfo.RepoOwner + "/" + AppInfo.RepoName + "/releases",
                    StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>All string values of <paramref name="key"/>, in document order, unescaped.</summary>
        internal static IEnumerable<string> ExtractStrings(string json, string key)
        {
            var pattern = "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"";
            foreach (Match match in Regex.Matches(json ?? "", pattern))
            {
                yield return Unescape(match.Groups[1].Value);
            }
        }

        /// <summary>Numeric comparison: "v3.10" is newer than "3.9", "v3.1" equals "3.1.0".</summary>
        internal static bool IsNewer(string tag, string current)
        {
            var remote = ParseVersion(tag);
            var local = ParseVersion(current);
            if (remote.Length == 0)
            {
                return false;
            }
            for (var i = 0; i < Math.Max(remote.Length, local.Length); i++)
            {
                var r = i < remote.Length ? remote[i] : 0;
                var l = i < local.Length ? local[i] : 0;
                if (r != l)
                {
                    return r > l;
                }
            }
            return false;
        }

        internal static int[] ParseVersion(string text)
        {
            var clean = (text ?? "").Trim().TrimStart('v', 'V');
            var dash = clean.IndexOfAny(new[] { '-', '+', ' ' });
            if (dash >= 0)
            {
                clean = clean.Substring(0, dash);
            }
            if (clean.Length == 0)
            {
                return new int[0];
            }
            var parts = clean.Split('.');
            var numbers = new int[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                numbers[i] = int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                    ? value
                    : 0;
            }
            return numbers;
        }

        internal static bool IsPrerelease(string tag)
        {
            return (tag ?? "").IndexOf('-') >= 0;
        }

        private static string FetchLatestReleaseJson()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var address = "https://api.github.com/repos/" + AppInfo.RepoOwner + "/" + AppInfo.RepoName
                + "/releases/latest";
            var request = (HttpWebRequest)WebRequest.Create(address);
            request.UserAgent = AppInfo.Title + "-UpdateCheck";
            request.Accept = "application/vnd.github+json";
            request.Timeout = TimeoutMs;
            request.ReadWriteTimeout = TimeoutMs;
            using (var response = request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        private static string Unescape(string value)
        {
            if (value.IndexOf('\\') < 0)
            {
                return value;
            }
            var builder = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c != '\\' || i + 1 >= value.Length)
                {
                    builder.Append(c);
                    continue;
                }
                var next = value[++i];
                switch (next)
                {
                    case 'n':
                        builder.Append('\n');
                        break;
                    case 't':
                        builder.Append('\t');
                        break;
                    case 'r':
                        builder.Append('\r');
                        break;
                    case 'u':
                        if (i + 4 < value.Length
                            && int.TryParse(value.Substring(i + 1, 4), NumberStyles.HexNumber,
                                CultureInfo.InvariantCulture, out var code))
                        {
                            builder.Append((char)code);
                            i += 4;
                        }
                        else
                        {
                            builder.Append("\\u");
                        }
                        break;
                    default:
                        builder.Append(next);
                        break;
                }
            }
            return builder.ToString();
        }

        private static string FirstOrNull(this IEnumerable<string> values)
        {
            foreach (var value in values)
            {
                return value;
            }
            return null;
        }
    }
}
