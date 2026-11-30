using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using GhostDpi;
using Xunit;

namespace GhostDpi.Tests
{
    public class StartupTaskTests
    {
        private const string Exe = @"C:\Program Files\GhostDPI\GhostDPI.exe";
        private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        private static string V30Xml()
        {
            return File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", "v30-startup-task.xml"));
        }

        [Fact]
        public void TheRealV30TaskIsDetectedAsBroken()
        {
            Assert.True(StartupTaskXml.NeedsRepair(V30Xml(), Exe));
        }

        [Fact]
        public void NewTaskHasNoTimeLimitAndNoBatteryRestrictions()
        {
            var doc = XDocument.Parse(StartupTaskXml.Build(Exe, "PC\\user"));
            var settings = doc.Root.Element(Ns + "Settings");
            Assert.Equal("PT0S", settings.Element(Ns + "ExecutionTimeLimit").Value);
            Assert.Equal("false", settings.Element(Ns + "DisallowStartIfOnBatteries").Value);
            Assert.Equal("false", settings.Element(Ns + "StopIfGoingOnBatteries").Value);
            Assert.Equal("IgnoreNew", settings.Element(Ns + "MultipleInstancesPolicy").Value);
            Assert.Equal("false", settings.Element(Ns + "IdleSettings").Element(Ns + "StopOnIdleEnd").Value);
        }

        [Fact]
        public void NewTaskRunsTheExeInTheTrayAsTheUserWithHighestRights()
        {
            var doc = XDocument.Parse(StartupTaskXml.Build(Exe, "PC\\user"));
            var exec = doc.Root.Element(Ns + "Actions").Element(Ns + "Exec");
            Assert.Equal(Exe, exec.Element(Ns + "Command").Value);
            Assert.Equal("--tray", exec.Element(Ns + "Arguments").Value);
            Assert.Equal(@"C:\Program Files\GhostDPI", exec.Element(Ns + "WorkingDirectory").Value);
            var principal = doc.Root.Element(Ns + "Principals").Element(Ns + "Principal");
            Assert.Equal("HighestAvailable", principal.Element(Ns + "RunLevel").Value);
            Assert.Equal("PC\\user", doc.Root.Element(Ns + "Triggers").Element(Ns + "LogonTrigger").Element(Ns + "UserId").Value);
        }

        [Fact]
        public void LeastPrivilegeVariant()
        {
            Assert.Contains("<RunLevel>LeastPrivilege</RunLevel>", StartupTaskXml.Build(Exe, "u", false));
        }

        [Fact]
        public void NewTaskDoesNotNeedRepair()
        {
            Assert.False(StartupTaskXml.NeedsRepair(StartupTaskXml.Build(Exe, "PC\\user"), Exe));
            Assert.False(StartupTaskXml.NeedsRepair(StartupTaskXml.Build(Exe, "PC\\user"), Exe.ToUpperInvariant()));
        }

        [Fact]
        public void MovedInstallNeedsRepair()
        {
            Assert.True(StartupTaskXml.NeedsRepair(StartupTaskXml.Build(@"D:\Apps\GhostDPI\GhostDPI.exe", "u"), Exe));
        }

