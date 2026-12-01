using KMC.MissionControl.Models;
using System.Collections.Generic;
using KMC.Engine.Analysis;
using KMC.Engine.SpacecraftSystems;
using KMC.MissionControl.Engineering;
using KMC.Shared;
using KMC.MissionControl.Transport;
using KMC.MissionControl.Telemetry;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows.Forms;

namespace KMC.MissionControl.Controls
{
    /// <summary>
    /// Persistent lower-console annunciator panel.
    /// Build 2.0.1 provides the panel foundation and lamp test only.
    /// Live event evaluation will be connected in later milestones.
    /// </summary>
    public sealed class EciAlarmState
    {
        private readonly HashSet<string> _active = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _pending = new HashSet<string>(StringComparer.Ordinal);
        public bool Latched { get { return _active.Count != 0 || _pending.Count != 0; } }
        public bool Unacknowledged { get { return _pending.Count != 0; } }
        public bool Update(IEnumerable<string> ids)
        {
            var next = new HashSet<string>(ids, StringComparer.Ordinal);
            bool newAlarm = false;
            foreach (string id in next)
                if (!_active.Contains(id)) { _pending.Add(id); newAlarm = true; }
            _active.Clear();
            _active.UnionWith(next);
            return newAlarm;
        }
        public void Acknowledge() { _pending.Clear(); }
        public void Reset() { _active.Clear(); _pending.Clear(); }
    }

