# BLM: GCD/ability liveness boundary
Build and run from root:
```
dotnet build tests/BlmGcdAbilityBoundaryCheck -c Release
dotnet tests/BlmGcdAbilityBoundaryCheck/bin/Release/net10.0/BlmGcdAbilityBoundaryCheck.dll .
dotnet build tests/FightSim -c Release
dotnet tests/FightSim/bin/Release/net10.0/FightSim.dll tests/FightSim/timelines/fru-blm-BbK-1.json --check-blm-gcd-ability
```

The first gate extracts exact CustomRotation.Invoke, the post-invocation quota
filter, and the BLM classification/recovery and GeneralAbility bodies from repository source using
Roslyn. It supplies phase facts and native legality deliberately rather than
claiming a live-client observation. The independent FightSim check executes the
actual BLM_Reborn selector and the same hooks in modeled level-100 AF3/UI3
states. Neither harness performs native requests, receipts, or actual casts.
The original legacy global quota is not changed.

Only Manafont and Transpose from BLM's nominal GCD selector are opted in. A real
GCD cannot be mistaken for an oGCD. If a budget-blocked ability blocks progress
at the overdue-GCD boundary, the known single-target AF exhausted/UI fully
ready fallback uses normal CanUse and existing phase facts. No premature fire
phase abandonment, no skipped movement/cast check, no claim that a cast landed.
If no legal recovery exists, no fake GCD and no second overdue ability
nomination. The earlier encounter/policy timeline behavior is not changed.

Scope intentionally excludes unsupported alternative AoE/low-sync fallback,
a native CanUse veto that prevents even nominating a stance ability, actual
native effect ordering, and correction of the pre-existing C17 Manafont log
nomination bug. The currently modeled historical FightSim driver does not
execute CustomRotation.Invoke, so equality there cannot prove dispatch
liveness. The exact-source boundary test is a separate check. Do not infer
native DPS gain from these tests. VPR's separate voluntary recovery hooks and
other rotation defaults are retained.

Healthy not-ready movement controls: exact BLM.GeneralAbility must receive
the nominated Manafont/Transpose context (zero cast time) rather than the Addle
unknown-next-GCD sentinel. No movement grant is consumed for either stance
ability; real B3 still selects Triplecast or Swiftcast upon native veto.
The fixture provides modeled movement, readiness and native legality rather
than a game-client observation.
