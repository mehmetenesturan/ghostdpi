using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceProcess;
using System.Threading.Tasks;
using GhostDpi;
using Xunit;

namespace GhostDpi.Tests
{
    public class AppControllerTests
    {
        private static Settings Verified(string method = "ttl5")
        {
            return new Settings { MethodId = method, MethodVerified = true, PolicyStored = true };
        }

        [Fact]
        public async Task FirstStartAutoTunesAndSavesTheResult()
        {
            using (var h = new Harness())
            {
                h.WorksWith("ttl3");
                var result = await h.Controller.ToggleAsync();
                Assert.True(result.Ok);
                Assert.True(h.Control.RunningWith("ttl3"));
                Assert.Equal(SvcState.Running, h.Controller.ServiceState);
                var saved = h.Reload();
                Assert.Equal("ttl3", saved.MethodId);
                Assert.True(saved.MethodVerified);
                Assert.Equal("yandex", saved.DnsV4);
            }
        }

        [Fact]
        public async Task VerifiedStartDoesNotTuneAgain()
        {
            using (var h = new Harness(settings: Verified("wseq")))
            {
                var result = await h.Controller.StartAsync(true);
                Assert.True(result.Ok);
                Assert.True(h.Control.RunningWith("wseq"));
                Assert.Equal(0, h.Net.TargetCalls);
            }
        }

        [Fact]
        public async Task StartAfterServiceRemovalReinstallsTheSavedMethod()
        {
            // v3.0 forgot the method and auto-tuned from scratch here
            using (var h = new Harness(settings: Verified("mod9")))
            {
                await h.Controller.StartAsync(true);
                await h.Controller.RemoveServiceAsync();
                Assert.False(h.Control.Installed);
                await h.Controller.StartAsync(true);
                Assert.True(h.Control.RunningWith("mod9"));
                Assert.Equal(0, h.Net.TargetCalls);
            }
        }