        [Fact]
        public void SpecialCharactersAreEscaped()
        {
            const string exe = @"C:\Tom & Jerry's\GhostDPI.exe";
            var xml = StartupTaskXml.Build(exe, "PC\\ü&ser");
            var doc = XDocument.Parse(xml);
            Assert.Equal(exe, doc.Root.Element(Ns + "Actions").Element(Ns + "Exec").Element(Ns + "Command").Value);
            Assert.Equal("PC\\ü&ser", doc.Root.Element(Ns + "Principals").Element(Ns + "Principal").Element(Ns + "UserId").Value);
            Assert.False(StartupTaskXml.NeedsRepair(xml, exe));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not xml")]
        [InlineData("<Task/>")]
        public void UnreadableTasksNeedRepair(string xml)
        {
            Assert.True(StartupTaskXml.NeedsRepair(xml, Exe));
        }

        [Fact]
        public void MissingTrayArgumentNeedsRepair()
        {
            var xml = StartupTaskXml.Build(Exe, "u").Replace("<Arguments>--tray</Arguments>", "<Arguments></Arguments>");
            Assert.True(StartupTaskXml.NeedsRepair(xml, Exe));
        }

        [Fact]
        public void ManagerEnablesDisablesAndRepairs()
        {
            var scheduler = new FakeTaskScheduler();
            var manager = new StartupManager(scheduler, Exe, "PC\\user");
            Assert.False(manager.IsEnabled());
            Assert.False(manager.RepairIfNeeded());

            manager.Enable();
            Assert.True(manager.IsEnabled());
            Assert.False(manager.RepairIfNeeded());
            Assert.Equal(1, scheduler.Registrations);

            scheduler.Tasks[StartupTaskXml.TaskName] = V30Xml();
            Assert.True(manager.RepairIfNeeded());
            Assert.Equal(2, scheduler.Registrations);
            Assert.False(StartupTaskXml.NeedsRepair(scheduler.Tasks[StartupTaskXml.TaskName], Exe));

            manager.Disable();
            Assert.False(manager.IsEnabled());
        }
    }

    public class ConflictDetectorTests
    {
        private sealed class FakeInspector : ISystemInspector
        {
            public List<ServiceEntry> ServiceList = new List<ServiceEntry>();
            public List<ProcessEntry> ProcessList = new List<ProcessEntry>();
            public List<string> Stopped = new List<string>();
            public List<int> Killed = new List<int>();
            public bool FailStops;

            public IEnumerable<ServiceEntry> Services() => ServiceList;
            public IEnumerable<ProcessEntry> Processes() => ProcessList;

            public void StopService(string name)
            {
                if (FailStops)
                {
                    throw new InvalidOperationException("denied");
                }
                Stopped.Add(name);
            }

            public void KillProcess(int id) => Killed.Add(id);
        }

        private static ConflictDetector Detector(FakeInspector inspector)
        {
            return new ConflictDetector(inspector, "GhostDPI", Paths.InstallDir);
        }

        [Fact]
        public void NoConflictsOnACleanSystem()
        {
            var inspector = new FakeInspector();
            inspector.ServiceList.Add(new ServiceEntry("GhostDPI", "GhostDPI", true));
            inspector.ServiceList.Add(new ServiceEntry("WinDivert", "WinDivert", true));
            inspector.ServiceList.Add(new ServiceEntry("Dnscache", "DNS Client", true));
            inspector.ProcessList.Add(new ProcessEntry("goodbyedpi", 10, Paths.InstallDir + @"\x86_64\goodbyedpi.exe"));
            Assert.Empty(Detector(inspector).Find());
        }

        [Theory]
        [InlineData("GoodbyeDPI", "GoodbyeDPI")]
        [InlineData("zapret", "zapret DPI bypass")]
        [InlineData("winws1", "winws")]
        [InlineData("SomeService", "goodbyedpi turkey")]
        public void RunningForeignDpiServicesAreConflicts(string name, string display)
        {
            var inspector = new FakeInspector();
            inspector.ServiceList.Add(new ServiceEntry(name, display, true));
            Assert.Equal(name, Detector(inspector).Find().Single().Name);
        }

        [Fact]
        public void StoppedForeignServicesAreFine()
        {
            var inspector = new FakeInspector();
            inspector.ServiceList.Add(new ServiceEntry("GoodbyeDPI", "GoodbyeDPI", false));
            Assert.Empty(Detector(inspector).Find());
        }

