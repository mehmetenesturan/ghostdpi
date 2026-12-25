using System;
using System.Linq;
using System.ServiceProcess;
using GhostDpi;
using Xunit;

namespace GhostDpi.Tests
{
    public class ServiceManagerTests
    {
        private static ServiceManager Manager(FakeServiceControl control, Func<string, bool> fileExists = null, Action flush = null)
        {
            return new ServiceManager(control, Paths.InstallDir, fileExists ?? (_ => true), flush, TimeSpan.Zero);
        }

        private static ServiceProfile Profile(string method = "ttl5", ProtectionScope scope = ProtectionScope.Discord, DnsSelection dns = null)
        {
            return new ServiceProfile(MethodCatalog.Find(method), scope, dns ?? DnsSelection.Of(DnsCatalog.Default));
        }

        [Fact]
        public void StartInstallsAMissingServiceOnDemand()
        {
            var control = new FakeServiceControl();
            Manager(control).Start(Profile(), false);
            Assert.True(control.Running);
            Assert.Equal(Paths.V30BinaryPath, control.BinaryPath);
            Assert.Equal(ServiceStartMode.Manual, control.StartMode);
            Assert.Equal(new[] { "create", "start" }, control.Calls);
        }

        [Fact]
        public void StartInstallsWithAutomaticStartForBootPolicy()
        {
            var control = new FakeServiceControl();
            Manager(control).Start(Profile(), true);
            Assert.Equal(ServiceStartMode.Automatic, control.StartMode);
        }

        [Fact]
        public void UpgradeFromV30DoesNotTouchAnUpToDateService()
        {
            var control = FakeServiceControl.InstalledWith(Paths.V30BinaryPath, mode: ServiceStartMode.Automatic);
            Manager(control).Start(Profile(), false);
            Assert.Equal(new[] { "start" }, control.Calls);
            Assert.Equal(ServiceStartMode.Automatic, control.StartMode);
        }

        [Fact]
        public void StartRepointsAStaleCommandLine()
        {
            // e.g. the installer recreated the service with defaults, or the app moved
            var control = FakeServiceControl.InstalledWith("\"D:\\Old\\x86_64\\goodbyedpi.exe\" -6");
            Manager(control).Start(Profile("ttl3"), false);
            Assert.Equal(new[] { "config", "start" }, control.Calls);
            Assert.Contains("--set-ttl 3", control.BinaryPath);
            Assert.StartsWith("\"C:\\Program Files\\GhostDPI", control.BinaryPath);
        }

        [Fact]
        public void StartStopsARunningServiceBeforeRepointingIt()
        {
            var control = FakeServiceControl.InstalledWith("\"x\" -6", running: true);
            Manager(control).Start(Profile(), false);
            Assert.Equal(new[] { "stop", "config", "start" }, control.Calls);
        }

        [Fact]
        public void StartOnARunningUpToDateServiceIsANoOp()
        {
            var control = FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true);
            Manager(control).Start(Profile(), false);
            Assert.Empty(control.Calls);
        }

        [Fact]
        public void DisabledServiceIsReEnabled()
        {
            var control = FakeServiceControl.InstalledWith(Paths.V30BinaryPath, mode: ServiceStartMode.Disabled);
            Manager(control).Start(Profile(), false);
            Assert.Equal(ServiceStartMode.Manual, control.StartMode);
            Assert.True(control.Running);
        }

        [Fact]
        public void MissingFilesAreReportedBeforeAnythingChanges()
        {
            var control = new FakeServiceControl();
            var ex = Assert.Throws<ProtectionException>(() =>
                Manager(control, path => !path.EndsWith("WinDivert64.sys", StringComparison.Ordinal)).Start(Profile(), false));
            Assert.Equal(ProtectionErrorKind.MissingFiles, ex.Kind);
            Assert.Contains("WinDivert64.sys", ex.Message);
            Assert.Contains("antivirüs", ex.Message);
            Assert.Empty(control.Calls);
        }

        [Fact]
        public void BlacklistIsOnlyRequiredInDiscordMode()
        {
            Func<string, bool> noBlacklist = path => !path.EndsWith("discord-blacklist.txt", StringComparison.Ordinal);
            var manager = Manager(new FakeServiceControl(), noBlacklist);
            Assert.Equal(new[] { "discord-blacklist.txt" }, manager.MissingFiles(Profile()));
            Assert.Empty(manager.MissingFiles(Profile(scope: ProtectionScope.General)));
            manager.Start(Profile(scope: ProtectionScope.General), false);
        }

