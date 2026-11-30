using System;
using System.Linq;
using System.Net;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using GhostDpi;
using Xunit;

namespace GhostDpi.Tests
{
    /// <summary>Against the real Windows APIs. Tests needing admin or internet skip themselves otherwise.</summary>
    public class IntegrationTests
    {
        private static bool IsElevated()
        {
            using (var identity = WindowsIdentity.GetCurrent())
            {
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        private static bool LiveEnabled => Environment.GetEnvironmentVariable("GHOSTDPI_LIVE") == "1";

        [Fact]
        public void TaskSchedulerRoundTrip()
        {
            var scheduler = new ComTaskScheduler();
            var name = "GhostDPI-Test-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var exe = @"C:\Windows\System32\notepad.exe";
            try
            {
                Assert.Null(scheduler.GetXml(name));
                scheduler.Register(name, StartupTaskXml.Build(exe, WindowsIdentity.GetCurrent().Name, highest: false));
                var xml = scheduler.GetXml(name);
                Assert.NotNull(xml);
                Assert.False(StartupTaskXml.NeedsRepair(xml, exe), "Task Scheduler changed the definition: " + xml);
                scheduler.Register(name, StartupTaskXml.Build(exe, WindowsIdentity.GetCurrent().Name, highest: false));
            }
            finally
            {
                scheduler.Delete(name);
                scheduler.Delete(name); // deleting twice must be harmless
            }
            Assert.Null(scheduler.GetXml(name));
        }

        [Fact]
        public void QueryingAMissingServiceSaysNotInstalled()
        {
            var control = new WindowsServiceControl("GhostDPI-NoSuchService-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Assert.Equal(SvcState.NotInstalled, control.QueryState());
            Assert.Null(control.QueryConfig());
        }

        [Fact]
        public void ExistingSystemServiceCanBeQueriedWithoutAdmin()
        {
            var control = new WindowsServiceControl("Dnscache");
            Assert.NotEqual(SvcState.NotInstalled, control.QueryState());
            Assert.Contains("svchost", control.QueryConfig().BinaryPath, StringComparison.OrdinalIgnoreCase);
        }

        [SkippableFact]
        public void ServiceLifecycleThroughTheScm()
        {
            Skip.IfNot(IsElevated(), "needs administrator rights");
            var name = "GhostDPI-Test-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var control = new WindowsServiceControl(name, name, "GhostDPI test");
            var path = "\"C:\\Program Files\\GhostDPI Test\\x86_64\\goodbyedpi.exe\" -5 --set-ttl 5 --blacklist \"C:\\Program Files\\GhostDPI Test\\discord-blacklist.txt\"";
            try
            {
                control.Create(path, ServiceStartMode.Manual);
                Assert.Equal(SvcState.Stopped, control.QueryState());
                var config = control.QueryConfig();
                Assert.Equal(path, config.BinaryPath);
                Assert.Equal(ServiceStartMode.Manual, config.StartMode);

                control.ChangeBinaryPath(path.Replace("-5 --set-ttl 5", "-9"));
                control.ChangeStartMode(ServiceStartMode.Automatic);
                config = control.QueryConfig();
                Assert.Contains(" -9 ", config.BinaryPath);
                Assert.Equal(ServiceStartMode.Automatic, config.StartMode);

                // the binary does not exist: the SCM error must come back as a readable message
                var ex = Assert.Throws<ProtectionException>(() => control.Start(TimeSpan.FromSeconds(5)));
                Assert.Equal(2, ex.Win32Code);
                Assert.Contains("antivirüs", ex.Message);

                control.Stop(TimeSpan.FromSeconds(5)); // not running: harmless
            }
            finally
            {
                control.Delete();
            }
            Assert.Equal(SvcState.NotInstalled, control.QueryState());
            control.Delete(); // already gone: harmless
        }

        [Fact]
        public void DnsCacheFlushDoesNotThrow()
        {
            DnsCache.Flush();
        }

        [Fact]
        public void NetworkInfoAnswers()
        {
            NetworkInfo.HasGlobalIPv6();
        }

        [Fact]
        public void DiscordDetectorAnswers()
        {
            new DiscordDetector().IsRunning();
        }

        [Fact]
        public void SystemInspectorListsServicesAndProcesses()
        {
            var inspector = new SystemInspector();
            Assert.Contains(inspector.Services(), s => s.Name.Equals("Dnscache", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(inspector.Processes(), p => p.Id == System.Diagnostics.Process.GetCurrentProcess().Id);
        }

        [Fact]
        public void SingleInstanceDetectsTheSecondCopy()
        {
            var name = "GhostDPI-Test-" + Guid.NewGuid().ToString("N");
            using (var first = new SingleInstance(name))
            {
                var shown = new ManualResetEventSlim();
                first.ListenForShowRequests(shown.Set);
                Assert.True(first.IsFirst);
                var secondWasFirst = true;
                var thread = new Thread(() =>
                {
                    using (var second = new SingleInstance(name))
                    {
                        secondWasFirst = second.IsFirst;
                        second.SignalFirstInstance();
                    }
                });
                thread.Start();
                thread.Join();
                Assert.False(secondWasFirst);
                Assert.True(shown.Wait(5000));
            }
        }

        [SkippableFact]
        public async Task LiveResolversAnswerOnTheirAlternatePorts()
        {
            Skip.IfNot(LiveEnabled, "set GHOSTDPI_LIVE=1");
            var client = new UdpDnsClient();
            foreach (var provider in DnsCatalog.Providers)
            {
                Assert.True(await client.AnswersAsync(provider.V4Endpoint, "discord.com", TimeSpan.FromSeconds(4), CancellationToken.None),
                    provider.Name + " " + provider.V4Endpoint);
            }
        }

        [SkippableFact]
        public async Task LiveBaselineIsReachable()
        {
            Skip.IfNot(LiveEnabled, "set GHOSTDPI_LIVE=1");
            var prober = ConnectivityProber.CreateDefault(DnsCache.Flush);
            var baseline = await prober.CheckBaselineAsync(CancellationToken.None);
            Assert.True(baseline.Ok, baseline.Summary);
        }

        [SkippableFact]
        public async Task LiveProbeOfARealSite()
        {
            Skip.IfNot(LiveEnabled, "set GHOSTDPI_LIVE=1");
            var result = await new TlsProbe(TimeSpan.FromSeconds(6)).ProbeAsync("www.cloudflare.com", CancellationToken.None);
            Assert.Equal(ProbeOutcome.Ok, result.Outcome);
            var mismatch = await new TlsProbe(TimeSpan.FromSeconds(6), resolve: h => Dns.GetHostAddressesAsync("www.cloudflare.com"))
                .ProbeAsync("www.google.com", CancellationToken.None);
            Assert.NotEqual(ProbeOutcome.Ok, mismatch.Outcome);
        }
    }
}
