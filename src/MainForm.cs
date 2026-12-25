using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MusorDropHelper;

internal sealed class MainForm : Form
{
    private const int MaxLogLines = 140;
    private const int ThumbnailSize = 68;
    private const int WM_SETREDRAW = 11;

    [DllImport("user32.dll", EntryPoint = "SendMessage")]
    private static extern nint SendMessage(nint hWnd, int msg, nint wParam, nint lParam);

    private readonly DropStatsTracker _statsTracker;
    private AppConfig _config;
    private MusorDropFeedService? _feedService;
    private readonly ConcurrentQueue<(string kind, object payload)> _messageQueue = new();
    private readonly ConcurrentDictionary<string, Image> _imageCache = new();
    private readonly LinkedList<DropItem> _recentDrops = new();
    private readonly HashSet<string> _pendingImages = new();
    private readonly object _imageLock = new();

    private readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(3.0)
    };

    private readonly DropFeedPanel _feedPanel;
    private readonly Label _lblSlots;
    private readonly RichTextBox _rtbActivity;
    private readonly Label _lblStatus;
    private readonly Button _btnDomain;
    private readonly Panel _pnlStatus;
    private readonly Label _lblScoreNumber;
    private readonly Label _lblScoreLevel;
    private readonly Label _lblScoreDesc;
    private readonly Label _lblStatsSummary;
    private readonly Label _lblStatsDetail;
    private readonly DoubleBufferedPanel _pnlScoreBox;
    private readonly ScoreBarPanel _scoreBar;
    private readonly System.Windows.Forms.Timer _queueDrainTimer;
    private readonly System.Windows.Forms.Timer _statsRefreshTimer;

    public MainForm(DropStatsTracker statsTracker, AppConfig config)
    {
        DoubleBuffered = true;
        _statsTracker = statsTracker;
        _config = config;

        Text = "Musor Drop Helper v2";
        BackColor = Theme.Background;
        ForeColor = Theme.TextPrimary;
        ClientSize = new Size(1240, 780);
        MinimumSize = new Size(980, 660);
        StartPosition = FormStartPosition.CenterScreen;
        Font = Theme.GetFont(9f);

        LoadAppIcon();

        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/128.0.0.0 Safari/537.36");
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "image/*,*/*;q=0.8");

        var header = new HeaderPanel();

        _pnlStatus = new Panel
        {
            Dock = DockStyle.Top,
            Height = 36,
            BackColor = Theme.Background
        };

        _lblStatus = new Label
        {
            ForeColor = Theme.Success,
            AutoSize = true,
            BackColor = Theme.Background,
            Font = Theme.GetFont(9f),
            Location = new Point(22, 8)
        };

        _btnDomain = new Button
        {
            Text = $"Домен: {_config.NormalizedDomain}",
            AutoSize = true,
            Height = 24,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.SurfaceLight,
            ForeColor = Theme.TextPrimary,
            Font = Theme.GetFont(8.5f, FontStyle.Bold),
            Padding = new Padding(8, 0, 8, 0),
            Cursor = Cursors.Hand
        };
        _btnDomain.FlatAppearance.BorderColor = Theme.Border;
        _btnDomain.FlatAppearance.BorderSize = 1;
        _btnDomain.Click += (s, e) => OpenDomainDialog();

        _pnlStatus.Controls.Add(_lblStatus);
        _pnlStatus.Controls.Add(_btnDomain);
        _pnlStatus.Resize += (s, e) => PositionStatusLabels();

        var tiersBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 34,
            BackColor = Theme.Background,
            Padding = new Padding(18, 4, 18, 4),
            WrapContents = false
        };

        foreach (var tier in Theme.Tiers)
        {
            var badge = new Label
            {
                Text = "  " + tier.label + "  ",
                ForeColor = tier.price,
                BackColor = tier.fill,
                Font = Theme.GetFont(8f, FontStyle.Bold),
                AutoSize = true,
                Margin = new Padding(0, 2, 8, 2),
                Padding = new Padding(2)
            };
            badge.Paint += (s, e) =>
            {
                using var pen = new Pen(tier.outline);
                e.Graphics.DrawRectangle(pen, 0, 0, badge.Width - 1, badge.Height - 1);
            };
            tiersBar.Controls.Add(badge);
        }

        var mainContent = new DoubleBufferedPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background,
            Padding = new Padding(18, 8, 18, 14)
        };

        var rightSidebar = new DoubleBufferedPanel
        {
            Dock = DockStyle.Right,
            Width = 320,
            BackColor = Theme.Surface,
            Padding = new Padding(0)
        };
        rightSidebar.Paint += (s, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(rightSidebar.BackColor))
            {
                e.Graphics.FillRectangle(brush, rightSidebar.ClientRectangle);
            }
            using var pen = new Pen(Theme.Border, 1f);
            Theme.DrawRoundedRectangle(e.Graphics, pen, new Rectangle(0, 0, rightSidebar.Width - 1, rightSidebar.Height - 1), 10);
        };

        var coldColors = Theme.ActivityLevels["COLD"];
        _pnlScoreBox = new DoubleBufferedPanel
        {
            Location = new Point(14, 14),
            Size = new Size(292, 220),
            BackColor = coldColors.bg,
            Padding = new Padding(14)
        };
        _pnlScoreBox.Paint += (s, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Theme.AccentDark, 1.5f);
            Theme.DrawRoundedRectangle(e.Graphics, pen, new Rectangle(1, 1, _pnlScoreBox.Width - 3, _pnlScoreBox.Height - 3), 10);
        };

        var lblScoreTitle = new Label
        {
            Text = "SCORE",
            ForeColor = Theme.TextMuted,
            Font = Theme.GetFont(9f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(16, 16),
            BackColor = coldColors.bg
        };

        _lblScoreNumber = new Label
        {
            Text = "—",
            ForeColor = coldColors.fg,
            Font = Theme.GetFont(48f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(14, 36),
            BackColor = coldColors.bg
        };

        _lblScoreLevel = new Label
        {
            Text = "COLD",
            ForeColor = coldColors.fg,
            Font = Theme.GetFont(18f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(16, 108),
            BackColor = coldColors.bg
        };

        _scoreBar = new ScoreBarPanel
        {
            Location = new Point(16, 148),
            Size = new Size(260, 12),
            BackColor = coldColors.bg
        };

        _lblScoreDesc = new Label
        {
            Text = $"Ждём ленту {_config.NormalizedDomain}…",
            ForeColor = Theme.TextSecondary,
            Font = Theme.GetFont(10f),
            AutoSize = false,
            Size = new Size(260, 44),
            Location = new Point(16, 166),
            BackColor = coldColors.bg
        };

        _pnlScoreBox.Controls.AddRange([lblScoreTitle, _lblScoreNumber, _lblScoreLevel, _scoreBar, _lblScoreDesc]);

        _lblStatsSummary = new Label
        {
            ForeColor = Theme.TextSecondary,
            Font = Theme.GetFont(9f),
            AutoSize = false,
            Size = new Size(280, 78),
            Location = new Point(16, 246),
            BackColor = Theme.Surface
        };

        _lblStatsDetail = new Label
        {
            ForeColor = Theme.TextMuted,
            Font = Theme.GetMonoFont(8.5f),
            AutoSize = false,
            Size = new Size(280, 90),
            Location = new Point(16, 330),
            BackColor = Theme.Surface
        };

        rightSidebar.Controls.AddRange([_pnlScoreBox, _lblStatsSummary, _lblStatsDetail]);

        var leftArea = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background,
            Padding = new Padding(0, 0, 14, 0)
        };

        var feedContainer = new DoubleBufferedPanel
        {
            Dock = DockStyle.Top,
            Height = 232,
            BackColor = Theme.Surface
        };
        feedContainer.Paint += (s, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(feedContainer.BackColor))
            {
                e.Graphics.FillRectangle(brush, feedContainer.ClientRectangle);
            }
            using var pen = new Pen(Theme.Border);
            Theme.DrawRoundedRectangle(e.Graphics, pen, new Rectangle(0, 0, feedContainer.Width - 1, feedContainer.Height - 1), 10);
        };

        var feedHeader = new Panel
        {
            Dock = DockStyle.Top,
            Height = 32,
            BackColor = Theme.Surface,
            Padding = new Padding(14, 8, 14, 0)
        };

        var lblLive = new Label
        {
            Text = "● LIVE",
            ForeColor = Theme.Success,
            Font = Theme.GetFont(9f, FontStyle.Bold),
            AutoSize = true,
            Dock = DockStyle.Left,
            BackColor = Theme.Surface
        };

        _lblSlots = new Label
        {
            Text = "",
            ForeColor = Theme.TextMuted,
            Font = Theme.GetFont(8f),
            AutoSize = true,
            Dock = DockStyle.Right,
            BackColor = Theme.Surface
        };

        feedHeader.Controls.Add(_lblSlots);
        feedHeader.Controls.Add(lblLive);

        _feedPanel = new DropFeedPanel(_imageCache)
        {
            Dock = DockStyle.Fill
        };

        feedContainer.Controls.Add(_feedPanel);
        feedContainer.Controls.Add(feedHeader);

        var lblActivityHeader = new Label
        {
            Text = "ACTIVITY",
            ForeColor = Theme.TextMuted,
            Font = Theme.GetFont(9f, FontStyle.Bold),
            Dock = DockStyle.Top,
            Height = 24,
            BackColor = Theme.Background,
            Padding = new Padding(2, 6, 0, 0)
        };

        var logContainer = new DoubleBufferedPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            Padding = new Padding(2)
        };
        logContainer.Paint += (s, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(logContainer.BackColor))
            {
                e.Graphics.FillRectangle(brush, logContainer.ClientRectangle);
            }
            using var pen = new Pen(Theme.Border);
            Theme.DrawRoundedRectangle(e.Graphics, pen, new Rectangle(0, 0, logContainer.Width - 1, logContainer.Height - 1), 10);
        };

        _rtbActivity = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Surface,
            ForeColor = Theme.TextSecondary,
            Font = Theme.GetMonoFont(9f),
            DetectUrls = false,
            HideSelection = true,
            MaxLength = 0,
            ScrollBars = RichTextBoxScrollBars.Vertical
        };

        logContainer.Controls.Add(_rtbActivity);
        leftArea.Controls.Add(logContainer);
        leftArea.Controls.Add(lblActivityHeader);
        leftArea.Controls.Add(feedContainer);

        mainContent.Controls.Add(leftArea);
        mainContent.Controls.Add(rightSidebar);

        Controls.Add(mainContent);
        Controls.Add(tiersBar);
        Controls.Add(_pnlStatus);
        Controls.Add(header);

        _queueDrainTimer = new System.Windows.Forms.Timer { Interval = 35 };
        _queueDrainTimer.Tick += (s, e) => ProcessMessageQueue();
        _queueDrainTimer.Start();

        _statsRefreshTimer = new System.Windows.Forms.Timer { Interval = 30000 };
        _statsRefreshTimer.Tick += (s, e) => PositionStatusLabels();
        _statsRefreshTimer.Start();

        FormClosed += (s, e) =>
        {
            _queueDrainTimer.Stop();
            _statsRefreshTimer.Stop();
            _httpClient.Dispose();
        };

        Shown += (s, e) => BeginInvoke(PositionStatusLabels);
    }

    private void LoadAppIcon()
    {
        try
        {
            Icon? icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (icon != null)
            {
                Icon = icon;
                return;
            }
        }
        catch { }

        try
        {
            string icoPath = Path.Combine(AppContext.BaseDirectory, "favicon.ico");
            if (File.Exists(icoPath))
            {
                Icon = new Icon(icoPath);
            }
        }
        catch { }
    }

    public void BindFeedService(MusorDropFeedService feedService)
    {
        _feedService = feedService;
    }

    private void OpenDomainDialog()
    {
        using var dialog = new DomainDialog(_config);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.ResultConfig == null)
            return;

        _config = dialog.ResultConfig;
        string savedPath = _config.Save();
        _btnDomain.Text = $"Домен: {_config.NormalizedDomain}";
        if (_statsTracker.TotalDropsCount == 0)
            _lblScoreDesc.Text = $"Ждём ленту {_config.NormalizedDomain}…";

        PositionStatusLabels();
        Log($"Конфиг сохранён: {savedPath}");
        _feedService?.ApplyConfig(_config);
    }

    private void PositionStatusLabels()
    {
        if (_lblStatus != null && _btnDomain != null)
        {
            _lblStatus.Location = new Point(22, 8);
            int btnX = _pnlStatus.ClientSize.Width - _btnDomain.Width - 22;
            if (btnX < _lblStatus.Right + 16)
                btnX = _lblStatus.Right + 16;
            _btnDomain.Location = new Point(btnX, 6);
        }
    }

    public void OnDrop(DropItem drop)
    {
        _messageQueue.Enqueue(("drop", drop));
    }

    public void SetStatus(string status)
    {
        _messageQueue.Enqueue(("status", status));
    }

    public void Log(string message)
    {
        _messageQueue.Enqueue(("log", message));
    }

    private void ProcessMessageQueue()
    {
        List<DropItem> newDrops = [];
        while (_messageQueue.TryDequeue(out var item))
        {
            if (item.kind == "drop" && item.payload is DropItem drop)
            {
                newDrops.Add(drop);
            }
            else if (item.kind == "status" && item.payload is string statusText)
            {
                _lblStatus.Text = statusText.Length > 100 ? statusText.Substring(0, 100) : statusText;
                PositionStatusLabels();
            }
            else if (item.kind == "log" && item.payload is string logMsg)
            {
                AppendLogLine(logMsg);
            }
        }

        if (newDrops.Count == 0)
            return;

        var rating = _statsTracker.AddDrops(newDrops);

        foreach (var drop in newDrops)
        {
            _recentDrops.AddFirst(drop);
            FetchItemImageAsync(drop.ImageUrl);
        }

        while (_recentDrops.Count > DropFeedPanel.MaxCards)
        {
            _recentDrops.RemoveLast();
        }

        _feedPanel.SetItems(_recentDrops);

        if (rating != null)
        {
            UpdateScoreDisplay(rating);
            foreach (var drop in newDrops)
            {
                AppendDropLogLine(drop, rating);
            }
        }

        _lblSlots.Text = $"slots {_feedPanel.VisibleSlots}  ·  +{newDrops.Count}  ·  icons live";
    }

    private void FetchItemImageAsync(string imageUrl)
    {
        if (string.IsNullOrEmpty(imageUrl) || _imageCache.ContainsKey(imageUrl))
            return;

        lock (_imageLock)
        {
            if (!_pendingImages.Add(imageUrl))
                return;
        }

        Task.Run(async () =>
        {
            try
            {
                string cleanUri = NormalizeImageUrl(imageUrl);
                byte[] data = await _httpClient.GetByteArrayAsync(cleanUri);
                using var stream = new MemoryStream(data);
                using var original = Image.FromStream(stream);
                var resized = ResizeImage(original, ThumbnailSize);

                if (IsHandleCreated && !IsDisposed)
                {
                    BeginInvoke(() =>
                    {
                        _imageCache[imageUrl] = resized;
                        _feedPanel.Invalidate();
                    });
                }
                else
                {
                    resized.Dispose();
                }
            }
            catch { }
            finally
            {
                lock (_imageLock)
                {
                    _pendingImages.Remove(imageUrl);
                }
            }
        });
    }

    private static Image ResizeImage(Image src, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;

        float scale = Math.Min((float)size / src.Width, (float)size / src.Height);
        int w = (int)(src.Width * scale);
        int h = (int)(src.Height * scale);

        g.DrawImage(src, (size - w) / 2, (size - h) / 2, w, h);
        return bmp;
    }

    private static string NormalizeImageUrl(string url)
    {
        try
        {
            var uri = new Uri(url);
            if (uri.AbsolutePath.Contains("/economy/image/", StringComparison.Ordinal))
            {
                string path = uri.AbsolutePath;
                int slash = path.LastIndexOf('/');
                if (slash > 0)
                {
                    path = path.Substring(0, slash) + "/96fx96f";
                }
                return new UriBuilder(uri) { Path = path, Query = "" }.Uri.ToString();
            }
        }
        catch { }
        return url;
    }

    private void UpdateScoreDisplay(ScoreRating rating)
    {
        var levelColors = Theme.ActivityLevels.GetValueOrDefault(rating.Level, Theme.ActivityLevels["COLD"]);

        Control[] scoreControls = [_pnlScoreBox, _lblScoreNumber, _lblScoreLevel, _lblScoreDesc, _scoreBar];
        foreach (var c in scoreControls)
        {
            c.BackColor = levelColors.bg;
        }

        _lblScoreNumber.ForeColor = levelColors.fg;
        _lblScoreLevel.ForeColor = levelColors.fg;
        _lblScoreDesc.ForeColor = levelColors.fg;

        _lblScoreNumber.Text = $"{rating.Score:0}";
        _lblScoreLevel.Text = rating.Level;
        _lblScoreDesc.Text = rating.Recommendation;
        _lblStatsSummary.Text = rating.Description;
        _scoreBar.SetProgress(rating.Score, levelColors.bar);

        var stats = _statsTracker.GetWindowStats();
        _lblStatsDetail.Text = $"window n={stats["n"]:0}   avg ${stats["avg_price"]:0.00}\n" +
                               $"momentum ×{stats["momentum"]:0.00}   heat {stats["heat_share"] * 100.0:0}%\n" +
                               $"rate ~{_statsTracker.GetDropRatePerMinute():0}/min   total {_statsTracker.TotalDropsCount}";
    }

    private void AppendDropLogLine(DropItem drop, ScoreRating rating)
    {
        var tier = Theme.GetTier(drop.PriceUsd);
        string nameTrunc = drop.Name.Length > 68 ? drop.Name.Substring(0, 68) : drop.Name;
        string line = $"${drop.PriceUsd,7:0.00}  [{rating.Score,3:0}]  {nameTrunc}\n";
        AppendColoredText(line, tier.price);
        TrimLog();
    }

    private void AppendLogLine(string message)
    {
        AppendColoredText(message + "\n", Theme.TextSecondary);
        TrimLog();
    }

    private void SafeLogEdit(Action action)
    {
        if (!_rtbActivity.IsHandleCreated)
        {
            action();
            return;
        }

        SendMessage(_rtbActivity.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        try
        {
            action();
        }
        finally
        {
            SendMessage(_rtbActivity.Handle, WM_SETREDRAW, 1, IntPtr.Zero);
            _rtbActivity.Invalidate();
        }
    }

    private void AppendColoredText(string text, Color color)
    {
        SafeLogEdit(() =>
        {
            _rtbActivity.SelectionStart = _rtbActivity.TextLength;
            _rtbActivity.SelectionLength = 0;
            _rtbActivity.SelectionColor = color;
            _rtbActivity.AppendText(text);
            _rtbActivity.SelectionLength = 0;
            TrimLogLines();
            _rtbActivity.SelectionStart = _rtbActivity.TextLength;
            _rtbActivity.SelectionLength = 0;
        });
        _rtbActivity.ScrollToCaret();
    }

    private void TrimLog()
    {
        SafeLogEdit(TrimLogLines);
    }

    private void TrimLogLines()
    {
        int lines = _rtbActivity.Lines.Length;
        if (lines <= MaxLogLines)
            return;

        int firstChar = _rtbActivity.GetFirstCharIndexFromLine(lines - MaxLogLines);
        if (firstChar > 0)
        {
            bool wasReadOnly = _rtbActivity.ReadOnly;
            _rtbActivity.ReadOnly = false;
            try
            {
                _rtbActivity.Select(0, firstChar);
                _rtbActivity.SelectedText = "";
            }
            finally
            {
                _rtbActivity.ReadOnly = wasReadOnly;
            }
            _rtbActivity.SelectionStart = _rtbActivity.TextLength;
            _rtbActivity.SelectionLength = 0;
        }
    }
}
