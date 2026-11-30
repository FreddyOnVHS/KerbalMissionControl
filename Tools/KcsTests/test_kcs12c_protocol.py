from pathlib import Path
root=Path(__file__).resolve().parents[2]
s=(root/'KMC.Plugin/Kcs/KcsFrameSender.cs').read_text()
u=(root/'KMC.MissionControl/Controls/KcsCameraHost.cs').read_text()
checks={'signed orientation request': 'request.Length != 9' in s and 'short yaw' in u, 'independent Hullcam pose': 'reference.rotation * hullcamLocal' in s, 'FOV limits': 'cameraFoVMin' in s and 'cameraFoVMax' in s, 'revert cleanup': 'StopAllCoroutines();' in s, 'per-camera trim': '_trims[label]' in u, 'fragmented frame transport': 'SendFragments(jpeg, _selectedView)' in s}
for name,ok in checks.items(): print(('PASS' if ok else 'FAIL')+': '+name)
if not all(checks.values()): raise SystemExit(1)
