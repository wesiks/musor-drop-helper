using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace MusorDropHelper;

internal sealed class DropFeedPanel : Panel
{
    public const int CardWidth = 138;
    public const int CardHeight = 176;
    public const int ThumbHeight = 68;
    public const int PaddingX = 10;
    public const int MaxCards = 14;

    private readonly List<DropItem> _items = new();
    private readonly ConcurrentDictionary<string, Image> _imageCache;
    private int _visibleSlots;

    public DropFeedPanel(ConcurrentDictionary<string, Image> imageCache)
    {
        _imageCache = imageCache;
        DoubleBuffered = true;
        BackColor = Color.Transparent;
        Height = 200;
        Resize += (sender, e) => Invalidate();
    }

    public int VisibleSlots => _visibleSlots;

    public void SetItems(IEnumerable<DropItem> items)
    {
        _items.Clear();
        _items.AddRange(items.Take(MaxCards));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Theme.Surface);

        _visibleSlots = Math.Max(4, Math.Min(MaxCards, (Width - 10) / 148));

        for (int i = 0; i < _visibleSlots && i < _items.Count; i++)
        {
            DropItem drop = _items[i];
            var tier = Theme.GetTier(drop.PriceUsd);

            int x = 10 + i * 148;
            int y = 8;
            Rectangle cardRect = new Rectangle(x, y, CardWidth, CardHeight);

            using (SolidBrush fillBrush = new SolidBrush(tier.fill))
            {
                Theme.FillRoundedRectangle(g, fillBrush, cardRect, 8);
            }
            using (Pen outlinePen = new Pen(tier.outline, 1.5f))
            {
                Theme.DrawRoundedRectangle(g, outlinePen, cardRect, 8);
            }
            using (SolidBrush accentStripBrush = new SolidBrush(tier.price))
            {
                g.FillRectangle(accentStripBrush, x, y + 10, 3, 156);
            }

            if (!string.IsNullOrEmpty(drop.ImageUrl) && _imageCache.TryGetValue(drop.ImageUrl, out var thumb))
            {
                int imgX = x + 35;
                int imgY = y + 16;
                g.DrawImage(thumb, imgX, imgY, 68, 68);
            }

            string displayName = drop.Name.Length <= 34 ? drop.Name : (drop.Name.Substring(0, 32) + "…");
            using (Font titleFont = Theme.GetFont(8f))
            using (SolidBrush titleBrush = new SolidBrush(Theme.TextPrimary))
            {
                RectangleF textRect = new RectangleF(x + 10, y + 100, 120f, 38f);
                g.DrawString(displayName, titleFont, titleBrush, textRect);
            }

            using (Font priceFont = Theme.GetFont(12f, FontStyle.Bold))
            using (SolidBrush priceBrush = new SolidBrush(tier.price))
            {
                string priceText = $"${drop.PriceUsd:0.00}";
                g.DrawString(priceText, priceFont, priceBrush, (float)x + (138f - g.MeasureString(priceText, priceFont).Width) / 2f, y + 142);
            }

            string badge = drop.IsStatTrak ? "ST" : (drop.IsExpensive ? "EXP" : "");
            if (badge.Length > 0)
            {
                using Font badgeFont = Theme.GetFont(7f, FontStyle.Bold);
                using SolidBrush badgeBrush = new SolidBrush(Theme.Accent);
                g.DrawString(badge, badgeFont, badgeBrush, x + 138 - 30, y + 10);
            }
        }
    }
}
