# KMC Navigation / Maneuver Plotting â€” Development Paused

**Status date:** 2026-11-29  
**Latest verified GitHub `master`:** `59bb3aa8874b8de3cb2083899cd3f2b7006fe371` (KMC 14.24.11)  
**Working development stage:** 14.24.12a, read-only moon coast / midcourse assessment, tested locally but not confirmed pushed or frozen.

## Important: this subsystem is NOT finished

KMC can create and execute working Mun and Minmus transfer maneuvers. MAP-to-MNV/GUID guidance, including half-burn-duration ignition lead for MAP-created nodes, has been flight-tested. Existing transfer and maneuver behavior should be preserved.

The missing capability is **midcourse course correction after departure**. When a player executes a transfer to a small-SOI body such as Minmus, small burn errors may miss the SOI. Pressing the initial moon transfer Calculate command currently searches for another departure opportunity (potentially after returning around Kerbin) rather than a small correction on the existing outbound leg.

14.24.12a began a READ-ONLY `ASSESS COAST` diagnostic using a sampled primary-centered two-body trajectory. One observed test displayed closest approach about 8,029 km, Minmus SOI radius 2,247.4 km, and no SOI entry resolved. That observation was **not yet independently confirmed against KSP's closest-approach readout**; the diagnostic must not be called proven just from that screenshot. The sampled solver cannot rigorously prove there is no crossing for all trajectories.

## Work remaining when navigation resumes

1. Verify live `ASSESS COAST` estimates against KSP patched-conic encounters, including known hit/miss fixtures.
2. Add a standalone midcourse correction solver from the vessel's current state and the target moon's future state, without rerunning the parking-orbit departure search.
3. Optimize a low-Delta-v correction while satisfying finite-SOI entry, non-impact periapsis and operator-requested altitude; reject infeasible or unverified cases.
4. Present time-to-correction, predicted closest approach / periapsis, Delta-v and late-correction warnings.
5. Only after independent math/regression validation, expose correction node creation through KSP-authoritative P/N/R and the existing MNV/GUID path.
6. Re-run all regression suites, validate in KSP, push, verify exact GitHub diff, then freeze.

## Scope of this pause checkpoint

This checkpoint adds a visible MAP TRANSFER development warning and this status document **only**. It does not implement, authorize or modify a maneuver, change existing solver math, add automatic burns, or change KSP plugin/shared telemetry.

**Build distinction:** 14.24.11 is the frozen source baseline; any local 14.24.12a files are unverified development files until tested and pushed. Do not silently label 14.24.12a as production complete.