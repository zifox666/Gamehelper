namespace Launcher
{
    using System;
    using System.Windows.Forms;

    public static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            ApplicationConfiguration.Initialize();

            LauncherLog.Write($"Start (PID {Environment.ProcessId})");

            if (!GameHelperFinder.TryFindGameHelperExe(out var installDir, out var appExePath))
            {
                LauncherDialogs.ShowError(
                    LauncherLocalization.L(
                        $"GameHelper.App.exe was not found in:{Environment.NewLine}{installDir}",
                        $"GameHelper.App.exe wurde nicht gefunden in:{Environment.NewLine}{installDir}",
                        $"未在以下位置找到 GameHelper.App.exe：{Environment.NewLine}{installDir}"));
                return;
            }

            LauncherLog.Write($"InstallDir={installDir}");
            // Manual updates only. Leave older plugin directories and their settings intact.
            if (GameStarter.TryStart(installDir, appExePath))
            {
                Application.Exit();
            }
        }
    }
}
