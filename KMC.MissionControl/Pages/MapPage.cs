using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using KMC.MissionControl.Models;
using KMC.MissionControl.Engineering;
using KMC.MissionControl.Transport;
using KMC.MissionControl.Rendering;
using KMC.MissionControl.Rendering.OrbitMap;
using KMC.MissionControl.Telemetry;
using KMC.Shared;
using KMC.Engine.Navigation;
using KMC.Engine.Maneuver;
using KMC.MissionControl.Navigation;

namespace KMC.MissionControl.Pages
{
    public sealed class MapPage : IMissionPage, IMissionPageCanvasProvider, IMissionPagePointerInput
    {
        private readonly OrbitMapSceneCache _cache = new OrbitMapSceneCache();
        private readonly OrbitMapCamera _camera = new OrbitMapCamera();
        private readonly OrbitMapRenderer _renderer = new OrbitMapRenderer();
        private readonly List<Rectangle> _transferBodyButtons = new List<Rectangle>();
        private readonly List<string> _transferBodyNames = new List<string>();
        private Rectangle _viewport;
        private Rectangle _resetButton, _fitOrbitButton, _fitManeuverButton, _targetButton;
        private Rectangle _localTab, _transferTab;
        private Rectangle _createTransferNodeButton;
        private Rectangle _refineTransferNodeButton;
        private Rectangle _peMinus100Button;
        private Rectangle _peMinus10Button;
        private Rectangle _pePlus10Button;
        private Rectangle _pePlus100Button;
        private Rectangle _peAutoButton;
        private const int ButtonGap = 16;
        private const int ButtonHorizontalPadding = 14;
        private const int ButtonHeight = 24;
        private bool _dragging;
        private PointF _lastPointer;
        private bool _initialFitDone;
        private int _subpage;
        private string _selectedTransferBodyName = string.Empty;
        // NaN means AUTO. Manual values are altitude above the live target surface.
        private double _transferTargetPeriapsisAltitudeMeters = double.NaN;
        private ManeuverUplinkPacket _transferNodeCandidate;

        // 14.24.6 cached moon preview; no node authorization.
        private MoonTransferPlan _moonPreview;
        private string _moonPreviewKey = string.Empty;
        private string _moonPreviewStatus = "SELECT CALCULATE TO SEARCH";
        private Rectangle _moonCalculateButton = Rectangle.Empty;
        private Rectangle _coastAssessButton = Rectangle.Empty;
        private MoonCoastAssessment _coastAssessment;
        private string _coastAssessmentKey = string.Empty;
        private string _coastAssessmentStatus = "PRESS ASSESS COAST";
        private OrbitMapPacket _moonPreviewPacket;
        private OrbitMapPacket _moonSolvedPacket;
        private OrbitMapBody _moonPreviewDestination;
        private double _moonPreviewRadius = double.NaN;
        private volatile bool _moonPreviewRunning;
        private int _moonPreviewGeneration;
        private string _lastTransferPlanId = string.Empty;
        private string _transferNodeActionText = "NO NODE REQUEST";
        private string _submittedTransferDestinationName = string.Empty;
        private double _submittedTransferNodeUt = double.NaN;
        private double _submittedTransferProgradeDv = double.NaN;
        private double _submittedTransferNormalDv = double.NaN;
        private double _submittedTransferRadialDv = double.NaN;
        private bool _submittedTransferUsedCoupledAuthority;
        private bool _submittedTransferUsedLambertAuthority;
        private string _currentTransferVesselId = string.Empty;
        private TransferSearchSolution _lambertPreview;
        private LambertParkingOrbitEjectionSolution _lambertEjectionPreview;
        private ParkingOrbitAwareTransferSolution _parkingAwareLambertPreview;
        private FiniteSoiDepartureCorrectionResult _finiteSoiCorrection;
        private TargetSoiShootingResult _targetSoiShooting;
        private string _targetSoiShootingFailureText = string.Empty;
        private CoupledFiniteSoiResult _coupledFiniteSoiResult;
        private string _coupledFiniteSoiFailureText = string.Empty;
        private bool _lambertPreviewAttempted;
        private string _lambertPreviewOriginName = string.Empty;
        private string _lambertPreviewDestinationName = string.Empty;
        private string _lambertPreviewMuSource = string.Empty;
        private double _lambertPreviewHohmannDepartureUt = double.NaN;

        public string Name { get { return "ORBIT MAP"; } }
        public Size PreferredVirtualCanvasSize { get { return Size.Empty; } }
        public MissionPageContentProfile ContentProfile { get { return MissionPageContentProfile.DenseEngineering; } }
        public long GeometryRebuildCount { get { return _cache.GeometryRebuildCount; } }
        public long SnapshotUpdateCount { get { return _cache.SnapshotUpdateCount; } }

        public void Draw(MissionRenderContext context, MissionTelemetry telemetry)
        {
            // Refresh the estimate source while MAP is on screen. It is scoped
            // to the active vessel and expires if telemetry stops arriving.
            TransferManeuverPlanBridge.CaptureBurnTelemetry(telemetry);
            Rectangle b = context.ContentBounds;
            using (SolidBrush brush = new SolidBrush(context.PhosphorColor)) context.Graphics.DrawString("ORBIT MAP", context.LargeFont, brush, b.Left, b.Top);
            using (SolidBrush brush = new SolidBrush(context.DimPhosphorColor)) context.Graphics.DrawString("FDO / TRAJECTORY", context.SmallFont, brush, b.Right - 250, b.Top + 6);

            // KMC_NAVIGATION_PAUSED_NOTICE_2026_11
            // The outbound midcourse correction feature is under development.
            // Keep this warning visible only in MAP's TRANSFER tab.
            if (_subpage == 1 && b.Width >= 830)
            {
                const string pendingNotice = "MIDCOURSE CORRECTION - DEVELOPMENT INCOMPLETE";
                using (SolidBrush noticeBrush = new SolidBrush(Color.Orange))
                {
                    SizeF noticeSize = context.Graphics.MeasureString(pendingNotice, context.SmallFont);
                    context.Graphics.DrawString(pendingNotice, context.SmallFont,
                        noticeBrush, b.Right - noticeSize.Width - 12, b.Top + 44);
                }
            }
            DrawSubpageTabs(context, b);

            OrbitMapPacket packet;
            DateTime received;
            bool hasPacket = OrbitMapSnapshotStore.TryGetLatest(out packet, out received);
            OrbitMapFreshness freshness = OrbitMapSnapshotStore.GetFreshness(DateTime.UtcNow);

            if (_subpage == 1)
            {
                DrawTransferPlanner(context, b, hasPacket ? packet : null, freshness);
                return;
            }

            int header = 82;
            int panelHeight = Math.Max(120, (int)(b.Height * 0.25));
            _viewport = new Rectangle(b.Left, b.Top + header, b.Width, Math.Max(180, b.Height - header - panelHeight - 8));
            int resetWidth = MeasureButtonWidth(context.Graphics, context.SmallFont, "RESET VIEW");
            int orbitWidth = MeasureButtonWidth(context.Graphics, context.SmallFont, "FIT ORBIT");
            int maneuverWidth = MeasureButtonWidth(context.Graphics, context.SmallFont, "FIT MANEUVER");
            int targetWidth = MeasureButtonWidth(context.Graphics, context.SmallFont, "TARGET");

            int availableWidth = Math.Max(0, _viewport.Width - 16);
            int totalWidth = resetWidth + orbitWidth + maneuverWidth + targetWidth + (ButtonGap * 3);
            int effectiveGap = ButtonGap;
            if (totalWidth > availableWidth)
            {
                effectiveGap = Math.Max(4, (availableWidth - resetWidth - orbitWidth - maneuverWidth - targetWidth) / 3);
            }

            int buttonTop = _viewport.Bottom - 32;
            int buttonLeft = _viewport.Left + 8;
            _resetButton = new Rectangle(buttonLeft, buttonTop, resetWidth, ButtonHeight);
            _fitOrbitButton = new Rectangle(_resetButton.Right + effectiveGap, buttonTop, orbitWidth, ButtonHeight);
            _fitManeuverButton = new Rectangle(_fitOrbitButton.Right + effectiveGap, buttonTop, maneuverWidth, ButtonHeight);
            _targetButton = new Rectangle(_fitManeuverButton.Right + effectiveGap, buttonTop, targetWidth, ButtonHeight);

            OrbitMapSceneSnapshot scene = null;
            if (hasPacket) scene = _cache.Update(packet);
            if (!_initialFitDone && scene != null)
            {
                _camera.Fit(CalculateSceneRadius(scene));
                _initialFitDone = true;
            }
            _renderer.Draw(context, _viewport, scene, _camera, freshness);
            DrawButton(context, _resetButton, "RESET VIEW");
            DrawButton(context, _fitOrbitButton, "FIT ORBIT");
            DrawButton(context, _fitManeuverButton, "FIT MANEUVER");
            DrawButton(context, _targetButton, "TARGET");
            using (SolidBrush status = new SolidBrush(context.DimPhosphorColor)) context.Graphics.DrawString("RX " + OrbitMapSnapshotStore.ReceivedCount + "  GEOMETRY REBUILD " + _cache.GeometryRebuildCount, context.SmallFont, status, _viewport.Right - 390, _viewport.Top + 8);
        }

        public bool PointerDown(PointF p, MouseButtons button)
        {
            if (button != MouseButtons.Left) return false;
            Point q = Point.Round(p);

            if (_localTab.Contains(q))
            {
                _subpage = 0;
                _dragging = false;
                return true;
            }
            if (_transferTab.Contains(q))
            {
                _subpage = 1;
                _dragging = false;
                return true;
            }

            if (_subpage == 1)
            {
                if (!_coastAssessButton.IsEmpty && _coastAssessButton.Contains(q))
                {
                    StartMoonCoastAssessment();
                    return true;
                }
                if (!_moonCalculateButton.IsEmpty && _moonCalculateButton.Contains(q))
                {
                    StartMoonTransferCalculation();
                    return true;
                }
                if (HasProductionNodeCandidate() &&
                    !_createTransferNodeButton.IsEmpty &&
                    _createTransferNodeButton.Contains(q))
                {
                    UploadTransferNode();
                    return true;
                }

                if (!_refineTransferNodeButton.IsEmpty &&
                    _refineTransferNodeButton.Contains(q))
                {
                    RefineTransferNode();
                    return true;
                }

                if (!_peMinus100Button.IsEmpty && _peMinus100Button.Contains(q))
                    return AdjustTargetPeriapsisAltitude(-100000.0);
                if (!_peMinus10Button.IsEmpty && _peMinus10Button.Contains(q))
                    return AdjustTargetPeriapsisAltitude(-10000.0);
                if (!_pePlus10Button.IsEmpty && _pePlus10Button.Contains(q))
                    return AdjustTargetPeriapsisAltitude(10000.0);
                if (!_pePlus100Button.IsEmpty && _pePlus100Button.Contains(q))
                    return AdjustTargetPeriapsisAltitude(100000.0);
                if (!_peAutoButton.IsEmpty && _peAutoButton.Contains(q))
                {
                    SetTargetPeriapsisAuto();
                    return true;
                }

                for (int i = 0; i < _transferBodyButtons.Count && i < _transferBodyNames.Count; i++)
                {
                    if (_transferBodyButtons[i].Contains(q))
                    {
                        _selectedTransferBodyName = _transferBodyNames[i];
                        _coastAssessment = null;
                        _coastAssessmentStatus = "PRESS ASSESS COAST";
                        _transferTargetPeriapsisAltitudeMeters = double.NaN;
                        _lastTransferPlanId = string.Empty;
                        _transferNodeActionText = "NO NODE REQUEST";
                        _submittedTransferDestinationName = string.Empty;
                        _submittedTransferNodeUt = double.NaN;
                        _submittedTransferProgradeDv = double.NaN;
                        _submittedTransferNormalDv = double.NaN;
                        _submittedTransferRadialDv = double.NaN;
                        _submittedTransferUsedCoupledAuthority = false;
                        _submittedTransferUsedLambertAuthority = false;
                        ResetLambertPreview();
                        return true;
                    }
                }
                return false;
            }

            if (_viewport.Contains(q))
            {
                if (HitButton(p)) return true;
                _dragging = true;
                _lastPointer = p;
                return true;
            }
            return false;
        }

        public bool PointerMove(PointF p, MouseButtons buttons)
        {
            if (_subpage != 0 || !_dragging || (buttons & MouseButtons.Left) == 0) return false;
            _camera.Rotate(p.X - _lastPointer.X, p.Y - _lastPointer.Y);
            _lastPointer = p;
            return true;
        }

        public bool PointerUp(PointF p, MouseButtons button)
        {
            bool was = _dragging;
            _dragging = false;
            return was;
        }

        public bool PointerWheel(PointF p, int delta)
        {
            if (_subpage != 0 || !_viewport.Contains(Point.Round(p))) return false;
            _camera.Zoom(delta);
            return true;
        }

        private bool HitButton(PointF p)
        {
            Point q = Point.Round(p);
            OrbitMapSceneSnapshot scene = _cache.Current;
            if (_resetButton.Contains(q)) { _camera.Reset(); _initialFitDone = false; return true; }
            if (_fitOrbitButton.Contains(q)) { if (scene != null) _camera.Fit(MaxMagnitude(scene.ActiveOrbitPoints, scene.BodyRadiusMeters)); return true; }
            if (_fitManeuverButton.Contains(q)) { if (scene != null) _camera.Fit(CalculateSceneRadius(scene)); return true; }
            if (_targetButton.Contains(q)) { if (scene != null && scene.Target != null && scene.Target.Present) _camera.Fit(Math.Max(scene.BodyRadiusMeters, scene.TargetPosition.Magnitude) * 1.4); return true; }
            return false;
        }

        private void DrawSubpageTabs(MissionRenderContext context, Rectangle bounds)
        {
            const int tabWidth = 110;
            const int tabHeight = 22;
            const int gap = 8;
            int y = bounds.Top + 42;
            _localTab = new Rectangle(bounds.Left, y, tabWidth, tabHeight);
            _transferTab = new Rectangle(_localTab.Right + gap, y, tabWidth, tabHeight);
            DrawTab(context, _localTab, "LOCAL", _subpage == 0);
            DrawTab(context, _transferTab, "TRANSFER", _subpage == 1);
        }

