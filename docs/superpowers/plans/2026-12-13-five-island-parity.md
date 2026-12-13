# Five-island Online / Offline Parity — Implementation Plan + Task List

> **For agentic workers:** Use `executing-plans` to implement this plan task by task after approval. No implementation, commit, or push is authorized by creation of this document.

**Status:** Approved by user; implementation in progress. Commit and push still require separate confirmation.

**Goal:** Complete the existing five-stage gameplay implementation on the current PR branch with one pure-C# rules source for online players, the offline player, and three bots.

**Architecture:** `MatchSessionRuntime` owns lifecycle, eligibility, loadout transitions, health, respawn, and standings. Existing Unity/Mirror components adapt input, physics, snapshots, and presentation to that runtime. Bots submit ordinary actions through `CombatController`; they never assign damage, scores, health, position, or loadouts directly.

**Tech stack:** Unity 6000.6.8f1, Mirror/KCP, Windows x64 Mono, existing NUnit EditMode/PlayMode infrastructure; no new packages or assets.

**Spec:** User's 2026-12-13 request, transcribed into the contracts and acceptance matrix below. `AGENTS.md` remains binding.

## Baseline and workflow

- Observed branch: `feat/five-island-gameplay-and-offline-bots`; observed HEAD: `e818f35` (existing PR #93). Recheck both before implementation.
- No fetch required by the latest request. Do not pull, rebase, switch branches, create branches/worktrees, merge main, or force-push.
- Existing code already contains expanded organic islands, a 10m gap, themed surfaces/cover, 5-stage definitions, 10 HP, 4s respawn, charged slipper rules, hit-zone math, K-D standings, offline coordinator/bots, and shared HUD consumers. These are present in source, not newly verified acceptance results.
- Confirmed gaps: `MatchLifecycleHudView` explicitly shows the island banner in `InProgress`; `MatchSessionRuntime.TryAttack` has no stage weapon check; online/offline loot controllers duplicate stage weapon selection; offline `CombatController` maintains loadout/cooldown transitions separately from the session character state; unarmed bots can enter slap logic on weapon islands.
- Preserve the user's pre-existing changes in `Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF - Fallback.asset`, `Assets/_Project/Art/Textures/MenuCharacters.renderTexture`, and `ProjectSettings/ProjectSettings.asset`. Do not stage them, revert them, or use them as implementation edits.
- Baseline `git diff --check` reports six trailing-whitespace lines in that already-modified TMP fallback asset. Leave those unrelated edits intact; verify the task/commit diff separately and disclose this workspace limitation if it remains.
- Implementation edits stay in Scripts/Tests and the contract documentation listed below. No planned serialized prefab/scene changes: the menu route and production prefab stage configuration already exist.
- Work in this session, in dependent slices. Do not start parallel edits against shared combat contracts.

## Global constraints

- Exactly 7 existing assemblies; no new `.asmdef`. Shared.Domain and Shared.Protocol stay pure C# without UnityEngine/Mirror references.
- Preserve server authority, ownership checks, BindingGeneration, ShotRequestGate, baseline ACK input fences, four-player cap, two-player Ready/Start minimum, and `--arena-*` CLI contracts.
- No recovery/build/result files in commits, no trailing whitespace, no new `[Ignore]`, no CI/tooling edits or external dependencies.
- Keep existing low-level single-stage test configurations only for contracts using stage-1 unarmed combat. Weapon fixtures use five stages and advance the authoritative test clock through the real lifecycle to their intended island (normally mixed stage 5); do not add a production stage selector or bypass authorization based on StageCount.
- Ask before deleting files or destructive operations. After verification, report the exact diff and evidence and wait for confirmation before **both commit and push**. Update the existing PR; do not create another PR or merge it.

## Proposed gameplay contracts

| Stage / island index | Duration | Damage-authorized kind | New pickup schedule | Ground/flight cap |
| --- | --- | --- | --- | --- |
| 1 / 0 — Đảo Tát | 180s | Unarmed | None | 0 |
| 2 / 1 — Đảo Dép | 180s | Slipper | 1s | 4 |
| 3 / 2 — Đảo Chổi | 180s | Broom | 12s | 4 |
| 4 / 3 — Đảo Súng | 180s | FishGun | 12s | 4 |
| 5 / 4 — Đảo Tổng Lực | 300s | All four kinds | Slipper 1s; Broom 12s; FishGun 12s | 4 shared |

**Gameplay decisions approved with this plan:**

1. Interpret Island 5's “same per-island cap/spawn rules” as independent 1s/12s/12s weapon schedules sharing one cap of four, rather than the branch's current random weapon every 4s. The cap includes uncollected ground weapons and thrown weapons; excludes equipped weapons and bullets. When full, do not accumulate a burst backlog. Simultaneously due types get a deterministic rotating priority so slippers cannot starve guns/brooms.
2. First pickup becomes due after its stage interval following prep, not during prep. Failed placement retries without resetting the successful spawn cadence; never create a catch-up burst.
3. Slippers deal damage through throws; reject their legacy melee attack path. Islands 3/4 still restrict by weapon kind; existing G throws of those permitted kinds remain available. Island 5 retains ordinary unarmed melee and mixed weapon attacks.
4. Retain existing balance values not specified numerically: charge max 1.2s, base charged throw damage 1/2/3, face +1, slipper head +1, broom rear +2, fish-gun head +4. Test these values and geometric boundaries. Preserve H10/D1/C1/R1.8 unarmed baseline.
5. “Visible other islands” means unobstructed world placement within the camera draw distance, not forcing all five islands onto the screen simultaneously. Retain existing island geometry if measured area, gap, and physical sprint-jump tests satisfy the request.

### Shared pure-C# interfaces

Extend existing files, without a new service hierarchy:

- `MatchStageRules.AllowsAttack(int stageIndex, WeaponKind kind, bool isThrow) : bool`: explicit kind/attack matrix; reject invalid stage indices and enum values. Unarmed never throws. Stage 2 rejects all non-slipper damage and slipper melee.
- `MatchStageRules.AllowsPickup(int stageIndex, CombatPickupKind kind) : bool`: derive permissions from the same matrix; forbid ammo pickups and all stage-1 weapons.
- `MatchStageRules.SpawnIntervalSeconds(int stageIndex, CombatPickupKind kind) : double`: 0 for disabled kinds; intervals in the table above. Keep per-kind next-due state and cap arbitration in one small pure-C# schedule type in `MatchSessionRuntime.cs`, consumed by both loot controllers.
- `MatchStageRules.BannerDurationSeconds = 4`; a pure helper uses phase and elapsed prep time, displaying only for `0 <= elapsed < 4`. It does not own UI objects or clocks.
- `MatchSessionRuntime.TryAttack(string id, long lifeId, double now)` authorizes the participant's current loadout kind with `isThrow: false` before the existing attack transition. `TryThrowWeapon` authorizes the current kind with `isThrow: true`, captures that kind before dropping the loadout, and retains it in the launch record. `TryCombatPickup` and `TryRecoverWeapon` authorize the requested pickup kind. Rejected operations do not consume resources or emit executions; impacts validate the launch kind, never the now-empty hand.
- Add `MatchSessionRuntime.TryCombatDamage(string victimId, long victimLifeId, int amount, double now, string attackerId, long attackerLifeId, int attackStageIndex, WeaponKind kind, bool isThrow) : bool`. Validate active stage, attack kind, attacker/victim life and phase before delegating to the existing health/scoring transition. Environmental/fall damage keeps its separate `TryDamage` path; it must not be blocked by an unarmed weapon check.
- Reuse `HitZoneResolver`, `SlipperChargeRules`, `CombatLoadout`, and `OnlineCharacterState` for both modes. Extract only duplicated durability-on-valid-hit arithmetic into the existing domain combat file. Physics traces remain adapters; no body colliders are added.
- `AttackExecutedEvent` gains `StageIndex` so deferred impacts retain launch context alongside existing session/life/binding/sequence identity. `MatchBaselineSnapshot` already has StageIndex/StageCount; retain these and the ACK fence. If event wire layout changes, bump `ReconnectProtocol.Version` from 8 to 9 and update its exact-version fixtures/docs. No version bump merely for UI changes.
- `IMatchHudState` remains in its existing Networking file. Add `PrepElapsedSeconds` as a read-only projection of authoritative phase/deadline/prep-duration, provided by `NetworkMatchController` and `OfflineMatchCoordinator`. It is not a client transition authority. Carry prep duration in the existing replicated state/baseline if needed so custom test configurations and late reconnects use the actual preparation clock.

### Online and offline integration

- Online adapters validate requests and compute charge from server receipt time. Stamp stage context on accepted attacks, validate again on impact, and clear flights/pending melee/charge at every stage change, death, binding change, end, and teardown.
- Offline coordinator binds the existing `CombatController` actions to its participant in the same `MatchSessionRuntime`. Session character loadout/cooldown becomes authoritative; the Unity component projects it instead of keeping a second gameplay state machine. Maintain isolated component fixture support through the existing pure state operations, not a second copy of rules.
- Preserve damage routing through Health and life-specific scoring. Commit a successful session respawn before restoring the Unity body; failed placement keeps the participant waiting. Stage teleport placement must reserve other actors, reject obstacles/cliffs, and retry missing placements without unlocking a stranded body.
- Bot decisions call the same combat actions as the player. Reuse human speed/sprint/jump constants and CharacterController gravity, collision, knockback, and FallDamage. Use capsule-aware obstacle probes and predicted edge clearance; never teleport to navigate or clamp knockback back onto land.
- Stage 1 chases/strafe/slaps; Stages 2–4 search for the permitted pickup while unarmed and never submit a slap. Slipper tactic peeks/strafe/quick-or-distance-charge; broom flanks behind; gun peeks and fires with line of sight. Stage 5 seeks nearest weapon while allowing unarmed attacks. Avoid repeated global scene searches and avoid per-tick allocations.
- Use the same HUD views in both modes: phase/stage timers, transient island banner, damage popup, bonus callouts, outlined playful K/D/score, RMB meter, and held-Tab ranked roster. Unsubscribe/clear UI state and input on disable/disconnect/scene exit.

## Exact edit targets and task list

Paths below are relative to the repository root. Reuse existing files. A listed verification target is read/test only unless an observed failure requires the stated correction; report any additional edit target before changing it.

### Task 1 — Shared stage authorization and resource rules

**Modify:**
- `Assets/_Project/Scripts/Shared/Domain/MatchSessionRuntime.cs`
- `Assets/_Project/Scripts/Shared/Domain/CombatBallistics.cs`
- `Assets/_Project/Scripts/Shared/Domain/OnlineCharacterState.cs`
- `Assets/_Project/Tests/EditMode/MatchLifecycleDomainTests.cs`
- `Assets/_Project/Tests/EditMode/CombatBallisticsDomainTests.cs`
- `Assets/_Project/Tests/EditMode/GameplayConfigurationTests.cs`

- [ ] Add parameterized tests for all stages x kinds x melee/throw, invalid enums/stages, and forbidden pickup/recovery; assert no HP/resource/cooldown/stat change on rejection.
- [ ] Add tests for delayed old-stage impacts, death/replacement life, prep/end rejection, and environmental deaths during weapon stages.
- [ ] Run the domain tests and observe the new failures before implementation.
- [ ] Implement the interfaces above using existing state transitions. Pin 10 HP, 4s respawn, five durations, 10s prep, K-D and deterministic ranking.
- [ ] Verify domain tests, including stage-boundary scoring and deaths in flight; record output. No commit yet.

### Task 2 — One spawn schedule shared by both loot adapters

**Modify:**
- `Assets/_Project/Scripts/Shared/Domain/MatchSessionRuntime.cs`
- `Assets/_Project/Scripts/Server/Combat/ServerLootRespawnController.cs`
- `Assets/_Project/Scripts/Server/Combat/OfflineLootRespawnController.cs`
- `Assets/_Project/Tests/EditMode/MatchLifecycleDomainTests.cs`
- `Assets/_Project/Tests/PlayMode/WeaponRespawnAndObstaclesTests.cs`

- [ ] Test exact 1s/12s boundaries, prep/no-spawn, shared cap including thrown weapons, freeing a slot, mixed-stage fairness, failed placement, and schedule reset at the next island.
- [ ] Observe failures; implement the small shared schedule and replace duplicated stage selection logic in both adapters.
- [ ] Validate actual created kinds/locations in PlayMode and domain schedule traces in EditMode. Do not retain a hidden 4s mixed-stage rule.

### Task 3 — Server attack / impact / reconnect enforcement

**Modify:**
- `Assets/_Project/Scripts/Shared/Protocol/CombatFeedback.cs`
- `Assets/_Project/Scripts/Shared/Protocol/ReconnectContracts.cs`
- `Assets/_Project/Scripts/Networking/NetworkCombat.cs`
- `Assets/_Project/Scripts/Networking/NetworkBallistics.cs`
- `Assets/_Project/Scripts/Networking/NetworkWeaponThrow.cs`
- `Assets/_Project/Scripts/Networking/NetworkHealth.cs`
- `Assets/_Project/Scripts/Networking/NetworkMatchController.cs`
- `Assets/_Project/Scripts/Networking/ArenaReconnect.cs`
- `Assets/_Project/Scripts/Server/Sessions/ServerMatchLifecycleController.cs`
- `Assets/_Project/Scripts/Server/Sessions/ServerReconnectController.cs`
- `Assets/_Project/Scripts/Server/Combat/ServerCombatFlights.cs`
- `Assets/_Project/Tests/PlayMode/NetworkCombatBallisticsTests.cs`
- `Assets/_Project/Tests/PlayMode/NetworkRetainedReconnectTests.cs`
- `Assets/_Project/Tests/EditMode/RetainedReconnectDomainTests.cs` (verify exact version assertions before editing)

- [ ] Add failing command-path tests: unarmed rejected on 2–4; wrong weapon rejected; allowed weapon succeeds; stage 5 accepts all kinds. Do not test only the helper.
- [ ] Add stale binding/life/replay, forged charge, pre-ACK fire/throw/movement, and old-stage delayed contact tests; assert zero damage/resource spending on rejection.
- [ ] Implement domain-backed validation, server-stamped stage context, shared hit math, and confirmed-hit-only slipper durability.
- [ ] Test 4→3→2→1→0 durability, miss/rock/protected victim/rejected hit behavior, and charge range/speed/damage. Only accepted damage decrements durability once.
- [ ] Reconnect during prep after the banner expires: retain stage/timer, keep input fenced until exact ACK, and do not replay the banner for four new seconds.
- [ ] Run focused network PlayMode tests; preserve CLI, room, readiness, and replay flows. No commit yet.

### Task 4 — Offline session ownership and stage-aware bots

**Modify:**
- `Assets/_Project/Scripts/Server/Simulation/OfflineMatchCoordinator.cs`
- `Assets/_Project/Scripts/Server/Combat/CombatController.cs`
- `Assets/_Project/Scripts/Server/Combat/OfflineCombatFlights.cs`
- `Assets/_Project/Scripts/Server/Combat/Health.cs`
- `Assets/_Project/Scripts/Server/Combat/OfflineBotBrain.cs`
- `Assets/_Project/Tests/PlayMode/OfflineFiveIslandBotTests.cs`
- `Assets/_Project/Tests/PlayMode/CombatTests.cs`
- `Assets/_Project/Tests/PlayMode/WeaponPickupTests.cs`

- [ ] Add failing tests proving component HP/loadout/cooldown agrees with Session.Character after pickup, attack, hit, charge/throw/recovery, respawn, and stage reset.
- [ ] Bind player and all three bot action paths to the shared runtime; remove duplicate decisions while retaining existing standalone fixture behavior through pure-C# state operations.
- [ ] Prevent unarmed bot attack attempts on islands 2–4, including when no pickup exists. Implement stage-aware pickup/tactics using existing movement/combat APIs.
- [ ] Test bot speed/sprint/jump, cliff steering, physical obstacle avoidance, LOS, fall/knockback deaths and 4s respawn without stat boosts or navigation teleporting.
- [ ] Test full roster progression through all five stages and final winner with deterministic test clocks; separately check real-clock 10s prep and 4s respawn boundaries.
- [ ] Test menu entry → Arena_MVP → results → menu, no active Mirror transport/directory socket, repeat entry and teardown cleanup.

**Verify without planned edits:**
- `Assets/_Project/Scripts/Client/UI/MainMenuController.cs`
- `Assets/_Project/Scripts/Server/Simulation/OfflineMatchScope.cs`
- `Assets/_Project/Scripts/Server/Simulation/GameManager.cs`
- `Assets/_Project/Scripts/Server/Simulation/FallDamage.cs`

Preserve current working routing unless a regression test proves a gap.

### Task 5 — Four-second banner and shared HUD parity

**Modify:**
- `Assets/_Project/Scripts/Client/UI/MatchLifecycleHudView.cs`
- `Assets/_Project/Scripts/Networking/NetworkMatchController.cs`
- `Assets/_Project/Scripts/Server/Simulation/OfflineMatchCoordinator.cs`
- `Assets/_Project/Scripts/Client/UI/CombatFeedbackPresenter.cs`
- `Assets/_Project/Scripts/Client/UI/ScoreboardHudView.cs`
- `Assets/_Project/Tests/PlayMode/OfflineFiveIslandBotTests.cs`
- `Assets/_Project/Tests/PlayMode/NetworkMatchLifecycleTests.cs`
- `Assets/_Project/Tests/PlayMode/NetworkScoreboardAndRematchTests.cs`
- `Assets/_Project/Tests/PlayMode/Tv3HealthBindingTests.cs`

- [ ] Test banner at prep elapsed 0/3.999/4/9.999/10s, every new stage, late binding, UI re-enable, and session replacement. It must stay hidden in combat and end state.
- [ ] Implement visibility from the shared elapsed-prep rule and authoritative deadline; retain the separate prep timer after the banner hides.
- [ ] Assert identical four-row names/ranks/K/D/Score and tie ordering, top-right counter persistence, damage popup on each actual HP loss, FACE/HEADSHOT/BUTT callouts, and RMB fill/reset in both modes.
- [ ] Reuse `PocketArenaStyle.ApplyPlayfulStyle` and existing health views; no font imports. Test source swaps, disable/destroy, disconnect and menu return for duplicate callbacks or stuck charge.

### Task 6 — Geometry, cover and safe spawn acceptance

**Update tests:**
- `Assets/_Project/Tests/EditMode/CombatBallisticsDomainTests.cs`
- `Assets/_Project/Tests/PlayMode/ArenaLayoutTests.cs`
- `Assets/_Project/Tests/PlayMode/OfflineFiveIslandBotTests.cs`
- `Assets/_Project/Tests/PlayMode/NetworkCombatBallisticsTests.cs`

**Existing implementation targets, edit only if these checks fail:**
- `Assets/_Project/Scripts/Shared/Domain/ArenaTerrain.cs`
- `Assets/_Project/Scripts/Networking/ArenaTerrainSurface.cs`
- `Assets/_Project/Scripts/Networking/ArenaObstacles.cs`
- `Assets/_Project/Scripts/Server/Sessions/ServerMatchLifecycleController.cs`
- `Assets/_Project/Scripts/Server/Simulation/OfflineMatchCoordinator.cs`
- `Assets/_Project/Scripts/Server/Combat/LootSpawnPlacement.cs`

- [ ] Measure all five footprints and all island-pair boundary gaps, not just center-to-satellite center distance; require >=9.5m and greater than measured maximal sprint-jump horizontal travel.
- [ ] Test themed terrain/props, dense actual rock colliders on indices 1/3, camera visibility/draw distance, and fall-off lethality.
- [ ] Test seeded random spawn batches on every island for 4 actors, terrain height, capsule clearance, pairwise reservation and obstacle rejection; run both adapters.
- [ ] Test no-valid-position retry: no wrong-island fallback, no body restored before accepted respawn, no active input for an unplaced combatant. Fix only demonstrated gaps.

### Task 7 — Update affected fixtures and document shared contracts

**Modify documents:**
- `docs/protocol/protocol.md`
- `docs/protocol/tv1-m4-contracts.md`
- `docs/protocol/tv2-004-contracts.md`
- This plan's task checkboxes and verification record.

**Affected fixture candidates; edit only assertions/setup invalidated by the above:**
- `Assets/_Project/Tests/EditMode/MatchScoringAndRankingTests.cs`
- `Assets/_Project/Tests/EditMode/OnlineStateTests.cs`
- `Assets/_Project/Tests/EditMode/ShotResolutionAndPresentationCleanupTests.cs`
- `Assets/_Project/Tests/PlayMode/MenuNavigationTests.cs`
- `Assets/_Project/Tests/PlayMode/VictoryFlowTests.cs`
- `Assets/_Project/Tests/PlayMode/NetworkLobbyStartAndPostMatchReturnTests.cs`
- `Assets/_Project/Tests/PlayMode/NetworkMovementTests.cs`
- `Assets/_Project/Tests/PlayMode/AuditSpawnLifecycleTests.cs`
- `Assets/_Project/Tests/PlayMode/NetworkBeanVisualTests.cs`
- `Assets/_Project/Tests/PlayMode/NetworkShotAndPresentationIntegrationTests.cs`

- [ ] Document exact stage matrix, cadence/cap semantics, retained bonus values, attack context and snapshot compatibility, ACK behavior, and offline parity.
- [ ] Search all stage/version/health/timer/scoring expectations. Update each affected fixture explicitly; do not weaken assertions or introduce Ignore/skip paths.
- [ ] In weapon fixture setup (including `NetworkCombatBallisticsTests.Live`), add a test-local `EnterStage(int stageIndex)` helper that advances the existing authoritative clock and ticks each prep/stage deadline in sequence. Use five-stage configurations and stage 5 for unrestricted weapon regression cases. Keep original assertions against actor life/HP/resources after reaching that stage; no reflection assignment to StageIndex, StageCount-based authorization exception, or production-only test flag.
- [ ] Cross-check the seven assembly definitions and pure shared-assembly references remain unchanged.

### Task 8 — Final verification and publication approval

- [ ] Recheck branch, original dirty files, and exact tracked/untracked diff. Stage nothing yet.
- [ ] Run `powershell -ExecutionPolicy Bypass -File tools/Verify-Scaffold.ps1`.
- [ ] Run `powershell -ExecutionPolicy Bypass -File tools/Run-DomainTests.ps1`.
- [ ] Run existing configuration/layout checks and compilation: `Verify-ArenaConfiguration.ps1`, `Verify-ArenaLayout.ps1`, `Compile-UnityAssemblies.ps1` under `tools/`; do not edit tooling to bypass failures.
- [ ] Run `powershell -ExecutionPolicy Bypass -File tools/Run-Tv31Unity.ps1 -Phase EditMode` and `-Phase PlayMode`; retain logs/XML only as ignored local evidence. Use `Assert-UnityTestResults.ps1` with its declared parameters to validate fresh reports, nonzero case counts, zero failures, and no newly ignored tests.
- [ ] Record actual commands, exit codes, pass/fail/skip counts, and HEAD. Distinguish pure-domain execution, compile-only probes, native Unity runs, and manual evidence. Earlier session results do not count as current validation.
- [ ] If Unity is already open or licensing blocks tests, do not terminate processes/delete locks/change license state without approval; report the blocker and leave acceptance unchecked.
- [ ] Inspect multiplayer/guest reconnect, full offline flow, HUD and teardown in the actual runtime; automated fast clocks do not prove real-time presentation or bot navigation quality.
- [ ] Run `git diff --check` and inspect paths for prohibited artifacts and unrelated dirty files. Review server trust boundaries and all acceptance cases against the final diff.
- [ ] Present changed files, test evidence, remaining failures/risks and assumptions; ask approval for the concrete commit(s) and push to this existing branch/PR. Wait. Never merge.

## Review focus

1. Stage transition during a windup/flight/charge: stale hit cannot affect new-stage health or durability (Tasks 1/3/4).
2. Reconnect/UI enable at prep second 6: banner stays hidden, deadline retained, no input before ACK (Tasks 3/5).
3. Island full of actors/rocks: placement retries preserve valid state and do not unlock a stranded actor (Tasks 4/6).
4. Four simultaneous deaths or tied negative scores: exactly one death/kill event per life, shared deterministic final ranking (Tasks 1/4/5).
5. Mixed-stage full cap and successive pickups/throws: equal scheduling opportunity, no off-island leftovers or slot over-allocation (Tasks 2/3/4).

## Verification record for this planning phase

Source inspection, Git status/log, and baseline whitespace inspection only. No code edits, gameplay test runs, commits, branch switches, pull/rebase, push, or PR writes have been performed in this planning phase. Approval of this document authorizes implementation only; commit/push approval remains a later gate.

Builder review completed: clarified single-stage fixture migration and melee-versus-throw authorization before resource consumption; corrected all referenced source paths. No additional implementation blocker was raised. The user subsequently approved the proposed gameplay calls above.

## Execution ledger

- Base: e818f35, current branch unchanged. User approved this plan. All pre-existing dirty files preserved.
- Ruling: keep the ledger in this approved document, rather than creating scratch workspaces outside the user's allowed paths. No commits or cleanup deletions during implementation.
- Pre-flight: Tasks 1/3/4 share attack/loadout/impact contracts; Tasks 2/3/4 share stage timing and spawn cap; Tasks 3/5 share prep elapsed projection. Implement domain contracts first, then both adapters, then shared HUD.
- Tasks 1/2 domain slice: observed three pickup regressions fail before authorization; strict rules exposed 16 legacy weapon fixtures. Migrated those fixtures through actual stages to stage 5; preserved relative test timestamps with a 720s epoch. Added full attack matrix, stale-stage/environment damage, banner boundary, and shared spawn schedule tests. Domain run: 412 passed, 0 failed, 0 skipped. Integration steps remain open.

- Ruling: network weapon fixtures invoke the existing private timer-expiry transition, then wait through the real prep clock. Mirror uses Unity unscaled time and cannot share the domain fixture's 720s fast-forward. This changes test setup only: no production stage selector, direct StageIndex assignment, or StageCount authorization exception. Dedicated domain/end-to-end tests retain timer assertions.
- Task 3 edit-target correction: ServerReconnectController.cs constructs the baseline and must populate PrepDurationSeconds. This necessary integration edit was added to the plan; no unrelated reconnect behavior is changed.
- Tasks 3?5 integration: common runtime authorization/loadout, launch-stage identity, confirmed-hit durability, shared spawn scheduler, authoritative prep elapsed HUD and 4s hide are connected. All seven assemblies compiled independently with project warnings as errors before native testing.
- Native verification: sandbox Unity PID 23548 looped licensing errors. User approved stopping that test process and retrying outside sandbox. Escalated EditMode produced 521 passed, 0 failed, 0 skipped. PlayMode is running; no passing integration claim yet.
- Static verification: scaffold passed; configuration 5547 assertions; saved-layout 7917 assertions. Test outputs remain local/ignored.

- First full native PlayMode: 710 total; 676 passed, 32 failed, 2 existing external Input System integration skips. XML preserved locally as TestResults/parity-first-playmode.xml. Failures exposed legacy stage-1 weapon fixtures, old 30s lease assertions, and mismatched setup/selection. No Ignore/skip changes were made. Final whole-project run will select SmallArena test namespaces so external unstable mouse tests do not obscure project results.
- Fresh static review identified P2 offline fallback success and P2 throw cap overflow, plus P3 corrupted preparation text. All three targeted native regressions failed before fixes: blocked placement; offline collect/refill/throw created 5 items; online collect/refill/throw created 5 items (TestResults/parity-review-red.xml).
- Final fixes: reject unvalidated center fallback; reserve world capacity before spending a throw; restore the exact Vietnamese preparation label. Focused offline/loot native run: 17 passed / 18, 0 skipped; all three review regressions passed. Remaining failure selected an unrelated fresh slipper instead of the thrown item's identity; fixed the test to track its own flight.
- Ruling: full-cap throws retire a stationary ground pickup to reserve a slot; never evict a flight. Reject before consumption if no room can be reclaimed. Simply blocking throws at a full ground cap could deadlock four equipped players. Cost: a ground weapon can be retired when another weapon is thrown; documented in the current gameplay contract.
- Ruling: stage-0 placement on isolated non-island test floors retains explicit fixture positions; production five-island terrain always performs random stage-0 placement. The old custom-floor tests deliberately exercise readiness/fall barriers at off-map coordinates, not authored island geometry.
- Added native regressions for blocked online/offline placement retries, replacement-life offline bullets, lethal damage popup, and collect-refill-throw cap. Latest domain run remains 412/412, 0 skipped. A second affected-fixture native run is in progress.
- Additional affected fixture targets disclosed before edits: AuditSpawnLifecycleTests.cs (pre-start fall is rescued by stage prep, then a live fall must still kill/respawn) and NetworkBeanVisualTests.cs (equip in the permitted stage). Both are within the allowed Tests scope.
