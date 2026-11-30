from pathlib import Path
root=Path(__file__).resolve().parents[2]
s=(root/'KMC.Plugin/Kcs/KcsFrameSender.cs').read_text()
v=(root/'KMC.MissionControl/Controls/KcsCameraHost.cs').read_text()
checks={
    'request pose flag': '(request[4] & 0x80)' in s and 'selection |= 0x80' in v,
    'bounded camera index': '(request[4] & 0x7F) >= MaxCameras' in s,
    'direct render pose offset': 'Rotate(0f, 90f, 0f, Space.Self)' in s,
    'post-render hash': s.index('byte[] jpeg = _readback.EncodeToJPG(45)') < s.index('_lastImageHash = ComputeImageHash(jpeg)') < s.index('SendGeometry(_selectedView, selected'),
    'scene cleanup retained': 'onGameSceneLoadRequested.Add(OnSceneLoadRequested)' in s and 'StopAllCoroutines()' in s,
    'no screenshot fallback': 'ScreenCapture' not in s,
}
for name,okay in checks.items():
    print(('PASS' if okay else 'FAIL')+': '+name)
if not all(checks.values()): raise SystemExit(1)
