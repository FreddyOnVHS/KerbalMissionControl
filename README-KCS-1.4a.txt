KMC KCS 1.4a — Camera Quality + Performance

Verified source baseline:
  4dad2006a0f5c20c18a240c9b1175e88772ed486
  KMC LAND 2.0 and KCS 1.3 native camera system

Extract this ZIP directly into:
  C:\Users\mobil\source\repos\KMC

Then from the KMC root run:
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Install-KCS-1.4a.ps1"

KCS 1.4a changes only:
  - KMC.Plugin/Kcs/KcsFrameSender.cs
  - KMC.MissionControl/Controls/KcsCameraHost.cs

Changes:
  - Resolution 480x270 -> 640x360.
  - JPEG quality 45 -> 50.
  - Frame-rate target stays at 2 FPS for this first stability/measurement build.
  - Reuses one UDP fragment buffer per frame instead of allocating one buffer per fragment.
  - Adds CAP xx.xMS capture-cost diagnostics to the existing KSP camera geometry line.
  - Preserves KCS 1.3 four-layer rendering and scene cleanup architecture.
  - No Kerbcast dependency.
  - No maneuver, LAND, SCHEM, telemetry, or flight-control changes.

The installer:
  - Verifies the exact Git HEAD baseline.
  - Verifies both KCS files are unchanged from that baseline.
  - Backs up both files under patch_backups.
  - Applies the patch.
  - Runs Tools/NavigationTests/Run-Tests.ps1.
  - Builds KMC.Plugin and KMC.MissionControl in Release with Visual Studio MSBuild.

No GitHub push is performed.

Live validation after a successful installer:
  - Back up and replace the KSP GameData/KMC/Plugins/KMC.Plugin.dll with the Release DLL.
  - Confirm Aerocam DN and Aerocam UP still match expected physical directions.
  - Compare NavCam against native Hullcam.
  - Note CAP xx.xMS values.
  - Perform at least four flight reverts.
  - Check KSP frame-time/stutter while CAM is open and while CAM is closed.
