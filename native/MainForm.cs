using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ApexOverflow.Native
{
    public class MainForm : Form
    {
        private const int TitleBarHeight = 40;
        private const int WmNclButtonDown = 0xA1;
        private const int HtCaption = 0x2;
        private static readonly string[] KnownTracks = { "apex-grand", "redwood-rally", "dune-canyon" };

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private readonly string _requestedTrack;
        private readonly Panel _titleBar;
        private readonly FlowLayoutPanel _captionButtons;
        private readonly WebView2 _webView;
        private readonly ApexNative _bridge;
        private readonly Timer _titleBarTimer;
        private string _distDir;
        private bool _isFullscreen;
        private Rectangle _restoreBounds;
        private FormWindowState _restoreState = FormWindowState.Normal;
        private bool _webViewReady;
        private bool _probeRunning;
        private string _lastProbe = string.Empty;
        private string _lastDocumentTitle = string.Empty;
        private readonly string _initialTitle = "APEX OVERFLOW";

        public MainForm(string requestedTrack)
        {
            _requestedTrack = requestedTrack;
            _bridge = new ApexNative(this);
            Text = _initialTitle;
            Name = "ApexOverflowNative";
            BackColor = Color.FromArgb(15, 17, 22);
            ForeColor = Color.FromArgb(245, 245, 247);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            DoubleBuffered = true;
            KeyPreview = true;
            KeyDown += OnFormKeyDown;

            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            MinimumSize = new Size(Math.Min(1024, area.Width), Math.Min(640, area.Height));
            Size = new Size(Math.Min(1440, area.Width), Math.Min(900, area.Height));
            try
            {
                Icon icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (icon != null) Icon = icon;
            }
            catch
            {
            }

            _titleBar = new Panel
            {
                BackColor = Color.FromArgb(16, 18, 22),
                Height = TitleBarHeight,
                Location = new Point(0, 0),
                Width = ClientSize.Width,
            };
            _titleBar.MouseDown += OnTitleBarMouseDown;
            _titleBar.DoubleClick += (s, e) => ToggleMaximizeFromBridge();

            var iconBox = new PictureBox
            {
                BackColor = Color.Transparent,
                Location = new Point(14, 9),
                Size = new Size(22, 22),
                SizeMode = PictureBoxSizeMode.Zoom,
                TabStop = false,
            };
            try
            {
                Icon ext = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ext != null) iconBox.Image = ext.ToBitmap();
            }
            catch
            {
            }
            iconBox.MouseDown += OnTitleBarMouseDown;
            iconBox.DoubleClick += (s, e) => ToggleMaximizeFromBridge();

            var brand = new Label
            {
                AutoSize = true,
                BackColor = Color.Transparent,
                ForeColor = Color.FromArgb(245, 245, 247),
                Font = new Font("Segoe UI Semibold", 10f, FontStyle.Bold, GraphicsUnit.Point),
                Location = new Point(44, 10),
                Text = "APEX OVERFLOW",
            };
            brand.MouseDown += OnTitleBarMouseDown;
            brand.DoubleClick += (s, e) => ToggleMaximizeFromBridge();

            var brandSub = new Label
            {
                AutoSize = true,
                BackColor = Color.Transparent,
                ForeColor = Color.FromArgb(140, 148, 162),
                Font = new Font("Segoe UI", 8.25f, FontStyle.Regular, GraphicsUnit.Point),
                Location = new Point(174, 12),
                Text = "NATIVE · WEBVIEW2 · DOTNET HOST",
            };
            brandSub.MouseDown += OnTitleBarMouseDown;
            brandSub.DoubleClick += (s, e) => ToggleMaximizeFromBridge();

            _captionButtons = new FlowLayoutPanel
            {
                BackColor = Color.FromArgb(16, 18, 22),
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                Height = TitleBarHeight,
                Width = 46 * 3,
                Location = new Point(ClientSize.Width - 46 * 3, 0),
                Margin = new Padding(0),
                Padding = new Padding(0),
                TabStop = false,
            };
            _captionButtons.Controls.Add(MakeCaptionButton("\uE8BB", 46, false, () => CloseFromBridge()));
            _captionButtons.Controls.Add(MakeCaptionButton("\uE922", 46, false, () => ToggleMaximizeFromBridge()));
            _captionButtons.Controls.Add(MakeCaptionButton("\uE921", 46, false, () => MinimizeFromBridge()));

            _titleBar.Controls.Add(iconBox);
            _titleBar.Controls.Add(brand);
            _titleBar.Controls.Add(brandSub);
            _titleBar.Controls.Add(_captionButtons);

            _webView = new WebView2
            {
                AllowExternalDrop = false,
                DefaultBackgroundColor = Color.FromArgb(255, 15, 17, 22),
                Location = new Point(0, TitleBarHeight),
                Size = new Size(ClientSize.Width, Math.Max(1, ClientSize.Height - TitleBarHeight)),
            };

            Controls.Add(_webView);
            Controls.Add(_titleBar);
            _titleBar.BringToFront();

            _titleBarTimer = new Timer { Interval = 250 };
            _titleBarTimer.Tick += (s, e) =>
            {
                _titleBarTimer.Stop();
                ApplyLayout();
            };
            Resize += (s, e) => ApplyLayout();
            Shown += async (s, e) => await InitializeWebViewAsync();
            FormClosing += OnFormClosingHandler;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyLayout();
        }

        private Button MakeCaptionButton(string glyph, int width, bool close, Action onClick)
        {
            var button = new Button
            {
                BackColor = Color.FromArgb(16, 18, 22),
                Cursor = Cursors.Default,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe MDL2 Assets", 9.5f, FontStyle.Regular, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(228, 232, 238),
                Margin = new Padding(0),
                Size = new Size(width, TitleBarHeight),
                TabStop = false,
                Text = glyph,
                UseVisualStyleBackColor = false,
            };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = close ? Color.FromArgb(196, 43, 28) : Color.FromArgb(42, 46, 54);
            button.FlatAppearance.MouseDownBackColor = close ? Color.FromArgb(140, 28, 18) : Color.FromArgb(56, 60, 70);
            button.Click += (s, e) => onClick();
            return button;
        }

        private void OnTitleBarMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || _isFullscreen) return;
            ReleaseCapture();
            SendMessage(Handle, WmNclButtonDown, (IntPtr)HtCaption, IntPtr.Zero);
        }

        private void ApplyLayout()
        {
            if (_titleBar == null || _webView == null) return;
            int width = ClientSize.Width;
            int height = ClientSize.Height;
            if (!_isFullscreen)
            {
                _titleBar.Bounds = new Rectangle(0, 0, width, TitleBarHeight);
                _captionButtons.Location = new Point(Math.Max(0, width - _captionButtons.Width), 0);
                _webView.Bounds = new Rectangle(0, TitleBarHeight, width, Math.Max(1, height - TitleBarHeight));
            }
            else
            {
                _webView.Bounds = new Rectangle(0, 0, width, height);
            }
        }

        private async Task InitializeWebViewAsync()
        {
            try
            {
                _distDir = FindDistDir();
                if (_distDir == null)
                {
                    NativeLog.Write("dist not found");
                    MessageBox.Show(
                        "未找到本地游戏资源 dist/index.html。\n请先运行 npm run build，或执行 scripts/build-native.ps1 重新发布。",
                        "APEX OVERFLOW",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    Close();
                    return;
                }
                NativeLog.Write("dist=" + _distDir);
                NativeLog.Write("window size=" + Size.Width + "x" + Size.Height + " | client=" + ClientSize.Width + "x" + ClientSize.Height
                    + " | webview=" + _webView.Bounds.Width + "x" + _webView.Bounds.Height);

                string userData = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ApexOverflow", "WebView2");
                Directory.CreateDirectory(userData);

                string extraArgs = Environment.GetEnvironmentVariable("APEX_WEBVIEW2_ARGS");
                var options = new CoreWebView2EnvironmentOptions();
                if (!string.IsNullOrWhiteSpace(extraArgs)) options.AdditionalBrowserArguments = extraArgs;

                NativeLog.Write("creating WebView2 environment | userData=" + userData + " | extraArgs=" + (extraArgs ?? ""));
                CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, userData, options);
                await _webView.EnsureCoreWebView2Async(environment);
                CoreWebView2 core = _webView.CoreWebView2;
                if (core == null) throw new InvalidOperationException("CoreWebView2 初始化返回空值");

                bool debug = string.Equals(Environment.GetEnvironmentVariable("APEX_NATIVE_DEBUG"), "1", StringComparison.Ordinal);
                CoreWebView2Settings settings = core.Settings;
                settings.AreDevToolsEnabled = debug;
                settings.AreDefaultContextMenusEnabled = debug;
                settings.IsStatusBarEnabled = false;
                settings.AreBrowserAcceleratorKeysEnabled = false;
                settings.IsBuiltInErrorPageEnabled = false;
                settings.IsZoomControlEnabled = false;
                settings.IsPinchZoomEnabled = false;
                settings.IsSwipeNavigationEnabled = false;
                settings.IsPasswordAutosaveEnabled = false;
                settings.IsGeneralAutofillEnabled = false;
                settings.AreHostObjectsAllowed = true;

                core.SetVirtualHostNameToFolderMapping(
                    "apex.game", _distDir, CoreWebView2HostResourceAccessKind.DenyCors);

                core.NavigationStarting += (s, e) =>
                {
                    string uri = e.Uri ?? string.Empty;
                    if (IsAllowedLocalUri(uri))
                    {
                        NativeLog.Write("navigation starting " + uri);
                    }
                    else
                    {
                        e.Cancel = true;
                        NativeLog.Write("blocked navigation " + uri);
                    }
                };
                core.NavigationCompleted += (s, e) =>
                {
                    NativeLog.Write("navigation completed success=" + e.IsSuccess + " status=" + e.WebErrorStatus);
                    OnNavigationCompleted();
                };
                core.NewWindowRequested += (s, e) =>
                {
                    e.Handled = true;
                    NativeLog.Write("new-window blocked " + (e.Uri ?? string.Empty));
                    ApexNative.OpenExternalSafe(e.Uri);
                };
                core.DocumentTitleChanged += (s, e) =>
                {
                    string title = core.DocumentTitle;
                    if (string.IsNullOrWhiteSpace(title) || title == _lastDocumentTitle) return;
                    _lastDocumentTitle = title;
                    if (InvokeRequired) BeginInvoke(new Action(() => Text = title));
                    else Text = title;
                    NativeLog.Write("document title=" + title);
                };
                core.ProcessFailed += (s, e) =>
                {
                    NativeLog.Write("process failed kind=" + e.ProcessFailedKind + " reason=" + e.Reason);
                };
                core.WebMessageReceived += (s, e) =>
                {
                    try
                    {
                        string message = e.WebMessageAsJson;
                        NativeLog.Write("web-message " + (message != null && message.Length > 240 ? message.Substring(0, 240) : message));
                    }
                    catch
                    {
                    }
                };

                core.AddHostObjectToScript("apexNative", _bridge);
                string script = BuildBridgeScript();
                await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
                NativeLog.Write("bridge script registered (" + script.Length + " chars)");

                _webViewReady = true;
                string url = BuildStartUrl();
                NativeLog.Write("navigate " + url);
                core.Navigate(url);
            }
            catch (WebView2RuntimeNotFoundException ex)
            {
                NativeLog.Write("WebView2 runtime missing: " + ex);
                MessageBox.Show(
                    "未检测到 Microsoft Edge WebView2 Runtime。\n请安装 Evergreen WebView2 Runtime 后重试。\n\n" + ex.Message,
                    "APEX OVERFLOW",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                Close();
            }
            catch (Exception ex)
            {
                NativeLog.Write("WEBVIEW INIT FAILED " + ex);
                MessageBox.Show(
                    "WebView2 初始化失败：\n" + ex.Message + "\n\n日志：" + NativeLog.LogPath,
                    "APEX OVERFLOW",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                Close();
            }
        }

        private static bool IsAllowedLocalUri(string uri)
        {
            if (string.IsNullOrEmpty(uri)) return false;
            if (uri == "about:blank") return true;
            return uri.StartsWith("https://apex.game/", StringComparison.OrdinalIgnoreCase)
                || uri.Equals("https://apex.game", StringComparison.OrdinalIgnoreCase);
        }

        private string BuildStartUrl()
        {
            string url = "https://apex.game/index.html";
            if (!string.IsNullOrWhiteSpace(_requestedTrack))
            {
                foreach (string id in KnownTracks)
                {
                    if (string.Equals(id, _requestedTrack, StringComparison.OrdinalIgnoreCase))
                    {
                        return url + "?track=" + Uri.EscapeDataString(id);
                    }
                }
            }
            return url;
        }

        private static string FindDistDir()
        {
            var candidates = new List<string>();
            DirectoryInfo dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
            {
                candidates.Add(Path.Combine(dir.FullName, "dist"));
                candidates.Add(Path.Combine(dir.FullName, "wwwroot"));
                candidates.Add(Path.Combine(dir.FullName, "release", "native", "dist"));
            }
            foreach (string candidate in candidates)
            {
                try
                {
                    if (File.Exists(Path.Combine(candidate, "index.html"))) return Path.GetFullPath(candidate);
                }
                catch
                {
                }
            }
            return null;
        }

        private static string BuildBridgeScript()
        {
            return @"(function () {
  try {
    var host = window.chrome && window.chrome.webview && window.chrome.webview.hostObjects;
    if (!host || !host.apexNative) return;
    var native = host.apexNative;
    function invoke(name, args) {
      var fn = native[name];
      return Promise.resolve(fn.apply(native, args || []));
    }
    var bridge = {
      isDesktop: true,
      version: '1.0.0-native',
      platform: 'win32',
      shell: 'dotnet-webview2',
      toggleFullscreen: function () { return invoke('ToggleFullscreen'); },
      exitFullscreen: function () { return invoke('ExitFullscreenIfActive'); },
      minimize: function () { return invoke('Minimize'); },
      maximize: function () { return invoke('Maximize'); },
      close: function () { return invoke('Close'); },
      quit: function () { return invoke('Close'); },
      openExternal: function (url) { return invoke('OpenExternal', [String(url == null ? '' : url)]); },
      getAgentStatus: function () {
        return invoke('GetAgentStatusJson').then(function (raw) {
          try { return typeof raw === 'string' ? JSON.parse(raw) : raw; } catch (e) { return null; }
        });
      }
    };
    try {
      Object.defineProperty(window, 'apexDesktop', { value: bridge, writable: true, configurable: true, enumerable: true });
    } catch (e) {
      window.apexDesktop = bridge;
    }
    try {
      window.dispatchEvent(new CustomEvent('apex:desktop-ready', { detail: { shell: bridge.shell, version: bridge.version } }));
    } catch (e) {}
    try {
      window.addEventListener('keydown', function (event) {
        if (!event) return;
        if (event.key === 'F11') {
          event.preventDefault();
          event.stopPropagation();
          bridge.toggleFullscreen();
        } else if (event.key === 'Escape') {
          bridge.exitFullscreen();
        }
      }, true);
    } catch (e) {}
  } catch (e) {}
})();";
        }

        private void OnFormKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.F11)
            {
                e.Handled = true;
                ToggleFullscreen();
            }
            else if (e.KeyCode == Keys.Escape && _isFullscreen)
            {
                e.Handled = true;
                ToggleFullscreen();
            }
        }

        private void OnNavigationCompleted()
        {
            if (_probeRunning) return;
            _probeRunning = true;
            _ = ProbeDomAsync();
        }

        private async Task ProbeDomAsync()
        {
            const string probeScript = @"(function () {
  try {
    var d = window.apexDesktop || null;
    return JSON.stringify({
      href: location.href,
      title: document.title,
      desktop: !!(d && d.isDesktop),
      shell: d ? (d.shell || '') : '',
      version: d ? (d.version || '') : '',
      tracks: document.querySelectorAll('.track-card').length,
      selected: (document.querySelector('.track-card.selected') || {}).dataset ? document.querySelector('.track-card.selected').dataset.trackId : '',
      game: !!window.__game,
      ready: !!window.__apexReady,
      inner: window.innerWidth + 'x' + window.innerHeight,
      dpr: window.devicePixelRatio
    });
  } catch (e) { return JSON.stringify({ error: String((e && e.message) || e) }); }
})();";
            try
            {
                for (int attempt = 0; attempt < 40; attempt++)
                {
                    if (!_webViewReady || IsDisposed) return;
                    string raw = await _webView.CoreWebView2.ExecuteScriptAsync(probeScript);
                    string decoded = DecodeScriptResult(raw);
                    if (decoded != _lastProbe)
                    {
                        _lastProbe = decoded;
                        NativeLog.Write("DOM_PROBE " + decoded);
                    }
                    if (decoded.Contains("\"ready\":true") && decoded.Contains("\"game\":true")) return;
                    await Task.Delay(750);
                }
            }
            catch (Exception ex)
            {
                NativeLog.Write("DOM_PROBE failed: " + ex.Message);
            }
        }

        private static string DecodeScriptResult(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return raw;
            try
            {
                using (var doc = System.Text.Json.JsonDocument.Parse(raw))
                {
                    if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.String)
                        return doc.RootElement.GetString();
                }
            }
            catch
            {
            }
            return raw;
        }

        public void ToggleMaximizeFromBridge()
        {
            if (InvokeRequired) { BeginInvoke(new Action(ToggleMaximizeFromBridge)); return; }
            if (_isFullscreen) return;
            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
            NativeLog.Write("maximize toggle -> " + WindowState);
            ApplyLayout();
        }

        public void MinimizeFromBridge()
        {
            if (InvokeRequired) { BeginInvoke(new Action(MinimizeFromBridge)); return; }
            WindowState = FormWindowState.Minimized;
            NativeLog.Write("minimize");
        }

        public void CloseFromBridge()
        {
            if (InvokeRequired) { BeginInvoke(new Action(CloseFromBridge)); return; }
            NativeLog.Write("bridge close requested");
            Close();
        }

        public void ToggleFullscreen()
        {
            if (InvokeRequired) { BeginInvoke(new Action(ToggleFullscreen)); return; }
            if (!_isFullscreen)
            {
                _restoreState = WindowState;
                _restoreBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                _isFullscreen = true;
                _titleBar.Visible = false;
                WindowState = FormWindowState.Normal;
                Screen screen = Screen.FromControl(this);
                Bounds = screen.Bounds;
                ApplyLayout();
            }
            else
            {
                _isFullscreen = false;
                _titleBar.Visible = true;
                Bounds = _restoreBounds;
                if (_restoreState == FormWindowState.Maximized) WindowState = FormWindowState.Maximized;
                ApplyLayout();
            }
            NativeLog.Write("fullscreen=" + _isFullscreen + " bounds=" + Bounds.Width + "x" + Bounds.Height);
        }

        public void ExitFullscreenIfActive()
        {
            if (InvokeRequired) { BeginInvoke(new Action(ExitFullscreenIfActive)); return; }
            if (_isFullscreen) ToggleFullscreen();
        }

        private void OnFormClosingHandler(object sender, FormClosingEventArgs e)
        {
            NativeLog.Write("form closing | reason=" + e.CloseReason);
            try
            {
                _titleBarTimer?.Stop();
                _titleBarTimer?.Dispose();
                if (_webViewReady) _webView?.Dispose();
            }
            catch
            {
            }
        }
    }
}