        [Fact]
        public async Task ToggleStopsARunningService()
        {
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true), Verified()))
            {
                await h.Controller.RefreshStateAsync();
                var result = await h.Controller.ToggleAsync();
                Assert.True(result.Ok);
                Assert.False(h.Control.Running);
                Assert.Equal(SvcState.Stopped, h.Controller.ServiceState);
            }
        }

        [Fact]
        public async Task FailedTuneReturnsTheMessageAndLeavesSettingsUnverified()
        {
            using (var h = new Harness())
            {
                var result = await h.Controller.ToggleAsync();
                Assert.False(result.Ok);
                Assert.Contains("Hiçbir yöntem", result.Message);
                Assert.False(h.Settings.MethodVerified);
                Assert.False(h.Control.Installed);
            }
        }

        [Fact]
        public async Task StartErrorsAreTranslated()
        {
            using (var h = new Harness(settings: Verified()))
            {
                h.Control.StartFailure = _ => ProtectionException.FromWin32(577, "Servis başlatılamadı");
                var result = await h.Controller.StartAsync(true);
                Assert.False(result.Ok);
                Assert.Contains("imza", result.Message);
                Assert.False(h.Controller.IsBusy);
            }
        }

        [Fact]
        public async Task BootPolicyCreatesAnAutoStartService()
        {
            var settings = Verified();
            settings.Policy = StartPolicy.Boot;
            using (var h = new Harness(settings: settings))
            {
                await h.Controller.StartAsync(true);
                Assert.Equal(ServiceStartMode.Automatic, h.Control.StartMode);
            }
        }

        [Fact]
        public async Task ChangingPolicyUpdatesTheServiceStartMode()
        {
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath), Verified()))
            {
                await h.Controller.SetPolicyAsync(StartPolicy.Boot);
                Assert.Equal(ServiceStartMode.Automatic, h.Control.StartMode);
                await h.Controller.SetPolicyAsync(StartPolicy.Discord);
                Assert.Equal(ServiceStartMode.Manual, h.Control.StartMode);
                Assert.Equal(StartPolicy.Discord, h.Reload().Policy);
            }
        }

        [Fact]
        public async Task UnstoredPolicyIsDerivedFromAnAutoStartService()
        {
            var settings = new Settings { MethodVerified = true };
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath, mode: ServiceStartMode.Automatic), settings))
            {
                await h.Controller.InitializeAsync();
                Assert.Equal(StartPolicy.Boot, h.Settings.Policy);
            }
        }

        [Fact]
        public async Task StoredPolicyIsNotOverriddenByTheService()
        {
            // this user's real setup: "Discord" policy, service set to auto-start by hand
            var settings = Settings.Parse(new[] { "auto=1", "method=0", "verified=1" });
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath, mode: ServiceStartMode.Automatic), settings))
            {
                await h.Controller.InitializeAsync();
                Assert.Equal(StartPolicy.Discord, h.Settings.Policy);
                Assert.Empty(h.Control.Calls);
            }
        }

        [Fact]
        public async Task InitializeRepairsAnOutdatedStartupTask()
        {
            using (var h = new Harness())
            {
                h.Startup.Enabled = true;
                h.Startup.Outdated = true;
                await h.Controller.InitializeAsync();
                Assert.Equal(1, h.Startup.Repairs);
            }
        }

        [Fact]
        public async Task ScopeChangeReconfiguresARunningService()
        {
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true), Verified()))
            {
                var result = await h.Controller.SetScopeAsync(ProtectionScope.General);
                Assert.True(result.Ok);
                Assert.True(h.Control.Running);
                Assert.DoesNotContain("--blacklist", h.Control.BinaryPath);
                Assert.Equal(ProtectionScope.General, h.Reload().Scope);
            }
        }

        [Fact]
        public async Task BrowserScopeSwitchesTheEngineAndBack()
        {
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true), Verified()))
            {
                Assert.True((await h.Controller.SetScopeAsync(ProtectionScope.Browser)).Ok);
                Assert.True(h.Control.Running);
                Assert.Contains("goodbyedpi-browser.exe", h.Control.BinaryPath);
                Assert.Contains("--blacklist", h.Control.BinaryPath);
                Assert.Contains("--app-list", h.Control.BinaryPath);
                Assert.Equal(ProtectionScope.Browser, h.Reload().Scope);

                Assert.True((await h.Controller.SetScopeAsync(ProtectionScope.Discord)).Ok);
                Assert.True(h.Control.Running);
                Assert.Equal(Paths.V30BinaryPath, h.Control.BinaryPath);
            }
        }

        [Fact]
        public async Task SameScopeDoesNothing()
        {
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath), Verified()))
            {
                await h.Controller.SetScopeAsync(ProtectionScope.Discord);
                Assert.Empty(h.Control.Calls);
            }
        }

        [Fact]
        public async Task MethodChangeIsAppliedAndMarkedVerified()
        {
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true)))
            {
                await h.Controller.RefreshStateAsync();
                var result = await h.Controller.SetMethodAsync("wchk");
                Assert.True(result.Ok);
                Assert.True(h.Control.RunningWith("wchk"));
                Assert.True(h.Reload().MethodVerified);
            }
        }

        [Fact]
        public async Task UnknownMethodIsIgnored()
        {
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath)))
            {
                Assert.True((await h.Controller.SetMethodAsync("nope")).Ok);
                Assert.Empty(h.Control.Calls);
            }
        }

        [Fact]
        public async Task DnsChangeToOffRemovesRedirect()
        {
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath), Verified()))
            {
                await h.Controller.SetDnsAsync("none");
                Assert.DoesNotContain("--dns", h.Control.BinaryPath);
                Assert.Equal("none", h.Reload().DnsChoice);
            }
        }

        [Fact]
        public async Task DnsChangeToAutoResolvesProviders()
        {
            var settings = Verified();
            settings.DnsChoice = "none";
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath), settings))
            {
                h.Dns.Result = new DnsSelection(DnsCatalog.Find("quad9"), null);
                await h.Controller.SetDnsAsync("auto");
                Assert.Contains("--dns-addr 9.9.9.9 --dns-port 9953", h.Control.BinaryPath);
                Assert.DoesNotContain("dnsv6", h.Control.BinaryPath);
                var saved = h.Reload();
                Assert.Equal("quad9", saved.DnsV4);
                Assert.Equal("none", saved.DnsV6);
            }
        }

        [Fact]
        public async Task TuneThatOnlyWorksWithoutDnsTurnsAnExplicitResolverOff()
        {
            var settings = new Settings { DnsChoice = "opendns" };
            using (var h = new Harness(settings: settings))
            {
                h.Net.Targets = () => h.Control.RunningWith("ttl5") && !h.Control.HasDns;
                var result = await h.Controller.AutoTuneAsync();
                Assert.True(result.Success);
                Assert.Equal("none", h.Settings.DnsChoice);
                Assert.Equal(h.Protection.ExpectedBinaryPath(h.Settings.Profile), h.Control.BinaryPath);
            }
        }

        [Fact]
        public async Task SettingsAlwaysDescribeWhatActuallyRuns()
        {
            using (var h = new Harness())
            {
                h.Dns.Result = new DnsSelection(DnsCatalog.Find("adguard"), DnsCatalog.Find("opendns"));
                h.WorksWith("mod8");
                await h.Controller.AutoTuneAsync();
                Assert.Equal(h.Protection.ExpectedBinaryPath(h.Reload().Profile), h.Control.BinaryPath);
            }
        }

        [Fact]
        public async Task ConflictPromptCanCancelTheStart()
        {
            using (var h = new Harness(settings: Verified()))
            {
                h.Conflicts.Current.Add(new ConflictInfo(ConflictKind.Service, "GoodbyeDPI"));
                IReadOnlyList<ConflictInfo> asked = null;
                h.Controller.ConflictPrompt = c =>
                {
                    asked = c;
                    return ConflictChoice.Cancel;
                };
                var result = await h.Controller.StartAsync(true);
                Assert.False(result.Ok);
                Assert.Null(result.Message);
                Assert.Equal("GoodbyeDPI", asked.Single().Name);
                Assert.False(h.Control.Installed);
            }
        }

        [Fact]
        public async Task ConflictPromptCanStopTheOtherTool()
        {
            using (var h = new Harness(settings: Verified()))
            {
                h.Conflicts.Current.Add(new ConflictInfo(ConflictKind.Process, "winws.exe", 42));
                h.Controller.ConflictPrompt = c => ConflictChoice.StopThem;
                Assert.True((await h.Controller.StartAsync(true)).Ok);
                Assert.Equal(1, h.Conflicts.Resolved);
                Assert.True(h.Control.Running);
            }
        }

        [Fact]
        public async Task AutomaticStartsNeverShowTheConflictPrompt()
        {
            using (var h = new Harness(settings: Verified()))
            {
                h.Conflicts.Current.Add(new ConflictInfo(ConflictKind.Service, "zapret"));
                h.Controller.ConflictPrompt = c => throw new InvalidOperationException("must not ask");
                Assert.True((await h.Controller.StartAsync(false)).Ok);
            }
        }

        [Fact]
        public async Task DiscordPolicyStartsAndStopsWithDiscord()
        {
            var settings = Verified();
            settings.Policy = StartPolicy.Discord;
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath), settings))
            {
                await h.Controller.PollAsync();
                Assert.False(h.Control.Running);
                h.Discord.Open = true;
                await h.Controller.PollAsync();
                Assert.True(h.Control.Running);
                h.Discord.Open = false;
                await h.Controller.PollAsync();
                Assert.False(h.Control.Running);
            }
        }

        [Fact]
        public async Task ManualPolicyIgnoresDiscord()
        {
            using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath), Verified()))
            {
                h.Discord.Open = true;
                await h.Controller.PollAsync();
                Assert.False(h.Control.Running);
            }
        }

        [Fact]
        public async Task WatchdogRetunesWhenTheMethodStopsWorking()
        {
            using (var h = new Harness(settings: Verified("ttl5")))
            {
                h.WorksWith("ttl5");
                await h.Controller.StartAsync(true);
                var notes = new List<string>();
                h.Controller.Notification += (s, e) => notes.Add(e.Title);

                h.WorksWith("auto"); // the ISP changed something
                h.Advance(TimeSpan.FromSeconds(25));
                await h.Controller.PollAsync(); // failure 1
                Assert.True(h.Control.RunningWith("ttl5"));
                h.Advance(TimeSpan.FromSeconds(25));
                await h.Controller.PollAsync(); // failure 2 -> retune

                Assert.True(h.Control.RunningWith("auto"));
                Assert.Equal("auto", h.Reload().MethodId);
                Assert.Contains("Yöntem değiştirildi", notes);
                Assert.False(h.Controller.Degraded);
            }
        }

        [Fact]
        public async Task WatchdogKeepsTheOldMethodWhenNothingBetterExists()
        {
            using (var h = new Harness(settings: Verified("ttl5")))
            {
                h.WorksWith("ttl5");
                await h.Controller.StartAsync(true);
                h.Net.Targets = () => false;
                h.Advance(TimeSpan.FromSeconds(25));
                await h.Controller.PollAsync();
                h.Advance(TimeSpan.FromSeconds(25));
                await h.Controller.PollAsync();
                Assert.True(h.Control.RunningWith("ttl5"));
                Assert.True(h.Controller.Degraded);
                Assert.Equal(Tone.Warning, h.Controller.GetUiState().StatusTone);
            }
        }

        [Fact]
        public async Task WatchdogDoesNothingWithoutInternet()
        {
            using (var h = new Harness(settings: Verified()))
            {
                h.WorksWith("ttl5");
                await h.Controller.StartAsync(true);
                h.Net.Targets = () => false;
                h.Net.Baseline = () => false;
                for (var i = 0; i < 3; i++)
                {
                    h.Advance(TimeSpan.FromMinutes(6));
                    await h.Controller.PollAsync();
                }
                Assert.True(h.Control.RunningWith("ttl5"));
                Assert.False(h.Controller.Degraded);
            }
        }

        [Fact]
        public async Task WatchdogRespectsTheSelfHealSwitch()
        {
            var settings = Verified();
            settings.SelfHeal = false;
            using (var h = new Harness(settings: settings))
            {
                h.WorksWith("ttl5");
                await h.Controller.StartAsync(true);
                h.WorksWith("auto");
                h.Advance(TimeSpan.FromSeconds(25));
                await h.Controller.PollAsync();
                h.Advance(TimeSpan.FromSeconds(25));
                await h.Controller.PollAsync();
                Assert.True(h.Control.RunningWith("ttl5"));
                Assert.True(h.Controller.Degraded);
            }
        }

        [Fact]
        public async Task NetworkChangeTriggersAQuickCheck()
        {
            using (var h = new Harness(settings: Verified()))
            {
                h.WorksWith("ttl5");
                await h.Controller.StartAsync(true);
                h.Advance(TimeSpan.FromSeconds(25));
                await h.Controller.PollAsync();
                var calls = h.Net.TargetCalls;
                h.Controller.OnNetworkChanged();
                h.Advance(TimeSpan.FromSeconds(10));
                await h.Controller.PollAsync();
                Assert.Equal(calls + 1, h.Net.TargetCalls);
            }
        }

        [Fact]
        public async Task OperationsDoNotOverlap()
        {
            using (var h = new Harness(settings: Verified()))
            {
                var gate = new TaskCompletionSource<bool>();
                h.Services.Conflicts = null;
                var slow = new SlowProtection(h.Protection, gate.Task);
                h.Services.Protection = slow;
                var first = h.Controller.StartAsync(true);
                Assert.True(h.Controller.IsBusy);
                var second = await h.Controller.StopAsync();
                Assert.False(second.Ok);
                Assert.Contains("Başka bir işlem", second.Message);
                gate.SetResult(true);
                Assert.True((await first).Ok);
                Assert.False(h.Controller.IsBusy);
            }
        }

        [Fact]
        public async Task CancelTuningFromTheButton()
        {
            using (var h = new Harness())
            {
                h.Net.OnTargets = () =>
                {
                    if (h.Net.TargetCalls == 2)
                    {
                        Assert.True(h.Controller.IsTuning);
                        Assert.True(h.Controller.GetUiState().ButtonCancels);
                        h.Controller.ToggleAsync().Wait();
                    }
                };
                var result = await h.Controller.ToggleAsync();
                Assert.False(result.Ok);
                Assert.Null(result.Message);
                Assert.False(h.Controller.IsTuning);
                Assert.False(h.Control.Installed);
            }
        }

        [Fact]
        public async Task StateChangedFiresDuringOperations()
        {
            using (var h = new Harness(settings: Verified()))
            {
                var busyStates = new List<bool>();
                h.Controller.StateChanged += (s, e) => busyStates.Add(h.Controller.IsBusy);
                await h.Controller.StartAsync(true);
                Assert.Contains(true, busyStates);
                Assert.False(busyStates.Last());
            }
        }

        [Fact]
        public async Task StartupToggleReportsFailures()
        {
            using (var h = new Harness())
            {
                Assert.True(h.Controller.SetStartupEnabled(true).Ok);
                Assert.True(h.Controller.IsStartupEnabled());
                h.Startup.Failure = new UnauthorizedAccessException();
                h.Startup.Enabled = false;
                var result = h.Controller.SetStartupEnabled(true);
                Assert.False(result.Ok);
                Assert.Contains("Başlangıç görevi", result.Message);
                await Task.CompletedTask;
            }
        }

        [Fact]
        public void ThemeAndSelfHealArePersisted()
        {
            using (var h = new Harness())
            {
                h.Controller.SetTheme(true);
                h.Controller.SetSelfHeal(false);
                var saved = h.Reload();
                Assert.True(saved.LightTheme);
                Assert.False(saved.SelfHeal);
            }
        }

        [Fact]
        public async Task ToolsPassThrough()
        {
            using (var h = new Harness())
            {
                h.Net.Targets = () => true;
                Assert.True((await h.Controller.TestConnectionAsync()).Ok);
                Assert.Equal(UpdateStatus.UpToDate, (await h.Controller.CheckUpdateAsync()).Status);
                h.Services.SanitizeReport = t => t.Replace("test", "temiz");
                var report = await h.Controller.BuildDiagnosticsAsync(System.Threading.CancellationToken.None);
                Assert.Contains("GhostDPI tanılama raporu", report);
                Assert.Contains("temiz", report);
            }
        }

        [Fact]
        public void OperationResultFromTune()
        {
            Assert.True(OperationResult.From(null).Ok);
            Assert.Same(OperationResult.Cancelled, OperationResult.From(new TuneResult(TuneOutcome.Cancelled, null, "x", null)));
            Assert.Equal("m", OperationResult.From(new TuneResult(TuneOutcome.NoInternet, null, "m", null)).Message);
        }

        /// <summary>Blocks Start until released, to test overlapping operations.</summary>
        private sealed class SlowProtection : IProtection
        {
            private readonly IProtection _inner;
            private readonly Task _gate;

            public SlowProtection(IProtection inner, Task gate)
            {
                _inner = inner;
                _gate = gate;
            }

            public SvcState State => _inner.State;
            public string ExpectedBinaryPath(ServiceProfile profile) => _inner.ExpectedBinaryPath(profile);
            public ProtectionSnapshot Snapshot() => _inner.Snapshot();
            public void Restore(ProtectionSnapshot snapshot) => _inner.Restore(snapshot);

            public void Start(ServiceProfile profile, bool startWithWindows)
            {
                _gate.Wait();
                _inner.Start(profile, startWithWindows);
            }

            public void Restart(ServiceProfile profile, bool startWithWindows) => _inner.Restart(profile, startWithWindows);
            public void Reconfigure(ServiceProfile profile) => _inner.Reconfigure(profile);
            public void Stop() => _inner.Stop();
            public void Remove() => _inner.Remove();
            public void SetStartWithWindows(bool enabled) => _inner.SetStartWithWindows(enabled);
            public IReadOnlyList<string> MissingFiles(ServiceProfile profile) => _inner.MissingFiles(profile);
            public ServiceConfigInfo ReadConfig() => _inner.ReadConfig();
        }
    }

    public class UiStateTests
    {
        private static UiState Map(SvcState state, bool busy = false, bool tuning = false, bool degraded = false,
            ProtectionScope scope = ProtectionScope.Discord, bool verified = true)
        {
            return UiStateMapper.Map(new UiInputs
            {
                State = state,
                Busy = busy,
                Tuning = tuning,
                BusyText = busy || tuning ? "Otomatik ayarlanıyor (2/16)" : null,
                BusyDetail = "TTL 3 deneniyor...",
                Degraded = degraded,
                Scope = scope,
                Verified = verified,
                ProfileText = "Standart - TTL 5 · Sadece Discord · DNS: Yandex",
            });
        }

        [Fact]
        public void Running()
        {
            var s = Map(SvcState.Running);
            Assert.Equal("●  KORUMA AKTİF", s.Status);
            Assert.Equal(Tone.Positive, s.StatusTone);
            Assert.Equal("STOP", s.ButtonText);
            Assert.Equal(Tone.Negative, s.ButtonTone);
            Assert.Contains("Discord kullanılabilir", s.Hint);
            Assert.Contains("TTL 5", s.Detail);
            Assert.True(s.CanStop);
            Assert.False(s.CanStart);
        }

        [Fact]
        public void RunningInGeneralModeDoesNotTalkAboutDiscord()
        {
            Assert.Contains("Tüm internette", Map(SvcState.Running, scope: ProtectionScope.General).Hint);
        }

        [Fact]
        public void RunningInBrowserScopeMentionsTheBrowser()
        {
            Assert.Contains("Discord ve tarayıcıda", Map(SvcState.Running, scope: ProtectionScope.Browser).Hint);
        }

        [Fact]
        public void Degraded()
        {
            var s = Map(SvcState.Running, degraded: true);
            Assert.Equal(Tone.Warning, s.StatusTone);
            Assert.Equal(Tone.Warning, s.TrayTone);
            Assert.Contains("Otomatik Ayarla", s.Hint);
            Assert.True(s.CanStop);
        }

        [Theory]
        [InlineData(SvcState.Stopped)]
        [InlineData(SvcState.NotInstalled)]
        public void Off(object state)
        {
            var s = Map((SvcState)state);
            Assert.Equal("●  KAPALI", s.Status);
            Assert.Equal("START", s.ButtonText);
            Assert.Equal(Tone.Positive, s.ButtonTone);
            Assert.True(s.CanStart);
        }

        [Fact]
        public void FirstStartExplainsAutoDetection()
        {
            var s = Map(SvcState.NotInstalled, verified: false);
            Assert.Contains("otomatik bulunur", s.Hint);
            Assert.Equal("", s.Detail);
        }

        [Fact]
        public void ServiceInTransition()
        {
            var s = Map(SvcState.Busy);
            Assert.False(s.ButtonEnabled);
            Assert.False(s.CanStart);
            Assert.False(s.CanStop);
        }

        [Fact]
        public void BusyOperation()
        {
            var s = Map(SvcState.Running, busy: true);
            Assert.False(s.ButtonEnabled);
            Assert.Equal("...", s.ButtonText);
            Assert.Equal(Tone.Neutral, s.TrayTone);
        }

        [Fact]
        public void TuningOffersCancel()
        {
            var s = Map(SvcState.Stopped, tuning: true);
            Assert.True(s.ButtonCancels);
            Assert.True(s.ButtonEnabled);
            Assert.Equal("İPTAL", s.ButtonText);
            Assert.Equal("Otomatik ayarlanıyor (2/16)", s.Status);
            Assert.Equal("TTL 3 deneniyor...", s.Hint);
        }

        [Theory]
        [InlineData(SvcState.Running, false, false, false)]
        [InlineData(SvcState.Running, false, false, true)]
        [InlineData(SvcState.Stopped, false, false, false)]
        [InlineData(SvcState.NotInstalled, false, false, false)]
        [InlineData(SvcState.Busy, false, false, false)]
        [InlineData(SvcState.Stopped, true, false, false)]
        [InlineData(SvcState.Stopped, false, true, false)]
        public void TrayTextAlwaysFitsTheNotifyIconLimit(object state, bool busy, bool tuning, bool degraded)
        {
            var s = Map((SvcState)state, busy, tuning, degraded);
            Assert.InRange(s.TrayText.Length, 1, UiStateMapper.MaxTrayText);
            Assert.False(string.IsNullOrEmpty(s.Status));
            Assert.False(string.IsNullOrEmpty(s.ButtonText));
        }

        [Fact]
        public void Truncate()
        {
            Assert.Equal("abc", UiStateMapper.Truncate("abc", 5));
            Assert.Equal("abcd…", UiStateMapper.Truncate("abcdefgh", 5));
            Assert.Equal("", UiStateMapper.Truncate(null, 5));
        }
    }
}
