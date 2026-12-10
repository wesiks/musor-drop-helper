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

        var statsTracker = new DropStatsTracker();
        var mainForm = new MainForm(statsTracker);
        var feedService = new MusorDropFeedService(mainForm.OnDrop, mainForm.SetStatus, mainForm.Log);

        mainForm.Shown += (sender, e) =>
        {
            feedService.Initialize(mainForm);
        };

        mainForm.Log("MUSOR DROP HELPER v2 · Chromium WS → SCORE.");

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
