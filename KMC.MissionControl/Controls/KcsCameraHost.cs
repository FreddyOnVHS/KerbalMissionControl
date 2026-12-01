using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;

namespace KMC.MissionControl.Controls
{
    // KCS 1.5.2: fixed mounted camera operations with selectable quality.
    // Network polling and image updates are serialized on the WinForms UI thread.
    public sealed class KcsCameraHost : Panel
    {
        private static readonly byte[] Magic = { (byte)'K', (byte)'C', (byte)'S', (byte)'3' };
        private const int MaxJpegBytes = 1024 * 1024;
        private const int MaxFragments = (MaxJpegBytes + 1199) / 1200;
        private readonly PictureBox _picture;
        private readonly Label _status;
        private readonly Label _geometry;
        private string _geometryText = "WAITING FOR KSP CAMERA GEOMETRY";
        private int _confirmedIndex = -1;
        private readonly ComboBox _views;
        private readonly ComboBox _quality;
        private int Profile { get { return _quality == null || _quality.SelectedIndex < 0 ? 2 : _quality.SelectedIndex; } }
        private int ProfileWidth { get { return Profile == 0 ? 480 : Profile == 1 ? 640 : 1280; } }
        private int ProfileHeight { get { return Profile == 0 ? 270 : Profile == 1 ? 360 : 720; } }
        private int ProfileFps { get { return Profile == 0 ? 5 : Profile == 1 ? 10 : 15; } }
        private readonly Label _signal;
        private readonly Timer _timer;
        private readonly IPEndPoint _requestTarget = new IPEndPoint(IPAddress.Loopback, 5060);
        private UdpClient _receiver;
        private UdpClient _requests;
        private DateTime _lastPingUtc = DateTime.MinValue;
        private DateTime _lastFrameUtc = DateTime.MinValue;
        private DateTime _assemblyStartedUtc = DateTime.MinValue;
        private long _frames;
        // Monotonic two-second sampling windows; count successfully displayed JPEGs only.
        private readonly System.Diagnostics.Stopwatch _rateClock = new System.Diagnostics.Stopwatch();
        private int _rateFrames;
        private long _rateBytes;
        private double _displayFps;
        private double _jpegKbps;
        private bool _rateReady;
        private bool _active;
        private uint _assemblyId;
        private byte[][] _pieces;
        private int _pieceCount;
        private int _cameraCount;
        private string[] _catalog = new string[0];

