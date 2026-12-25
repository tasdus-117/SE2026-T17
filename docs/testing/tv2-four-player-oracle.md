# TV2 four-player acceptance oracle

Baseline **adeefa1** (gameplay v13). These are expected observations for
[#24](https://github.com/tasdus-117/SE2026-T17/issues/24). Record the actual build,
stage, slot, life and binding at each observation. Rebuild all peers together.
The archived P01–P23 automation coverage applies only to its recorded inputs.

## Stage and combat checks

Use the [prefab](../../Assets/_Project/Prefabs/Network/ArenaNetworkRoot.prefab),
[session setup](../../Assets/_Project/Scripts/Server/Sessions/ServerMatchLifecycleController.cs)
and [stage rules](../../Assets/_Project/Scripts/Shared/Domain/MatchSessionRuntime.cs)
to identify the preset. Use the literals below for comparison. Stage numbers
are one-based here. Start each combat timer after 10 s of preparation.

| Stage | Combat time | Allowed weapon | First wave delay / cap |
| --- | ---: | --- | ---: |
| 1 | 60 s | Unarmed | No pickups |
| 2 | 60 s | Slipper throw | 3 s / 8 |
| 3 | 60 s | Broom | 8 s / 6 |
| 4 | 60 s | FishGun | 8 s / 6 |
| 5 | 90 s | All | 4 s / 10 |

For four eligible players and five active weapons on stage 3, expect at most
one new pickup at the next wave. Placement can fail. On stage 5 the weights
40/30/30 do not guarantee a particular mix in one wave.

| Setup and action | Expected server observation | Client check |
| --- | --- | --- |
| Host plus three peers ready, start | Countdown 10 s, HP 10, phase gates actions | Same roster and stage, HUD unlocks after prep |
| Sprint from full budget for 2.5 s uninterrupted | 50 → 0, exhaustion. Rest 1 s then 0.75 s to reach 15 | Start moving again at 15 and verify sprint resumes |
| Stage 1, full stamina, stationary secondary attacks at 0, 0.3, 0.6 s | Budget 45, 40, 30. Reject at 2.399 s. Accept a new chain at 2.4 s | Use server timestamps and observe both hands |
| Empty hands, approach eligible ground item within 1.5 m | Auto-pickup awards at most one carrier. Occupied slot rejects replacement | Same item vanishes for observers |
| Stage 2, throw at body with charge fractions 0, 0.5, 1 | Base damage 1, 2, 3. Four uses, spend one per damaging throw | Recover remaining uses after landing, check miss separately |
| Stage 3, final Broom use | Body hit for 2 after 0.20 s. Repeat against a replacement life and expect zero | Observe HP and one death entry on a lethal hit |
| Stage 4, clear body shot at 29.99, 30, 30.01 m swept contact | Hit, hit, miss. One round per accepted shot, 12 → 11 even on miss. Cooldown 1 s | Compare impact to HP after flight, check cover separately |
| Kill once, block every safe spawn | One death. Stay dead while blocked at 4 s. Retry after 0.5 s. Free a safe point | One new life at HP 10, 1 s protection, then fresh attack |
| Disconnect and resume within grace | Revoke old binding. Withhold input until baseline ACK and server commit | Compare life, weapon, score and phase before testing fresh input |
| With all four connected, end stage 5, return to lobby and replay | Score = kills − deaths. Winner first, then score, kills, damage descending and slot ascending | Compare final rows and verify fresh match resets scores |

On a timeout with no early winner, compare these rows in order.

| Slot | Kills | Deaths | Damage | Score | Rank |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 0 | 2 | 1 | 21 | 1 | 1 |
| 1 | 2 | 1 | 20 | 1 | 2 |
| 3 | 1 | 0 | 40 | 1 | 3 |
| 2 | 0 | 3 | 0 | −3 | 4 |

With all counters zero, expect slot order 0, 1, 2, 3. Test a permanent
departure separately because a declared winner takes priority in the standings.
For auto-pickup use [NetworkLootItem](../../Assets/_Project/Scripts/Networking/NetworkLootItem.cs).
For late damage compare [flight identities](../../Assets/_Project/Scripts/Server/Combat/ServerCombatFlights.cs)
against the victim life at contact. Test the [offline flight loop](../../Assets/_Project/Scripts/Server/Combat/OfflineCombatFlights.cs)
independently at both 0.02 s and 0.07 s. The [online range report](tv2-006-results.md)
covers a different simulation.

Use [combat rules](../../Assets/_Project/Scripts/Shared/Domain/CombatBallistics.cs)
and [stamina](../../Assets/_Project/Scripts/Shared/Domain/SprintRules.cs) to diagnose
a mismatch. Isolate body hits from zone bonuses, protection and other attackers.
Measure deadlines on the server clock. Compare discrete values exactly after
replication settles. Record observed sampling gaps and round-trip time. A 0.2 s
poll can miss an entire windup. Capture execution and impact events separately.

Use an independent server event log to check four timing boundaries.

| Boundary | Before | At the boundary |
| --- | --- | --- |
| Aim age, 0.25 s | Eligible at 0.249 s | Eligible at 0.250 s, expired at 0.251 s |
| Gun cooldown after acceptance at 12 s | Reject at 12.999 s | Allow at 13 s with ammo and fresh sequence |
| Charge at 1.2 s | At 0.6 s the fraction is 0.5 | At 1.2 s fraction is 1, any extra hold stays capped |
| End of stage | Sample the last active tick | Reject old-stage impacts in prep |

For an exact deadline use a controlled simulation clock. A live capture
can establish event order and observed latency. Record the first eligible
tick after each deadline when the fixed step does not land on it.

Run three rounds on one identified build, plus separate tie, reconnect during
flight and blocked-spawn cases. Collect every process log, peer count and teardown
result. A scripted fixture that expects manual pickup or a single kill-target
round needs updating before its verdict can be used. HUD and input need visible
windows. No v13 multiplayer result is asserted here.

## Input, reconnect and ground checks

- Hold move, jump and sprint through focus loss. Regain focus, release
  all controls, then provide fresh input. Record the first accepted move
  and jump sequence. [Movement](../../Assets/_Project/Scripts/Server/Simulation/ServerPlayerMovement.cs)
  uses server receipt time. An unseen newer sequence from the same life
  and binding can arrive after control returns. Repeat with a prior life
  and a prior binding. Both must be rejected.
- On each island test a blocked marker, slope and edge with two visible
  peers. Compare 1.499 m and 1.500 m between active actors in 3D. The
  boundary passes distance alone. Record floor support, capsule clearance
  and HUD separately. Policy sign-off remains with [#78](https://github.com/tasdus-117/SE2026-T17/issues/78).
- In a short-respawn fixture, launch before the victim dies and arrange
  contact after the new life loses protection. Expect zero
  HP loss from that projectile. In a separate
  case, disconnect during flight and resume before timeout. Compare the
  baseline with the final state after ACK, including ammo, kill credit
  and flight identity. A launch event must not replay.
- Separate process launch, first lobby, readiness and completed-round
  counts. Log KCP teardown before reusing the port. A failure at startup
  leaves later observations untested. Compare [the previous startup trace](tv2-session2-resume-results.md)
  only against its pinned build.

## Archived TV2-010 matrix (12-Dec-2026)

Historical source baseline: `9b41173ec0607adaad5018a418435592b9f675ed` (main after #88/#90),
Unity **6000.6.8f1**, Windows x64 Mono, Mirror/KCP. This is an independent expected-results
specification for [#24](https://github.com/tasdus-117/SE2026-T17/issues/24), not a new acceptance run.
The complete PREP-03 and M3 records below remain historical. This section supersedes their
two-kind pool, Club timing, flat-arena and game-protocol v5/v6 assumptions. P01–P18 keep
their meanings; P19–P23 add sprint/geometry/restoration cases. O identifiers retain historical traceability.

### December configuration and source

The [network root prefab](../../Assets/_Project/Prefabs/Network/ArenaNetworkRoot.prefab)
enables ranged weapons. [BeginSession](../../Assets/_Project/Scripts/Server/Sessions/ServerMatchLifecycleController.cs)
uses HP10, base damage1, base cooldown1s/range1.8m, speed5m/s, input timeout0.25s,
countdown3s, spawn grace10s, match180s, target5kills, respawn3s, protection1s,
retry0.5s, minimum player spawn separation1.5m, unlimited lives and postmatch10s.
Do not substitute `GameplayConfiguration` constructor defaults: its **100HP/25damage/0.5s/30m/5m**
profile belongs to rules-v0.1 design and Configure-seam/Domain tests, not this production preset.

Literal [weapon profiles](../../Assets/_Project/Scripts/Shared/Domain/CombatBallistics.cs):

| Weapon | Damage | Cooldown | Reach | Finite resource | Contact |
|---|---:|---:|---:|---|---|
| Unarmed | 1 | 1s | 1.8m | Unlimited | Immediate melee trace |
| Slipper (`DamageBuff`) | 2 | 0.45s | 1.35m | 12 uses | Scheduled 0.08s windup |
| Broom (`Broom`) | 2 | 0.95s | 2.4m | 12 uses | Scheduled 0.20s windup |
| FishGun (`RangedWeapon`) | 1 | 1s | 30m from muzzle | 12 rounds | Server swept projectile, 24m/s, radius0.04m |

Throw contact damage is1, radius0.12m; launch horizontal speed10m/s or15m/s while
server sprinting, upward speed3.5m/s, gravity18m/s². Throws settle on contact, never
deal repeated resting damage, and retain original resource/deadline for recovery.
See [server flights](../../Assets/_Project/Scripts/Server/Combat/ServerCombatFlights.cs).
An accepted action spends its resource and commits its shared cooldown at acceptance,
including miss/cover. The final melee use retains its captured profile for delayed contact.
A rejected action spends neither resource nor gameplay deadline; damage/score require valid impact.

Game admission/reconnect is **v7** in [ReconnectContracts](../../Assets/_Project/Scripts/Shared/Protocol/ReconnectContracts.cs).
Room Directory REST remains **v5** in [DirectoryConnectionOptions](../../Assets/_Project/Scripts/Shared/Domain/DirectoryConnectionOptions.cs).
These are separate protocols. Build all four game peers from compatible, identical source/configuration.

### December independent expected matrix

All values below are literals or explicit arithmetic; never calculate expected values with
the production damage/ranking code. Every client must converge to the server's stated result.
`N` means existing native suite, `H` the four-process runner, `S` a separate process scenario,
`W` a real-window/device check. Coverage assignments describe capability, not execution results.
Suite files are under `Assets/_Project/Tests/EditMode` or `Assets/_Project/Tests/PlayMode`.

Traceability to the existing [test plan](test-plan.md): FR/AC/TC-201 admission/readiness
→ P01/P15; FR/AC/TC-202 movement → P19–P23; FR/AC/TC-203 cooldown/resources → P03–P07/P09;
FR/AC/TC-204 hit validation → P05/P06/P08/P16/P17; FR/AC/TC-205 death/credit → P11/P12;
FR/AC/TC-206 respawn → P11/P22; FR/AC/TC-207 scoring → P13/P18;
FR/AC/TC-208 lifecycle/reconnect → P01/P14–P17/P21/P23; FR/AC/TC-209 evidence → all cases.
These are coverage links, not a claim that every acceptance criterion has passed.

| Case / historical trace | Initial condition → action | Expected server → expected clients | Verification route / limits |
|---|---|---|---|
| P01 / O01–O03 | Four connected slots; Ready/host Start | Capacity4; at least2/allReady; Waiting barrier, Countdown3 then InProgress180. HP10, life1, empty loadout/score/feed. Missing spawn after10s disconnected; fewer than2 abort without winner | H positive flow; N `MatchLifecycleDomainTests`, `NetworkMatchLifecycleTests` and `AuditSpawnLifecycleTests` for missing spawn/phase gates; W countdown |
| P02 / O13 | Ranged round initial placement | Three fresh world weapons: one Slipper, one FishGun, one Broom, with0.5s placement retry; no Ammo item. Unsafe placement waits | H initial pool; N `NetworkCombatBallisticsTests`, `WeaponRespawnAndObstaclesTests`; geometry separate |
| P03 / O13 | Unarmed; E within1.5m of exact item | Only one owner consumes netId. Slipper/Broom:12 uses/D2; FishGun:12 rounds/D1. Other observers lose same item; no automatic pickup | H Slipper/FishGun; N Broom/competing pickup; W E prompt |
| P04 / O08 | Equipped; try E another weapon or legacy Q | Reject; no loss/refill/toggle/reserve slot; valid G then E remains possible | N `CombatBallisticsDomainTests` and `WeaponPickupTests`; H does not assert Q/E rejection |
| P05 / O06–O08 | Slipper or Broom;12 accepted actions | Uses11…0; final accepted swing still D2 at0.08s/0.20s; then unarmedD1. Cooldowns0.45s/0.95s. Rejection spends nothing. Captured target life/heading gates delayed impact | H Slipper misses only; N `ExpressiveSlipperContactWaitsForWindupAndLastUseKeepsProfile`, `ExpressiveBroomHitsBeyondSlipperReachWithCapturedLastUse`, FR205 delayed-melee cases in `NetworkCombatBallisticsTests` |
| P06 / O06,O08 | FishGun;12 accepted shots | Ammo11…0 including miss/cover; D1 only at swept contact. Range30m includes final sweep; not immediate command-time HP mutation | H positive shots; N FR204 range29.99/30/30.01 matrix in [TV2-006](tv2-006-results.md) |
| P07 / O08 | Empty equipped gun; fire | No launch, HP, score or deadline mutation; remains equipped until G | H and N `EmptyMagazineRejectsWithoutCooldownAndAmmoPickupIsDisabled` |
| P08 / O07,O08 | Cover/muzzle overlap; simultaneous lethal impacts; life or binding changes in flight | Closest cover blocks; one effect per flight; target replacement life unaffected. Attacker old life/generation cannot score; retained target same-life rebind alone does not cancel valid attacker flight | N `NetworkCombatBallisticsTests`, `CombatBallisticsDomainTests`; S reconnect-during-flight NOT RUN by ordinary H |
| P09 / O13 | G then settle and E | Immediately unarmed; contact damage1 at most once, recover original ammo/uses and max(existing,drop) deadline. Empty gun recoverable; no refill | H FishGun11 rounds recovery; N `ThrowAndReclaimPreserveAmmoAndSharedDeadline`, `ThrownClubTransfersRemainingDurabilityWithoutReserveSlot`; W flight/pose |
| P10 / O13 superseded lease | Ranged world replenish | After three initial items, next fresh weapon no earlier than30s from previous successful fresh spawn; cap4 counts all non-bullet world weapons including drops/flying throws. Unsafe/cap delays rather than replaces items | H sampled intervals/cap; N `WeaponRespawnAndObstaclesTests`/`NetworkCombatBallisticsTests`. Melee-only carrier-loss30s lease is separate; not the ranged renewal clock |
| P11 / O10–O12 | Death; safe candidate available or all blocked | At3s earliest eligible spawn: HP10, LifeId+1, loadout empty, score retained. No marker → remain dead, retry≥0.5s. Teleport before publication, once/life; protection1s blocks attack/damage, allows fresh movement | N `TV2008_DeadlineCommitsOnce_ProtectionHasInclusiveExpiry`, `TV2008_AllBlockedWaitsUntilExactRetry_ThenPublishesOneLife`, stale callback/ACK cases in `NetworkMatchLifecycleTests`; H positive respawn; S blocked-marker recipe [TV2-008](tv2-008-results.md) |
| P12 / O07,O09 | HP3 receives D2 twice; separately falls at HP7 | HP1→0; credited2+1=3, one kill/death/feed per life. Environment remainder7 gives no opponent kill/damage credit; no self kill. H first kill1bullet+1throw+8bullets=10 | N `MatchScoringAndRankingTests`, FR205 two accepted bullets/one lethal effect; H single-attacker ledger; S multiple attackers/environment; W feed |
| P13 / O14 | Host makes5 kills before timeout | Host K5/D0/actualDamage50; victim K0/D5; others0. Rank killsDESC/deathsASC/damageDESC/slotASC; Host alone VICTORY. Ended cancels action/respawn | H explicit final rows; N `MatchScoringAndRankingTests`/`NetworkScoreboardAndRematchTests`; W results |
| P14 / O16–O17 | Ended10s or host return; repeat rounds | Same room/slots/connections; Ready=false; old actors/state/loot/flights/feed gone. Fresh session/HP10/life1/empty loadout/K0/D0/damage0; three independent rounds | H; N lifecycle/score/lobby suites; W held input/reset |
| P15 / O18 | Partial fourth round client Leave then host Leave | Voluntary leave bypasses grace; departed actor gone, remaining clock advances. Host stop → all MainMenu/offline, no identities/members, all exit0/no owned survivors/UDP reusable | H; N `NetworkRetainedReconnectTests` voluntary leave and lifecycle teardown; no LAN conclusion |
| P16 / new reconnect | Unexpected drop during active flight; rejoin≤15s | Retain participant/body/life/score/resources/current slot; current generation/baseline contains loadout/deadline/flights/layout. Reconnect does not refill or extend protection/contact | N `RetainsSameBodyLifeScoreAndCapacityUntilMatchingBaselineAck`, `ExpressiveReconnectKeepsActiveProtectionAndPendingBroomWithoutExtendingEither`; S actual process reconnect required, H does not force it |
| P17 / O05,O19 | Awaiting baseline ACK; old-generation command then valid ACK/input | No movement/fire/pickup before matching session/snapshot/revision/generation ACK and commit. Old generation rejected; correct current-life fresh input works after neutral release | N `RealCommandIngressRejectsUnackedAndOldEpochWithoutPoisoningMovement`, `TV2008_RetainedPendingLifeCannotSpawnBeforeAck_OrAfterReset`; S/W restoration |
| P18 / O05,O08,O15 | Timeout180s; tied standings; invalid/boundary requests | Timeout before late attack/respawn. A(slot0)K2/D1/dmg21, B(slot1)K2/D1/dmg20, C(slot2)K2/D2/dmg30, D(slot3)K1/D0/dmg40 → A,B,C,D. All-zero → slots0,1,2,3; slot0 wins, not Draw | N `MatchScoringAndRankingTests`/`MatchLifecycleDomainTests`; S timeout/tie; H kill-limit does not prove this |
| P19 / O04 | Fresh clamped world-XZ move and Shift | Sprint iff Shift and magnitude²≥0.25 (0.49 cardinal false,0.50 true). Full walk5m/s; sprint8m/s; diagonal clamped. Idle Shift no sprint. Client multiplier cannot override server | N `SprintRulesRequireMovementAndScaleSpeedJumpAndThrow`, `SprintIntent_NearZeroMoveInput_NeverActivatesSprintOrBoostsJumpHeight`, `NetworkMovementTests`; S positive motion; W feel |
| P20 / O04 | Grounded jump/throw during active sprint, then release | Jump height1.2→1.62m (velocity uses sqrt(2gh), not1.35×velocity); throw10→15m/s from server `IsSprinting`. Idle/released/stale input gives base jump/throw. Cooldowns/resources unchanged | N `SprintIntent_IncreasesServerSpeedJumpHeightAndDistance_WhileIdleNeverSprints`, Domain sprint test; server-sprint throw launch needs S/W, not proven by H |
| P21 / O05,O19 | Hold WASD/Space/LMB/G/Shift across focus/menu/control loss, disable, death or rematch | Clear held intent, pending jump, freshness, sprint and vertical impulse; temporary revoke retains sequence/jump watermarks. Client waits for all bound controls neutral; release then fresh press restores movement/Shift. No replay | N `SprintHeld_ClearsOnFocusLossMenuAndGameplayBlock_AndWaitsForNeutral`, `RevokedControl_ClearsIntentAtIngressAndSimulation_PreservesReplayWatermarks`, `RuntimeDeathRespawnBetweenObservations_ClearsFreshIntentAndRetainsWatermarks`; W1280×720/1920×1080 still required |
| P22 / O04,O09,O11 | Traverse five-island terrain; attempt inner/outer gap, slope/edge spawn and cover | Five organic islands: center meadow, north twin hills, south crater, east diagonal ridge, west stepped plateau. Gap has no floor; insufficient jump falls belowY=-5 → environment death. Clearance uses actual designated floor, not global AABB height. Test walk/sprint landings in both directions; no claim every gap walk-clearable | N `FiveOrganicIslandsAreNonRectangularExpandedAndHaveClearableJumpGaps`, `Floor_IsSolidFiveIslandMeshCollider_WithJumpGapsAndUndulatingSurface`, `FallingIntoJumpGap_TriggersFallDamageDefeat`; S online traversals/sloped respawn; W camera/occlusion/angel/HUD |
| P23 / O05 | Unseen serial-newer same-life current-binding packet generated before temporary revoke arrives after restore | Accepted if current ownership/binding/readiness/phase/life/finite gates pass. Freshness starts at server receipt, timeout inclusive0.25s; valid new grounded jump can fire. Packet received while revoked rejected without advancing watermark. No send-time or revoke-epoch fence | N movement revoke/sequence tests plus source audit below; S delayed-arrival probe if strict fence requested. No runtime policy change |

### Movement and safe-spawn confirmations (#40 / #78)

[TV1's receipt-time conclusion](https://github.com/tasdus-117/SE2026-T17/issues/40#issuecomment-7238936048)
still matches [NetworkMovement](../../Assets/_Project/Scripts/Networking/NetworkMovement.cs),
[ServerPlayerMovement](../../Assets/_Project/Scripts/Server/Simulation/ServerPlayerMovement.cs) and
[MovementInput](../../Assets/_Project/Scripts/Shared/Protocol/MovementInput.cs): v7 adds Sprint and
BindingGeneration but no send timestamp or temporary revocation epoch. P23 is the observed
contract, not a complete in-flight revocation guarantee. TV1 confirms continued suitability;
TV3 confirms real-device neutral release/restoration in P21. A stricter fence needs a separate
protocol decision. Source confirmation is not human policy approval.

At the December baseline, `TrySpawnPosition` uses **1.5m Euclidean 3D** distance from other `CanAct` actors,
rejecting `<1.5` and permitting the exact boundary if physical clearance passes. Candidates
are `startPositions[(slot+n)%count]`, first valid; no farthest-from-nearest optimization.
It checks full capsule footprint against floor AABB, center ray hits designated floor with
normal.y≥0.7, computes ground+halfheight+0.04 minus scaled center offset, and rejects
Environment/Player-layer capsule overlaps except own object/designated floor.
The AABB footprint check is **not** proof of full curved-island support at every edge:
sloped/curved-edge placement on the actual mesh needs P22 process/window verification.
Existing TV2008 geometry test covers flat-floor edge/cover/player overlap and1.499/1.5/1.501m,
not every new island slope. Do not silently replace this policy with historical **5m horizontal,
max-nearest/stable-index**. TV1 owns lifecycle/retry/ACK confirmation; TV3 owns marker geometry,
full support and visible respawn. Their policy reconciliation remains pending under #78.
Loot has separate2.5m horizontal player spacing and a maximin selector; it is not player respawn.

### Measurement and Session 2 prerequisites

Use `tools/Build-FourPlayerHarness.ps1`, `tools/Invoke-FourPlayerHarness.ps1`,
`tools/FourPlayerAutomation.cs`, `tools/FourPlayerHarnessBridge.cs` and
`tools/FourPlayerHarnessChecks.ps1` from the same final oracle revision. This delivery updates
runner protocol7, initial three-kind pool, and renewal indexing after the three initial spawns.
The runner exercises Slipper depletion and FishGun/recovery; Broom combat, sprint, timeout/tie,
environment, blocked spawn and actual process reconnect remain native/separate/manual cases.

The bridge still places actors relative to `FloorCollider.bounds.max.y + 1.04` and uses AABB/grid
candidates. That fixture was authored before the five-island mesh: **terrain-aware fixture
placement is NOT VERIFIED**. TV1/TV3 must validate pickup height, grounded capsule support,
level combat corridor and cover clearance on this source before interpreting a run. If it
cannot arrange safely, record infrastructure failure and fix the isolated fixture; never flatten
the production arena, disable cover or weaken the oracle. No process acceptance is claimed here.

Snapshot target is0.1s/10Hz, not a guarantee. For each worker retain complete `stream-*-*.jsonl`,
deduplicate by sample sequence, sort, and report count/min/median/p95/max of consecutive `now`
deltas and missing sequence counts. Latest-frame `observed-*.jsonl` can omit intermediate
samples: report its consumer gaps separately. No gaps were measured this session because the
acceptance run is NOT RUN. Gap>0.5s → timing NOT VERIFIED unless authoritative event/native
evidence resolves it. TV1 re-confirms measurement/tolerance on current telemetry.

Exact HP/K/D/actualDamage/life/session/Ready/items/winner/rank after convergence; clock spread≤0.75s,
checkpoint watchdog90s, overall watchdog900s (not latency SLAs). Ended pose delta X/Z≤0.05m.
Stopped-pose≤0.15m after2s remains provisional/unasserted. Native exact server boundaries
use explicit before/at/after times (epsilon1e-6s); **zero early allowance**. Runner's sampled
fresh-spawn interval≥29.85s is only an observation check, never proof of the exact30s deadline.
Use full reliable `combat-*.jsonl` keyed by session/actor/life/generation/sequence and launch/impact
for sub-sample ordering. This journal covers combat, not authoritative death/respawn/loot timestamps;
those require native boundaries or a separate server probe. Snapshot action tail16 is not full history.

Session 2 must pin the final published commit and instrumentation/oracle hashes, build a fresh
instrumented Windows x64 Mono player, and use its matching executable/data manifest for **all4**
peers. Retain active prefab configuration above and v7 (REST directory v5 separate). Record native
XML/build report, source/tooling/binary/content hashes, topology/PIDs/port/commands and cleanup.
Do not reuse historical .tv2-005/006/007/008 binaries. A production build and an instrumented
build have different identities. Build preparation may proceed separately; **this session stops
before `Invoke-FourPlayerHarness.ps1 -Rounds 3`**. Final verification/limits are in
[the session report](tv2-010-results.md). #26/#27 closed records do not certify this candidate.

## Historical — PREP-03

> **12-Dec-2026 baseline notice:** PR #88/#90 are merged on main `9b41173`: gameplay reconnect is **7**, five organic islands/gap2.4m/12–15 obstacles and Shift Sprint are active alongside M5.4 Auth/Transport. Directory REST5 is independent. The dated v6 applicability notice and oracle/evidence below remain historical. Use [current source/QA/debt](arena-islands-sprint-baseline.md); rebuild matching Client/UNITY_SERVER and refresh harness expectations before claiming a new four-player acceptance run.

> **06-Dec-2026 applicability notice (TV2-006):** PREP-03's literals below predate
> expressive combat #68. Current reconnect is **v6**, equipped melee is slipper or
> broom with scheduled contact, and ranged is the fish gun. Do not use the old
> initial two-kind pool, immediate club timing, v5 labels or runner's old assertions
> as post-#68 acceptance. Refresh the runner and independent expectations together
> under [#24](https://github.com/tasdus-117/SE2026-T17/issues/24) (TV2 expectations,
> TV1 harness, TV3 visible outcomes), then rebuild matching binaries for #27/#26.
> [Expressive tuning](expressive-combat.md) and the [FR-204 contact matrix](tv2-006-results.md)
> govern the affected cases. The dated oracle and historical evidence below are
> preserved; this notice does not certify a new four-player run.

**Bản cập nhật để TV1/TV2/TV3 review, chưa human sign-off #24/#27.** Runtime M4 sau PR60, base cập nhật PREP-03 là `9149ab61f40265046e5d97b238e0de1b15a0e783` (PR62/PREP-02). Không ghi nhận một lượt nghiệm thu mới trong thay đổi tooling này. Oracle M3 ngày25/11/2026 được giữ nguyên trong phần Historical bên dưới, không dùng làm luật ranged hiện hành.

### 1. Identity, topology và scope

- **1 Host + 3 Client executable độc lập**, KCP localhost, **3 round hoàn tất liên tiếp**, rồi partial round thứ4 kiểm client Leave và Host Leave. MainMenu → MultiplayerHub → Host Room / Join Code, bốn slot, allReady → Start; không debug/bootstrap bypass.
- Build mặc định resolve **git HEAD** thành SHA40; `-SourceCommit` (alias của `-Commit`) và `-ExpectedCommit` cho phép pin rõ SHA. Không dùng SHA mặc định lịch sử. Product Assets/Packages/ProjectSettings được git archive từ SHA đã resolve, không lấy uncommitted runtime source.
- Cả4 process dùng một executable/data: sidecar kiểm SourceCommit, BinarySHA256, ContentSHA256, tooling hashes, telemetry version2/0.1s; build tooling manifest gồm oracle. Thay source/tool/oracle phải rebuild, không đổi sidecar để né kiểm tra. Source SHA không phải binary SHA256: phải ghi cả hai.
- Opt-in `SMALL_ARENA_FOUR_PLAYER_HARNESS` + CLI `--four-player-harness`; instrumentation chỉ chép vào validation project ignored. Fixture teleport trên host chỉ bố trí ca kiểm tra, không thay quyền damage/pickup/cooldown phía server. Aimed/throw/pickup vẫn đi qua Mirror Commands.
- Không thêm Phase3 job vào CI: GitHub Actions chỉ Phase1+Phase2. Kết quả localhost không chứng nhận Radmin/LAN nhiềuPC, NAT/Internet, impairment hoặc manual visual/input QA.

### 2. Expected values độc lập

Dùng literal/arithmetic dưới đây, không gọi production scoring/ranking để tính expected. Source chỉ xác định contract: [loadout](../../Assets/_Project/Scripts/Shared/Domain/CombatBallistics.cs), [loot](../../Assets/_Project/Scripts/Server/Combat/ServerLootRespawnController.cs), [flights](../../Assets/_Project/Scripts/Server/Combat/ServerCombatFlights.cs), [reconnect v5](../../Assets/_Project/Scripts/Shared/Protocol/ReconnectContracts.cs).

| ID | Tiền điều kiện / action | Expected server và mỗi observer sau convergence |
|---|---|---|
| P01 | Lobby bốn slot, Ready/Start | Host-only, ≥2/allReady; session mới, HP10, unarmed/ammo0/durability0, score/feed0, bindingReady; sealed spawn barrier rồi Countdown3 → InProgress180 |
| P02 | Ranged production, placement hợp lệ | Hai fresh weapon đầu là **Club (DamageBuff)** và **Gun (RangedWeapon)**; không Ammo item. Nếu chưa có chỗ an toàn thì retry0.5s, không spawn vào cover |
| P03 | E trong1.5m khi unarmed | Consume đúng netId, chỉ một owner; ClubD2/durability12 hoặc GunD1/ammo12. Không yêu cầu tổng loot về0 sau pickup |
| P04 | Đang giữ weapon, E weapon khác / Q legacy | Reject pickup, world item không mất; không weapon toggle/reload/reserve ammo. G→E→attack như PREP-02; neutral-release khi input bị revoke |
| P05 | Club:12 accepted misses/cover hoặc hits, cooldown1s | Mỗi lần mất1use; use cuối vẫn D2, sau đó unarmedD1/durability0. Rejected request không mất use/deadline. Script dùng12 misses, không cộng damage/kill |
| P06 | Gun:12 accepted shots | Mỗi lần mất1round kể cả miss/cover. D1, speed24m/s, range30m. HP chỉ đổi tại server swept impact; không client hit authority. Round cuối để gun rỗng còn equipped |
| P07 | Gun ammo0, fire | Không launch/HP/score/deadline mutation; vẫn equipped. G mới bỏ/ném weapon, không tự chuyển sang melee |
| P08 | Projectile/throw, cover gần hơn target | Cover chặn; projectile/throw journal ghi observer outcome. Không xuyên tường, không duplicate impact/score; target đời mới không bị flight đời cũ damage |
| P09 | G throw rồi E recovery | Throw contactD1 tối đa1lần; unarmed ngay sau throw. Khi settle không contact damage nữa. Pickup giữ original ammo/durability và max cooldown deadline; không refill |
| P10 | World weapon replenish | Mỗi fresh spawn sau hai initial cách spawn trước ít nhất configured30s; khi cap4 thì không thêm/xóa item để tạo chỗ. Count gồm non-bullet world weapons, kể cả dropped/flying throw; bullets không tính. Ranged không dùng timer30s từ carrier death |
| P11 | Carrier chết | Loadout reset unarmed/ammo0/durability0; không drop ở chân. Respawn3s HP10, LifeId mới, score giữ; protection1s chặn fire/damage, cho move. Melee-only lease30s là scope riêng, không áp cho P10 |
| P12 | Lethal hit | Actual damage clamp HP, kill/death một lần/life; self/environment không self-kill. Script first kill:1 projectile +1 throw +8 projectile =10actualdamage |
| P13 | Năm kills của Host | Host K5/D0/Damage50, victim K0/D5, idle players toàn0. KillsDESC→DeathsASC→DamageDESC→SlotASC; Host rank1/winner, VICTORY chỉ Host; Ended đóng input/respawn |
| P14 | Ended10s → Lobby / rematch | Giữ room/slots/connections, Ready=false; old actors/MatchState/loot/flights/feed/actions hết. Session round mới khác, HP10/unarmed/resource0/score0; lặp đủ3round |
| P15 | Partial round4: Client Leave rồi Host Leave | Voluntary leave không grace; departing avatar removed, remaining clock chạy. Sau Host Leave: allMainMenu/offline, no identities/members. Cả4 exit0, zero harness-owned survivors, UDP reusable |
| P16 | Unexpected reconnect, protocolv5 | Grace15s giữ participant/score/LifeId/body/resources, slot vẫn chiếm capacity4; token/session/room proof, BindingGeneration tăng. Baseline gồm weapon/ammo/durability/deadline/active flights/layout |
| P17 | AwaitingBaselineAck | Không move/fire/pickup; chỉ unlock sau ACK đúng snapshot/session/revision/generation và commit. Target rebind cùngLife không hủy flight của attacker hợp lệ; attacker rebind không hợp thức hóa old-generation flight |
| P18 | Timeout/unsafe spawn/invalid input/protection boundaries | Match end180s, respawn retry0.5s, replay/age/life/ownership checks giữ contract; không suy headless happy path đã cover mọi rejection boundary |

**P16–P18 không phải kết quả multi-process đã chạy.** Reconnect-during-flight/fencing có regression native PREP-02; runner PREP-03 hiện quan sát life/generation/bindingReady và dùng v5, không cưỡng bức transport disconnect/rebind. Phải ghi phần này NOT TESTED ở acceptance report nếu chưa thực thi ca riêng.

Phân bổ coverage: runner happy-path kiểm P01–P03/P05–P07/P09–P15; P04 rejection/Q, P08 cover/new-life và P16–P18 cần native hoặc ca riêng. Aimed/throw/pickup automation gọi production command adapters, không mô phỏng phím vật lý/chuột orbit; held-fire/focus/cursor/camera feel và HUD thật thuộc QA#26. Không lấy matrix expected làm danh sách tests đã chạy.

### 3. Sampling, event và tolerance

- Snapshot mục tiêu **0.1s /10Hz** trên worker30fps; ghi sequence/server-clock timestamp từng sample để thấy jitter/gap thực tế. Poll0.1s không bảo đảm quan sát state chỉ tồn tại dưới100ms.
- Launch/impact dùng reliable observer event journal `combat-<worker>.jsonl`, khóa `(session, actorNetId, LifeId, BindingGeneration, sequence, launch/impact)`. Snapshot giữ16 event gần nhất và tổng actionCount trong round; JSONL giữ full history để tránh nhân kích thước artifact theo mỗi sample. Không lấy việc thiếu bullet trong một snapshot làm bằng chứng shot không tồn tại.
- So phase/session/life/HP/K/D/damage/rank/weapon/ammo/durability/generation/bindingReady/loot IDs chính xác **sau convergence**; không average. Position/velocity đang bay không ép bằng nhau tại bốn thời điểm sample khác nhau.
- Clock spread≤0.75s; checkpoint timeout≤90s, tổng watchdog mặc định900s: đây là watchdog/convergence tolerance, không phải latency SLA. Pose khi dừng: provisional≤0.15m sau2s; cần TV1/TV3 đồng ý theo interpolation thực tế.
- Native deterministic boundary tests dùng server time và epsilon phù hợp, không cho phép early resource/cooldown/damage. Harness first-seen fresh-spawn timestamps có độ trễ quan sát: kiểm interval≥29.85s (30s trừ0.15s sampling/frame allowance), ghi số đo raw. Đây **không** cho phép runtime respawn sớm0.15s; muốn chứng minh boundary30.000s phải dùng event/server-clock probe hoặc native test riêng.
- Renewals có thể late vì unsafe placement/cap, không chặn ngược countdown vào death. Runner chờ cap4 rồi giữ qua renewal deadline kế tiếp, không dùng carrier-death timestamp nữa.
- Impact callback cuối trận có thể bị phase-context presentation gate loại sau Ended; chốt terminal outcome bằng authoritative score/HP/result convergence. Không yêu cầu VFX event sau khi context đã kết thúc.

### 4. Kịch bản automation hiện hành

Mỗi round: initial Club+Gun → client1 Club12 accepted misses/vỡ → Host Gun12 → aimed shotD1 → throwD1 → settle/recover ammo11/deadline → tiếp tục aimed combat. Khi gun hết12round, thử fire bị reject/still equipped, throw gun rỗng, đánh unarmed tới HostK5/Damage50. Kiểm newLife/HP/resource reset, replenishment/cap qua next deadline, Ended/freeze/rank, Lobby reset. Tổng3round rồi partial teardown round.

Fixture phải chọn corridor có collider clearance cho actor/muzzle/throw và dùng exact pickup netId. Instrumentation không tạo weapon/resource miễn phí hoặc thay tuning180s/30s/1s. Nếu không đủ safe layout, timeout/failure cần ghi rõ, không tắt cover gameplay để giả pass.

```powershell
$sha = (git rev-parse HEAD).Trim()
powershell -ExecutionPolicy Bypass -File tools/Build-FourPlayerHarness.ps1 -SourceCommit $sha
powershell -ExecutionPolicy Bypass -File tools/Invoke-FourPlayerHarness.ps1 -ExpectedCommit $sha -Rounds 3
```

Build và runner mặc định cũng resolve HEAD; vẫn nên pin `$sha` một lần và ghi lại. Rebuild cùng source/tool/oracle trước khi chạy. Output ignored `TestResults/FourPlayerHarness/`: source/tool/binary/content identities, command lines/PIDs/port, player/stdout/stderr logs, snapshot/combat/event JSONL, summary với rounds/exit/cleanup. Script chỉ báo success sau cleanup/port check.

### 5. Evidence / sign-off

PREP-03 là **code-update**, không chạy full tests/build/4-process acceptance. Static/strict compilation không chứng nhận weaving, discovery LAN, coroutine timing hoặc ba round thực tế. Native tests, localhost4process, Radmin/LAN multi-PC, latency/loss, real-window QA#26 và novice#28 là các scope riêng. TV1/TV2/TV3 phải review oracle và ghi SHA/build trước chốt #24/#27; không tự close issue/merge từ một provisional pass.

## Historical — oracle M3 ngày 25/11/2026

<details>
<summary>Bản M3 gốc, giữ nguyên evidence/giới hạn; không phải active ranged oracle</summary>

Prepared for TV1 @xzviett and TV3 @tasdus-117 by TV2 Long/23001901.
Candidate source baseline: `74a6c56f8e9baeddfa2ef11273b2bf5f21cf9837`.
**Delivered oracle for review; no agreed final integrated build or human sign-off.**
Use M3 H10/D1/C1/R1.8, pickup D2, 5kills or180s, unlimited lives, countdown3,
respawn3/protection1, safe distance1.5, loot30, postmatch10. Approved08-Nov gun
profile H100/D25/C.5/R30 is a separate Configure-seam test profile; do not use
its values as the localhost M3 oracle. No retained reconnect in this matrix.

### Independent expected values

Expected numbers below are literal arithmetic and sorted explicit rows, never
computed by MatchSessionRuntime/ComputeFinalStandings/production hit functions.
Source locators establish observed behavior, not the expected-value calculator:
[lifecycle/config](../../Assets/_Project/Scripts/Server/Sessions/ServerMatchLifecycleController.cs),
[session](../../Assets/_Project/Scripts/Shared/Domain/MatchSessionRuntime.cs),
[health](../../Assets/_Project/Scripts/Networking/NetworkHealth.cs),
[loot](../../Assets/_Project/Scripts/Server/Combat/ServerLootRespawnController.cs),
[replicas/feed](../../Assets/_Project/Scripts/Networking/NetworkMatchController.cs),
[lobby](../../Assets/_Project/Scripts/Server/Sessions/ServerLobbyController.cs).

| ID / precondition and action | Expected server | Expected each client / measurable assertion |
|---|---|---|
| O01 Waiting, sealed4, one not spawned | No gameplay; wait within10s grace, no clock consumed | Four slots; loading/Waiting; no movement/attack/pickup effect |
| O02 all4 spawned; wait3s countdown | Countdown then InProgress; no input mutation before FIGHT; match clock starts180 at actual transition | All peers agree phase; countdown positive then FIGHT; no early HP/score changes |
| O03 one missing at10s grace; fewer than2 eligible before FIGHT | Missing participant disconnected; abort without winner if fewer than2 | No winner/result credit; Lobby recovery. With >=2 spawned, continue countdown |
| O04 InProgress Alive, held move(1,1) for1s obstacle-free | Horizontal displacement <=5m; world XZ; no client speed/delta truth; age exactly.25 fresh, later stale | All poses converge; no continuing held direction/jump after timeout. Fresh current-life input works |
| O05 same sequence, older sequence, invalid float, wrong LifeId; then fresh | Reject without freshness extension/watermark rollback; fresh newer/current-life accepted | No old-life movement/attack; no stuck control after valid input |
| O06 victim HP10, attacker D1; 3 accepted attacks >=1s apart outside protection | HP9,8,7; attacker DamageDealt1,2,3, kills0; victim deaths0 | HP/damage bars and Tab agree with those exact integers |
| O07 victim HP3, attacker D2; two accepted attacks | HP1 then0; actual damage credited2 then1 (total3); kill+1/death+1 once; duplicate lethal callback no extra credit | Single death per life, one feed entry; never HP-1 or DamageDealt4 |
| O08 reject cooldown/invalid aim/wrong owner/life/phase/protection | No HP, score or gameplay deadline mutation; accepted miss/cover consumes C once | Rejection shown only shooter as applicable; no false hit or health prediction. Next valid permitted request still works |
| O09 unprotected HP7 falls belowY=-5 after opponent damaged earlier | HP0, death+1, no last-damager kill/damage credit for environmental remainder | Environment feed (empty attacker), one death, no opponent kill increment |
| O10 death at t0, safe spawn available | No respawn beforet0+3; first eligible update at/after creates LifeId+1, HP10, baseD1, retained K/D/actual damage/cooldown; clear movement/jump/vertical; teleport before life publication | All peers see one new life and grounded pose, no old-life hit/move; HUD buff clears, respawn countdown disappears |
| O11 all markers unsafe at deadline | Remain Respawning, retry no earlier than.5s; never force unsafe spawn; match-end cancels | Pending/respawn view; no fake full-HP actor or early movement. Record geometry/pose if delayed |
| O12 fresh respawn at ts; damage/fire ts+.999 then ts+1 | Protection blocks fire/damage beforets+1; boundary permits if other gates/C met; movement allowed during protection | Fresh movement works; held input from prior life does not replay; no HP loss in protection |
| O13 pickup E, carrier dies/disconnects at tloss | One map item consumed, D2; loss resets carrier buff. No replacement beforetloss+30; safe candidate first eligible update >=30, retry if placement blocked; at most one item | Item disappearance/reappearance converges; no auto pickup or duplicate buff; all clients D/HP agree |
| O14 A kills5 before180s | Ended once, A winner rank1, gameplay frozen; no late damage/respawn | Clock/result stable; VICTORY only A; Tab retains final exact rows |
| O15 timeout at180s; rows A(slot0)K2/D1/dmg21; B(slot1)K2/D1/dmg20; C(slot2)K2/D2/dmg30; D(slot3)K1/D0/dmg40 | Rank A,B,C,D. Exact all0 tie ranks slot0,1,2,3, slot0 winner in **M3**, not Draw | Same ranks/winner on4; do not apply original rules-v0.1 Draw policy to M3. Deadline processed before attack/respawn at/after180 |
| O16 Ended wait10s or Host Return | Lobby, connections/slots retained, Ready=false, old avatars/MatchState/feed destroyed | No stale result/feed; ready again; next session new identity, HP10/D1/K0/D0/damage0/feed0 |
| O17 repeat O02/O06/O10/O13/O14/O16 for3rounds | Independent sessions, no accumulated score/item leases/timers | Four processes remain; all3 final standings agree; no stale Ready/input/life context |
| O18 client3 Leave, then Host Leave in partial fourth round | No retained resume; removed client identity; remaining clocks advance. Host teardown stops network | Client MainMenu; then all MainMenu, no orphan identities/room members, no process/callback leak |
| O19 disable/re-enable, pause/resume, focus loss, death/rematch while holding WASD/Space/LMB | #13 final integrated motor clears intent/freshness/jump/vertical but retains sequence/jump watermark until new avatar server start | At1280x720 and1920x1080: no replay until fresh permitted input; UI clicks do not attack; Tab/cursor/resume correct |

### Tolerances and observation rules

HP, K/D, actual damage, life IDs, session, phase, item count, Ready, winner/rank
must agree exactly after convergence, never average. Use server monotonic time for
cooldown/protection/respawn/loot/deadline boundaries; no early mutation allowed.
Floating clock boundary unit tests use explicit epsilon1e-6s. Localhost harness
allows clock spread <=.75s and checkpoint convergence <=90s (watchdog, **not** a
latency target); snapshots publish about.1s at30fps. Placement/update/network
delays may make respawn/loot late, never early; record actual delta and reason.
Pose convergence tolerance .15m is provisional for stopped actors after2s;
TV1 must approve against send/interpolation settings. A surviving upward impulse
or sustained old horizontal intent is failure regardless of visual tolerance.
LAN/latency-loss thresholds require measured network profile and team agreement.

### Runnable matrix and coverage limits

Run from a checkout containing current #38 tools, with the pinned installed editor:

```powershell
$sha = '<agreed full integrated commit SHA>'
powershell -ExecutionPolicy Bypass -File tools/Build-FourPlayerHarness.ps1 -Commit $sha
powershell -ExecutionPolicy Bypass -File tools/Invoke-FourPlayerHarness.ps1 -ExpectedCommit $sha -Rounds 3
```

Build exports the exact commit into ignored validation project; instrumentation
and player content hashes recorded separately. One host and3 separate SmallArena
processes, localhost KCP; no second production collector or gameplay changes.
Existing runner covers spawn/countdown, movement convergence, attacks,5kills,
death/respawn, loot30s, standings, Lobby resets,3rounds/client+host leave/cleanup.
It drives legacy melee Commands via instrumentation; **does not certify mouse
held-fire/normal device input, real-window HUD, all rejection boundaries,
environmental death, full180s timeout/tie or unsafe-spawn branch**. Use focused
native tests for deterministic boundaries; TV1 manually extends runs/records
O03/O09/O11/O15 as required rather than claiming runner coverage it lacks.

TV1 #27 records exact integrated SHA, config dump, full XML gate, build+content+
tool hashes, four command lines, logs, snapshots, monotonic timings and teardown
(all exits, zero owned survivors, UDP reusable). TV3 #26 uses the **same player
content** with real windows at both resolutions for O01–O19 visible assertions,
especially O19 after #13; capture expected/actual + image/video/time/PID.
Review packet: TV1 authority/life/time/order/watermarks and oracle measurability;
TV3 axes/jump/aim/HUD/copy/focus and oracle visibility. Actual approvals pending.

Localhost/headless results, LAN across real machines, latency/loss measured runs,
visual/input QA and novice playtest #28 are separate reports. No issue closure
from a provisional localhost pass. #20 final publication follows same-build
#26/#27 evidence. Retained reconnect/new FR-204 implementation are later work.

</details>
