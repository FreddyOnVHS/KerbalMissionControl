$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
$file = Join-Path $root 'KMC.MissionControl\Controls\KerbcastCameraHost.cs'
if (-not (Test-Path $file)) { throw "Run this patch from the KMC repository root." }
$code = [System.IO.File]::ReadAllText($file)
if ($code.Contains('CAM 3: configurable Kerbcast endpoint')) { throw 'CAM 3 appears already applied; no changes made.' }
if (-not $code.Contains('private const string LocalViewer = "http://127.0.0.1:8088/";') -or
    -not $code.Contains('CAM 2 DARK VIEWER') -or
    -not $code.Contains('private async void ProbeServer()')) {
    throw 'CAM 2 source anchors not found. Expected frozen CAM 2 source; no changes made.'
}
function Replace-Exact([string] $old, [string] $new, [string] $what) {
    if (-not $script:code.Contains($old)) { throw "Missing anchor: $what. Nothing written." }
    $script:code = $script:code.Replace($old, $new)
}
Replace-Exact 'using System.Drawing;' "using System.Drawing;`r`nusing System.IO;" 'IO import'
Replace-Exact 'CAM 2: optional localhost Kerbcast WebView2 viewer with KMC-dark presentation.' 'CAM 3: configurable Kerbcast endpoint, with local defaults and CAM 2 presentation.' 'comment'
Replace-Exact '        private const string LocalViewer = "http://127.0.0.1:8088/";' @'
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
'@ 'endpoint fields'
Replace-Exact 'Panel header = new Panel { Dock = DockStyle.Top, Height = 96,' 'Panel header = new Panel { Dock = DockStyle.Top, Height = 140,' 'header height'
Replace-Exact '            header.Controls.Add(note);' @'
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
            };
            header.Controls.Add(endpointLabel);
            header.Controls.Add(_hostInput);
            header.Controls.Add(portLabel);
            header.Controls.Add(_portInput);
            header.Controls.Add(_applyEndpoint);
            header.Controls.Add(_localEndpoint);
            LoadEndpoint();
'@ 'connection controls'
Replace-Exact '            if (!_browserAttempted) TryCreateBrowser();' '            if (!_browserAttempted) TryCreateBrowser();' 'existing browser anchor'
Replace-Exact 'new Uri(LocalViewer)' 'ViewerUri' 'viewer address'
Replace-Exact '"VIEWER READY / CHECKING LOCAL CAMERA SERVER"' '"VIEWER READY / CHECKING KERBCAST HOST"' 'viewer status'
Replace-Exact '        private async void ProbeServer()' @'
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
'@ 'new helpers'
Replace-Exact '            int generation = ++_probeGeneration;' @'
            int generation = ++_probeGeneration;
            string probeHost = _cameraHostName;
            int probePort = _cameraPort;
'@ 'snapshot endpoint for async probe'
Replace-Exact 'client.BeginConnect("127.0.0.1", 8088, null, null)' 'client.BeginConnect(probeHost, probePort, null, null)' 'probe address'
Replace-Exact '"KERBCAST ONLINE / WAITING FOR VIDEO FRAMES"' '"KERBCAST ONLINE / " + _cameraHostName + ":" + _cameraPort + " / WAITING FOR VIDEO"' 'connected status'
Replace-Exact '"KERBCAST OFFLINE - START KSP AND ENABLE KERBCAST"' '"KERBCAST UNREACHABLE AT " + _cameraHostName + ":" + _cameraPort' 'offline status'
# Avoid exception before writing: ensure no hard-coded localhost remains in navigator/probe.
if ($code.Contains('LocalViewer') -or $code.Contains('BeginConnect("127.0.0.1", 8088')) {
    throw 'Unreplaced hardcoded endpoint; no changes written.'
}
$backupDir = Join-Path $env:TEMP ('KMC_CAM3_BACKUP_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
New-Item -Path $backupDir -ItemType Directory -Force | Out-Null
Copy-Item $file (Join-Path $backupDir 'KerbcastCameraHost.cs')
[System.IO.File]::WriteAllText($file, $code, (New-Object System.Text.UTF8Encoding($false)))
Write-Host 'KMC CAM 3 applied: configurable Kerbcast host and port with persistent local default.'
Write-Host "Backup: $backupDir"
Write-Host 'Only KMC.MissionControl/Controls/KerbcastCameraHost.cs modified.'
Write-Host 'NEXT: Rebuild Debug | Any CPU; run NavigationTests; test localhost and CAM tab switching.'
Write-Host 'No KSP DLL replacement needed. Do not push until validated.'