        public KcsCameraHost()
        {
            Dock = DockStyle.Fill;
            BackColor = Color.FromArgb(6, 18, 24);
            Visible = false;
            Panel header = new Panel { Dock = DockStyle.Top, Height = 85, BackColor = Color.FromArgb(11, 30, 36) };
            Label title = new Label { Text = "KCS 1.5.2 / VESSEL CAMERA SYSTEM",
                ForeColor = Color.FromArgb(179, 224, 237), Font = new Font("Consolas", 14f, FontStyle.Bold),
                Left = 12, Top = 7, AutoSize = true };
            _status = new Label { Text = "WAITING FOR KSP / KCS CAMERA SERVICE",
                ForeColor = Color.FromArgb(166, 194, 205), Font = new Font("Consolas", 10f),
                Left = 14, Top = 60, AutoSize = true };
            Label viewLabel = new Label { Text = "CAMERA PART", Left = 14, Top = 36, AutoSize = true,
                Font = new Font("Consolas", 10f), ForeColor = Color.FromArgb(166, 194, 205) };
            _views = new ComboBox { Left = 155, Top = 29, Width = 220, DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(21, 39, 47), ForeColor = Color.FromArgb(190, 235, 238),
                Font = new Font("Consolas", 10f) };
            _views.Items.Add("WAITING FOR CAMERA PARTS...");
            _views.SelectedIndex = 0;
            _views.SelectedIndexChanged += OnCameraChanged;
            header.Controls.Add(title);
            header.Controls.Add(viewLabel);
            header.Controls.Add(_views);
            Label qualityLabel = new Label { Text = "QUALITY", Left = 392, Top = 36, AutoSize = true,
                ForeColor = Color.FromArgb(166,194,205), Font = new Font("Consolas", 9f) };
            _quality = new ComboBox { Left = 475, Top = 29, Width = 300,
                DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Color.FromArgb(21,39,47),
                ForeColor = Color.FromArgb(190,235,238), Font = new Font("Consolas", 10f) };
            _quality.Items.AddRange(new object[] { "LOW / 270p / 5 FPS", "STANDARD / 360p / 10 FPS", "HD / 720p / 15 FPS" });
            _quality.SelectedIndex = 2;
            header.Controls.Add(qualityLabel);
            header.Controls.Add(_quality);
            header.Controls.Add(_status);
            _signal = new Label { Text = "NO SIGNAL", Left = 800, Top = 36, AutoSize = true,
                ForeColor = Color.FromArgb(244, 191, 102), Font = new Font("Consolas", 10f, FontStyle.Bold) };
            header.Controls.Add(_signal);
            CheckBox diagnostics = new CheckBox { Text = "ENGINEERING", Left = 800, Top = 7,
                AutoSize = true, ForeColor = Color.FromArgb(166,194,205), Font = new Font("Consolas", 9f) };
            header.Controls.Add(diagnostics);
            _geometry = new Label { Text = _geometryText, Left = 14, Top = 82, Visible = false,
                AutoSize = true, Font = new Font("Consolas", 9f),
                ForeColor = Color.FromArgb(244, 191, 102) };
            header.Controls.Add(_geometry);
            diagnostics.CheckedChanged += delegate { _geometry.Visible = diagnostics.Checked; header.Height = diagnostics.Checked ? 109 : 85; };
            _picture = new PictureBox { Dock = DockStyle.Fill, BackColor = Color.Black,
                SizeMode = PictureBoxSizeMode.Zoom };
            Controls.Add(_picture);
            Controls.Add(header);
            _timer = new Timer { Interval = 40 };
            _timer.Tick += Tick;
            _quality.SelectedIndexChanged += OnCameraChanged;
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
                    _receiver.Client.ReceiveBufferSize = 4 * 1024 * 1024;
                    _requests = new UdpClient();
                    ResetRates();
                }
                catch (Exception ex)
                {
                    SetNoSignal();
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
            SetNoSignal();
            Visible = false;
            ReleaseSockets();
            ResetAssembly();
            Image old = _picture.Image;
            _picture.Image = null;
            if (old != null) old.Dispose();
            _lastFrameUtc = DateTime.MinValue;
            ResetRates();
            _cameraCount = 0;
            _catalog = new string[0];
            _confirmedIndex = -1;
            _geometry.Text = "WAITING FOR KSP CAMERA GEOMETRY";
        }
        private void Tick(object sender, EventArgs args)
        {
            if (!_active || _receiver == null) return;
            if ((DateTime.UtcNow - _lastPingUtc).TotalSeconds >= .7) SendRequest();
            if (_assemblyStartedUtc != DateTime.MinValue &&
                (DateTime.UtcNow - _assemblyStartedUtc).TotalSeconds > 1.5) ResetAssembly();
            try
            {
                int read = 0;
                while (_receiver.Available > 0 && read++ < 1024)
                {
                    IPEndPoint address = new IPEndPoint(IPAddress.Any, 0);
                    byte[] packet = _receiver.Receive(ref address);
                    if (!IPAddress.Loopback.Equals(address.Address)) continue;
                    if (packet.Length >= 5 && packet[0] == (byte)'K' && packet[1] == (byte)'C' &&
                        packet[2] == (byte)'S' && packet[3] == (byte)'L')
                    { ReadCatalog(packet); continue; }
                    if (packet.Length >= 6 && packet[0] == (byte)'K' && packet[1] == (byte)'C' &&
                        packet[2] == (byte)'S' && packet[3] == (byte)'D')
                    {
                        int indexReceived = packet[4];
                        if (indexReceived == _views.SelectedIndex)
                        {
                            _confirmedIndex = indexReceived;
                            _geometryText = System.Text.Encoding.UTF8.GetString(packet, 5, packet.Length - 5);
                            _geometry.Text = _geometryText;
                        }
                        continue;
                    }
                    if (packet.Length < 14 ||
                        packet[0] != Magic[0] || packet[1] != Magic[1] ||
                        packet[2] != Magic[2] || packet[3] != Magic[3]) continue;
                    uint id = (uint)(packet[4] | packet[5] << 8 | packet[6] << 16 | packet[7] << 24);
                    int index = packet[8] | packet[9] << 8;
                    int count = packet[10] | packet[11] << 8;
                    if (count < 1 || count > MaxFragments || index >= count || packet.Length > 1213) continue;
                    // A late JPEG from the previous physical camera must never appear
                    // under the newly selected camera label.
                    if (packet[12] != _views.SelectedIndex) continue;
                    if (_pieces == null || _assemblyId != id || _pieces.Length != count)
                    {
                        // Ignore packets from older frames; UDP may reorder them.
                        if (_pieces != null && unchecked((int)(id - _assemblyId)) < 0) continue;
                        _pieces = new byte[count][];
                        _assemblyId = id;
                        _pieceCount = 0;
                        _assemblyStartedUtc = DateTime.UtcNow;
                    }
                    if (_pieces[index] == null)
                    {
                        int length = packet.Length - 13;
                        _pieces[index] = new byte[length];
                        Buffer.BlockCopy(packet, 13, _pieces[index], 0, length);
                        _pieceCount++;
                    }
                    if (_pieceCount == count) DisplayCompleteFrame();
                }
            }
            catch (Exception ex)
            {
                SetNoSignal();
                _status.Text = "KCS FRAME ERROR: " + ex.Message;
                ResetAssembly();
                return;
            }
            if (_lastFrameUtc == DateTime.MinValue || (DateTime.UtcNow - _lastFrameUtc).TotalSeconds > 3)
            {
                SetNoSignal();
                ResetRates();
                _status.Text = _cameraCount == 0 ? "WAITING FOR CAMERA PART / CHECK HULLCAM VDS INSTALL" :
                    "WAITING FOR " + ProfileWidth + "x" + ProfileHeight + " CAMERA FEED";
            }
            else
            {
                UpdateRates();
                string rate = _rateReady ? string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    " / RX {0:0.0} FPS / JPEG {1:0} kbps", _displayFps, _jpegKbps) : " / RX MEASURING";
                _signal.Text = "LIVE";
                _signal.ForeColor = Color.FromArgb(120,220,131);
                _status.Text = ProfileWidth + "x" + ProfileHeight + " / TARGET " + ProfileFps + " FPS / Q50" + rate + " / FRAMES: " + _frames +
                    " / SELECTED " + (_views.SelectedIndex + 1) + " / KSP ACK " +
                    (_confirmedIndex < 0 ? "---" : (_confirmedIndex + 1).ToString()) + " / " + _views.SelectedItem;
            }
        }

