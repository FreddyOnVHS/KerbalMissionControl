using System;
using System.Drawing;
using KMC.MissionControl.Models;
using KMC.MissionControl.Rendering;

namespace KMC.MissionControl.Pages
{
    // CAM 1: mission-display placeholder; the optional WebView2 WinForms
    // child control is hosted by MainForm, not drawn by GDI+.
    public sealed class CameraPage : IMissionPage
    {
        public string Name { get { return "CAMERA"; } }

        public void Draw(MissionRenderContext context, MissionTelemetry telemetry)
        {
            Rectangle area = context.ContentBounds;
            using (SolidBrush brush = new SolidBrush(context.PhosphorColor))
            {
                context.Graphics.DrawString("CAM / SPACECRAFT VIDEO", context.LargeFont,
                    brush, area.Left + 12, area.Top + 12);
            }
        }
    }
}