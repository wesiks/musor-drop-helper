using System;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MusorDropHelper;

internal sealed class MusorDropFeedService : IDisposable
{
    private const string BrowserUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private readonly Action<DropItem> _onDrop;
    private readonly Action<string> _onStatus;
    private readonly Action<string> _onLog;

    private AppConfig _config;
    private Control? _parentControl;
    private WebView2? _webView;
    private Panel? _challengeBannerPanel;
    private Label? _challengeLabel;

    private bool _isInitialized;
    private bool _isDisposed;
    private bool _isChallengeActive;
    private bool _isWsOpen;
    private int _retryCount;
    private string _activeWsUrl = "";
    private string _lastLoggedRedirect = "";
    private DateTime _lastErrorLogUtc = DateTime.MinValue;

    private System.Windows.Forms.Timer? _watchdogTimer;
    private System.Windows.Forms.Timer? _challengeCheckTimer;

    public MusorDropFeedService(AppConfig config, Action<DropItem> onDrop, Action<string> onStatus, Action<string> onLog)
    {
        _config = config;
        _onDrop = onDrop;
        _onStatus = onStatus;
        _onLog = onLog;
    }

    public void ApplyConfig(AppConfig newConfig)
    {
        _config = newConfig;
        _retryCount = 0;
        _isWsOpen = false;
        _activeWsUrl = "";
        _lastLoggedRedirect = "";

        if (_isDisposed || _webView?.CoreWebView2 == null)
            return;

        _onLog($"Смена домена → {_config.NormalizedDomain} ({_config.PageUrl})");
        _onStatus($"Переключение: {_config.NormalizedDomain}…");

        try
        {
            _webView.CoreWebView2.ExecuteScriptAsync(
                "try{window.__mdhStopping=true;if(window.__mdhTimer){clearTimeout(window.__mdhTimer);window.__mdhTimer=null;}if(window.__mdhWs){window.__mdhWs.close();window.__mdhWs=null;}}catch(e){}");
        }
        catch { }

        NavigateToTarget();
    }

    public void Initialize(Control parent)
    {
        if (_isInitialized)
            return;

        _isInitialized = true;
        _parentControl = parent;

        if (parent.IsHandleCreated)
        {
            parent.BeginInvoke(InitializeWebViewAsync);
        }
        else
        {
            parent.HandleCreated += (s, e) => parent.BeginInvoke(InitializeWebViewAsync);
        }
    }

    public void Stop()
    {
        _isDisposed = true;

        try { _watchdogTimer?.Stop(); } catch { }
        try { _challengeCheckTimer?.Stop(); } catch { }

        try
        {
            if (_parentControl != null && _parentControl.IsHandleCreated && !_parentControl.IsDisposed)
            {
                _parentControl.BeginInvoke(CleanupControls);
            }
            else
            {
                CleanupControls();
            }
        }
        catch
        {
            CleanupControls();
        }
    }

    public void Dispose()
    {
        Stop();
    }

