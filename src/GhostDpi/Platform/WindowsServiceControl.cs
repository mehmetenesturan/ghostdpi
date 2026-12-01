using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace GhostDpi
{
    internal enum SvcState
    {
        NotInstalled,
        Running,
        Stopped,
        Busy,
    }

    internal sealed class ServiceConfigInfo
    {
        public ServiceConfigInfo(string binaryPath, ServiceStartMode startMode)
        {
            BinaryPath = binaryPath;
            StartMode = startMode;
        }

        public string BinaryPath { get; }
        public ServiceStartMode StartMode { get; }
    }

    /// <summary>Low-level control of one Windows service.</summary>
    internal interface IServiceControl
    {
        SvcState QueryState();

        /// <summary>Null when the service does not exist.</summary>
        ServiceConfigInfo QueryConfig();

        void Create(string binaryPath, ServiceStartMode startMode);
        void ChangeBinaryPath(string binaryPath);
        void ChangeStartMode(ServiceStartMode startMode);
        void Start(TimeSpan timeout);
        void Stop(TimeSpan timeout);
        void Delete();
    }

    /// <summary>
    /// Service Control Manager through advapi32 directly: no sc.exe command-line quoting,
    /// exact Win32 error codes, and the service's own exit code when it fails to start.
    /// </summary>
    internal sealed class WindowsServiceControl : IServiceControl
    {
        private const uint ScManagerConnect = 0x0001;
        private const uint ScManagerCreateService = 0x0002;
        private const uint ServiceQueryConfig = 0x0001;
        private const uint ServiceChangeConfig = 0x0002;
        private const uint ServiceQueryStatus = 0x0004;
        private const uint ServiceStart = 0x0010;
        private const uint ServiceStop = 0x0020;
        private const uint DeleteAccess = 0x10000;
        private const uint ServiceWin32OwnProcess = 0x00000010;
        private const uint ServiceErrorNormal = 0x00000001;
        private const uint ServiceNoChange = 0xFFFFFFFF;
        private const uint ServiceControlStop = 0x00000001;
        private const uint ServiceConfigDescription = 1;

        private const int ErrorInsufficientBuffer = 122;
        private const int ErrorServiceAlreadyRunning = 1056;
        private const int ErrorServiceDoesNotExist = 1060;
        private const int ErrorServiceNotActive = 1062;
        private const int ErrorServiceCannotAcceptControl = 1061;
        private const int ErrorServiceMarkedForDelete = 1072;
        private const int ErrorServiceSpecific = 1066;

        private readonly string _name;
        private readonly string _displayName;
        private readonly string _description;

        public WindowsServiceControl(string name, string displayName = null, string description = null)
        {
            _name = name;
            _displayName = displayName ?? name;
            _description = description;
        }

        public SvcState QueryState()
        {
            using (var scm = OpenManager(ScManagerConnect))
            using (var service = OpenServiceHandle(scm, ServiceQueryStatus, out var error))
            {
                if (service.IsInvalid)
                {
                    if (error == ErrorServiceDoesNotExist)
                    {
                        return SvcState.NotInstalled;
                    }
                    throw ProtectionException.FromWin32(error, "Servis sorgulanamadı");
                }
                return Map(QueryStatus(service).CurrentState);
            }
        }

        public ServiceConfigInfo QueryConfig()
        {
            using (var scm = OpenManager(ScManagerConnect))
            using (var service = OpenServiceHandle(scm, ServiceQueryConfig, out var error))
            {
                if (service.IsInvalid)
                {
                    if (error == ErrorServiceDoesNotExist)
                    {
                        return null;
                    }
                    throw ProtectionException.FromWin32(error, "Servis ayarları okunamadı");
                }
                QueryServiceConfig(service, IntPtr.Zero, 0, out var needed);
                var lastError = Marshal.GetLastWin32Error();
                if (lastError != ErrorInsufficientBuffer)
                {
                    throw ProtectionException.FromWin32(lastError, "Servis ayarları okunamadı");
                }
                var buffer = Marshal.AllocHGlobal((int)needed);
                try
                {
                    if (!QueryServiceConfig(service, buffer, needed, out needed))
                    {
                        throw ProtectionException.FromWin32(Marshal.GetLastWin32Error(), "Servis ayarları okunamadı");
                    }
                    var config = (QueryServiceConfigStruct)Marshal.PtrToStructure(buffer, typeof(QueryServiceConfigStruct));
                    return new ServiceConfigInfo(config.BinaryPathName, (ServiceStartMode)config.StartType);
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }

        public void Create(string binaryPath, ServiceStartMode startMode)
        {
            for (var attempt = 0; ; attempt++)
            {
                using (var scm = OpenManager(ScManagerConnect | ScManagerCreateService))
                using (var service = CreateService(scm, _name, _displayName,
                    ServiceQueryStatus | ServiceChangeConfig | ServiceQueryConfig, ServiceWin32OwnProcess,
                    (uint)startMode, ServiceErrorNormal, binaryPath, null, IntPtr.Zero, null, null, null))
                {
                    if (!service.IsInvalid)
                    {
                        if (!string.IsNullOrEmpty(_description))
                        {
                            var info = new ServiceDescription { Description = _description };
                            ChangeServiceConfig2(service, ServiceConfigDescription, ref info);
                        }
                        return;
                    }
                    var error = Marshal.GetLastWin32Error();
                    // a just-deleted service lingers until all handles close
                    if (error != ErrorServiceMarkedForDelete || attempt >= 10)
                    {
                        throw ProtectionException.FromWin32(error, "Servis oluşturulamadı");
                    }
                }
                Thread.Sleep(500);
            }
        }

        public void ChangeBinaryPath(string binaryPath)
        {
            Change(binaryPath, ServiceNoChange);
        }

        public void ChangeStartMode(ServiceStartMode startMode)
        {
            Change(null, (uint)startMode);
        }

        public void Start(TimeSpan timeout)
        {
            using (var scm = OpenManager(ScManagerConnect))
            using (var service = OpenExisting(scm, ServiceStart | ServiceQueryStatus, "Servis başlatılamadı"))
            {
                // someone else may be starting or stopping it right now
                if (WaitWhilePending(service, timeout) == 4)
                {
                    return;
                }
                if (!StartService(service, 0, null))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != ErrorServiceAlreadyRunning)
                    {
                        throw ProtectionException.FromWin32(error, "Servis başlatılamadı");
                    }
                }
                var watch = Stopwatch.StartNew();
                while (true)
                {
                    var status = QueryStatus(service);
                    if (status.CurrentState == 4)
                    {
                        return;
                    }
                    if (status.CurrentState == 1)
                    {
                        throw StartFailure(status);
                    }
                    if (watch.Elapsed > timeout)
                    {
                        throw new ProtectionException(ProtectionErrorKind.Timeout,
                            "Servis " + (int)timeout.TotalSeconds + " saniyede başlamadı.");
                    }
                    Thread.Sleep(200);
                }
            }
        }

        public void Stop(TimeSpan timeout)
        {
            using (var scm = OpenManager(ScManagerConnect))
            using (var service = OpenExisting(scm, ServiceStop | ServiceQueryStatus, "Servis durdurulamadı"))
            {
                // a pending start/stop (installer, Windows, an earlier timed-out stop) cannot take a STOP yet
                if (WaitWhilePending(service, timeout) == 1)
                {
                    return;
                }
                var status = new ServiceStatus();
                if (!ControlService(service, ServiceControlStop, ref status))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == ErrorServiceCannotAcceptControl)
                    {
                        if (WaitWhilePending(service, timeout) == 1)
                        {
                            return;
                        }
                        if (!ControlService(service, ServiceControlStop, ref status))
                        {
                            error = Marshal.GetLastWin32Error();
                            if (error != ErrorServiceNotActive)
                            {
                                throw ProtectionException.FromWin32(error, "Servis durdurulamadı");
                            }
                        }
                    }
                    else if (error != ErrorServiceNotActive)
                    {
                        throw ProtectionException.FromWin32(error, "Servis durdurulamadı");
                    }
                }
                var watch = Stopwatch.StartNew();
                while (QueryStatus(service).CurrentState != 1)
                {
                    if (watch.Elapsed > timeout)
                    {
                        throw new ProtectionException(ProtectionErrorKind.Timeout,
                            "Servis " + (int)timeout.TotalSeconds + " saniyede durmadı.");
                    }
                    Thread.Sleep(200);
                }
            }
        }

        public void Delete()
        {
            using (var scm = OpenManager(ScManagerConnect))
            {
                using (var service = OpenServiceHandle(scm, DeleteAccess | ServiceQueryStatus, out var error))
                {
                    if (service.IsInvalid)
                    {
                        if (error == ErrorServiceDoesNotExist)
                        {
                            return;
                        }
                        throw ProtectionException.FromWin32(error, "Servis kaldırılamadı");
                    }
                    if (!DeleteService(service))
                    {
                        var deleteError = Marshal.GetLastWin32Error();
                        if (deleteError != ErrorServiceMarkedForDelete)
                        {
                            throw ProtectionException.FromWin32(deleteError, "Servis kaldırılamadı");
                        }
                    }
                }
                // wait until the SCM really forgets it, so a following Create does not hit 1072
                for (var i = 0; i < 25; i++)
                {
                    using (var probe = OpenServiceHandle(scm, ServiceQueryStatus, out var error))
                    {
                        if (probe.IsInvalid && error == ErrorServiceDoesNotExist)
                        {
                            return;
                        }
                    }
                    Thread.Sleep(200);
                }
            }
        }

        private void Change(string binaryPath, uint startType)
        {
            using (var scm = OpenManager(ScManagerConnect))
            using (var service = OpenExisting(scm, ServiceChangeConfig, "Servis ayarlanamadı"))
            {
                if (!ChangeServiceConfig(service, ServiceNoChange, startType, ServiceNoChange, binaryPath,
                    null, IntPtr.Zero, null, null, null, null))
                {
                    throw ProtectionException.FromWin32(Marshal.GetLastWin32Error(), "Servis ayarlanamadı");
                }
            }
        }

        private static ProtectionException StartFailure(ServiceStatusProcess status)
        {
            if (status.Win32ExitCode == ErrorServiceSpecific)
            {
                return new ProtectionException(ProtectionErrorKind.ExitedImmediately,
                    "goodbyedpi hata koduyla kapandı (" + status.ServiceSpecificExitCode + "). "
                    + "WinDivert başka bir program tarafından kullanılıyor ya da antivirüs engelliyor olabilir.");
            }
            if (status.Win32ExitCode != 0)
            {
                return ProtectionException.FromWin32((int)status.Win32ExitCode, "Servis başlatılamadı");
            }
            return new ProtectionException(ProtectionErrorKind.ExitedImmediately,
                "goodbyedpi başlar başlamaz kapandı. WinDivert sürücüsü yüklenemedi ya da başka bir DPI aracı çalışıyor.");
        }

        private ScHandle OpenServiceHandle(ScHandle scm, uint access, out int error)
        {
            var handle = OpenService(scm, _name, access);
            error = handle.IsInvalid ? Marshal.GetLastWin32Error() : 0;
            return handle;
        }

        private ScHandle OpenExisting(ScHandle scm, uint access, string operation)
        {
            var handle = OpenServiceHandle(scm, access, out var error);
            if (handle.IsInvalid)
            {
                handle.Dispose();
                throw ProtectionException.FromWin32(error, operation);
            }
            return handle;
        }

        private static ScHandle OpenManager(uint access)
        {
            var handle = OpenSCManager(null, null, access);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw ProtectionException.FromWin32(error, "Servis yöneticisine bağlanılamadı");
            }
            return handle;
        }

        private static ServiceStatusProcess QueryStatus(ScHandle service)
        {
            var status = new ServiceStatusProcess();
            if (!QueryServiceStatusEx(service, 0, ref status, Marshal.SizeOf(typeof(ServiceStatusProcess)), out _))
            {
                throw ProtectionException.FromWin32(Marshal.GetLastWin32Error(), "Servis durumu okunamadı");
            }
            return status;
        }

        /// <summary>Waits while the service is in a *_PENDING state; returns the state it settled in.</summary>
        private static uint WaitWhilePending(ScHandle service, TimeSpan timeout)
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                var state = QueryStatus(service).CurrentState;
                if (!IsPending(state) || watch.Elapsed > timeout)
                {
                    return state;
                }
                Thread.Sleep(200);
            }
        }

        internal static bool IsPending(uint state)
        {
            return state == 2 || state == 3 || state == 5 || state == 6;
        }

        internal static SvcState Map(uint state)
        {
            switch (state)
            {
                case 1:
                    return SvcState.Stopped;
                case 4:
                    return SvcState.Running;
                default:
                    return SvcState.Busy;
            }
        }

        // ---------- native ----------

        private sealed class ScHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            public ScHandle()
                : base(true)
            {
            }

            protected override bool ReleaseHandle()
            {
                return CloseServiceHandle(handle);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ServiceStatus
        {
            public uint ServiceType;
            public uint CurrentState;
            public uint ControlsAccepted;
            public uint Win32ExitCode;
            public uint ServiceSpecificExitCode;
            public uint CheckPoint;
            public uint WaitHint;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ServiceStatusProcess
        {
            public uint ServiceType;
            public uint CurrentState;
            public uint ControlsAccepted;
            public uint Win32ExitCode;
            public uint ServiceSpecificExitCode;
            public uint CheckPoint;
            public uint WaitHint;
            public uint ProcessId;
            public uint ServiceFlags;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct QueryServiceConfigStruct
        {
            public uint ServiceType;
            public uint StartType;
            public uint ErrorControl;
            [MarshalAs(UnmanagedType.LPWStr)] public string BinaryPathName;
            [MarshalAs(UnmanagedType.LPWStr)] public string LoadOrderGroup;
            public uint TagId;
            [MarshalAs(UnmanagedType.LPWStr)] public string Dependencies;
            [MarshalAs(UnmanagedType.LPWStr)] public string ServiceStartName;
            [MarshalAs(UnmanagedType.LPWStr)] public string DisplayName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ServiceDescription
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string Description;
        }

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern ScHandle OpenSCManager(string machineName, string databaseName, uint access);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern ScHandle OpenService(ScHandle manager, string serviceName, uint access);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern ScHandle CreateService(ScHandle manager, string serviceName, string displayName,
            uint access, uint serviceType, uint startType, uint errorControl, string binaryPathName,
            string loadOrderGroup, IntPtr tagId, string dependencies, string serviceStartName, string password);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ChangeServiceConfig(ScHandle service, uint serviceType, uint startType,
            uint errorControl, string binaryPathName, string loadOrderGroup, IntPtr tagId, string dependencies,
            string serviceStartName, string password, string displayName);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "ChangeServiceConfig2W")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ChangeServiceConfig2(ScHandle service, uint infoLevel, ref ServiceDescription info);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryServiceConfigW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryServiceConfig(ScHandle service, IntPtr buffer, uint bufferSize, out uint bytesNeeded);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryServiceStatusEx(ScHandle service, int infoLevel, ref ServiceStatusProcess buffer,
            int bufferSize, out int bytesNeeded);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "StartServiceW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool StartService(ScHandle service, int argumentCount, string[] arguments);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ControlService(ScHandle service, uint control, ref ServiceStatus status);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteService(ScHandle service);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseServiceHandle(IntPtr handle);
    }
}
