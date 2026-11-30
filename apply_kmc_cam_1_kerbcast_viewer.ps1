# KMC CAM 1: optional embedded local Kerbcast WebView2 viewer.
# Run from repository root on frozen navigation checkpoint ea610813.
$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
$mainPath = Join-Path $root 'KMC.MissionControl\MainForm.cs'
$projectPath = Join-Path $root 'KMC.MissionControl\KMC.MissionControl.csproj'
$pagePath = Join-Path $root 'KMC.MissionControl\Pages\CameraPage.cs'
$hostPath = Join-Path $root 'KMC.MissionControl\Controls\KerbcastCameraHost.cs'
foreach ($path in @($mainPath, $projectPath)) {
    if (!(Test-Path -LiteralPath $path)) { throw "Repository root invalid: missing $path" }
}
if ((Test-Path $pagePath) -or (Test-Path $hostPath)) { throw 'CAM 1 files already exist. No changes made.' }
$main = [IO.File]::ReadAllText($mainPath)
$proj = [IO.File]::ReadAllText($projectPath)
if ($main.Contains('KerbcastCameraHost') -or $proj.Contains('CameraPage.cs')) { throw 'CAM 1 appears already applied.' }
function Replace-Unique([string]$text, [string]$old, [string]$new, [string]$label) {
    $first = $text.IndexOf($old, [StringComparison]::Ordinal)
    if ($first -lt 0 -or $text.IndexOf($old, $first + $old.Length, [StringComparison]::Ordinal) -ge 0) {
        throw "Expected one anchor for $label; found zero or multiple. No files changed."
    }
    return $text.Substring(0, $first) + $new + $text.Substring($first + $old.Length)
}
# Normalize line endings for exact checked anchors; preserve Windows newlines afterward.
$main = $main.Replace("`r`n", "`n")
$proj = $proj.Replace("`r`n", "`n")
$main = Replace-Unique $main '        private readonly MapPage _mapPage;' @'
        private readonly MapPage _mapPage;
        private readonly KerbcastCameraHost _cameraHost;
'@ 'camera field'
$main = Replace-Unique $main '            _displayPanel.Controls.Add(_missionDisplay);' @'
            _cameraHost = new KerbcastCameraHost();
            _missionDisplay.Controls.Add(_cameraHost);
            _displayPanel.Controls.Add(_missionDisplay);
'@ 'camera host placement'
$main = Replace-Unique $main @'
            _navigationBar.AddPage(
                "SCHEM",
                new SchematicPage());
'@ @'
            _navigationBar.AddPage(
                "SCHEM",
                new SchematicPage());
            _navigationBar.AddPage(
                "CAM",
                new CameraPage());
'@ 'CAM tab'
$main = Replace-Unique $main @'
            _missionDisplay.SetPage(page);
            _missionDisplay.ScreenTitle = title + " DATA";
'@ @'
            if (string.Equals(title, "CAM", StringComparison.OrdinalIgnoreCase))
                _cameraHost.Activate();
            else
                _cameraHost.Deactivate();

            _missionDisplay.SetPage(page);
            _missionDisplay.ScreenTitle = title + " DATA";
'@ 'CAM selection lifecycle'
$proj = Replace-Unique $proj '    <Compile Include="Controls\MissionDisplay.cs"><SubType>Component</SubType></Compile>' @'
    <Compile Include="Controls\MissionDisplay.cs"><SubType>Component</SubType></Compile>
    <Compile Include="Controls\KerbcastCameraHost.cs" />
'@ 'host project entry'
$proj = Replace-Unique $proj '<Compile Include="Pages\MapPage.cs" />' '<Compile Include="Pages\MapPage.cs" /><Compile Include="Pages\CameraPage.cs" />' 'page project entry'
$backup = Join-Path $env:TEMP ('KMC_CAM1_BACKUP_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
New-Item -ItemType Directory -Path $backup | Out-Null
Copy-Item -LiteralPath $mainPath -Destination (Join-Path $backup 'MainForm.cs')
Copy-Item -LiteralPath $projectPath -Destination (Join-Path $backup 'KMC.MissionControl.csproj')
try {
    [IO.File]::WriteAllText($mainPath, $main.Replace("`n", "`r`n"), (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText($projectPath, $proj.Replace("`n", "`r`n"), (New-Object Text.UTF8Encoding($false)))
    $page = @'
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
'@
    $hostSource = @'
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
'@
    [IO.File]::WriteAllText($pagePath, $page.TrimStart("`r", "`n").Replace("`n", "`r`n"), (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText($hostPath, $hostSource.TrimStart("`r", "`n").Replace("`n", "`r`n"), (New-Object Text.UTF8Encoding($false)))
}
catch {
    Copy-Item -LiteralPath (Join-Path $backup 'MainForm.cs') -Destination $mainPath -Force
    Copy-Item -LiteralPath (Join-Path $backup 'KMC.MissionControl.csproj') -Destination $projectPath -Force
    Remove-Item -LiteralPath $pagePath,$hostPath -Force -ErrorAction SilentlyContinue
    throw
}
Write-Host 'KMC CAM 1 patch applied: new CAM navigation tab and optional embedded Kerbcast viewer.'
Write-Host "Backup: $backup"
Write-Host 'NEXT: Install Microsoft.Web.WebView2 NuGet package into KMC.MissionControl in Visual Studio.'
Write-Host 'Then build Debug | Any CPU, launch KSP, open CAM. No KSP DLL changes.'
