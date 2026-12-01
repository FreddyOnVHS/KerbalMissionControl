ECI 1.0.3a -- follow-up to installed, uncommitted ECI 1.0.3.
HEAD must remain 68f8d346e8303ed1d5801f48945c7a213a55f52d.
Close KSP and Mission Control. Extract to repository root and run Install-ECI-1.0.3a.ps1.
Build Debug in Visual Studio, run Tools/NavigationTests/Run-Tests.ps1 (95 expected; existing test expanded), then Deploy-ECI-1.0.3a-Debug.ps1.
Alternator attribution reads KSP ModuleAlternator.outputRate directly; disabled modules report zero, invalid rates remain unknown. No thrust estimation or changes to distribution capacities. KSP 1.12.4 API reference: https://kspmoddinglibs.github.io/KSPDocsSite/class_module_alternator.html
Feed pressure/path degradation alone no longer asserts ENGINE FAULT. Complete feed loss and existing engine equipment failures remain faults. No changes to alarm latches or camera transport.
Validate Cheetah alternator at idle, partial/full throttle, shutdown, and after restart; compare output with KSP part action window. Check POWER transfer and feed advisory vs ENGINE FAULT. Confirm injected equipment fault still lights ENGINE FAULT. Do not push until validated.
Installer source anchors are checked before write; backup and rollback on diff check failure. Windows build and runtime not executed here.