        private void ReadCatalog(byte[] packet)
        {
            int count = packet[4];
            if (count > 32) return;
            string[] labels = new string[count];
            int offset = 5;
            for (int i = 0; i < count; i++)
            {
                if (offset >= packet.Length) return;
                int length = packet[offset++];
                if (length < 1 || length > 48 || offset + length > packet.Length) return;
                labels[i] = System.Text.Encoding.UTF8.GetString(packet, offset, length);
                offset += length;
            }
            bool changed = count != _cameraCount;
            if (!changed)
                for (int i = 0; i < count; i++)
                    if (!string.Equals(labels[i], _catalog[i], StringComparison.Ordinal))
                    { changed = true; break; }
            if (!changed) return;
            int previous = _views.SelectedIndex;
            _catalog = labels;
            _cameraCount = count;
            _views.SelectedIndexChanged -= OnCameraChanged;
            _views.Items.Clear();
            if (count == 0) _views.Items.Add("NO CAMERA PARTS DETECTED");
            else foreach (string label in labels) _views.Items.Add(label);
            _views.SelectedIndex = count == 0 ? 0 : Math.Min(Math.Max(0, previous), count - 1);
            _views.SelectedIndexChanged += OnCameraChanged;
            SetNoSignal();
            ResetAssembly();
            ResetRates();
            _lastFrameUtc = DateTime.MinValue;
            _confirmedIndex = -1;
            _geometry.Text = "WAITING FOR KSP CAMERA GEOMETRY";
            SendRequest();
        }
        private void OnCameraChanged(object sender, EventArgs args)
        {
            SetNoSignal();
            _confirmedIndex = -1;
            _geometry.Text = "WAITING FOR KSP CAMERA GEOMETRY";
            ResetAssembly();
            ResetRates();
            _lastFrameUtc = DateTime.MinValue;
            Image old = _picture.Image; _picture.Image = null;
            if (old != null) old.Dispose();
            SendRequest();
        }
        private void DisplayCompleteFrame()
        {
            int total = 0;
            foreach (byte[] part in _pieces) total += part.Length;
            if (total <= 0 || total > MaxJpegBytes) { ResetAssembly(); return; }
            byte[] jpeg = new byte[total];
            int offset = 0;
            foreach (byte[] part in _pieces)
            {
                Buffer.BlockCopy(part, 0, jpeg, offset, part.Length);
                offset += part.Length;
            }
            ResetAssembly();
            try
            {
                using (MemoryStream ms = new MemoryStream(jpeg))
                using (Image decoded = Image.FromStream(ms))
                {
                    if (decoded.Width != ProfileWidth || decoded.Height != ProfileHeight) return;
                    Image old = _picture.Image;
                    _picture.Image = new Bitmap(decoded);
                    if (old != null) old.Dispose();
                }
                _lastFrameUtc = DateTime.UtcNow;
                _frames++;
                if (!_rateClock.IsRunning) _rateClock.Start();
                _rateFrames++;
                _rateBytes += total;
            }
            catch (ArgumentException) { /* Skip malformed/incomplete image. */ }
        }
        private void SetNoSignal()
        {
            _signal.Text = "NO SIGNAL";
            _signal.ForeColor = Color.FromArgb(244,191,102);
            _lastFrameUtc = DateTime.MinValue;
            Image old = _picture.Image;
            _picture.Image = null;
            if (old != null) old.Dispose();
        }
        private void ResetRates()
        {
            _rateClock.Reset();
            _rateFrames = 0;
            _rateBytes = 0;
            _displayFps = 0;
            _jpegKbps = 0;
            _rateReady = false;
        }
        private void UpdateRates()
        {
            double seconds = _rateClock.Elapsed.TotalSeconds;
            if (seconds < 2.0) return;
            _displayFps = _rateFrames / seconds;
            _jpegKbps = _rateBytes * 8.0 / (1000.0 * seconds);
            _rateReady = true;
            _rateFrames = 0;
            _rateBytes = 0;
            _rateClock.Restart();
        }
        private void SendRequest()
        {
            if (_requests == null) return;
            byte selection = (byte)(Math.Max(0, _views.SelectedIndex) & 0x3F);
            // Orientation is always native to the mounted camera.
            byte[] request = { Magic[0], Magic[1], Magic[2], Magic[3], selection, 0, 0, 0, 0, (byte)Profile };
            try { _requests.Send(request, request.Length, _requestTarget); }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            _lastPingUtc = DateTime.UtcNow;
        }
        private void ResetAssembly()
        {
            _pieces = null;
            _pieceCount = 0;
            _assemblyStartedUtc = DateTime.MinValue;
        }
        private void ReleaseSockets()
        {
            if (_receiver != null) { _receiver.Close(); _receiver = null; }
            if (_requests != null) { _requests.Close(); _requests = null; }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { Deactivate(); _timer.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
