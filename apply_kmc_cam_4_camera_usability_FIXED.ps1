$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
$file = Join-Path $root 'KMC.MissionControl\Controls\KerbcastCameraHost.cs'
if (-not (Test-Path $file)) { throw 'Run this patch from the KMC repository root.' }
$original = [System.IO.File]::ReadAllText($file)
$code = $original.Replace("`r`n", "`n")
if ($code.Contains('CAM 4: named feeds')) { throw 'CAM 4 already applied; nothing changed.' }
if (-not $code.Contains('CAM 3: configurable Kerbcast endpoint') -or
    -not $code.Contains('private const string DefaultHost = "127.0.0.1";') -or
    -not $code.Contains('CAM 2 DARK VIEWER')) {
    throw 'CAM 3 source anchors not found. Expected frozen CAM 3 baseline. Nothing changed.'
}
function Replace-Once([string]$old, [string]$new, [string]$name) {
    $count = $script:code.Split([string[]]@($old), [StringSplitOptions]::None).Length - 1
    if ($count -ne 1) { throw "Anchor '$name' found $count times, expected 1. Nothing changed." }
    $script:code = $script:code.Replace($old, $new)
}
Replace-Once 'CAM 3: configurable Kerbcast endpoint, with local defaults and CAM 2 presentation.' 'CAM 4: named feeds, IVA view orientation, feedback, and camera change handling.' 'version'
Replace-Once '        private readonly bool[] _rotated = new bool[8];' @'
        private readonly bool[] _rotated = new bool[16];
        private readonly Label _feedback;
        private DateTime _feedbackUntilUtc;
        private int _knownVideoCount = -1;
        private int _healthTicks;
'@ 'new fields'
Replace-Once 'Panel header = new Panel { Dock = DockStyle.Top, Height = 140,' 'Panel header = new Panel { Dock = DockStyle.Top, Height = 165,' 'header size'
Replace-Once '            _feedPicker = new ComboBox { Left = 132, Top = 57, Width = 110,' '            _feedPicker = new ComboBox { Left = 132, Top = 57, Width = 240,' 'feed selector width'
Replace-Once '            for (int i = 1; i <= _rotated.Length; ++i)
                _feedPicker.Items.Add("FEED " + i.ToString());' '            _feedPicker.Items.Add("DETECTING CAMERAS...");' 'feed defaults'
Replace-Once '            _rotate.Left = 255;' '            _rotate.Left = 385;' 'rotate position'
Replace-Once '            _reset.Left = 392;' '            _reset.Left = 522;' 'reset position'
Replace-Once '            Label note = new Label { Text = "VIEW-ONLY ROTATION / FEEDS NUMBERED IN VIEWER ORDER",' '            Label note = new Label { Text = "VIEW-ONLY ORIENTATION / INCLUDES IVA CREW FEEDS",' 'note'
Replace-Once '                AutoSize = true, Left = 529, Top = 64 };' '                AutoSize = true, Left = 660, Top = 64 };' 'note position'
Replace-Once '                RefreshViewerPresentation();
            };
            _reset = CreateButton' '                ShowFeedback("ROTATION UPDATED FOR " + _feedPicker.SelectedItem);
                RefreshViewerPresentation();
            };
            _reset = CreateButton' 'rotation feedback'
Replace-Once '                _rotated[_feedPicker.SelectedIndex] = false;
                RefreshViewerPresentation();' '                _rotated[_feedPicker.SelectedIndex] = false;
                ShowFeedback("ORIENTATION RESET FOR " + _feedPicker.SelectedItem);
                RefreshViewerPresentation();' 'reset feedback'
Replace-Once '            _retry.Click += delegate { RefreshConnection(); };' '            _retry.Click += delegate { ShowFeedback("RECONNECT REQUESTED"); RefreshConnection(); };' 'reconnect feedback'
Replace-Once '            _localEndpoint.Click += delegate {
                _hostInput.Text = DefaultHost; _portInput.Value = DefaultPort;
                ApplyEndpoint();
            };' '            _localEndpoint.Click += delegate {
                _hostInput.Text = DefaultHost; _portInput.Value = DefaultPort;
                ApplyEndpoint();
                ShowFeedback("LOCAL CAMERA HOST SELECTED: 127.0.0.1:8088");
            };' 'local feedback'
Replace-Once '            LoadEndpoint();

            _browserContainer' @'
            _feedback = new Label { Text = "CAM 4 READY / LOCAL VIDEO VIEWER",
                ForeColor = Color.FromArgb(115, 164, 182),
                Font = new Font("Consolas", 9.0f),
                AutoSize = true, Left = 14, Top = 139 };
            header.Controls.Add(_feedback);
            LoadEndpoint();

            _browserContainer'@ 'feedback control'
Replace-Once '            _presentationTimer.Tick += delegate { RefreshViewerPresentation(); };' @'
            _presentationTimer.Tick += delegate {
                if (DateTime.UtcNow > _feedbackUntilUtc)
                    _feedback.Text = "CAM 4 / CONNECTION AND VIDEO MONITORING";
                if (++_healthTicks % 3 == 0) ProbeServer();
                RefreshViewerPresentation();
            };'@ 'feedback timer'
