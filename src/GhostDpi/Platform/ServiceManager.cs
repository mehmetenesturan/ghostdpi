using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading;

namespace GhostDpi
{
    /// <summary>The service's state before an operation, so a failed auto-tune can put it back.</summary>
    internal sealed class ProtectionSnapshot
    {
        public ProtectionSnapshot(bool installed, bool running, string binaryPath, ServiceStartMode startMode)
        {
            Installed = installed;
            Running = running;
            BinaryPath = binaryPath;
            StartMode = startMode;
        }

        public bool Installed { get; }
        public bool Running { get; }
        public string BinaryPath { get; }
        public ServiceStartMode StartMode { get; }
    }

    /// <summary>High-level protection control used by the controller and the tuner.</summary>
    internal interface IProtection
    {
        SvcState State { get; }

        /// <summary>Command line the service would get for this profile.</summary>
        string ExpectedBinaryPath(ServiceProfile profile);

        ProtectionSnapshot Snapshot();
        void Restore(ProtectionSnapshot snapshot);

        /// <summary>Checks files, installs or re-points the service if needed, starts it and verifies it stays up.</summary>
        void Start(ServiceProfile profile, bool startWithWindows);

        /// <summary>Like <see cref="Start"/> but stops a running service first (used to switch methods).</summary>
        void Restart(ServiceProfile profile, bool startWithWindows);

        /// <summary>Updates an installed service; restarts it only if it was running. No-op if not installed.</summary>
        void Reconfigure(ServiceProfile profile);

        void Stop();
        void Remove();
        void SetStartWithWindows(bool enabled);

        /// <summary>Files that must exist for this profile but do not.</summary>
        IReadOnlyList<string> MissingFiles(ServiceProfile profile);

        ServiceConfigInfo ReadConfig();
    }

    internal sealed class ServiceManager : IProtection
    {
        private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(15);

        private static readonly string[] DriverFiles = { @"x86_64\WinDivert.dll", @"x86_64\WinDivert64.sys" };

        private readonly IServiceControl _control;
        private readonly string _installDir;
        private readonly Func<string, bool> _fileExists;
        private readonly Action _flushDns;
        private readonly TimeSpan _verifyDelay;

        public ServiceManager(IServiceControl control, string installDir, Func<string, bool> fileExists = null,
            Action flushDns = null, TimeSpan? verifyDelay = null)
        {
            _control = control ?? throw new ArgumentNullException(nameof(control));
            _installDir = installDir;
            _fileExists = fileExists ?? File.Exists;
            _flushDns = flushDns ?? (() => { });
            _verifyDelay = verifyDelay ?? TimeSpan.FromMilliseconds(700);
        }

        public SvcState State
        {
            get
            {
                try
                {
                    return _control.QueryState();
                }
                catch (ProtectionException ex)
                {
                    Logger.Error("query state", ex);
                    return SvcState.Busy;
                }
            }
        }

        public string ExpectedBinaryPath(ServiceProfile profile)
        {
            return BinPathBuilder.Build(_installDir, profile);
        }

        public ServiceConfigInfo ReadConfig()
        {
            return _control.QueryConfig();
        }

        public ProtectionSnapshot Snapshot()
        {
            var config = _control.QueryConfig();
            if (config == null)
            {
                return new ProtectionSnapshot(false, false, null, ServiceStartMode.Manual);
            }
            return new ProtectionSnapshot(true, _control.QueryState() == SvcState.Running, config.BinaryPath, config.StartMode);
        }

        public void Restore(ProtectionSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return;
            }
            var config = _control.QueryConfig();
            if (!snapshot.Installed)
            {
                if (config != null)
                {
                    StopIfRunning();
                    _control.Delete();
                    Logger.Append("service restored: removed");
                }
                return;
            }

            if (config == null)
            {
                _control.Create(snapshot.BinaryPath, snapshot.StartMode);
            }
            else
            {
                var changed = !BinPathBuilder.Equivalent(config.BinaryPath, snapshot.BinaryPath);
                if (changed)
                {
                    StopIfRunning();
                    _control.ChangeBinaryPath(snapshot.BinaryPath);
                }
                if (config.StartMode != snapshot.StartMode)
                {
                    _control.ChangeStartMode(snapshot.StartMode);
                }
            }

            if (snapshot.Running)
            {
                if (_control.QueryState() != SvcState.Running)
                {
                    _control.Start(StartTimeout);
                    _flushDns();
                }
            }
            else
            {
                StopIfRunning();
            }
            Logger.Append("service restored: " + (snapshot.Running ? "running" : "stopped"));
        }