    // Pure annunciator rules, separate from WinForms painting.
    public static class EciIndicatorRules
    {
        public static bool IsFresh(DateTime stamp, DateTime now, double seconds)
        {
            double age = (now - stamp).TotalSeconds;
            return stamp != DateTime.MinValue && age >= 0 && age < seconds;
        }
        public static bool IsLowResource(double amount, double capacity)
        {
            return !double.IsNaN(amount) && !double.IsInfinity(amount) && amount >= 0 &&
                !double.IsNaN(capacity) && !double.IsInfinity(capacity) && capacity > 0.0001 && amount / capacity <= 0.15;
        }
        public static string FlightPhase(string situation, double verticalSpeed)
        {
            if (string.Equals(situation, "LANDED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(situation, "SPLASHED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(situation, "PRELAUNCH", StringComparison.OrdinalIgnoreCase)) return "phase.landed";
            if (string.Equals(situation, "ORBITING", StringComparison.OrdinalIgnoreCase)) return "phase.orbit";
            if (!string.Equals(situation, "FLYING", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(situation, "SUB_ORBITAL", StringComparison.OrdinalIgnoreCase)) return string.Empty;
            if (double.IsNaN(verticalSpeed) || double.IsInfinity(verticalSpeed)) return string.Empty;
            return verticalSpeed >= 5 ? "phase.ascent" : verticalSpeed <= -5 ? "phase.descent" : string.Empty;
        }
        public static bool HasEquipmentFault(KMC.Engine.Propulsion.PropulsionStatusModel status)
        {
            return status != null && status.Available &&
                (status.StartInhibitedEngineCount > 0 || status.ThrustDegradedEngineCount > 0 ||
                 status.ThrustUnstableEngineCount > 0 || status.ThrustIndicationFaultEngineCount > 0 ||
                 status.SyntheticFeedFlowLost || status.ExactFeedPathLostEngineCount > 0);
        }
    }

    public sealed class EciSeparationTracker
    {
        private string _epoch;
        private long _stage, _srb;
        public string Epoch { get { return _epoch; } }
        public void Reset() { _epoch = null; _stage = _srb = 0; }
        public void Update(string epoch, long stage, long srb, out bool stageEvent, out bool srbEvent)
        {
            stageEvent = srbEvent = false;
            if (string.IsNullOrEmpty(epoch) || stage < 0 || srb < 0 || srb > stage) { Reset(); return; }
            if (_epoch == epoch)
            {
                if (stage < _stage || srb < _srb) return; // Ignore delayed UDP packets.
                stageEvent = stage > _stage; srbEvent = srb > _srb;
            }
            _epoch = epoch; _stage = stage; _srb = srb;
        }
    }

    public sealed class MissionSummary : Control
    {
        private const int NormalAnnunciatorHeight = 180;
        private const int CompactAnnunciatorHeight = 140;
        private const int CompactHostHeightBreakpoint = 1050;

        private const int SasTelemetryPort = 5126;
        private const string SasProtocolId = "KMCSAS1";
        private const double TimedEventSeconds = 5.0;

        private sealed class SasStateReceiver :
            IDisposable
        {
            private readonly object _syncRoot =
                new object();

            private UdpClient _client;
            private bool _disposed;
            private bool _sasEnabled;
            private DateTime _lastReceivedUtc =
                DateTime.MinValue;

            public void Start()
            {
                if (_client != null)
                {
                    return;
                }

                try
                {
                    _client =
                        new UdpClient(
                            SasTelemetryPort);

                    BeginReceive();
                }
                catch
                {
                    Dispose();
                }
            }

            public bool IsSasEnabled
            {
                get
                {
                    lock (_syncRoot)
                    {
                        return
                            DateTime.UtcNow -
                                _lastReceivedUtc <
                            TimeSpan.FromSeconds(
                                2.0) &&
                            _sasEnabled;
                    }
                }
            }

            public bool IsEnabledSince(DateTime since)
            {
                lock (_syncRoot)
                {
                    return _lastReceivedUtc >= since && Fresh(_lastReceivedUtc, 2.0) && _sasEnabled;
                }
            }

            private void BeginReceive()
            {
                UdpClient client =
                    _client;

                if (client == null ||
                    _disposed)
                {
                    return;
                }

                try
                {
                    client.BeginReceive(
                        OnReceive,
                        client);
                }
                catch
                {
                    // Receiver shutdown or socket disposal.
                }
            }

            private void OnReceive(
                IAsyncResult result)
            {
                UdpClient client =
                    result.AsyncState as UdpClient;

                if (client == null ||
                    _disposed)
                {
                    return;
                }

                try
                {
                    IPEndPoint endpoint =
                        new IPEndPoint(
                            IPAddress.Loopback,
                            0);

                    byte[] payload =
                        client.EndReceive(
                            result,
                            ref endpoint);

                    string message =
                        Encoding.UTF8.GetString(
                            payload);

                    string[] parts =
                        message.Split('|');

                    if (parts.Length == 2 &&
                        string.Equals(
                            parts[0],
                            SasProtocolId,
                            StringComparison.Ordinal))
                    {
                        bool enabled =
                            parts[1] == "1";

                        lock (_syncRoot)
                        {
                            _sasEnabled =
                                enabled;

                            _lastReceivedUtc =
                                DateTime.UtcNow;
                        }
                    }
                }
                catch
                {
                    // Ignore malformed packets and shutdown races.
                }
                finally
                {
                    BeginReceive();
                }
            }

            public void Dispose()
            {
                _disposed =
                    true;

                UdpClient client =
                    _client;

                _client =
                    null;

                if (client != null)
                {
                    try
                    {
                        client.Close();
                    }
                    catch
                    {
                    }
                }
            }
        }

        private sealed class SystemsStateSnapshot
        {
            public bool Online { get; set; }
            public double ElectricChargeAmount { get; set; }
            public double ElectricChargeCapacity { get; set; }
            public double MaximumThermalRatio { get; set; }
            public bool Docked { get; set; }

            public double ElectricChargeFraction
            {
                get
                {
                    if (ElectricChargeCapacity <= 0.0001)
                    {
                        return 1.0;
                    }

                    return Math.Max(
                        0.0,
                        Math.Min(
                            1.0,
                            ElectricChargeAmount /
                            ElectricChargeCapacity));
                }
            }
        }

        // ECI 1.0.1: use the existing parsed systems sample; no second UDP listener.
        public Func<SystemsTelemetrySample> SystemsTelemetryProvider { get; set; }

        private SystemsStateSnapshot ReadSystemsState()
        {
            SystemsTelemetrySample sample = SystemsTelemetryProvider == null
                ? null : SystemsTelemetryProvider();
            if (sample == null) return new SystemsStateSnapshot();
            if (sample.EciEvidenceAvailable && !MatchesEciVessel(sample)) return new SystemsStateSnapshot();
            double age = (DateTime.UtcNow - sample.ReceivedUtc).TotalSeconds;
            if (age < 0.0 || age >= 2.0 || sample.ReceivedUtc < _sessionStartUtc) return new SystemsStateSnapshot();
            return new SystemsStateSnapshot
            {
                Online = true,
                ElectricChargeAmount = sample.ElectricChargeAmount,
                ElectricChargeCapacity = sample.ElectricChargeCapacity,
                MaximumThermalRatio = sample.MaximumThermalRatio,
                Docked = sample.IsDocked
            };
        }

        private enum LampColor
        {
            Blue,
            Green,
            Amber,
            Red
        }

        private sealed class LampDefinition
        {
            public LampDefinition(
                string id,
                string label,
                LampColor color)
            {
                Id = id;
                Label = label;
                Color = color;
            }

            public string Id { get; private set; }

            public string Label { get; private set; }

            public LampColor Color { get; private set; }

            public bool Active { get; set; }
        }

        private readonly Font _titleFont;
        private readonly Font _lampFont;
        private readonly Font[] _lampFallbackFonts;
        private readonly Font _smallFont;
        private readonly Timer _lampTestTimer;
        private readonly Timer _linkStateTimer;
        private readonly LampDefinition[] _lamps;
        private readonly SasStateReceiver _sasStateReceiver;


        private MissionTelemetry _telemetry;
        private DateTime _lastTelemetryUtc;

        private Rectangle _ackBounds;
        private Rectangle _lampTestBounds;
        private bool _lampTestActive;

        private bool _masterCautionLatched;
        private bool _masterWarningLatched;
        private bool _masterCautionAcknowledged;
        private bool _masterWarningAcknowledged;
        private readonly EciAlarmState _cautions = new EciAlarmState();
        private readonly EciAlarmState _warnings = new EciAlarmState();
        private string _vesselId = string.Empty;
        private string _vesselName = string.Empty;
        private double _lastMet = double.NaN;
        private DateTime _sessionStartUtc = DateTime.MinValue;
        private bool _hadLiveTelemetry;
        public event Action AlarmStateChanged;
        // Independent of display visibility and rendering suspension.
        public Action PollTelemetry { get; set; }
        public bool LinkOnline { get { return IsLampActive("comm.link_ok"); } }
        public IntegratedCautionWarningSnapshot IntegratedSnapshot { get; private set; }
        public bool WarningLatched { get { return _warnings.Latched; } }
        public bool CautionLatched { get { return _cautions.Latched; } }
        public bool WarningUnacknowledged { get { return _warnings.Unacknowledged; } }
        public bool CautionUnacknowledged { get { return _cautions.Unacknowledged; } }
        public bool AlarmFlashOn { get { return _alarmFlashOn; } }

        private bool _alarmFlashOn = true;

        private readonly EciSeparationTracker _separations = new EciSeparationTracker();
        private string _lastSeparationEpoch;

        private DateTime _stageSeparationUntilUtc =
            DateTime.MinValue;

        private DateTime _srbSeparationUntilUtc =
            DateTime.MinValue;

        public MissionSummary()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;

            BackColor =
                Color.FromArgb(
                    35,
                    40,
                    38);

            _titleFont =
                new Font(
                    "Consolas",
                    9.5f,
                    FontStyle.Bold);

            _lampFont = new Font("Consolas", 11f, FontStyle.Bold);
            _lampFallbackFonts = new[]
            {
                new Font("Consolas", 10f, FontStyle.Bold),
                new Font("Consolas", 9f, FontStyle.Bold),
                new Font("Consolas", 8f, FontStyle.Bold),
                new Font("Consolas", 7.5f, FontStyle.Bold)
            };

            _smallFont =
                new Font(
                    "Consolas",
                    7.5f,
                    FontStyle.Bold);

            _telemetry =
                new MissionTelemetry();

            _lastTelemetryUtc =
                DateTime.MinValue;

            _lamps =
                CreateLampDefinitions();

            _sasStateReceiver =
                new SasStateReceiver();

            _sasStateReceiver.Start();



            _lampTestTimer =
                new Timer
                {
                    Interval = 3000
                };

            _lampTestTimer.Tick +=
                OnLampTestTimerTick;

            _linkStateTimer =
                new Timer
                {
                    Interval = 500
                };

            _linkStateTimer.Tick +=
                OnLinkStateTimerTick;

            _linkStateTimer.Start();

            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.Selectable,
                true);

            TabStop = true;
            Cursor = Cursors.Hand;

            /*
             * Do not impose a vertical MinimumSize here. MainForm may assign a
             * compact row during resize; a fixed 180-pixel minimum would make
             * WinForms draw the control outside that row and clip its bottom.
             */
            MinimumSize =
                new Size(
                    320,
                    0);
        }

        protected override void OnParentChanged(
            EventArgs e)
        {
            TableLayoutPanel oldLayout =
                Parent as TableLayoutPanel;

            if (oldLayout != null)
            {
                oldLayout.SizeChanged -=
                    OnHostLayoutSizeChanged;
            }

            base.OnParentChanged(
                e);

            TableLayoutPanel layout =
                Parent as TableLayoutPanel;

            if (layout != null)
            {
                layout.SizeChanged -=
                    OnHostLayoutSizeChanged;

                layout.SizeChanged +=
                    OnHostLayoutSizeChanged;
            }

            QueueHostRowCorrection();
        }

