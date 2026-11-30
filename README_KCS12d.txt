KCS 1.2d - optical direction correction experiment

Extract into C:\Users\mobil\source\repos\KMC (root), overwriting payload if prompted.
Run in Windows PowerShell 5.1:
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-KCS12d.ps1

The installer requires the immediately preceding KCS 1.2c sources, a matching Git HEAD, and KSP DLLs for the Release build. It saves both source files in patch_backups. It does NOT install into GameData or push to GitHub. If compilation fails, source is restored.

Following a successful Windows build, close KSP, back up and replace GameData\KMC\Plugins\KMC.Plugin.dll using KMC.Plugin\bin\Release\KMC.Plugin.dll. Run the new KMC.MissionControl\bin\Release\KMC.MissionControl.exe. Keep Kerbcast disabled.

Experimental orientation comparison:
 - Aerocam DN: REVERSE VIEW unchecked by default; should see launchpad.
 - Aerocam UP: REVERSE VIEW checked by default; expected skyward view.
 - NavCam: unchecked by default; compare KSP Hullcam native view.
Toggle REVERSE VIEW to test either direction. Keep YAW and PITCH at 0 initially; POSE TEST off. This does not modify the camera part or Hullcam and does not automatically calibrate every type.

Rollback: restore the two source files from the installer-reported patch_backups/KCS12d_<timestamp>, rebuild, and restore the KSP DLL backup. Do not commit patch_backups or payload.
