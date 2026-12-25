using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using GhostDpi;
using Xunit;

namespace GhostDpi.Tests
{
    /// <summary>Files that must agree with each other (version, installer, docs, blacklist).</summary>
    public class RepoConsistencyTests
    {
        private static readonly string Root = Paths.RepoRoot();

        private static string Read(string relative)
        {
            return File.ReadAllText(Path.Combine(Root, relative));
        }

        private static string PropsVersion()
        {
            return XDocument.Parse(Read("Directory.Build.props")).Descendants("Version").Single().Value;
        }

        [Fact]
        public void AssemblyVersionComesFromDirectoryBuildProps()
        {
            var version = new Version(PropsVersion());
            Assert.Equal(version.Major, AppInfo.AssemblyVersion.Major);
            Assert.Equal(version.Minor, AppInfo.AssemblyVersion.Minor);
            Assert.Equal(version.Build, AppInfo.AssemblyVersion.Build);
        }

        [Fact]
        public void ChangelogHasAnEntryForThisVersion()
        {
            var changelog = Read("CHANGELOG.md");
            Assert.Contains("## v" + AppInfo.Version, changelog);
        }

        [Fact]
        public void InstallerTakesTheVersionFromTheBuild()
        {
            var iss = Read(@"installer\GhostDPI.iss");
            Assert.DoesNotMatch(new Regex("#define MyAppVersion \"\\d"), iss);
            Assert.Contains("AppVersion={#MyAppVersion}", iss);
        }

        [Fact]
        public void InstallerKeepsTheSameAppIdForUpgrades()
        {
            Assert.Contains("AppId={{7F3A9C41-5D2B-4E8F-9A17-C6B0D4E52A88}", Read(@"installer\GhostDPI.iss"));
        }

        [Fact]
        public void InstallerStopsTheAppAndServiceBeforeCopying()
        {
            var iss = Read(@"installer\GhostDPI.iss");
            Assert.Contains("PrepareToInstall", iss);
            Assert.Contains("taskkill", iss);
            Assert.Contains("stop GhostDPI", iss);
            Assert.Contains("stop WinDivert", iss);
            Assert.Contains("ArchitecturesAllowed=x64os", iss);
            Assert.Contains("install_service.cmd", iss); // deleted on upgrade
        }

