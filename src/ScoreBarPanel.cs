using System;
using System.Drawing;
using System.Windows.Forms;

namespace MusorDropHelper;

internal sealed class ScoreBarPanel : Panel
{
    private double _progress;
    private Color _barColor = Theme.ActivityLevels["COLD"].bar;

    public ScoreBarPanel()
    {
        Height = 12;
        DoubleBuffered = true;
    }

    public void SetProgress(double progress, Color color)
    {
        _progress = progress;
        _barColor = color;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

        Rectangle bgRect = new Rectangle(0, 2, Width, Height - 4);
        using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(10, 14, 12)))
        {
            Theme.FillRoundedRectangle(g, bgBrush, bgRect, 4);
        }

        int fillWidth = Math.Max(4, (int)((double)Width * Math.Clamp(_progress, 0.0, 100.0) / 100.0));
        Rectangle fillRect = new Rectangle(0, 2, fillWidth, Height - 4);
        using (SolidBrush barBrush = new SolidBrush(_barColor))
        {
            Theme.FillRoundedRectangle(g, barBrush, fillRect, 4);
        }
    }
}
