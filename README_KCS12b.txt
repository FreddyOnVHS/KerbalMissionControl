# KCS 1.2b — Render Pose Test

Drop this package into the KMC repository root and run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-KCS12b.ps1`.

Requires local KCS 1.2a sender and viewer, HEAD 3f36f6eea9414ba81495597368e60e067e42e032, MSBuild, and KSP 1.12.5 assemblies.

The installer verifies SHA-256 of the two files being replaced, backs up both files, builds Release KMC.Plugin and KMC.MissionControl, restores source on failure, and does not modify KSP or GitHub.

## Live flight test

Close KSP; back up `GameData\KMC\Plugins\KMC.Plugin.dll`; copy new Release plugin DLL into that path. Run new Release Mission Control. Keep Kerbcast disabled.

Choose a Hullcam camera and compare **POSE TEST +90 DEG** unchecked/checked. The KSP CAM diagnostic reports pose `NORMAL` or `TEST+90`, actual post-render DIR and an encoded JPEG fingerprint (`IMG`). Wait for two fresh frames after each toggle. Compare changes in image, DIR and IMG. Take screenshots of both modes for the same part, then of a different part.

This is a diagnostic rotation, not a calibrated camera aim fix. Its purpose is to determine whether Unity is rendering from the selected KCS camera pose. Revert safety logic and UDP fragment format remain unchanged.

Rollback: restore the saved source files under patch_backups/KCS12b_* and rebuild. Restore the backed-up plugin DLL if already installed into KSP. Do not commit patch_backups or payload.
