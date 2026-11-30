using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GhostDpi
{
    internal sealed class CommandLine
    {
        public bool Tray;

        /// <summary>--diag &lt;file&gt;: write a diagnostics report and exit.</summary>
        public string DiagnosticsPath;

        /// <summary>--selftest &lt;file&gt;: try every method on this network, write the results and exit.</summary>
        public string SelfTestPath;

        public string Error;

        public static CommandLine Parse(string[] args)
        {
            var result = new CommandLine();
            for (var i = 0; i < (args ?? new string[0]).Length; i++)
            {
                var arg = args[i];
                switch (arg.ToLowerInvariant())
                {
                    case "--tray":
                        result.Tray = true;
                        break;
                    case "--diag":
                    case "--selftest":
                        if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                        {
                            result.Error = arg + " bir dosya yolu bekliyor";
                            return result;
                        }
                        if (arg.Equals("--diag", StringComparison.OrdinalIgnoreCase))
                        {
                            result.DiagnosticsPath = args[++i];
                        }
                        else
                        {
                            result.SelfTestPath = args[++i];
                        }
                        break;
                    default:
                        // unknown arguments are ignored so old shortcuts keep working
                        break;
                }
            }
            return result;
        }
    }

    internal static class Program
    {
        internal const string InstanceName = "GhostDPI-Panel-7F3A9C41";

        [STAThread]
        private static int Main(string[] args)
        {
            var options = CommandLine.Parse(args);
            InstallExceptionHandlers();
            if (options.Error != null)
            {
                Logger.Append("command line: " + options.Error);
                return 64;
            }
            if (options.DiagnosticsPath != null)
            {
                return RunDiagnostics(options.DiagnosticsPath);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            using (var instance = new SingleInstance(InstanceName))
            {
                if (!instance.IsFirst)
                {
                    if (options.SelfTestPath != null)
                    {
                        File.WriteAllText(options.SelfTestPath, "GhostDPI paneli açık; önce panelden çık.", Encoding.UTF8);
                        return 3;
                    }
                    if (!options.Tray)
                    {
                        instance.SignalFirstInstance();
                    }
                    return 0;
                }
                if (options.SelfTestPath != null)
                {
                    return RunSelfTest(options.SelfTestPath);
                }

                Logger.Append("panel started v" + AppInfo.Version + (options.Tray ? " (tray)" : ""));
                var services = AppServicesFactory.CreateDefault();
                var controller = new AppController(services);
                using (var form = new MainForm(controller, options.Tray))
                {
                    instance.ListenForShowRequests(() =>
                    {
                        if (form.IsHandleCreated && !form.IsDisposed)
                        {
                            form.BeginInvoke(new Action(form.RestoreFromTray));
                        }
                    });
                    Application.Run(form);
                }
                Logger.Append("panel closed");
                return 0;
            }
        }

        private static void InstallExceptionHandlers()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) =>
            {
                Logger.Error("unhandled (ui)", e.Exception);
                MessageBox.Show("Beklenmeyen bir hata oluştu ve günlüğe yazıldı:\n\n" + e.Exception.Message,
                    AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                Logger.Error("unhandled (fatal)", e.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                Logger.Error("unobserved task", e.Exception);
                e.SetObserved();
            };
        }

        private static int RunDiagnostics(string path)
        {
            try
            {
                var services = AppServicesFactory.CreateDefault();
                var controller = new AppController(services);
                var report = controller.BuildDiagnosticsAsync(CancellationToken.None).GetAwaiter().GetResult();
                File.WriteAllText(path, report, Encoding.UTF8);
                return 0;
            }
            catch (Exception ex) when (AppController.IsRecoverable(ex))
            {
                Logger.Error("diag", ex);
                return 1;
            }
        }

        private static int RunSelfTest(string path)
        {
            var services = AppServicesFactory.CreateDefault();
            using (var writer = new StringWriter())
            {
                int code;
                try
                {
                    code = SelfTest.RunAsync(services.Protection, services.Connectivity, services.Dns, services.Settings,
                        writer, Task.Delay, CancellationToken.None).GetAwaiter().GetResult();
                }
                catch (Exception ex) when (AppController.IsRecoverable(ex))
                {
                    writer.WriteLine("HATA: " + ErrorText.ForException(ex));
                    Logger.Error("selftest", ex);
                    code = 1;
                }
                File.WriteAllText(path, services.SanitizeReport(writer.ToString()), Encoding.UTF8);
                return code;
            }
        }
    }
}
