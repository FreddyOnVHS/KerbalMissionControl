using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using KMC.MissionControl.Models;
using KMC.MissionControl.Landing;
using KMC.MissionControl.Rendering;
using KMC.MissionControl.Rendering.Ascent;

namespace KMC.MissionControl.Pages
{
    /// <summary>
    /// LAND 2: read-only landing instrumentation and advisory idealized predictions. No commands, impact
    /// estimates, target solutions or gear-state assumptions are generated.
    /// Uses ASCENT's responsive engineering layout and existing telemetry only.
    /// </summary>
    public sealed class LandingPage : IMissionPage, IMissionPageCanvasProvider
    {
        private static readonly Color Cyan = Color.FromArgb(171, 218, 231);
        private static readonly Color Dim = Color.FromArgb(126, 165, 178);
        private static readonly Color Green = Color.FromArgb(170, 234, 190);
        private static readonly Color Amber = Color.FromArgb(244, 191, 102);
        private readonly List<DescentSample> _history = new List<DescentSample>();
        private string _vessel = string.Empty;
        private string _body = string.Empty;
        private double _lastTime = double.NaN;

        private struct DescentSample
        {
            public double Time;
            public double Altitude;
        }

        public string Name { get { return "LANDING GUIDANCE"; } }
        public Size PreferredVirtualCanvasSize { get { return Size.Empty; } }
        public MissionPageContentProfile ContentProfile
        {
            get { return MissionPageContentProfile.DenseEngineering; }
        }

        public void Draw(MissionRenderContext context, MissionTelemetry telemetry)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            AscentLayout layout = AscentLayout.Create(context);
            Graphics g = context.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool data = telemetry != null && !string.IsNullOrWhiteSpace(telemetry.VesselName);
            if (data) RecordAltitude(telemetry);
            LandingPrediction prediction = data
                ? LandingPredictor.Evaluate(telemetry.RadarAltitude, telemetry.VerticalSpeed,
                    telemetry.VesselMass, telemetry.CurrentThrust,
                    telemetry.MaximumThrust, telemetry.ThrustToWeightRatio)
                : new LandingPrediction();
            DrawHeading(g, context.ContentBounds, data ? telemetry.BodyName : "NO VESSEL DATA");
            DrawGraph(g, context, layout.Graph, data);
            DrawAttitude(g, context, layout.Navball, telemetry, data);
            DrawApproach(g, context, layout.OrbitTrend, telemetry, data);
            DrawDirector(g, context, layout.FlightDirector, telemetry, data, prediction);
            DrawPrediction(g, context, layout.Prediction, telemetry, data, prediction);
            DrawFooter(g, context, layout.Footer, telemetry, data);
        }

        private void RecordAltitude(MissionTelemetry t)
        {
            if (!Finite(t.MissionTime) || !Finite(t.Altitude) || t.Altitude < 0) return;
            if (_vessel != t.VesselName || _body != t.BodyName ||
                (Finite(_lastTime) && (t.MissionTime < _lastTime - 0.1 || t.MissionTime > _lastTime + 180)))
            {
                _history.Clear();
                _vessel = t.VesselName;
                _body = t.BodyName;
                _lastTime = double.NaN;
            }
            if (_history.Count == 0 || t.MissionTime > _lastTime + 0.8)
            {
                _history.Add(new DescentSample { Time = t.MissionTime, Altitude = t.Altitude });
                if (_history.Count > 240) _history.RemoveAt(0);
            }
            _lastTime = t.MissionTime;
        }

