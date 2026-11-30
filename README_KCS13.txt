KMC Camera Services 1.3 — independent layered rendering prototype
====================================================================

Root-drop-in build; target local KCS 1.2d from the KMC root repository.

1. Extract the ZIP into C:\Users\mobil\source\repos\KMC (merge files).
2. Run: powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-KCS13.ps1
3. Verify both Release builds complete. The installer does not install to KSP.
4. Fully close KSP, back up GameData\KMC\Plugins\KMC.Plugin.dll, then copy
   KMC.Plugin\bin\Release\KMC.Plugin.dll into that GameData location.
5. Keep Kerbcast disabled. Use the updated MissionControl Release EXE.
6. Test Aerocam DN, Aerocam UP, NavCam at zero yaw/pitch, pose test disabled,
   REVERSE VIEW disabled. Record the LAYERS N/F/S/G status.
7. Test a flight revert only if normal camera capture is stable.

CHANGES
- New 4-pass Unity rendering prototype using KSP's Camera 00 / Camera 01 /
  Camera ScaledSpace / GalaxyCamera, cloned without activating stock cameras.
- Local near and far cameras are parented to each camera part/model transform.
- Scaled view maps KSP local position to scaled-space; galaxy follows rotation.
- Automatic reversal of Aerocam UP removed. Reverse remains optional diagnostic.
- Prior KCS camera discovery, selection, frame transport, and scene lifecycle
  logic retained, but rendering/resource paths changed and require stress tests.

LIMITATIONS / RISK
- KSP's rendering environment involves additional depth/lighting/flare layers.
  First live test may show black backgrounds, visual artifacts, incorrect POVs,
  or GPU driver instability; the full Kerbcast renderer is much more elaborate.
- This is independent code implementing public KSP/Unity APIs, not a copy of
  Kerbcast's source. It does not install or require Kerbcast.
- No compilation against KSP assemblies or KSP runtime test was possible here.
- Do not push to GitHub until verified. Revert by copying source from
  patch_backups\KCS13_<timestamp> or reinstalling the previous KCS 1.2d DLL.
