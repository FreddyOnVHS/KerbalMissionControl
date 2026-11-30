from pathlib import Path
import hashlib
root = Path(__file__).resolve().parents[2]
sender = (root / 'payload/KMC.Plugin/Kcs/KcsFrameSender.cs').read_text()
viewer = (root / 'payload/KMC.MissionControl/Controls/KcsCameraHost.cs').read_text()
checks = {
    'part-parented camera pose': 'SetParent(reference, false)' in sender and '_camera.transform.localPosition = localPosition;' in sender,
    'near layer from KSP Camera 00': 'FindKspCamera("Camera 00")' in sender,
    'far layer from KSP Camera 01': 'FindKspCamera("Camera 01")' in sender,
    'scaled-space mapping': 'ScaledSpace.LocalToScaledSpace(_camera.transform.position)' in sender,
    'galaxy layer': 'FindKspCamera("GalaxyCamera")' in sender,
    'render pass order': sender.find('_galaxyCamera.Render()') < sender.find('_scaledCamera.Render()') < sender.find('_farCamera.Render()') < sender.find('_camera.Render()'),
    'render texture cleanup': 'if (_galaxyCamera != null) _galaxyCamera.targetTexture = null;' in sender and 'StopAllCoroutines();' in sender,
    'KCS 3 UDP protocol unchanged': 'private const int RequestPort = 5060;' in sender and 'private const int FramePort = 5061;' in sender and 'private const int ChunkPayload = 1200;' in sender,
    'no automatic reverse on Aerocam UP': 'value = false;' in viewer and 'label.IndexOf("Aerocam UP"' not in viewer,
    'no Kerbcast runtime reference': 'using Kerbcast' not in sender and 'using HullcamVDS' not in sender,
}
for name, good in checks.items():
    print(('PASS' if good else 'FAIL') + ': ' + name)
if not all(checks.values()): raise SystemExit(1)
print('KCS 1.3 STATIC SOURCE CHECKS PASS (not a C# compile or live KSP test)')