        [Theory]
        [InlineData("browser-list.txt")]
        [InlineData("goodbyedpi-browser.exe")]
        public void BrowserFilesAreOnlyRequiredInBrowserScope(string file)
        {
            // if an antivirus removes the browser engine, the other two scopes must keep working
            var manager = Manager(new FakeServiceControl(), path => !path.EndsWith(file, StringComparison.Ordinal));
            Assert.Equal(file, System.IO.Path.GetFileName(Assert.Single(manager.MissingFiles(Profile(scope: ProtectionScope.Browser)))));
            Assert.Throws<ProtectionException>(() => manager.Start(Profile(scope: ProtectionScope.Browser), false));
            Assert.Empty(manager.MissingFiles(Profile()));
            Assert.Empty(manager.MissingFiles(Profile(scope: ProtectionScope.General)));
        }

        [Fact]
        public void ProcessThatDiesRightAfterStartIsDetected()
        {
            var control = new FakeServiceControl { ExitsAfterStart = _ => true };
            var ex = Assert.Throws<ProtectionException>(() => Manager(control).Start(Profile(), false));
            Assert.Equal(ProtectionErrorKind.ExitedImmediately, ex.Kind);
        }

        [Fact]
        public void StartFailureFromScmPropagates()
        {
            var control = new FakeServiceControl { StartFailure = _ => ProtectionException.FromWin32(1275, "start") };
            var ex = Assert.Throws<ProtectionException>(() => Manager(control).Start(Profile(), false));
            Assert.Equal(1275, ex.Win32Code);
        }

        [Fact]
        public void DnsCacheIsFlushedAfterStartAndStop()
        {
            var flushes = 0;
            var control = new FakeServiceControl();
            var manager = Manager(control, flush: () => flushes++);
            manager.Start(Profile(), false);
            manager.Stop();
            Assert.Equal(2, flushes);
        }

