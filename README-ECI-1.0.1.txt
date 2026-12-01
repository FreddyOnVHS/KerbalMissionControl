ECI 1.0.1 - Telemetry correction and larger lamp lettering
Baseline: 92277fc6b5a59c841de7f764dd278feda8f628ba
Extract to repo root; close KSP and Mission Control; run Install-ECI-1.0.1.ps1.
Build Debug in Visual Studio, run Tools/NavigationTests/Run-Tests.ps1, then run Deploy-ECI-1.0.1-Debug.ps1.
SAS UDP moves to 5126 on both sides. Systems telemetry uses the existing 5091 cache; no extra listener. CAM unchanged.
Check SAS, LOW POWER, HEAT HIGH, DOCKED, CAM, lamp test, and compact window labels.
Do not push before runtime validation. Commit only intended source files.
