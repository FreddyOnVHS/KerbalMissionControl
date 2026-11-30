KMC CAMERA SERVICES 1.1  |  ROOT-DROP-IN PATCH  |  2026-11-30
=========================================================

Status: SOURCE PATCH TO TEST LOCALLY. Not yet verified on Windows/KSP.

What this build adds:
  - One independent virtual Unity camera (does NOT replace the KSP flight camera)
  - 3 selectable spacecraft-relative positions: SIDE, AFT, NOSE
  - 480x270 JPEG, target 2 frames/sec, with bounded localhost UDP fragments
  - Capture on Unity's main thread only, early shutdown on scene change
  - WinForms CAM tab selection, fragment assembly, UI-thread-only decoding

IMPORTANT LIMITATIONS:
  - The three views are virtual cameras relative to the active vessel.
  - This is NOT yet Hullcam VDS part discovery or physically mounted camera selection.
  - No remote multiplayer video streaming in this build; localhost only.
  - The KSP camera may need position, culling-mask, or FOV tuning in flight.
  - No build is proof of scene stability; test flight reverts deliberately.

INSTALL (PowerShell 5.1):
  1. Extract the ZIP directly into C:\Users\mobil\source\repos\KMC
     Allow the new files under payload\ and Install-KCS11.ps1 to be added.
  2. From KMC root run:
       powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-KCS11.ps1
  3. The installer requires the exact KCS 1.0 sender/viewer files.
     It will NOT overwrite modified/unknown sources. It backs up both and
     rolls them back if a protocol test or compiler step fails.
  4. Close KSP. Back up the existing DLL in:
       D:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\KMC\Plugins\KMC.Plugin.dll
     Then copy the newly built:
       KMC.Plugin\bin\Release\KMC.Plugin.dll
     to that KSP GameData path.
  5. Launch freshly built Mission Control:
       KMC.MissionControl\bin\Release\KMC.MissionControl.exe
     Keep Kerbcast disabled in GameData during validation.
  6. In a flight scene open CAM. Change camera view, switch CAM/LAND,
     and revert flight at least 4 times. Observe KSP.log and video frames.

SAFETY / SCOPE:
  - Never copies into GameData automatically.
  - Does not remove or edit Kerbcast files; keep it disabled for testing.
  - No edits to LandingPage or navigation/telemetry source.
  - No automatic GitHub push.
  - Existing KCS1 source files are backed up in patch_backups\KCS11_*.
  - Installer runs a deterministic framing smoke test and BOTH Release builds.
  - Tests are NOT a substitute for in-game capture and revert testing.

ROLLBACK:
  Restore the two backed-up source files from the most recent
  patch_backups\KCS11_* folder, rebuild Plugin/MissionControl in Release,
  then restore your old GameData KMC.Plugin.dll from your own KSP backup.
