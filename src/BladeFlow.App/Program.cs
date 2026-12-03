using System;
using System.Linq;
using System.Windows.Forms;

namespace BladeFlow.App;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        string? devUrl = args.FirstOrDefault(a => a.StartsWith("--dev-url=", StringComparison.OrdinalIgnoreCase))
                             ?.Split('=', 2)[1];
        Application.Run(new MainForm(devUrl));
    }
}