        private static bool Finite(double x) { return !double.IsNaN(x) && !double.IsInfinity(x); }
        private static string Metric(double x, string unit, int places = 0)
        {
            return Finite(x) ? x.ToString("N" + places) + " " + unit : "---";
        }
        private static string Positive(double x, string unit, int places = 0)
        {
            return Finite(x) && x >= 0 ? Metric(x, unit, places) : "---";
        }
        private static void DrawText(Graphics g, string text, Font font, Brush brush, float x, float y)
        {
            g.DrawString(text, font, brush, x, y);
        }
        private static void Panel(Graphics g, Rectangle r, string title, Font font)
        {
            if (r.Width < 50 || r.Height < 35) return;
            using (Brush b = new SolidBrush(Color.FromArgb(8, 22, 29))) g.FillRectangle(b, r);
            using (Pen p = new Pen(Color.FromArgb(94, 133, 149))) g.DrawRectangle(p, r);
            using (Brush b = new SolidBrush(Cyan)) DrawText(g, title, font, b, r.Left + 6, r.Top + 3);
        }
        // LAND 1a: reserve a title band; space rows using actual row count so
        // the 4-row engine panel does not collide with its heading.
        // Clip each cell independently so long values never overpaint adjacent cells.
        private static void Pair(Graphics g, Rectangle area, Font font, string label, string value,
            int index, int columns = 2, Color? valueColor = null)
        {
            int col = index % columns;
            int row = index / columns;
            int rowCount = columns == 1 ? 3 : (area.Height >= 105 ? 4 : 3);
            float cellWidth = area.Width / (float)columns;
            float top = area.Top + 27f;
            float available = Math.Max(1f, area.Bottom - 7f - top);
            float rowHeight = available / rowCount;
            float x = area.Left + 8f + col * cellWidth;
            float y = top + row * rowHeight;
            if (y + font.Height > area.Bottom - 2) return;
            float valueX = x + Math.Max(70f, cellWidth * (columns == 1 ? .40f : .47f));
            // Keep drawing constrained to the individual grid cell.
            GraphicsState state = g.Save();
            float limit = area.Left + (col + 1) * cellWidth - 5f;
            g.SetClip(RectangleF.FromLTRB(x, y, Math.Max(x + 1, limit),
                Math.Min(area.Bottom - 2f, y + font.Height + 2f)));
            using (Brush b = new SolidBrush(Dim)) DrawText(g, label, font, b, x, y);
            if (valueX < limit)
                using (Brush b = new SolidBrush(valueColor ?? Green))
                    DrawText(g, value, font, b, valueX, y);
            g.Restore(state);
        }
        private static void DrawHeading(Graphics g, Rectangle r, string body)
        {
            using (Font heading = new Font("Consolas", 11f, FontStyle.Bold))
            using (Brush b = new SolidBrush(Cyan))
                DrawText(g, "LANDING GUIDANCE  /  " + (body ?? ""), heading, b, r.Left + 14, r.Top + 9);
            using (Font small = new Font("Consolas", 8f))
            using (Brush b = new SolidBrush(Dim))
                DrawText(g, "LAND 2  /  ADVISORY ONLY", small, b, r.Right - 210, r.Top + 12);
        }
        private void DrawGraph(Graphics g, MissionRenderContext ctx, Rectangle r, bool data)
        {
            Panel(g, r, "ALTITUDE VS ELAPSED TIME / LIVE HISTORY", ctx.SmallFont);
            Rectangle plot = new Rectangle(r.Left + 30, r.Top + 37, Math.Max(1, r.Width - 46), Math.Max(1, r.Height - 62));
            using (Pen grid = new Pen(Color.FromArgb(55, 79, 91)))
            {
                for (int i = 0; i <= 5; i++)
                {
                    float x = plot.Left + plot.Width * i / 5f;
                    g.DrawLine(grid, x, plot.Top, x, plot.Bottom);
                    float y = plot.Top + plot.Height * i / 5f;
                    g.DrawLine(grid, plot.Left, y, plot.Right, y);
                }
            }
            if (!data || _history.Count < 2)
            {
                using (Brush b = new SolidBrush(Dim))
                    DrawText(g, "WAITING FOR DESCENT HISTORY", ctx.SmallFont, b, plot.Left + 14, plot.Top + 18);
                return;
            }
            double t0 = _history[0].Time, span = Math.Max(1, _history[_history.Count - 1].Time - t0);
            // Auto-scale the most recent 90 seconds; preserve the lower terrain reference.
            double windowStart = Math.Max(t0, _history[_history.Count - 1].Time - 90.0);
            int first = 0;
            while (first < _history.Count - 2 && _history[first].Time < windowStart) first++;
            t0 = _history[first].Time;
            span = Math.Max(1.0, _history[_history.Count - 1].Time - t0);
            double minimum = double.PositiveInfinity, maximum = double.NegativeInfinity;
            for (int i = first; i < _history.Count; i++)
            {
                minimum = Math.Min(minimum, _history[i].Altitude);
                maximum = Math.Max(maximum, _history[i].Altitude);
            }
            double pad = Math.Max(5.0, (maximum - minimum) * 0.15);
            minimum = Math.Max(0, minimum - pad);
            maximum += pad;
            PointF[] points = new PointF[_history.Count - first];
            for (int i = 0; i < points.Length; i++)
                points[i] = new PointF(
                    plot.Left + (float)((_history[i + first].Time - t0) / span * plot.Width),
                    plot.Bottom - (float)((_history[i + first].Altitude - minimum) / (maximum - minimum) * plot.Height));
            using (Pen trace = new Pen(Color.FromArgb(115, 211, 183), 1.6f))
                g.DrawLines(trace, points);
            using (Brush b = new SolidBrush(Dim))
                DrawText(g, "ACTUAL  /  LAST 90 S  /  ADVISORY ONLY", ctx.SmallFont, b, r.Left + 10, r.Bottom - 23);
        }
        private static void DrawAttitude(Graphics g, MissionRenderContext ctx, Rectangle r, MissionTelemetry t, bool data)
        {
            Panel(g, r, "ATTITUDE / LANDING ORIENTATION", ctx.SmallFont);
            // Reuse the ascent page's instrument placement, but keep all text
            // inside a reserved two-line footer beneath the sphere.
            float cx = r.Left + r.Width * .49f;
            float cy = r.Top + r.Height * .40f;
            float rad = Math.Min(r.Width * .20f, r.Height * .245f);
            if (rad < 10f) return;
            RectangleF sphere = new RectangleF(cx - rad, cy - rad, rad * 2f, rad * 2f);
            GraphicsState clipped = g.Save();
            using (GraphicsPath clipping = new GraphicsPath())
            {
                clipping.AddEllipse(sphere);
                g.SetClip(clipping);
                using (Brush b = new SolidBrush(Color.FromArgb(45, 74, 87)))
                    g.FillEllipse(b, sphere);
                // Rotate the attitude grid with the vessel's measured roll.
                GraphicsState orientation = g.Save();
                g.TranslateTransform(cx, cy);
                float roll = data && Finite(t.Roll) ? (float)t.Roll : 0f;
                float pitch = data && Finite(t.Pitch) ? (float)t.Pitch : 0f;
                g.RotateTransform(-roll);
                float horizon = Math.Max(-rad, Math.Min(rad, pitch / 90f * rad));
                using (Pen p = new Pen(Color.FromArgb(145, 183, 195), .85f))
                {
                    for (int i = -3; i <= 3; ++i)
                    {
                        float d = i * rad / 3.2f;
                        float latitude = d + horizon;
                        float half = (float)Math.Sqrt(Math.Max(0f, rad * rad - latitude * latitude));
                        g.DrawLine(p, -half, latitude, half, latitude);
                        // Curved longitude traces echo ASCENT's FDAI grid.
                        RectangleF oval = new RectangleF(d - rad * .40f, -rad, rad * .80f, rad * 2f);
                        g.DrawEllipse(p, oval);
                    }
                }
                using (Pen horizonPen = new Pen(Color.FromArgb(178, 220, 229), 1.35f))
                    g.DrawLine(horizonPen, -rad, horizon, rad, horizon);
                g.Restore(orientation);
            }
            g.Restore(clipped);
            using (Pen p = new Pen(Cyan, 1.2f)) g.DrawEllipse(p, sphere);
            // Fixed spacecraft symbol (attitude moves under it).
            using (Pen p = new Pen(Amber, 2.0f))
            {
                g.DrawLine(p, cx - 16, cy, cx + 16, cy);
                g.DrawLine(p, cx, cy - 12, cx, cy + 12);
            }
            float pitchLine = r.Bottom - 58f;
            float referenceLine = r.Bottom - 34f;
            using (Brush b = new SolidBrush(Cyan))
            {
                DrawText(g, "PITCH " + (data ? Metric(t.Pitch, "DEG", 1) : "---"), ctx.SmallFont, b, r.Left + 8, pitchLine);
                DrawText(g, "HDG " + (data ? Metric(t.Heading, "DEG", 1) : "---"), ctx.SmallFont, b, r.Left + r.Width * .40f, pitchLine);
                DrawText(g, "ROLL " + (data ? Metric(t.Roll, "DEG", 1) : "---"), ctx.SmallFont, b, r.Left + r.Width * .72f, pitchLine);
            }
            using (Brush b = new SolidBrush(Dim))
                DrawText(g, "ATTITUDE REFERENCE  /  GUIDANCE INACTIVE", ctx.SmallFont, b, r.Left + 8, referenceLine);
        }
        private static void DrawApproach(Graphics g, MissionRenderContext ctx, Rectangle r, MissionTelemetry t, bool data)
        {
            Panel(g, r, "LANDING TARGET / POSITION", ctx.SmallFont);
            Pair(g, r, ctx.SmallFont, "TARGET", "NOT SET", 0, 1, Amber);
            Pair(g, r, ctx.SmallFont, "MISS", "---", 1, 1);
            Pair(g, r, ctx.SmallFont, "LAT / LON", "---", 2, 1);
        }
        private static void DrawDirector(Graphics g, MissionRenderContext ctx, Rectangle r, MissionTelemetry t, bool data, LandingPrediction prediction)
        {
            Panel(g, r, "FLIGHT DIRECTOR / DESCENT", ctx.SmallFont);
            string vs = data ? Metric(t.VerticalSpeed, "M/S", 1) : "---";
            string hs = data ? Positive(t.HorizontalSpeed, "M/S", 1) : "---";
            string radar = data && t.RadarAltitude >= 0 && Finite(t.RadarAltitude) && (t.RadarAltitude > 0 || t.Altitude <= 10)
                ? Metric(t.RadarAltitude, "M", 1) : "---";
            Pair(g, r, ctx.SmallFont, "RADAR ALT", radar, 0);
            Pair(g, r, ctx.SmallFont, "VERT VEL", vs, 1);
            Pair(g, r, ctx.SmallFont, "HORIZ VEL", hs, 2);
            Pair(g, r, ctx.SmallFont, "TGT ALT", "---", 3);
            Pair(g, r, ctx.SmallFont, "BRAKE", prediction.BrakingAvailable ? "ADVISORY" : "UNAVAILABLE", 4, 2, Amber);
            Pair(g, r, ctx.SmallFont, "STATUS", prediction.Status, 5, 2, prediction.Status.StartsWith("BRAKE") ? Amber : Green);
        }
        private static void DrawPrediction(Graphics g, MissionRenderContext ctx, Rectangle r, MissionTelemetry t, bool data, LandingPrediction prediction)
        {
            Panel(g, r, "LANDING PREDICTION / ENGINE", ctx.SmallFont);
            // LAND 1b: reserve extra space between the heading and the data rows.
            Rectangle rows = new Rectangle(r.Left, r.Top + 8, r.Width, Math.Max(1, r.Height - 8));
            Pair(g, rows, ctx.SmallFont, "TWR", data ? Positive(t.ThrustToWeightRatio, "", 2) : "---", 0);
            Pair(g, rows, ctx.SmallFont, "THRUST", data ? Positive(t.MaximumThrust, "N", 0) : "---", 1);
            Pair(g, rows, ctx.SmallFont, "MASS", data ? Positive(t.VesselMass, "KG", 0) : "---", 2);
            Pair(g, rows, ctx.SmallFont, "THROTTLE", data ? Positive(t.Throttle*100, "%", 0) : "---", 3);
            Pair(g, rows, ctx.SmallFont, "STOP DIST", Positive(prediction.StopDistance, "M", 1), 4);
            Pair(g, rows, ctx.SmallFont, "REQ THR", Positive(prediction.RequiredThrottle * 100, "%", 0), 5, 2, prediction.RequiredThrottle > 1 ? Amber : Green);
            Pair(g, rows, ctx.SmallFont, prediction.GravityKnown ? "IMPACT ETA" : "LINEAR ETA", Positive(prediction.ImpactSeconds, "S", 1), 6);
            Pair(g, rows, ctx.SmallFont, "BURN ALT", Positive(prediction.BurnStartAltitude, "M", 1), 7, 2, Amber);
        }
        private static void DrawFooter(Graphics g, MissionRenderContext ctx, Rectangle r, MissionTelemetry t, bool data)
        {
            Panel(g, r, "LAND / LIVE TELEMETRY", ctx.SmallFont);
            string[] names = {"MET", "ALT ASL", "RADAR ALT", "VERT VEL", "HORIZ VEL", "THR", "TWR", "FUEL", "STATUS"};
            string radar = data && Finite(t.RadarAltitude) && t.RadarAltitude >= 0 && (t.RadarAltitude > 0 || t.Altitude <= 10) ?
                Positive(t.RadarAltitude, "M") : "---";
            double cap = data ? t.TotalLiquidFuelCapacity : 0;
            string fuel = data && Finite(cap) && cap > 0 && Finite(t.TotalLiquidFuelAmount) ?
                Positive(100 * t.TotalLiquidFuelAmount / cap, "%", 0) : "---";
            string[] values = {
                data ? Positive(t.MissionTime, "S") : "---",
                data ? Metric(t.Altitude, "M") : "---",
                radar,
                data ? Metric(t.VerticalSpeed, "M/S", 1) : "---",
                data ? Positive(t.HorizontalSpeed, "M/S", 1) : "---",
                data ? Positive(t.Throttle*100, "%") : "---",
                data ? Positive(t.ThrustToWeightRatio, "", 2) : "---",
                fuel,
                data ? (t.VerticalSpeed < -0.5 ? "DESCENT" : "MONITOR") : "NO DATA"
            };
            int count = names.Length;
            for (int i = 0; i < count; i++)
            {
                float cellX = r.Left + r.Width * i / (float)count;
                using (Brush b = new SolidBrush(Dim))
                    DrawText(g, names[i], ctx.SmallFont, b, cellX + 5, r.Top + 22);
                using (Brush b = new SolidBrush(Green))
                    DrawText(g, values[i], ctx.SmallFont, b, cellX + 5, r.Top + Math.Max(38, r.Height - 30));
            }
        }
    }
}
