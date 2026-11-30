using System;

namespace GhostDpi
{
    /// <summary>Product, version and repository info in one place.</summary>
    internal static class AppInfo
    {
        public const string Title = "GhostDPI";
        public const string ServiceName = "GhostDPI";
        public const string ServiceDescription = "GhostDPI - DPI bypass servisi";
        public const string RepoOwner = "mehmetenesturan";
        public const string RepoName = "ghostdpi";
        public const string RepoUrl = "https://github.com/" + RepoOwner + "/" + RepoName;
        public const string ReleasesUrl = RepoUrl + "/releases";

        /// <summary>Assembly version; set from Directory.Build.props.</summary>
        public static readonly Version AssemblyVersion = typeof(AppInfo).Assembly.GetName().Version;

        /// <summary>Display version, e.g. "3.1" or "3.1.2".</summary>
        public static string Version => FormatVersion(AssemblyVersion);

        internal static string FormatVersion(Version version)
        {
            if (version == null)
            {
                return "0.0";
            }
            return version.Build > 0
                ? version.Major + "." + version.Minor + "." + version.Build
                : version.Major + "." + version.Minor;
        }
    }
}
