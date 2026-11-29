KMC NAVIGATION DEVELOPMENT PAUSE CHECKPOINT
===========================================

Purpose: leave the maneuver plotting work in a clearly incomplete state,
record what remains, and resume other KMC development.

Apply from the repository root, on the latest frozen GitHub 14.24.11
or your still-local 14.24.12a working copy:

  powershell -ExecutionPolicy Bypass -File .\apply_kmc_navigation_work_pause.ps1

Then build MissionControl Debug | Any CPU and inspect MAP > TRANSFER.
A right-side header should read:
  MIDCOURSE CORRECTION - DEVELOPMENT INCOMPLETE

Review NAVIGATION_DEVELOPMENT_STATUS.md for the exact unfinished work.

Run your regular test suite:
  powershell -ExecutionPolicy Bypass -File .\Tools\NavigationTests\Run-Tests.ps1

No KSP DLL replacement needed. The script is not a navigation fix,
not a new freeze, and not an automatic Git commit or push.
