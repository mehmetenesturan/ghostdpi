using System.Linq;
using System.Net;
using GhostDpi;
using Xunit;

namespace GhostDpi.Tests
{
    public class UpdateCheckerTests
    {
        private const string ReleaseUrl = "https://github.com/mehmetenesturan/ghostdpi/releases/tag/v3.2";

        private static string Json(string tag, string url = ReleaseUrl, bool spaced = false, string extra = "")
        {
            var sep = spaced ? "\": \"" : "\":\"";
            return "{\"url\"" + (spaced ? ": " : ":") + "\"https://api.github.com/x\","
                + "\"html_url" + sep + url + "\","
                + "\"author\":{\"html_url" + sep + "https://github.com/mehmetenesturan\"},"
                + "\"tag_name" + sep + tag + "\"" + extra + "}";
        }

        [Theory]
        [InlineData("v3.2", "3.1", true)]
        [InlineData("v3.10", "3.9", true)]
        [InlineData("v4", "3.9.9", true)]
        [InlineData("3.1.1", "3.1", true)]
        [InlineData("v3.1", "3.1", false)]
        [InlineData("v3.1.0", "3.1", false)]
        [InlineData("v3.0", "3.1", false)]
        [InlineData("V3.1", "3.1.0", false)]
        [InlineData("", "3.1", false)]
        [InlineData("vX", "3.1", false)]
        public void IsNewerComparesNumerically(string tag, string current, bool expected)
        {
            Assert.Equal(expected, UpdateChecker.IsNewer(tag, current));
        }

        [Theory]
        [InlineData("v3.1", new[] { 3, 1 })]
        [InlineData("3.1.2", new[] { 3, 1, 2 })]
        [InlineData("v3.2-beta", new[] { 3, 2 })]
        [InlineData("v3.x", new[] { 3, 0 })]
        [InlineData(null, new int[0])]
        public void ParseVersion(string text, int[] expected)
        {
            Assert.Equal(expected, UpdateChecker.ParseVersion(text));
        }

        [Fact]
        public void NewerReleaseIsAvailable()
        {
            var result = UpdateChecker.Evaluate(Json("v3.2"), "3.1");
            Assert.Equal(UpdateStatus.Available, result.Status);
            Assert.Equal("v3.2", result.Tag);
            Assert.Equal(ReleaseUrl, result.Url);
        }

        [Fact]
        public void WhitespaceInJsonIsHandled()
        {
            // the previous parser only matched "key":"value" without spaces
            var result = UpdateChecker.Evaluate(Json("v3.2", spaced: true), "3.1");
            Assert.Equal(UpdateStatus.Available, result.Status);
        }

        [Fact]
        public void SameVersionIsUpToDate()
        {
            Assert.Equal(UpdateStatus.UpToDate, UpdateChecker.Evaluate(Json("v3.1"), "3.1").Status);
        }

        [Fact]
        public void PrereleaseIsIgnored()
        {
            Assert.Equal(UpdateStatus.UpToDate, UpdateChecker.Evaluate(Json("v4.0-rc1"), "3.1").Status);
            Assert.Equal(UpdateStatus.UpToDate,
                UpdateChecker.Evaluate(Json("v4.0", extra: ",\"prerelease\": true"), "3.1").Status);
        }

        [Fact]
        public void UntrustedUrlFallsBackToTheReleasesPage()
        {
            var result = UpdateChecker.Evaluate(Json("v9.0", "https://evil.example/download"), "3.1");
            Assert.Equal(UpdateStatus.Available, result.Status);
            Assert.Equal("https://github.com/mehmetenesturan/ghostdpi/releases/latest", result.Url);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("{}")]
        [InlineData("<html>rate limited</html>")]
        public void UnusableResponsesFail(string json)
        {
            Assert.Equal(UpdateStatus.Failed, UpdateChecker.Evaluate(json, "3.1").Status);
        }

        [Fact]
        public void NetworkErrorIsReportedAsFailureNotUpToDate()
        {
            var result = UpdateChecker.Check(() => throw new WebException("no route"), "3.1");
            Assert.Equal(UpdateStatus.Failed, result.Status);
            Assert.Contains("no route", result.Error);
        }

        [Fact]
        public void CheckUsesTheFetcher()
        {
            Assert.Equal(UpdateStatus.Available, UpdateChecker.Check(() => Json("v3.5"), "3.1").Status);
        }

        [Theory]
        [InlineData("https://github.com/mehmetenesturan/ghostdpi/releases/tag/v3.2", true)]
        [InlineData("https://github.com/mehmetenesturan/ghostdpi/releases/latest", true)]
        [InlineData("https://GITHUB.com/mehmetenesturan/ghostdpi/releases", true)]
        [InlineData("http://github.com/mehmetenesturan/ghostdpi/releases/latest", false)]
        [InlineData("https://github.com/someone/ghostdpi/releases/latest", false)]
        [InlineData("https://github.com.evil.io/mehmetenesturan/ghostdpi/releases", false)]
        [InlineData("https://github.com/mehmetenesturan", false)]
        [InlineData("javascript:alert(1)", false)]
        [InlineData("not a url", false)]
        [InlineData(null, false)]
        public void TrustedUrls(string url, bool trusted)
        {
            Assert.Equal(trusted, UpdateChecker.IsTrustedReleaseUrl(url));
        }

        [Fact]
        public void ExtractStringsUnescapes()
        {
            var values = UpdateChecker.ExtractStrings("{\"a\":\"x\\/y\\\"z\\u0041\",\"a\" : \"second\"}", "a").ToList();
            Assert.Equal(new[] { "x/y\"zA", "second" }, values);
        }

        [Fact]
        public void AppVersionComesFromTheAssembly()
        {
            Assert.Equal("3.1", AppInfo.Version);
            Assert.Equal("3.1.2", AppInfo.FormatVersion(new System.Version(3, 1, 2, 0)));
            Assert.Equal("0.0", AppInfo.FormatVersion(null));
        }
    }
}
