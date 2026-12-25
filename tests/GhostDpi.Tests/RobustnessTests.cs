using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GhostDpi;
using Xunit;

namespace GhostDpi.Tests
{
    /// <summary>Failure modes found in review: networks that block the DNS redirect, overlapping operations, rollbacks.</summary>
    public class RobustnessTests
    {
        private static Settings Verified(string method = "ttl5")
        {
            return new Settings { MethodId = method, MethodVerified = true, PolicyStored = true };
        }

        private static List<string> Notes(Harness h)
        {
            var notes = new List<string>();
            h.Controller.Notification += (s, e) => notes.Add(e.Title);
            return notes;
        }

        [Fact]
        public async Task ANetworkThatBlocksTheDnsRedirectIsDetectedAndRetunedWithoutIt()
        {
            using (var h = new Harness(settings: Verified("ttl5")))
            {
                // hotel/office network: UDP to the resolver's alternate port is blocked, so with the redirect nothing resolves
                h.Net.Baseline = () => !(h.Control.Running && h.Control.HasDns);
                h.Net.Targets = () => h.Control.RunningWith("ttl5") && !h.Control.HasDns;
                await h.Controller.StartAsync(true);
                Assert.True(h.Control.HasDns);
                var notes = Notes(h);

                h.Advance(TimeSpan.FromSeconds(25));
                await h.Controller.PollAsync();

                Assert.True(h.Control.RunningWith("ttl5"));
                Assert.False(h.Control.HasDns);
                Assert.Equal("none", h.Reload().DnsV4);
                Assert.Contains("Koruma bu ağda interneti engelliyordu", notes);
                Assert.Contains("Yöntem değiştirildi", notes);
            }
        }

        [Fact]
        public async Task WhenNothingWorksOnSuchANetworkProtectionStaysOffSoTheInternetWorks()
        {
            using (var h = new Harness(settings: Verified("ttl5")))
            {
                h.Net.Baseline = () => !h.Control.Running;
                h.Net.Targets = () => false;
                await h.Controller.StartAsync(true);
                var notes = Notes(h);
                h.Advance(TimeSpan.FromSeconds(25));
                await h.Controller.PollAsync();
                Assert.False(h.Control.Running);
                Assert.Contains("Koruma kapalı", notes);
                Assert.Equal(SvcState.Stopped, h.Controller.ServiceState);
            }
        }

        [Fact]
        public async Task WithSelfHealOffTheServiceIsOnlyStopped()
        {
            var settings = Verified();
            settings.SelfHeal = false;
            using (var h = new Harness(settings: settings))
            {
                h.Net.Baseline = () => !h.Control.Running;
                await h.Controller.StartAsync(true);
                var notes = Notes(h);
                var starts = h.Control.Calls.Count(c => c == "start");
                h.Advance(TimeSpan.FromSeconds(25));
                await h.Controller.PollAsync();
                Assert.False(h.Control.Running);
                Assert.Equal(starts, h.Control.Calls.Count(c => c == "start"));
                Assert.Contains("Koruma durduruldu", notes);
            }
        }

        [Fact]
        public async Task RealOutageLeavesProtectionRunningAndIsNotRecheckedEveryProbe()
        {
            using (var h = new Harness(settings: Verified()))
            {
                h.Net.Baseline = () => false;
                h.Net.Targets = () => false;
                await h.Controller.StartAsync(true);
                var path = h.Control.BinaryPath;

                h.Advance(TimeSpan.FromSeconds(25));
                await h.Controller.PollAsync();
                Assert.True(h.Control.Running);
                Assert.Equal(path, h.Control.BinaryPath);
                var stops = h.Control.Calls.Count(c => c == "stop");
                Assert.Equal(1, stops);

                h.Advance(TimeSpan.FromMinutes(6));
                await h.Controller.PollAsync();
                Assert.Equal(1, h.Control.Calls.Count(c => c == "stop")); // self-check is rate-limited

                h.Advance(TimeSpan.FromMinutes(12));
                await h.Controller.PollAsync();
                Assert.Equal(2, h.Control.Calls.Count(c => c == "stop"));
                Assert.True(h.Control.Running);
                Assert.False(h.Controller.Degraded);
            }
        }

        [Fact]
        public async Task TheConflictDialogKeepsEverythingElseOut()
        {
            using (var h = new Harness(settings: Verified()))
            {
                h.Conflicts.Current.Add(new ConflictInfo(ConflictKind.Service, "zapret"));
                OperationResult concurrent = null;
                UiState stateDuringDialog = null;
                h.Controller.ConflictPrompt = c =>
                {
                    // the timer keeps running inside a modal dialog
                    concurrent = h.Controller.StopAsync().Result;
                    stateDuringDialog = h.Controller.GetUiState();
                    return ConflictChoice.StopThem;
                };
                var result = await h.Controller.StartAsync(true);
                Assert.True(result.Ok);
                Assert.False(concurrent.Ok);
                Assert.Contains("Başka bir işlem", concurrent.Message);
                Assert.False(stateDuringDialog.CanStart);
                Assert.Equal(1, h.Conflicts.Resolved);
                Assert.True(h.Control.Running);
            }
        }