        private void DrawTransferPlanner(MissionRenderContext context, Rectangle bounds, OrbitMapPacket packet, OrbitMapFreshness freshness)
        {
            _transferBodyButtons.Clear();
            _transferBodyNames.Clear();
            _transferNodeCandidate = null;
            _moonCalculateButton = Rectangle.Empty;
            _coastAssessButton = Rectangle.Empty;
            _currentTransferVesselId = packet != null
                ? (packet.VesselId ?? string.Empty)
                : string.Empty;
            _createTransferNodeButton = Rectangle.Empty;
            _refineTransferNodeButton = Rectangle.Empty;
            _peMinus100Button = Rectangle.Empty;
            _peMinus10Button = Rectangle.Empty;
            _pePlus10Button = Rectangle.Empty;
            _pePlus100Button = Rectangle.Empty;
            _peAutoButton = Rectangle.Empty;

            int top = bounds.Top + 84;
            Rectangle systemPanel = new Rectangle(bounds.Left, top, Math.Max(420, (int)(bounds.Width * 0.58)), bounds.Bottom - top);
            Rectangle plannerPanel = new Rectangle(systemPanel.Right + 8, top, Math.Max(1, bounds.Right - systemPanel.Right - 8), bounds.Bottom - top);
            DrawPanelFrame(context, systemPanel, "SYSTEM BODIES");
            DrawPanelFrame(context, plannerPanel, "TRANSFER PLANNER");

            if (packet == null || freshness == OrbitMapFreshness.Unavailable)
            {
                using (SolidBrush brush = new SolidBrush(context.PhosphorColor))
                    context.Graphics.DrawString("SYSTEM DATA UNAVAILABLE", context.SmallFont, brush, systemPanel.Left + 10, systemPanel.Top + 36);
                return;
            }

            string origin = packet.ReferenceBodyName ?? string.Empty;
            EnsureTransferSelection(packet, origin);
            OrbitMapBody destination = FindBody(packet.Bodies, _selectedTransferBodyName);
            OrbitMapBody originBody = FindBody(packet.Bodies, origin);

            using (SolidBrush dim = new SolidBrush(context.DimPhosphorColor))
            using (SolidBrush bright = new SolidBrush(context.PhosphorColor))
            {
                context.Graphics.DrawString("KSP CATALOG " + packet.Bodies.Count + " / LIMIT " + OrbitMapPacket.MaxBodies, context.SmallFont, dim, systemPanel.Left + 10, systemPanel.Top + 34);
                context.Graphics.DrawString("ORIGIN  " + (string.IsNullOrWhiteSpace(origin) ? "---" : origin), context.SmallFont, bright, systemPanel.Left + 10, systemPanel.Top + 54);
                context.Graphics.DrawString("SELECT DESTINATION", context.SmallFont, dim, systemPanel.Left + 10, systemPanel.Top + 78);
            }

            DrawTransferHierarchy(context, packet, origin, systemPanel);
            DrawCoastAssessment(context, packet, destination, systemPanel);

            int x = plannerPanel.Left + 12;
            int y = plannerPanel.Top + 36;

            int transferFontHeight =
                (int)Math.Ceiling(
                    context.SmallFont.GetHeight(
                        context.Graphics));

            int transferLineHeight =
                Math.Max(
                    24,
                    transferFontHeight + 5);

            int transferSectionGap =
                Math.Max(
                    4,
                    transferFontHeight / 4);

            /*
             * NODE STATUS is bottom anchored and can occupy roughly 220 px
             * with a full KSP assessment. Keep all planner diagnostics above
             * this hard boundary so the two regions can never collide.
             */
            int transferContentBottom =
                plannerPanel.Bottom - 245;

            using (SolidBrush bright = new SolidBrush(context.PhosphorColor))
            using (SolidBrush dim = new SolidBrush(context.DimPhosphorColor))
            {
                context.Graphics.DrawString(
                    "ORIGIN  " +
                    (string.IsNullOrWhiteSpace(origin)
                        ? "---"
                        : origin),
                    context.SmallFont,
                    bright,
                    x,
                    y);
                y += transferLineHeight;

                context.Graphics.DrawString(
                    "DESTINATION  " +
                    (destination != null
                        ? destination.Name
                        : "SELECT BODY"),
                    context.SmallFont,
                    bright,
                    x,
                    y);
                y += transferLineHeight + transferSectionGap;

                if (destination != null)
                {
                    if (destination.Orbit != null)
                    {
                        context.Graphics.DrawString(
                            "PARENT " +
                            (string.IsNullOrWhiteSpace(destination.ParentName)
                                ? "---"
                                : destination.ParentName) +
                            "  SMA " +
                            FormatSystemDistance(destination.Orbit.SemiMajorAxisMeters) +
                            "  ECC " +
                            destination.Orbit.Eccentricity.ToString("0.0000"),
                            context.SmallFont,
                            dim,
                            x,
                            y);
                        y += transferLineHeight;

                        context.Graphics.DrawString(
                            "INC " +
                            destination.Orbit.InclinationDegrees.ToString("0.00") +
                            " deg  PERIOD " +
                            FormatDuration(destination.Orbit.PeriodSeconds),
                            context.SmallFont,
                            dim,
                            x,
                            y);
                        y += transferLineHeight + transferSectionGap;
                    }

                    string relation =
                        originBody != null &&
                        string.Equals(
                            originBody.ParentName,
                            destination.ParentName,
                            StringComparison.OrdinalIgnoreCase)
                            ? "SAME PARENT"
                            : "HIERARCHY CHANGE";

                    context.Graphics.DrawString(
                        "ROUTE  " + (MoonTransferRoute.Classify(origin, destination.Name,
                            destination.ParentName) == TransferRouteKind.SamePrimaryMoon
                            ? "SAME-PRIMARY MOON TRANSFER"
                            : (relation == "SAME PARENT"
                                ? "DIRECT PLANET TRANSFER"
                                : "HIERARCHY CHANGE")),
                        context.SmallFont,
                        dim,
                        x,
                        y);
                    y += transferLineHeight;

                    DrawTargetPeriapsisControls(
                        context,
                        destination,
                        plannerPanel,
                        x,
                        ref y,
                        transferLineHeight,
                        transferSectionGap);

                    TransferWindowSolution solution;

                    if (OrbitMapNavigationAdapter.TryCalculateTransferWindow(
                            originBody,
                            destination,
                            packet.UniversalTimeSeconds,
                            out solution))
                    {
                        EnsureLambertPreview(
                            packet,
                            originBody,
                            destination,
                            solution);

                        bool productionSolutionReady =
                            _coupledFiniteSoiResult != null &&
                            IsCoupledProductionReady(
                                _coupledFiniteSoiResult);

                        context.Graphics.DrawString(
                            productionSolutionReady
                                ? "REFERENCE WINDOW / HOHMANN GUIDE"
                                : "TRANSFER WINDOW / HOHMANN GUIDE",
                            context.SmallFont,
                            productionSolutionReady ? dim : bright,
                            x,
                            y);
                        y += transferLineHeight;

                        context.Graphics.DrawString(
                            (productionSolutionReady
                                ? "REFERENCE DEPART IN "
                                : "DEPART IN ") +
                            FormatTransferInterval(solution.WaitSeconds) +
                            "  EST FLIGHT " +
                            FormatTransferInterval(solution.TransferTimeSeconds),
                            context.SmallFont,
                            dim,
                            x,
                            y);
                        y += transferLineHeight + transferSectionGap;

                        bool showFallbackDiagnostics =
                            !productionSolutionReady;

                        if (showFallbackDiagnostics &&
                            y + transferLineHeight * 3 <
                            transferContentBottom)
                        {
                            context.Graphics.DrawString(
                                "LAMBERT SEARCH / FALLBACK",
                                context.SmallFont,
                                bright,
                                x,
                                y);
                            y += transferLineHeight;

                            if (_lambertPreview != null)
                            {
                                context.Graphics.DrawString(
                                    "PATH " +
                                    _lambertPreview.Path.ToString().ToUpperInvariant() +
                                    "  DEP UT " +
                                    FormatMissionTime(_lambertPreview.DepartureUniversalTimeSeconds) +
                                    "  TOF " +
                                    FormatTransferInterval(_lambertPreview.TimeOfFlightSeconds),
                                    context.SmallFont,
                                    dim,
                                    x,
                                    y);
                                y += transferLineHeight;

                                context.Graphics.DrawString(
                                    "VINF DEP " +
                                    _lambertPreview.DepartureExcessSpeedMetersPerSecond.ToString("0.0") +
                                    "  ARR " +
                                    _lambertPreview.ArrivalExcessSpeedMetersPerSecond.ToString("0.0") +
                                    "  SCORE " +
                                    _lambertPreview.CombinedExcessSpeedMetersPerSecond.ToString("0.0") +
                                    " m/s",
                                    context.SmallFont,
                                    dim,
                                    x,
                                    y);
                                y += transferLineHeight + transferSectionGap;
                            }
                            else
                            {
                                context.Graphics.DrawString(
                                    "NO SUPPORTED SAME-PARENT LAMBERT SAMPLE",
                                    context.SmallFont,
                                    dim,
                                    x,
                                    y);
                                y += transferLineHeight + transferSectionGap;
                            }
                        }

                        if (showFallbackDiagnostics &&
                            _lambertEjectionPreview != null &&
                            y + transferLineHeight * 4 <
                                transferContentBottom)
                        {
                            context.Graphics.DrawString(
                                "LAMBERT EJECTION / PRODUCTION",
                                context.SmallFont,
                                bright,
                                x,
                                y);
                            y += transferLineHeight;

                            if (_parkingAwareLambertPreview != null)
                            {
                                context.Graphics.DrawString(
                                    "SELECT " +
                                    _parkingAwareLambertPreview.Transfer.Path.ToString().ToUpperInvariant() +
                                    "  DEP UT " +
                                    FormatMissionTime(_parkingAwareLambertPreview.Transfer.DepartureUniversalTimeSeconds) +
                                    "  ARR VINF " +
                                    _parkingAwareLambertPreview.ArrivalExcessSpeedMetersPerSecond.ToString("0.0"),
                                    context.SmallFont,
                                    dim,
                                    x,
                                    y);
                                y += transferLineHeight;
                            }

                            context.Graphics.DrawString(
                                "BURN UT " +
                                FormatMissionTime(_lambertEjectionPreview.BurnUniversalTimeSeconds) +
                                "  OFF " +
                                FormatSignedMinutes(_lambertEjectionPreview.WindowOffsetSeconds),
                                context.SmallFont,
                                dim,
                                x,
                                y);
                            y += transferLineHeight;

                            context.Graphics.DrawString(
                                "DV P/N/R " +
                                _lambertEjectionPreview.ProgradeDeltaVMetersPerSecond.ToString("+0.0;-0.0;0.0") +
                                " / " +
                                _lambertEjectionPreview.NormalDeltaVMetersPerSecond.ToString("+0.0;-0.0;0.0") +
                                " / " +
                                _lambertEjectionPreview.RadialDeltaVMetersPerSecond.ToString("+0.0;-0.0;0.0") +
                                "  TOTAL " +
                                _lambertEjectionPreview.TotalDeltaVMetersPerSecond.ToString("0.0"),
                                context.SmallFont,
                                dim,
                                x,
                                y);
                            y += transferLineHeight + transferSectionGap;
                        }

                        FiniteSoiDepartureAssessment finiteSoi =
                            _finiteSoiCorrection != null
                                ? _finiteSoiCorrection.CorrectedAssessment
                                : (_parkingAwareLambertPreview != null
                                    ? _parkingAwareLambertPreview.FiniteSoiAssessment
                                    : null);

                        // Keep the normal operator view compact. Detailed numerical
                        // diagnostics remain visible only when the coupled solution has
                        // not reached production authority, where they are useful for
                        // understanding why fallback may be required.
                        if (_coupledFiniteSoiResult != null &&
                            IsCoupledProductionReady(_coupledFiniteSoiResult) &&
                            y + transferLineHeight * 5 <= transferContentBottom)
                        {
                            CoupledFiniteSoiResult coupledResult =
                                _coupledFiniteSoiResult;

                            context.Graphics.DrawString(
                                "TRANSFER SOLUTION READY",
                                context.SmallFont,
                                bright,
                                x,
                                y);
                            y += transferLineHeight;

                            if (coupledResult.FinalEjection != null)
                            {
                                double burnInSeconds =
                                    coupledResult.FinalEjection.BurnUniversalTimeSeconds -
                                    packet.UniversalTimeSeconds;

                                context.Graphics.DrawString(
                                    "BURN IN " +
                                    FormatTransferInterval(Math.Max(0.0, burnInSeconds)) +
                                    "  TOTAL DV " +
                                    coupledResult.FinalDeltaVMetersPerSecond.ToString("0.0") +
                                    " m/s",
                                    context.SmallFont,
                                    dim,
                                    x,
                                    y);
                                y += transferLineHeight;

                                context.Graphics.DrawString(
                                    "PROGRADE " +
                                    coupledResult.FinalEjection.ProgradeDeltaVMetersPerSecond.ToString("+0.0;-0.0;0.0") +
                                    "  NORMAL " +
                                    coupledResult.FinalEjection.NormalDeltaVMetersPerSecond.ToString("+0.0;-0.0;0.0") +
                                    "  RADIAL " +
                                    coupledResult.FinalEjection.RadialDeltaVMetersPerSecond.ToString("+0.0;-0.0;0.0") +
                                    " m/s",
                                    context.SmallFont,
                                    dim,
                                    x,
                                    y);
                                y += transferLineHeight;
                            }

                            if (coupledResult.TargetAssessment != null &&
                                IsFinitePositive(coupledResult.TargetAssessment.DesiredPeriapsisRadiusMeters) &&
                                IsFinitePositive(coupledResult.TargetAssessment.TargetPeriapsisRadiusMeters))
                            {
                                double desiredAltitude =
                                    coupledResult.TargetAssessment.DesiredPeriapsisRadiusMeters -
                                    destination.RadiusMeters;
                                double predictedAltitude =
                                    coupledResult.TargetAssessment.TargetPeriapsisRadiusMeters -
                                    destination.RadiusMeters;

                                context.Graphics.DrawString(
                                    "TARGET ALT " +
                                    FormatSystemDistance(desiredAltitude) +
                                    "  PRED " +
                                    FormatSystemDistance(predictedAltitude) +
                                    "  ERR " +
                                    FormatSystemDistance(coupledResult.TargetPeriapsisErrorMeters),
                                    context.SmallFont,
                                    dim,
                                    x,
                                    y);
                                y += transferLineHeight;
                            }

                            string productionStatus =
                                "STATUS READY TO CREATE NODE  AUTH COUPLED";

                            if (IsSameAsSubmittedTransferCandidate() &&
                                !string.IsNullOrWhiteSpace(
                                    _lastTransferPlanId))
                            {
                                ManeuverUplinkStatusSnapshot liveNodeStatus =
                                    ManeuverUplinkStatusStore.GetForPlan(
                                        _lastTransferPlanId);

                                if (liveNodeStatus != null &&
                                    liveNodeStatus.NodeExists)
                                {
                                    productionStatus =
                                        liveNodeStatus.TransferAssessmentAvailable
                                            ? "STATUS NODE CREATED / READY FOR GUIDANCE  AUTH COUPLED"
                                            : "STATUS NODE CREATED / VERIFYING  AUTH COUPLED";
                                }
                            }

                            context.Graphics.DrawString(
                                productionStatus,
                                context.SmallFont,
                                bright,
                                x,
                                y);
                            y += transferLineHeight + transferSectionGap;
                        }
                        else if (_coupledFiniteSoiResult != null &&
                            y + transferLineHeight * 7 <= transferContentBottom)
                        {
                            CoupledFiniteSoiResult coupledResult =
                                _coupledFiniteSoiResult;

                            context.Graphics.DrawString(
                                "COUPLED FINITE-SOI OPTIMIZER / CANDIDATE",
                                context.SmallFont,
                                bright,
                                x,
                                y);
                            y += transferLineHeight;

                            context.Graphics.DrawString(
                                "DV " +
                                coupledResult.BootstrapDeltaVMetersPerSecond.ToString("0.0") +
                                " -> " +
                                coupledResult.FinalDeltaVMetersPerSecond.ToString("0.0") +
                                " m/s  FEAS " +
                                (coupledResult.FeasibilityPassSucceeded ? "PASS" : "FAIL") +
                                "  " + coupledResult.Stage,
                                context.SmallFont,
                                coupledResult.FeasibilityPassSucceeded ? bright : dim,
                                x,
                                y);
                            y += transferLineHeight;

                            context.Graphics.DrawString(
                                "SOURCE IF " +
                                FormatSystemDistance(coupledResult.SourceInterfacePositionErrorMeters) +
                                " / " +
                                coupledResult.SourceInterfaceVelocityErrorMetersPerSecond.ToString("0.0") +
                                " m/s  SPLIT VERR " +
                                coupledResult.SplitVelocityMismatchMetersPerSecond.ToString("0.0") +
                                "  " +
                                (coupledResult.SourceOutbound ? "OUT" : "NOT OUT"),
                                context.SmallFont,
                                dim,
                                x,
                                y);
                            y += transferLineHeight;

                            context.Graphics.DrawString(
                                "TARGET IF " +
                                FormatSystemDistance(coupledResult.TargetInterfaceErrorMeters) +
                                "  PE ERR " +
                                FormatSystemDistance(coupledResult.TargetPeriapsisErrorMeters) +
                                "  " +
                                (coupledResult.TargetInbound ? "IN" : "NOT IN"),
                                context.SmallFont,
                                dim,
                                x,
                                y);
                            y += transferLineHeight;

                            context.Graphics.DrawString(
                                "B MAG ERR " +
                                FormatSystemDistance(coupledResult.TargetBPlaneMagnitudeErrorMeters) +
                                "  B.T " +
                                FormatSystemDistance(coupledResult.TargetBPlaneTErrorMeters) +
                                "  B.R " +
                                FormatSystemDistance(coupledResult.TargetBPlaneRErrorMeters),
                                context.SmallFont,
                                dim,
                                x,
                                y);
                            y += transferLineHeight;

                            context.Graphics.DrawString(
                                "ITER " + coupledResult.Iterations.ToString() +
                                "  EVAL " + coupledResult.Evaluations.ToString() +
                                "  JAC " + coupledResult.TerminalJacobianColumns.ToString() + "/8" +
                                "  REJ " + coupledResult.TerminalRejectedSteps.ToString() +
                                "  TR " + coupledResult.TerminalTrustRadius.ToString("0.000") +
                                "  AUTH FALLBACK",
                                context.SmallFont,
                                dim,
                                x,
                                y);
                            y += transferLineHeight + transferSectionGap;
                        }
                        else if (_coupledFiniteSoiResult == null &&
                            !string.IsNullOrWhiteSpace(
                                _coupledFiniteSoiFailureText) &&
                            y + transferLineHeight * 2 <=
                                transferContentBottom)
                        {
                            context.Graphics.DrawString(
                                "COUPLED SOLVER REJECTED",
                                context.SmallFont,
                                bright,
                                x,
                                y);
                            y += transferLineHeight;
                            context.Graphics.DrawString(
                                _coupledFiniteSoiFailureText,
                                context.SmallFont,
                                dim,
                                x,
                                y);
                            y += transferLineHeight + transferSectionGap;
                        }

                        if (showFallbackDiagnostics &&
                            _targetSoiShooting == null &&
                            finiteSoi != null &&
                            y + transferLineHeight * 4 <
                                transferContentBottom)
                        {
                            context.Graphics.DrawString(
                                _finiteSoiCorrection != null &&
                                _finiteSoiCorrection.Applied
                                    ? "FINITE-SOI LOCAL CORRECTION"
                                    : "FINITE-SOI MATCH",
                                context.SmallFont,
                                bright,
                                x,
                                y);
                            y += transferLineHeight;

                            if (_finiteSoiCorrection != null)
                            {
                                context.Graphics.DrawString(
                                    "SCORE " +
                                    _finiteSoiCorrection.InitialAssessment.NormalizedStateError.ToString("0.000000") +
                                    " -> " +
                                    finiteSoi.NormalizedStateError.ToString("0.000000") +
                                    "  ITER " +
                                    _finiteSoiCorrection.Iterations.ToString() +
                                    "  EVAL " +
                                    _finiteSoiCorrection.Evaluations.ToString(),
                                    context.SmallFont,
                                    dim,
                                    x,
                                    y);
                                y += transferLineHeight;
                            }

                            context.Graphics.DrawString(
                                "POS ERR " +
                                FormatSystemDistance(
                                    finiteSoi.PositionErrorMeters) +
                                "  VEL ERR " +
                                finiteSoi.VelocityErrorMetersPerSecond.ToString("0.0") +
                                " m/s",
                                context.SmallFont,
                                dim,
                                x,
                                y);
                            y += transferLineHeight;

                            context.Graphics.DrawString(
                                "EXIT UT " +
                                FormatMissionTime(finiteSoi.ExitUniversalTimeSeconds) +
                                "  TO EXIT " +
                                FormatTransferInterval(
                                    finiteSoi.TimeFromBurnToExitSeconds),
                                context.SmallFont,
                                dim,
                                x,
                                y);
                            y += transferLineHeight + transferSectionGap;
                        }

                        if (showFallbackDiagnostics &&
                            _targetSoiShooting == null &&
                            !string.IsNullOrWhiteSpace(
                                _targetSoiShootingFailureText) &&
                            y + transferLineHeight * 2 <=
                                transferContentBottom)
                        {
                            context.Graphics.DrawString(
                                "TARGET-SOI SHOOTING REJECTED",
                                context.SmallFont,
                                bright,
                                x,
                                y);
                            y += transferLineHeight;

                            context.Graphics.DrawString(
                                _targetSoiShootingFailureText,
                                context.SmallFont,
                                dim,
                                x,
                                y);
                            y += transferLineHeight + transferSectionGap;
                        }

                        if (showFallbackDiagnostics &&
                            _targetSoiShooting != null &&
                            _targetSoiShooting.CorrectedAssessment != null &&
                            y + transferLineHeight * 8 <=
                                transferContentBottom)
                        {
                            TargetSoiShootingAssessment shot =
                                _targetSoiShooting.CorrectedAssessment;

                            context.Graphics.DrawString(
                                _parkingAwareLambertPreview != null
                                    ? "TARGET-SOI SHOOTING"
                                    : "TARGET-SOI SHOOTING / 3D BOOTSTRAP",
                                context.SmallFont,
                                bright,
                                x,
                                y);
                            y += transferLineHeight;

                            double seedShootingDv =
                                _targetSoiShooting.InitialEjection != null
                                    ? _targetSoiShooting.InitialEjection.TotalDeltaVMetersPerSecond
                                    : double.NaN;

                            double finalShootingDv =
                                _targetSoiShooting.CorrectedEjection != null
                                    ? _targetSoiShooting.CorrectedEjection.TotalDeltaVMetersPerSecond
                                    : double.NaN;

                            double shootingDvCap =
                                TargetSoiOptimizationPolicy.
                                    ComputeMaximumDepartureDeltaV(
                                        seedShootingDv);

                            context.Graphics.DrawString(
                                "DV SEED " +
                                seedShootingDv.ToString("0.0") +
                                " -> " +
                                finalShootingDv.ToString("0.0") +
                                " m/s  CAP " +
                                shootingDvCap.ToString("0.0"),
                                context.SmallFont,
                                dim,
                                x,
                                y);
                            y += transferLineHeight;

                            if (_parkingAwareLambertPreview != null &&
                                _parkingAwareLambertPreview.FiniteSoiAssessment != null)
                            {
                                FiniteSoiDepartureAssessment seedSoi =
                                    _parkingAwareLambertPreview.FiniteSoiAssessment;

                                context.Graphics.DrawString(
                                    "SOI SEED POS " +
                                    (seedSoi.PositionErrorFractionOfSoi * 100.0).ToString("0.0") +
                                    "%  VEL " +
                                    (seedSoi.VelocityErrorFractionOfDepartureExcess * 100.0).ToString("0.0") +
                                    "%  FEASIBLE / MIN-DV" +
                                    (_targetSoiShooting.BPlaneBootstrapApplied
                                        ? "  BPLANE SEARCH"
                                        : string.Empty),
                                    context.SmallFont,
                                    dim,
                                    x,
                                    y);
                                y += transferLineHeight;
                            }

                            context.Graphics.DrawString(
                                "MISS " +
                                FormatSystemDistance(
                                    _targetSoiShooting.InitialAssessment.MissDistanceMeters) +
                                " -> " +
                                FormatSystemDistance(
                                    shot.MissDistanceMeters) +
                                "  / SOI " +
                                FormatSystemDistance(
                                    destination.SoiRadiusMeters),
                                context.SmallFont,
                                dim,
                                x,
                                y);
                            y += transferLineHeight;

                            context.Graphics.DrawString(
                                "ARR UT " +
                                FormatMissionTime(shot.ArrivalUniversalTimeSeconds) +
                                "  VERR " +
                                shot.SourceLambertVelocityMismatchMetersPerSecond.ToString("0.0") +
                                " m/s  " +
                                (shot.PredictedEncounter
                                    ? "PREDICT ENCOUNTER"
                                    : "PREDICT MISS"),
                                context.SmallFont,
                                shot.PredictedEncounter
                                    ? bright
                                    : dim,
                                x,
                                y);
                            y += transferLineHeight;

                            if (shot.PredictedEncounter &&
                                IsFinitePositive(
                                    shot.TargetPeriapsisRadiusMeters))
                            {
                                context.Graphics.DrawString(
                                    "TARGET PE R " +
                                    FormatSystemDistance(
                                        shot.DesiredPeriapsisRadiusMeters) +
                                    "  PRED PE R " +
                                    FormatSystemDistance(
                                        shot.TargetPeriapsisRadiusMeters) +
                                    (IsFinitePositive(
                                         shot.TargetBPlaneErrorMeters)
                                        ? "  BERR " +
                                          FormatSystemDistance(
                                              shot.TargetBPlaneErrorMeters)
                                        : string.Empty),
                                    context.SmallFont,
                                    dim,
                                    x,
                                    y);
                                y += transferLineHeight;

                                context.Graphics.DrawString(
                                    "PRED PE ALT " +
                                    FormatSystemDistance(
                                        shot.TargetPeriapsisAltitudeMeters) +
                                    "  " +
                                    (shot.PredictedCollision
                                        ? "COLLISION RISK"
                                        : "SAFE FLYBY"),
                                    context.SmallFont,
                                    shot.PredictedCollision
                                        ? bright
                                        : dim,
                                    x,
                                    y);
                                y += transferLineHeight;
                            }

                            context.Graphics.DrawString(
                                "ITER " +
                                _targetSoiShooting.Iterations.ToString() +
                                "  EVAL " +
                                _targetSoiShooting.Evaluations.ToString(),
                                context.SmallFont,
                                dim,
                                x,
                                y);
                            y += transferLineHeight + transferSectionGap;
                        }

                        /*
                         * Always calculate the legacy candidate because the
                         * production CREATE KSP NODE path still depends on it.
                         * Its text is optional if vertical space is exhausted.
                         */
                        ParkingOrbitEjectionSolution ejection;

                        if (OrbitMapNavigationAdapter.TryCalculateParkingOrbitEjection(
                                packet,
                                originBody,
                                solution,
                                out ejection))
                        {
                            if (ejection.BurnUniversalTimeSeconds >
                                    packet.UniversalTimeSeconds + 0.25 &&
                                !string.IsNullOrWhiteSpace(
                                    packet.VesselId))
                            {
                                _transferNodeCandidate =
                                    new ManeuverUplinkPacket
                                    {
                                        VesselId =
                                            packet.VesselId,
                                        PlanId =
                                            string.Empty,
                                        NodeUniversalTimeSeconds =
                                            ejection.BurnUniversalTimeSeconds,
                                        ProgradeDeltaVMetersPerSecond =
                                            ejection.EjectionDeltaVMetersPerSecond,
                                        NormalDeltaVMetersPerSecond =
                                            0.0,
                                        RadialDeltaVMetersPerSecond =
                                            0.0,
                                        TargetBodyName =
                                            destination.Name,
                                        Operation =
                                            "CREATE"
                                    };
                            }

                            if ((_parkingAwareLambertPreview == null ||
                                 _parkingAwareLambertPreview.Ejection == null) &&
                                y + transferLineHeight * 3 <
                                    transferContentBottom)
                            {
                                context.Graphics.DrawString(
                                    "LEGACY FALLBACK",
                                    context.SmallFont,
                                    bright,
                                    x,
                                    y);
                                y += transferLineHeight;

                                context.Graphics.DrawString(
                                    "ALT " +
                                    FormatSystemDistance(
                                        ejection.ParkingAltitudeMeters) +
                                    "  VINF " +
                                    ejection.HyperbolicExcessSpeedMetersPerSecond.ToString("0.0") +
                                    "  DV +" +
                                    ejection.EjectionDeltaVMetersPerSecond.ToString("0.0") +
                                    " m/s",
                                    context.SmallFont,
                                    dim,
                                    x,
                                    y);
                                y += transferLineHeight;

                                context.Graphics.DrawString(
                                    "BURN UT " +
                                    FormatMissionTime(ejection.BurnUniversalTimeSeconds) +
                                    "  " +
                                    FormatSignedMinutes(
                                        ejection.WindowOffsetSeconds) +
                                    " WINDOW",
                                    context.SmallFont,
                                    dim,
                                    x,
                                    y);
                                y += transferLineHeight;
                            }
                        }
                        else if (y + transferLineHeight * 2 <
                            transferContentBottom)
                        {
                            context.Graphics.DrawString(
                                "PARKING EJECTION REQUIRES NEAR-CIRCULAR PROGRADE ORBIT",
                                context.SmallFont,
                                bright,
                                x,
                                y);
                            y += transferLineHeight;

                            context.Graphics.DrawString(
                                "WINDOW ONLY - NO MANEUVER NODE CREATED",
                                context.SmallFont,
                                dim,
                                x,
                                y);
                        }
                    }
                    else
                    {
                        if (MoonTransferRoute.Classify(origin, destination.Name,
                            destination.ParentName) == TransferRouteKind.SamePrimaryMoon)
                        {
                            // Never expose stale interplanetary node authority on moon route.
                            ResetLambertPreview();
                            DrawMoonTransferPreview(context, packet, destination,
                                x, ref y, transferLineHeight);
                        }
                        else
                        {
                        context.Graphics.DrawString(
                            "WINDOW SOLUTION NOT AVAILABLE",
                            context.SmallFont,
                            bright,
                            x,
                            y);
                        y += transferLineHeight;

                        context.Graphics.DrawString(
                            relation == "HIERARCHY CHANGE"
                                ? "REQUIRES HIERARCHY-CHANGE PLANNING"
                                : "REQUIRES VALID ELLIPTIC BODY ORBITS",
                            context.SmallFont,
                            dim,
                            x,
                            y);
                        }
                    }
                }

                DrawTransferNodeControls(
                    context,
                    plannerPanel);
            }
        }


