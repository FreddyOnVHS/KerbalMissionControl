KMC CAMERA SERVICES 1.0 - LOCAL TRANSPORT PROOF OF CONCEPT
Baseline: GitHub master 3f36f6eea9414ba81495597368e60e067e42e032

SCOPE
- New KCS1 WinForms host in the existing CAM tab; the old KerbcastCameraHost.cs is retained but not instantiated.
- New KSP-side screen-capture sender built into KMC.Plugin.dll.
- Uses a 320x180, 1 frame/second JPEG *game SCREEN feed*, NOT a Hullcam or vessel-mounted camera yet.
- Loopback-only UDP: requests at 127.0.0.1:5060; frames at 127.0.0.1:5061.
- Capture happens only when the CAM tab sends requests. No background Unity operations or external server.
- Flight-only KSPAddon and OnDisable/OnDestroy teardown. No custom Kerbcast, external executable or WebView2 needed.

LIMITATIONS
- This is not yet a functional vessel-camera replacement.
- UDP has no encryption/authentication and must remain loopback-only; multiplayer is NOT supported.
- KSP source is uncompiled in this packaging environment. Installer runs Windows MSBuild and stops on errors; do not install a failed build.
- ScreenCapture may have runtime compatibility or performance limitations; monitor KSP frame rate.
- This prototype retains the original Kerbcast source for rollback, but DOES NOT use Kerbcast at runtime.

INSTALL (ROOT DROP-IN)
1. Extract the ZIP contents directly into your local KMC repository root:
   C:\Users\mobil\source\repos\KMC
   There should now be Install-KCS1.ps1 and payload\KMC.Plugin\Kcs\KcsFrameSender.cs in KMC root.
2. Open Windows PowerShell 5.1 in the KMC root.
3. Run: powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Install-KCS1.ps1"
   The installer uses its own folder as the repository root by default.
4. Only if BOTH builds pass, close KSP and KMC.
5. Back up the existing KSP GameData\KMC\Plugins\KMC.Plugin.dll outside GameData.
6. Copy .\KMC.Plugin\bin\Release\KMC.Plugin.dll into KSP GameData\KMC\Plugins.
7. Keep Kerbcast DISABLED (move its folder completely outside active GameData).
8. Run KSP; open CAM tab, check LOCAL FEED and frame count, test repeated reverts.
9. Run .\Tools\NavigationTests\Run-Tests.ps1 from KMC root.
10. The ZIP payload folder and installer are staging files and not project source. Do not git add them.

ROLLBACK
- Restore the backup source files from patch_backups\KCS1_<timestamp> (MainForm.cs.bak,
  KMC.Plugin.csproj.bak, KMC.MissionControl.csproj.bak); remove the two KCS1 .cs files.
- Rebuild; restore the backed-up KMC.Plugin.dll to KSP GameData.
- No KSP files are touched by this installer, and no git commit/push is made.

NOTES
- Keep LAND2 working-tree changes. This installer does not overwrite LAND source.
- Don't run both the installed Kerbcast plugin and this prototype for revert tests.
- MSBuild may require UnityEngine.ScreenCaptureModule and UnityEngine.ImageConversionModule (standard KSP Unity runtime files).

IMPORTANT: The installer does not automatically copy any DLL into KSP or push to GitHub.

FIX1: Installer repository root is resolved from the script location on PowerShell 5.1; no empty -Path parameter. Replace Install-KCS1.ps1 with this version.
