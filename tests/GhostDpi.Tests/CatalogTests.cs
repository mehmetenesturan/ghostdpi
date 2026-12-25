using System.Linq;
using System.Net;
using GhostDpi;
using Xunit;

namespace GhostDpi.Tests
{
    public class MethodCatalogTests
    {
        [Theory]
        [InlineData(0, "ttl5", "-5 --set-ttl 5")]
        [InlineData(1, "auto", "-5")]
        [InlineData(2, "wseq", "-6")]
        [InlineData(3, "legacy", "-4 --set-ttl 5")]
        public void V30IndexesMapToTheSameArguments(int legacyIndex, string id, string args)
        {
            var method = MethodCatalog.FromLegacyIndex(legacyIndex);
            Assert.Equal(id, method.Id);
            Assert.Equal(args, method.Args);
            Assert.Same(method, MethodCatalog.All[legacyIndex]);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(4)]
        [InlineData(99)]
        public void UnknownLegacyIndexIsNull(int index)
        {
            Assert.Null(MethodCatalog.FromLegacyIndex(index));
        }

        [Theory]
        [InlineData("ttl3", "--set-ttl 3")]
        [InlineData("mod9", "-9")]
        [InlineData("wchk", "-7")]
        [InlineData("mod8", "-8")]
        public void GoodbyeDpiTurkeyPresetsAreCovered(string id, string args)
        {
            Assert.Equal(args, MethodCatalog.Find(id).Args);
        }

        [Fact]
        public void IdsAreUniqueAndLowerCase()
        {
            var ids = MethodCatalog.All.Select(m => m.Id).ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());
            Assert.All(ids, id => Assert.Equal(id.ToLowerInvariant(), id));
        }

        [Fact]
        public void ArgumentsAreUnique()
        {
            var args = MethodCatalog.All.Select(m => m.Args).ToList();
            Assert.Equal(args.Count, args.Distinct().Count());
        }

        [Fact]
        public void EveryMethodHasNameAndHint()
        {
            Assert.All(MethodCatalog.All, m =>
            {
                Assert.False(string.IsNullOrWhiteSpace(m.Name));
                Assert.False(string.IsNullOrWhiteSpace(m.Hint));
                Assert.Equal(m.Name, m.ToString());
            });
        }

        [Fact]
        public void ArgumentsNeverContainBlacklistOrDns()
        {
            // those are added by BinPathBuilder from the profile
            Assert.All(MethodCatalog.All, m =>
            {
                Assert.DoesNotContain("--blacklist", m.Args);
                Assert.DoesNotContain("--dns", m.Args);
            });
        }

        [Fact]
        public void TuningOrderContainsEveryMethodOnce()
        {
            Assert.Equal(MethodCatalog.All.Count, MethodCatalog.TuningOrder.Count);
            Assert.Equal(MethodCatalog.All.Select(m => m.Id).OrderBy(x => x),
                MethodCatalog.TuningOrder.OrderBy(x => x));
        }

        [Fact]
        public void TuningStartsWithTheTurkeyDefault()
        {
            Assert.Equal("ttl5", MethodCatalog.TuningOrder[0]);
            Assert.Equal("ttl5", MethodCatalog.Default.Id);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("nonexistent")]
        public void OrderForTuningWithoutPreferenceFollowsTuningOrder(string preferred)
        {
            var order = MethodCatalog.OrderForTuning(preferred).Select(m => m.Id);
            Assert.Equal(MethodCatalog.TuningOrder, order);
        }

        [Theory]
        [InlineData("wseq")]
        [InlineData("legacy")]
        [InlineData("MOD9")]
        public void OrderForTuningPutsPreferredFirstWithoutDuplicates(string preferred)
        {
            var order = MethodCatalog.OrderForTuning(preferred);
            Assert.Equal(preferred.ToLowerInvariant(), order[0].Id);
            Assert.Equal(MethodCatalog.All.Count, order.Count);
            Assert.Equal(order.Count, order.Distinct().Count());
        }