        // 14.24.12a: no propagation in Draw; operator explicitly assesses live coast.
        private void DrawCoastAssessment(MissionRenderContext context,
            OrbitMapPacket packet, OrbitMapBody destination, Rectangle panel)
        {
            _coastAssessButton = Rectangle.Empty;
            if (destination == null ||
                MoonTransferRoute.Classify(packet.ReferenceBodyName, destination.Name,
                    destination.ParentName) != TransferRouteKind.SamePrimaryMoon) return;
            int x = panel.Left + 20, y = panel.Bottom - 130;
            if (y < panel.Top + 380) return; // Never overlap 16-body hierarchy.
            _coastAssessButton = new Rectangle(x, y, 156, 24);
            DrawButton(context, _coastAssessButton, "ASSESS COAST");
            string key = packet.VesselId + "|" + destination.Name;
            using (SolidBrush brush = new SolidBrush(context.DimPhosphorColor))
            {
                context.Graphics.DrawString("READ-ONLY / CURRENT ORBIT", context.SmallFont,
                    brush, x, y + 28);
                if (_coastAssessment == null || _coastAssessmentKey != key)
                    context.Graphics.DrawString("PRESS ASSESS COAST FOR LIVE TRAJECTORY",
                        context.SmallFont, brush, x, y + 48);
                else
                {
                    MoonCoastAssessment a = _coastAssessment;
                    context.Graphics.DrawString("CLOSEST " +
                        (a.ClosestApproachDistanceMeters / 1000.0).ToString("0.0") +
                        " KM / SOI " + (a.SoiRadiusMeters / 1000.0).ToString("0.0") + " KM",
                        context.SmallFont, brush, x, y + 48);
                    context.Graphics.DrawString(a.EntryResolved
                        ? "SOI ENTRY PREDICTED / PE ALT " +
                          (a.EntryPeriapsisAltitudeMeters / 1000.0).ToString("0.0") + " KM"
                        : "NO SOI ENTRY RESOLVED / CHECK KSP PATCHES",
                        context.SmallFont, brush, x, y + 68);
                }
                context.Graphics.DrawString("SAMPLED 2-BODY ESTIMATE / NO NODE",
                    context.SmallFont, brush, x, y + 90);
            }
        }

        private void StartMoonCoastAssessment()
        {
            OrbitMapPacket packet; DateTime received;
            if (!OrbitMapSnapshotStore.TryGetLatest(out packet, out received) ||
                packet == null || (DateTime.UtcNow - received).TotalSeconds > 3.0)
            {
                _coastAssessment = null;
                _coastAssessmentStatus = "FRESH KSP TELEMETRY REQUIRED";
                return;
            }
            OrbitMapBody destination = FindBody(packet.Bodies, _selectedTransferBodyName);
            MoonCoastAssessment assessment;
            _coastAssessment = OrbitMapNavigationAdapter.TryAssessMoonCoast(packet,
                destination, out assessment) ? assessment : null;
            _coastAssessmentKey = packet.VesselId + "|" + _selectedTransferBodyName;
            _coastAssessmentStatus = _coastAssessment == null
                ? "ASSESSMENT UNAVAILABLE" : "ASSESSMENT COMPLETE";
        }

