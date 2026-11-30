using System;
using System.Drawing;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KMC.MissionControl.Controls
{
    /// <summary>
    /// CAM 4: named feeds, IVA view orientation, feedback, and camera change handling.
    /// WebView2 remains reflection-loaded to preserve startup if unavailable.
    /// All styling and rotation are applied to the embedded viewer only.
    /// </summary>
    public sealed class KerbcastCameraHost : Panel
    {
        // Defaults remain identical to the frozen, proven local CAM 2 viewer.
        private const string DefaultHost = "127.0.0.1";
        private const int DefaultPort = 8088;
        private string _cameraHostName = DefaultHost;
        private int _cameraPort = DefaultPort;
        private readonly TextBox _hostInput;
        private readonly NumericUpDown _portInput;
        private readonly Button _applyEndpoint;
        private readonly Button _localEndpoint;
        private readonly string _endpointFile;
        private Uri ViewerUri { get { return new UriBuilder(Uri.UriSchemeHttp, _cameraHostName, _cameraPort).Uri; } }
        private readonly Panel _browserContainer;
        private readonly Label _status;
        private readonly Button _retry;
        private readonly ComboBox _feedPicker;
        private readonly Button _rotate;
        private readonly Button _reset;
        private readonly Timer _presentationTimer;
        private readonly bool[] _rotated = new bool[16];
        private readonly Label _feedback;
        private DateTime _feedbackUntilUtc;
        private int _knownVideoCount = -1;
        private int _healthTicks;
        private Control _browser;
        private bool _browserAttempted;
        private bool _scriptRunning;
        private bool _serverOnline;
        private int _probeGeneration;

        public KerbcastCameraHost()
        {
            Dock = DockStyle.Fill;
            BackColor = Color.FromArgb(6, 18, 24);
            Padding = new Padding(14);
            Visible = false;

            Panel header = new Panel { Dock = DockStyle.Top, Height = 165,
                BackColor = Color.FromArgb(11, 30, 36) };
            Label title = new Label { Text = "CAM / SPACECRAFT VIDEO  |  KERBCAST",
                ForeColor = Color.FromArgb(179, 224, 237),
                Font = new Font("Consolas", 15.0f, FontStyle.Bold),
                AutoSize = true, Left = 12, Top = 5 };
            _status = new Label { Text = "CAMERA LINK: NOT CHECKED",
                ForeColor = Color.FromArgb(166, 194, 205),
                Font = new Font("Consolas", 10.0f),
                AutoSize = true, Left = 14, Top = 31 };

            _retry = CreateButton("RECONNECT", 120);
            _retry.Top = 9;
            _retry.Click += delegate { ShowFeedback("RECONNECT REQUESTED"); RefreshConnection(); };

            Label feedLabel = new Label { Text = "DISPLAY FEED", AutoSize = true,
                ForeColor = Color.FromArgb(166, 194, 205),
                Font = new Font("Consolas", 10.0f, FontStyle.Bold),
                Left = 14, Top = 63 };
            _feedPicker = new ComboBox { Left = 132, Top = 57, Width = 240,
                Height = 27, DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(21, 39, 47),
                ForeColor = Color.FromArgb(190, 235, 238),
                Font = new Font("Consolas", 10.0f) };
            _feedPicker.Items.Add("DETECTING CAMERAS...");
            _feedPicker.SelectedIndex = 0;

            _rotate = CreateButton("ROTATE 180", 128);
            _rotate.Left = 385;
            _rotate.Top = 55;
            _rotate.Click += delegate
            {
                if (_feedPicker.SelectedIndex < 0) return;
                int index = _feedPicker.SelectedIndex;
                _rotated[index] = !_rotated[index];
                ShowFeedback("ROTATION UPDATED FOR " + _feedPicker.SelectedItem);
                RefreshViewerPresentation();
            };
            _reset = CreateButton("RESET FEED", 122);
            _reset.Left = 522;
            _reset.Top = 55;
            _reset.Click += delegate
            {
                if (_feedPicker.SelectedIndex < 0) return;
                _rotated[_feedPicker.SelectedIndex] = false;
                ShowFeedback("ORIENTATION RESET FOR " + _feedPicker.SelectedItem);
                RefreshViewerPresentation();
            };
            Label note = new Label { Text = "VIEW-ONLY ORIENTATION / INCLUDES IVA CREW FEEDS",
                ForeColor = Color.FromArgb(115, 164, 182),
                Font = new Font("Consolas", 8.5f),
                AutoSize = true, Left = 660, Top = 64 };
            header.Resize += delegate {
                _retry.Left = Math.Max(4, header.ClientSize.Width - _retry.Width - 14);
            };
            header.Controls.Add(title);
            header.Controls.Add(_status);
            header.Controls.Add(_retry);
            header.Controls.Add(feedLabel);
            header.Controls.Add(_feedPicker);
            header.Controls.Add(_rotate);
            header.Controls.Add(_reset);
            header.Controls.Add(note);

            // CAM 3: endpoint settings are optional and always default to localhost.
            // This does not imply that Kerbcast/WebRTC remote media is verified.
            _endpointFile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KMC", "kerbcast-endpoint.txt");
            Label endpointLabel = new Label { Text = "KERBCAST HOST",
                ForeColor = Color.FromArgb(166, 194, 205),
                Font = new Font("Consolas", 10.0f, FontStyle.Bold),
                Left = 14, Top = 108, AutoSize = true };
            _hostInput = new TextBox { Left = 151, Top = 102, Width = 190,
                Font = new Font("Consolas", 10.0f),
                BackColor = Color.FromArgb(21, 39, 47),
                ForeColor = Color.FromArgb(190, 235, 238),
                BorderStyle = BorderStyle.FixedSingle };
            Label portLabel = new Label { Text = "PORT",
                ForeColor = Color.FromArgb(166, 194, 205),
                Font = new Font("Consolas", 10.0f, FontStyle.Bold),
                Left = 356, Top = 108, AutoSize = true };
            _portInput = new NumericUpDown { Left = 406, Top = 102, Width = 87,
                Minimum = 1, Maximum = 65535, Value = DefaultPort,
                Font = new Font("Consolas", 10.0f),
                BackColor = Color.FromArgb(21, 39, 47),
                ForeColor = Color.FromArgb(190, 235, 238) };
            _applyEndpoint = CreateButton("CONNECT", 104);
            _applyEndpoint.Left = 506; _applyEndpoint.Top = 100;
            _applyEndpoint.Click += delegate { ApplyEndpoint(); };
            _localEndpoint = CreateButton("LOCAL", 82);
            _localEndpoint.Left = 621; _localEndpoint.Top = 100;
            _localEndpoint.Click += delegate {
                _hostInput.Text = DefaultHost; _portInput.Value = DefaultPort;
                ApplyEndpoint();
                ShowFeedback("LOCAL CAMERA HOST SELECTED: 127.0.0.1:8088");
            };
            header.Controls.Add(endpointLabel);
            header.Controls.Add(_hostInput);
            header.Controls.Add(portLabel);
            header.Controls.Add(_portInput);
            header.Controls.Add(_applyEndpoint);
            header.Controls.Add(_localEndpoint);
            _feedback = new Label { Text = "CAM 4 READY / LOCAL VIDEO VIEWER",
                ForeColor = Color.FromArgb(115, 164, 182),
                Font = new Font("Consolas", 9.0f),
                AutoSize = true, Left = 14, Top = 139 };
            header.Controls.Add(_feedback);
            LoadEndpoint();

            _browserContainer = new Panel { Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(4, 12, 17) };
            Controls.Add(_browserContainer);
            Controls.Add(header);

            _presentationTimer = new Timer { Interval = 1800 };
            _presentationTimer.Tick += delegate {
                if (DateTime.UtcNow > _feedbackUntilUtc)
                    _feedback.Text = "CAM 4 / CONNECTION AND VIDEO MONITORING";
                if (++_healthTicks % 3 == 0) ProbeServer();
                RefreshViewerPresentation();
            };
        }

        private static Button CreateButton(string text, int width)
        {
            Button button = new Button { Text = text, Width = width, Height = 30,
                BackColor = Color.FromArgb(35, 53, 57),
                ForeColor = Color.FromArgb(190, 235, 238),
                FlatStyle = FlatStyle.Flat };
            button.FlatAppearance.BorderColor = Color.FromArgb(103, 153, 169);
            return button;
        }

        public void Activate()
        {
            Visible = true;
            BringToFront();
            if (!_browserAttempted) TryCreateBrowser();
            _presentationTimer.Start();
            ProbeServer();
            RefreshViewerPresentation();
        }

        public void Deactivate()
        {
            _presentationTimer.Stop();
            Visible = false;
            ++_probeGeneration;
        }

        private void ShowFeedback(string message)
        {
            if (IsDisposed) return;
            _feedback.Text = message;
            _feedbackUntilUtc = DateTime.UtcNow.AddSeconds(5);
        }

        public void RefreshConnection()
        {
            if (!_browserAttempted) TryCreateBrowser();
            if (_browser != null)
            {
                try
                {
                    PropertyInfo source = _browser.GetType().GetProperty("Source");
                    if (source != null) source.SetValue(_browser, ViewerUri, null);
                }
                catch (Exception ex)
                {
                    _status.Text = "VIEWER RECONNECT ERROR: " + ex.GetBaseException().Message;
                }
            }
            ProbeServer();
        }

        private void TryCreateBrowser()
        {
            _browserAttempted = true;
            try
            {
                Assembly assembly = Assembly.Load("Microsoft.Web.WebView2.WinForms");
                Type type = assembly.GetType("Microsoft.Web.WebView2.WinForms.WebView2", true);
                Control browser = (Control)Activator.CreateInstance(type);
                browser.Dock = DockStyle.Fill;
                _browserContainer.Controls.Add(browser);
                _browser = browser;
                type.GetProperty("Source").SetValue(browser, ViewerUri, null);
                _status.Text = "VIEWER READY / CHECKING KERBCAST HOST";
            }
            catch (Exception ex)
            {
                _status.Text = "WEBVIEW2 UNAVAILABLE - VIEWER DISABLED";
                ShowMessage("VIDEO VIEWER NOT INSTALLED\n\n" +
                    "Install Microsoft.Web.WebView2 in KMC.MissionControl and rebuild.\n" +
                    "The Microsoft Edge WebView2 Runtime is also required.\n\n" +
                    "DETAIL: " + ex.GetBaseException().Message);
            }
        }

        private void ShowMessage(string message)
        {
            if (_browser != null) return;
            _browserContainer.Controls.Clear();
            _browserContainer.Controls.Add(new Label {
                Dock = DockStyle.Fill, Text = message,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.FromArgb(179, 224, 237),
                Font = new Font("Consolas", 14.0f) });
        }

        private void LoadEndpoint()
        {
            string host = DefaultHost;
            int port = DefaultPort;
            try
            {
                if (File.Exists(_endpointFile))
                {
                    string[] lines = File.ReadAllLines(_endpointFile);
                    int storedPort;
                    if (lines.Length == 2 &&
                        IsValidHost(lines[0]) &&
                        int.TryParse(lines[1], out storedPort) &&
                        storedPort >= 1 && storedPort <= 65535)
                    {
                        host = lines[0].Trim();
                        port = storedPort;
                    }
                }
            }
            catch (IOException) { /* local fallback */ }
            catch (UnauthorizedAccessException) { /* local fallback */ }
            _cameraHostName = host;
            _cameraPort = port;
            _hostInput.Text = host;
            _portInput.Value = port;
        }

        private static bool IsValidHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return false;
            host = host.Trim();
            // Only a hostname or IPv4 literal. Never accept a URL, path, or scheme.
            if (host.Length > 253 || host.IndexOfAny(new [] {'/', '\\', ':', '@', '?', '#', ' '}) >= 0)
                return false;
            return Uri.CheckHostName(host) == UriHostNameType.Dns ||
                Uri.CheckHostName(host) == UriHostNameType.IPv4;
        }

        private void ApplyEndpoint()
        {
            string host = _hostInput.Text.Trim();
            int port = Decimal.ToInt32(_portInput.Value);
            if (!IsValidHost(host))
            {
                _status.Text = "INVALID HOST - ENTER IP ADDRESS OR HOSTNAME ONLY";
                return;
            }
            _cameraHostName = host;
            _cameraPort = port;
            ShowFeedback("CONNECTING TO " + host + ":" + port);
            _serverOnline = false;
            ++_probeGeneration;
            // Save per-user rather than in the Git repository or KSP GameData.
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_endpointFile));
                File.WriteAllLines(_endpointFile, new [] { host, port.ToString() });
            }
            catch (IOException) { _status.Text = "CONNECTING / CANNOT SAVE HOST SETTING"; }
            catch (UnauthorizedAccessException) { _status.Text = "CONNECTING / CANNOT SAVE HOST SETTING"; }
            RefreshConnection();
        }

        private async void ProbeServer()
        {
            int generation = ++_probeGeneration;
            string probeHost = _cameraHostName;
            int probePort = _cameraPort;
            bool connected = await Task.Run(() =>
            {
                try
                {
                    using (TcpClient client = new TcpClient())
                    {
                        IAsyncResult result = client.BeginConnect(probeHost, probePort, null, null);
                        bool success = result.AsyncWaitHandle.WaitOne(1000);
                        if (success) client.EndConnect(result);
                        result.AsyncWaitHandle.Close();
                        return success;
                    }
                }
                catch { return false; }
            });
            if (IsDisposed || !Visible || generation != _probeGeneration) return;
            _serverOnline = connected;
            if (!connected) {
                _knownVideoCount = -1;
                ShowFeedback("KERBCAST HOST UNREACHABLE - CHECK ADDRESS AND PORT");
            }
            if (_browser == null)
                _status.Text = connected ? "WEBVIEW2 NOT AVAILABLE" : "KERBCAST OFFLINE / WEBVIEW2 UNAVAILABLE";
            else
                _status.Text = connected
                    ? "KERBCAST ONLINE / " + _cameraHostName + ":" + _cameraPort + " / WAITING FOR VIDEO"
                    : "KERBCAST UNREACHABLE AT " + _cameraHostName + ":" + _cameraPort;
            if (connected) RefreshViewerPresentation();
        }

        private async void RefreshViewerPresentation()
        {
            if (_scriptRunning || !Visible || !_serverOnline || _browser == null) return;
            object core = null;
            try
            {
                PropertyInfo coreProperty = _browser.GetType().GetProperty("CoreWebView2");
                if (coreProperty != null) core = coreProperty.GetValue(_browser, null);
                if (core == null) return; // WebView2 still initializing.
                MethodInfo execute = core.GetType().GetMethod("ExecuteScriptAsync", new[] { typeof(string) });
                if (execute == null) return;
                _scriptRunning = true;
                StringBuilder flags = new StringBuilder("[");
                for (int i = 0; i < _rotated.Length; ++i)
                {
                    if (i != 0) flags.Append(',');
                    flags.Append(_rotated[i] ? "true" : "false");
                }
                flags.Append(']');
                string script = "var kmcFlips=" + flags.ToString() + ";" + ViewerScript;
                Task<string> task = execute.Invoke(core, new object[] { script }) as Task<string>;
                if (task == null) return;
                string resultJson = await task;
                if (IsDisposed || !Visible || !_serverOnline) return;
                // JavaScript returns a pipe-delimited URI-encoded label list.
                // No JSON dependency is introduced into the WinForms project.
                string payload = (resultJson ?? string.Empty).Trim('"');
                string[] values = payload.Split('|');
                int count;
                if (values.Length >= 1 && int.TryParse(values[0], out count) && count >= 0)
                {
                    if (count != _knownVideoCount) {
                        if (_knownVideoCount >= 0)
                            ShowFeedback(count > _knownVideoCount
                                ? "CAMERA VIEW ADDED / UPDATED LIST"
                                : "CAMERA VIEW REMOVED / UPDATED LIST");
                        _knownVideoCount = count;
                    }
                    int selected = _feedPicker.SelectedIndex;
                    int displayCount = Math.Min(count, _rotated.Length);
                    bool changed = _feedPicker.Items.Count != displayCount;
                    string[] names = new string[displayCount];
                    for (int i = 0; i < displayCount; ++i)
                    {
                        string encoded = (i + 1 < values.Length) ? values[i + 1] : string.Empty;
                        string label = Uri.UnescapeDataString(encoded);
                        if (string.IsNullOrWhiteSpace(label)) label = "FEED " + (i + 1);
                        names[i] = label;
                        if (!changed && !_feedPicker.Items[i].Equals(label)) changed = true;
                    }
                    if (changed)
                    {
                        _feedPicker.BeginUpdate();
                        try {
                            _feedPicker.Items.Clear();
                            _feedPicker.Items.AddRange(names);
                            if (displayCount > 0)
                                _feedPicker.SelectedIndex = Math.Max(0, Math.Min(selected, displayCount - 1));
                        }
                        finally { _feedPicker.EndUpdate(); }
                    }
                    _rotate.Enabled = _reset.Enabled = displayCount > 0;
                    _status.Text = count == 0
                        ? "KERBCAST ONLINE / NO ACTIVE VIDEO - ADD OR SELECT A CAMERA"
                        : "KERBCAST ONLINE / " + count.ToString() +
                          " VIDEO VIEW(S) / CAM 4 NAMED FEEDS";
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed && Visible && _serverOnline)
                    _status.Text = "VIEWER PRESENTATION UNAVAILABLE: " + ex.GetBaseException().Message;
            }
            finally { _scriptRunning = false; }
        }

        // View-only changes to the embedded Kerbcast page (local or configured host).
        // Feed rotation changes only the rendered video, never KSP orientation.
        private const string ViewerScript = @"
