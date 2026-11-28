using System;
using System.Drawing;
using System.Windows.Forms;

namespace QQVoiceBridge;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0)
        {
            string a = args[0].ToLowerInvariant();
            if (a == "--probe" || a == "-p" || a == "/probe") return Probe.Run();
            if (a.StartsWith("--policy") || a == "--enable-mix" || a == "--disable-mix" || a == "--stats" ||
                a == "--bridgetest" || a == "--recordtest" || a == "--tone" || a == "--set-mic") return Diag.Run(args);
        }

        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        try
        {
            using var g = Graphics.FromHwnd(IntPtr.Zero);
            Theme.Scale = g.DpiX / 96f;
        }
        catch { Theme.Scale = 1f; }

        Application.Run(new MainForm());
        return 0;
    }
}
