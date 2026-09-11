using System;
using System.IO;
using System.Net;

namespace GhostDpi
{
    internal sealed class UpdateInfo
    {
        public string Tag;
        public string Url;
    }

    /// <summary>New-version check via GitHub Releases.</summary>
    internal static class UpdateChecker
    {
        private const int TimeoutMs = 8000;

        /// <returns>Update info if a newer version exists, otherwise null. Silently null on errors.</returns>
        public static UpdateInfo Check()
        {
            try
            {
                var json = FetchLatestReleaseJson();
                var tag = ExtractJsonString(json, "tag_name");
                var url = ExtractJsonString(json, "html_url");
                if (tag == null || url == null || !IsNewer(tag, AppInfo.Version))
                {
                    return null;
                }
                return new UpdateInfo { Tag = tag, Url = url };
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string FetchLatestReleaseJson()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var address = "https://api.github.com/repos/"
                + AppInfo.RepoOwner + "/" + AppInfo.RepoName + "/releases/latest";
            var request = (HttpWebRequest)WebRequest.Create(address);
            request.UserAgent = AppInfo.Title + "-UpdateCheck";
            request.Timeout = TimeoutMs;
            using (var response = request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                return reader.ReadToEnd();
            }
        }

        private static string ExtractJsonString(string json, string key)
        {
            var marker = "\"" + key + "\":\"";
            var start = json.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
            {
                return null;
            }
            start += marker.Length;
            var end = json.IndexOf('"', start);
            return end < 0 ? null : json.Substring(start, end - start);
        }

        /// <summary>Numerically compares a tag like "v3.1" against the current version.</summary>
        private static bool IsNewer(string tag, string current)
        {
            var remote = ParseVersion(tag);
            var local = ParseVersion(current);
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

        private static int[] ParseVersion(string text)
        {
            var clean = text.TrimStart('v', 'V');
            var parts = clean.Split('.');
            var numbers = new int[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                int value;
                numbers[i] = int.TryParse(parts[i], out value) ? value : 0;
            }
            return numbers;
        }
    }
}