(function() {
  try {
    var style = document.getElementById('kmc-cam2-style');
    if (!style) {
      style = document.createElement('style');
      style.id = 'kmc-cam2-style';
      style.textContent = 'html,body,#root{background:#06151c!important;color:#c5e4ea!important;}' +
        'body{color-scheme:dark!important;}' +
        'button,select,input{color-scheme:dark;}' +
        'video{background:#03090d;}';
      document.head.appendChild(style);
    }
    // Kerbcast versions may theme cards with computed white backgrounds.
    // Apply a conservative surface override without touching media elements.
    var elements = document.querySelectorAll('body,body *');
    for (var n = 0; n < Math.min(elements.length, 1200); n++) {
      var el = elements[n];
      if (el.tagName === 'VIDEO' || el.tagName === 'IMG' || el.tagName === 'CANVAS' ||
          el.tagName === 'SVG' || el.tagName === 'PATH') continue;
      var cs = getComputedStyle(el), bg = cs.backgroundColor;
      var m = /^rgba?\((\d+),\s*(\d+),\s*(\d+)/.exec(bg);
      if (m && +m[1] > 225 && +m[2] > 225 && +m[3] > 225)
        el.style.setProperty('background-color','#0b2029','important');
      var fg = cs.color, c = /^rgba?\((\d+),\s*(\d+),\s*(\d+)/.exec(fg);
      if (c && +c[1] < 100 && +c[2] < 100 && +c[3] < 100)
        el.style.setProperty('color','#c5e4ea','important');
    }
    var videos = document.querySelectorAll('video');
    videos.forEach(function(video, index) {
      video.style.transform = kmcFlips[index] ? 'rotate(180deg)' : '';
      video.style.transformOrigin = 'center center';
    });
    // Derive labels from Kerbcast's visible card controls where possible.
    // Never depend on undocumented classes for the actual video stream.
    var names = [];
    videos.forEach(function(video, index) {
      var name = '';
      var node = video.parentElement;
      for (var depth = 0; node && depth < 5 && !name; depth++, node = node.parentElement) {
        var labels = node.querySelectorAll('button,[title],[aria-label]');
        for (var j = 0; j < Math.min(labels.length, 12); j++) {
          var candidate = (labels[j].getAttribute('aria-label') ||
            labels[j].getAttribute('title') || labels[j].textContent || '').trim();
          if (candidate && candidate.length < 55 &&
              !/^(remove|close|pin|settings|fullscreen|rotate|more|camera)$/i.test(candidate)) {
            name = candidate.replace(/\s+/g, ' ').substring(0, 42);
            break;
          }
        }
      }
      // Crew caption text can be a sibling of <video>, not a video ancestor.
      // Read the visible text nearest the bottom of *this* video tile.
      // No identity, surname, or crew position is hardcoded.
      if (!name || /^spotlight this feed$/i.test(name) ||
          name === 'IVA CREW VIEW' || name === 'UNNAMED CAMERA') {
        var crewLabel = '';
        var videoRect = video.getBoundingClientRect();
        if (videoRect.width > 10 && videoRect.height > 10) {
          var walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
          var textNode, examined = 0, bestScore = 1e9;
          while ((textNode = walker.nextNode()) && examined++ < 4000) {
            var caption = (textNode.nodeValue || '').replace(/\s+/g, ' ').trim();
            if (caption.length < 2 || caption.length > 48 ||
                !/^[A-Za-z][A-Za-z'’-]*(?:\s+[A-Za-z][A-Za-z'’-]*){0,3}$/.test(caption) ||
                /^(IVA|CREW|Spotlight this feed|Add camera|Remove all cameras|Kerbcast|REC|NavCam)$/i.test(caption))
              continue;
            var textElement = textNode.parentElement;
            if (!textElement || textElement.closest('button,a,[role=button],select'))
              continue;
            var r = textElement.getBoundingClientRect();
            if (r.width < 1 || r.height < 1 || r.width > videoRect.width + 24)
              continue;
            var centerX = r.left + r.width / 2;
            if (centerX < videoRect.left + 2 || centerX > videoRect.right - 2 ||
                r.top < videoRect.top - 5 || r.bottom > videoRect.bottom + 24)
              continue;
            // The caption is normally overlaid at the bottom of its own tile.
            // Favor bottom-aligned, two-word captions over center-screen labels.
            var distance = Math.abs(videoRect.bottom - r.bottom);
            var score = distance + (caption.indexOf(' ') >= 0 ? 0 : 18);
            if (score < bestScore && distance < Math.max(65, videoRect.height * 0.33)) {
              crewLabel = caption;
              bestScore = score;
            }
          }
        }
        name = crewLabel || 'IVA CREW VIEW';
      }
      if (!name) name = 'UNNAMED CAMERA';
      names.push(encodeURIComponent('FEED ' + (index + 1) + ' / ' + name));
    });
    return videos.length + '|' + names.join('|');
  } catch (e) { return -1; }
})()
";

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _presentationTimer.Stop();
                _presentationTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}