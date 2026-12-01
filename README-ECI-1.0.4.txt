ECI 1.0.4 - Final hardening
Baseline b985c30f0a7509f9b5e07d5c0c7a3041394c72e2
Extract into repository root. Close Mission Control. Run Install-ECI-1.0.4.ps1 with Windows PowerShell -ExecutionPolicy Bypass.
Build Debug in Visual Studio; run Tools/NavigationTests/Run-Tests.ps1 (expected 100 tests).
No plugin changes or KSP DLL deployment. Retain ECI 1.0.3a DLL.
Independent annunciator telemetry cursor with atomic receive timestamp; header and performance overlay reflect the evaluated LINK OK state; alarms update while display hidden or rendering paused, provided UI timer can run. A confirmed separation indication survives a short auxiliary-channel outage; primary loss and session/epoch changes clear it. Remove obsolete bridge and project reference. Five new regression cases.
Runtime: resize/hide/show panel; change display FPS; disconnect/reconnect KSP; verify header and LINK OK/LOST agree; ACK warning history; test simultaneous faults and recovery; launch/stage/revert/switch vessels; verify camera and electrical generation unchanged.
Known limits: UI thread stalls can delay all UI indications; no change to legacy auxiliary packet vessel identities or plugin separation detection; runtime testing still required.
