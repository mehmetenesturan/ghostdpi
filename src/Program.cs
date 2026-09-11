using System;
using System.Linq;
using System.Windows.Forms;

namespace GhostDpi
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var startInTray = args.Contains("--tray");
            Application.Run(new MainForm(startInTray));
        }
    }
}
