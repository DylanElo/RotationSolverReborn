# BRD plan failure grace

Run `dotnet run --project tests/BRDPlanFailureCheck -c Release`. This links the actual BRD_Plan.cs source. Mocked IPC, base job potion policy and combat state isolate the contract; reflection moves the two observation timestamps by seconds without waiting. It is not a native IPC transport, delivery or live action test.

The baseline reproduces four failures after the provider fails to respond longer than the existing five-second grace: stale late window/potion remain active and a subsequent empty reply revives them. The correction clears both retained window fields alongside the existing plan latch. Short interruption, successful hidden response, normal valid new window, no-plan fallback, plan swap, disabled provider, and wipe controls remain intact. The unknown/999s plan sentinel and shared owner/clock authority are separate findings.

The suite is required by the release inventory; full native build and frozen historical/causal gates still apply. The native release-entrypoint smoke count increases by one for this base revision; when combining branches, reconcile required lists without dropping any independent gates.
