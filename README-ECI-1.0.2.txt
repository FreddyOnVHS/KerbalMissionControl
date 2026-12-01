ECI 1.0.2 - Annunciator state and shared master alarms
Baseline: 8b5f5d7b9f8bd5896f1c29b5d54dfcc6336025f3
Extract to repository root, close Mission Control, run Install-ECI-1.0.2.ps1.
Build Debug in Visual Studio; run Tools\NavigationTests\Run-Tests.ps1 (90 expected tests).
No KSP DLL replacement. No automatic build or commit. Only five tracked source files modified.
Validate both ACK buttons, new simultaneous faults, recovery, telemetry loss, vessel switch, reverts, lamp test and CAM.
Legacy auxiliary packets do not carry vessel IDs: freshness and post-reset receipt checks mitigate but cannot prove identity. Reconnection can re-arm a still-present fault after a data gap. Old reflection bridge remains compiled but is no longer instantiated.
Installer anchors are checked before writing, source backups under .git. Compilation and runtime validation required.