        [Fact]
        public async Task PollingSurvivesFailingDetectors()
        {
            var settings = Verified();
            settings.Policy = StartPolicy.Discord;
            using (var h = new Harness(settings: settings))
            {
                h.Discord.Failure = new InvalidOperationException("access denied");
                await h.Controller.PollAsync();
                await h.Controller.PollAsync();
                h.Discord.Failure = null;
                h.Discord.Open = true;
                await h.Controller.PollAsync();
                Assert.True(h.Control.Running);
            }
        }

        [Fact]
        public async Task ConflictScanFailureDoesNotBlockStarting()
        {
            using (var h = new Harness(settings: Verified()))
            {
                h.Services.Conflicts = new ThrowingConflicts();
                Assert.True((await h.Controller.StartAsync(true)).Ok);
            }
        }

        [Fact]
        public async Task AMethodThatFailsToStartIsNotRememberedAndTheServiceIsRestored()
        {
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true), Verified()))
            {
                h.Control.ExitsAfterStart = p => p.Contains("\" -7 ");
                await h.Controller.RefreshStateAsync();
                var result = await h.Controller.SetMethodAsync("wchk");
                Assert.False(result.Ok);
                Assert.Contains("kapandı", result.Message);
                Assert.Equal("ttl5", h.Settings.MethodId);
                Assert.True(h.Settings.MethodVerified);
                Assert.Equal(Paths.V30BinaryPath, h.Control.BinaryPath);
                Assert.True(h.Control.Running);
                Assert.Equal(SvcState.Running, h.Controller.ServiceState);
            }
        }

        [Fact]
        public async Task AFailedScopeChangeIsRolledBack()
        {
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true), Verified()))
            {
                h.Control.ExitsAfterStart = p => !p.Contains("--blacklist");
                var result = await h.Controller.SetScopeAsync(ProtectionScope.General);
                Assert.False(result.Ok);
                Assert.Equal(ProtectionScope.Discord, h.Settings.Scope);
                Assert.Equal(Paths.V30BinaryPath, h.Control.BinaryPath);
            }
        }

        [Fact]
        public async Task SuccessfulChangesAreSavedOnlyAfterApplying()
        {
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath), Verified()))
            {
                Assert.True((await h.Controller.SetMethodAsync("mod9")).Ok);
                Assert.Equal("mod9", h.Reload().MethodId);
                Assert.Equal("-9", h.Control.Args);
            }
        }

        [Fact]
        public async Task StartupBringsALeftoverTrialMethodBackToTheSavedOne()
        {
            // e.g. the panel was killed in the middle of an auto-tune (upgrade, crash, power loss)
            var trial = BinPathBuilder.Build(Paths.InstallDir,
                new ServiceProfile(MethodCatalog.Find("mod8"), ProtectionScope.Discord, DnsSelection.Of(DnsCatalog.Default)));
            using (var h = new Harness(FakeServiceControl.InstalledWith(trial, running: true), Verified("ttl5")))
            {
                await h.Controller.InitializeAsync();
                Assert.True(h.Control.RunningWith("ttl5"));
                Assert.Equal(Paths.V30BinaryPath, h.Control.BinaryPath);
            }
        }

        [Fact]
        public async Task StartupLeavesAnUnverifiedSetupAlone()
        {
            var trial = BinPathBuilder.Build(Paths.InstallDir,
                new ServiceProfile(MethodCatalog.Find("mod8"), ProtectionScope.Discord, DnsSelection.None));
            using (var h = new Harness(FakeServiceControl.InstalledWith(trial), new Settings()))
            {
                await h.Controller.InitializeAsync();
                Assert.Equal(trial, h.Control.BinaryPath);
                Assert.Empty(h.Control.Calls);
            }
        }

        [Fact]
        public async Task OnlyARealNetworkSwitchTriggersAnEarlyCheck()
        {
            using (var h = new Harness(settings: Verified()))
            {
                h.WorksWith("ttl5");
                await h.Controller.InitializeAsync();
                await h.Controller.StartAsync(true);
                h.Advance(TimeSpan.FromSeconds(25));
                await h.Controller.PollAsync();
                var probes = h.Net.TargetCalls;

                h.Controller.OnNetworkChanged(); // same gateways: IPv6 rotation, DHCP renewal...
                h.Advance(TimeSpan.FromSeconds(10));
                await h.Controller.PollAsync();
                Assert.Equal(probes, h.Net.TargetCalls);

                h.Fingerprint = "net2"; // switched to another network
                h.Controller.OnNetworkChanged();
                h.Advance(TimeSpan.FromSeconds(10));
                await h.Controller.PollAsync();
                Assert.Equal(probes + 1, h.Net.TargetCalls);
            }
        }

        [Fact]
        public void SettingsCloneAndAssignCopyEverything()
        {
            var original = new Settings
            {
                LightTheme = true,
                Scope = ProtectionScope.Browser,
                Policy = StartPolicy.Boot,
                PolicyStored = true,
                MethodId = "mod8",
                MethodVerified = true,
                DnsChoice = "quad9",
                DnsV4 = "none",
                DnsV6 = "opendns",
                SelfHeal = false,
            };
            var copy = original.Clone();
            Assert.Equal(original.Serialize(), copy.Serialize());
            Assert.True(copy.PolicyStored);
            var target = new Settings();
            target.Assign(original);
            Assert.Equal(original.Serialize(), target.Serialize());
            copy.MethodId = "ttl5";
            Assert.Equal("mod8", original.MethodId);
        }

        [Theory]
        [InlineData(1u, false)]
        [InlineData(2u, true)]
        [InlineData(3u, true)]
        [InlineData(4u, false)]
        [InlineData(5u, true)]
        [InlineData(6u, true)]
        [InlineData(7u, false)]
        public void PendingStates(uint state, bool pending)
        {
            Assert.Equal(pending, WindowsServiceControl.IsPending(state));
        }

        [Fact]
        public void PostingToAClosedWindowIsHarmless()
        {
            Sta.Run(() =>
            {
                using (var h = new Harness())
                {
                    var form = new MainForm(h.Controller, false, false, 1f);
                    Assert.False(form.PostToUi(() => { })); // no handle yet
                    Assert.NotEqual(IntPtr.Zero, form.Handle);
                    Assert.True(form.PostToUi(() => { }));
                    form.Dispose();
                    Assert.False(form.PostToUi(() => { }));
                }
            });
        }

        private sealed class ThrowingConflicts : IConflictService
        {
            public IReadOnlyList<ConflictInfo> Find()
            {
                throw new System.ComponentModel.Win32Exception(5);
            }

            public void Resolve(IEnumerable<ConflictInfo> conflicts)
            {
            }
        }
    }

    public class WatchdogNetworkTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private readonly WatchdogOptions _options = new WatchdogOptions();

        [Fact]
        public void RepeatedChangesNeverPushTheProbeBack()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            dog.NetworkChanged(T0);
            for (var i = 1; i <= 5; i++)
            {
                dog.NetworkChanged(T0.AddSeconds(i * 3));
            }
            Assert.True(dog.ShouldProbe(T0 + _options.NetworkSettleDelay, true));
        }

        [Fact]
        public void AChangeBringsADistantProbeForward()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            dog.ProbeCompleted(T0.AddSeconds(20), true, true, true); // next regular probe in 5 minutes
            dog.NetworkChanged(T0.AddMinutes(1));
            Assert.True(dog.ShouldProbe(T0.AddMinutes(1) + _options.NetworkSettleDelay, true));
        }

        [Fact]
        public void FlappingAdaptersGrantAtMostOneEarlyRetunePerInterval()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            dog.ProbeCompleted(T0, false, true, true);
            Assert.Equal(HealAction.Retune, dog.ProbeCompleted(T0.AddSeconds(20), false, true, true));
            dog.RetuneCompleted(T0.AddMinutes(1), false);

            dog.NetworkChanged(T0.AddMinutes(3)); // grant
            dog.ProbeCompleted(T0.AddMinutes(3.2), false, true, true);
            Assert.Equal(HealAction.Retune, dog.ProbeCompleted(T0.AddMinutes(3.5), false, true, true));
            dog.RetuneCompleted(T0.AddMinutes(4), false);

            dog.NetworkChanged(T0.AddMinutes(5)); // within the grant interval: no new grant
            dog.ProbeCompleted(T0.AddMinutes(6), false, true, true);
            Assert.Equal(HealAction.Degraded, dog.ProbeCompleted(T0.AddMinutes(6.5), false, true, true));
        }

        [Fact]
        public void EvenAGrantRespectsTheMinimumGapBetweenRetunes()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            dog.ProbeCompleted(T0, false, true, true);
            dog.ProbeCompleted(T0.AddSeconds(20), false, true, true); // retune
            dog.RetuneCompleted(T0.AddSeconds(25), false);
            dog.NetworkChanged(T0.AddSeconds(30));
            dog.ProbeCompleted(T0.AddSeconds(40), false, true, true);
            Assert.Equal(HealAction.Degraded, dog.ProbeCompleted(T0.AddSeconds(60), false, true, true));
            Assert.Equal(HealAction.Retune, dog.ProbeCompleted(T0.AddMinutes(3), false, true, true));
        }

        [Fact]
        public void SelfCheckIsRateLimitedAndResetByANetworkChange()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            Assert.True(dog.ShouldSelfCheck(T0));
            Assert.False(dog.ShouldSelfCheck(T0.AddMinutes(5)));
            Assert.True(dog.ShouldSelfCheck(T0 + _options.SelfCheckInterval));
            dog.NetworkChanged(T0.AddMinutes(16));
            Assert.True(dog.ShouldSelfCheck(T0.AddMinutes(16.1)));
        }
    }
}
