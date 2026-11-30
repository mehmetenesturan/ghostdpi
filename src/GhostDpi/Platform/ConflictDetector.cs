using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;

namespace GhostDpi
{
    internal enum ConflictKind
    {
        Service,
        Process,
    }

    /// <summary>Another WinDivert-based DPI tool; two of them at once break each other.</summary>
    internal sealed class ConflictInfo
    {
        public ConflictInfo(ConflictKind kind, string name, int processId = 0)
        {
            Kind = kind;
            Name = name;
            ProcessId = processId;
        }

        public ConflictKind Kind { get; }
        public string Name { get; }
        public int ProcessId { get; }

        public override string ToString()
        {
            return (Kind == ConflictKind.Service ? "servis: " : "program: ") + Name;
        }
    }

    internal sealed class ServiceEntry
    {
        public ServiceEntry(string name, string displayName, bool running)
        {
            Name = name;
            DisplayName = displayName;
            Running = running;
        }

        public string Name { get; }
        public string DisplayName { get; }
        public bool Running { get; }
    }

    internal sealed class ProcessEntry
    {
        public ProcessEntry(string name, int id, string path)
        {
            Name = name;
            Id = id;
            Path = path;
        }

        public string Name { get; }
        public int Id { get; }

        /// <summary>Executable path, or null if it could not be read.</summary>
        public string Path { get; }
    }

    internal interface ISystemInspector
    {
        IEnumerable<ServiceEntry> Services();
        IEnumerable<ProcessEntry> Processes();
        void StopService(string name);
        void KillProcess(int id);
    }

    internal interface IConflictService
    {
        IReadOnlyList<ConflictInfo> Find();
        void Resolve(IEnumerable<ConflictInfo> conflicts);
    }

    internal sealed class ConflictDetector : IConflictService
    {
        private static readonly string[] ServiceMarkers = { "goodbyedpi", "zapret", "winws" };
        private static readonly string[] ProcessNames = { "goodbyedpi", "winws" };

        private readonly ISystemInspector _system;
        private readonly string _ownService;
        private readonly string _installDir;

        public ConflictDetector(ISystemInspector system, string ownService, string installDir)
        {
            _system = system;
            _ownService = ownService;
            _installDir = installDir;
        }

        public IReadOnlyList<ConflictInfo> Find()
        {
            var conflicts = new List<ConflictInfo>();
            try
            {
                foreach (var service in _system.Services())
                {
                    if (!service.Running || string.Equals(service.Name, _ownService, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    var text = (service.Name + " " + service.DisplayName).ToLowerInvariant();
                    if (ServiceMarkers.Any(text.Contains))
                    {
                        conflicts.Add(new ConflictInfo(ConflictKind.Service, service.Name));
                    }
                }
                foreach (var process in _system.Processes())
                {
                    if (!ProcessNames.Any(n => string.Equals(n, process.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                    if (IsOurs(process.Path))
                    {
                        continue;
                    }
                    // a foreign service's process is already reported (and stopped) as the service
                    conflicts.Add(new ConflictInfo(ConflictKind.Process, process.Name + ".exe", process.Id));
                }
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                Logger.Error("conflict scan", ex);
            }
            return conflicts;
        }

        public void Resolve(IEnumerable<ConflictInfo> conflicts)
        {
            foreach (var conflict in conflicts.OrderBy(c => c.Kind == ConflictKind.Service ? 0 : 1))
            {
                try
                {
                    if (conflict.Kind == ConflictKind.Service)
                    {
                        _system.StopService(conflict.Name);
                    }
                    else
                    {
                        _system.KillProcess(conflict.ProcessId);
                    }
                    Logger.Append("conflict stopped: " + conflict);
                }
                catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException
                    || ex is ArgumentException || ex is System.ServiceProcess.TimeoutException)
                {
                    Logger.Error("conflict stop " + conflict, ex);
                }
            }
        }

        private bool IsOurs(string path)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(_installDir))
            {
                // unreadable path: our own service is the only goodbyedpi we would not be able to read
                return path == null;
            }
            var dir = Path.GetFullPath(_installDir).TrimEnd('\\') + "\\";
            return path.StartsWith(dir, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal sealed class SystemInspector : ISystemInspector
    {
        public IEnumerable<ServiceEntry> Services()
        {
            var services = ServiceController.GetServices();
            try
            {
                return services.Select(s => new ServiceEntry(s.ServiceName, s.DisplayName,
                    s.Status == ServiceControllerStatus.Running)).ToList();
            }
            finally
            {
                foreach (var service in services)
                {
                    service.Dispose();
                }
            }
        }

        public IEnumerable<ProcessEntry> Processes()
        {
            var result = new List<ProcessEntry>();
            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    string path = null;
                    try
                    {
                        path = process.MainModule?.FileName;
                    }
                    catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
                    {
                        // protected or exited process
                    }
                    result.Add(new ProcessEntry(process.ProcessName, process.Id, path));
                }
            }
            return result;
        }

        public void StopService(string name)
        {
            using (var controller = new ServiceController(name))
            {
                if (controller.Status != ServiceControllerStatus.Stopped)
                {
                    controller.Stop();
                    controller.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                }
            }
        }

        public void KillProcess(int id)
        {
            using (var process = Process.GetProcessById(id))
            {
                process.Kill();
                process.WaitForExit(5000);
            }
        }
    }
}