        // 14.24.6a: drawing never performs an orbital solve.
        private void DrawMoonTransferPreview(MissionRenderContext context,
            OrbitMapPacket packet, OrbitMapBody destination, int x, ref int y,
            int lineHeight)
        {
            double pe = ResolveRequestedPeriapsisRadius(destination);
            if (!IsFinitePositive(pe)) pe = ComputeAutoTargetPeriapsisRadius(destination);
            // 14.24.6c stable operator-request key: solve the captured orbit
            // snapshot only when CALCULATE MOON is pressed. Osculating orbit
            // element/UT changes must not discard the in-progress result.
            // Operator must explicitly recalculate after an orbit change.
            string key = (packet.VesselId ?? string.Empty) + "|" +
                (packet.ReferenceBodyName ?? string.Empty) + "|" +
                destination.Name + "|" + pe.ToString("R");
            if (!string.Equals(_moonPreviewKey, key, StringComparison.Ordinal))
            {
                System.Threading.Interlocked.Increment(ref _moonPreviewGeneration);
                _moonPreviewKey = key;
                _moonPreview = null;
                _moonSolvedPacket = null;
                _moonPreviewStatus = "SELECTION CHANGED - CALCULATE AGAIN";
            }
            _moonPreviewPacket = packet;
            _moonPreviewDestination = destination;
            _moonPreviewRadius = pe;
            using (SolidBrush bright = new SolidBrush(context.PhosphorColor))
            using (SolidBrush dim = new SolidBrush(context.DimPhosphorColor))
            {
                context.Graphics.DrawString("MOON TRANSFER / SAME PRIMARY",
                    context.SmallFont, bright, x, y); y += lineHeight;
                if (_moonPreview != null)
                {
                    MoonPeriapsisCorrection c = _moonPreview.Correction;
                    context.Graphics.DrawString("VERIFIED SOI / PE ERROR " +
                        c.Encounter.PeriapsisErrorMeters.ToString("0") + " m",
                        context.SmallFont, bright, x, y); y += lineHeight;
                    context.Graphics.DrawString("DEPART DV " +
                        c.DepartureDeltaVMetersPerSecond.ToString("0.0") + " m/s",
                        context.SmallFont, bright, x, y); y += lineHeight;
                    context.Graphics.DrawString("DEPART IN " +
                        FormatTransferInterval(Math.Max(0,
                            c.Injection.DepartureUniversalTimeSeconds -
                            packet.UniversalTimeSeconds)),
                        context.SmallFont, dim, x, y); y += lineHeight;
                    // SOLVER PERFORMANCE / 14.24.8a â€” completed-plan timings.
                    // Values are computed in KMC.Engine; drawing never solves.
                    context.Graphics.DrawString("SOLVER PERFORMANCE",
                        context.SmallFont, dim, x, y); y += lineHeight;
                    context.Graphics.DrawString("LAMBERT + SOI  " +
                        _moonPreview.LambertAndSoiMilliseconds.ToString() + " ms",
                        context.SmallFont, dim, x, y); y += lineHeight;
                    context.Graphics.DrawString("PE CORRECTION  " +
                        _moonPreview.CorrectionMilliseconds.ToString() + " ms",
                        context.SmallFont, dim, x, y); y += lineHeight;
                    context.Graphics.DrawString("TOTAL  " +
                        _moonPreview.TotalPlanningMilliseconds.ToString() + " ms",
                        context.SmallFont, dim, x, y); y += lineHeight;
                }
                else
                {
                    context.Graphics.DrawString(_moonPreviewRunning ?
                        "SEARCH IN PROGRESS..." : _moonPreviewStatus,
                        context.SmallFont, dim, x, y); y += lineHeight;
                }
                _moonCalculateButton = new Rectangle(x, y + 6, 245, 26);
                DrawButton(context, _moonCalculateButton, "CALCULATE MOON TRANSFER");
                y += lineHeight + 34;
                context.Graphics.DrawString(_moonPreview != null ?
                    "VERIFIED MOON PLAN - CREATE KSP NODE BELOW" :
                    "CALCULATE VERIFIED PLAN BEFORE NODE CREATION",
                    context.SmallFont, dim, x, y);
            }
        }

        private void StartMoonTransferCalculation()
        {
            if (_moonPreviewRunning || _moonPreviewPacket == null ||
                _moonPreviewDestination == null ||
                !IsFinitePositive(_moonPreviewRadius)) return;
            // Copy the raw protocol packet on the UI thread, so the worker does
            // not read a mutable telemetry snapshot belonging to the receiver.
            string snapshot = _moonPreviewPacket.Serialize();
            string destinationName = _moonPreviewDestination.Name;
            double pe = _moonPreviewRadius;
            string key = _moonPreviewKey;
            int generation = System.Threading.Interlocked.Increment(ref _moonPreviewGeneration);
            _moonPreviewRunning = true;
            _moonPreviewStatus = "SEARCH IN PROGRESS...";
            System.Threading.Tasks.Task.Run(() =>
            {
                MoonTransferPlan plan = null;
                OrbitMapPacket solvedSnapshot = null;
                string state = "NO VERIFIED MOON PLAN IN SEARCH WINDOW";
                try
                {
                    OrbitMapPacket packet;
                    if (OrbitMapPacket.TryParse(snapshot, out packet))
                    {
                        OrbitMapBody destination = null;
                        for (int i = 0; i < packet.Bodies.Count; i++)
                            if (packet.Bodies[i] != null &&
                                string.Equals(packet.Bodies[i].Name, destinationName,
                                    StringComparison.OrdinalIgnoreCase))
                            { destination = packet.Bodies[i]; break; }
                        if (destination != null &&
                            OrbitMapNavigationAdapter.TryPlanMoonPreview(
                                packet, destination, pe, out plan))
                        {
                            state = "VERIFIED PLAN AVAILABLE";
                            solvedSnapshot = packet;
                        }
                    }
                }
                catch (Exception)
                {
                    state = "MOON PLAN CALCULATION FAILED";
                }
                // Keep the completion state, including a no-solution diagnostic,
                // until the operator changes the vessel, destination, or Pe.
                // Do not allow an old worker to replace a newer selection.
                if (System.Threading.Interlocked.CompareExchange(
                        ref _moonPreviewGeneration, generation, generation) == generation &&
                    string.Equals(_moonPreviewKey, key, StringComparison.Ordinal))
                {
                    _moonSolvedPacket = solvedSnapshot;
                    _moonPreview = plan;
                    _moonPreviewStatus = state;
                    _moonPreviewRunning = false;
                }
                // A stale worker must not clear a newer worker's running flag.
            });
        }
        private void ResetLambertPreview()
        {
            _lambertPreview = null;
            _lambertEjectionPreview = null;
            _parkingAwareLambertPreview = null;
            _finiteSoiCorrection = null;
            _targetSoiShooting = null;
            _targetSoiShootingFailureText = string.Empty;
            _coupledFiniteSoiResult = null;
            _coupledFiniteSoiFailureText = string.Empty;
            _lambertPreviewAttempted = false;
            _lambertPreviewOriginName = string.Empty;
            _lambertPreviewDestinationName = string.Empty;
            _lambertPreviewMuSource = string.Empty;
            _lambertPreviewHohmannDepartureUt = double.NaN;
        }

        private void EnsureLambertPreview(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            OrbitMapBody destination,
            TransferWindowSolution hohmann)
        {
            if (packet == null || origin == null ||
                destination == null || hohmann == null)
            {
                ResetLambertPreview();
                return;
            }

            bool sameIdentity =
                _lambertPreviewAttempted &&
                string.Equals(
                    _lambertPreviewOriginName,
                    origin.Name,
                    StringComparison.OrdinalIgnoreCase) &&
                string.Equals(
                    _lambertPreviewDestinationName,
                    destination.Name,
                    StringComparison.OrdinalIgnoreCase);

            bool sameAnchor =
                sameIdentity &&
                !double.IsNaN(_lambertPreviewHohmannDepartureUt) &&
                Math.Abs(
                    _lambertPreviewHohmannDepartureUt -
                    hohmann.DepartureUniversalTimeSeconds) <= 60.0;

            bool previewStillFuture =
                _lambertPreview == null ||
                _lambertPreview.DepartureUniversalTimeSeconds >
                    packet.UniversalTimeSeconds + 1.0;

            if (sameAnchor && previewStillFuture)
                return;

            _lambertPreview = null;
            _lambertEjectionPreview = null;
            _parkingAwareLambertPreview = null;
            _finiteSoiCorrection = null;
            _targetSoiShooting = null;
            _targetSoiShootingFailureText = string.Empty;
            _coupledFiniteSoiResult = null;
            _coupledFiniteSoiFailureText = string.Empty;
            _lambertPreviewAttempted = true;
            _lambertPreviewOriginName = origin.Name ?? string.Empty;
            _lambertPreviewDestinationName =
                destination.Name ?? string.Empty;
            _lambertPreviewHohmannDepartureUt =
                hohmann.DepartureUniversalTimeSeconds;
            _lambertPreviewMuSource = string.Empty;

            TransferSearchSolution preview;
            string muSource;

            if (OrbitMapNavigationAdapter.TryCalculateLambertPreview(
                    packet,
                    origin,
                    destination,
                    hohmann,
                    out preview,
                    out muSource))
            {
                _lambertPreview = preview;
                _lambertPreviewMuSource = muSource ?? string.Empty;

                ParkingOrbitAwareTransferSolution parkingAware;
                string parkingAwareMuSource;
                if (OrbitMapNavigationAdapter.TryCalculateParkingAwareLambertPreview(
                        packet,
                        origin,
                        destination,
                        hohmann,
                        out parkingAware,
                        out parkingAwareMuSource))
                {
                    _parkingAwareLambertPreview = parkingAware;
                    _lambertEjectionPreview = parkingAware.Ejection;

                    FiniteSoiDepartureCorrectionResult correction;

                    if (MapFiniteSoiCorrectionAdapter.TryOptimize(
                            packet,
                            origin,
                            parkingAware,
                            out correction))
                    {
                        _finiteSoiCorrection = correction;

                        if (correction.CorrectedEjection != null)
                            _lambertEjectionPreview =
                                correction.CorrectedEjection;
                    }

                    CoupledFiniteSoiResult coupledResult;
                    string coupledFailure;

                    if (MapCoupledFiniteSoiAdapter.TrySolve(
                            packet,
                            origin,
                            destination,
                            parkingAware.Transfer,
                            parkingAware.Ejection,
                            ResolveRequestedPeriapsisRadius(destination),
                            out coupledResult,
                            out coupledFailure))
                    {
                        _coupledFiniteSoiResult = coupledResult;
                        _coupledFiniteSoiFailureText = string.Empty;
                    }
                    else
                    {
                        _coupledFiniteSoiFailureText =
                            coupledFailure ?? string.Empty;
                    }

                    TargetSoiShootingResult shooting;
                    string shootingFailure;

                    if (MapTargetSoiShootingAdapter.TrySolve(
                            packet,
                            origin,
                            destination,
                            parkingAware,
                            _lambertEjectionPreview,
                            out shooting,
                            out shootingFailure))
                    {
                        _targetSoiShooting = shooting;
                        _targetSoiShootingFailureText = string.Empty;

                        if (shooting.CorrectedEjection != null)
                            _lambertEjectionPreview =
                                shooting.CorrectedEjection;
                    }
                    else
                    {
                        _targetSoiShootingFailureText =
                            shootingFailure ?? string.Empty;
                    }
                }
                else
                {
                    LambertParkingOrbitEjectionSolution ejectionPreview;
                    if (OrbitMapNavigationAdapter.TryCalculateLambertParkingOrbitEjectionPreview(
                            packet,
                            origin,
                            preview,
                            out ejectionPreview))
                    {
                        _lambertEjectionPreview = ejectionPreview;

                        /*
                         * General 3D bootstrap fallback.
                         *
                         * A high-inclination/eccentric destination can produce a
                         * perfectly valid Lambert + local 3D ejection while the
                         * parking-aware finite-SOI ranking rejects every coarse
                         * candidate. Do not drop back to the legacy prograde-only
                         * path in that case. Let the target-SOI shooting solver
                         * repair the full P/N/R burn directly from the valid
                         * Lambert ejection seed.
                         */
                        CoupledFiniteSoiResult directCoupledResult;
                        string directCoupledFailure;

                        if (MapCoupledFiniteSoiAdapter.TrySolve(
                                packet,
                                origin,
                                destination,
                                preview,
                                ejectionPreview,
                                ResolveRequestedPeriapsisRadius(destination),
                                out directCoupledResult,
                                out directCoupledFailure))
                        {
                            _coupledFiniteSoiResult = directCoupledResult;
                            _coupledFiniteSoiFailureText = string.Empty;
                        }
                        else
                        {
                            _coupledFiniteSoiFailureText =
                                directCoupledFailure ?? string.Empty;
                        }

                        TargetSoiShootingResult directShooting;
                        string directShootingFailure;

                        if (MapTargetSoiShootingAdapter.TrySolve(
                                packet,
                                origin,
                                destination,
                                preview,
                                ejectionPreview,
                                out directShooting,
                                out directShootingFailure))
                        {
                            _targetSoiShooting = directShooting;
                            _targetSoiShootingFailureText = string.Empty;

                            if (directShooting.CorrectedEjection != null)
                                _lambertEjectionPreview =
                                    directShooting.CorrectedEjection;
                        }
                        else
                        {
                            _targetSoiShootingFailureText =
                                directShootingFailure ?? string.Empty;
                        }
                    }
                }
            }
        }

