KCS 1.6.1 - Redundant COMM A/B camera gate
Baseline: 71de3bf6a6db642b9abac8e931fd1a1de8489d42
Extract into repository root. Close Mission Control. Run Install-KCS-1.6.1.ps1 using Windows PowerShell 5.1. Build Debug in Visual Studio and run Tools/NavigationTests/Run-Tests.ps1.
Only KcsCameraHost.cs changes. No plugin DLL replacement. Existing quality, geometry, electrical topology and loads remain unchanged.
Online or Degraded COMM A OR B permits video. Both unavailable, stale/missing state or mismatched vessel identity blocks video. Freshness threshold: 4 seconds. The gate uses existing engineering and OrbitMap snapshots; camera packets themselves do not contain vessel identity. Existing plugin capture expires approximately 2.5 seconds after last request. No actual CommNet RF simulation or additional EC draw.
Test both channels online; open A, restore A; open B, restore B; open both; restore either; verify no stale image, automatic recovery, profile and camera switching, scene reverts, stale telemetry and vessel changes. Do not push before validation.
