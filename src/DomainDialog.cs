namespace MusorDropHelper;

internal sealed class DomainDialog : Form
{
    private readonly TextBox _domainBox;
    private readonly TextBox _pagePathBox;
    private readonly TextBox _wsPathBox;
    private readonly TextBox _wsUrlBox;
    private readonly Label _errorLabel;

    public AppConfig? ResultConfig { get; private set; }

    public DomainDialog(AppConfig current)
    {
        Text = "Настройка домена — Musor Drop Helper";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Background;
        ForeColor = Theme.TextPrimary;
        ClientSize = new Size(460, 320);
        Font = Theme.GetFont(9f);

        var title = new Label
        {
            Text = "ДОМЕН И ПОДКЛЮЧЕНИЕ",
            ForeColor = Theme.Accent,
            Font = Theme.GetFont(13f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(22, 18),
            BackColor = Theme.Background
        };

        var domainLabel = MakeLabel("Домен (например, musor.bar или https://musor.bar/):", 22, 54);
        _domainBox = MakeTextBox(current.NormalizedDomain, 22, 76, 416);

        var pathLabel = MakeLabel("Путь страницы:", 22, 114);
        _pagePathBox = MakeTextBox(current.NormalizedPagePath, 22, 136, 198);

        var wsPathLabel = MakeLabel("Путь WebSocket:", 240, 114);
        _wsPathBox = MakeTextBox(current.NormalizedWsPath, 240, 136, 198);

        var wsUrlLabel = MakeLabel("Свой WS URL (необязательно — иначе берётся с открытого домена):", 22, 174);
        _wsUrlBox = MakeTextBox(current.WsUrl, 22, 196, 416);

        _errorLabel = new Label
        {
            ForeColor = Color.FromArgb(255, 122, 106),
            BackColor = Theme.Background,
            Font = Theme.GetFont(8.5f),
            AutoSize = false,
            Size = new Size(416, 26),
            Location = new Point(22, 230)
        };

        var saveBtn = new Button
        {
            Text = "Сохранить и подключить",
            BackColor = Theme.Accent,
            ForeColor = Color.FromArgb(14, 18, 8),
            FlatStyle = FlatStyle.Flat,
            Size = new Size(190, 34),
            Location = new Point(22, 264),
            Font = Theme.GetFont(9f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        saveBtn.FlatAppearance.BorderSize = 0;
        saveBtn.Click += (_, _) => OnSave();

        var cancelBtn = new Button
        {
            Text = "Отмена",
            BackColor = Theme.SurfaceLight,
            ForeColor = Theme.TextPrimary,
            FlatStyle = FlatStyle.Flat,
            Size = new Size(96, 34),
            Location = new Point(222, 264),
            DialogResult = DialogResult.Cancel,
            Font = Theme.GetFont(9f),
            Cursor = Cursors.Hand
        };
        cancelBtn.FlatAppearance.BorderSize = 0;

        var resetBtn = new Button
        {
            Text = "Сброс",
            BackColor = Theme.SurfaceLight,
            ForeColor = Theme.TextSecondary,
            FlatStyle = FlatStyle.Flat,
            Size = new Size(96, 34),
            Location = new Point(342, 264),
            Font = Theme.GetFont(9f),
            Cursor = Cursors.Hand
        };
        resetBtn.FlatAppearance.BorderSize = 0;
        resetBtn.Click += (_, _) =>
        {
            _domainBox.Text = AppConfig.DefaultDomain;
            _pagePathBox.Text = AppConfig.DefaultPagePath;
            _wsPathBox.Text = AppConfig.DefaultWsPath;
            _wsUrlBox.Text = "";
            _errorLabel.Text = "";
        };

        Controls.AddRange([
            title, domainLabel, _domainBox,
            pathLabel, _pagePathBox,
            wsPathLabel, _wsPathBox,
            wsUrlLabel, _wsUrlBox,
            _errorLabel, saveBtn, cancelBtn, resetBtn
        ]);

        AcceptButton = saveBtn;
        CancelButton = cancelBtn;
    }

    private void OnSave()
    {
        if (!AppConfig.TryParseDomainInput(_domainBox.Text, out var domain, out var extractedPath))
        {
            _errorLabel.Text = "Укажите корректный домен, например: musor.bar";
            return;
        }

        var pagePath = string.IsNullOrWhiteSpace(_pagePathBox.Text)
            ? (extractedPath ?? AppConfig.DefaultPagePath)
            : _pagePathBox.Text.Trim();

        var wsPath = string.IsNullOrWhiteSpace(_wsPathBox.Text)
            ? AppConfig.DefaultWsPath
            : _wsPathBox.Text.Trim();

        var wsUrl = _wsUrlBox.Text.Trim();
        if (!string.IsNullOrEmpty(wsUrl) &&
            (!Uri.TryCreate(wsUrl, UriKind.Absolute, out var wsUri) || (wsUri.Scheme != "wss" && wsUri.Scheme != "ws")))
        {
            _errorLabel.Text = "Свой WS URL должен начинаться с wss:// или ws://";
            return;
        }

        ResultConfig = new AppConfig
        {
            Domain = domain,
            PagePath = pagePath,
            WsPath = wsPath,
            WsUrl = wsUrl
        };
        ResultConfig.NormalizeInPlace();

        DialogResult = DialogResult.OK;
        Close();
    }

    private static Label MakeLabel(string text, int x, int y) => new()
    {
        Text = text,
        ForeColor = Theme.TextSecondary,
        Font = Theme.GetFont(8.5f),
        AutoSize = true,
        Location = new Point(x, y),
        BackColor = Theme.Background
    };

    private static TextBox MakeTextBox(string text, int x, int y, int width) => new()
    {
        Text = text,
        Font = Theme.GetMonoFont(10f),
        BackColor = Theme.SurfaceLight,
        ForeColor = Theme.TextPrimary,
        BorderStyle = BorderStyle.FixedSingle,
        Location = new Point(x, y),
        Width = width
    };
}