        [Fact]
        public void ForeignProcessesAreConflicts()
        {
            var inspector = new FakeInspector();
            inspector.ProcessList.Add(new ProcessEntry("winws", 7, @"C:\zapret\winws.exe"));
            inspector.ProcessList.Add(new ProcessEntry("GoodbyeDPI", 8, @"C:\Users\x\Downloads\goodbyedpi.exe"));
            inspector.ProcessList.Add(new ProcessEntry("goodbyedpi", 9, @"C:\Program Files\GhostDPI2\x86_64\goodbyedpi.exe"));
            var conflicts = Detector(inspector).Find();
            Assert.Equal(new[] { 7, 8, 9 }, conflicts.Select(c => c.ProcessId));
            Assert.All(conflicts, c => Assert.Equal(ConflictKind.Process, c.Kind));
        }

        [Fact]
        public void UnreadableProcessPathIsAssumedOurs()
        {
            var inspector = new FakeInspector();
            inspector.ProcessList.Add(new ProcessEntry("goodbyedpi", 9, null));
            Assert.Empty(Detector(inspector).Find());
        }

        [Fact]
        public void ResolveStopsServicesBeforeKillingProcesses()
        {
            var inspector = new FakeInspector();
            var detector = Detector(inspector);
            detector.Resolve(new[]
            {
                new ConflictInfo(ConflictKind.Process, "winws.exe", 5),
                new ConflictInfo(ConflictKind.Service, "zapret"),
            });
            Assert.Equal(new[] { "zapret" }, inspector.Stopped);
            Assert.Equal(new[] { 5 }, inspector.Killed);
        }

        [Fact]
        public void ResolveFailuresAreLoggedNotThrown()
        {
            var inspector = new FakeInspector { FailStops = true };
            Detector(inspector).Resolve(new[] { new ConflictInfo(ConflictKind.Service, "GoodbyeDPI") });
        }

        [Fact]
        public void ConflictText()
        {
            Assert.Equal("servis: zapret", new ConflictInfo(ConflictKind.Service, "zapret").ToString());
            Assert.Equal("program: winws.exe", new ConflictInfo(ConflictKind.Process, "winws.exe", 1).ToString());
        }
    }

    public class DiagnosticsTests
    {
        private static DiagnosticsData Sample()
        {
            return new DiagnosticsData
            {
                AppVersion = "3.1",
                WindowsVersion = "Microsoft Windows NT 10.0.26300.0",
                Is64BitOs = true,
                InstallDir = Paths.InstallDir,
                ServiceState = "Running",
                ServiceBinaryPath = Paths.V30BinaryPath,
                ExpectedBinaryPath = Paths.V30BinaryPath,
                ServiceStartMode = "Manual",
                WinDivertState = "Running / Manual",
                Profile = new Settings().Profile.Describe(),
                MethodVerified = true,
                Policy = "discord",
                SelfHeal = true,
                StartupTask = true,
                DnsProviders = new[] { "Yandex yanıt veriyor" },
                Conflicts = new[] { new ConflictInfo(ConflictKind.Service, "zapret") },
                Baseline = ProbeSet.Passed(false, "www.google.com"),
                Targets = ProbeSet.Failed(true, ProbeOutcome.Reset, "discord.com"),
                LogTail = new[] { "2026-11-30 12:00:00  service started" },
            };
        }

        [Fact]
        public void ReportContainsTheKeyFacts()
        {
            var report = DiagnosticsReport.Render(Sample());
            Assert.Contains("Sürüm             : 3.1", report);
            Assert.Contains("Komut güncel      : evet", report);
            Assert.Contains("servis: zapret", report);
            Assert.Contains("Discord           : KAPALI", report);
            Assert.Contains("bağlantı kesildi (DPI)", report);
            Assert.Contains("service started", report);
        }

        [Fact]
        public void StaleServiceCommandIsFlagged()
        {
            var data = Sample();
            data.ServiceBinaryPath = "\"x\" -6";
            Assert.Contains("Komut güncel      : HAYIR", DiagnosticsReport.Render(data));
        }

        [Fact]
        public void EmptyDataStillRenders()
        {
            var report = DiagnosticsReport.Render(new DiagnosticsData());
            Assert.Contains("GhostDPI tanılama raporu", report);
            Assert.Contains("Eksik dosya       : yok", report);
        }