        protected override void OnVisibleChanged(
            EventArgs e)
        {
            base.OnVisibleChanged(
                e);

            if (Visible)
            {
                QueueHostRowCorrection();
            }
        }

        protected override void OnSizeChanged(
            EventArgs e)
        {
            base.OnSizeChanged(
                e);

            Invalidate();
        }

        private void OnHostLayoutSizeChanged(
            object sender,
            EventArgs e)
        {
            /*
             * MainForm also updates the same row from its Resize event.
             * Queue this correction so it runs after MainForm completes that
             * layout pass rather than racing it synchronously.
             */
            QueueHostRowCorrection();
        }

        private void QueueHostRowCorrection()
        {
            if (!Visible ||
                IsDisposed ||
                Disposing ||
                !IsHandleCreated)
            {
                return;
            }

            BeginInvoke(
                new MethodInvoker(
                    EnsureHostRowHeight));
        }

        private void EnsureHostRowHeight()
        {
            if (!Visible ||
                IsDisposed ||
                Disposing)
            {
                return;
            }

            TableLayoutPanel layout =
                Parent as TableLayoutPanel;

            if (layout == null)
            {
                return;
            }

            Form hostForm =
                FindForm();

            int hostHeight =
                hostForm != null
                    ? hostForm.ClientSize.Height
                    : layout.ClientSize.Height;

            int requiredHeight =
                hostHeight <
                    CompactHostHeightBreakpoint
                    ? CompactAnnunciatorHeight
                    : NormalAnnunciatorHeight;

            TableLayoutPanelCellPosition position =
                layout.GetPositionFromControl(
                    this);

            if (position.Row < 0 ||
                position.Row >=
                    layout.RowStyles.Count)
            {
                return;
            }

            RowStyle row =
                layout.RowStyles[position.Row];

            if (row.SizeType !=
                    SizeType.Absolute ||
                Math.Abs(
                    row.Height -
                    requiredHeight) >
                    0.5f)
            {
                layout.SuspendLayout();

                try
                {
                    row.SizeType =
                        SizeType.Absolute;

                    row.Height =
                        requiredHeight;
                }
                finally
                {
                    layout.ResumeLayout(
                        performLayout: true);
                }
            }
        }

        public void UpdateTelemetry(MissionTelemetry telemetry)
        {
            UpdateTelemetry(telemetry, DateTime.UtcNow);
        }

        public void UpdateTelemetry(MissionTelemetry telemetry, DateTime receivedUtc)
        {
            if (telemetry == null || string.IsNullOrWhiteSpace(telemetry.VesselName)) return;
            if (!Fresh(receivedUtc, 2.0)) return;
            string id = ResolveVesselId(telemetry.VesselName);
            bool changed = _hadLiveTelemetry &&
                ((!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(_vesselId) && !SameVessel(id, _vesselId)) ||
                 ((string.IsNullOrEmpty(id) || string.IsNullOrEmpty(_vesselId)) && !string.Equals(_vesselName, telemetry.VesselName, StringComparison.Ordinal)) ||
                 (!double.IsNaN(_lastMet) && telemetry.MissionTime < _lastMet - 0.5));
            bool gap = !IsLinkOnline();
            if (!_hadLiveTelemetry || changed || gap)
            {
                ResetEvents();
                _sessionStartUtc = receivedUtc;
                if (changed) { _warnings.Reset(); _cautions.Reset(); _vesselId = string.Empty; }
            }
            if (!string.IsNullOrEmpty(id)) _vesselId = id;
            else if (changed) _vesselId = string.Empty;
            _vesselName = telemetry.VesselName;
            _lastMet = telemetry.MissionTime;
            _hadLiveTelemetry = true;
            _telemetry = telemetry;
            _lastTelemetryUtc = receivedUtc;
            EvaluateLiveIndicators();
            Invalidate();
        }

