KCS 1.2c — Hullcam camera-view alignment (root drop-in)

COPY: Extract contents directly into C:\Users\mobil\source\repos\KMC
RUN: powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-KCS12c.ps1

Requires unpushed KCS 1.2b local source; installer preflights SHA256 and Git HEAD.
Builds KMC.Plugin and KMC.MissionControl in Release, saves backups, does NOT install DLL in KSP.

Purpose: KCS already matches Hullcam's part-local transform mathematics, confirmed from upstream source. Instead of guessing a new axis convention, this update adds per-camera YAW and PITCH trim, default 0/0, plus correct Hullcam cameraFoVMin/cameraFoVMax. Existing POSE TEST +90 remains a diagnostic.

NOTE: Yaw/Pitch are operator calibration; nonzero values override physical part-forward orientation. If a camera is mounted pointing downward, its untrimmed view will point downward. The trim is held per displayed camera name within the app session (not persisted). Physical mount may instead be rotated in VAB.

After successful build, close KSP and copy KMC.Plugin\bin\Release\KMC.Plugin.dll to KSP GameData\KMC\Plugins with a backup, then restart MissionControl from Release. Keep Kerbcast disabled. Test each mounted camera; compare 0/0 with other values and reset. Test flight revert.

Rollback: prepatch files under patch_backups\KCS12c_<timestamp> and previous installed KSP DLL backup.

No CKAN changes, no automatic GameData DLL installation, no Git push.
