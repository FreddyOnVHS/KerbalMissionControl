KCS 1.6.2 - No Signal Overlay
Extract to repository root. Requires HEAD 71de3bf6a6db642b9abac8e931fd1a1de8489d42 and the exact local 1.6.1 patch already applied.
Run Install-KCS-1.6.2.ps1 using Windows PowerShell. The installer reconstructs the expected 1.6.1 source in memory and checks it against local source before writing. Backup is under .git/kmc-patch-backups.
Build Debug in Visual Studio and run Tools/NavigationTests/Run-Tests.ps1. No KSP DLL replacement.
Test both COMM channels failed, one channel restored, switching cameras/profiles, no telemetry and tab reopening.
Only KcsCameraHost.cs changes. Commit cumulative 1.6.1 and 1.6.2 source after validation.