        [Fact]
        public void RestartAlwaysStopsFirst()
        {
            var control = FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true);
            Manager(control).Restart(Profile("auto"), false);
            Assert.Equal(new[] { "stop", "config", "start" }, control.Calls);
            Assert.Equal("-5", control.Args);
        }

        [Fact]
        public void ReconfigureIsANoOpWhenNotInstalled()
        {
            var control = new FakeServiceControl();
            Manager(control).Reconfigure(Profile());
            Assert.Empty(control.Calls);
        }

        [Fact]
        public void ReconfigureOfAStoppedServiceDoesNotStartIt()
        {
            var control = FakeServiceControl.InstalledWith(Paths.V30BinaryPath);
            Manager(control).Reconfigure(Profile("wseq"));
            Assert.Equal(new[] { "config" }, control.Calls);
            Assert.False(control.Running);
        }

        [Fact]
        public void ReconfigureOfARunningServiceRestartsIt()
        {
            var control = FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true);
            Manager(control).Reconfigure(Profile(scope: ProtectionScope.General));
            Assert.Equal(new[] { "stop", "config", "start" }, control.Calls);
            Assert.True(control.Running);
            Assert.DoesNotContain("--blacklist", control.BinaryPath);
        }

        [Fact]
        public void ReconfigureWithTheSameCommandLineDoesNothing()
        {
            var control = FakeServiceControl.InstalledWith(Paths.V30BinaryPath.ToUpperInvariant(), running: true);
            Manager(control).Reconfigure(Profile());
            Assert.Empty(control.Calls);
        }

        [Fact]
        public void StopOfAMissingServiceIsANoOp()
        {
            var control = new FakeServiceControl();
            Manager(control).Stop();
            Assert.Empty(control.Calls);
        }

        [Fact]
        public void RemoveStopsThenDeletes()
        {
            var control = FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true);
            Manager(control).Remove();
            Assert.Equal(new[] { "stop", "delete" }, control.Calls);
            Manager(control).Remove();
            Assert.Equal(2, control.Calls.Count);
        }

        [Fact]
        public void StartWithWindowsTogglesStartMode()
        {
            var control = FakeServiceControl.InstalledWith(Paths.V30BinaryPath);
            var manager = Manager(control);
            manager.SetStartWithWindows(true);
            Assert.Equal(ServiceStartMode.Automatic, control.StartMode);
            manager.SetStartWithWindows(true);
            manager.SetStartWithWindows(false);
            Assert.Equal(ServiceStartMode.Manual, control.StartMode);
            Assert.Equal(2, control.Calls.Count);
            Manager(new FakeServiceControl()).SetStartWithWindows(true); // not installed: nothing to do
        }

        [Fact]
        public void StateErrorsBecomeBusyInsteadOfCrashing()
        {
            var control = new FakeServiceControl { QueryFailure = ProtectionException.FromWin32(5, "query") };
            Assert.Equal(SvcState.Busy, Manager(control).State);
        }

        [Fact]
        public void SnapshotOfMissingService()
        {
            var snapshot = Manager(new FakeServiceControl()).Snapshot();
            Assert.False(snapshot.Installed);
            Assert.False(snapshot.Running);
        }

        [Fact]
        public void RestoreRemovesAServiceThatDidNotExistBefore()
        {
            var control = new FakeServiceControl();
            var manager = Manager(control);
            var snapshot = manager.Snapshot();
            manager.Start(Profile("mod9"), false);
            manager.Restore(snapshot);
            Assert.False(control.Installed);
        }

        [Fact]
        public void RestorePutsBackCommandLineStartModeAndRunningState()
        {
            var control = FakeServiceControl.InstalledWith(Paths.V30BinaryPath, running: true, mode: ServiceStartMode.Automatic);
            var manager = Manager(control);
            var snapshot = manager.Snapshot();
            manager.Restart(Profile("wchk"), false);
            control.StartMode = ServiceStartMode.Manual;
            control.RunState = SvcState.Stopped;
            manager.Restore(snapshot);
            Assert.Equal(Paths.V30BinaryPath, control.BinaryPath);
            Assert.Equal(ServiceStartMode.Automatic, control.StartMode);
            Assert.True(control.Running);
        }

        [Fact]
        public void RestoreStopsAServiceThatWasStoppedBefore()
        {
            var control = FakeServiceControl.InstalledWith(Paths.V30BinaryPath);
            var manager = Manager(control);
            var snapshot = manager.Snapshot();
            manager.Start(Profile("mod8"), false);
            manager.Restore(snapshot);
            Assert.False(control.Running);
            Assert.Equal(Paths.V30BinaryPath, control.BinaryPath);
        }

        [Fact]
        public void RestoreRecreatesADeletedService()
        {
            var control = FakeServiceControl.InstalledWith(Paths.V30BinaryPath);
            var manager = Manager(control);
            var snapshot = manager.Snapshot();
            manager.Remove();
            manager.Restore(snapshot);
            Assert.True(control.Installed);
            Assert.Equal(Paths.V30BinaryPath, control.BinaryPath);
        }

        [Fact]
        public void RestoreOfNullIsIgnored()
        {
            var control = new FakeServiceControl();
            Manager(control).Restore(null);
            Assert.Empty(control.Calls);
        }

        [Fact]
        public void ExpectedBinaryPathUsesTheInstallDir()
        {
            Assert.Equal(Paths.V30BinaryPath, Manager(new FakeServiceControl()).ExpectedBinaryPath(Profile()));
        }

        [Theory]
        [InlineData(1u, SvcState.Stopped)]
        [InlineData(2u, SvcState.Busy)]
        [InlineData(3u, SvcState.Busy)]
        [InlineData(4u, SvcState.Running)]
        [InlineData(5u, SvcState.Busy)]
        [InlineData(6u, SvcState.Busy)]
        [InlineData(7u, SvcState.Busy)]
        public void ScmStatesMapToUiStates(uint scmState, object expected)
        {
            Assert.Equal((SvcState)expected, WindowsServiceControl.Map(scmState));
        }
    }

    public class ErrorTextTests
    {
        [Theory]
        [InlineData(2, "antivirüs")]
        [InlineData(3, "antivirüs")]
        [InlineData(5, "yönetici")]
        [InlineData(193, "yeniden kur")]
        [InlineData(577, "imza")]
        [InlineData(1053, "WinDivert")]
        [InlineData(1058, "devre dışı")]
        [InlineData(1060, "yüklü değil")]
        [InlineData(1072, "silinmek")]
        [InlineData(1275, "engelledi")]
        [InlineData(1455, "yeniden başlat")]
        public void KnownCodesHaveActionableTurkishText(int code, string expected)
        {
            Assert.Contains(expected, ErrorText.ForWin32(code), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void UnknownCodesIncludeTheNumber()
        {
            Assert.Contains("(kod 1234)", ErrorText.ForWin32(1234));
        }

        [Theory]
        [InlineData(5, ProtectionErrorKind.AccessDenied)]
        [InlineData(2, ProtectionErrorKind.MissingFiles)]
        [InlineData(1053, ProtectionErrorKind.ServiceFailed)]
        public void FromWin32Kinds(int code, object kind)
        {
            var ex = ProtectionException.FromWin32(code, "İşlem");
            Assert.Equal((ProtectionErrorKind)kind, ex.Kind);
            Assert.Equal(code, ex.Win32Code);
            Assert.StartsWith("İşlem: ", ex.Message);
            Assert.IsType<System.ComponentModel.Win32Exception>(ex.InnerException);
        }

        [Fact]
        public void ExceptionTexts()
        {
            Assert.Equal("x", ErrorText.ForException(new ProtectionException(ProtectionErrorKind.General, "x")));
            Assert.Contains("yönetici", ErrorText.ForException(new System.ComponentModel.Win32Exception(5)));
            Assert.Contains("yönetici", ErrorText.ForException(new UnauthorizedAccessException()));
            Assert.Contains("zaman aşımı", ErrorText.ForException(new System.TimeoutException()));
            Assert.Equal("y", ErrorText.ForException(new AggregateException(new InvalidOperationException("y"))));
        }
    }
}
