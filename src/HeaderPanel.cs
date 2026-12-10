using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace MusorDropHelper;

internal sealed class HeaderPanel : Panel
{
    public HeaderPanel()
    {
        DoubleBuffered = true;
        Height = 64;
        Dock = DockStyle.Top;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        using (LinearGradientBrush brush = new LinearGradientBrush(ClientRectangle, Color.FromArgb(12, 18, 14), Color.FromArgb(8, 10, 9), LinearGradientMode.Vertical))
        {
            g.FillRectangle(brush, ClientRectangle);
        }

        using (SolidBrush accentBrush = new SolidBrush(Theme.Accent))
        {
            g.FillRectangle(accentBrush, 0, Height - 3, Width, 3);
        }

        using Font font = Theme.GetFont(26f, FontStyle.Bold);
        using Font font2 = Theme.GetFont(26f, FontStyle.Bold);
        using Font font3 = Theme.GetFont(9f, FontStyle.Bold);
        using SolidBrush brushAccent = new SolidBrush(Theme.Accent);
        using SolidBrush brushWhite = new SolidBrush(Theme.TextPrimary);
        using SolidBrush brushBlack = new SolidBrush(Color.FromArgb(10, 12, 8));

        g.DrawString("MUSOR", font, brushAccent, 20f, 12f);
        float width = g.MeasureString("MUSOR", font).Width;

        string text = " DROP HELPER";
        float num = 20f + width - 6f;
        g.DrawString(text, font2, brushWhite, num, 12f);
        float width2 = g.MeasureString(text, font2).Width;

        int x = (int)(num + width2) + 14;
        Rectangle rectangle = new Rectangle(x, 18, 42, 22);
        using (SolidBrush badgeBrush = new SolidBrush(Theme.Accent))
        {
            Theme.FillRoundedRectangle(g, badgeBrush, rectangle, 4);
        }
        g.DrawString("v2", font3, brushBlack, rectangle.X + 10, rectangle.Y + 3);
    }
}
