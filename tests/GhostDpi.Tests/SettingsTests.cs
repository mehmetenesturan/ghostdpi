using System.IO;
using System.Linq;
using GhostDpi;
using Xunit;

namespace GhostDpi.Tests
{
    public class SettingsTests
    {
        [Fact]
        public void DefaultsMatchV30Behaviour()
        {
            var s = new Settings();
            Assert.False(s.LightTheme);
            Assert.Equal(ProtectionScope.Discord, s.Scope);
            Assert.Equal(StartPolicy.Manual, s.Policy);
            Assert.False(s.PolicyStored);
            Assert.Equal("ttl5", s.MethodId);
            Assert.False(s.MethodVerified);
            Assert.Equal("auto", s.DnsChoice);
            Assert.True(s.SelfHeal);
            Assert.Equal("Yandex", s.Dns.Describe());
        }

        [Fact]
        public void ParsesARealV30File()
        {
            var s = Settings.Parse(new[] { "theme=dark", "mode=discord", "auto=1", "method=0", "verified=1" });
            Assert.Equal(StartPolicy.Discord, s.Policy);
            Assert.True(s.PolicyStored);
            Assert.Equal("ttl5", s.MethodId);
            Assert.True(s.MethodVerified);
            Assert.Equal(Paths.V30BinaryPath, BinPathBuilder.Build(Paths.InstallDir, s.Profile));
        }

        [Theory]
        [InlineData("0", "ttl5")]
        [InlineData("1", "auto")]
        [InlineData("2", "wseq")]
        [InlineData("3", "legacy")]
        public void LegacyMethodIndexes(string index, string id)
        {
            Assert.Equal(id, Settings.Parse(new[] { "method=" + index }).MethodId);
        }

        [Fact]
        public void UnknownLegacyIndexKeepsDefaultAndDropsVerification()
        {
            var s = Settings.Parse(new[] { "method=7", "verified=1" });
            Assert.Equal("ttl5", s.MethodId);
            Assert.False(s.MethodVerified);
        }

        [Fact]
        public void UnknownMethodIdFromNewerVersionForcesRetune()
        {
            var s = Settings.Parse(new[] { "method_id=future", "verified=1" });
            Assert.Equal("ttl5", s.MethodId);
            Assert.False(s.MethodVerified);
        }

        [Fact]
        public void MethodIdWinsOverLegacyIndex()
        {
            var s = Settings.Parse(new[] { "method=2", "method_id=ttl3", "verified=1" });
            Assert.Equal("ttl3", s.MethodId);
            Assert.True(s.MethodVerified);
        }

        [Fact]
        public void PolicyWinsOverLegacyAutoRegardlessOfOrder()
        {
            Assert.Equal(StartPolicy.Boot, Settings.Parse(new[] { "auto=1", "policy=boot" }).Policy);
            Assert.Equal(StartPolicy.Boot, Settings.Parse(new[] { "policy=boot", "auto=1" }).Policy);
            Assert.Equal(StartPolicy.Manual, Settings.Parse(new[] { "auto=1", "policy=manual" }).Policy);
        }

        [Theory]
        [InlineData("manual", StartPolicy.Manual)]
        [InlineData("BOOT", StartPolicy.Boot)]
        [InlineData(" discord ", StartPolicy.Discord)]
        public void PolicyNamesRoundTrip(string text, object expected)
        {
            var policy = (StartPolicy)expected;
            Assert.True(Settings.TryParsePolicy(text, out var parsed));
            Assert.Equal(policy, parsed);
            Assert.True(Settings.TryParsePolicy(Settings.PolicyName(policy), out parsed));
            Assert.Equal(policy, parsed);
        }

        [Fact]
        public void InvalidPolicyIsIgnored()
        {
            Assert.False(Settings.TryParsePolicy("sometimes", out _));
            var s = Settings.Parse(new[] { "policy=sometimes" });
            Assert.Equal(StartPolicy.Manual, s.Policy);
            Assert.False(s.PolicyStored);
        }

        [Theory]
        [InlineData("")]
        [InlineData("garbage")]
        [InlineData("=novalue")]
        [InlineData("theme")]
        [InlineData("===")]
        public void MalformedLinesAreIgnored(string line)
        {
            var s = Settings.Parse(new[] { line, null, "mode=general" });
            Assert.Equal(ProtectionScope.General, s.Scope);
        }

        [Fact]
        public void ValuesAreTrimmedAndCaseInsensitive()
        {
            var s = Settings.Parse(new[] { "  THEME = Light ", "MODE=GENERAL", "dns = Quad9", "heal=0" });
            Assert.True(s.LightTheme);
            Assert.Equal(ProtectionScope.General, s.Scope);
            Assert.Equal("quad9", s.DnsChoice);
            Assert.False(s.SelfHeal);
        }