        [Fact]
        public void SanitizeRemovesPersonalData()
        {
            var text = "C:\\Users\\Ayşe\\AppData\\x.log by Ayşe on AYSE-PC from 192.168.1.20 and 10.0.0.7";
            var clean = DiagnosticsReport.Sanitize(text, "Ayşe", "AYSE-PC", "C:\\Users\\Ayşe");
            Assert.DoesNotContain("Ayşe", clean);
            Assert.DoesNotContain("AYSE-PC", clean);
            Assert.DoesNotContain("192.168.1.20", clean);
            Assert.DoesNotContain("10.0.0.7", clean);
            Assert.Contains("%USERPROFILE%\\AppData", clean);
            Assert.Contains("%COMPUTERNAME%", clean);
        }

        [Fact]
        public void SanitizeKeepsPublicResolverAddressesAndWords()
        {
            var clean = DiagnosticsReport.Sanitize("Ali DNS 77.88.8.8 Alibaba", "Ali", "PC", null);
            Assert.Equal("%USERNAME% DNS 77.88.8.8 Alibaba", clean);
        }

        [Fact]
        public void SanitizeIgnoresTrivialNames()
        {
            Assert.Equal("a b", DiagnosticsReport.Sanitize("a b", "a", "", ""));
            Assert.Null(DiagnosticsReport.Sanitize(null, "x", "y", "z"));
        }
    }

    public class SelfTestTests
    {
        [Fact]
        public async Task ReportsEveryMethodAndRestoresTheService()
        {
            var control = FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true);
            var protection = new ServiceManager(control, Paths.InstallDir, _ => true, null, TimeSpan.Zero);
            var net = new FakeConnectivity { Targets = () => control.RunningWith("auto") || control.RunningWith("mod9") };
            var output = new StringWriter();
            var code = await SelfTest.RunAsync(protection, net, new FakeDnsSelector(), new Settings(), output,
                (t, c) => Task.CompletedTask, CancellationToken.None);
            var text = output.ToString();
            Assert.Equal(0, code);
            Assert.Contains("Korumasız Discord: kapalı", text);
            Assert.Equal(MethodCatalog.All.Count * 2, text.Split('\n').Count(l => l.Contains(" DNS ")));
            Assert.Contains("Sonuç: 4 çalışan profil", text);
            Assert.True(control.Running);
            Assert.Equal(Paths.V30BinaryPath, control.BinaryPath);
        }

        [Fact]
        public async Task NoInternetEndsEarly()
        {
            var control = new FakeServiceControl();
            var protection = new ServiceManager(control, Paths.InstallDir, _ => true, null, TimeSpan.Zero);
            var output = new StringWriter();
            var code = await SelfTest.RunAsync(protection, new FakeConnectivity { Baseline = () => false },
                new FakeDnsSelector(), new Settings(), output, (t, c) => Task.CompletedTask, CancellationToken.None);
            Assert.Equal(2, code);
            Assert.False(control.Installed);
        }

        [Fact]
        public async Task NothingWorkingGivesExitCodeOne()
        {
            var control = new FakeServiceControl { StartFailure = p => p.Contains("-9") ? ProtectionException.FromWin32(1053, "x") : null };
            var protection = new ServiceManager(control, Paths.InstallDir, _ => true, null, TimeSpan.Zero);
            var output = new StringWriter();
            var code = await SelfTest.RunAsync(protection, new FakeConnectivity(), new FakeDnsSelector(), new Settings(),
                output, (t, c) => Task.CompletedTask, CancellationToken.None);
            Assert.Equal(1, code);
            Assert.Contains("HATA", output.ToString());
            Assert.Contains("çalışan yöntem yok", output.ToString());
            Assert.False(control.Installed);
        }
    }

