using System;
using System.Linq;
using System.Security;
using System.Xml;
using System.Xml.Linq;

namespace GhostDpi
{
    /// <summary>
    /// Task Scheduler definition that starts the panel in the tray at logon.
    /// v3.0 created the task with schtasks defaults, which kill the app after 72 hours
    /// and skip it on battery; this definition fixes both.
    /// </summary>
    internal static class StartupTaskXml
    {
        public const string TaskName = "GhostDPI-Startup";
        public const string TrayArgument = "--tray";

        private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        public static string Build(string exePath, string userId, bool highest = true)
        {
            var exe = SecurityElement.Escape(exePath);
            var user = SecurityElement.Escape(userId);
            var dir = SecurityElement.Escape(System.IO.Path.GetDirectoryName(exePath) ?? "");
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n"
                + "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n"
                + "  <RegistrationInfo>\r\n"
                + "    <Author>GhostDPI</Author>\r\n"
                + "    <Description>GhostDPI panelini oturum açılınca tepside başlatır.</Description>\r\n"
                + "  </RegistrationInfo>\r\n"
                + "  <Triggers>\r\n"
                + "    <LogonTrigger>\r\n"
                + "      <Enabled>true</Enabled>\r\n"
                + "      <UserId>" + user + "</UserId>\r\n"
                + "      <Delay>PT3S</Delay>\r\n"
                + "    </LogonTrigger>\r\n"
                + "  </Triggers>\r\n"
                + "  <Principals>\r\n"
                + "    <Principal id=\"Author\">\r\n"
                + "      <UserId>" + user + "</UserId>\r\n"
                + "      <LogonType>InteractiveToken</LogonType>\r\n"
                + "      <RunLevel>" + (highest ? "HighestAvailable" : "LeastPrivilege") + "</RunLevel>\r\n"
                + "    </Principal>\r\n"
                + "  </Principals>\r\n"
                + "  <Settings>\r\n"
                + "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n"
                + "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n"
                + "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n"
                + "    <AllowHardTerminate>true</AllowHardTerminate>\r\n"
                + "    <StartWhenAvailable>false</StartWhenAvailable>\r\n"
                + "    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n"
                + "    <IdleSettings>\r\n"
                + "      <StopOnIdleEnd>false</StopOnIdleEnd>\r\n"
                + "      <RestartOnIdle>false</RestartOnIdle>\r\n"
                + "    </IdleSettings>\r\n"
                + "    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n"
                + "    <Enabled>true</Enabled>\r\n"
                + "    <Hidden>false</Hidden>\r\n"
                + "    <RunOnlyIfIdle>false</RunOnlyIfIdle>\r\n"
                + "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n"
                + "    <Priority>5</Priority>\r\n"
                + "  </Settings>\r\n"
                + "  <Actions Context=\"Author\">\r\n"
                + "    <Exec>\r\n"
                + "      <Command>" + exe + "</Command>\r\n"
                + "      <Arguments>" + TrayArgument + "</Arguments>\r\n"
                + "      <WorkingDirectory>" + dir + "</WorkingDirectory>\r\n"
                + "    </Exec>\r\n"
                + "  </Actions>\r\n"
                + "</Task>\r\n";
        }

        /// <summary>
        /// True when an existing task must be rewritten: unreadable, time-limited,
        /// battery-restricted, or pointing to another exe (moved install).
        /// </summary>
        public static bool NeedsRepair(string existingXml, string exePath)
        {
            if (string.IsNullOrWhiteSpace(existingXml))
            {
                return true;
            }
            XDocument document;
            try
            {
                document = XDocument.Parse(existingXml);
            }
            catch (XmlException)
            {
                return true;
            }
            var settings = document.Root?.Element(Ns + "Settings");
            if (settings == null)
            {
                return true;
            }
            // absent elements take the Task Scheduler defaults: 72 h limit, battery restrictions on
            if (Value(settings, "ExecutionTimeLimit") != "PT0S")
            {
                return true;
            }
            if (Value(settings, "DisallowStartIfOnBatteries") != "false" || Value(settings, "StopIfGoingOnBatteries") != "false")
            {
                return true;
            }
            var exec = document.Root.Element(Ns + "Actions")?.Element(Ns + "Exec");
            var command = (Value(exec, "Command") ?? "").Trim().Trim('"');
            if (!string.Equals(command, exePath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            var arguments = Value(exec, "Arguments") ?? "";
            return !arguments.Split(' ').Contains(TrayArgument);
        }

        private static string Value(XElement parent, string name)
        {
            return parent?.Element(Ns + name)?.Value.Trim();
        }
    }
}