        private void DrawTransferNodeControls(
            MissionRenderContext context,
            Rectangle plannerPanel)
        {
            int left = plannerPanel.Left + 12;
            int width = Math.Max(1, plannerPanel.Width - 24);
            int buttonHeight = 30;
            int buttonTop = plannerPanel.Bottom - 42;

            string state = _transferNodeActionText;
            string detail = string.Empty;
            bool sameSubmittedCandidate =
                IsSameAsSubmittedTransferCandidate();

            ManeuverUplinkStatusSnapshot status = null;

            if (sameSubmittedCandidate &&
                !string.IsNullOrWhiteSpace(_lastTransferPlanId))
            {
                status =
                    ManeuverUplinkStatusStore.GetForPlan(
                        _lastTransferPlanId);

                if (status != null &&
                    status.UpdatedUtc != DateTime.MinValue)
                {
                    state = status.State ?? string.Empty;
                    detail = status.Detail ?? string.Empty;
                }
            }
            else if (!string.IsNullOrWhiteSpace(_lastTransferPlanId) &&
                     HasProductionNodeCandidate())
            {
                state = "NEW SOLUTION READY";
                detail = "PREVIOUS NODE DOES NOT MATCH CURRENT CANDIDATE";
            }

            bool rejected =
                string.Equals(state, "REJECTED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(state, "NOT SENT", StringComparison.OrdinalIgnoreCase) ||
                state.StartsWith("UPLINK FAILED", StringComparison.OrdinalIgnoreCase);

            bool candidateLocked =
                sameSubmittedCandidate &&
                !string.IsNullOrWhiteSpace(_lastTransferPlanId) &&
                !rejected;

            if (HasProductionNodeCandidate())
            {
                const int controlGap = 12;
                int singleButtonWidth =
                    Math.Min(
                        width,
                        Math.Max(
                            250,
                            MeasureButtonWidth(
                                context.Graphics,
                                context.SmallFont,
                                "CREATE KSP NODE")));

                int primaryRequiredWidth =
                    Math.Max(
                        MeasureButtonWidth(
                            context.Graphics,
                            context.SmallFont,
                            "NODE CREATED"),
                        MeasureButtonWidth(
                            context.Graphics,
                            context.SmallFont,
                            "NODE UPLINKED"));

                int secondaryRequiredWidth =
                    Math.Max(
                        MeasureButtonWidth(
                            context.Graphics,
                            context.SmallFont,
                            "REFINE KSP NODE"),
                        MeasureButtonWidth(
                            context.Graphics,
                            context.SmallFont,
                            "ENCOUNTER ACHIEVED"));

                int pairedAvailableWidth =
                    Math.Max(
                        2,
                        width - controlGap);

                int primaryButtonWidth =
                    primaryRequiredWidth;
                int secondaryButtonWidth =
                    secondaryRequiredWidth;

                if (primaryButtonWidth + secondaryButtonWidth > pairedAvailableWidth)
                {
                    double requestedTotal =
                        Math.Max(
                            1.0,
                            primaryButtonWidth + secondaryButtonWidth);

                    primaryButtonWidth =
                        Math.Max(
                            1,
                            (int)Math.Floor(
                                pairedAvailableWidth *
                                (primaryButtonWidth / requestedTotal)));

                    secondaryButtonWidth =
                        Math.Max(
                            1,
                            pairedAvailableWidth -
                            primaryButtonWidth);
                }

                Rectangle primaryButton =
                    new Rectangle(
                        left,
                        buttonTop,
                        candidateLocked ? primaryButtonWidth : singleButtonWidth,
                        buttonHeight);

                if (candidateLocked)
                {
                    _createTransferNodeButton = Rectangle.Empty;

                    string label =
                        string.Equals(state, "NODE VERIFIED", StringComparison.OrdinalIgnoreCase)
                            ? "NODE CREATED"
                            : "NODE UPLINKED";

                    DrawInactiveButton(
                        context,
                        primaryButton,
                        label);

                    bool assessmentReady =
                        status != null &&
                        status.NodeExists &&
                        status.TransferAssessmentAvailable;

                    if (assessmentReady)
                    {
                        Rectangle secondaryButton =
                            new Rectangle(
                                primaryButton.Right + controlGap,
                                buttonTop,
                                secondaryButtonWidth,
                                buttonHeight);

                        if (status.TargetEncounter)
                        {
                            _refineTransferNodeButton = Rectangle.Empty;
                            DrawInactiveButton(
                                context,
                                secondaryButton,
                                "ENCOUNTER ACHIEVED");
                        }
                        else if (_submittedTransferUsedCoupledAuthority)
                        {
                            _refineTransferNodeButton = Rectangle.Empty;
                            DrawInactiveButton(
                                context,
                                secondaryButton,
                                "COUPLED AUTHORITY - NO REFINE");
                        }
                        else if (_submittedTransferUsedLambertAuthority)
                        {
                            _refineTransferNodeButton = Rectangle.Empty;
                            DrawInactiveButton(
                                context,
                                secondaryButton,
                                "LAMBERT AUTHORITY - NO REFINE");
                        }
                        else
                        {
                            _refineTransferNodeButton = secondaryButton;
                            DrawButton(
                                context,
                                _refineTransferNodeButton,
                                "REFINE KSP NODE");
                        }
                    }
                }
                else
                {
                    _createTransferNodeButton = primaryButton;

                    DrawButton(
                        context,
                        _createTransferNodeButton,
                        "CREATE KSP NODE");
                }
            }

            using (SolidBrush dim = new SolidBrush(context.DimPhosphorColor))
            using (SolidBrush bright = new SolidBrush(context.PhosphorColor))
            {
                int statusFontHeight =
                    (int)Math.Ceiling(
                        context.SmallFont.GetHeight(
                            context.Graphics));
                int statusLineSpacing =
                    statusFontHeight + 6;
                const int statusButtonGap = 10;

                bool hasExecutionSummary =
                    status != null &&
                    status.UpdatedUtc != DateTime.MinValue &&
                    sameSubmittedCandidate;

                int executionLineCount =
                    hasExecutionSummary
                        ? 6
                        : 1;

                int statusBlockBottom =
                    buttonTop -
                    statusButtonGap;
                int statusBlockHeight =
                    (executionLineCount - 1) * statusLineSpacing +
                    statusFontHeight;
                int statusY =
                    statusBlockBottom -
                    statusBlockHeight;
                int nextLineY = statusY;

                using (Pen separatorPen =
                    new Pen(context.DimPhosphorColor))
                {
                    int separatorY =
                        statusY - 10;

                    context.Graphics.DrawLine(
                        separatorPen,
                        left,
                        separatorY,
                        left + width,
                        separatorY);
                }

                if (!hasExecutionSummary)
                {
                    context.Graphics.DrawString(
                        "NODE STATUS  " +
                        (string.IsNullOrWhiteSpace(state)
                            ? "---"
                            : state),
                        context.SmallFont,
                        bright,
                        left,
                        nextLineY);
                    return;
                }

                string targetName =
                    string.IsNullOrWhiteSpace(status.TargetBodyName)
                        ? _selectedTransferBodyName
                        : status.TargetBodyName;

                OrbitMapPacket livePacket;
                DateTime liveReceivedUtc;
                double currentUt = double.NaN;
                double targetBodyRadius = double.NaN;

                if (OrbitMapSnapshotStore.TryGetLatest(
                        out livePacket,
                        out liveReceivedUtc) &&
                    livePacket != null)
                {
                    currentUt =
                        livePacket.UniversalTimeSeconds;

                    OrbitMapBody liveTarget =
                        FindBody(
                            livePacket.Bodies,
                            targetName);

                    if (liveTarget != null &&
                        IsFinitePositive(
                            liveTarget.RadiusMeters))
                    {
                        targetBodyRadius =
                            liveTarget.RadiusMeters;
                    }
                }

                double burnInSeconds =
                    status.NodeExists &&
                    IsFinite(status.NodeUniversalTimeSeconds) &&
                    IsFinite(currentUt)
                        ? status.NodeUniversalTimeSeconds -
                          currentUt
                        : double.NaN;

                double totalDv =
                    IsFinite(status.ProgradeDeltaVMetersPerSecond) &&
                    IsFinite(status.NormalDeltaVMetersPerSecond) &&
                    IsFinite(status.RadialDeltaVMetersPerSecond)
                        ? Math.Sqrt(
                            status.ProgradeDeltaVMetersPerSecond *
                            status.ProgradeDeltaVMetersPerSecond +
                            status.NormalDeltaVMetersPerSecond *
                            status.NormalDeltaVMetersPerSecond +
                            status.RadialDeltaVMetersPerSecond *
                            status.RadialDeltaVMetersPerSecond)
                        : double.NaN;

                double desiredPeRadius = double.NaN;

                if (_submittedTransferUsedCoupledAuthority &&
                    _coupledFiniteSoiResult != null &&
                    _coupledFiniteSoiResult.TargetAssessment != null &&
                    IsFinitePositive(
                        _coupledFiniteSoiResult
                            .TargetAssessment
                            .DesiredPeriapsisRadiusMeters))
                {
                    desiredPeRadius =
                        _coupledFiniteSoiResult
                            .TargetAssessment
                            .DesiredPeriapsisRadiusMeters;
                }

                string targetPeText =
                    IsFinitePositive(desiredPeRadius) &&
                    IsFinitePositive(targetBodyRadius)
                        ? FormatSystemDistance(
                            Math.Max(
                                0.0,
                                desiredPeRadius -
                                targetBodyRadius))
                        : "---";

                string actualPeText =
                    status.TransferAssessmentAvailable &&
                    IsFinitePositive(status.ClosestApproachMeters) &&
                    IsFinitePositive(targetBodyRadius)
                        ? FormatSystemDistance(
                            Math.Max(
                                0.0,
                                status.ClosestApproachMeters -
                                targetBodyRadius))
                        : "---";

                string nextAction;

                if (!status.NodeExists)
                {
                    nextAction =
                        "VERIFY BURN / COAST STATUS";
                }
                else if (!IsFinite(burnInSeconds))
                {
                    nextAction =
                        "EXECUTE MANEUVER NODE";
                }
                else if (burnInSeconds > 60.0)
                {
                    nextAction =
                        "EXECUTE MANEUVER NODE";
                }
                else if (burnInSeconds >= -300.0)
                {
                    nextAction =
                        "EXECUTE MANEUVER NODE NOW";
                }
                else
                {
                    nextAction =
                        "NODE PAST DUE - REVIEW MANEUVER";
                }

                context.Graphics.DrawString(
                    "TRANSFER EXECUTION  " +
                    (string.IsNullOrWhiteSpace(targetName)
                        ? "---"
                        : targetName),
                    context.SmallFont,
                    bright,
                    left,
                    nextLineY);
                nextLineY += statusLineSpacing;

                context.Graphics.DrawString(
                    (string.IsNullOrWhiteSpace(state)
                        ? "NODE STATUS ---"
                        : state) +
                    (string.IsNullOrWhiteSpace(detail)
                        ? string.Empty
                        : "  /  " + detail),
                    context.SmallFont,
                    dim,
                    left,
                    nextLineY);
                nextLineY += statusLineSpacing;

                context.Graphics.DrawString(
                    "BURN IN " +
                    (IsFinite(burnInSeconds)
                        ? (burnInSeconds >= 0.0
                            ? FormatTransferInterval(burnInSeconds)
                            : "PAST " +
                              FormatTransferInterval(
                                  Math.Abs(burnInSeconds)))
                        : "---") +
                    "  TOTAL DV " +
                    (IsFinite(totalDv)
                        ? totalDv.ToString("0.0") + " m/s"
                        : "---"),
                    context.SmallFont,
                    dim,
                    left,
                    nextLineY);
                nextLineY += statusLineSpacing;

                const string encounterLabel =
                    "ENCOUNTER ";
                context.Graphics.DrawString(
                    encounterLabel,
                    context.SmallFont,
                    dim,
                    left,
                    nextLineY);

                SizeF encounterLabelSize =
                    context.Graphics.MeasureString(
                        encounterLabel,
                        context.SmallFont);

                string encounterValue =
                    status.TransferAssessmentAvailable
                        ? (status.TargetEncounter
                            ? "YES"
                            : "NO")
                        : "---";

                using (SolidBrush encounterValueBrush =
                    new SolidBrush(
                        status.TransferAssessmentAvailable
                            ? (status.TargetEncounter
                                ? Color.LimeGreen
                                : Color.Red)
                            : context.DimPhosphorColor))
                {
                    context.Graphics.DrawString(
                        encounterValue,
                        context.SmallFont,
                        encounterValueBrush,
                        left + encounterLabelSize.Width,
                        nextLineY);
                }

                float afterEncounter =
                    left +
                    encounterLabelSize.Width +
                    context.Graphics.MeasureString(
                        encounterValue,
                        context.SmallFont).Width +
                    22.0f;

                context.Graphics.DrawString(
                    "TARGET ALT " +
                    targetPeText,
                    context.SmallFont,
                    dim,
                    afterEncounter,
                    nextLineY);
                nextLineY += statusLineSpacing;

                context.Graphics.DrawString(
                    "KSP PE ALT " +
                    actualPeText +
                    (status.TransferAssessmentAvailable &&
                     IsFinitePositive(status.ClosestApproachMeters)
                        ? "  @ UT " +
                          FormatMissionTime(
                              status
                                .ClosestApproachUniversalTimeSeconds)
                        : string.Empty),
                    context.SmallFont,
                    dim,
                    left,
                    nextLineY);
                nextLineY += statusLineSpacing;

                context.Graphics.DrawString(
                    "NEXT ACTION  " +
                    nextAction,
                    context.SmallFont,
                    bright,
                    left,
                    nextLineY);
            }
        }

        private LambertParkingOrbitEjectionSolution GetProductionCoupledEjection()
        {
            return IsCoupledProductionReady(_coupledFiniteSoiResult)
                ? _coupledFiniteSoiResult.FinalEjection
                : null;
        }

        private bool HasProductionNodeCandidate()
        {
            if (_moonPreview != null && !_moonPreviewRunning &&
                _moonPreviewDestination != null && _moonPreviewPacket != null &&
                MoonTransferRoute.Classify(_moonPreviewPacket.ReferenceBodyName,
                    _moonPreviewDestination.Name, _moonPreviewDestination.ParentName) ==
                    TransferRouteKind.SamePrimaryMoon)
                return true;
            if (GetProductionCoupledEjection() != null)
                return true;

            // A manual periapsis is an operator constraint. Never silently
            // fall back to a path that was solved for the automatic target.
            if (IsManualTargetPeriapsis())
                return false;

            return GetProductionLambertEjection() != null ||
                _transferNodeCandidate != null;
        }

        private static bool IsCoupledProductionReady(
            CoupledFiniteSoiResult result)
        {
            if (result == null ||
                !result.FeasibilityPassSucceeded ||
                !result.BPlaneInitializationApplied ||
                !result.SourceOutbound ||
                !result.TargetInbound ||
                !string.Equals(
                    result.Stage,
                    "B-PLANE / PE SOLVED",
                    StringComparison.Ordinal) ||
                result.FinalEjection == null ||
                result.TargetAssessment == null ||
                !result.TargetAssessment.PredictedEncounter ||
                result.TargetAssessment.PredictedCollision)
            {
                return false;
            }

            LambertParkingOrbitEjectionSolution ejection =
                result.FinalEjection;

            if (!IsFinitePositive(ejection.BurnUniversalTimeSeconds) ||
                !IsFinite(ejection.ProgradeDeltaVMetersPerSecond) ||
                !IsFinite(ejection.NormalDeltaVMetersPerSecond) ||
                !IsFinite(ejection.RadialDeltaVMetersPerSecond) ||
                !IsFinitePositive(ejection.TotalDeltaVMetersPerSecond) ||
                !IsFinite(result.SourceInterfacePositionErrorMeters) ||
                !IsFinite(result.SourceInterfaceVelocityErrorMetersPerSecond) ||
                !IsFinite(result.SplitVelocityMismatchMetersPerSecond) ||
                !IsFinite(result.TargetInterfaceErrorMeters) ||
                !IsFinite(result.TargetPeriapsisErrorMeters) ||
                !IsFinite(result.TargetBPlaneMagnitudeErrorMeters))
            {
                return false;
            }

            if (result.SourceInterfacePositionErrorMeters > 1000.0 ||
                result.SourceInterfaceVelocityErrorMetersPerSecond > 5.0 ||
                result.SplitVelocityMismatchMetersPerSecond > 5.0 ||
                result.TargetInterfaceErrorMeters > 1000.0)
            {
                return false;
            }

            double desiredPe =
                result.TargetAssessment.DesiredPeriapsisRadiusMeters;
            double desiredB =
                result.TargetAssessment.DesiredBPlaneRadiusMeters;

            if (!IsFinitePositive(desiredPe) ||
                !IsFinitePositive(desiredB))
            {
                return false;
            }

            double peTolerance = Math.Max(1000.0, desiredPe * 0.002);
            double bTolerance = Math.Max(1000.0, desiredB * 0.002);

            return result.TargetPeriapsisErrorMeters <= peTolerance &&
                result.TargetBPlaneMagnitudeErrorMeters <= bTolerance;
        }

        private LambertParkingOrbitEjectionSolution GetProductionLambertEjection()
        {
            if (_targetSoiShooting != null &&
                _targetSoiShooting.CorrectedEjection != null)
            {
                return
                    _targetSoiShooting.CorrectedEjection;
            }

            if (_finiteSoiCorrection != null &&
                _finiteSoiCorrection.CorrectedEjection != null)
            {
                return
                    _finiteSoiCorrection.CorrectedEjection;
            }

            return
                _parkingAwareLambertPreview != null
                    ? _parkingAwareLambertPreview.Ejection
                    : null;
        }

        private bool IsSameAsSubmittedTransferCandidate()
        {
            if (string.IsNullOrWhiteSpace(_submittedTransferDestinationName) ||
                !string.Equals(
                    _submittedTransferDestinationName,
                    _selectedTransferBodyName,
                    StringComparison.OrdinalIgnoreCase) ||
                double.IsNaN(_submittedTransferNodeUt) ||
                double.IsNaN(_submittedTransferProgradeDv) ||
                double.IsNaN(_submittedTransferNormalDv) ||
                double.IsNaN(_submittedTransferRadialDv))
            {
                return false;
            }

            if (_submittedTransferUsedCoupledAuthority)
            {
                LambertParkingOrbitEjectionSolution ejection =
                    GetProductionCoupledEjection();

                if (ejection == null)
                    return false;

                return
                    Math.Abs(
                        ejection.BurnUniversalTimeSeconds -
                        _submittedTransferNodeUt) <= 120.0 &&
                    Math.Abs(
                        ejection.ProgradeDeltaVMetersPerSecond -
                        _submittedTransferProgradeDv) <= 5.0 &&
                    Math.Abs(
                        ejection.NormalDeltaVMetersPerSecond -
                        _submittedTransferNormalDv) <= 5.0 &&
                    Math.Abs(
                        ejection.RadialDeltaVMetersPerSecond -
                        _submittedTransferRadialDv) <= 5.0;
            }

            if (_submittedTransferUsedLambertAuthority)
            {
                LambertParkingOrbitEjectionSolution ejection =
                    GetProductionLambertEjection();

                if (ejection == null)
                    return false;

                return
                    Math.Abs(
                        ejection.BurnUniversalTimeSeconds -
                        _submittedTransferNodeUt) <= 120.0 &&
                    Math.Abs(
                        ejection.ProgradeDeltaVMetersPerSecond -
                        _submittedTransferProgradeDv) <= 5.0 &&
                    Math.Abs(
                        ejection.NormalDeltaVMetersPerSecond -
                        _submittedTransferNormalDv) <= 5.0 &&
                    Math.Abs(
                        ejection.RadialDeltaVMetersPerSecond -
                        _submittedTransferRadialDv) <= 5.0;
            }

            if (_transferNodeCandidate == null)
                return false;

            /*
             * Keep the already-created legacy node locked across tiny
             * live-planner drift while still allowing a materially changed
             * solution to expose CREATE KSP NODE again.
             */
            return
                Math.Abs(
                    _transferNodeCandidate.NodeUniversalTimeSeconds -
                    _submittedTransferNodeUt) <= 120.0 &&
                Math.Abs(
                    _transferNodeCandidate.ProgradeDeltaVMetersPerSecond -
                    _submittedTransferProgradeDv) <= 5.0 &&
                Math.Abs(_submittedTransferNormalDv) <= 5.0 &&
                Math.Abs(_submittedTransferRadialDv) <= 5.0;
        }

        private static void DrawInactiveButton(
            MissionRenderContext context,
            Rectangle r,
            string text)
        {
            using (Pen pen = new Pen(context.DimPhosphorColor))
                context.Graphics.DrawRectangle(pen, r);

            using (SolidBrush brush = new SolidBrush(context.DimPhosphorColor))
            using (StringFormat format = new StringFormat())
            {
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Center;
                context.Graphics.DrawString(
                    text,
                    context.SmallFont,
                    brush,
                    r,
                    format);
            }
        }

        private static ManeuverUplinkPacket BuildProductionNodePacket(
            string vesselId,
            string destinationBodyName,
            LambertParkingOrbitEjectionSolution coupledEjection,
            LambertParkingOrbitEjectionSolution lambertEjection,
            ManeuverUplinkPacket legacyCandidate,
            string planId,
            out bool usedCoupledAuthority,
            out bool usedLambertAuthority)
        {
            usedCoupledAuthority = false;
            usedLambertAuthority = false;

            LambertParkingOrbitEjectionSolution authoritativeEjection =
                coupledEjection ?? lambertEjection;

            if (authoritativeEjection != null)
            {
                usedCoupledAuthority = coupledEjection != null;
                usedLambertAuthority = !usedCoupledAuthority;

                return
                    new ManeuverUplinkPacket
                    {
                        VesselId = vesselId ?? string.Empty,
                        PlanId = planId ?? string.Empty,
                        NodeUniversalTimeSeconds =
                            authoritativeEjection.BurnUniversalTimeSeconds,
                        ProgradeDeltaVMetersPerSecond =
                            authoritativeEjection.ProgradeDeltaVMetersPerSecond,
                        NormalDeltaVMetersPerSecond =
                            authoritativeEjection.NormalDeltaVMetersPerSecond,
                        RadialDeltaVMetersPerSecond =
                            authoritativeEjection.RadialDeltaVMetersPerSecond,
                        TargetBodyName =
                            destinationBodyName ?? string.Empty,
                        Operation = "CREATE"
                    };
            }

            if (legacyCandidate == null)
                return null;

            return
                new ManeuverUplinkPacket
                {
                    VesselId =
                        string.IsNullOrWhiteSpace(vesselId)
                            ? legacyCandidate.VesselId
                            : vesselId,
                    PlanId = planId ?? string.Empty,
                    NodeUniversalTimeSeconds =
                        legacyCandidate.NodeUniversalTimeSeconds,
                    ProgradeDeltaVMetersPerSecond =
                        legacyCandidate.ProgradeDeltaVMetersPerSecond,
                    NormalDeltaVMetersPerSecond = 0.0,
                    RadialDeltaVMetersPerSecond = 0.0,
                    TargetBodyName =
                        string.IsNullOrWhiteSpace(destinationBodyName)
                            ? legacyCandidate.TargetBodyName
                            : destinationBodyName,
                    Operation = "CREATE"
                };
        }

        private void UploadMoonTransferNode()
        {
            if (_moonPreview == null || _moonPreviewRunning ||
                _moonPreviewPacket == null || _moonSolvedPacket == null ||
                _moonPreviewDestination == null ||
                !string.Equals(_moonPreviewDestination.Name,
                    _selectedTransferBodyName, StringComparison.OrdinalIgnoreCase))
            {
                _transferNodeActionText = "CALCULATE VERIFIED MOON PLAN FIRST";
                return;
            }
            string planId = "MAP-MOON-" +
                SanitizePlanToken(_selectedTransferBodyName) + "-" +
                Guid.NewGuid().ToString("N").Substring(0, 8).ToUpperInvariant();
            if (_moonPreview.Correction.Injection.DepartureUniversalTimeSeconds <=
                    _moonPreviewPacket.UniversalTimeSeconds + 10.0 ||
                _moonPreviewPacket.ActiveOrbit == null ||
                _moonSolvedPacket.ActiveOrbit == null ||
                Math.Abs(_moonPreviewPacket.ActiveOrbit.SemiMajorAxisMeters -
                    _moonSolvedPacket.ActiveOrbit.SemiMajorAxisMeters) >
                    Math.Abs(_moonSolvedPacket.ActiveOrbit.SemiMajorAxisMeters) * 0.001 ||
                Math.Abs(_moonPreviewPacket.ActiveOrbit.InclinationDegrees -
                    _moonSolvedPacket.ActiveOrbit.InclinationDegrees) > 0.1)
            {
                _transferNodeActionText = "MOON PLAN EXPIRED / RE-CALCULATE";
                return;
            }
            ManeuverUplinkPacket packet;
            if (!OrbitMapNavigationAdapter.TryBuildMoonNodePacket(
                    _moonSolvedPacket, _moonPreview, _selectedTransferBodyName,
                    planId, out packet) ||
                !string.Equals(packet.VesselId, _currentTransferVesselId,
                    StringComparison.OrdinalIgnoreCase))
            {
                _transferNodeActionText = "MOON NODE STALE / RE-CALCULATE";
                return;
            }
            string response;
            bool sent = TransferPlannerManeuverUplink.Send(packet, out response);
            _transferNodeActionText = string.IsNullOrWhiteSpace(response)
                ? (sent ? "MOON NODE UPLINK SENT" : "MOON NODE UPLINK FAILED")
                : response;
            if (!sent) return;
            _lastTransferPlanId = planId;
            _submittedTransferDestinationName = _selectedTransferBodyName;
            _submittedTransferNodeUt = packet.NodeUniversalTimeSeconds;
            _submittedTransferProgradeDv = packet.ProgradeDeltaVMetersPerSecond;
            _submittedTransferNormalDv = packet.NormalDeltaVMetersPerSecond;
            _submittedTransferRadialDv = packet.RadialDeltaVMetersPerSecond;
            _submittedTransferUsedCoupledAuthority = false;
            _submittedTransferUsedLambertAuthority = false;
            TransferManeuverPlanBridge.RegisterAndPromote(
                packet, _selectedTransferBodyName);
        }
        private void UploadTransferNode()
        {
            if (_moonPreview != null && _moonPreviewDestination != null &&
                MoonTransferRoute.Classify(_moonPreviewPacket.ReferenceBodyName,
                    _moonPreviewDestination.Name, _moonPreviewDestination.ParentName) ==
                    TransferRouteKind.SamePrimaryMoon)
            {
                UploadMoonTransferNode();
                return;
            }
            LambertParkingOrbitEjectionSolution coupledEjection =
                GetProductionCoupledEjection();

            if (IsManualTargetPeriapsis() && coupledEjection == null)
            {
                _transferNodeActionText =
                    "CUSTOM PE REQUIRES COUPLED SOLUTION";
                return;
            }

            LambertParkingOrbitEjectionSolution lambertEjection =
                GetProductionLambertEjection();

            if (coupledEjection == null &&
                lambertEjection == null &&
                _transferNodeCandidate == null)
            {
                _transferNodeActionText =
                    "NO VALID NODE CANDIDATE";
                return;
            }

            string planId =
                "MAP-XFER-" +
                SanitizePlanToken(_selectedTransferBodyName) +
                "-" +
                Guid.NewGuid().ToString("N").Substring(0, 8).ToUpperInvariant();

            string vesselId =
                !string.IsNullOrWhiteSpace(_currentTransferVesselId)
                    ? _currentTransferVesselId
                    : (_transferNodeCandidate != null
                        ? _transferNodeCandidate.VesselId
                        : string.Empty);

            bool usedCoupledAuthority;
            bool usedLambertAuthority;

            ManeuverUplinkPacket packet =
                BuildProductionNodePacket(
                    vesselId,
                    _selectedTransferBodyName,
                    coupledEjection,
                    lambertEjection,
                    _transferNodeCandidate,
                    planId,
                    out usedCoupledAuthority,
                    out usedLambertAuthority);

            if (packet == null)
            {
                _transferNodeActionText =
                    "NO VALID NODE CANDIDATE";
                return;
            }

            if (usedCoupledAuthority &&
                _coupledFiniteSoiResult != null &&
                _coupledFiniteSoiResult.TargetAssessment != null &&
                IsFinitePositive(
                    _coupledFiniteSoiResult.TargetAssessment.DesiredPeriapsisRadiusMeters))
            {
                packet.DesiredPeriapsisRadiusMeters =
                    _coupledFiniteSoiResult.TargetAssessment.DesiredPeriapsisRadiusMeters;
            }

            string resultText;
            bool sent =
                TransferPlannerManeuverUplink.Send(
                    packet,
                    out resultText);

            _lastTransferPlanId =
                packet.PlanId;

            if (sent)
            {
                _submittedTransferDestinationName =
                    _selectedTransferBodyName ?? string.Empty;
                _submittedTransferNodeUt =
                    packet.NodeUniversalTimeSeconds;
                _submittedTransferProgradeDv =
                    packet.ProgradeDeltaVMetersPerSecond;
                _submittedTransferNormalDv =
                    packet.NormalDeltaVMetersPerSecond;
                _submittedTransferRadialDv =
                    packet.RadialDeltaVMetersPerSecond;
                _submittedTransferUsedCoupledAuthority =
                    usedCoupledAuthority;
                _submittedTransferUsedLambertAuthority =
                    usedLambertAuthority;

                /*
                 * 14.22.69:
                 * MAP-created interplanetary nodes are KMC-authored maneuvers,
                 * not arbitrary/manual stock KSP nodes. Register the exact
                 * uplinked PlanId/UT/P-N-R vector with the existing retained
                 * maneuver system and promote that same identity into the
                 * Engine/GUID path. This preserves the established maneuver
                 * ownership/interlock architecture instead of teaching GUID
                 * about a second special transfer-node authority.
                 */
                TransferManeuverPlanBridge.RegisterAndPromote(
                    packet,
                    _selectedTransferBodyName);
            }

            _transferNodeActionText =
                string.IsNullOrWhiteSpace(resultText)
                    ? (sent
                        ? (usedCoupledAuthority
                            ? "COUPLED AUTHORITY UPLINK SENT"
                            : (usedLambertAuthority
                                ? "LAMBERT AUTHORITY UPLINK SENT"
                                : "LEGACY FALLBACK UPLINK SENT"))
                        : "UPLINK FAILED")
                    : resultText;
        }

        private void RefineTransferNode()
        {
            if (_submittedTransferUsedCoupledAuthority)
            {
                _transferNodeActionText =
                    "COUPLED NODE REFINEMENT DISABLED";
                return;
            }

            if (_submittedTransferUsedLambertAuthority)
            {
                _transferNodeActionText =
                    "LAMBERT NODE REFINEMENT DISABLED";
                return;
            }

            if (string.IsNullOrWhiteSpace(_lastTransferPlanId))
            {
                _transferNodeActionText = "NO TRACKED NODE TO REFINE";
                return;
            }

            ManeuverUplinkStatusSnapshot status =
                ManeuverUplinkStatusStore.GetForPlan(
                    _lastTransferPlanId);

            if (status == null ||
                !status.NodeExists ||
                !status.TransferAssessmentAvailable)
            {
                _transferNodeActionText = "KSP ASSESSMENT NOT READY";
                return;
            }

            if (status.TargetEncounter)
            {
                _transferNodeActionText = "TARGET ENCOUNTER ALREADY ACHIEVED";
                return;
            }

            if (!IsFinitePositive(status.NodeUniversalTimeSeconds) ||
                double.IsNaN(status.ProgradeDeltaVMetersPerSecond) ||
                double.IsInfinity(status.ProgradeDeltaVMetersPerSecond))
            {
                _transferNodeActionText = "LIVE KSP NODE STATE INVALID";
                return;
            }

            ManeuverUplinkPacket packet =
                new ManeuverUplinkPacket
                {
                    VesselId =
                        _transferNodeCandidate != null
                            ? _transferNodeCandidate.VesselId
                            : string.Empty,
                    PlanId = _lastTransferPlanId,
                    NodeUniversalTimeSeconds = status.NodeUniversalTimeSeconds,
                    ProgradeDeltaVMetersPerSecond = status.ProgradeDeltaVMetersPerSecond,
                    NormalDeltaVMetersPerSecond = status.NormalDeltaVMetersPerSecond,
                    RadialDeltaVMetersPerSecond = status.RadialDeltaVMetersPerSecond,
                    TargetBodyName =
                        string.IsNullOrWhiteSpace(status.TargetBodyName)
                            ? _selectedTransferBodyName
                            : status.TargetBodyName,
                    Operation = "REFINE"
                };

            string resultText;
            bool sent =
                TransferPlannerManeuverUplink.Send(
                    packet,
                    out resultText);

            _transferNodeActionText =
                string.IsNullOrWhiteSpace(resultText)
                    ? (sent ? "REFINEMENT SENT" : "REFINEMENT FAILED")
                    : resultText;
        }

        private bool IsManualTargetPeriapsis()
        {
            return IsFinitePositive(_transferTargetPeriapsisAltitudeMeters);
        }

        private double ResolveRequestedPeriapsisRadius(OrbitMapBody destination)
        {
            if (!IsManualTargetPeriapsis() || destination == null ||
                !IsFinitePositive(destination.RadiusMeters) ||
                !IsFinitePositive(destination.SoiRadiusMeters))
                return double.NaN;

            double radius =
                destination.RadiusMeters +
                _transferTargetPeriapsisAltitudeMeters;

            return radius > destination.RadiusMeters &&
                   radius < destination.SoiRadiusMeters
                ? radius
                : double.NaN;
        }

        private static double ComputeAutoTargetPeriapsisRadius(OrbitMapBody destination)
        {
            if (destination == null ||
                !IsFinitePositive(destination.SoiRadiusMeters))
                return double.NaN;

            double desired = destination.SoiRadiusMeters * 0.01;
            if (IsFinitePositive(destination.RadiusMeters))
                desired = Math.Max(desired, destination.RadiusMeters * 2.0);

            double maximum = destination.SoiRadiusMeters * 0.25;
            desired = Math.Min(desired, maximum);

            if (IsFinitePositive(destination.RadiusMeters) &&
                desired <= destination.RadiusMeters)
            {
                double fallback = destination.RadiusMeters * 1.10;
                if (fallback >= destination.SoiRadiusMeters)
                    return double.NaN;
                desired = Math.Min(fallback, maximum);
            }

            return IsFinitePositive(desired) ? desired : double.NaN;
        }

        private bool AdjustTargetPeriapsisAltitude(double deltaMeters)
        {
            OrbitMapPacket packet;
            DateTime received;
            if (!OrbitMapSnapshotStore.TryGetLatest(out packet, out received) ||
                packet == null)
                return false;

            OrbitMapBody destination =
                FindBody(packet.Bodies, _selectedTransferBodyName);
            if (destination == null ||
                !IsFinitePositive(destination.RadiusMeters) ||
                !IsFinitePositive(destination.SoiRadiusMeters))
                return false;

            double currentAltitude;
            if (IsManualTargetPeriapsis())
            {
                currentAltitude = _transferTargetPeriapsisAltitudeMeters;
            }
            else
            {
                double automaticRadius =
                    ComputeAutoTargetPeriapsisRadius(destination);
                if (!IsFinitePositive(automaticRadius))
                    return false;
                currentAltitude =
                    automaticRadius - destination.RadiusMeters;
            }

            double minimumAltitude =
                Math.Max(1000.0, destination.RadiusMeters * 0.01);
            double maximumAltitude =
                destination.SoiRadiusMeters * 0.90 -
                destination.RadiusMeters;

            if (!IsFinitePositive(maximumAltitude) ||
                maximumAltitude <= minimumAltitude)
                return false;

            _transferTargetPeriapsisAltitudeMeters =
                Math.Max(
                    minimumAltitude,
                    Math.Min(
                        maximumAltitude,
                        currentAltitude + deltaMeters));

            InvalidateTransferSolutionForPeriapsisChange();
            return true;
        }

        private void SetTargetPeriapsisAuto()
        {
            if (!IsManualTargetPeriapsis())
                return;

            _transferTargetPeriapsisAltitudeMeters = double.NaN;
            InvalidateTransferSolutionForPeriapsisChange();
        }

        private void InvalidateTransferSolutionForPeriapsisChange()
        {
            _lastTransferPlanId = string.Empty;
            _transferNodeActionText = "NO NODE REQUEST";
            _submittedTransferDestinationName = string.Empty;
            _submittedTransferNodeUt = double.NaN;
            _submittedTransferProgradeDv = double.NaN;
            _submittedTransferNormalDv = double.NaN;
            _submittedTransferRadialDv = double.NaN;
            _submittedTransferUsedCoupledAuthority = false;
            _submittedTransferUsedLambertAuthority = false;
            ResetLambertPreview();
        }

        private void DrawTargetPeriapsisControls(
            MissionRenderContext context,
            OrbitMapBody destination,
            Rectangle plannerPanel,
            int x,
            ref int y,
            int lineHeight,
            int sectionGap)
        {
            double autoRadius = ComputeAutoTargetPeriapsisRadius(destination);
            double displayedAltitude = IsManualTargetPeriapsis()
                ? _transferTargetPeriapsisAltitudeMeters
                : (IsFinitePositive(autoRadius) && destination != null &&
                   IsFinitePositive(destination.RadiusMeters)
                    ? autoRadius - destination.RadiusMeters
                    : double.NaN);

            const int gap = 8;
            const int buttonHeight = 28;
            string[] labels =
            {
                "LOWER 100",
                "LOWER 10",
                "RAISE 10",
                "RAISE 100",
                "AUTO"
            };
            Rectangle[] buttons = new Rectangle[5];

            string text =
                "TARGET PERIAPSIS ALTITUDE  " +
                (IsFinitePositive(displayedAltitude)
                    ? (displayedAltitude / 1000.0).ToString("0.0") + " km"
                    : "---") +
                (IsManualTargetPeriapsis() ? "  MANUAL" : "  AUTO");

            using (SolidBrush brush = new SolidBrush(context.PhosphorColor))
            {
                context.Graphics.DrawString(
                    text,
                    context.SmallFont,
                    brush,
                    x,
                    y + 3);
            }

            int buttonTop = y + Math.Max(lineHeight, buttonHeight);
            int buttonLeft = x;

            for (int i = 0; i < labels.Length; i++)
            {
                int width = Math.Max(82, MeasureButtonWidth(
                    context.Graphics, context.SmallFont, labels[i]));

                if (buttonLeft + width > plannerPanel.Right - 12)
                    width = Math.Max(1, plannerPanel.Right - 12 - buttonLeft);

                buttons[i] = new Rectangle(
                    buttonLeft, buttonTop, width, buttonHeight);

                bool selected =
                    i == 4 && !IsManualTargetPeriapsis();

                DrawPeriapsisControlButton(
                    context,
                    buttons[i],
                    labels[i],
                    selected);

                buttonLeft = buttons[i].Right + gap;
            }

            _peMinus100Button = buttons[0];
            _peMinus10Button = buttons[1];
            _pePlus10Button = buttons[2];
            _pePlus100Button = buttons[3];
            _peAutoButton = buttons[4];

            y = buttonTop + buttonHeight + sectionGap;
        }

        private static void DrawPeriapsisControlButton(
            MissionRenderContext context,
            Rectangle rectangle,
            string text,
            bool selected)
        {
            Color outline = context.PhosphorColor;
            Color fill = Color.FromArgb(
                selected ? 52 : 24,
                context.PhosphorColor);

            using (SolidBrush background = new SolidBrush(fill))
                context.Graphics.FillRectangle(background, rectangle);

            using (Pen pen = new Pen(outline, selected ? 1.8f : 1.2f))
                context.Graphics.DrawRectangle(pen, rectangle);

            using (SolidBrush brush = new SolidBrush(context.PhosphorColor))
            using (StringFormat format = new StringFormat())
            {
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Center;
                context.Graphics.DrawString(
                    text,
                    context.SmallFont,
                    brush,
                    rectangle,
                    format);
            }
        }

        private static string SanitizePlanToken(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "BODY";
            char[] chars = value.Trim().ToUpperInvariant().ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                if (!char.IsLetterOrDigit(c))
                    chars[i] = '-';
            }
            return new string(chars);
        }


        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinitePositive(double value)
        {
            return IsFinite(value) && value > 0.0;
        }