    public class CommandLineTests
    {
        [Fact]
        public void NoArguments()
        {
            var options = CommandLine.Parse(new string[0]);
            Assert.False(options.Tray);
            Assert.Null(options.DiagnosticsPath);
            Assert.Null(options.SelfTestPath);
            Assert.Null(options.Error);
            Assert.NotNull(CommandLine.Parse(null));
        }

        [Theory]
        [InlineData("--tray")]
        [InlineData("--TRAY")]
        public void Tray(string arg)
        {
            Assert.True(CommandLine.Parse(new[] { arg }).Tray);
        }

        [Fact]
        public void DiagnosticsAndSelfTestTakeAPath()
        {
            var options = CommandLine.Parse(new[] { "--diag", "a.txt", "--selftest", "b.txt", "--tray" });
            Assert.Equal("a.txt", options.DiagnosticsPath);
            Assert.Equal("b.txt", options.SelfTestPath);
            Assert.True(options.Tray);
        }

        [Theory]
        [InlineData("--diag")]
        [InlineData("--selftest")]
        public void MissingPathIsAnError(string arg)
        {
            Assert.NotNull(CommandLine.Parse(new[] { arg }).Error);
            Assert.NotNull(CommandLine.Parse(new[] { arg, "--tray" }).Error);
        }

        [Fact]
        public void UnknownArgumentsAreIgnored()
        {
            var options = CommandLine.Parse(new[] { "/foo", "bar", "--tray" });
            Assert.True(options.Tray);
            Assert.Null(options.Error);
        }
    }

    [Collection("serial")]
    public class LoggerTests : IDisposable
    {
        private readonly TempDir _dir = new TempDir();
        private readonly string _previous = Logger.LogPath;

        public void Dispose()
        {
            Logger.Configure(_previous);
            _dir.Dispose();
        }

        [Fact]
        public void AppendsTimestampedLines()
        {
            Logger.Configure(_dir.File("a.log"));
            Logger.Append("hello");
            Logger.Error("ctx", new InvalidOperationException("bad"));
            Logger.Error("plain", null);
            var lines = File.ReadAllLines(_dir.File("a.log"));
            Assert.Equal(3, lines.Length);
            Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}  hello$", lines[0]);
            Assert.EndsWith("ctx - InvalidOperationException: bad", lines[1]);
            Assert.EndsWith("plain", lines[2]);
        }

        [Fact]
        public void AggregateExceptionsAreUnwrapped()
        {
            Logger.Configure(_dir.File("b.log"));
            Logger.Error("x", new AggregateException(new TimeoutException("slow")));
            Assert.EndsWith("x - TimeoutException: slow", File.ReadAllLines(_dir.File("b.log")).Single());
        }

        [Fact]
        public void RotatesAtTheLimitAndTailReadsBothFiles()
        {
            var path = _dir.File("c.log");
            Logger.Configure(path, 1024);
            for (var i = 0; i < 100; i++)
            {
                Logger.Append("line " + i);
            }
            Assert.True(File.Exists(path + ".1"));
            Assert.True(new FileInfo(path).Length < 2048);
            var tail = Logger.Tail(5);
            Assert.Equal(5, tail.Count);
            Assert.EndsWith("line 99", tail.Last());
        }

        [Fact]
        public void ConcurrentWritersDoNotLoseLines()
        {
            Logger.Configure(_dir.File("d.log"), 10 * 1024 * 1024);
            Parallel.For(0, 8, t =>
            {
                for (var i = 0; i < 100; i++)
                {
                    Logger.Append("t" + t + " " + i);
                }
            });
            Assert.Equal(800, File.ReadAllLines(_dir.File("d.log")).Length);
        }

        [Fact]
        public void LockedFileNeverThrows()
        {
            var path = _dir.File("e.log");
            Logger.Configure(path);
            Logger.Append("first");
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Logger.Append("second");
                Assert.Empty(Logger.Tail(10));
            }
        }

        [Fact]
        public void TailOfMissingLogIsEmpty()
        {
            Logger.Configure(_dir.File("missing.log"));
            Assert.Empty(Logger.Tail(10));
        }
    }
}
