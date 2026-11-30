using System;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;

namespace GhostDpi
{
    /// <summary>Minimal Task Scheduler access (root folder).</summary>
    internal interface ITaskScheduler
    {
        /// <summary>Task XML, or null when the task does not exist.</summary>
        string GetXml(string name);

        void Register(string name, string xml);
        void Delete(string name);
    }

    internal interface IStartupManager
    {
        bool IsEnabled();
        void Enable();
        void Disable();

        /// <summary>Rewrites an existing but outdated task (v3.0 defaults, moved exe). True if it did.</summary>
        bool RepairIfNeeded();
    }

    /// <summary>
    /// Run-at-logon via a scheduled task: the app needs admin, and a HighestAvailable task
    /// starts it without a UAC prompt (a Run registry entry cannot).
    /// </summary>
    internal sealed class StartupManager : IStartupManager
    {
        private readonly ITaskScheduler _scheduler;
        private readonly string _exePath;
        private readonly string _userId;

        public StartupManager(ITaskScheduler scheduler, string exePath, string userId)
        {
            _scheduler = scheduler;
            _exePath = exePath;
            _userId = userId;
        }

        public static StartupManager CreateDefault()
        {
            return new StartupManager(new ComTaskScheduler(), Application.ExecutablePath,
                WindowsIdentity.GetCurrent().Name);
        }

        public bool IsEnabled()
        {
            return _scheduler.GetXml(StartupTaskXml.TaskName) != null;
        }

        public void Enable()
        {
            _scheduler.Register(StartupTaskXml.TaskName, StartupTaskXml.Build(_exePath, _userId));
            Logger.Append("startup task registered");
        }

        public void Disable()
        {
            _scheduler.Delete(StartupTaskXml.TaskName);
            Logger.Append("startup task removed");
        }

        public bool RepairIfNeeded()
        {
            var xml = _scheduler.GetXml(StartupTaskXml.TaskName);
            if (xml == null || !StartupTaskXml.NeedsRepair(xml, _exePath))
            {
                return false;
            }
            Enable();
            Logger.Append("startup task repaired (old definition)");
            return true;
        }
    }

    /// <summary>Task Scheduler 2.0 through its COM API ("Schedule.Service").</summary>
    internal sealed class ComTaskScheduler : ITaskScheduler
    {
        private const int CreateOrUpdate = 6;
        private const int LogonInteractiveToken = 3;
        private const int FileNotFound = unchecked((int)0x80070002);

        public string GetXml(string name)
        {
            return WithRootFolder(folder =>
            {
                try
                {
                    return (string)folder.GetTask(name).Xml;
                }
                catch (COMException ex) when (ex.HResult == FileNotFound)
                {
                    return null;
                }
                catch (System.IO.FileNotFoundException)
                {
                    return null;
                }
            });
        }

        public void Register(string name, string xml)
        {
            WithRootFolder<object>(folder =>
            {
                folder.RegisterTask(name, xml, CreateOrUpdate, null, null, LogonInteractiveToken, null);
                return null;
            });
        }

        public void Delete(string name)
        {
            WithRootFolder<object>(folder =>
            {
                try
                {
                    folder.DeleteTask(name, 0);
                }
                catch (COMException ex) when (ex.HResult == FileNotFound)
                {
                    // already gone
                }
                catch (System.IO.FileNotFoundException)
                {
                    // already gone
                }
                return null;
            });
        }

        private static T WithRootFolder<T>(Func<dynamic, T> action)
        {
            var type = Type.GetTypeFromProgID("Schedule.Service", true);
            dynamic service = Activator.CreateInstance(type);
            try
            {
                service.Connect();
                dynamic folder = service.GetFolder("\\");
                try
                {
                    return action(folder);
                }
                finally
                {
                    Marshal.FinalReleaseComObject(folder);
                }
            }
            finally
            {
                Marshal.FinalReleaseComObject(service);
            }
        }
    }
}