        private static string FormatSignedMinutes(double seconds)
        {
            if (!IsFinite(seconds)) return "---";
            string sign = seconds >= 0.0 ? "+" : "-";
            return sign + FormatTransferInterval(Math.Abs(seconds));
        }

        private static string FormatTransferInterval(double seconds)
        {
            if (!IsFinite(seconds) || seconds < 0.0)
            {
                return "---";
            }

            return
                KMC.MissionControl.Telemetry.KspTimeDisplay.FormatDuration(
                    seconds);
        }

        private void EnsureTransferSelection(OrbitMapPacket packet, string origin)
        {
            OrbitMapBody selected = FindBody(packet.Bodies, _selectedTransferBodyName);
            if (selected != null && !string.Equals(selected.Name, origin, StringComparison.OrdinalIgnoreCase)) return;

            _selectedTransferBodyName = string.Empty;
            _transferTargetPeriapsisAltitudeMeters = double.NaN;
            for (int i = 0; i < packet.Bodies.Count; i++)
            {
                OrbitMapBody body = packet.Bodies[i];
                if (body == null || string.IsNullOrWhiteSpace(body.Name)) continue;
                if (string.Equals(body.Name, origin, StringComparison.OrdinalIgnoreCase)) continue;
                _selectedTransferBodyName = body.Name;
                break;
            }
        }

