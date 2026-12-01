KCS 1.4b | 5 FPS validation build
Baseline: 2d871bcf2c8111f6c9c853ed353a807e873891ca
Extract into KMC root, close KSP and Mission Control, run:
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Install-KCS-1.4b.ps1"

Patch only: KcsFrameSender.cs and KcsCameraHost.cs.
640x360 Q50 unchanged; capture period 200ms. Four layers, Unity main-thread
capture, protocol and cleanup unchanged. Receiver requests a 1 MiB socket
buffer to absorb packet bursts. RX FPS and JPEG kbps are based on successfully
displayed JPEGs in approximately two-second windows; not total wire bandwidth.
Initial window may include the first frame at the timer start. Rates reset on
camera/catalog changes, stale feed and deactivation.

Backups under .git/kmc-patch-backups, not tracked. Installer checks exact HEAD,
checks target source against baseline and verifies unique edit anchors.
Build Release in Visual Studio. Run:
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Tools\NavigationTests\Run-Tests.ps1"
Then back up and replace KSP GameData/KMC/Plugins/KMC.Plugin.dll with the
Release plugin DLL. Run Release MissionControl. Test all cameras, sustained RX
FPS, JPEG kbps, CAP, flight stutter, CAM tab switching and >=4 flight reverts.
NavCam native comparison remains pending. Do not commit installer/README or
backup/payload files. No push or automatic compilation by installer.