Replace-Once '        public void RefreshConnection()
        {' @'
        private void ShowFeedback(string message)
        {
            if (IsDisposed) return;
            _feedback.Text = message;
            _feedbackUntilUtc = DateTime.UtcNow.AddSeconds(5);
        }

        public void RefreshConnection()
        {'@ 'feedback helper'
Replace-Once '            _cameraPort = port;
            _serverOnline = false;' '            _cameraPort = port;
            ShowFeedback("CONNECTING TO " + host + ":" + port);
            _serverOnline = false;' 'connect feedback'
Replace-Once '            _serverOnline = connected;
            if (_browser == null)' '            _serverOnline = connected;
            if (!connected) {
                _knownVideoCount = -1;
                ShowFeedback("KERBCAST HOST UNREACHABLE - CHECK ADDRESS AND PORT");
            }
            if (_browser == null)' 'server feedback'
Replace-Once @'
                string countJson = await task;
                if (IsDisposed || !Visible || !_serverOnline) return;
                int count;
                if (int.TryParse((countJson ?? string.Empty).Trim('"'), out count))
                    _status.Text = count == 0
                        ? "KERBCAST ONLINE / NO VIDEO ELEMENTS - CHECK CAMERA SELECTION"
                        : "KERBCAST ONLINE / " + count.ToString() +
                          " VIDEO VIEW(S) / CAM 2 DARK VIEWER";
'@
@'
                string resultJson = await task;
                if (IsDisposed || !Visible || !_serverOnline) return;
                // JavaScript returns a pipe-delimited URI-encoded label list.
                // No JSON dependency is introduced into the WinForms project.
                string payload = (resultJson ?? string.Empty).Trim('"');
                string[] values = payload.Split('|');
                int count;
                if (values.Length >= 1 && int.TryParse(values[0], out count) && count >= 0)
                {
                    if (count != _knownVideoCount) {
                        if (_knownVideoCount >= 0)
                            ShowFeedback(count > _knownVideoCount
                                ? "CAMERA VIEW ADDED / UPDATED LIST"
                                : "CAMERA VIEW REMOVED / UPDATED LIST");
                        _knownVideoCount = count;
                    }
                    int selected = _feedPicker.SelectedIndex;
                    int displayCount = Math.Min(count, _rotated.Length);
                    bool changed = _feedPicker.Items.Count != displayCount;
                    string[] names = new string[displayCount];
                    for (int i = 0; i < displayCount; ++i)
                    {
                        string encoded = (i + 1 < values.Length) ? values[i + 1] : string.Empty;
                        string label = Uri.UnescapeDataString(encoded);
                        if (string.IsNullOrWhiteSpace(label)) label = "FEED " + (i + 1);
                        names[i] = label;
                        if (!changed && !_feedPicker.Items[i].Equals(label)) changed = true;
                    }
                    if (changed)
                    {
                        _feedPicker.BeginUpdate();
                        try {
                            _feedPicker.Items.Clear();
                            _feedPicker.Items.AddRange(names);
                            if (displayCount > 0)
                                _feedPicker.SelectedIndex = Math.Max(0, Math.Min(selected, displayCount - 1));
                        }
                        finally { _feedPicker.EndUpdate(); }
                    }
                    _rotate.Enabled = _reset.Enabled = displayCount > 0;
                    _status.Text = count == 0
                        ? "KERBCAST ONLINE / NO ACTIVE VIDEO - ADD OR SELECT A CAMERA"
                        : "KERBCAST ONLINE / " + count.ToString() +
                          " VIDEO VIEW(S) / CAM 4 NAMED FEEDS";
                }'@ 'video metadata UI'
Replace-Once '    return videos.length;' @'
    // Derive labels from Kerbcast's visible card controls where possible.
    // Never depend on undocumented classes for the actual video stream.
    var names = [];
    videos.forEach(function(video, index) {
      var name = '';
      var node = video.parentElement;
      for (var depth = 0; node && depth < 5 && !name; depth++, node = node.parentElement) {
        var labels = node.querySelectorAll('button,[title],[aria-label]');
        for (var j = 0; j < Math.min(labels.length, 12); j++) {
          var candidate = (labels[j].getAttribute('aria-label') ||
            labels[j].getAttribute('title') || labels[j].textContent || '').trim();
          if (candidate && candidate.length < 55 &&
              !/^(remove|close|pin|settings|fullscreen|rotate|more|camera)$/i.test(candidate)) {
            name = candidate.replace(/\s+/g, ' ').substring(0, 42);
            break;
          }
        }
      }
      if (!name) {
        // Crew cameras may be distinct video elements without a title.
        // A clear fallback is safer than claiming a wrong Kerbal identity.
        name = 'FEED ' + (index + 1);
      }
      names.push(encodeURIComponent('FEED ' + (index + 1) + ' / ' + name));
    });
    return videos.length + '|' + names.join('|');'@ 'metadata script'
Replace-Once '        // Purely cosmetic changes to the embedded localhost Kerbcast page.' '        // View-only changes to the embedded Kerbcast page (local or configured host).' 'remote comment'
if ($code.Contains('CAM 2 DARK VIEWER')) { throw 'CAM 2 status was not fully updated; no changes made.' }
$backupDir = Join-Path $env:TEMP ('KMC_CAM4_BACKUP_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
New-Item -Path $backupDir -ItemType Directory -Force | Out-Null
Copy-Item $file (Join-Path $backupDir 'KerbcastCameraHost.cs')
if ($original.Contains("`r`n")) { $code = $code.Replace("`n", "`r`n") }
[System.IO.File]::WriteAllText($file, $code, (New-Object System.Text.UTF8Encoding($false)))
Write-Host 'CAM 4 patch applied: camera labels, IVA-inclusive rotation, connection feedback, dynamic feed list.'
Write-Host "Backup: $backupDir"
Write-Host 'Only KMC.MissionControl/Controls/KerbcastCameraHost.cs modified.'
Write-Host 'Build Debug | Any CPU and run Tools\NavigationTests\Run-Tests.ps1 before pushing.'
Write-Host 'No KSP plugin DLL replacement. Remote video remains unverified.'