        // 14.24.9b large aligned destination rows. All bodies remain visible, and
        // ParentName defines the hierarchy, including modded solar systems.
        private void DrawTransferHierarchy(MissionRenderContext context,
            OrbitMapPacket packet, string origin, Rectangle panel)
        {
            List<OrbitMapBody> bodies = packet.Bodies;
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int row = 0;
            int top = panel.Top + 100;
            // Use available panel height: the stock system occupies most of the left pane.
            // Compact automatically if a modded catalog contains additional entries.
            int lineHeight = Math.Min(40, Math.Max(26,
                (panel.Bottom - top - 12) / Math.Max(1, bodies.Count + 1)));
            int maximumRows = Math.Max(0, (panel.Bottom - top - 8) / lineHeight);
            List<string> roots = new List<string>();
            for (int i = 0; i < bodies.Count; i++)
            {
                OrbitMapBody body = bodies[i];
                if (body == null || string.IsNullOrWhiteSpace(body.Name)) continue;
                string root = string.IsNullOrWhiteSpace(body.ParentName)
                    ? body.Name : (FindBody(bodies, body.ParentName) == null
                        ? body.ParentName : null);
                if (root != null && !roots.Exists(
                    item => string.Equals(item, root, StringComparison.OrdinalIgnoreCase)))
                    roots.Add(root);
            }
            roots.Sort(StringComparer.OrdinalIgnoreCase);
            using (Font treeFont = new Font(context.SmallFont.FontFamily,
                Math.Max(15.0f, Math.Min(19.0f, lineHeight * 0.45f)), FontStyle.Bold))
            using (Font headingFont = new Font(context.SmallFont.FontFamily,
                Math.Max(15.5f, Math.Min(19.5f, lineHeight * 0.48f)), FontStyle.Bold))
            {
                for (int i = 0; i < roots.Count && row < maximumRows; i++)
                {
                    OrbitMapBody rootBody = FindBody(bodies, roots[i]);
                    if (rootBody != null)
                        DrawHierarchyBody(context, bodies, rootBody, origin, panel,
                            0, top, lineHeight, maximumRows, ref row, visited, treeFont);
                    else
                    {
                        Rectangle header = new Rectangle(panel.Left + 18,
                            top + row * lineHeight, panel.Width - 36, lineHeight);
                        using (SolidBrush brush = new SolidBrush(context.PhosphorColor))
                        using (StringFormat format = new StringFormat())
                        {
                            format.LineAlignment = StringAlignment.Center;
                            context.Graphics.DrawString("SYSTEM  " + roots[i],
                                headingFont, brush, header, format);
                        }
                        row++;
                        DrawHierarchyChildren(context, bodies, roots[i], origin, panel,
                            1, top, lineHeight, maximumRows, ref row, visited, treeFont);
                    }
                }
                for (int i = 0; i < bodies.Count && row < maximumRows; i++)
                    if (bodies[i] != null && !string.IsNullOrWhiteSpace(bodies[i].Name) &&
                        !visited.Contains(bodies[i].Name))
                        DrawHierarchyBody(context, bodies, bodies[i], origin, panel,
                            0, top, lineHeight, maximumRows, ref row, visited, treeFont);
            }
        }

        private void DrawHierarchyChildren(MissionRenderContext context,
            List<OrbitMapBody> bodies, string parent, string origin,
            Rectangle panel, int depth, int top, int lineHeight, int maxRows,
            ref int row, HashSet<string> visited, Font treeFont)
        {
            for (int i = 0; i < bodies.Count && row < maxRows; i++)
            {
                OrbitMapBody body = bodies[i];
                if (body != null && !string.IsNullOrWhiteSpace(body.Name) &&
                    string.Equals(body.ParentName, parent, StringComparison.OrdinalIgnoreCase))
                    DrawHierarchyBody(context, bodies, body, origin, panel,
                        depth, top, lineHeight, maxRows, ref row, visited, treeFont);
            }
        }

        private void DrawHierarchyBody(MissionRenderContext context,
            List<OrbitMapBody> bodies, OrbitMapBody body, string origin,
            Rectangle panel, int depth, int top, int lineHeight, int maxRows,
            ref int row, HashSet<string> visited, Font treeFont)
        {
            if (row >= maxRows || !visited.Add(body.Name)) return;
            int indent = Math.Min(depth, 8) * 48;
            int x = panel.Left + 20 + indent;
            int y = top + row * lineHeight;
            bool current = string.Equals(body.Name, origin, StringComparison.OrdinalIgnoreCase);
            bool selected = string.Equals(body.Name, _selectedTransferBodyName, StringComparison.OrdinalIgnoreCase);
            string label = body.Name +
                (current ? "   [CURRENT ORBIT]" : "");
            // Button hitbox fits the label rather than spanning the entire pane.
            int measured = (int)Math.Ceiling(context.Graphics.MeasureString(label, treeFont).Width);
            int width = Math.Min(Math.Max(180, measured + 44), Math.Max(1, panel.Right - x - 20));
            Rectangle button = new Rectangle(x, y + 2, width, Math.Max(1, lineHeight - 4));
            Color color = selected || current ? context.PhosphorColor : context.DimPhosphorColor;
            if (selected)
            {
                using (SolidBrush tint = new SolidBrush(Color.FromArgb(35, color)))
                    context.Graphics.FillRectangle(tint, button);
                using (Pen pen = new Pen(color, 1.3f))
                    context.Graphics.DrawRectangle(pen, button);
            }
            using (SolidBrush brush = new SolidBrush(color))
            using (StringFormat format = new StringFormat())
            {
                format.Alignment = StringAlignment.Near;
                format.LineAlignment = StringAlignment.Center;
                format.Trimming = StringTrimming.EllipsisCharacter;
                Rectangle textRect = Rectangle.Inflate(button, -16, 0);
                context.Graphics.DrawString(label, treeFont, brush, textRect, format);
            }
            if (!current)
            {
                _transferBodyButtons.Add(button);
                _transferBodyNames.Add(body.Name);
            }
            row++;
            DrawHierarchyChildren(context, bodies, body.Name, origin, panel,
                depth + 1, top, lineHeight, maxRows, ref row, visited, treeFont);
        }
        private static OrbitMapBody FindBody(List<OrbitMapBody> bodies, string name)
        {
            if (bodies == null || string.IsNullOrWhiteSpace(name)) return null;
            for (int i = 0; i < bodies.Count; i++)
            {
                OrbitMapBody body = bodies[i];
                if (body != null && string.Equals(body.Name, name, StringComparison.OrdinalIgnoreCase)) return body;
            }
            return null;
        }

        private static void DrawPanelFrame(MissionRenderContext context, Rectangle r, string title)
        {
            using (Pen pen = new Pen(context.DimPhosphorColor, 1.0f)) context.Graphics.DrawRectangle(pen, r);
            using (SolidBrush brush = new SolidBrush(context.PhosphorColor)) context.Graphics.DrawString(title, context.SmallFont, brush, r.Left + 8, r.Top + 8);
        }

        private static void DrawTransferBodyButton(MissionRenderContext context, Rectangle r, string text, bool selected)
        {
            Color color = selected ? context.PhosphorColor : context.DimPhosphorColor;
            using (Pen pen = new Pen(color, selected ? 1.6f : 1.0f)) context.Graphics.DrawRectangle(pen, r);
            using (SolidBrush brush = new SolidBrush(color))
            using (StringFormat format = new StringFormat())
            {
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Center;
                context.Graphics.DrawString(text, context.SmallFont, brush, r, format);
            }
        }

        private static void DrawTab(MissionRenderContext context, Rectangle r, string text, bool active)
        {
            Color color = active ? context.PhosphorColor : context.DimPhosphorColor;
            using (Pen pen = new Pen(color, active ? 1.6f : 1.0f)) context.Graphics.DrawRectangle(pen, r);
            using (SolidBrush brush = new SolidBrush(color))
            using (StringFormat format = new StringFormat())
            {
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Center;
                context.Graphics.DrawString(text, context.SmallFont, brush, r, format);
            }
        }

        private static string FormatSystemDistance(double meters)
        {
            double magnitude = Math.Abs(meters);
            if (magnitude >= 1000000000.0) return (meters / 1000000000.0).ToString("0.00") + " Gm";
            if (magnitude >= 1000000.0) return (meters / 1000000.0).ToString("0.00") + " Mm";
            return (meters / 1000.0).ToString("0.0") + " km";
        }

        private static string FormatMissionTime(double seconds)
        {
            if (!IsFinite(seconds) || seconds < 0.0) return "---";
            return FormatTransferInterval(seconds);
        }

        private static string FormatDuration(double seconds)
        {
            return FormatTransferInterval(seconds);
        }

        private static int MeasureButtonWidth(Graphics graphics, Font font, string text)
        {
            SizeF measured = graphics.MeasureString(text, font);
            return Math.Max(1, (int)Math.Ceiling(measured.Width) + (ButtonHorizontalPadding * 2));
        }

        private static void DrawButton(MissionRenderContext c, Rectangle r, string text)
        {
            using (Pen p = new Pen(c.DimPhosphorColor)) c.Graphics.DrawRectangle(p, r);
            using (SolidBrush b = new SolidBrush(c.PhosphorColor))
            using (StringFormat format = new StringFormat())
            {
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Center;
                c.Graphics.DrawString(text, c.SmallFont, b, r, format);
            }
        }

        private static double CalculateSceneRadius(OrbitMapSceneSnapshot s)
        {
            double r = MaxMagnitude(s.ActiveOrbitPoints, s.BodyRadiusMeters);
            r = Math.Max(r, MaxMagnitude(s.TargetOrbitPoints, 0));
            for (int i = 0; i < s.PatchPoints.Count; i++) r = Math.Max(r, MaxMagnitude(s.PatchPoints[i], 0));
            return r;
        }

        private static double MaxMagnitude(OrbitMapVector3[] points, double seed)
        {
            double r = seed;
            if (points == null) return r;
            for (int i = 0; i < points.Length; i++) r = Math.Max(r, points[i].Magnitude);
            return r;
        }
    }

    /// <summary>
    /// 14.22.69 bridge between MAP transfer planning and the established
    /// retained maneuver / Engine GUID ownership path.
    ///
    /// The KSP maneuver node remains authoritative. This bridge only gives the
    /// already-created KMC node the same PlanId identity that MNV and GUID use
    /// for every other KMC-authored maneuver.
    /// </summary>
    internal static class TransferManeuverPlanBridge
    {
        // 14.24.11 MAP burn estimate. Thrust [kN] / mass [tonnes] = m/s^2.
        // Keep the snapshot isolated from maneuver identity and solver state.
        private static readonly object BurnTelemetrySync = new object();
        private static string _burnVesselName = string.Empty;
        private static double _burnMassTonnes = double.NaN;
        private static double _burnMaxThrustKn = double.NaN;
        private static double _burnSpecificImpulseSeconds = double.NaN;
        private static DateTime _burnTelemetryUtc = DateTime.MinValue;

        public static void CaptureBurnTelemetry(MissionTelemetry telemetry)
        {
            if (telemetry == null) return;
            lock (BurnTelemetrySync)
            {
                _burnVesselName = telemetry.VesselName ?? string.Empty;
                _burnMassTonnes = telemetry.VesselMass;
                _burnMaxThrustKn = telemetry.MaximumThrust;
                _burnSpecificImpulseSeconds = telemetry.AverageSpecificImpulse;
                _burnTelemetryUtc = DateTime.UtcNow;
            }
        }

        internal static double EstimateBurnDurationSeconds(
            double deltaV, double massTonnes, double maxThrustKn,
            double specificImpulseSeconds)
        {
            if (!IsFinite(deltaV) || deltaV < 0.0 ||
                !IsFinite(massTonnes) || massTonnes <= 0.0 ||
                !IsFinite(maxThrustKn) || maxThrustKn <= 0.0)
                return double.NaN;
            if (deltaV == 0.0) return 0.0;

            // Rocket-equation duration when the active engines report Isp.
            // Using maximum available thrust assumes full-throttle execution.
            if (IsFinite(specificImpulseSeconds) && specificImpulseSeconds > 0.0)
            {
                const double g0 = 9.80665;
                double ve = specificImpulseSeconds * g0;
                double fraction = 1.0 - Math.Exp(-deltaV / ve);
                double duration = massTonnes * ve * fraction / maxThrustKn;
                return IsFinite(duration) && duration >= 0.0
                    ? duration : double.NaN;
            }

            // Without Isp, use constant-mass approximation instead of a zero lead.
            double approximate = deltaV * massTonnes / maxThrustKn;
            return IsFinite(approximate) && approximate >= 0.0
                ? approximate : double.NaN;
        }