    private async void InitializeWebViewAsync()
    {
        if (_isDisposed || _parentControl == null || _parentControl.IsDisposed)
            return;

        try
        {
            _onStatus("Chromium boot…");
            SetupChallengeBanner();

            _webView = new WebView2
            {
                Visible = false,
                Width = 2,
                Height = 2,
                Left = -4000,
                Top = -4000,
                TabStop = true
            };
            _parentControl.Controls.Add(_webView);

            string userDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MusorDropHelper", "wv2-profile");
            Directory.CreateDirectory(userDataFolder);

            var envOptions = new CoreWebView2EnvironmentOptions("--lang=ru-RU,ru,en-US,en");
            var environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder, envOptions);
            await _webView.EnsureCoreWebView2Async(environment);

            var core = _webView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.UserAgent = BrowserUserAgent;
            core.Settings.IsWebMessageEnabled = true;

            core.AddWebResourceRequestedFilter("*://*/*", CoreWebView2WebResourceContext.All);

            core.WebResourceRequested += (s, e) =>
            {
                try
                {
                    if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri))
                        return;

                    var host = uri.Host.ToLowerInvariant();
                    var cfgHost = _config.NormalizedDomain.Split(':')[0];
                    var currentHost = "";
                    if (_webView?.CoreWebView2 != null && Uri.TryCreate(_webView.CoreWebView2.Source, UriKind.Absolute, out var srcUri))
                        currentHost = srcUri.Host.ToLowerInvariant();

                    bool shouldAttach =
                        host == cfgHost ||
                        host.EndsWith("." + cfgHost, StringComparison.Ordinal) ||
                        (!string.IsNullOrEmpty(currentHost) && (host == currentHost || host.EndsWith("." + currentHost, StringComparison.Ordinal))) ||
                        host.EndsWith(".ddos-guard.net", StringComparison.Ordinal) ||
                        host == "ddos-guard.net";

                    if (!shouldAttach)
                        return;

                    var req = e.Request;
                    req.Headers.SetHeader("Accept-Language", "ru-RU,ru;q=0.9,en-US;q=0.8,en;q=0.7");
                    req.Headers.SetHeader("sec-ch-ua", "\"Google Chrome\";v=\"131\", \"Chromium\";v=\"131\", \"Not_A Brand\";v=\"24\"");
                    req.Headers.SetHeader("sec-ch-ua-mobile", "?0");
                    req.Headers.SetHeader("sec-ch-ua-platform", "\"Windows\"");
                }
                catch { }
            };

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationCompleted += OnNavigationCompleted;
            core.DocumentTitleChanged += (s, e) => _ = CheckChallengeAsync();
            core.ProcessFailed += (s, e) =>
            {
                _onLog($"Chromium process failed: {e.ProcessFailedKind}");
                _onStatus("Chromium crash — restart…");
                if (!_isChallengeActive)
                    ScheduleRetry(2500);
            };

            _watchdogTimer = new System.Windows.Forms.Timer { Interval = 40000 };
            _watchdogTimer.Tick += (s, e) =>
            {
                if (!_isDisposed && !_isChallengeActive)
                    _ = WatchdogCheckAsync();
            };
            _watchdogTimer.Start();

            _challengeCheckTimer = new System.Windows.Forms.Timer { Interval = 900 };
            _challengeCheckTimer.Tick += (s, e) =>
            {
                if (!_isDisposed)
                    _ = CheckChallengeAsync();
            };
            _challengeCheckTimer.Start();

            ShowChallengeScreen("Проверка браузера… Если вылезет капча — пройди её здесь.");
            NavigateToTarget();
        }
        catch (Exception ex)
        {
            _onStatus("Нет WebView2 Runtime");
            _onLog("Chromium init fail: " + ex.Message);
            _onLog("Установите Microsoft Edge WebView2 Runtime.");
        }
    }

    private void SetupChallengeBanner()
    {
        if (_parentControl != null && _challengeBannerPanel == null)
        {
            _challengeBannerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 44,
                BackColor = Color.FromArgb(26, 18, 40),
                Visible = false
            };

            _challengeLabel = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(240, 230, 255),
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(14, 0, 14, 0),
                Text = "DDoS-Guard: пройди проверку / капчу в окне ниже. После этого лента подключится сама."
            };

            var hintLabel = new Label
            {
                Dock = DockStyle.Right,
                AutoSize = false,
                Width = 220,
                ForeColor = Color.FromArgb(163, 152, 188),
                Font = new Font("Segoe UI", 8.5f),
                TextAlign = ContentAlignment.MiddleRight,
                Padding = new Padding(8, 0, 14, 0),
                Text = "после капчи окно свернётся"
            };

            _challengeBannerPanel.Controls.Add(_challengeLabel);
            _challengeBannerPanel.Controls.Add(hintLabel);
            _parentControl.Controls.Add(_challengeBannerPanel);
        }
    }

    private void ShowChallengeScreen(string bannerText)
    {
        if (_parentControl != null && _webView != null)
        {
            if (_challengeLabel != null)
                _challengeLabel.Text = bannerText;

            if (!_isChallengeActive)
            {
                _isChallengeActive = true;
                _onLog("Капча/защита: WebView на весь экран — пройди проверку.");
            }

            _onStatus("Капча — пройди проверку в окне");

            if (_challengeBannerPanel != null)
            {
                _challengeBannerPanel.Visible = true;
                _challengeBannerPanel.BringToFront();
            }

            _webView.Dock = DockStyle.Fill;
            _webView.Visible = true;
            _webView.BringToFront();

            _challengeBannerPanel?.BringToFront();
        }
    }

    private void HideChallengeScreen()
    {
        if (_webView != null)
        {
            if (_isChallengeActive)
            {
                _isChallengeActive = false;
                _onLog("Защита пройдена — WebView свёрнут, слушаем ленту.");
            }

            if (_challengeBannerPanel != null)
                _challengeBannerPanel.Visible = false;

            _webView.Dock = DockStyle.None;
            _webView.Visible = false;
            _webView.Width = 2;
            _webView.Height = 2;
            _webView.Left = -4000;
            _webView.Top = -4000;
            _webView.SendToBack();
        }
    }

    private void NavigateToTarget()
    {
        if (_webView?.CoreWebView2 == null || _isDisposed)
            return;

        _retryCount++;
        _isWsOpen = false;

        if (!_isChallengeActive)
            ShowChallengeScreen($"Загрузка {_config.NormalizedDomain}…");

        if (_retryCount > 1)
            _onStatus($"Отпечаток: retry #{_retryCount}…");
        else
            _onStatus($"Отпечаток: {_config.NormalizedDomain}…");

        try
        {
            _webView.CoreWebView2.Navigate(_config.PageUrl);
        }
        catch (Exception ex)
        {
            _onLog("Navigate error: " + ex.Message);
            ScheduleRetry(3000);
        }
    }

    private async void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_isDisposed || _webView?.CoreWebView2 == null)
            return;

        if (!e.IsSuccess)
        {
            _onLog($"Nav fail status={e.HttpStatusCode} ({e.WebErrorStatus}) — {_config.PageUrl}");
            ShowChallengeScreen($"Ошибка загрузки ({e.HttpStatusCode}). Проверь домен или нажми «Домен» вверху.");
            ScheduleRetry(4000);
            return;
        }

        LogIfRedirected();

        await Task.Delay(900);
        if (_isDisposed || _webView?.CoreWebView2 == null)
            return;

        if (await IsChallengePageAsync())
        {
            ShowChallengeScreen("DDoS-Guard / капча — пройди проверку в этом окне. Лента подключится сама.");
            return;
        }

        try
        {
            await _webView.CoreWebView2.ExecuteScriptAsync(GetInjectionScript());
            _onStatus("Chromium WS…");
        }
        catch (Exception ex)
        {
            _onLog("Inject error: " + ex.Message);
            ScheduleRetry(4000);
        }
    }

    private void LogIfRedirected()
    {
        if (_webView?.CoreWebView2 == null)
            return;

        if (!Uri.TryCreate(_webView.CoreWebView2.Source, UriKind.Absolute, out var srcUri))
            return;

        var srcHost = srcUri.Host.ToLowerInvariant();
        var cfgHost = _config.NormalizedDomain.Split(':')[0];
        if (!string.IsNullOrEmpty(srcHost) && srcHost != cfgHost && _lastLoggedRedirect != srcHost)
        {
            _lastLoggedRedirect = srcHost;
            _onLog($"Редирект: {cfgHost} → {srcHost} (WS подключится к {srcHost})");
        }
    }

    private async Task CheckChallengeAsync()
    {
        if (_isDisposed || _webView?.CoreWebView2 == null)
            return;

        try
        {
            bool isChallenge = await IsChallengePageAsync();
            if (isChallenge)
            {
                if (!_isChallengeActive)
                    ShowChallengeScreen("DDoS-Guard / капча — пройди проверку.");
            }
            else
            {
                if (_isChallengeActive)
                {
                    HideChallengeScreen();
                    await _webView.CoreWebView2.ExecuteScriptAsync(GetInjectionScript());
                }
            }
        }
        catch { }
    }

    private async Task<bool> IsChallengePageAsync()
    {
        if (_webView?.CoreWebView2 == null)
            return false;

        try
        {
            string js = @"(function() {
                const t = (document.title || '').toLowerCase();
                const b = (document.body && (document.body.innerText || '')) || '';
                const low = b.toLowerCase();
                return t.includes('ddos') || t.includes('guard')
                    || low.includes('checking your browser') || low.includes('ddos-guard')
                    || low.includes('could not verify') || low.includes('manual check')
                    || low.includes('looks too much like a bot') || low.includes('complete the manual')
                    || !!document.querySelector('#ddg-iframe, iframe[src*=""ddos""], .ddos-guard, .cf-challenge, #challenge-form');
            })()";

            string resultJson = await _webView.CoreWebView2.ExecuteScriptAsync(js);
            return JsonSerializer.Deserialize<bool>(resultJson);
        }
        catch
        {
            return false;
        }
    }

    private async Task<string> GetWsStateAsync()
    {
        if (_webView?.CoreWebView2 == null)
            return "dead";

        try
        {
            string res = await _webView.CoreWebView2.ExecuteScriptAsync("(function(){try{return window.__mdhState||'dead';}catch(e){return 'dead';}})()");
            return JsonSerializer.Deserialize<string>(res) ?? "dead";
        }
        catch
        {
            return "dead";
        }
    }

    private async Task WatchdogCheckAsync()
    {
        if (_isDisposed || _isChallengeActive || _webView?.CoreWebView2 == null)
            return;

        try
        {
            if (await IsChallengePageAsync())
            {
                ShowChallengeScreen("Снова капча — пройди проверку в окне.");
                return;
            }

            string state = await GetWsStateAsync();
            if (!_isWsOpen || state is not ("open" or "connecting"))
            {
                _onLog("WS watchdog: reconnecting...");
                await _webView.CoreWebView2.ExecuteScriptAsync(GetInjectionScript());
            }
        }
        catch
        {
            ScheduleRetry(2500);
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string text;
        try
        {
            text = e.TryGetWebMessageAsString();
        }
        catch
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
            return;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            string? msgType = root.TryGetProperty("t", out var tProp) ? tProp.GetString() : null;

            switch (msgType)
            {
                case "open":
                    _isWsOpen = true;
                    _retryCount = 0;
                    _activeWsUrl = root.TryGetProperty("url", out var urlProp) ? (urlProp.GetString() ?? "") : _config.DefaultWebSocketUrl;
                    HideChallengeScreen();
                    _onStatus("WS live (Chromium)");
                    _onLog($"Подключено к {_activeWsUrl} [Chromium]");
                    break;

                case "close":
                    _isWsOpen = false;
                    _onStatus("WS closed — reconnect…");
                    if (root.TryGetProperty("code", out var codeProp) && (DateTime.UtcNow - _lastErrorLogUtc).TotalSeconds >= 5)
                    {
                        var code = codeProp.GetInt32();
                        var reason = root.TryGetProperty("reason", out var reasonProp) ? (reasonProp.GetString() ?? "") : "";
                        var wsUrl = root.TryGetProperty("url", out var cuProp) ? (cuProp.GetString() ?? "") : "";
                        if (code is not (1000 or 1005))
                        {
                            _lastErrorLogUtc = DateTime.UtcNow;
                            _onLog($"WS close code={code}{(string.IsNullOrEmpty(reason) ? "" : " reason=" + reason)} ({wsUrl})");
                        }
                    }
                    break;

                case "error":
                    _onStatus("WS error — wait…");
                    if ((DateTime.UtcNow - _lastErrorLogUtc).TotalSeconds >= 5)
                    {
                        _lastErrorLogUtc = DateTime.UtcNow;
                        var wsUrl = root.TryGetProperty("url", out var euProp) ? (euProp.GetString() ?? "") : "";
                        _onLog($"WS error ({wsUrl}) — проверь домен или нажми «Домен» вверху.");
                    }
                    break;

                case "challenge":
                    ShowChallengeScreen("DDoS-Guard / капча — пройди проверку в этом окне.");
                    break;

                case "log":
                    if (root.TryGetProperty("m", out var mProp) && mProp.GetString() is { Length: > 0 } msg)
                    {
                        _onLog(msg);
                    }
                    break;

                case "msg":
                    if (root.TryGetProperty("d", out var dProp) && dProp.GetString() is { Length: > 0 } data)
                    {
                        HandleFeedData(data);
                    }
                    break;
            }
        }
        catch { }
    }

    private void HandleFeedData(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
            return;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.TryGetProperty("event", out var evt) && evt.GetString() == "new_live_skin"
                && root.TryGetProperty("skin", out var skinObj) && skinObj.ValueKind == JsonValueKind.Object)
            {
                var drop = DropItem.FromJson(skinObj);
                _onDrop(drop);
            }
        }
        catch { }
    }

    private void ScheduleRetry(int delayMs)
    {
        if (_isDisposed || _parentControl == null || _isChallengeActive)
            return;

        var timer = new System.Windows.Forms.Timer
        {
            Interval = Math.Max(800, delayMs)
        };
        timer.Tick += (s, e) =>
        {
            timer.Stop();
            timer.Dispose();
            if (!_isDisposed && !_isChallengeActive)
            {
                NavigateToTarget();
            }
        };
        timer.Start();
    }

    private void CleanupControls()
    {
        try { _watchdogTimer?.Dispose(); } catch { }
        try { _challengeCheckTimer?.Dispose(); } catch { }
        _watchdogTimer = null;
        _challengeCheckTimer = null;

        try
        {
            if (_webView != null)
            {
                try { _webView.CoreWebView2?.Stop(); } catch { }
                _webView.Dispose();
            }
        }
        catch { }
        _webView = null;

        try { _challengeBannerPanel?.Dispose(); } catch { }
        _challengeBannerPanel = null;
        _challengeLabel = null;
    }

    private string GetInjectionScript()
    {
        var explicitWs = JsonSerializer.Serialize(_config.WsUrl ?? "");
        var wsPath = JsonSerializer.Serialize(_config.NormalizedWsPath);
        return $$"""
(() => {
  const post = (o) => { try { chrome.webview.postMessage(JSON.stringify(o)); } catch (e) {} };
  window.__mdhStopping = false;
  if (window.__mdhTimer) { try { clearTimeout(window.__mdhTimer); } catch (e) {} window.__mdhTimer = null; }
  if (window.__mdhWs) { try { window.__mdhWs.close(); } catch (e) {} window.__mdhWs = null; }
  window.__mdhState = 'boot';

  const explicitWsUrl = {{explicitWs}};
  const wsPath = {{wsPath}};
  const resolveWsUrl = () => {
    if (explicitWsUrl && explicitWsUrl.length > 0) return explicitWsUrl;
    const proto = location.protocol === 'https:' ? 'wss://' : 'ws://';
    return proto + location.host + wsPath;
  };

  const challengeLike = () => {
    const t = (document.title || '').toLowerCase();
    const b = (document.body && (document.body.innerText || '')) || '';
    const low = b.toLowerCase();
    return t.includes('ddos') || t.includes('guard')
      || low.includes('checking your browser') || low.includes('ddos-guard')
      || low.includes('could not verify') || low.includes('manual check')
      || low.includes('looks too much like a bot') || low.includes('complete the manual')
      || !!document.querySelector('#ddg-iframe, iframe[src*="ddos"], .ddos-guard, .cf-challenge, #challenge-form');
  };

  const connect = () => {
    if (window.__mdhStopping) return;
    if (window.__mdhState === 'open' || window.__mdhState === 'connecting') return;
    if (challengeLike()) { post({ t: 'challenge' }); window.__mdhTimer = setTimeout(arm, 800); return; }
    window.__mdhState = 'connecting';
    const wsUrl = resolveWsUrl();
    try {
      const ws = new WebSocket(wsUrl);
      window.__mdhWs = ws;
      ws.onopen = () => { window.__mdhState = 'open'; post({ t: 'open', url: wsUrl }); };
      ws.onerror = () => { post({ t: 'error', url: wsUrl }); };
      ws.onclose = (ev) => {
        window.__mdhState = 'closed';
        window.__mdhWs = null;
        post({ t: 'close', url: wsUrl, code: ev ? ev.code : 0, reason: ev ? (ev.reason || '') : '' });
        if (!window.__mdhStopping) window.__mdhTimer = setTimeout(connect, 2200);
      };
      ws.onmessage = (ev) => {
        try { post({ t: 'msg', d: typeof ev.data === 'string' ? ev.data : '' }); } catch (e) {}
      };
    } catch (e) {
      window.__mdhState = 'dead';
      post({ t: 'log', m: 'WS create (' + wsUrl + '): ' + (e && e.message ? e.message : e) });
      if (!window.__mdhStopping) window.__mdhTimer = setTimeout(connect, 3000);
    }
  };

  const arm = () => {
    if (window.__mdhStopping) return;
    if (challengeLike()) {
      post({ t: 'challenge' });
      window.__mdhTimer = setTimeout(arm, 800);
      return;
    }
    connect();
  };

  if (document.readyState === 'complete') window.__mdhTimer = setTimeout(arm, 400);
  else window.addEventListener('load', () => { window.__mdhTimer = setTimeout(arm, 400); });
})();
""";
    }
}
