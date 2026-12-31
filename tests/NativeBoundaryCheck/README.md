# Native boundary regression checks

Runs the complete production ActionCooldownInfo, BMRPlan_IPCSubscriber, BMRPlannedAction DTO, and PlannedMchUtilityWeave implementation linked directly from source. Tests use no game process and no installed configuration. The synthetic native boundary supplies current charges, level, group recast fields, adjusted recast milliseconds, action-manager availability, a simulated IPC delegate binding and plan change events. The missing delegate case runs in its own process before the static initializer.

Coverage:
- Level-synced charge cap: 1 of 3, 2 of 3, 3 of 3; exact recharge boundaries, one-charge remaining, unavailable manager, cooldown and animation-lock gates, and GCD prediction.
- IPC: valid, malformed, empty, null and throwing responses; recovery, native owner protocol version, disconnected provider, one-second plan cache, manual defence overrides, expired failed poll, subscription failure/recovery/replacement/disposal.
- The adjacent TargetingDecisionCheck and MCHPlanFallbackCheck add sequential disappear/return and stale-plan-recovery scenarios instead of isolated snapshots.

These checks exercise production policies against controlled facts. They do not establish that live native recast fields and IPC transport actually behave like the synthetic fixtures. They do not simulate server credit, target selection geometry, or game-client event ordering. Failed native unsubscribe cleanup and actual transport/reload timing remain runtime questions.

Run:
    dotnet run --project tests/NativeBoundaryCheck -c Release

The existing CI directory discovery includes this project automatically.