        private static double EstimateForActiveVessel(string vesselName, double deltaV)
        {
            lock (BurnTelemetrySync)
            {
                if (string.IsNullOrWhiteSpace(vesselName) ||
                    !string.Equals(_burnVesselName, vesselName,
                        StringComparison.OrdinalIgnoreCase) ||
                    DateTime.UtcNow - _burnTelemetryUtc > TimeSpan.FromSeconds(3.0))
                    return double.NaN;

                return EstimateBurnDurationSeconds(deltaV, _burnMassTonnes,
                    _burnMaxThrustKn, _burnSpecificImpulseSeconds);
            }
        }
        public static void RegisterAndPromote(
            ManeuverUplinkPacket packet,
            string destinationBodyName)
        {
            if (packet == null ||
                string.IsNullOrWhiteSpace(packet.PlanId) ||
                string.IsNullOrWhiteSpace(packet.VesselId) ||
                !IsFinite(packet.NodeUniversalTimeSeconds) ||
                !IsFinite(packet.ProgradeDeltaVMetersPerSecond) ||
                !IsFinite(packet.NormalDeltaVMetersPerSecond) ||
                !IsFinite(packet.RadialDeltaVMetersPerSecond))
            {
                return;
            }

            OrbitMapPacket livePacket;
            DateTime receivedUtc;
            double currentUt = double.NaN;

            if (OrbitMapSnapshotStore.TryGetLatest(
                    out livePacket,
                    out receivedUtc) &&
                livePacket != null &&
                IsFinite(livePacket.UniversalTimeSeconds))
            {
                currentUt =
                    livePacket.UniversalTimeSeconds;
            }

            double timeToNode =
                IsFinite(currentUt)
                    ? packet.NodeUniversalTimeSeconds -
                      currentUt
                    : double.NaN;

            double totalDv =
                Math.Sqrt(
                    packet.ProgradeDeltaVMetersPerSecond *
                    packet.ProgradeDeltaVMetersPerSecond +
                    packet.NormalDeltaVMetersPerSecond *
                    packet.NormalDeltaVMetersPerSecond +
                    packet.RadialDeltaVMetersPerSecond *
                    packet.RadialDeltaVMetersPerSecond);

            string target =
                !string.IsNullOrWhiteSpace(destinationBodyName)
                    ? destinationBodyName.Trim()
                    : (!string.IsNullOrWhiteSpace(packet.TargetBodyName)
                        ? packet.TargetBodyName.Trim()
                        : "TARGET");

            double duration = EstimateForActiveVessel(
                livePacket != null ? livePacket.VesselName : string.Empty, totalDv);
            double lead = IsFinite(duration) ? duration / 2.0 : double.NaN;

            ManeuverPlanPromotionRequest promotion =
                new ManeuverPlanPromotionRequest
                {
                    Available = true,
                    OrbitTargetVerificationRequired = false,
                    PlanId = packet.PlanId,
                    VesselId = packet.VesselId,
                    Objective =
                        (packet.PlanId != null && packet.PlanId.StartsWith("MAP-MOON-", StringComparison.OrdinalIgnoreCase) ? "MOON TRANSFER TO " : "INTERPLANETARY TRANSFER TO ") +
                        target.ToUpperInvariant(),
                    NodeUniversalTimeAvailable = true,
                    NodeUniversalTimeSeconds =
                        packet.NodeUniversalTimeSeconds,
                    NodeMissionTimeSeconds = double.NaN,
                    TimeToNodeSeconds = timeToNode,
                    ProgradeDeltaVMetersPerSecond =
                        packet.ProgradeDeltaVMetersPerSecond,
                    NormalDeltaVMetersPerSecond =
                        packet.NormalDeltaVMetersPerSecond,
                    RadialDeltaVMetersPerSecond =
                        packet.RadialDeltaVMetersPerSecond,
                    TotalDeltaVMetersPerSecond = totalDv,
                    EstimatedBurnDurationSeconds = duration,
                    IgnitionLeadSeconds = lead,
                    IgnitionMissionTimeSeconds = double.NaN,
                    PredictedApoapsisMeters = double.NaN,
                    PredictedPeriapsisMeters =
                        IsFinite(packet.DesiredPeriapsisRadiusMeters)
                            ? packet.DesiredPeriapsisRadiusMeters
                            : double.NaN,
                    PredictedInclinationDegrees = double.NaN,
                    PredictedEccentricity = double.NaN,
                    PredictedPeriodSeconds = double.NaN,
                    Status = "TRANSFER MANEUVER READY"
                };

            promotion.Evidence.Add(
                IsFinite(duration)
                    ? "MAP estimated full-throttle burn duration and centered ignition on the node."
                    : "MAP burn timing unavailable: live vessel thrust/mass telemetry missing or stale.");

            promotion.Evidence.Add(
                "MAP transfer planner created and KSP accepted the maneuver node.");

            promotion.Evidence.Add(
                IsFinite(duration)
                    ? "MAP estimated full-throttle burn duration and centered ignition on the node."
                    : "MAP burn timing unavailable: live vessel thrust/mass telemetry missing or stale.");

            promotion.Evidence.Add(
                "Plan identity is the exact MAP uplink PlanId/UT/P-N-R vector.");

            ManeuverPlanModel retainedPlan =
                ManeuverPlanModel.CreateFromPromotionRequest(
                    promotion);

            KMC.MissionControl.KmcManeuverPlanStore.Capture(
                retainedPlan);

            KMC.MissionControl.KmcManeuverPlanStore.Select(
                promotion.PlanId);

            /*
             * Publish through the established Engine promotion mechanism.
             * The same immutable PlanId / UT / P-N-R identity is therefore
             * shared by MAP, MNV, Engine, GUID, and the live KSP node.
             */
            ManeuverPlanPromotionStore.Publish(
                promotion);

            ManeuverPlanPromotionStore.SetActivePlanId(
                promotion.PlanId);

            ManeuverUplinkStatusStore.RepublishGuidanceForPlan(
                promotion.PlanId);
        }

        private static bool IsFinite(
            double value)
        {
            return
                !double.IsNaN(value) &&
                !double.IsInfinity(value);
        }
    }


    /// <summary>
    /// MissionControl-side bridge for finite-SOI local correction. Keeps packet
    /// translation outside KMC.Engine while the numerical optimizer remains
    /// KSP-independent.
    /// </summary>
    internal static class MapFiniteSoiCorrectionAdapter
    {
        public static bool TryOptimize(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            ParkingOrbitAwareTransferSolution parkingAware,
            out FiniteSoiDepartureCorrectionResult correction)
        {
            correction = null;

            if (packet == null ||
                origin == null ||
                parkingAware == null ||
                parkingAware.Transfer == null ||
                parkingAware.Ejection == null ||
                packet.ActiveOrbit == null)
                return false;

            if (!string.IsNullOrWhiteSpace(packet.ReferenceBodyName) &&
                !string.Equals(
                    packet.ReferenceBodyName,
                    origin.Name,
                    StringComparison.OrdinalIgnoreCase))
                return false;

            double parentMu;

            if (!TryResolveParentMu(
                    packet,
                    origin,
                    out parentMu))
                return false;

            return
                FiniteSoiDepartureOptimizer.TryOptimize(
                    parkingAware.Transfer,
                    parkingAware.Ejection,
                    OrbitMapNavigationAdapter.ToElements(
                        packet.ActiveOrbit),
                    OrbitMapNavigationAdapter.ToBody(
                        origin),
                    parentMu,
                    out correction);
        }

        private static bool TryResolveParentMu(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            out double parentMu)
        {
            parentMu = double.NaN;

            if (packet == null ||
                origin == null ||
                string.IsNullOrWhiteSpace(origin.ParentName))
                return false;

            for (int i = 0; i < packet.Bodies.Count; i++)
            {
                OrbitMapBody body = packet.Bodies[i];

                if (body == null)
                    continue;

                if (string.Equals(
                        body.Name,
                        origin.ParentName,
                        StringComparison.OrdinalIgnoreCase) &&
                    IsFinitePositive(
                        body.GravParameter))
                {
                    parentMu =
                        body.GravParameter;
                    return true;
                }
            }

            if (origin.Orbit == null ||
                !IsFinitePositive(
                    origin.Orbit.SemiMajorAxisMeters) ||
                !IsFinitePositive(
                    origin.Orbit.PeriodSeconds))
                return false;

            double a =
                origin.Orbit.SemiMajorAxisMeters;

            double period =
                origin.Orbit.PeriodSeconds;

            double twoPi =
                2.0 * Math.PI;

            parentMu =
                twoPi * twoPi *
                a * a * a /
                (period * period);

            return
                IsFinitePositive(
                    parentMu);
        }

        private static bool IsFinitePositive(
            double value)
        {
            return
                !double.IsNaN(value) &&
                !double.IsInfinity(value) &&
                value > 0.0;
        }
    }


    /// <summary>
    /// Packet-to-engine bridge for the target-SOI shooting solver.
    /// </summary>
    internal static class MapTargetSoiShootingAdapter
    {
        public static bool TrySolve(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            OrbitMapBody destination,
            ParkingOrbitAwareTransferSolution parkingAware,
            LambertParkingOrbitEjectionSolution seedEjection,
            out TargetSoiShootingResult result)
        {
            string ignoredFailure;

            return
                TrySolve(
                    packet,
                    origin,
                    destination,
                    parkingAware,
                    seedEjection,
                    out result,
                    out ignoredFailure);
        }

        public static bool TrySolve(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            OrbitMapBody destination,
            ParkingOrbitAwareTransferSolution parkingAware,
            LambertParkingOrbitEjectionSolution seedEjection,
            out TargetSoiShootingResult result,
            out string failureReason)
        {
            result = null;
            failureReason = string.Empty;

            if (parkingAware == null ||
                parkingAware.Transfer == null)
            {
                failureReason = "NO PARKING-AWARE TRANSFER";
                return false;
            }

            return
                TrySolve(
                    packet,
                    origin,
                    destination,
                    parkingAware.Transfer,
                    seedEjection,
                    out result,
                    out failureReason);
        }

        public static bool TrySolve(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            OrbitMapBody destination,
            TransferSearchSolution transfer,
            LambertParkingOrbitEjectionSolution seedEjection,
            out TargetSoiShootingResult result)
        {
            string ignoredFailure;

            return
                TrySolve(
                    packet,
                    origin,
                    destination,
                    transfer,
                    seedEjection,
                    out result,
                    out ignoredFailure);
        }

        public static bool TrySolve(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            OrbitMapBody destination,
            TransferSearchSolution transfer,
            LambertParkingOrbitEjectionSolution seedEjection,
            out TargetSoiShootingResult result,
            out string failureReason)
        {
            result = null;
            failureReason = string.Empty;

            if (packet == null ||
                origin == null ||
                destination == null ||
                transfer == null ||
                seedEjection == null ||
                packet.ActiveOrbit == null ||
                destination.Orbit == null ||
                destination.SoiRadiusMeters <= 0.0)
            {
                failureReason = "MAP ADAPTER INPUT / BODY DATA";
                return false;
            }

            double parentMu;

            if (!TryResolveParentMu(
                    packet,
                    origin,
                    out parentMu))
            {
                failureReason = "PARENT MU UNAVAILABLE";
                return false;
            }

            return
                TargetSoiShootingSolver.TrySolve(
                    transfer,
                    seedEjection,
                    OrbitMapNavigationAdapter.ToElements(
                        packet.ActiveOrbit),
                    OrbitMapNavigationAdapter.ToBody(
                        origin),
                    OrbitMapNavigationAdapter.ToBody(
                        destination),
                    parentMu,
                    out result,
                    out failureReason);
        }

        private static bool TryResolveParentMu(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            out double parentMu)
        {
            parentMu = double.NaN;

            if (packet == null ||
                origin == null ||
                string.IsNullOrWhiteSpace(origin.ParentName))
                return false;

            for (int i = 0; i < packet.Bodies.Count; i++)
            {
                OrbitMapBody body =
                    packet.Bodies[i];

                if (body == null)
                    continue;

                if (string.Equals(
                        body.Name,
                        origin.ParentName,
                        StringComparison.OrdinalIgnoreCase) &&
                    IsFinitePositive(
                        body.GravParameter))
                {
                    parentMu =
                        body.GravParameter;
                    return true;
                }
            }

            if (origin.Orbit == null ||
                !IsFinitePositive(
                    origin.Orbit.SemiMajorAxisMeters) ||
                !IsFinitePositive(
                    origin.Orbit.PeriodSeconds))
                return false;

            double a =
                origin.Orbit.SemiMajorAxisMeters;

            double period =
                origin.Orbit.PeriodSeconds;

            double twoPi =
                2.0 *
                Math.PI;

            parentMu =
                twoPi * twoPi *
                a * a * a /
                (period * period);

            return
                IsFinitePositive(
                    parentMu);
        }

        private static bool IsFinitePositive(
            double value)
        {
            return
                !double.IsNaN(value) &&
                !double.IsInfinity(value) &&
                value > 0.0;
        }
    }


    /// <summary>
    /// Packet bridge for the production coupled finite-SOI optimizer.
    /// Mission Control separately applies the maneuver-authority gate.
    /// </summary>
    internal static class MapCoupledFiniteSoiAdapter
    {
        public static bool TrySolve(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            OrbitMapBody destination,
            TransferSearchSolution transfer,
            LambertParkingOrbitEjectionSolution bootstrapEjection,
            out CoupledFiniteSoiResult result,
            out string failureReason)
        {
            return TrySolve(
                packet, origin, destination, transfer, bootstrapEjection,
                double.NaN, out result, out failureReason);
        }

        public static bool TrySolve(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            OrbitMapBody destination,
            TransferSearchSolution transfer,
            LambertParkingOrbitEjectionSolution bootstrapEjection,
            double desiredPeriapsisRadiusMeters,
            out CoupledFiniteSoiResult result,
            out string failureReason)
        {
            result = null;
            failureReason = string.Empty;

            if (packet == null || origin == null || destination == null ||
                transfer == null || bootstrapEjection == null ||
                packet.ActiveOrbit == null || destination.Orbit == null)
            {
                failureReason = "COUPLED MAP ADAPTER INPUT";
                return false;
            }

            double parentMu;
            if (!TryResolveParentMu(packet, origin, out parentMu))
            {
                failureReason = "COUPLED PARENT MU UNAVAILABLE";
                return false;
            }

            return CoupledFiniteSoiOptimizer.TrySolve(
                transfer,
                bootstrapEjection,
                OrbitMapNavigationAdapter.ToElements(packet.ActiveOrbit),
                OrbitMapNavigationAdapter.ToBody(origin),
                OrbitMapNavigationAdapter.ToBody(destination),
                parentMu,
                desiredPeriapsisRadiusMeters,
                out result,
                out failureReason);
        }

        private static bool TryResolveParentMu(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            out double parentMu)
        {
            parentMu = double.NaN;

            if (packet == null || origin == null ||
                string.IsNullOrWhiteSpace(origin.ParentName))
                return false;

            for (int i = 0; i < packet.Bodies.Count; i++)
            {
                OrbitMapBody body = packet.Bodies[i];
                if (body == null)
                    continue;

                if (string.Equals(
                        body.Name,
                        origin.ParentName,
                        StringComparison.OrdinalIgnoreCase) &&
                    IsFinitePositive(body.GravParameter))
                {
                    parentMu = body.GravParameter;
                    return true;
                }
            }

            if (origin.Orbit == null ||
                !IsFinitePositive(origin.Orbit.SemiMajorAxisMeters) ||
                !IsFinitePositive(origin.Orbit.PeriodSeconds))
                return false;

            double a = origin.Orbit.SemiMajorAxisMeters;
            double period = origin.Orbit.PeriodSeconds;
            double twoPi = 2.0 * Math.PI;
            parentMu = twoPi * twoPi * a * a * a / (period * period);
            return IsFinitePositive(parentMu);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinitePositive(double value)
        {
            return IsFinite(value) && value > 0.0;
        }
    }


    /// <summary>
    /// Compatibility bridge retained for pre-production callers.
    /// New code should use MapCoupledFiniteSoiAdapter.
    /// </summary>
    internal static class MapCoupledFiniteSoiShadowAdapter
    {
        public static bool TrySolve(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            OrbitMapBody destination,
            TransferSearchSolution transfer,
            LambertParkingOrbitEjectionSolution bootstrapEjection,
            out CoupledFiniteSoiShadowResult result,
            out string failureReason)
        {
            result = null;
            CoupledFiniteSoiResult productionResult;
            bool solved = MapCoupledFiniteSoiAdapter.TrySolve(
                packet,
                origin,
                destination,
                transfer,
                bootstrapEjection,
                out productionResult,
                out failureReason);

            if (!solved)
                return false;

            result = productionResult as CoupledFiniteSoiShadowResult;
            return result != null;
        }
    }

}