        [Theory]
        [InlineData("TTL5")]
        [InlineData(" ttl5 ")]
        public void FindIsCaseAndSpaceInsensitive(string id)
        {
            Assert.Same(MethodCatalog.Default, MethodCatalog.Find(id));
        }

        [Fact]
        public void FindOrDefaultFallsBack()
        {
            Assert.Same(MethodCatalog.Default, MethodCatalog.FindOrDefault("??"));
            Assert.Equal(-1, MethodCatalog.IndexOf("??"));
            Assert.Equal(4, MethodCatalog.IndexOf("ttl3"));
        }
    }

    public class DnsCatalogTests
    {
        [Fact]
        public void YandexIsTheFirstAndMatchesV30()
        {
            var yandex = DnsCatalog.Providers[0];
            Assert.Equal("yandex", yandex.Id);
            Assert.Equal("77.88.8.8", yandex.V4Address);
            Assert.Equal(1253, yandex.V4Port);
            Assert.Equal("2a02:6b8::feed:0ff", yandex.V6Address);
            Assert.Equal(1253, yandex.V6Port);
        }

        [Fact]
        public void EveryProviderUsesAnAlternatePortAndValidAddresses()
        {
            Assert.All(DnsCatalog.Providers, p =>
            {
                Assert.NotEqual(53, p.V4Port);
                Assert.Equal(System.Net.Sockets.AddressFamily.InterNetwork, IPAddress.Parse(p.V4Address).AddressFamily);
                Assert.Equal(System.Net.Sockets.AddressFamily.InterNetworkV6, IPAddress.Parse(p.V6Address).AddressFamily);
                Assert.InRange(p.V4Port, 1, 65535);
                Assert.Equal(p.V4Port, p.V4Endpoint.Port);
                Assert.Equal(p.V6Port, p.V6Endpoint.Port);
            });
        }

        [Fact]
        public void ChoicesAreAutoProvidersAndOff()
        {
            Assert.Equal(DnsCatalog.Auto, DnsCatalog.Choices.First());
            Assert.Equal(DnsCatalog.Off, DnsCatalog.Choices.Last());
            Assert.Equal(DnsCatalog.Providers.Select(p => p.Id), DnsCatalog.Choices.Skip(1).Take(DnsCatalog.Providers.Count));
        }

        [Theory]
        [InlineData("auto", "auto")]
        [InlineData("AUTO", "auto")]
        [InlineData("none", "none")]
        [InlineData("Quad9", "quad9")]
        [InlineData("bogus", "auto")]
        [InlineData("", "auto")]
        [InlineData(null, "auto")]
        public void NormalizeChoice(string input, string expected)
        {
            Assert.Equal(expected, DnsCatalog.NormalizeChoice(input));
        }

        [Fact]
        public void ChoiceLabelsAreShortAndDistinct()
        {
            var labels = DnsCatalog.Choices.Select(DnsCatalog.ChoiceLabel).ToList();
            Assert.Equal(labels.Count, labels.Distinct().Count());
            Assert.All(labels, l => Assert.True(l.Length <= 24, l));
        }

        [Fact]
        public void SelectionDescriptions()
        {
            var yandex = DnsCatalog.Find("yandex");
            var quad9 = DnsCatalog.Find("quad9");
            Assert.Equal("Kapalı", DnsSelection.None.Describe());
            Assert.Equal("Yandex", DnsSelection.Of(yandex).Describe());
            Assert.Equal("Yandex / IPv6: Quad9", new DnsSelection(yandex, quad9).Describe());
            Assert.Equal("Quad9 (yalnız IPv6)", new DnsSelection(null, quad9).Describe());
            Assert.True(DnsSelection.None.IsNone);
            Assert.Same(DnsSelection.None, DnsSelection.Of(null));
        }

        [Theory]
        [InlineData("yandex", "yandex", "yandex", "yandex")]
        [InlineData("none", "none", null, null)]
        [InlineData("garbage", "opendns", null, "opendns")]
        public void SelectionFromIds(string v4, string v6, string expectedV4, string expectedV6)
        {
            var selection = DnsSelection.FromIds(v4, v6);
            Assert.Equal(expectedV4, selection.V4?.Id);
            Assert.Equal(expectedV6, selection.V6?.Id);
        }
    }

    public class BinPathBuilderTests
    {
        private static ServiceProfile Profile(string method, ProtectionScope scope, DnsSelection dns)
        {
            return new ServiceProfile(MethodCatalog.Find(method), scope, dns);
        }

        [Fact]
        public void DefaultProfileReproducesTheV30CommandLineExactly()
        {
            var path = BinPathBuilder.Build(Paths.InstallDir, new Settings().Profile);
            Assert.Equal(Paths.V30BinaryPath, path);
        }

        [Fact]
        public void TrailingBackslashInInstallDirDoesNotChangeTheResult()
        {
            Assert.Equal(Paths.V30BinaryPath, BinPathBuilder.Build(Paths.InstallDir + "\\", new Settings().Profile));
        }

        [Fact]
        public void GeneralModeHasNoBlacklist()
        {
            var path = BinPathBuilder.Build(Paths.InstallDir, Profile("ttl5", ProtectionScope.General, DnsSelection.Of(DnsCatalog.Default)));
            Assert.DoesNotContain("--blacklist", path);
            Assert.DoesNotContain("--app-list", path);
            Assert.Contains("--dns-addr 77.88.8.8", path);
        }

        [Fact]
        public void BrowserScopeAddsTheProgramListToTheDiscordList()
        {
            var path = BinPathBuilder.Build(Paths.InstallDir, Profile("ttl5", ProtectionScope.Browser, DnsSelection.None));
            Assert.Equal("\"C:\\Program Files\\GhostDPI\\x86_64\\goodbyedpi-browser.exe\" -5 --set-ttl 5 --blacklist "
                + "\"C:\\Program Files\\GhostDPI\\discord-blacklist.txt\" --app-list "
                + "\"C:\\Program Files\\GhostDPI\\browser-list.txt\"", path);
        }

        [Fact]
        public void NoDnsMeansNoDnsOptions()
        {
            var path = BinPathBuilder.Build(Paths.InstallDir, Profile("mod9", ProtectionScope.Discord, DnsSelection.None));
            Assert.Equal("\"C:\\Program Files\\GhostDPI\\x86_64\\goodbyedpi.exe\" -9 --blacklist "
                + "\"C:\\Program Files\\GhostDPI\\discord-blacklist.txt\"", path);
        }

        [Fact]
        public void Ipv4OnlySelectionOmitsIpv6Options()
        {
            var path = BinPathBuilder.Build(Paths.InstallDir,
                Profile("ttl3", ProtectionScope.General, new DnsSelection(DnsCatalog.Find("quad9"), null)));
            Assert.EndsWith("--set-ttl 3 --dns-addr 9.9.9.9 --dns-port 9953", path);
            Assert.DoesNotContain("dnsv6", path);
        }

        [Fact]
        public void MixedProvidersUseEachOwnAddressAndPort()
        {
            var path = BinPathBuilder.Build(Paths.InstallDir,
                Profile("auto", ProtectionScope.General, new DnsSelection(DnsCatalog.Find("opendns"), DnsCatalog.Find("quad9"))));
            Assert.Contains("--dns-addr 208.67.222.222 --dns-port 5353", path);
            Assert.Contains("--dnsv6-addr 2620:fe::fe --dnsv6-port 9953", path);
        }

        [Theory]
        [MemberData(nameof(AllProfiles))]
        public void PortsAlwaysFollowTheirAddress(string method, object scopeValue, string dns)
        {
            var scope = (ProtectionScope)scopeValue;
            // goodbyedpi exits if --dns-port comes before --dns-addr
            var path = BinPathBuilder.Build(Paths.InstallDir, Profile(method, scope, DnsSelection.Of(DnsCatalog.Find(dns))));
            var addr = path.IndexOf("--dns-addr ", System.StringComparison.Ordinal);
            var port = path.IndexOf("--dns-port ", System.StringComparison.Ordinal);
            var addr6 = path.IndexOf("--dnsv6-addr ", System.StringComparison.Ordinal);
            var port6 = path.IndexOf("--dnsv6-port ", System.StringComparison.Ordinal);
            Assert.True(addr >= 0 && port > addr);
            Assert.True(addr6 >= 0 && port6 > addr6);
            var exe = scope == ProtectionScope.Browser ? "goodbyedpi-browser.exe" : "goodbyedpi.exe";
            Assert.StartsWith("\"C:\\Program Files\\GhostDPI\\x86_64\\" + exe + "\" " + MethodCatalog.Find(method).Args, path);
            Assert.Equal(scope != ProtectionScope.General, path.Contains("--blacklist"));
            Assert.Equal(scope == ProtectionScope.Browser, path.Contains("--app-list"));
        }

        public static System.Collections.Generic.IEnumerable<object[]> AllProfiles()
        {
            foreach (var method in MethodCatalog.All)
            {
                foreach (var provider in DnsCatalog.Providers)
                {
                    foreach (var scope in ScopeCatalog.All)
                    {
                        yield return new object[] { method.Id, scope, provider.Id };
                    }
                }
            }
        }

        [Theory]
        [InlineData("a  b", "a b")]
        [InlineData(" A B ", "a b")]
        [InlineData("a\tb", "a b")]
        public void EquivalentIgnoresCaseAndSpacing(string left, string right)
        {
            Assert.True(BinPathBuilder.Equivalent(left, right));
        }

        [Fact]
        public void EquivalentDetectsRealDifferences()
        {
            Assert.False(BinPathBuilder.Equivalent(Paths.V30BinaryPath, Paths.V30BinaryPath.Replace("-5 --set-ttl 5", "-5")));
            Assert.False(BinPathBuilder.Equivalent(null, "x"));
            Assert.True(BinPathBuilder.Equivalent(null, null));
        }

        [Fact]
        public void BuildRejectsMissingInput()
        {
            Assert.Throws<System.ArgumentException>(() => BinPathBuilder.Build("", new Settings().Profile));
            Assert.Throws<System.ArgumentNullException>(() => BinPathBuilder.Build(Paths.InstallDir, null));
            Assert.Throws<System.ArgumentNullException>(() => new ServiceProfile(null, ProtectionScope.Discord, null));
        }

        [Fact]
        public void ProfileDescribeAndCopies()
        {
            var profile = Profile("ttl5", ProtectionScope.Discord, DnsSelection.Of(DnsCatalog.Default));
            Assert.Equal("Standart - TTL 5 · Sadece Discord · DNS: Yandex", profile.Describe());
            Assert.Equal("Discord + tarayıcı", Profile("ttl5", ProtectionScope.Browser, DnsSelection.None).ScopeName);
            Assert.Equal("Tüm internet", Profile("ttl5", ProtectionScope.General, DnsSelection.None).ScopeName);
            Assert.Equal(ProtectionScope.Browser, Profile("ttl5", ProtectionScope.Browser, null).WithDns(null).WithMethod(MethodCatalog.Default).Scope);
            Assert.Equal("auto", profile.WithMethod(MethodCatalog.Find("auto")).Method.Id);
            Assert.True(profile.WithDns(DnsSelection.None).Dns.IsNone);
            Assert.True(new ServiceProfile(MethodCatalog.Default, ProtectionScope.Discord, null).Dns.IsNone);
        }
    }
}
