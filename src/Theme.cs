using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MusorDropHelper;

internal static class Theme
{
    public static readonly Color Background = Color.FromArgb(8, 10, 9);
    public static readonly Color Surface = Color.FromArgb(16, 20, 18);
    public static readonly Color SurfaceLight = Color.FromArgb(22, 28, 24);
    public static readonly Color Border = Color.FromArgb(42, 54, 46);
    public static readonly Color TextPrimary = Color.FromArgb(242, 245, 240);
    public static readonly Color TextSecondary = Color.FromArgb(154, 168, 158);
    public static readonly Color TextMuted = Color.FromArgb(94, 108, 98);
    public static readonly Color Accent = Color.FromArgb(184, 240, 0);
    public static readonly Color AccentDark = Color.FromArgb(122, 160, 0);
    public static readonly Color Success = Color.FromArgb(46, 230, 166);
    public static readonly Color Warning = Color.FromArgb(255, 176, 32);

    public static readonly (double lim, Color fill, Color outline, Color price, string name, string label)[] Tiers =
    [
        (0.5, Color.FromArgb(18, 22, 20), Color.FromArgb(58, 72, 64), Color.FromArgb(138, 152, 144), "trash", "<$0.50"),
        (2.0, Color.FromArgb(16, 26, 20), Color.FromArgb(58, 120, 82), Color.FromArgb(110, 212, 150), "cheap", "$0.5–2"),
        (8.0, Color.FromArgb(20, 24, 16), Color.FromArgb(106, 136, 40), Color.FromArgb(200, 232, 64), "mid", "$2–8"),
        (25.0, Color.FromArgb(26, 22, 12), Color.FromArgb(184, 120, 24), Color.FromArgb(255, 184, 64), "good", "$8–25"),
        (80.0, Color.FromArgb(30, 18, 10), Color.FromArgb(208, 96, 40), Color.FromArgb(255, 140, 72), "fat", "$25–80"),
        (1000000000.0, Color.FromArgb(34, 26, 8), Color.FromArgb(232, 168, 16), Color.FromArgb(255, 212, 58), "god", "$80+")
    ];

    public static readonly Dictionary<string, (Color bg, Color fg, Color bar)> ActivityLevels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["COLD"] = (Color.FromArgb(14, 18, 20), Color.FromArgb(138, 154, 168), Color.FromArgb(74, 90, 104)),
        ["WARM"] = (Color.FromArgb(24, 20, 10), Color.FromArgb(255, 200, 96), Color.FromArgb(224, 152, 32)),
        ["HOT"] = (Color.FromArgb(30, 18, 8), Color.FromArgb(255, 154, 64), Color.FromArgb(240, 112, 24)),
        ["FIRE"] = (Color.FromArgb(20, 28, 8), Color.FromArgb(216, 255, 64), Color.FromArgb(184, 240, 0))
    };

    public static Font GetFont(float size, FontStyle style = FontStyle.Regular)
    {
        string[] fontFamilies = ["Bahnschrift", "Cascadia Code", "Segoe UI Variable Display", "Segoe UI"];
        foreach (string name in fontFamilies)
        {
            try
            {
                return new Font(name, size, style);
            }
            catch
            {
            }
        }
        return new Font(FontFamily.GenericSansSerif, size, style);
    }

    public static Font GetMonoFont(float size, FontStyle style = FontStyle.Regular)
    {
        string[] fontFamilies = ["Cascadia Mono", "Consolas", "Bahnschrift"];
        foreach (string name in fontFamilies)
        {
            try
            {
                return new Font(name, size, style);
            }
            catch
            {
            }
        }
        return new Font(FontFamily.GenericMonospace, size, style);
    }

    public static (Color fill, Color outline, Color price, string name) GetTier(double price)
    {
        foreach (var tier in Tiers)
        {
            if (price < tier.lim)
            {
                return (tier.fill, tier.outline, tier.price, tier.name);
            }
        }
        var last = Tiers[^1];
        return (last.fill, last.outline, last.price, last.name);
    }

    public static void FillRoundedRectangle(Graphics g, Brush brush, Rectangle rect, int radius)
    {
        using GraphicsPath path = CreateRoundedRectanglePath(rect, radius);
        g.FillPath(brush, path);
    }

    public static void DrawRoundedRectangle(Graphics g, Pen pen, Rectangle rect, int radius)
    {
        using GraphicsPath path = CreateRoundedRectanglePath(rect, radius);
        g.DrawPath(pen, path);
    }

    public static GraphicsPath CreateRoundedRectanglePath(Rectangle rect, int radius)
    {
        GraphicsPath path = new GraphicsPath();
        int diameter = radius * 2;
        path.AddArc(rect.X, rect.Y, diameter, diameter, 180f, 90f);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270f, 90f);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0f, 90f);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90f, 90f);
        path.CloseFigure();
        return path;
    }
}
