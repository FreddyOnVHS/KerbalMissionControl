KCS 1.4d - 720p / 15 FPS experimental ceiling build
Baseline: 8bc1f139eeba38b0b036b18e00a264211773477f
Extract into KMC root. Close KSP and Mission Control.
1. powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Install-KCS-1.4d.ps1"
2. Build solution in Visual Studio Debug.
3. powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Tools\NavigationTests\Run-Tests.ps1"
4. powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Deploy-KCS-1.4d-Debug.ps1"
5. Test CAM in flight, detailed terrain, camera switching, reverts, CAM tab exit/re-entry and game stutter.
Only commit the two modified application source files after validation.
Changes: 1280x720, 15 FPS target, Q50, 1 MiB JPEG cap, 874 fragments, 4 MiB requested receive buffer, 40 ms polling, bounded 1024 packets/tick. No protocol header, Unity threading, rendering or teardown changes.
CAP timing excludes UDP send; RX FPS counts successfully displayed JPEGs; JPEG kbps excludes transport overhead. No guaranteed 15 FPS. No Windows compilation or live testing performed in packaging environment.
Source and installed DLL backups live in Git metadata directory, outside working tree.
