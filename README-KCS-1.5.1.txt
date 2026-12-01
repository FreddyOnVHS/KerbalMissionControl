KCS 1.5.1 - Selectable camera quality
Baseline 959c7f4c48fe2591d46bb41043b21397862c8f09
Extract into repository root. Close KSP and Mission Control.
Run Install-KCS-1.5.1.ps1; build Debug in Visual Studio; run Tools\NavigationTests\Run-Tests.ps1; run Deploy-KCS-1.5.1-Debug.ps1.
HD (default) 1280x720 / 15 FPS; STANDARD 640x360 / 10 FPS; LOW 480x270 / 5 FPS. Q50 throughout. Selection is retained while the host exists, not across application restarts.
New host sends 10-byte requests. New plugin also accepts legacy 9-byte requests as HD. Update both applications together; old plugin will ignore new requests. Frame format unchanged. Decoded dimensions checked before display. Profile change rebuilds render resources through existing release/ensure path on Unity main thread. No changes to scene cleanup or other subsystems.
Test all three profiles, rapid switching, trim/reverse, CAM tab transitions, flight reverts, FPS, responsiveness. Do not push until validated. Only two C# files should be committed. No automatic compilation or deployment by installer.
