using System;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using GhostDpi;
using Xunit;

namespace GhostDpi.Tests
{
    public class TunerTests
    {
        private sealed class Rig
        {
            public readonly FakeServiceControl Control;
            public readonly ServiceManager Protection;
            public readonly FakeConnectivity Net = new FakeConnectivity();
            public readonly FakeDnsSelector Dns = new FakeDnsSelector();
            public readonly System.Collections.Generic.List<TuneProgress> Progress = new System.Collections.Generic.List<TuneProgress>();

            public Rig(FakeServiceControl control = null)
            {
                Control = control ?? new FakeServiceControl();
                Protection = new ServiceManager(Control, Paths.InstallDir, _ => true, null, TimeSpan.Zero);
            }

            public Task<TuneResult> Run(string preferred = null, ProtectionScope scope = ProtectionScope.Discord, string dns = "auto",
                CancellationToken ct = default(CancellationToken))
            {
                var tuner = new Tuner(Protection, Net, Dns, TimeSpan.Zero, (t, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    return Task.CompletedTask;
                });
                return tuner.RunAsync(new TuneRequest { Scope = scope, PreferredMethodId = preferred, DnsChoice = dns },
                    new InlineProgress<TuneProgress>(Progress.Add), ct);
            }

            public void WorksWith(params string[] ids)
            {
                Net.Targets = () => ids.Any(Control.RunningWith);
            }
        }

        [Fact]
        public async Task FirstWorkingMethodIsKeptRunning()
        {
            var rig = new Rig();
            rig.WorksWith("ttl5");
            var result = await rig.Run();
            Assert.Equal(TuneOutcome.Found, result.Outcome);
            Assert.Equal("ttl5", result.Profile.Method.Id);
            Assert.True(rig.Control.RunningWith("ttl5"));
            Assert.Single(result.Attempts);
        }

        [Fact]
        public async Task FollowsTheTuningOrderUntilSomethingWorks()
        {
            var rig = new Rig();
            rig.WorksWith("wseq");
            var result = await rig.Run();
            Assert.Equal("wseq", result.Profile.Method.Id);
            Assert.Equal(new[] { "ttl5", "ttl3", "auto", "mod9", "wseq" }, result.Attempts.Select(a => a.Method.Id));
            Assert.All(result.Attempts.Take(4), a => Assert.False(a.Success));
        }

        [Fact]
        public async Task SavedMethodIsTriedFirst()
        {
            var rig = new Rig();
            rig.WorksWith("legacy", "ttl5");
            var result = await rig.Run("legacy");
            Assert.Equal("legacy", result.Profile.Method.Id);
            Assert.Single(result.Attempts);
        }

        [Fact]
        public async Task NoInternetChangesNothing()
        {
            var rig = new Rig(FakeServiceControl.InstalledWith(Paths.V30BinaryPath));
            rig.Net.Baseline = () => false;
            var result = await rig.Run();
            Assert.Equal(TuneOutcome.NoInternet, result.Outcome);
            Assert.Empty(rig.Control.Calls);
            Assert.Equal(0, rig.Net.TargetCalls);
        }

        [Fact]
        public async Task ABrokenRunningServiceIsNotMistakenForNoInternet()
        {
            var rig = new Rig(FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true));
            rig.Net.Baseline = () => !rig.Control.Running; // our own service breaks everything
            rig.WorksWith("auto");
            var result = await rig.Run();
            Assert.Equal(TuneOutcome.Found, result.Outcome);
            Assert.Equal("auto", result.Profile.Method.Id);
            Assert.Equal(2, rig.Net.BaselineCalls); // once with the old service, once after stopping it
        }

