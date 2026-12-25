using System;
using System.Windows.Forms;

namespace MusorDropHelper;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var config = AppConfig.Load();
        var statsTracker = new DropStatsTracker();
        var mainForm = new MainForm(statsTracker, config);
        var feedService = new MusorDropFeedService(config, mainForm.OnDrop, mainForm.SetStatus, mainForm.Log);

        mainForm.BindFeedService(feedService);
        mainForm.Shown += (sender, e) =>
        {
            feedService.Initialize(mainForm);
        };

        mainForm.Log($"MUSOR DROP HELPER v2.1 · Chromium WS {config.NormalizedDomain} → SCORE.");

        try
        {
            Application.Run(mainForm);
        }
        finally
        {
            feedService.Dispose();
        }
    }
}
