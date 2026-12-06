using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace BladeFlow.App;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ReportStartupOrUiCrash("UI Thread", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            ReportStartupOrUiCrash("AppDomain", e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "Unknown error"));

        try
        {
            ApplicationConfiguration.Initialize();
            string? devUrl = args.FirstOrDefault(a => a.StartsWith("--dev-url=", StringComparison.OrdinalIgnoreCase))
                                 ?.Split('=', 2)[1];
            Application.Run(new MainForm(devUrl));
        }
        catch (Exception ex)
        {
            ReportStartupOrUiCrash("Main", ex);
        }
    }

    private static void ReportStartupOrUiCrash(string source, Exception ex)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BladeFlowCNC");
            Directory.CreateDirectory(dir);
            string logPath = Path.Combine(dir, "startup_error.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:O}] [{source}] {ex}\n\n");
        }
        catch
        {
            // Ignore logging failures when reporting a crash.
        }

        try
        {
            MessageBox.Show(
                $"O BladeFlow CNC encontrou um erro inesperado ({source}):\n\n{ex.Message}",
                "BladeFlow CNC",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        catch
        {
            // Ignore UI errors during fatal crash reporting.
        }
    }
}