        private static bool Fresh(DateTime stamp, double seconds)
        {
            return EciIndicatorRules.IsFresh(stamp, DateTime.UtcNow, seconds);
        }
        private static bool SameVessel(string a, string b)
        {
            Guid ga, gb;
            if (Guid.TryParse(a, out ga) && Guid.TryParse(b, out gb)) return ga == gb;
            return !string.IsNullOrWhiteSpace(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
        private static string ResolveVesselId(string name)
        {
            OrbitMapPacket orbit; DateTime received;
            return OrbitMapSnapshotStore.TryGetLatest(out orbit, out received) && orbit != null &&
                Fresh(received, 4.0) && string.Equals(name, orbit.VesselName, StringComparison.Ordinal)
                ? orbit.VesselId : string.Empty;
        }
        private void ResetEvents()
        {
            _separations.Reset();
            _lastSeparationEpoch = null;
            _stageSeparationUntilUtc = DateTime.MinValue;
            _srbSeparationUntilUtc = DateTime.MinValue;
        }


        protected override void Dispose(
            bool disposing)
        {
            if (disposing)
            {
                _lampTestTimer.Stop();
                _lampTestTimer.Dispose();

                _linkStateTimer.Stop();
                _linkStateTimer.Dispose();

                _sasStateReceiver.Dispose();


                _titleFont.Dispose();
                _lampFont.Dispose();
                foreach (Font font in _lampFallbackFonts) font.Dispose();
                _smallFont.Dispose();
            }

            base.Dispose(
                disposing);
        }

        protected override void OnMouseDown(
            MouseEventArgs e)
        {
            base.OnMouseDown(e);

            Focus();

            if (_lampTestBounds.Contains(
                    e.Location))
            {
                StartLampTest();
                return;
            }

            if (_ackBounds.Contains(
                    e.Location))
            {
                AcknowledgeMasterAlarms();
                return;
            }
        }

        protected override void OnKeyDown(
            KeyEventArgs e)
        {
            base.OnKeyDown(e);

            if (e.KeyCode == Keys.T)
            {
                StartLampTest();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.A)
            {
                AcknowledgeMasterAlarms();
                e.Handled = true;
            }
        }

        protected override void OnPaint(
            PaintEventArgs e)
        {
            base.OnPaint(e);

            Graphics graphics =
                e.Graphics;

            GraphicsState savedState =
                graphics.Save();

            graphics.SetClip(
                ClientRectangle);

            graphics.SmoothingMode =
                SmoothingMode.AntiAlias;

            graphics.PixelOffsetMode =
                PixelOffsetMode.HighQuality;

            DrawPanelFrame(
                graphics);

            Rectangle inner =
                new Rectangle(
                    18,
                    9,
                    Math.Max(
                        1,
                        Width - 36),
                    Math.Max(
                        1,
                        Height - 18));

            DrawHeader(
                graphics,
                inner);

            Rectangle grid =
                new Rectangle(
                    inner.Left + 5,
                    inner.Top + 25,
                    Math.Max(
                        1,
                        inner.Width - 10),
                    Math.Max(
                        1,
                        inner.Height - 29));

            DrawLampGrid(
                graphics,
                grid);

            graphics.Restore(
                savedState);
        }

        private void DrawPanelFrame(
            Graphics graphics)
        {
            Rectangle bounds =
                new Rectangle(
                    0,
                    0,
                    Math.Max(
                        1,
                        Width - 1),
                    Math.Max(
                        1,
                        Height - 1));

            using (LinearGradientBrush frame =
                new LinearGradientBrush(
                    bounds,
                    Color.FromArgb(
                        102,
                        106,
                        99),
                    Color.FromArgb(
                        35,
                        39,
                        36),
                    LinearGradientMode.Vertical))
            {
                graphics.FillRectangle(
                    frame,
                    bounds);
            }

            using (Pen dark =
                new Pen(
                    Color.FromArgb(
                        14,
                        17,
                        15),
                    2.0f))
            using (Pen highlight =
                new Pen(
                    Color.FromArgb(
                        145,
                        150,
                        140),
                    1.0f))
            {
                graphics.DrawRectangle(
                    dark,
                    bounds);

                graphics.DrawLine(
                    highlight,
                    3,
                    3,
                    Width - 4,
                    3);

                graphics.DrawLine(
                    highlight,
                    3,
                    3,
                    3,
                    Height - 4);
            }

            DrawFastener(
                graphics,
                7,
                7);

            DrawFastener(
                graphics,
                Width - 15,
                7);

            DrawFastener(
                graphics,
                7,
                Height - 15);

            DrawFastener(
                graphics,
                Width - 15,
                Height - 15);
        }

        private void DrawHeader(
            Graphics graphics,
            Rectangle inner)
        {
            Rectangle title =
                new Rectangle(
                    inner.Left + 4,
                    inner.Top,
                    310,
                    21);

            int buttonWidth =
                Math.Max(
                    72,
                    Math.Min(
                        104,
                        inner.Width / 12));

            _lampTestBounds =
                new Rectangle(
                    inner.Right - buttonWidth,
                    inner.Top,
                    buttonWidth,
                    20);

            _ackBounds =
                new Rectangle(
                    _lampTestBounds.Left -
                    buttonWidth -
                    7,
                    inner.Top,
                    buttonWidth,
                    20);

            Rectangle status =
                new Rectangle(
                    title.Right + 8,
                    inner.Top,
                    Math.Max(
                        1,
                        _ackBounds.Left -
                        title.Right -
                        14),
                    20);

            TextRenderer.DrawText(
                graphics,
                "EVENT / CAUTION INDICATOR",
                _titleFont,
                title,
                Color.FromArgb(
                    205,
                    240,
                    245),
                TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding);

            TextRenderer.DrawText(
                graphics,
                _lampTestActive
                    ? "LAMP TEST ACTIVE"
                    : GetPanelStatusText(),
                _smallFont,
                status,
                _lampTestActive
                    ? Color.FromArgb(
                        255,
                        215,
                        70)
                    : Color.FromArgb(
                        135,
                        175,
                        185),
                TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding |
                TextFormatFlags.EndEllipsis);

            DrawControlButton(
                graphics,
                _ackBounds,
                "ACK",
                HasUnacknowledgedMasterAlarm());

            DrawControlButton(
                graphics,
                _lampTestBounds,
                "LAMP TEST",
                _lampTestActive);
        }

        private void DrawLampGrid(
            Graphics graphics,
            Rectangle bounds)
        {
            const int columns = 12;
            const int rows = 2;
            const int gap = 3;

            int availableWidth =
                Math.Max(
                    columns,
                    bounds.Width -
                    gap *
                    (columns - 1));

            int availableHeight =
                Math.Max(
                    rows,
                    bounds.Height -
                    gap *
                    (rows - 1));

            int cellWidth =
                Math.Max(
                    1,
                    availableWidth /
                    columns);

            int cellHeight =
                Math.Max(
                    1,
                    availableHeight /
                    rows);

            for (int index = 0;
                 index < _lamps.Length;
                 index++)
            {
                int row =
                    index /
                    columns;

                int column =
                    index %
                    columns;

                Rectangle lamp =
                    new Rectangle(
                        bounds.Left +
                        column *
                        (cellWidth + gap),
                        bounds.Top +
                        row *
                        (cellHeight + gap),
                        cellWidth,
                        cellHeight);

                DrawLamp(
                    graphics,
                    lamp,
                    _lamps[index],
                    _lampTestActive ||
                    ShouldIlluminateLamp(
                        _lamps[index]));
            }
        }

        private void DrawLamp(
            Graphics graphics,
            Rectangle bounds,
            LampDefinition lamp,
            bool illuminated)
        {
            if (bounds.Width < 8 ||
                bounds.Height < 8)
            {
                return;
            }

            Color active =
                GetLampColor(
                    lamp.Color);

            int bezelRadius =
                Math.Max(
                    2,
                    Math.Min(
                        7,
                        bounds.Height / 8));

            Rectangle shadowBounds =
                new Rectangle(
                    bounds.Left + 2,
                    bounds.Top + 3,
                    Math.Max(
                        1,
                        bounds.Width - 2),
                    Math.Max(
                        1,
                        bounds.Height - 2));

            Rectangle bezelBounds =
                Rectangle.Inflate(
                    bounds,
                    -1,
                    -1);

            Rectangle innerBezel =
                Rectangle.Inflate(
                    bezelBounds,
                    -2,
                    -2);

            Rectangle lensBounds =
                Rectangle.Inflate(
                    innerBezel,
                    -3,
                    -3);

            int lensRadius =
                Math.Max(
                    2,
                    bezelRadius - 2);

            using (GraphicsPath shadowPath =
                CreateRoundedRectanglePath(
                    shadowBounds,
                    bezelRadius))
            using (SolidBrush shadow =
                new SolidBrush(
                    Color.FromArgb(
                        105,
                        0,
                        0,
                        0)))
            {
                graphics.FillPath(
                    shadow,
                    shadowPath);
            }

            using (GraphicsPath bezelPath =
                CreateRoundedRectanglePath(
                    bezelBounds,
                    bezelRadius))
            using (LinearGradientBrush bezelBrush =
                new LinearGradientBrush(
                    bezelBounds,
                    Color.FromArgb(
                        104,
                        101,
                        88),
                    Color.FromArgb(
                        25,
                        24,
                        21),
                    LinearGradientMode.Vertical))
            using (Pen bezelOutline =
                new Pen(
                    Color.FromArgb(
                        10,
                        10,
                        9),
                    1.4f))
            {
                graphics.FillPath(
                    bezelBrush,
                    bezelPath);

                graphics.DrawPath(
                    bezelOutline,
                    bezelPath);
            }

            using (GraphicsPath innerPath =
                CreateRoundedRectanglePath(
                    innerBezel,
                    Math.Max(
                        2,
                        bezelRadius - 1)))
            using (LinearGradientBrush innerBrush =
                new LinearGradientBrush(
                    innerBezel,
                    Color.FromArgb(
                        18,
                        18,
                        16),
                    Color.FromArgb(
                        52,
                        50,
                        43),
                    LinearGradientMode.Vertical))
            using (Pen innerOutline =
                new Pen(
                    Color.FromArgb(
                        126,
                        119,
                        98),
                    0.8f))
            {
                graphics.FillPath(
                    innerBrush,
                    innerPath);

                graphics.DrawPath(
                    innerOutline,
                    innerPath);
            }

            Color lensTop;
            Color lensMiddle;
            Color lensBottom;

            if (illuminated)
            {
                lensTop =
                    Darken(
                        active,
                        0.30);

                lensMiddle =
                    Lighten(
                        active,
                        0.18);

                lensBottom =
                    Darken(
                        active,
                        0.12);
            }
            else
            {
                lensTop =
                    Color.FromArgb(
                        24,
                        24,
                        20);

                lensMiddle =
                    Color.FromArgb(
                        38,
                        37,
                        31);

                lensBottom =
                    Color.FromArgb(
                        13,
                        13,
                        11);
            }

            using (GraphicsPath lensPath =
                CreateRoundedRectanglePath(
                    lensBounds,
                    lensRadius))
            using (LinearGradientBrush lensBrush =
                new LinearGradientBrush(
                    lensBounds,
                    lensTop,
                    lensBottom,
                    LinearGradientMode.Vertical))
            {
                ColorBlend blend =
                    new ColorBlend
                    {
                        Colors =
                            new[]
                            {
                                lensTop,
                                lensMiddle,
                                lensBottom
                            },

                        Positions =
                            new[]
                            {
                                0.0f,
                                0.55f,
                                1.0f
                            }
                    };

                lensBrush.InterpolationColors =
                    blend;

                graphics.FillPath(
                    lensBrush,
                    lensPath);

                if (illuminated)
                {
                    using (PathGradientBrush glow =
                        new PathGradientBrush(
                            lensPath))
                    {
                        glow.CenterColor =
                            Color.FromArgb(
                                100,
                                Lighten(
                                    active,
                                    0.40));

                        glow.SurroundColors =
                            new[]
                            {
                                Color.FromArgb(
                                    0,
                                    active)
                            };

                        graphics.FillPath(
                            glow,
                            lensPath);
                    }
                }

                DrawDiffusedLensTexture(
                    graphics,
                    lensPath,
                    lensBounds,
                    illuminated
                        ? active
                        : Color.FromArgb(
                            72,
                            66,
                            52));

                using (Pen lensOutline =
                    new Pen(
                        illuminated
                            ? Lighten(
                                active,
                                0.30)
                            : Color.FromArgb(
                                74,
                                70,
                                59),
                        1.0f))
                {
                    graphics.DrawPath(
                        lensOutline,
                        lensPath);
                }

                using (Pen upperReflection =
                    new Pen(
                        Color.FromArgb(
                            illuminated
                                ? 88
                                : 35,
                            255,
                            245,
                            215),
                        1.0f))
                {
                    int reflectionY =
                        lensBounds.Top + 2;

                    graphics.DrawLine(
                        upperReflection,
                        lensBounds.Left +
                            lensRadius,
                        reflectionY,
                        lensBounds.Right -
                            lensRadius,
                        reflectionY);
                }
            }

            Color textColor;

            if (!illuminated)
            {
                textColor =
                    Color.FromArgb(
                        111,
                        101,
                        77);
            }
            else if (lamp.Color ==
                     LampColor.Blue)
            {
                textColor =
                    Color.FromArgb(
                        238,
                        236,
                        213);
            }
            else
            {
                textColor =
                    Color.FromArgb(
                        24,
                        21,
                        14);
            }

            Rectangle textBounds =
                new Rectangle(
                    lensBounds.Left + 3,
                    lensBounds.Top + 2,
                    Math.Max(
                        1,
                        lensBounds.Width - 6),
                    Math.Max(
                        1,
                        lensBounds.Height - 4));

            TextRenderer.DrawText(
                graphics,
                lamp.Label,
                SelectLampFont(graphics, lamp.Label, textBounds),
                textBounds,
                textColor,
                TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.WordBreak |
                TextFormatFlags.NoPadding |
                TextFormatFlags.EndEllipsis);
        }

        private Font SelectLampFont(Graphics graphics, string label, Rectangle bounds)
        {
            if (LampTextFits(graphics, label, bounds, _lampFont)) return _lampFont;
            foreach (Font font in _lampFallbackFonts)
                if (LampTextFits(graphics, label, bounds, font)) return font;
            return _lampFallbackFonts[_lampFallbackFonts.Length - 1];
        }

        private static bool LampTextFits(Graphics graphics, string label, Rectangle bounds, Font font)
        {
            string[] lines = label.Split('\n');
            int height = 0;
            foreach (string line in lines)
            {
                Size measured = TextRenderer.MeasureText(graphics, line, font,
                    new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                if (measured.Width > bounds.Width) return false;
                height += measured.Height;
            }
            return height <= bounds.Height;
        }

        private static void DrawDiffusedLensTexture(
            Graphics graphics,
            GraphicsPath lensPath,
            Rectangle lensBounds,
            Color color)
        {
            GraphicsState state =
                graphics.Save();

            graphics.SetClip(
                lensPath);

            using (Pen vertical =
                new Pen(
                    Color.FromArgb(
                        33,
                        color),
                    1.0f))
            using (Pen horizontal =
                new Pen(
                    Color.FromArgb(
                        24,
                        0,
                        0,
                        0),
                    1.0f))
            {
                for (int x =
                        lensBounds.Left + 2;
                     x <
                        lensBounds.Right;
                     x += 3)
                {
                    graphics.DrawLine(
                        vertical,
                        x,
                        lensBounds.Top + 1,
                        x,
                        lensBounds.Bottom - 1);
                }

                for (int y =
                        lensBounds.Top + 3;
                     y <
                        lensBounds.Bottom;
                     y += 4)
                {
                    graphics.DrawLine(
                        horizontal,
                        lensBounds.Left + 1,
                        y,
                        lensBounds.Right - 1,
                        y);
                }
            }

            graphics.Restore(
                state);
        }

        private static GraphicsPath
            CreateRoundedRectanglePath(
                Rectangle bounds,
                int radius)
        {
            GraphicsPath path =
                new GraphicsPath();

            radius =
                Math.Max(
                    1,
                    Math.Min(
                        radius,
                        Math.Min(
                            bounds.Width,
                            bounds.Height) /
                        2));

            int diameter =
                radius * 2;

            Rectangle arc =
                new Rectangle(
                    bounds.Left,
                    bounds.Top,
                    diameter,
                    diameter);

            path.AddArc(
                arc,
                180,
                90);

            arc.X =
                bounds.Right -
                diameter;

            path.AddArc(
                arc,
                270,
                90);

            arc.Y =
                bounds.Bottom -
                diameter;

            path.AddArc(
                arc,
                0,
                90);

            arc.X =
                bounds.Left;

            path.AddArc(
                arc,
                90,
                90);

            path.CloseFigure();

            return path;
        }

        private void DrawControlButton(
            Graphics graphics,
            Rectangle bounds,
            string text,
            bool active)
        {
            Color accent =
                active
                    ? Color.FromArgb(
                        255,
                        210,
                        55)
                    : Color.FromArgb(
                        125,
                        160,
                        165);

            using (LinearGradientBrush brush =
                new LinearGradientBrush(
                    bounds,
                    active
                        ? Color.FromArgb(
                            125,
                            105,
                            24)
                        : Color.FromArgb(
                            58,
                            63,
                            59),
                    Color.FromArgb(
                        22,
                        25,
                        23),
                    LinearGradientMode.Vertical))
            using (Pen pen =
                new Pen(
                    accent,
                    1.0f))
            {
                graphics.FillRectangle(
                    brush,
                    bounds);

                graphics.DrawRectangle(
                    pen,
                    bounds);
            }

            TextRenderer.DrawText(
                graphics,
                text,
                _smallFont,
                bounds,
                accent,
                TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding);
        }

        private void OnLinkStateTimerTick(object sender, EventArgs e)
        {
            if (PollTelemetry != null) PollTelemetry();
            _alarmFlashOn = !_alarmFlashOn;
            EvaluateLiveIndicators();
            Invalidate();
        }

        private void EvaluateLiveIndicators()
        {
            ClearLiveIndicators();
            EvaluateLinkIndicators();
            if (IsLinkOnline())
            {
                EvaluateFlightPhaseIndicators();
                EvaluatePropulsionIndicators();
                UpdateTimedMissionEvents();
                EvaluateTimedEventIndicators();
                EvaluateGuidanceIndicators();
                EvaluateResourceIndicators();
                EvaluateLoadIndicators();
                EvaluateSystemsIndicators();
                EvaluateAbortRecommendation();
            }
            else ResetEvents();
            EvaluateMasterIndicators();
        }

        private void EvaluateLinkIndicators()
        {
            bool linkOnline =
                IsLinkOnline();

            SetLampActive(
                "comm.link_ok",
                linkOnline);

            SetLampActive(
                "comm.link_lost",
                _hadLiveTelemetry && !linkOnline);
        }

        private bool MatchesEciVessel(SystemsTelemetrySample sample)
        {
            return sample != null && sample.EciEvidenceAvailable &&
                string.Equals(sample.EciVesselName, _vesselName, StringComparison.Ordinal) &&
                (string.IsNullOrEmpty(_vesselId) || SameVessel(sample.EciVesselId, _vesselId));
        }

        private SystemsTelemetrySample ReadEciEvidence()
        {
            var sample = SystemsTelemetryProvider == null ? null : SystemsTelemetryProvider();
            return MatchesEciVessel(sample) && Fresh(sample.ReceivedUtc, 2.0) &&
                sample.ReceivedUtc >= _sessionStartUtc ? sample : null;
        }

        private void UpdateTimedMissionEvents()
        {
            var sample = ReadEciEvidence();
            // A brief auxiliary-channel outage must not truncate an already
            // confirmed five-second event. Rebaseline counters on recovery.
            if (sample == null) { _separations.Reset(); return; }
            if (_lastSeparationEpoch != null && _lastSeparationEpoch != sample.EciEpoch) ResetEvents();
            _lastSeparationEpoch = sample.EciEpoch;
            bool stageEvent, srbEvent;
            _separations.Update(sample.EciEpoch, sample.EciStageSeparations, sample.EciSrbSeparations, out stageEvent, out srbEvent);
            if (stageEvent) _stageSeparationUntilUtc = DateTime.UtcNow.AddSeconds(TimedEventSeconds);
            if (srbEvent) _srbSeparationUntilUtc = DateTime.UtcNow.AddSeconds(TimedEventSeconds);
        }

        private void EvaluateTimedEventIndicators()
        {
            DateTime nowUtc =
                DateTime.UtcNow;

            SetLampActive(
                "prop.stage_separation",
                IsTimedEventActive(
                    _stageSeparationUntilUtc,
                    nowUtc));

            SetLampActive(
                "prop.srb_separation",
                IsTimedEventActive(
                    _srbSeparationUntilUtc,
                    nowUtc));
        }

        private void EvaluateGuidanceIndicators()
        {
            SetLampActive(
                "guidance.sas",
                _sasStateReceiver.IsEnabledSince(_sessionStartUtc));
        }

        private static bool IsTimedEventActive(
            DateTime untilUtc)
        {
            return IsTimedEventActive(
                untilUtc,
                DateTime.UtcNow);
        }

        private static bool IsTimedEventActive(
            DateTime untilUtc,
            DateTime nowUtc)
        {
            return
                untilUtc !=
                    DateTime.MinValue &&
                nowUtc <
                    untilUtc;
        }

        private void EvaluateFlightPhaseIndicators()
        {
            var sample = ReadEciEvidence();
            string phase = sample == null ? string.Empty : EciIndicatorRules.FlightPhase(sample.EciSituation, _telemetry.VerticalSpeed);
            foreach (string id in new[] { "phase.landed", "phase.orbit", "phase.ascent", "phase.descent" })
                SetLampActive(id, id == phase);
        }

        private void EvaluatePropulsionIndicators()
        {
            DateTime received;
            var engines = EngineStateTelemetryStore.GetSnapshot(out received);
            bool ignition = false, main = false, flameout = false, srb = false;
            if (Fresh(received, 2.0) && received >= _sessionStartUtc)
            {
                foreach (var engine in engines.Values)
                {
                    if (engine == null) continue;
                    bool producing = engine.OperatingState == EngineOperatingState.Producing && engine.CurrentThrust > 0.01;
                    if (engine.IsSolidBooster) { srb |= producing; continue; }
                    ignition |= engine.OperatingState == EngineOperatingState.Ignited || producing;
                    main |= producing;
                    flameout |= engine.OperatingState == EngineOperatingState.Flameout;
                }
            }
            // No aggregate fallback: it cannot distinguish liquid engines from solid boosters.
            SetLampActive("prop.engine_ignition", ignition);
            SetLampActive("prop.main_engine", main);
            SetLampActive("prop.srb_burn", srb);
            SetLampActive("prop.flameout", flameout);
            AnalysisPipelineResult result;
            bool fault = false;
            if (EngineeringSnapshotStore.TryGetLatest(out result) && result != null && result.Snapshot != null)
            {
                var snapshot = result.Snapshot;
                if (snapshot.Vessel != null && SameVessel(snapshot.Vessel.VesselId, _vesselId) &&
                    Fresh(snapshot.GeneratedUtc, 4.0) && snapshot.GeneratedUtc >= _sessionStartUtc && snapshot.Propulsion != null)
                    fault = EciIndicatorRules.HasEquipmentFault(snapshot.Propulsion.Status);
            }
            SetLampActive("prop.engine_fault", fault);
        }

        private void EvaluateSystemsIndicators()
        {
            SystemsStateSnapshot systems =
                ReadSystemsState();

            SetLampActive(
                "power.low",
                systems.Online &&
                systems.ElectricChargeCapacity > 0.0001 &&
                systems.ElectricChargeFraction <= 0.15);

            SetLampActive(
                "flight.heat",
                systems.Online &&
                systems.MaximumThermalRatio >= 0.90);

            SetLampActive(
                "vessel.docked",
                systems.Docked);
        }

        private void EvaluateAbortRecommendation()
        {
            /*
             * ABORT REQ is intentionally disabled.
             *
             * Mission intent is not yet available to KMC, so a generic abort
             * recommendation can be misleading for suborbital, atmospheric,
             * test, or intentionally non-orbital vehicles. The lamp remains
             * installed and participates in LAMP TEST, but runtime telemetry
             * cannot illuminate it until a future mission-profile system is
             * introduced.
             */
            SetLampActive(
                "flight.abort",
                false);
        }

        private void EvaluateResourceIndicators()
        {
            SetLampActive(
                "resource.low_lf",
                IsLowResource(
                    _telemetry.StageLiquidFuelAmount,
                    _telemetry.StageLiquidFuelCapacity));

            SetLampActive(
                "resource.low_ox",
                IsLowResource(
                    _telemetry.StageOxidizerAmount,
                    _telemetry.StageOxidizerCapacity));

            SetLampActive(
                "resource.low_mono",
                IsLowResource(
                    _telemetry.TotalMonopropellantAmount,
                    _telemetry.TotalMonopropellantCapacity));
        }

        private void EvaluateLoadIndicators()
        {
            SetLampActive(
                "flight.gforce",
                _telemetry.GForce >= 5.0);
        }

        private void EvaluateMasterIndicators()
        {
            var warnings = new List<string>();
            var cautions = new List<string>();
            foreach (string id in new[] { "prop.engine_fault", "comm.link_lost", "prop.flameout", "flight.heat" })
                if (IsLampActive(id)) warnings.Add("native:" + id);
            foreach (string id in new[] { "resource.low_lf", "resource.low_ox", "resource.low_mono", "flight.gforce", "power.low" })
                if (IsLampActive(id)) cautions.Add("native:" + id);
            AnalysisPipelineResult result;
            SpacecraftSystemsModel systems = null;
            if (IsLinkOnline() && EngineeringSnapshotStore.TryGetLatest(out result) && result != null &&
                result.Snapshot != null && result.Snapshot.SpacecraftSystems != null)
            {
                var candidate = result.Snapshot.SpacecraftSystems;
                if (Fresh(candidate.GeneratedUtc, 4.0) && candidate.GeneratedUtc >= _sessionStartUtc &&
                    SameVessel(candidate.VesselId, _vesselId)) systems = candidate;
            }
            IntegratedSnapshot = IntegratedCautionWarningAnalyzer.Build(systems);
            foreach (IntegratedAlertItem item in IntegratedSnapshot.Alerts)
            {
                if (item == null || string.IsNullOrEmpty(item.AlertId)) continue;
                if (item.Severity == IntegratedAlertSeverity.Warning) warnings.Add("system:" + item.AlertId);
                else if (item.Severity == IntegratedAlertSeverity.Caution) cautions.Add("system:" + item.AlertId);
            }
            bool newWarning = _warnings.Update(warnings);
            bool newCaution = _cautions.Update(cautions);
            if (newWarning || newCaution) _alarmFlashOn = true;
            PublishMasterState();
        }

        public void AcknowledgeMasterAlarms()
        {
            EvaluateLiveIndicators();
            _warnings.Acknowledge();
            _cautions.Acknowledge();
            PublishMasterState();
            Invalidate();
        }

        private void PublishMasterState()
        {
            _masterWarningLatched = _warnings.Latched;
            _masterCautionLatched = _cautions.Latched;
            _masterWarningAcknowledged = _warnings.Latched && !_warnings.Unacknowledged;
            _masterCautionAcknowledged = _cautions.Latched && !_cautions.Unacknowledged;
            SetLampActive("master.warning", _masterWarningLatched);
            SetLampActive("master.caution", _masterCautionLatched);
            if (AlarmStateChanged != null) AlarmStateChanged();
        }

        private bool HasUnacknowledgedMasterAlarm()
        {
            return
                (_masterWarningLatched &&
                 !_masterWarningAcknowledged) ||
                (_masterCautionLatched &&
                 !_masterCautionAcknowledged);
        }

        private bool ShouldIlluminateLamp(
            LampDefinition lamp)
        {
            if (lamp == null ||
                !lamp.Active)
            {
                return false;
            }

            if (string.Equals(
                    lamp.Id,
                    "master.warning",
                    StringComparison.Ordinal))
            {
                return
                    _masterWarningAcknowledged ||
                    _alarmFlashOn;
            }

            if (string.Equals(
                    lamp.Id,
                    "master.caution",
                    StringComparison.Ordinal))
            {
                return
                    _masterCautionAcknowledged ||
                    _alarmFlashOn;
            }

            return true;
        }

        private void ClearLiveIndicators()
        {
            for (int index = 0;
                 index < _lamps.Length;
                 index++)
            {
                _lamps[index].Active =
                    false;
            }
        }

        private bool IsLinkOnline()
        {
            return Fresh(_lastTelemetryUtc, 2.0);
        }

        private static bool IsLowResource(double amount, double capacity)
        {
            return EciIndicatorRules.IsLowResource(amount, capacity);
        }

        private void SetLampActive(
            string id,
            bool active)
        {
            for (int index = 0;
                 index < _lamps.Length;
                 index++)
            {
                if (string.Equals(
                        _lamps[index].Id,
                        id,
                        StringComparison.Ordinal))
                {
                    _lamps[index].Active =
                        active;

                    return;
                }
            }
        }

        private bool IsLampActive(
            string id)
        {
            for (int index = 0;
                 index < _lamps.Length;
                 index++)
            {
                if (string.Equals(
                        _lamps[index].Id,
                        id,
                        StringComparison.Ordinal))
                {
                    return
                        _lamps[index].Active;
                }
            }

            return false;
        }

        private string GetPanelStatusText()
        {
            int activeCount =
                0;

            for (int index = 0;
                 index < _lamps.Length;
                 index++)
            {
                if (_lamps[index].Active)
                {
                    activeCount++;
                }
            }

            int unacknowledgedCount =
                0;

            if (_masterWarningLatched &&
                !_masterWarningAcknowledged)
            {
                unacknowledgedCount++;
            }

            if (_masterCautionLatched &&
                !_masterCautionAcknowledged)
            {
                unacknowledgedCount++;
            }

            return
                activeCount.ToString("00") +
                " ACTIVE  •  " +
                unacknowledgedCount.ToString("00") +
                " UNACK";
        }

        private void StartLampTest()
        {
            _lampTestActive = true;

            _lampTestTimer.Stop();
            _lampTestTimer.Start();

            Invalidate();
        }

        private void OnLampTestTimerTick(
            object sender,
            EventArgs e)
        {
            _lampTestTimer.Stop();

            _lampTestActive = false;

            Invalidate();
        }

        private static LampDefinition[]
            CreateLampDefinitions()
        {
            return new[]
            {
                new LampDefinition(
                    "master.caution",
                    "MASTER\nCAUTION",
                    LampColor.Amber),
                new LampDefinition(
                    "master.warning",
                    "MASTER\nWARNING",
                    LampColor.Red),
                new LampDefinition(
                    "prop.engine_fault",
                    "ENGINE\nFAULT",
                    LampColor.Red),
                new LampDefinition(
                    "power.low",
                    "LOW\nPOWER",
                    LampColor.Amber),
                new LampDefinition(
                    "comm.link_lost",
                    "LINK\nLOST",
                    LampColor.Red),
                new LampDefinition(
                    "flight.abort",
                    "ABORT\nREQ",
                    LampColor.Red),
                new LampDefinition(
                    "phase.ascent",
                    "ASCENT",
                    LampColor.Blue),
                new LampDefinition(
                    "phase.orbit",
                    "ORBIT",
                    LampColor.Blue),
                new LampDefinition(
                    "phase.descent",
                    "DESCENT",
                    LampColor.Blue),
                new LampDefinition(
                    "phase.landed",
                    "LANDED",
                    LampColor.Green),
                new LampDefinition(
                    "vessel.docked",
                    "DOCKED",
                    LampColor.Green),
                new LampDefinition(
                    "comm.link_ok",
                    "LINK\nOK",
                    LampColor.Green),

                new LampDefinition(
                    "prop.engine_ignition",
                    "ENG\nIGN",
                    LampColor.Blue),
                new LampDefinition(
                    "prop.main_engine",
                    "MAIN\nENG",
                    LampColor.Green),
                new LampDefinition(
                    "prop.srb_burn",
                    "SRB\nBURN",
                    LampColor.Amber),
                new LampDefinition(
                    "prop.srb_separation",
                    "SRB\nSEP",
                    LampColor.Green),
                new LampDefinition(
                    "prop.stage_separation",
                    "STAGE\nSEP",
                    LampColor.Green),
                new LampDefinition(
                    "prop.flameout",
                    "FLAMEOUT",
                    LampColor.Red),
                new LampDefinition(
                    "resource.low_lf",
                    "LOW LF",
                    LampColor.Amber),
                new LampDefinition(
                    "resource.low_ox",
                    "LOW OX",
                    LampColor.Amber),
                new LampDefinition(
                    "resource.low_mono",
                    "LOW\nMONO",
                    LampColor.Amber),
                new LampDefinition(
                    "flight.heat",
                    "HEAT\nHIGH",
                    LampColor.Red),
                new LampDefinition(
                    "flight.gforce",
                    "G FORCE",
                    LampColor.Amber),
                new LampDefinition(
                    "guidance.sas",
                    "SAS ON",
                    LampColor.Blue)
            };
        }

        private static Color GetLampColor(
            LampColor color)
        {
            switch (color)
            {
                case LampColor.Blue:
                    return Color.FromArgb(
                        58,
                        88,
                        160);

                case LampColor.Green:
                    return Color.FromArgb(
                        126,
                        176,
                        55);

                case LampColor.Amber:
                    return Color.FromArgb(
                        224,
                        151,
                        28);

                case LampColor.Red:
                    return Color.FromArgb(
                        206,
                        57,
                        35);

                default:
                    return Color.White;
            }
        }

        private static Color GetReadableTextColor(
            LampColor color)
        {
            switch (color)
            {
                case LampColor.Blue:
                case LampColor.Red:
                    return Color.White;

                default:
                    return Color.FromArgb(
                        12,
                        16,
                        13);
            }
        }

        private static Color Lighten(
            Color color,
            double amount)
        {
            amount =
                Math.Max(
                    0.0,
                    Math.Min(
                        1.0,
                        amount));

            return Color.FromArgb(
                color.A,
                color.R +
                (int)
                ((255 - color.R) *
                 amount),
                color.G +
                (int)
                ((255 - color.G) *
                 amount),
                color.B +
                (int)
                ((255 - color.B) *
                 amount));
        }

        private static Color Darken(
            Color color,
            double amount)
        {
            amount =
                Math.Max(
                    0.0,
                    Math.Min(
                        1.0,
                        amount));

            return Color.FromArgb(
                color.A,
                (int)
                (color.R *
                 (1.0 - amount)),
                (int)
                (color.G *
                 (1.0 - amount)),
                (int)
                (color.B *
                 (1.0 - amount)));
        }

        private static void DrawFastener(
            Graphics graphics,
            int x,
            int y)
        {
            Rectangle bounds =
                new Rectangle(
                    x,
                    y,
                    8,
                    8);

            using (LinearGradientBrush brush =
                new LinearGradientBrush(
                    bounds,
                    Color.FromArgb(
                        170,
                        174,
                        164),
                    Color.FromArgb(
                        45,
                        48,
                        44),
                    LinearGradientMode.Vertical))
            using (Pen outline =
                new Pen(
                    Color.FromArgb(
                        18,
                        20,
                        18)))
            using (Pen slot =
                new Pen(
                    Color.FromArgb(
                        35,
                        37,
                        34)))
            {
                graphics.FillEllipse(
                    brush,
                    bounds);

                graphics.DrawEllipse(
                    outline,
                    bounds);

                graphics.DrawLine(
                    slot,
                    x + 2,
                    y + 6,
                    x + 6,
                    y + 2);
            }
        }
    }
}
