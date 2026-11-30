KMC Camera Services 1.2 -- mounted Hullcam VDS cameras
=======================================================

Extract ZIP directly into C:\Users\mobil\source\repos\KMC
Run from repo root:
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-KCS12.ps1

Requires working KCS 1.1 source as installed in prior build. Install script checks
Git HEAD and exact KCS 1.1 hashes before it modifies anything.

FEATURES
- Discovers camera PartModules on active vessel via moduleName starting
  MuMechModuleHullCamera; supports inherited Zoom module too.
- Uses part transform or optional cameraTransformName and its local
  cameraPosition, cameraForward, cameraUp, cameraFoV and cameraClip fields.
- Does not switch the KSP flight camera or activate Hullcam cameras.
- Dynamic camera list is sent to CAM viewer on the localhost UDP transport.
- Retains 480x270 2fps baseline, fragment bounds, main-thread rendering,
  and scene-unload cleanup. No direct Kerbcast dependency.
- Read-only camera capture. Compatible with installed stock Hullcam VDS
  when the camera modules expose the fields used by its published source.

LIMITATIONS / FIRST LIVE TEST
- Requires Hullcam VDS camera parts mounted on current vessel and
  Hullcam VDS installed normally. No generic Unity camera detection yet.
- Only active-vessel cameras; no cross-vessel feeds.
- Camera options are reordered by part flightID when vessel changes.
- No pan/tilt/zoom controls and no multiplayer transport yet.
- Cloned Unity camera graphics may differ from Hullcam effects or overlays.
- Windows build and runtime not tested here: compilation and in-game
  integration must be validated on user's KSP installation.

AFTER SUCCESSFUL WINDOWS BUILD
1. Close KSP completely.
2. Copy and back up GameData\KMC\Plugins\KMC.Plugin.dll outside GameData.
3. Copy KMC.Plugin\bin\Release\KMC.Plugin.dll into GameData\KMC\Plugins.
4. Keep Kerbcast disabled.
5. Start KSP and KMC.MissionControl\bin\Release\KMC.MissionControl.exe.
6. Place one Aerocam DN on a vessel. Open CAM; check camera list and
   matching mounting orientation. Add a second camera, test switching.
7. Revert flight 4 times, check stable reconnect and no crash.

ROLLBACK
- If installer fails, two C# files are restored automatically.
- Manual rollback: restore backed up files from
  patch_backups\KCS12_<timestamp> matching the relative paths and rebuild.
- To restore KSP runtime, copy prior KMC.Plugin.dll backup back after
  completely closing KSP.

No LAND, Kerbcast, CKAN, or GitHub changes are made by installer.