        public void Start(ServiceProfile profile, bool startWithWindows)
        {
            EnsureFiles(profile);
            var expected = ExpectedBinaryPath(profile);
            var config = _control.QueryConfig();
            if (config == null)
            {
                _control.Create(expected, startWithWindows ? ServiceStartMode.Automatic : ServiceStartMode.Manual);
                Logger.Append("service installed: " + profile.Describe());
            }
            else
            {
                if (!BinPathBuilder.Equivalent(config.BinaryPath, expected))
                {
                    StopIfRunning();
                    _control.ChangeBinaryPath(expected);
                    Logger.Append("service reconfigured: " + profile.Describe());
                }
                if (config.StartMode == ServiceStartMode.Disabled)
                {
                    _control.ChangeStartMode(startWithWindows ? ServiceStartMode.Automatic : ServiceStartMode.Manual);
                }
            }

            if (_control.QueryState() != SvcState.Running)
            {
                _control.Start(StartTimeout);
                VerifyStaysRunning();
            }
            _flushDns();
            Logger.Append("service started: " + profile.Describe());
        }

        public void Restart(ServiceProfile profile, bool startWithWindows)
        {
            StopIfRunning();
            Start(profile, startWithWindows);
        }

        public void Reconfigure(ServiceProfile profile)
        {
            var config = _control.QueryConfig();
            if (config == null)
            {
                return;
            }
            var expected = ExpectedBinaryPath(profile);
            if (BinPathBuilder.Equivalent(config.BinaryPath, expected))
            {
                return;
            }
            var wasRunning = _control.QueryState() == SvcState.Running;
            if (wasRunning)
            {
                EnsureFiles(profile);
                Stop();
            }
            _control.ChangeBinaryPath(expected);
            Logger.Append("service reconfigured: " + profile.Describe());
            if (wasRunning)
            {
                _control.Start(StartTimeout);
                VerifyStaysRunning();
                _flushDns();
            }
        }

        public void Stop()
        {
            if (_control.QueryState() == SvcState.NotInstalled)
            {
                return;
            }
            _control.Stop(StopTimeout);
            _flushDns();
            Logger.Append("service stopped");
        }

        public void Remove()
        {
            if (_control.QueryConfig() == null)
            {
                return;
            }
            StopIfRunning();
            _control.Delete();
            Logger.Append("service removed");
        }

        public void SetStartWithWindows(bool enabled)
        {
            var config = _control.QueryConfig();
            var wanted = enabled ? ServiceStartMode.Automatic : ServiceStartMode.Manual;
            if (config != null && config.StartMode != wanted)
            {
                _control.ChangeStartMode(wanted);
                Logger.Append("service start mode: " + wanted);
            }
        }

        public IReadOnlyList<string> MissingFiles(ServiceProfile profile)
        {
            var scope = profile?.Scope ?? ProtectionScope.General;
            var required = new List<string> { BinPathBuilder.ExePath(scope) };
            required.AddRange(DriverFiles);
            if (scope != ProtectionScope.General)
            {
                required.Add(BinPathBuilder.BlacklistFileName);
            }
            if (scope == ProtectionScope.Browser)
            {
                required.Add(BinPathBuilder.BrowserListFileName);
            }
            return required.Where(f => !_fileExists(Path.Combine(_installDir, f))).ToList();
        }

        private void EnsureFiles(ServiceProfile profile)
        {
            var missing = MissingFiles(profile);
            if (missing.Count > 0)
            {
                throw new ProtectionException(ProtectionErrorKind.MissingFiles,
                    "Eksik dosya: " + string.Join(", ", missing.Select(Path.GetFileName)) + ". "
                    + "Antivirüs silmiş olabilir: GhostDPI'ı yeniden kur ve kurulum klasörünü "
                    + "antivirüs istisnalarına ekle.");
            }
        }

        private void StopIfRunning()
        {
            var state = _control.QueryState();
            if (state == SvcState.Running || state == SvcState.Busy)
            {
                _control.Stop(StopTimeout);
            }
        }

        /// <summary>goodbyedpi exits right away on bad arguments or when WinDivert cannot load.</summary>
        private void VerifyStaysRunning()
        {
            if (_verifyDelay > TimeSpan.Zero)
            {
                Thread.Sleep(_verifyDelay);
            }
            if (_control.QueryState() != SvcState.Running)
            {
                throw new ProtectionException(ProtectionErrorKind.ExitedImmediately,
                    "goodbyedpi başlar başlamaz kapandı. WinDivert sürücüsü yüklenemedi ya da başka bir "
                    + "DPI aracı (GoodbyeDPI, zapret) çalışıyor olabilir.");
            }
        }
    }
}
