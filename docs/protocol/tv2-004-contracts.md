# TV2-004: input, shot, result and presentation contracts

## Gameplay ingress at adeefa1

Use the [version 13 contract](protocol.md) for admission and the
[stage matrix](../testing/tv2-four-player-oracle.md) for gameplay checks.
The [owner Command](../../Assets/_Project/Scripts/Networking/NetworkShotIntentAdapter.cs)
carries [ShotIntent](../../Assets/_Project/Scripts/Shared/Protocol/ShotIntent.cs).
The client supplies `AimX`, `AimZ`, `AimY`, `AimDistance` and `IsSecondarySlap`.
The server derives origin, eligibility, contact and damage.
It checks sender identity, binding,
life and phase before [ShotRequestGate](../../Assets/_Project/Scripts/Shared/Domain/ShotRequestGate.cs)
checks baseline readiness, sequence and age against server time (inclusive 0.25 s).
For example, sequence 8 arriving 0.251 s late expires. Retrying 8 then fails
the sequence check. Neither request spends ammunition.

[NetworkCombat](../../Assets/_Project/Scripts/Networking/NetworkCombat.cs)
separates acceptance from delayed melee and projectile impact. Check server HP
and score at contact. Owner feedback alone cannot establish damage.
The v10 charge cancellation and stage rules are recorded in
[the five-island extension](protocol.md#five-island-parity-extension--protocol-10-historical-wire-version).

## Earlier integration records

Each dated record describes integration at its own revision. Read the FR-203
configuration and CT tables as historical fixtures. For the current preset,
use the [room configuration](../../Assets/_Project/Prefabs/Network/ArenaNetworkRoot.prefab)
and [session constructor](../../Assets/_Project/Scripts/Server/Sessions/ServerMatchLifecycleController.cs).

Prior baseline `main@9b41173` (12-Dec-2026, historical protocol 7/8): includes PR #88 Sprint on the five-island terrain, merged M5.4 Auth/Transport hardening, and PR #94 NET-R02 admission hardening. Movement wire order is `uint Sequence, float MoveX, float MoveZ, uint JumpSequence, bool Sprint, long LifeId, uint BindingGeneration`; admission/resume reject legacy versions. This is independent of Directory REST5 / RoomOwnerClaim2 / HTTP `/v1/*`.

Server-authoritative `SprintRules.IsActive` requires fresh, finite, clamped movement magnitude ≥0.5; speed×1.6, jump-height×1.35, horizontal throw10→15 m/s, upward3.5 m/s for both throws (no FishGun projectile boost). Focus/pause/reconnect/lifecycle invalidation requires neutral release including Shift; stale life/binding and unacked baseline cannot act, timeout0.25s disables Sprint. See [source and QA](../testing/arena-islands-sprint-baseline.md). The expressive-combat extension retains distinct slipper,
broom and fish-gun identity and scheduled equipped-melee contact. The approved
slipper/broom tuning supersedes historical equipped-club timing/range below;
unarmed M3 defaults and existing ownership/life/binding/ACK gates are retained.

### FR-204 production projectile contract — 06-Dec-2026

The fish gun uses `NetworkShotIntentAdapter.CmdSubmitShot` →
`NetworkCombat.PerformRanged/PublishExecution` → round-owned `ServerCombatFlights`,
not the historical `PerformShot` raycast seam below. The server derives the muzzle
from its actor pose, chest offset and facing; accepted aim distance only determines
direction. The chest-to-muzzle sweep rejects intervening cover or muzzle overlap.
Range is **30 m of projectile-centre travel from that muzzle**, speed 24 m/s,
sweep radius 0.04 m. First swept contact at 30 m is included; target-centre distance
and aim distance are not the range comparator. The final physics step is clamped
to the remaining distance and swept before miss confirmation/removal. Bullet expiry
uses simulated distance, so wall-clock age cannot discard that final sweep. Round,
session, life and binding invalidation still prevent unauthorized damage; throws
keep their existing wall-clock expiry.

Acceptance spends one round and the shared cooldown; HP/score and correlated
impact confirmation wait for contact (or terminal miss/cover). One flight can
confirm and damage only once. See the [FR/AC/TC-204 matrix and fresh receipts](../testing/tv2-006-results.md).
Legacy raycast criteria/tests below remain historical traceability, not an
alternative production ranged pipeline. Reconnect is now protocol **7**; the expressive-combat bump to6 is historical.

### Integrated FR-203 contract — 28-Nov-2026

Integration base `89f2674` includes movement revocation #13 and the live contract
reconciliation #30. TV2-005 retains `NextShotAtSeconds` as the sole bound gun/melee
eligibility deadline, published exactly through `NetworkHealth.PublishRuntime`
to the existing combat SyncVar. Accepted hit, miss and covered shots consume the
configured cooldown once; rejected shots leave gameplay cooldown, HP and score
unchanged. See [TV2-005 verification](../testing/tv2-005-results.md) for the
Configure-path H100/D25/C.5/R30 profile and retained production M3 defaults.
Movement, death/respawn and control revocation from #13 remain integrated.

The dated reconciliation below records its source SHAs and historical PR states;
#13 and #30 are now merged. The linked audit and oracle record their respective baselines.
Team review, #26/#27 acceptance and #29 rollout decisions
remain separate from this conflict resolution.

## Historical reconciliation — 25-Nov-2026

Runtime reference main `74a6c56f8e9baeddfa2ef11273b2bf5f21cf9837`.
The [current CT/FR/source audit](../testing/tv2-current-contract-audit.md)
supersedes the dated22-Nov matrix below, especially its absent-provider claims.
Adapters #31 and raycast/feedback/HUD #37 are merged and production-wired;
#38 supplies the four-process KCP harness and hardened XML policy. Current
[TV2 oracle and #26/#27 matrix](../testing/tv2-four-player-oracle.md) is delivered
for TV1/TV3 review. #29 still scopes acceptance to melee; H100/D25/C.5/R30 rollout
is unapproved. Existing M3 H10/D1/C1/R1.8 and pickup behavior remain unchanged.
Movement #13 and single-deadline #39 are independent draft candidates; this
PR is documentation-only. Retained reconnect/new FR-204 work stays later scope.
## Historical reconciliation — 22-Nov-2026

This section supersedes baseline/status/interface claims in the **19-Nov historical
packet below**. The original examples remain design history, not a description of
today's wire. Runtime/source candidate: main
`995e6a47931637fdcb1cd9a90a47a5c377f8f46a`; this follow-up changes documentation
only. PRs #9, #14, #21, #22 and #23 are merged; `24bdf3e` is an ancestor of this
candidate. Scope authority: [#29](https://github.com/tasdus-117/SE2026-T17/issues/29),
documentation owner [#20](https://github.com/tasdus-117/SE2026-T17/issues/20).
Supported acceptance is hosted **melee**, not a new ranged/reconnect implementation.
Original TV2-004 acceptance stays open pending affected evidence and human review.

### Live contract / requirement matrix

Paths below start at `Assets/_Project/`. Test names identify executable evidence;
dated suite totals are in [the verification record](../testing/tv2-004-results.md).

| Contract / FR | Actual entry, owner and delivery/order | Identity/life and authoritative mutation | Client presentation / evidence / status |
| --- | --- | --- | --- |
| CT-201 / FR-201, FR-202 | TV3 `Scripts/Client/Presentation/PlayerController.cs` → TV1 `Scripts/Networking/NetworkMovement.cs:SubmitInput/CmdSubmitMovement`; unreliable owner Command, up to 60 Hz; TV2 `Scripts/Server/Simulation/ServerPlayerMovement.cs:ReceiveInput/FixedUpdate` | Mirror ready/spawn/connection ownership first; `MovementInput` is uint Sequence, float MoveX/MoveZ, uint JumpSequence, **long LifeId**. Bound life equality, CanAct, finite/clamp and uint serial order; receipt time is server local time, never client timestamp. Latest intent only; fixed server delta, configured speed capped at 5; inclusive age <= configured timeout. Airborne jump edges consumed, no deferred landing jump | ArenaNetworkTransform/NetworkTransformReliable ServerToClient reliable snapshots include owner; no client simulation. `NetworkMovementTests`, `NetworkMatchLifecycleTests.CountdownFreezesPhysics_AndLiveMovementReplicates`, `FiveMovingDeaths_RespawnGroundedInsideFloor_WithMatchingClientPoses`. **Live**; missing temporary revocation clearing tracked by existing PR #13, not claimed fixed by this docs PR |
| CT-202 / FR-201, FR-204 | TV3 `Scripts/Client/Input/NetworkCombatInput.cs:Update` consumes press-edge LMB, emits fixed +Z; TV1 `Scripts/Networking/NetworkPlayer.cs:CmdPerformAttack(Vector3,long)` reliable owner Command; pickup reliable before attack within that collector | Mirror derives owner from connection; client supplies direction and life equality guard only. TV2 `Scripts/Networking/NetworkCombat.cs:PerformAttack` checks CanAct, `CombatAim.IsLegacyMeleeDirection`, local cooldown, then `NetworkHealth.TryBeginRuntimeAttack` → bound Domain cooldown **in that order**. Invalid aim consumes neither server cooldown. Valid miss consumes cooldown. No client origin/HP/damage/score | `NetworkedCombatAndHUDTests.RejectedAim_DoesNotConsumeCooldownOrChangePresentation_ValidCommandStillWorks`; `NetworkMatchLifecycleTests.RuntimeRejectedAim_DoesNotConsumeAttackCooldown`, `OldLifeCommandCannotAttackAfterRespawn`; forged ownership test. **Live melee**, no ShotRequest wire DTO/shot sequence/rejection message |
| CT-203 / FR-204, FR-208 | TV2 NetworkCombat sphere/cone/reach/Environment linecast → `NetworkHealth.TakeDamageFrom` → TV1 `Scripts/Server/Sessions/ServerMatchLifecycleController.cs:Damage` → `Scripts/Shared/Domain/MatchSessionRuntime.cs:TryDamage/RecordElimination`; synchronous server commit, then Publish | Bound same-session attacker/victim, current life, connected/spawned/Alive + active deadline; Domain protection and cooldown. Server config supplies HP/base damage; loot adds one. Dedup collider hits per attack and death credit per LifeId. Server owns HP, actual damage, kills/deaths/rank/winner. Self credit excluded | Health/damage/result SyncVars; NetworkMatchController replicates scoreboard and kill-feed SyncLists. PublishElimination appends to the retained five-entry feed baseline; KillFeedHudView.Update reads Feed (no elimination RPC). `NetworkedCombatAndHUDTests`, `MeleeReliabilityAndDisplayTests`, `NetworkScoreboardAndRematchTests`, `MatchScoringAndRankingTests`. **Live** authoritative melee results; no correlated ranged hit/reject envelope |
| CT-204 / FR-208 | TV1 `Scripts/Networking/NetworkHealth.cs:PublishRuntime`, `NetworkMatchController.cs:Publish/PublishElimination`; TV3 `Scripts/Client/UI/NetworkHealthHUD.cs`, `NetworkHealthBarView.cs`, `MatchLifecycleHudView.cs`, `ScoreboardHudView.cs`, `MatchResultHudView.cs` | Server publishes committed state; HUD uses server clock sample/deadline projection (`NetworkTime.time`) for display only. Health/result/life/phase hooks and scoreboard changes drive views; replicas cannot mutate authoritative HP/score | Real NetworkHUD prefab contains melee HP, clock, score/feed/result consumers. `NetworkMatchLifecycleTests.LifecycleHudShowsClockPhaseAndRespawnCountdown`, `NetworkScoreboardAndRematchTests`; proxy health mutation/HUD tests. **Live**. `PlayerPresentationSnapshot/IPlayerPresentationSource/PlayerPresentationBinding` are separate modules without production provider |
| CT-205 / FR-202, FR-204, FR-208 | TV1 ServerLobbyController → ServerMatchLifecycleController.BeginSession/Spawned/Update/Publish/Disconnected/Close; lifecycle binding and callbacks precede related Publish. TV3 PlayerInputHandler lifecycle hooks clear input | Exact connection instance + server SessionId/ParticipantId/slot, current LifeId. MatchSessionRuntime owns OnlineMatch and OnlineCharacterState. Waiting/Countdown/Ended freeze bound physics; Dead/Pending/disconnected reject actions. Death callback publishes synchronously, calls ClearRuntimeInput, disables collision; respawn clears before teleport and new-life publication. Watermarks persist per avatar, reset OnStartServer. Protection blocks fire/damage, permits movement | PlayerInputHandler.OnLifecycleChanged, menu/focus/pause/disable/despawn invalidate collection; input tests and lifecycle/rematch tests. **Live** death/respawn/room rematch; retained-session reconnect/proof/baseline barrier **outside current scope**. PR #13 handles remaining motor revocation behavior; #26/#27 validate integrated restore/UI |

### Clock, config, wiring and order audit

`ServerMatchLifecycleController.ServerNow` clamps `NetworkTime.localTime` monotonically
across callback/frame/fixed contexts. Domain observes that trusted time; no new
IServerClock, parallel participant store or client-time age filter is needed for melee.
Ingress uses current CanAct/deadline immediately; FixedUpdate rechecks. Unity/Mirror
callback scheduling is not a globally serialized tick pipeline: no total ordering
across unreliable input and reliable Commands is promised. Reliable attack/pickup
ordering is per connection/channel, not across clients. Pose snapshots currently
use **reliable** transform replication, not the proposed unreliable ranged snapshot.

Production default snapshot is constructed in BeginSession (10 HP, 1 damage, 1s
cooldown, 1.8m configured range, 180s match, 3s respawn/countdown, 1s protection).
NetworkHealth exposes server movement speed as min(5, configured speed), timeout
from ValidInputTimeoutSeconds. Melee geometry remains MeleeHitGeometry constants;
config ShotRangeMetres does not reconfigure the sphere/cone. Domain's 100/25/.5/30
constructor defaults describe the original ranged design, not the arena preset.

Inspected runtime composition: `Prefabs/Characters/Player.prefab`,
`Prefabs/Network/ArenaNetworkRoot.prefab`, `Prefabs/Network/MatchState.prefab`,
`Prefabs/UI/NetworkHUD.prefab`, and MainMenu/Bootstrap/Arena_MVP build settings.
Player has the existing NetworkCombatInput, NetworkMovement, health and motor.
No HeldFireInput or IShotIntentSink provider is installed. Input axes stay world-XZ
with fixed camera yaw0; grounded Space remains supported. GameplayInvalidated is
an actual input event; it does not implement a retained-session network protocol.

### Modules and unresolved decisions

| Boundary | Established / pending | Owner and next action |
| --- | --- | --- |
| M3 binding/config/state/clock/score/respawn | Live; older claims that Domain has no production consumers are superseded | TV1 @xzviett review the exact candidate's ownership, life checks, clock/order, revocation and counter policy |
| World axes, grounded jump, input invalidation and real HUD | Live source; visual/restore acceptance still pending | TV3 @tasdus-117 review exact revision; #26 on same final integrated SHA as #27 |
| MouseAim/HeldFireInput/IShotIntentSink | Module tests exist; no production ranged adapter | Team must approve ranged scope, authoritative muzzle/inside-collider/layers and held-fire cadence before installation; do not enable a second LMB collector |
| Revisioned presentation/rejection | Interfaces and consumer tests exist; no production IPlayerPresentationSource | TV1/TV2 produce context/revision/snapshot/rejection semantics; TV3 binds after approval; no fabricated state provider |
| Retained reconnect | Domain connection transition is not proof/token/retained transport binding | TV1 + team approve protocol/ownership/reset/baseline barrier; out of current melee acceptance |
| Four-player integration, LAN and visual QA | Not certified by in-process tests or historical branch counts | TV1 #25/#27 harness and three rounds; TV3 #26 visual/input on same SHA. LAN needs real machines |

Review request/actual responses and the exact documentation revision are recorded
in the verification record/PR. PR #21's TV1 notes contain placeholder hashes and
future-interface claims; they are historical feedback, **not exact-head sign-off**.
This packet neither implements TV2-005 nor approves revised original criteria.

## Historical packet — 19-Nov-2026
4

Revision 2026-11-19, prepared by Codex for TV1 network/ownership, TV2 gameplay
(Long / 23001901), TV3 aim/HUD. **DRAFT: independent validation implemented;
raycast/session integration and actual three-member review pending.**

### Sources, baseline and scope

The owner's current local records are outside Git at `C:/Long/3D_arena_game/docs`.
Source meanings come from `reference/TV2-001/Long_document/srs.md` v0.5,
`reference/TV2-001/docs/{TASKS,TESTING,PROTOCOL,DECISIONS}.md` and
`GAME_RULES.md`. These are source locators, not repo-relative links. CT IDs below
preserve PROTOCOL's 08-Nov meanings; CT IDs are not the similarly numbered TC IDs.
GD-01–08 gameplay was accepted through the owner on 08-Nov; separate technical
interfaces and reviewer signatures were not accepted by implication.

Execution base is fetched `origin/main` **9ee7ea715b6fc5d07156411aac543a481585cee8**.
TV2-002 PR #9 is merged (`d939568aae110668df5f0114541e4498593b6108`, ancestor).
TV2-003 [PR #13](https://github.com/tasdus-117/SE2026-T17/pull/13) remains open/draft
at `db133b0e8b99e3dc2ba065b6964ac818d12c1e80`, same base. This PR targets main,
is not stacked and does not copy PR #13. Main supplies Shared.Protocol, the normal
owner Commands, Domain state/config and HUD hooks for independent work. It does
not supply the current-state/session adapters needed for full FR-202/204/208.
TV2-003 historical movement38/PlayMode330/EditMode142 are not results for this PR.

Implementation adds `SmallArena.Protocol.CombatAim`, an engine-independent
horizontal aim normalization contract and a compatibility validator used by the
existing `NetworkCombat.PerformAttack` entry. It preserves the melee wire and
all existing geometry/cooldown/health behavior. A logical horizontal direction
is not a new serialized message or proof of authority. No raycast, scoring,
reconnect, scene, prefab or new assembly is introduced. The source task explicitly
excludes writing a Mirror adapter; missing additions below remain proposals.

### Prerequisite audit

All main symbols in this table were inspected at the execution base above (B).
Checks refer to candidate suites in the [verification report](../testing/tv2-004-results.md).

| Dependency / current symbol (B unless noted) | Established behavior and verification | Remaining owner/action |
| --- | --- | --- |
| `NetworkServer.OnCommandMessage`, `NetworkPlayer.CmdPerformAttack`, `NetworkMovement.CmdSubmitMovement` | Registered authenticated Command handler; ready connection, spawned identity, `identity.connectionToClient == conn` when authority required; forged-target tests use serialized Commands | TV1: supply stable participant/match/life binding; object ownership is only current-avatar authority |
| `MovementInput`, `MovementInputValidator`, `ServerPlayerMovement` | Four-field world-XZ intent, finite/clamp/uint serial order, fixed-step V5, server receipt clock, inclusive 0.25s freshness; movement suite | TV1/TV2: config provider and current-state consumer. PR13 observed-revocation clearing is still unmerged |
| `GameplayConfiguration`, `OnlineMatch`, `OnlineCharacterState` | Immutable config/snapshot, `CanReceiveControl`, `CanFire`, `IsCurrentLife`, retained cooldown and life transitions; EditMode suites | TV1+TV2: authoritative instance/provider and snapshot lookup in ingress/simulation; currently no production consumer outside Domain |
| `ArenaNetworkManager.OnServerAddPlayer/OnServerDisconnect`, `NetworkPlayer.ConnectionId` | Connection-owned avatar, destroy on disconnect, server disconnected/stopped events; lifecycle suite | TV1: stable identity, proof, generation, revoke-before-rebind and retained-session continuity; connId is not proof |
| `ServerLobbyController`, `LobbyRoom`, `LobbyStartOperation` | Ready/loaded room state and host start/loading rollback; lobby suites | TV1+TV2: bridge to `OnlineMatch`, automatic 2–4 ready+loaded start, match clock/order |
| `NetworkCombat.PerformAttack`, `NetworkHealth.TakeDamage` | Reliable owner melee request, server clock/cooldown/geometry, HP10 damage1, server-only health mutation; combat/HUD suites | TV2-005/006/007/009: raycast100/25, one target, cooldown0.5, score/result ledger. Legacy melee may damage several targets |
| `ThirdPersonCameraController`, `NetworkCombatInput` | Camera yaw0/pitch30; client sends fixed +Z melee aim; input/HUD suites | TV3+TV1: mouse-plane aim, server muzzle anchor, layers and inside-collider policy; jump and camera basis confirmation |
| `NetworkHealthHUD`, `NetworkHealthBarView`, `OpponentHealthPresenter` | Initial snapshot and HP hooks, result hooks lock input, disable/despawn unbind; combat/HUD suites | TV3+TV1: life/score/timers/config-revision snapshot and result/reject consumers |
| `NetworkTime.localTime`, `OnlineMatch` time parameters | Live ingress receipt/physics use server local seconds; Domain requires finite nonnegative monotonic server seconds | TV1: bridge one clock epoch, lifecycle ordering and notifications; TECH-001 dedicated build/transport/budgets confirmation |

Stale source links: archived `PROJECT_CONTEXT.md` is absent from current main and
is intentionally ignored personal context. No runtime authority is inferred from
it. Historical uppercase `docs/PROTOCOL.md` is available in the local reference
and TV2-001 worktree, not main; this document lives in main's existing protocol
structure. No required FR/CT source was missing after worktree/`rg` searches.

### Actor and ingress authority

Current trace: authenticated transport connection → Mirror registered Command
handler → readiness/spawn/ownership check → owned `NetworkPlayer` or
`NetworkMovement` → server gameplay component. The Command envelope `netId`,
component index and function hash route the call; they do not grant ownership.
Changing netId to B's avatar on connection A fails before gameplay. No actor,
HP, damage, score, hit target or hit point exists in the current attack payload.
`RequestPickup(itemNetId)` is a separate target reference with server collection
validation, not an actor claim or combat outcome.

Required future ingress contract (PROPOSED, TV1 owner): resolve the authenticated
connection to a current binding containing server session/match identity,
participant identity, current avatar/life and binding generation. Check it against
the active authoritative match and current `OnlineCharacterState` at ingress and
again before executing delayed work. A client context identifier can only be an
equality guard against this binding. Reject missing/revoked bindings, another
participant, wrong match, old generation or stale life before mutation. Match
object identity exists in Domain; there is no accepted wire match/session ID yet.

Outcome fields are never ingress authority. Current fixed Command readers accept
only their declared fields; bytes cannot turn into an HP/damage setter. There is
no arbitrary dictionary deserializer. **Strict rejection of surplus payload bytes
is not established by this task**; do not claim malformed framing tests passed.
Any proposed extensible shot decoder must reject outcome/unknown fields and
unsupported versions before dispatch, with a fresh framing test. Existing
`TakeDamage` is server-only, not a client Command; native proxy tests cover this.

### CT-201 — movement intent

| Field / owner | Type / units / domain | Default and invalid behavior |
| --- | --- | --- |
| Sequence / client input sender | uint serial counter per avatar, modulo 2^32 | Starts0 locally, first send1; current server accepts first finite packet including0. Newer iff unchecked signed difference >0; duplicate/older/exact half-range rejected |
| MoveX, MoveZ / client | float dimensionless world X/Z; any finite values | Zero means neutral; magnitude≤1 preserved; >1 normalized in double precision; NaN/±Infinity rejected without refreshing receipt time |
| JumpSequence / client | uint edge counter, same serial comparison | Starts0; heartbeat repeats edge; new airborne edges consumed, not queued for landing; grounded jump server-owned |

No timestamp, delta, speed, position, actor or rotation is accepted. All four
fields are serialized in declaration order by Mirror. This change adds no fields,
defaults, message IDs, hashes or version negotiation. Old callers remain supported.
Default struct is neutral axes/counters; it is not a lifecycle reset request.

`NetworkMovement` sends current intent at up to60Hz on `Channels.Unreliable`;
this is sender traffic control, not an ingress flood budget. Later heartbeats
replace lost movement and repeat jump edges. Server latest intent only; no
replay queue and no additional physics step per packet. `NetworkTime.localTime`
at valid receipt is seconds in the server epoch, not client time. Fresh while
age≤0.25s, then horizontal intent0; invalid/old packets never refresh. V=5m/s
and fixed delta are server-owned. Serial ordering requires less than 2^31 forward
distance; no bounded application resend window is invented.

Current reset boundary: new `OnStartServer` avatar resets server counters;
`OnStartLocalPlayer` resets client counters. These do not define reconnect/new-life
policy. Main does not clear all held input through temporary revoke/restore;
PR13 fixes *observed* revoke while preserving watermarks. A revoke occurring
entirely between observations requires an explicit synchronous lifecycle
notification. TV1 must provide it; polling `CanAct` cannot establish the guarantee.

Concrete example (logical match/life context is server-side, not extra fields):
connection A authenticated/ready owns avatar A, match M Playing, participant P,
life7 Alive+Connected+protected; last accepted Sequence40 at server10.000s.
Unreliable packet `{Sequence:41,MoveX:3,MoveZ:4,JumpSequence:0}` arrives at10.010.
Ownership and finite/order pass; accepted axes(.6,.8), at V5 velocity(3,4)m/s.
Protection permits movement. Duplicate41 is ignored; invalid42 with NaN does not
refresh. At10.260 exact boundary it is fresh, after10.260 it produces no horizontal
motion. Server transform replication drives owner/observer pose; no client pose
write. Domain eligibility for M/P/life is required integration, not currently in
the motor. Existing movement vectors/Command tests verify the legacy subset.

### CT-202 — shot request and aim

Current `CmdPerformAttack(Vector3 aimDirection)` is reliable (Mirror's default),
owner-only, no application resend/ack/backlog. `NetworkCombatInput` consumes press
edges; held mouse does not repeat. Early clicks and loading-blocked requests are
dropped. Legacy payload is exactly float x/y/z, dimensionless; all finite,
squared magnitude in[.99,1.01], z≥.99. Zero/nonfinite/nonunit/backward reject
without cooldown mutation. `CombatAim.IsLegacyMeleeDirection` preserves this
validation through the normal handler. It deliberately does not normalize bad
legacy input into an accepted attack.

Raycast logical addition (PROPOSED mapping, not installed wire): required
`aimX/aimZ` float world-XZ intent, finite/nonzero, Y implicit0, normalize using
`CombatAim.TryNormalizeHorizontal`; no default valid direction. No client origin,
hit, damage, HP, score or client time. Aim is independent of movement. Future
optional correlation/context fields require TV1-approved serialization/version
and binding rules, not a silent change to the existing Command signature/hash.

Accepted rules §4 require holding LMB to fire at the server cooldown. The current
press-edge melee collector does not implement that requirement. TV3 must provide
fresh held-fire collection for the raycast path, with no queued catch-up shots;
TV2 enforces the server cooldown and TV1 agrees its send cadence/rate budget.
Clear held fire on revoke/life change and require fresh input after reconnect.
The current press-edge behavior remains compatible until that integration.

TV3 camera contract proposal: project camera forward/right onto world XZ and
normalize; world movement = right*horizontal + forward*vertical, then cap1.
Yaw0 gives forward+Z/right+X. Mouse ray intersects a horizontal plane through the
authoritative muzzle-height presentation plane; direction is world intersection
minus muzzle projected on XZ. Parallel/no intersection/coincident point gives
no shot (do not use a zero/default direction). Server reconstructs origin from
its current authoritative pose/muzzle and validates horizontal direction; it
does not trust the client intersection or camera position. Exact muzzle anchor,
plane choice, layers, inside-collider and permitted origin tolerances remain
TV3+TV1/TV2 review items. No lag compensation or client timestamp authority.

Required gates reuse `OnlineCharacterState.CanFire(now)`: Playing before deadline,
current Alive+Connected life, unprotected and now≥NextShotAtSeconds. Successful
shot uses one server ray, nearest blocker, range30m inclusive, accepted miss
consumes0.5s. Rejection consumes nothing. Protected target blocks without damage,
dead/self/irrelevant triggers ignored. Execution belongs to TV2-005/006.

Concrete example: A authenticated owns P in server session S, M/life7, unprotected,
HP100, now12s, NextShotAt12s. Logical reliable intent aim(3,4) arrives once;
normalized(.6,.8) from shared validator, muzzle server-only. Server ray finds
opponent Q/life2 at20m, unobstructed/unprotected: accept, next-shot12.5, one
25HP effect to Q75. A miss still sets12.5; aim(0,0), stale life6 or forged actorQ
reject with unchanged HP/cooldown. Current melee wire cannot execute this
raycast example; unit validation and real legacy Command rejection are verified
independently. TV3 may show a provisional muzzle flash/crosshair, never a
confirmed hit marker or HP deduction until authoritative acceptance/result.

Delivery/replay: reliable transport retransmission is handled below Command
dispatch and is not an application retry protocol. Do not add a shot-ID database
for the current path. Two separately submitted Commands are separate attempts,
subject to server cooldown, even with identical aim. No exactly-once claim across
disconnect/reconnect. If TV1 later adds app retries, accept a bounded identity
`(server match, participant, life, binding generation, action sequence)` with
dedup lifetime/reset and ack semantics agreed before enabling retries. No such
key/lifetime/window is currently accepted or implemented. Server-internal effect
idempotence is still required independently of transport (CT-203).

### CT-203 — authoritative combat result

Existing server health/results use SyncVars, not a shot result message. No score,
shot correlation, rejection response or raycast event currently exists.
Logical result schema below is a proposal for TV1 serialization and TV3 consumers:

| Field / owner | Proposed representation / constraints / absence |
| --- | --- |
| context / server | Current session+match+participant+positive long LifeId from binding; no wire identity types accepted yet |
| disposition / server | AcceptedHit, AcceptedMiss, Rejected plus reason; no optional default acceptance |
| reason / server | Closed set: InvalidAim, NoBinding, StaleContext, NotPlaying, CannotAct, Protected, Cooldown; malformed framing handled before gameplay |
| target context / server | Optional only for resolved hit; not an actor authority claim |
| state revision / server | Proposed monotonic ulong within match, no wrap/reuse; exhaustion terminates/rebases only with agreed new context |
| health/score/deaths / server | int HP[0,MaxHealth], score/deaths≥0; from committed state, not independent client deltas |
| correlation / server echo | Optional future action key only if accepted delivery design needs it; grants no authority |

Concrete example: internal authoritative shot from A/P life7 against Q life2
at12s resolves HP25→0. Server applies one effect, death once for Q/life2 and
P score3→4; duplicate collider or delayed same effect cannot award again.
Authenticated sender is the server for the outbound result; original actor was
derived from A's connection. At Q life3, a callback for life2 is stale and must
not reduce health or award score. TV3 shows confirmed hit/death/score only from
the committed result/state revision; duplicate events cannot replay effects.
Receive order applies immediately; an actor killed before its turn cannot fire.
One target/shot and death/credit idempotence are TV2-006/007/009 ledger work,
not established by legacy melee's per-call collider HashSet or this aim helper.

### CT-204 — gameplay state and reconciliation

Reuse `OnlineCharacterState` for the server state, not as a wire DTO. It contains
participant string(nonempty opaque identity), positive increasing long LifeId,
enum LifeState(Alive/Dead/RespawnPending), enum ConnectionState, Health/Score/Deaths
int, NextShotAtSeconds/ProtectionUntilSeconds finite nonnegative double, and
nullable RespawnAtSeconds(required for Dead/Pending, absent for Alive).
Its `Match` owns immutable config and Waiting/Playing/Finished/Aborted, optional
start/deadline seconds. Config revision is `rules-v0.1`; ranges/units/defaults
remain those validated by `GameplayConfiguration` (100HP,25HP,.5s,30m,V5,.25s,
180s,3s,5m,.5s,1s,15s). Preserve zero configured speed/safe distance where its
constructor permits them; current motor does not yet consume those values.

Proposed state payload adds the binding context, match revision and terminal
result(Win/Draw/Aborted, optional winners only for Win). Timers are absolute
double **server seconds**, not local client deadlines. TV1 must establish clock
offset/epoch before UI countdown integration. Initial/reconnect baseline contains
full state+config revision; only apply newer revisions in the same context.
New life replaces life-bound effects; same-life stale state never rolls HP back.
Match/binding context change clears pending visuals before accepting a baseline.
TV1 must select ordered reliable snapshot/delta semantics and version rejection;
no accepted wire defaults for absent required context exist yet.

Presentation policy proposal: an immediate crosshair/muzzle animation is cosmetic
and expires without implying acceptance. AcceptedHit confirms hit feedback once;
AcceptedMiss clears pending hit feedback; Rejected cancels pending feedback and
shows a simple unavailable indication where useful. Authoritative snapshots
always replace displayed HP/score/timers even if an event was missed. Without a
result/correlation path, let cosmetic feedback expire and infer no hit; never
write predicted HP/score into gameplay state. Current HUD does not speculate.

Concrete example: server authenticated outbound baseline S/M/P life7 revision21
has HP75, score4, deaths1, next-shot12.5, protection0, match deadline180.
TV3 replaces its provisional display with75HP/4 and derives countdown from
server-clock estimate. Later revision20 cannot restore HP100. After life8 baseline,
life7 effects cannot change it. This snapshot path is pending. Current compatible
subset is `NetworkHealth.OnStartClient` plus HP/result SyncVar hooks consumed by
`NetworkHealthHUD`/overhead views. Those show authoritative HP10 melee values,
bind on enable, refresh initial state, unbind on despawn; no life/revision filtering
is claimed. Rejected legacy aim yields no HP hook/result and leaves HUD unchanged;
the new real Command test checks rejection followed by a valid replicated hit.

### CT-205 — lifecycle bridge

Required order: commit deadline/terminal and binding revocation first; before
deadline process movement/environment, then shots in server receive order with
immediate application, then respawn/protection transitions, then replication.
TV1 must define a stable secondary ingress order for simultaneous callbacks.
No runtime scheduler connecting these tasks currently establishes this order.

Proposed bridge notifications must be synchronous on the server simulation
thread and include old/new binding/life plus transition reason and server time.
Revoke must clear held axes, freshness, pending jump/fire and provisional
presentation; deliver it even if restore occurs before the next ingress/fixed
step. Retain replay watermarks through temporary revocation (PR13 behavior).
For new match/life/rebind, reject all old-context messages before resetting any
per-context counters. TV1 must define counter continuity/reset, reliable baseline
barrier and old-connection rejection before implementation. No observer polling
or reconnection of connId alone can meet this obligation.

Concrete example: A authenticated P/S/M/life7 disconnects at50s with HP75,
score4, NextShotAt50.4; server revokes A immediately, clears all pending intent,
retains life/HP/score/cooldown, avatar remains damageable. Authenticated new B
presents valid session-bound proof at64.99 (<65): revoke old binding before
bind B, provide current snapshot before accepting fresh input. Old A or life6
messages reject. At65 exact expiry, invalid proof or voluntary leave: no restore.
If P died while offline and respawn delay elapsed, remain Pending until connected
and safe spawn available; respawn creates life8, full HP,1s protection, retains
cooldown/score/deaths and clears held fire. Fewer than2 eligible participants
after leave/expiry abort; unexpired grace remains eligible at deadline; terminal
result freezes. Outbound lifecycle/state is server-authenticated and TV3 displays
reconnecting/pending/terminal without resetting timers. Required delivery is a
reliable current-baseline barrier, not implemented in present destroy-on-disconnect
manager. Domain transitions are independently testable; retained-session execution
is TV1 session + TV2-008/009/012, not a completed scenario here.

### Traceability and review packet

| Source requirement / task criterion | Contract / symbols | Examples / verification / gap |
| --- | --- | --- |
| FR/AC-201 dedicated server, capacity, auto-start, roster | Actor authority, CT-205; Mirror/manager/lobby | CT-201/205; in-process ownership/lobby tests; dedicated topology/auto-start Domain bridge pending TV1 |
| FR/AC-202 finite/clamp/speed/timeout/state | CT-201; MovementInput/validator/motor, Domain CanReceiveControl | CT-201; movement suite; configured state/lifecycle seam and PR13 pending TV1/TV2 |
| FR/AC-204 server muzzle/horizontal aim/raycast/outcomes | CT-202/203; CombatAim, legacy PerformAttack | CT-202/203; aim + real Command/HUD checks; raycast execution TV2-006 and muzzle TV3 pending |
| FR/AC-208 proof/grace/current state/no reset/revoke | CT-204/205; OnlineCharacterState/manager | CT-204/205; Domain/lifecycle tests cover only existing seams; session transport pending TV1 |
| Actor derived from connection | Actor section and Mirror owner check | ForgedCommandForOtherOwner and multi-client forged movement tests; stable binding pending TV1 |
| No client damage/HP/score | Actor, CT-202/203/204; fixed wire + server TakeDamage | NativeClientProxy_CannotApplyHealthChanges; framing extensions pending TV1 |
| Retry/dedup matches actual delivery | CT-201 and CT-202 delivery section | Existing unreliable serial/jump tests; reliable Command rejection/HUD test; no app resend or new wire |
| Fields/types/units/reasons + adapter checklist | CT-201–205 tables, prerequisites and this matrix | Five concrete examples documented; new shared validator integrated only where established |
| Walkthrough input→server→HUD and reconnect | All five examples | In-process current wire walkthrough exercised; logical raycast/reconnect walkthrough is review material, not executed acceptance |
| Actual TV1/TV2/TV3 review | Review register below | Pending all three; keeps task/PR draft |

| Reviewer / role | Requested review scope / next action | Date / revision / outcome |
| --- | --- | --- |
| TV1 network/ownership (named reviewer not supplied) | Binding/current-state/config provider, clock/order, generation/reset, notifications and baseline delivery; approve concrete serialization before new adapter | No actual review received |
| TV2 Long /23001901 | CT gates/ledger/task scope, timeout boundary, one-effect/life and Domain integration | No actual review of this revision received; task authorization is not review |
| TV3 aim/HUD (named reviewer not supplied) | Camera/world vectors, zero aim, muzzle/layers/inside collider, snapshot/reject/reconcile consumers | No actual review received |
| Codex automated implementation inspection | Compatibility gate, five examples, source/FR/CT mapping and tests | 19-Nov-2026; candidate identified in verification report; not human sign-off |

Adapter checklist for the next integration revision: obtain those three reviews;
accept binding/provider/clock and revocation symbols; establish wire version and
reader/framing limits; implement raycast/cooldown/ledger in assigned tasks; add
state/reject/lifecycle consumers; exercise stale context and revoke-between-polls
through real ingress; run dedicated server+two independent clients and reconnect
with old-connection traffic. Mark DONE only after required checks and actual
three-member reviews have evidence with reviewer/date/revision/outcome.
