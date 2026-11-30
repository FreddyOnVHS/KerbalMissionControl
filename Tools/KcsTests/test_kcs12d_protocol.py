from pathlib import Path
s=(Path(__file__).resolve().parents[2] / 'KMC.Plugin/Kcs/KcsFrameSender.cs').read_text() if (Path(__file__).resolve().parents[2] / 'KMC.Plugin/Kcs/KcsFrameSender.cs').exists() else (Path(__file__).resolve().parents[2] / 'payload/KMC.Plugin/Kcs/KcsFrameSender.cs').read_text()
u=(Path(__file__).resolve().parents[2] / 'KMC.MissionControl/Controls/KcsCameraHost.cs').read_text() if (Path(__file__).resolve().parents[2] / 'KMC.MissionControl/Controls/KcsCameraHost.cs').exists() else (Path(__file__).resolve().parents[2] / 'payload/KMC.MissionControl/Controls/KcsCameraHost.cs').read_text()
checks = {
 'bounded camera index': '(request[4] & 0x3F) >= MaxCameras' in s,
 'reverse flag decoded': '_reverseView = (request[4] & 0x40) != 0;' in s,
 'optical forward inverted only on explicit request': '_reverseView ? -localForward : localForward' in s,
 'native pose still default': 'reference.rotation * hullcamLocal' in s,
 'viewer sends reverse flag': 'selection |= 0x40' in u,
 'Aerocam UP default is reversible': 'label.IndexOf("Aerocam UP"' in u,
 'scene cleanup preserved': 'private void OnSceneLoadRequested(GameScenes scene) { StopService(); }' in s,
 'bounded fragmented transport unchanged': 'int count = (jpeg.Length + ChunkPayload - 1) / ChunkPayload;' in s,
}
for name, ok in checks.items(): print(('PASS' if ok else 'FAIL')+': '+name)
if not all(checks.values()): raise SystemExit(1)
