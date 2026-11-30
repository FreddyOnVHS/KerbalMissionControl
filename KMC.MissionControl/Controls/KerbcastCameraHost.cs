using System;
using System.Drawing;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KMC.MissionControl.Controls
{
    /// <summary>
    /// CAM 1: optional, localhost-only Kerbcast viewer. WebView2 is loaded
    /// dynamically so KMC can start even without the WebView2 SDK/runtime.
    /// No independent browser process/window or plugin dependency is required.
    /// </summary>
    public sealed class KerbcastCameraHost : Panel
    {
        private const string LocalViewer = "http://127.0.0.1:8088/";
        private readonly Panel _browserContainer;
        private readonly Label _status;
        private readonly Button _retry;
        private Control _browser;
        private bool _browserAttempted;
        private int _probeGeneration;

        public KerbcastCameraHost()
        {
            Dock = DockStyle.Fill;
            BackColor = Color.FromArgb(6, 18, 24);
            Padding = new Padding(20);
            Visible = false;

            Panel header = new Panel { Dock = DockStyle.Top, Height = 64,
                BackColor = Color.FromArgb(11, 30, 36) };
            Label title = new Label { Text = "CAM / SPACECRAFT VIDEO  |  KERBCAST",
                ForeColor = Color.FromArgb(179, 224, 237),
                Font = new Font("Consolas", 15.0f, FontStyle.Bold),
                AutoSize = true, Left = 12, Top = 8 };
            _status = new Label { Text = "CAMERA LINK: NOT CHECKED",
                ForeColor = Color.FromArgb(166, 194, 205),
                Font = new Font("Consolas", 10.0f, FontStyle.Regular),
                AutoSize = true, Left = 14, Top = 38 };
            _retry = new Button { Text = "RECONNECT", Width = 124, Height = 30,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                BackColor = Color.FromArgb(35, 53, 57),
                ForeColor = Color.FromArgb(190, 235, 238),
                FlatStyle = FlatStyle.Flat, Top = 12 };
            _retry.Click += delegate { RefreshConnection(); };
            header.Resize += delegate { _retry.Left = Math.Max(4, header.ClientSize.Width - _retry.Width - 14); };
            header.Controls.Add(title);
            header.Controls.Add(_status);
            header.Controls.Add(_retry);

            _browserContainer = new Panel { Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(4, 12, 17) };
            Controls.Add(_browserContainer);
            Controls.Add(header);
        }

        public void Activate()
        {
            Visible = true;
            BringToFront();
            if (!_browserAttempted) TryCreateBrowser();
            ProbeServer();
        }

        public void Deactivate()
        {
            Visible = false;
            ++_probeGeneration;
            // Keep the viewer instance for later reuse. It is not rendered
            // while CAM is hidden; the other KMC pages retain control.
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
                    MethodInfo reload = _browser.GetType().GetMethod("Reload", Type.EmptyTypes);
                    if (reload != null) reload.Invoke(_browser, null);
                    // WebView2's Reload is also available via CoreWebView2;
                    // setting Source suffices for the initial connection.
                }
                catch (Exception ex) { _status.Text = "VIEWER RECONNECT ERROR: " + ex.GetBaseException().Message; }
            }
            ProbeServer();
        }

        private void TryCreateBrowser()
        {
            _browserAttempted = true;
            try
            {
                // NuGet: Microsoft.Web.WebView2. Its WinForms assembly is
                // copied beside KMC.MissionControl.exe by the package.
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
                _status.Text = "WEBVIEW2 UNAVAILABLE - INSTALL MICROSOFT.WEB.WEBVIEW2";
                ShowMessage("VIDEO VIEWER NOT INSTALLED\n\n" +
                    "Install the Microsoft.Web.WebView2 NuGet package in " +
                    "KMC.MissionControl, then rebuild.\n" +
                    "Microsoft Edge WebView2 Runtime must also be installed.\n\n" +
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
                Font = new Font("Consolas", 14, FontStyle.Regular) });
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
            if (_browser != null)
                _status.Text = connected
                    ? "KERBCAST ONLINE - CAMERA SELECTION IN VIEWER"
                    : "KERBCAST OFFLINE - START KSP AND ENABLE KERBCAST";
            else if (!connected)
                _status.Text = "KERBCAST OFFLINE / WEBVIEW2 UNAVAILABLE";
        }
    }
}