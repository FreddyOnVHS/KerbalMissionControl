# KMC CAM 2: presentation-only upgrade on frozen CAM 1.
# Run from C:\Users\mobil\source\repos\KMC; no KSP DLL replacement.
$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
$hostPath = Join-Path $root 'KMC.MissionControl\Controls\KerbcastCameraHost.cs'
$mainPath = Join-Path $root 'KMC.MissionControl\MainForm.cs'
$projectPath = Join-Path $root 'KMC.MissionControl\KMC.MissionControl.csproj'
foreach ($file in @($hostPath,$mainPath,$projectPath)) {
    if (!(Test-Path -LiteralPath $file)) { throw "Missing expected CAM 1 source: $file" }
}
$old = [IO.File]::ReadAllText($hostPath)
$main = [IO.File]::ReadAllText($mainPath)
$proj = [IO.File]::ReadAllText($projectPath)
if ($old.Contains('CAM 2: optional localhost')) { throw 'CAM 2 already applied. Nothing changed.' }
if (!$old.Contains('CAM 1: optional, localhost-only Kerbcast viewer') -or
    !$old.Contains('private void TryCreateBrowser()') -or
    !$main.Contains('private readonly KerbcastCameraHost _cameraHost;') -or
    !$proj.Contains('Controls\KerbcastCameraHost.cs')) {
    throw 'Source does not match expected CAM 1 installation. No changes made.'
}
$backup = Join-Path $env:TEMP ('KMC_CAM2_BACKUP_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
New-Item -ItemType Directory -Path $backup | Out-Null
Copy-Item -LiteralPath $hostPath -Destination (Join-Path $backup 'KerbcastCameraHost.cs')
$newHost = @'
using System;
using System.Drawing;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KMC.MissionControl.Controls
{
    /// <summary>
    /// CAM 2: optional localhost Kerbcast WebView2 viewer with KMC-dark presentation.
    /// WebView2 remains reflection-loaded to preserve startup if unavailable.
    /// All styling and rotation are applied to the embedded viewer only.
    /// </summary>
    public sealed class KerbcastCameraHost : Panel
    {
        private const string LocalViewer = "http://127.0.0.1:8088/";
        private readonly Panel _browserContainer;
        private readonly Label _status;
        private readonly Button _retry;
        private readonly ComboBox _feedPicker;
        private readonly Button _rotate;
        private readonly Button _reset;
        private readonly Timer _presentationTimer;
        private readonly bool[] _rotated = new bool[8];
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

            Panel header = new Panel { Dock = DockStyle.Top, Height = 96,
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
            _retry.Click += delegate { RefreshConnection(); };

            Label feedLabel = new Label { Text = "DISPLAY FEED", AutoSize = true,
                ForeColor = Color.FromArgb(166, 194, 205),
                Font = new Font("Consolas", 10.0f, FontStyle.Bold),
                Left = 14, Top = 63 };
            _feedPicker = new ComboBox { Left = 132, Top = 57, Width = 110,
                Height = 27, DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(21, 39, 47),
                ForeColor = Color.FromArgb(190, 235, 238),
                Font = new Font("Consolas", 10.0f) };
            for (int i = 1; i <= _rotated.Length; ++i)
                _feedPicker.Items.Add("FEED " + i.ToString());
            _feedPicker.SelectedIndex = 0;

            _rotate = CreateButton("ROTATE 180", 128);
            _rotate.Left = 255;
            _rotate.Top = 55;
            _rotate.Click += delegate
            {
                if (_feedPicker.SelectedIndex < 0) return;
                int index = _feedPicker.SelectedIndex;
                _rotated[index] = !_rotated[index];
                RefreshViewerPresentation();
            };
            _reset = CreateButton("RESET FEED", 122);
            _reset.Left = 392;
            _reset.Top = 55;
            _reset.Click += delegate
            {
                if (_feedPicker.SelectedIndex < 0) return;
                _rotated[_feedPicker.SelectedIndex] = false;
                RefreshViewerPresentation();
            };
            Label note = new Label { Text = "VIEW-ONLY ROTATION / FEEDS NUMBERED IN VIEWER ORDER",
                ForeColor = Color.FromArgb(115, 164, 182),
                Font = new Font("Consolas", 8.5f),
                AutoSize = true, Left = 529, Top = 64 };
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

            _browserContainer = new Panel { Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(4, 12, 17) };
            Controls.Add(_browserContainer);
            Controls.Add(header);

            _presentationTimer = new Timer { Interval = 1800 };
            _presentationTimer.Tick += delegate { RefreshViewerPresentation(); };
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

        public void RefreshConnection()
        {
            if (!_browserAttempted) TryCreateBrowser();
            if (_browser != null)
            {
                try
                {
                    PropertyInfo source = _browser.GetType().GetProperty("Source");
                    if (source != null) source.SetValue(_browser, new Uri(LocalViewer), null);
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
                type.GetProperty("Source").SetValue(browser, new Uri(LocalViewer), null);
                _status.Text = "VIEWER READY / CHECKING LOCAL CAMERA SERVER";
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

        private async void ProbeServer()
        {
            int generation = ++_probeGeneration;
            bool connected = await Task.Run(() =>
            {
                try
                {
                    using (TcpClient client = new TcpClient())
                    {
                        IAsyncResult result = client.BeginConnect("127.0.0.1", 8088, null, null);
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
            if (_browser == null)
                _status.Text = connected ? "WEBVIEW2 NOT AVAILABLE" : "KERBCAST OFFLINE / WEBVIEW2 UNAVAILABLE";
            else
                _status.Text = connected
                    ? "KERBCAST ONLINE / WAITING FOR VIDEO FRAMES"
                    : "KERBCAST OFFLINE - START KSP AND ENABLE KERBCAST";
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
                string countJson = await task;
                if (IsDisposed || !Visible || !_serverOnline) return;
                int count;
                if (int.TryParse((countJson ?? string.Empty).Trim('"'), out count))
                    _status.Text = count == 0
                        ? "KERBCAST ONLINE / NO VIDEO ELEMENTS - CHECK CAMERA SELECTION"
                        : "KERBCAST ONLINE / " + count.ToString() +
                          " VIDEO VIEW(S) / CAM 2 DARK VIEWER";
            }
            catch (Exception ex)
            {
                if (!IsDisposed && Visible && _serverOnline)
                    _status.Text = "VIEWER PRESENTATION UNAVAILABLE: " + ex.GetBaseException().Message;
            }
            finally { _scriptRunning = false; }
        }

        // Purely cosmetic changes to the embedded localhost Kerbcast page.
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
    return videos.length;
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
'@
[IO.File]::WriteAllText($hostPath, ($newHost.TrimStart([char[]]@([char]13,[char]10)) -replace "(?<!`r)`n", "`r`n"), (New-Object Text.UTF8Encoding($false)))
Write-Host 'KMC CAM 2 applied: dark embedded Kerbcast presentation and per-video rotation controls.'
Write-Host "Backup: $backup"
Write-Host 'Only KMC.MissionControl/Controls/KerbcastCameraHost.cs modified.'
Write-Host 'Build Debug | Any CPU, test CAM + other tabs, and run NavigationTests.'
Write-Host 'No KSP plugin or shared DLL replacement required.'