        [Theory]
        [InlineData("mode=discord", ProtectionScope.Discord)]
        [InlineData("mode=browser", ProtectionScope.Browser)]
        [InlineData("mode= Browser ", ProtectionScope.Browser)]
        [InlineData("mode=general", ProtectionScope.General)]
        [InlineData("mode=something-newer", ProtectionScope.Discord)]
        [InlineData("mode=", ProtectionScope.Discord)]
        public void ScopeIsReadFromMode(string line, object expected)
        {
            Assert.Equal((ProtectionScope)expected, Settings.Parse(new[] { line }).Scope);
        }

        [Fact]
        public void EveryScopeSurvivesSaving()
        {
            foreach (var scope in ScopeCatalog.All)
            {
                Assert.Equal(scope, Settings.Parse(new Settings { Scope = scope }.Serialize()).Scope);
            }
            Assert.Equal(3, ScopeCatalog.All.Select(ScopeCatalog.Name).Distinct().Count());
        }

        [Fact]
        public void LaterDuplicatesWin()
        {
            Assert.True(Settings.Parse(new[] { "theme=dark", "theme=light" }).LightTheme);
        }

        [Fact]
        public void DnsSelectionFollowsChoice()
        {
            Assert.True(Settings.Parse(new[] { "dns=none" }).Dns.IsNone);
            Assert.Equal("OpenDNS", Settings.Parse(new[] { "dns=opendns" }).Dns.Describe());
            Assert.Equal("Quad9", Settings.Parse(new[] { "dns=auto", "dns_v4=quad9", "dns_v6=quad9" }).Dns.Describe());
            Assert.True(Settings.Parse(new[] { "dns=auto", "dns_v4=none", "dns_v6=none" }).Dns.IsNone);
            Assert.Equal("Yandex", Settings.Parse(new[] { "dns=wat" }).Dns.Describe());
        }

        [Fact]
        public void SerializeRoundTripsEverything()
        {
            var original = new Settings
            {
                LightTheme = true,
                Scope = ProtectionScope.General,
                Policy = StartPolicy.Boot,
                MethodId = "mod9",
                MethodVerified = true,
                DnsChoice = "auto",
                DnsV4 = "opendns",
                DnsV6 = "none",
                SelfHeal = false,
            };
            var copy = Settings.Parse(original.Serialize());
            Assert.True(copy.LightTheme);
            Assert.Equal(ProtectionScope.General, copy.Scope);
            Assert.Equal(StartPolicy.Boot, copy.Policy);
            Assert.Equal("mod9", copy.MethodId);
            Assert.True(copy.MethodVerified);
            Assert.Equal("opendns", copy.DnsV4);
            Assert.Equal("none", copy.DnsV6);
            Assert.False(copy.SelfHeal);
        }

        [Fact]
        public void SerializeKeepsKeysV30Understands()
        {
            var lines = new Settings { Policy = StartPolicy.Discord, MethodId = "wseq" }.Serialize();
            Assert.Contains("auto=1", lines);
            Assert.Contains("method=2", lines);
            var newMethod = new Settings { MethodId = "ttl3" }.Serialize();
            Assert.Contains("method=0", newMethod);
        }

        [Fact]
        public void SaveAndLoadThroughAFile()
        {
            using (var dir = new TempDir())
            {
                var path = Path.Combine(dir.Path, "sub", "settings.txt");
                var s = new Settings { MethodId = "wchk", MethodVerified = true, Policy = StartPolicy.Discord };
                Assert.True(s.Save(path));
                Assert.True(s.Save(path)); // replace path (file exists)
                var loaded = Settings.Load(path);
                Assert.Equal("wchk", loaded.MethodId);
                Assert.Equal(StartPolicy.Discord, loaded.Policy);
                Assert.False(File.Exists(path + ".tmp"));
            }
        }

        [Fact]
        public void MissingFileGivesDefaults()
        {
            using (var dir = new TempDir())
            {
                var s = Settings.Load(dir.File("nope.txt"));
                Assert.Equal("ttl5", s.MethodId);
            }
        }

        [Fact]
        public void UnreadableFileGivesDefaults()
        {
            using (var dir = new TempDir())
            {
                var path = dir.File("settings.txt");
                File.WriteAllText(path, "mode=general");
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.Equal(ProtectionScope.Discord, Settings.Load(path).Scope);
                    Assert.False(new Settings().Save(path));
                }
            }
        }

        [Fact]
        public void BinaryGarbageDoesNotThrow()
        {
            using (var dir = new TempDir())
            {
                var path = dir.File("settings.txt");
                File.WriteAllBytes(path, Enumerable.Range(0, 512).Select(i => (byte)(i * 37)).ToArray());
                var s = Settings.Load(path);
                Assert.NotNull(s);
            }
        }

        [Fact]
        public void SaveToAnInvalidPathReturnsFalse()
        {
            Assert.False(new Settings().Save("Z:\\\0invalid\\settings.txt"));
        }

        [Fact]
        public void FileIsUtf8WithoutBom()
        {
            using (var dir = new TempDir())
            {
                var path = dir.File("settings.txt");
                new Settings().Save(path);
                var bytes = File.ReadAllBytes(path);
                Assert.NotEqual(0xEF, bytes[0]);
            }
        }
    }
}