        [Fact]
        public void InstallerIsUtf8WithBomBecauseItContainsTurkishText()
        {
            var bytes = File.ReadAllBytes(Path.Combine(Root, "installer", "GhostDPI.iss"));
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3));
        }

        [Fact]
        public void InstallerClosesThePanelItselfInsteadOfAskingTheUser()
        {
            var iss = Read(@"installer\GhostDPI.iss");
            Assert.DoesNotContain("AppMutex=", iss);
            Assert.Contains("/F /IM GhostDPI.exe", iss);
            Assert.Contains("InitializeUninstall", iss);
        }

        [Fact]
        public void BlacklistIsValidAndCoversEveryProbedHost()
        {
            var lines = File.ReadAllLines(Path.Combine(Root, "assets", "discord-blacklist.txt"))
                .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            Assert.Equal(lines.Count, lines.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(lines, l => Assert.Matches(@"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$", l));
            // in Discord-only mode goodbyedpi only touches listed hosts; a probe outside the list would always fail
            foreach (var host in ConnectivityProber.DefaultTargets)
            {
                Assert.Contains(lines, l => host == l || host.EndsWith("." + l, StringComparison.Ordinal));
            }
            foreach (var core in new[] { "discord.com", "discord.gg", "discordapp.com", "discordapp.net", "discord.media" })
            {
                Assert.Contains(core, lines);
            }
        }

        [Fact]
        public void BaselineHostsAreNotInTheBlacklist()
        {
            var lines = File.ReadAllLines(Path.Combine(Root, "assets", "discord-blacklist.txt"));
            foreach (var host in ConnectivityProber.DefaultBaseline)
            {
                Assert.DoesNotContain(lines, l => host.EndsWith(l.Trim(), StringComparison.Ordinal) && l.Trim().Length > 0);
            }
        }

        [Fact]
        public void BrowserListNamesTheCommonBrowsersAndThePanel()
        {
            var names = File.ReadAllLines(Path.Combine(Root, "assets", "browser-list.txt"))
                .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal)).ToList();
            Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(names, n => Assert.Matches(@"^[A-Za-z0-9_-]+\.exe$", n));
            // GhostDPI.exe: auto-tune checks ordinary sites from the panel, which must be treated like a browser
            foreach (var name in new[] { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "GhostDPI.exe" })
            {
                Assert.Contains(name, names);
            }
        }

        [Fact]
        public void InstallerShipsEveryFileAServiceCanNeed()
        {
            var iss = Read(@"installer\GhostDPI.iss");
            foreach (var scope in ScopeCatalog.All)
            {
                Assert.Contains("\\" + BinPathBuilder.ExePath(scope) + "\"", iss);
            }
            Assert.Contains("\\" + BinPathBuilder.BlacklistFileName + "\"", iss);
            Assert.Contains("\\" + BinPathBuilder.BrowserListFileName + "\"", iss);
        }

        [Fact]
        public void EngineScriptPinsItsSourcesAndEveryBuildUsesIt()
        {
            var script = Read(@"scripts\build-engine.ps1");
            Assert.Contains("8a0bef08bfca05be0d4dfb06509be6309efdc1e4", script); // GoodbyeDPI 0.2.3rc3
            Assert.Contains("5017a1768c1592fd664c0c2d3d2d30f81fad4ab98d322b1914c6f0a33fcacdf9", script.ToLowerInvariant());
            foreach (var file in new[] { "build.ps1", @".github\workflows\ci.yml", @".github\workflows\release.yml" })
            {
                Assert.Contains("build-engine.ps1", Read(file));
            }
            Assert.Contains("{\"app-list\",", Read(@"engine\app-list.patch"));
        }

        [Fact]
        public void ReadmeDocumentsEveryScope()
        {
            var readme = Read("README.md");
            foreach (var scope in ScopeCatalog.All)
            {
                Assert.Contains(ScopeCatalog.Name(scope), readme);
            }
        }

        [Fact]
        public void ReadmeDocumentsEveryMethod()
        {
            var readme = Read("README.md");
            foreach (var method in MethodCatalog.All)
            {
                Assert.Contains("`" + method.Args + "`", readme);
            }
        }

        [Fact]
        public void ReadmeHasNoHardCodedVersionBadge()
        {
            Assert.DoesNotContain("s%C3%BCr%C3%BCm-3.0", Read("README.md"));
        }

        [Fact]
        public void FetchScriptPinsTheGoodbyeDpiPackage()
        {
            var script = Read(@"scripts\fetch-goodbyedpi.ps1");
            Assert.Contains("b1f93b2e9434d93c5321275c4a3d0a87f3b822c552eceabdbeb1610c879e1863", script.ToLowerInvariant());
            Assert.Contains("8d412b094bb9c137ff25ba9a794d1122ecc84bb776debff6c249723a13cc31cd", script.ToLowerInvariant());
        }

        [Fact]
        public void WorkflowsBuildTestAndRelease()
        {
            var ci = Read(@".github\workflows\ci.yml");
            Assert.Contains("dotnet test", ci);
            var release = Read(@".github\workflows\release.yml");
            Assert.Contains("tags:", release);
            Assert.Contains("GhostDPI-Setup.exe", release);
        }

        [Fact]
        public void ScriptsAreAsciiSoWindowsPowerShellReadsThemCorrectly()
        {
            foreach (var file in Directory.GetFiles(Path.Combine(Root, "scripts")).Concat(new[] { Path.Combine(Root, "build.ps1") }))
            {
                var bytes = File.ReadAllBytes(file);
                Assert.True(bytes.All(b => b < 128), Path.GetFileName(file) + " contains non-ASCII bytes");
            }
        }

        [Fact]
        public void NoPersonalDataInTheRepository()
        {
            // values of the machine running the tests, never literals
            var forbidden = new[]
            {
                Environment.MachineName,
                System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value,
            }.Where(v => !string.IsNullOrEmpty(v) && v.Length >= 6).ToArray();
            foreach (var file in Directory.GetFiles(Root, "*.*", SearchOption.AllDirectories)
                .Where(f => !f.Contains("\\bin\\") && !f.Contains("\\obj\\") && !f.Contains("\\.git\\")
                    && !f.Contains("\\TestResults\\") && !f.Contains("\\vendor\\") && !f.Contains("\\dist\\"))
                .Where(f => new[] { ".cs", ".md", ".xml", ".iss", ".ps1", ".cmd", ".yml", ".txt", ".props", ".csproj" }
                    .Contains(Path.GetExtension(f).ToLowerInvariant())))
            {
                var text = File.ReadAllText(file);
                foreach (var item in forbidden)
                {
                    Assert.False(text.Contains(item), Path.GetFileName(file) + " contains " + item);
                }
            }
        }
    }
}
