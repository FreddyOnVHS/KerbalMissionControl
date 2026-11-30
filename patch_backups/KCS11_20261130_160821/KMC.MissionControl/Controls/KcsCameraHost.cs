using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;

namespace KMC.MissionControl.Controls
{
    // KCS 1.0: local transport proof. Does not require Kerbcast or WebView2.
    // All socket reads and WinForms updates occur on the UI thread; no worker/Unity calls.
    public sealed class KcsCameraHost : Panel
    {
        private static readonly byte[] Magic = { (byte)'K', (byte)'C', (byte)'S', (byte)'1' };
        private readonly PictureBox _picture;
        private readonly Label _status;
        private readonly Timer _timer;
        private UdpClient _receiver;
        private UdpClient _requests;
        private readonly IPEndPoint _requestTarget = new IPEndPoint(IPAddress.Loopback, 5060);
        private bool _active;
        private DateTime _lastFrameUtc = DateTime.MinValue;
        private DateTime _lastPingUtc = DateTime.MinValue;
        private long _frameCount;

        public KcsCameraHost()
        {
            Dock = DockStyle.Fill;
            BackColor = Color.FromArgb(6, 18, 24);
            Visible = false;
            Panel header = new Panel { Dock = DockStyle.Top, Height = 70,
                BackColor = Color.FromArgb(11, 30, 36) };
            Label title = new Label { Text = "KCS 1.0 / LOCAL CAMERA PROTOTYPE",
                ForeColor = Color.FromArgb(179, 224, 237), Font = new Font("Consolas", 14f, FontStyle.Bold),
                Left = 12, Top = 7, AutoSize = true };
            _status = new Label { Text = "WAITING FOR KSP / KCS FRAME TRANSPORT",
                ForeColor = Color.FromArgb(166, 194, 205), Font = new Font("Consolas", 10f),
                Left = 14, Top = 40, AutoSize = true };
            header.Controls.Add(title);
            header.Controls.Add(_status);
            _picture = new PictureBox { Dock = DockStyle.Fill, BackColor = Color.Black,
                SizeMode = PictureBoxSizeMode.Zoom };
            Controls.Add(_picture);
            Controls.Add(header);
            _timer = new Timer { Interval = 120 };
            _timer.Tick += Tick;
        }

        public void Activate()
        {
            _active = true;
            Visible = true;
            if (_receiver == null)
            {
                try
                {
                    _receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 5061));
                    _requests = new UdpClient();
                }
                catch (Exception ex)
                {
                    _status.Text = "KCS SOCKET ERROR: " + ex.Message;
                    ReleaseSockets();
                    return;
                }
            }
            _timer.Start();
            SendRequest();
            BringToFront();
        }
        public void Deactivate()
        {
            _active = false;
            _timer.Stop();
            Visible = false;
            ReleaseSockets();
            if (_picture.Image != null)
            {
                Image image = _picture.Image;
                _picture.Image = null;
                image.Dispose();
            }
            _lastFrameUtc = DateTime.MinValue;
        }
        private void Tick(object sender, EventArgs args)
        {
            if (!_active || _receiver == null) return;
            if ((DateTime.UtcNow - _lastPingUtc).TotalSeconds >= 0.8) SendRequest();
            try
            {
                // Drop intermediate frames and display latest only, without background callbacks.
                int iterations = 0;
                while (_receiver.Available > 0 && iterations++ < 8)
                {
                    IPEndPoint senderAddress = new IPEndPoint(IPAddress.Any, 0);
                    byte[] frame = _receiver.Receive(ref senderAddress);
                    if (!senderAddress.Address.Equals(IPAddress.Loopback) || frame.Length <= 4 ||
                        frame[0] != Magic[0] || frame[1] != Magic[1] ||
                        frame[2] != Magic[2] || frame[3] != Magic[3]) continue;
                    using (MemoryStream stream = new MemoryStream(frame, 4, frame.Length - 4))
                    using (Image decoded = Image.FromStream(stream))
                    {
                        Image old = _picture.Image;
                        _picture.Image = new Bitmap(decoded);
                        if (old != null) old.Dispose();
                    }
                    _lastFrameUtc = DateTime.UtcNow;
                    _frameCount++;
                }
            }
            catch (Exception ex)
            {
                _status.Text = "KCS FRAME ERROR: " + ex.Message;
                return;
            }
            if (_lastFrameUtc == DateTime.MinValue ||
                (DateTime.UtcNow - _lastFrameUtc).TotalSeconds > 3)
                _status.Text = "WAITING FOR KSP / ENABLED ONLY ON CAM TAB";
            else
                _status.Text = "LOCAL FEED / 320x180 / 1 FPS / FRAMES: " + _frameCount +
                    " / SCREEN CAPTURE (NOT VESSEL CAMERA)";
        }
        private void SendRequest()
        {
            if (_requests == null) return;
            try { _requests.Send(Magic, Magic.Length, _requestTarget); }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            _lastPingUtc = DateTime.UtcNow;
        }
        private void ReleaseSockets()
        {
            if (_receiver != null) { _receiver.Close(); _receiver = null; }
            if (_requests != null) { _requests.Close(); _requests = null; }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Deactivate();
                _timer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
