KCS 1.2a — Camera selection identity + geometry diagnostics

Extract at C:\Users\mobil\source\repos\KMC
Run: powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-KCS12a.ps1

This package updates the KCS sender and viewer only. It does NOT install DLLs into KSP.
Before testing, close KSP, back up GameData\KMC\Plugins\KMC.Plugin.dll, then copy KMC.Plugin\bin\Release\KMC.Plugin.dll to GameData\KMC\Plugins. Keep Kerbcast disabled. Start the rebuilt KMC.MissionControl.exe.

Test: select camera #1, #2, #3. The new status shows SELECTED and KSP ACK, and the diagnostics line shows the selected part name, world position, and world forward vector. Every frame includes its originating camera index; frames from an earlier selection are rejected. If all three views remain identical, compare the DIR values: matching DIR means mounting/config orientation issue; differing DIR but identical pictures points to rendering/Unity camera source issue.

Legacy Kerbcast, LAND2 and scene-cleanup functions are untouched. Keep backup outside the Git commit.
