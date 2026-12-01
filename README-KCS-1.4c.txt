KCS 1.4c — 10 FPS streaming
Baseline: 0b22aa6fcfb81328bc63d6372221cd8625ce0f07
Extract into the KMC repository root. Close KSP and Mission Control.
1. powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Install-KCS-1.4c.ps1"
2. Build Solution in Visual Studio DEBUG. Ensure KMC.Plugin is built.
3. powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Tools\NavigationTests\Run-Tests.ps1"
4. powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Deploy-KCS-1.4c-Debug.ps1"
5. Start KSP and KMC Debug. Check RX FPS, JPEG kbps, CAP ms, and flight reverts.
Only capture period and version/status labels change. 640x360, Q50, UDP protocol, receiver polling and cleanup unchanged.
Deployment verifies timestamp, embedded version marker, and SHA256. Backups live under Git metadata.
Commit only the two intended C# files after validation. Do not stage these temporary scripts or README. No automatic push.