        [Fact]
        public async Task RealNoInternetWithRunningServiceRestoresIt()
        {
            var rig = new Rig(FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true));
            rig.Net.Baseline = () => false;
            var result = await rig.Run();
            Assert.Equal(TuneOutcome.NoInternet, result.Outcome);
            Assert.True(rig.Control.Running);
            Assert.Equal(Paths.V30BinaryPath, rig.Control.BinaryPath);
        }

        [Fact]
        public async Task WhenNothingWorksTheServiceIsRestoredExactly()
        {
            var rig = new Rig(FakeServiceControl.InstalledWith(Paths.V30BinaryPath, mode: ServiceStartMode.Automatic));
            var result = await rig.Run();
            Assert.Equal(TuneOutcome.NoneWorked, result.Outcome);
            Assert.False(rig.Control.Running);
            Assert.Equal(Paths.V30BinaryPath, rig.Control.BinaryPath);
            Assert.Equal(ServiceStartMode.Automatic, rig.Control.StartMode);
            Assert.Contains("IP düzeyinde", result.Message);
        }

        [Fact]
        public async Task WhenNothingWorksAFreshInstallIsRemovedAgain()
        {
            var rig = new Rig();
            var result = await rig.Run();
            Assert.Equal(TuneOutcome.NoneWorked, result.Outcome);
            Assert.False(rig.Control.Installed);
        }

        [Fact]
        public async Task SecondRoundRunsWithoutDnsRedirect()
        {
            var rig = new Rig();
            rig.Net.Targets = () => rig.Control.RunningWith("ttl3") && !rig.Control.HasDns;
            var result = await rig.Run();
            Assert.Equal(TuneOutcome.Found, result.Outcome);
            Assert.True(result.Profile.Dns.IsNone);
            Assert.Equal(MethodCatalog.All.Count + 2, result.Attempts.Count);
        }

        [Fact]
        public async Task NoSecondRoundWhenDnsIsAlreadyOff()
        {
            var rig = new Rig();
            var result = await rig.Run(dns: "none");
            Assert.Equal(MethodCatalog.All.Count, result.Attempts.Count);
            Assert.All(result.Attempts, a => Assert.True(a.Dns.IsNone));
        }

        [Fact]
        public async Task AutoDnsSelectionIsUsed()
        {
            var rig = new Rig();
            rig.Dns.Result = DnsSelection.Of(DnsCatalog.Find("opendns"));
            rig.WorksWith("ttl5");
            var result = await rig.Run();
            Assert.Equal("opendns", result.Profile.Dns.V4.Id);
            Assert.Contains("208.67.222.222", rig.Control.BinaryPath);
            Assert.Equal(new[] { "auto" }, rig.Dns.Choices);
        }

        [Theory]
        [InlineData(ProtectionScope.Browser)]
        [InlineData(ProtectionScope.General)]
        public async Task AMethodThatBreaksOtherSitesIsRejectedWhenOtherSitesAreCovered(object scope)
        {
            var rig = new Rig();
            rig.WorksWith("ttl5", "ttl3");
            rig.Net.Baseline = () => !rig.Control.RunningWith("ttl5");
            var result = await rig.Run(scope: (ProtectionScope)scope);
            Assert.Equal("ttl3", result.Profile.Method.Id);
            Assert.Equal((ProtectionScope)scope, result.Profile.Scope);
            Assert.Contains("diğer siteler", result.Attempts[0].Detail);
        }

        [Fact]
        public async Task AMethodThatCannotStartIsSkipped()
        {
            var rig = new Rig();
            rig.Control.ExitsAfterStart = path => path.Contains("-5 --set-ttl 5");
            rig.WorksWith("ttl5", "ttl3");
            var result = await rig.Run();
            Assert.Equal("ttl3", result.Profile.Method.Id);
            Assert.StartsWith("hata", result.Attempts[0].Detail);
        }

        [Fact]
        public async Task MissingFilesStopTheSearchImmediately()
        {
            var control = new FakeServiceControl();
            var rig = new Rig(control);
            var protection = new ServiceManager(control, Paths.InstallDir, _ => false, null, TimeSpan.Zero);
            var tuner = new Tuner(protection, rig.Net, rig.Dns, TimeSpan.Zero, (t, c) => Task.CompletedTask);
            var result = await tuner.RunAsync(new TuneRequest(), null, CancellationToken.None);
            Assert.Equal(TuneOutcome.Error, result.Outcome);
            Assert.Single(result.Attempts);
            Assert.Contains("Eksik dosya", result.Message);
        }

        [Fact]
        public async Task WhenEveryStartFailsTheErrorIsShownInsteadOfNoneWorked()
        {
            var rig = new Rig();
            rig.Control.StartFailure = _ => ProtectionException.FromWin32(1275, "Servis başlatılamadı");
            var result = await rig.Run();
            Assert.Equal(TuneOutcome.Error, result.Outcome);
            Assert.Contains("engelledi", result.Message);
        }

        [Fact]
        public async Task CancellationRestoresTheService()
        {
            var rig = new Rig(FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true));
            using (var cts = new CancellationTokenSource())
            {
                rig.Net.OnTargets = () =>
                {
                    if (rig.Net.TargetCalls == 3)
                    {
                        cts.Cancel();
                    }
                };
                var result = await rig.Run(ct: cts.Token);
                Assert.Equal(TuneOutcome.Cancelled, result.Outcome);
                Assert.True(rig.Control.Running);
                Assert.Equal(Paths.V30BinaryPath, rig.Control.BinaryPath);
            }
        }

        [Fact]
        public async Task ProgressCountsEveryStep()
        {
            var rig = new Rig();
            rig.WorksWith("auto");
            await rig.Run();
            var steps = rig.Progress.Where(p => p.Total > 0).ToList();
            Assert.Equal(new[] { 1, 2, 3 }, steps.Select(p => p.Step));
            Assert.All(steps, p => Assert.Equal(MethodCatalog.All.Count * 2, p.Total));
            Assert.Contains("Auto-TTL", steps.Last().Text);
        }

        [Fact]
        public async Task ProgressMayBeNull()
        {
            var rig = new Rig();
            rig.WorksWith("ttl5");
            var tuner = new Tuner(rig.Protection, rig.Net, rig.Dns, TimeSpan.Zero, (t, c) => Task.CompletedTask);
            var result = await tuner.RunAsync(new TuneRequest(), null, CancellationToken.None);
            Assert.True(result.Success);
        }

        [Fact]
        public async Task UnexpectedExceptionsBecomeErrorsAndRestore()
        {
            var rig = new Rig(FakeServiceControl.InstalledWith(Paths.V30BinaryPath));
            rig.Net.Targets = () => throw new InvalidOperationException("boom");
            var result = await rig.Run();
            Assert.Equal(TuneOutcome.Error, result.Outcome);
            Assert.Equal("boom", result.Message);
            Assert.Equal(Paths.V30BinaryPath, rig.Control.BinaryPath);
        }

        [Fact]
        public void ConstructorValidates()
        {
            var rig = new Rig();
            Assert.Throws<ArgumentNullException>(() => new Tuner(null, rig.Net, rig.Dns));
            Assert.Throws<ArgumentNullException>(() => new Tuner(rig.Protection, null, rig.Dns));
            Assert.Throws<ArgumentNullException>(() => new Tuner(rig.Protection, rig.Net, null));
        }

        [Fact]
        public void AttemptText()
        {
            var attempt = new TuneAttempt(MethodCatalog.Default, DnsSelection.None, false, "discord.com: zaman aşımı");
            Assert.Equal("Standart - TTL 5 / DNS Kapalı: başarısız - discord.com: zaman aşımı", attempt.ToString());
        }
    }

    public class WatchdogTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private readonly WatchdogOptions _options = new WatchdogOptions();

        [Fact]
        public void NothingHappensWhileProtectionIsOff()
        {
            var dog = new Watchdog(_options);
            Assert.False(dog.ShouldProbe(T0, false));
            Assert.False(dog.ShouldProbe(T0.AddHours(5), false));
        }

        [Fact]
        public void FirstProbeComesShortlyAfterStart()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            Assert.False(dog.ShouldProbe(T0.AddSeconds(5), true));
            Assert.True(dog.ShouldProbe(T0 + _options.AfterStartDelay, true));
        }

        [Fact]
        public void AlreadyRunningProtectionIsPickedUp()
        {
            var dog = new Watchdog(_options);
            Assert.False(dog.ShouldProbe(T0, true));
            Assert.True(dog.ShouldProbe(T0 + _options.AfterStartDelay, true));
        }

        [Fact]
        public void HealthyProbeSchedulesTheNextRegularCheck()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            dog.ProbeStarted(T0);
            Assert.Equal(HealAction.Healthy, dog.ProbeCompleted(T0, true, true, true));
            Assert.False(dog.ShouldProbe(T0.AddMinutes(4), true));
            Assert.True(dog.ShouldProbe(T0 + _options.CheckInterval, true));
        }

        [Fact]
        public void OneFailureOnlyTriggersARecheck()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            Assert.Equal(HealAction.Recheck, dog.ProbeCompleted(T0, false, true, true));
            Assert.Equal(1, dog.Failures);
            Assert.True(dog.ShouldProbe(T0 + _options.RecheckInterval, true));
            Assert.False(dog.Degraded);
        }

        [Fact]
        public void TwoFailuresTriggerARetune()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            dog.ProbeCompleted(T0, false, true, true);
            Assert.Equal(HealAction.Retune, dog.ProbeCompleted(T0.AddSeconds(20), false, true, true));
        }

        [Fact]
        public void NoInternetIsNotOurProblem()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            Assert.Equal(HealAction.NoInternet, dog.ProbeCompleted(T0, false, false, true));
            Assert.Equal(HealAction.NoInternet, dog.ProbeCompleted(T0.AddSeconds(30), false, false, true));
            Assert.Equal(0, dog.Failures);
            Assert.False(dog.Degraded);
        }

        [Fact]
        public void DisabledHealingMarksDegradedOnly()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            dog.ProbeCompleted(T0, false, true, false);
            Assert.Equal(HealAction.Degraded, dog.ProbeCompleted(T0.AddSeconds(20), false, true, false));
            Assert.True(dog.Degraded);
            Assert.Equal(HealAction.Healthy, dog.ProbeCompleted(T0.AddMinutes(5), true, true, false));
            Assert.False(dog.Degraded);
        }

        [Fact]
        public void RetunesAreRateLimited()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            dog.ProbeCompleted(T0, false, true, true);
            Assert.Equal(HealAction.Retune, dog.ProbeCompleted(T0.AddSeconds(20), false, true, true));
            dog.RetuneCompleted(T0.AddMinutes(1), false);
            dog.ProbeCompleted(T0.AddMinutes(6), false, true, true);
            Assert.Equal(HealAction.Degraded, dog.ProbeCompleted(T0.AddMinutes(7), false, true, true));
            Assert.Equal(HealAction.Degraded, dog.ProbeCompleted(T0.AddMinutes(12), false, true, true));
            // already confirmed broken: once the cooldown is over the next failure retunes right away
            var later = T0 + _options.RetuneCooldown + TimeSpan.FromMinutes(1);
            Assert.Equal(HealAction.Retune, dog.ProbeCompleted(later, false, true, true));
            Assert.Equal(HealAction.Recheck, dog.ProbeCompleted(later.AddMinutes(5), false, true, true));
        }

        [Fact]
        public void NetworkChangeAllowsOneImmediateRetune()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            dog.ProbeCompleted(T0, false, true, true);
            dog.ProbeCompleted(T0.AddSeconds(20), false, true, true); // retune #1
            dog.RetuneCompleted(T0.AddMinutes(1), false);

            var change = T0.AddMinutes(2);
            dog.NetworkChanged(change);
            Assert.False(dog.ShouldProbe(change.AddSeconds(2), true));
            Assert.True(dog.ShouldProbe(change + _options.NetworkSettleDelay, true));
            dog.ProbeCompleted(change.AddSeconds(10), false, true, true);
            Assert.Equal(HealAction.Retune, dog.ProbeCompleted(change.AddSeconds(30), false, true, true));
            dog.ProbeCompleted(change.AddMinutes(5), false, true, true);
            Assert.Equal(HealAction.Degraded, dog.ProbeCompleted(change.AddMinutes(6), false, true, true));
        }

        [Fact]
        public void SuccessfulRetuneClearsDegraded()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            dog.RetuneCompleted(T0, false);
            Assert.True(dog.Degraded);
            dog.RetuneCompleted(T0.AddMinutes(1), true);
            Assert.False(dog.Degraded);
            Assert.False(dog.ShouldProbe(T0.AddMinutes(2), true));
        }

        [Fact]
        public void StoppingResetsEverything()
        {
            var dog = new Watchdog(_options);
            dog.ProtectionStarted(T0);
            dog.ProbeCompleted(T0, false, true, true);
            dog.ShouldProbe(T0, false);
            Assert.Equal(0, dog.Failures);
            Assert.False(dog.Degraded);
        }
    }

    public class DiscordWatcherTests
    {
        [Fact]
        public void DiscordOpeningStartsProtection()
        {
            var watcher = new DiscordWatcher();
            Assert.Equal(WatchCommand.None, watcher.Update(false, SvcState.Stopped));
            Assert.Equal(WatchCommand.Start, watcher.Update(true, SvcState.Stopped));
        }

        [Fact]
        public void DiscordClosingStopsProtection()
        {
            var watcher = new DiscordWatcher();
            watcher.Update(true, SvcState.Running);
            Assert.Equal(WatchCommand.Stop, watcher.Update(false, SvcState.Running));
        }

        [Fact]
        public void UserCanStopWhileDiscordStaysOpen()
        {
            // v3.0 restarted the service two seconds later
            var watcher = new DiscordWatcher();
            watcher.Update(true, SvcState.Stopped);
            Assert.Equal(WatchCommand.None, watcher.Update(true, SvcState.Stopped));
            Assert.Equal(WatchCommand.None, watcher.Update(true, SvcState.Stopped));
        }

        [Fact]
        public void UserCanStartWhileDiscordStaysClosed()
        {
            // v3.0 stopped the service two seconds later
            var watcher = new DiscordWatcher();
            watcher.Update(false, SvcState.Stopped);
            Assert.Equal(WatchCommand.None, watcher.Update(false, SvcState.Running));
        }

        [Fact]
        public void FirstObservationActsOnTheCurrentState()
        {
            Assert.Equal(WatchCommand.Start, new DiscordWatcher().Update(true, SvcState.NotInstalled));
            Assert.Equal(WatchCommand.Stop, new DiscordWatcher().Update(false, SvcState.Running));
            Assert.Equal(WatchCommand.None, new DiscordWatcher().Update(true, SvcState.Running));
            Assert.Equal(WatchCommand.None, new DiscordWatcher().Update(true, SvcState.Busy));
        }

        [Fact]
        public void ResetForgetsTheLastState()
        {
            var watcher = new DiscordWatcher();
            watcher.Update(true, SvcState.Running);
            watcher.Reset();
            Assert.Equal(WatchCommand.None, watcher.Update(true, SvcState.Running));
            watcher.Reset();
            Assert.Equal(WatchCommand.Start, watcher.Update(true, SvcState.Stopped));
        }
    }
}
