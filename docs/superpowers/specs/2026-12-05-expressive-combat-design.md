# Expressive cartoon combat — proposed design

Status: approved by the user ("ok continues"); numeric tuning approved for implementation.

## Intent and scope

Make Small Arena's bean combat readable and funny through a slipper slap, a broom
sweep, a fish gun, real hit displacement, pain/death expressions, and an angel
respawn entrance. All gameplay decisions remain authoritative. This document
proposes numeric tuning; the request authorizes the features and relative weapon
differences, not these particular numbers.

Inspection baseline: `main`, `90ddce21ea6aeac1264d102607520414a100e79f`;
GitHub main verified with `git ls-remote`. Unity version is 6000.6.8f1.
Existing local modification: `Assets/_Project/Art/Textures/MenuCharacters.renderTexture`.
Preserve it and all Pocket Arena UI work. Do not push, merge, purchase, add a
dependency, or change CI policy. Keep seven assemblies and existing dependency
directions. Shared Domain/Protocol remain pure C#.

## Approaches

Recommended builder choice: extend the current domain loadout, action/impact
events, CharacterController movement and procedural BeanVisual animation. Share
small deterministic timing/impulse calculations, not a new animation framework.
Use the existing prop-generation path for consistent weapon shapes in all roles.

Animator clips/controllers would require new transition/assets coordination while
still needing the same authoritative scheduling and protocol work. Physics-driven
ragdolls would conflict with current movement authority and bounded displacement.
Neither is needed for this request.

## Existing paths and integration map

- `CombatBallistics.cs`: two WeaponMode categories, immutable CombatLoadout,
  profiles, finite 12-use club and 12-round gun, CombatWeaponDrop transfer.
- `OnlineCharacterState.cs` and `MatchSessionRuntime.cs`: server attack resource
  consumption/deadlines, damage acceptance, protection, lives, respawn and score.
  SpawnProtectionSeconds already defaults to 1. Protection is half-open:
  protected before the deadline, eligible at the deadline. CanFire also rejects
  attacks during protection; preserve this existing rule.
- `NetworkShotIntentAdapter`, `NetworkCombat`, `NetworkBallistics`,
  `NetworkWeaponThrow`: ownership/freshness/binding gates, accepted action RPC,
  damage resolution, impact RPC and owner hit confirmation. Melee is currently
  immediate. `ServerCombatFlights` and `ServerBallisticsResolver` own projectile
  and thrown-weapon travel/contact. Preserve their obstruction and life checks.
- `NetworkHealth` publishes HP, life/loadout and gates damage via the match
  runtime. `ServerMatchLifecycleController` reserves respawn geometry, teleports
  the root safely and publishes the new life. `ServerPlayerMovement` performs
  server CharacterController.Move; clients only observe replicated transforms.
- Offline `CombatController`, `Health`, `OfflineCombatFlights`, `WeaponPickup`
  mirror combat/resources without transport. `PlayerController` owns local
  CharacterController motion. Bot.prefab currently has a stationary capsule.
  `GameManager` ends offline play on death; Replay recreates the scene. Preserve
  that flow, rather than adding automatic offline lives or respawn rules.
- `ServerLootRespawnController`, `OfflineLootRespawnController`, `ArenaLootSpawner`
  and NetworkLootItem/Flight own spawn, collection, resource/deadline transfer.
- `BeanVisual`, `CombatModels`, `NetworkLootPresentation`, and
  `CombatFeedbackPresenter` own read-only models/poses and HUD. BeanVisual already
  has a host fixed-step velocity sampling fix which must be retained.
- `BeanVisualBuilder`, `Build-SingleWeaponOrbit.cs`, saved Bean/Player/Bot/loot
  prefabs, Arena_MVP, and existing test fixtures must remain consistent. Builders
  currently skip existing visual assets, so migration must update existing assets
  deliberately while retaining GUIDs/references and avoiding unrelated UI rebuilds.

## Proposed tuning

Distances are Unity metres; phases below are seconds from accepted attack.
Each melee resolves damage once at the wind-up boundary. The contact phase is
visual follow-through, not repeated damage checks.

| Setting | Slipper | Broom | Fish gun |
|---|---:|---:|---:|
| Range | 1.35 m | 2.40 m | 30 m, unchanged |
| Cooldown, measured from acceptance | 0.45 s | 0.95 s | 1.00 s, unchanged |
| Wind-up | 0.08 s | 0.20 s | 0; projectile launches immediately |
| Contact / snap | 0.06 s | 0.12 s | 0.05 s |
| Follow-through | 0.12 s | 0.20 s | 0.07 s |
| Recovery | 0.19 s | 0.43 s | 0.14 s |
| Damage | 2, existing equipped-melee damage | 2 | 1, unchanged |
| Finite resource | 12 durability | 12 durability | 12 rounds, unchanged |

Unarmed damage/range/cooldown remain 1 / 1.8 m / 1 s, with immediate contact and
the existing 0.4 s punch presentation; only equipped melee gains delayed contact.
Throw damage, launch speed,
gravity and existing throw cooldown remain unchanged (1 damage, 10 m/s horizontal,
3 m/s vertical, gravity 18 m/s², 1 s cooldown); resources/deadline survive transfer.

| Reaction | Proposed value |
|---|---|
| Successful nonlethal hit impulse | Horizontal 4 m/s, linear decay over 0.18 s; at most 0.36 m per isolated hit before collision |
| Overlapping hurt impulses | Latest accepted hit replaces the prior hurt impulse; cap 4 m/s; never sum forces |
| Accepted fish shot root recoil | Backward 0.75 m/s, linear decay over 0.10 s; at most 0.0375 m per isolated shot |
| Recoil combined with hurt | Separate short recoil channel, sum capped at 4 m/s; hurt clears existing recoil; no input stun |
| Cosmetic fish recoil | 0.10 m weapon setback and 5-degree body lean, recovering within 0.26 s |
| Hurt expression/flinch | Squeezed eyes for 0.16 s; body flinch recovers by 0.22 s |
| Death pose | 0.24 s comic lean; persistent X eyes/tongue until new life or teardown |
| Angel descent | Visual child starts 0.80 m above root; ease down over 0.45 s |
| Angel landing | 10% squash and recovery over the next 0.18 s |
| Protection | Existing authoritative 1.00 s default, no extension on reconnect |
| Protection pulse | Two gentle brightness/halo pulses per second, no full disappearance |

## Weapon state and compatibility

Keep existing WeaponMode values/categories. Add explicit WeaponKind
(Unarmed, Slipper, FishGun, Broom) to loadout, profiles, presentation, action/impact
state and participant baseline. Preserve existing CombatPickupKind numeric values:
DamageBuff=0 maps intentionally to Slipper; RangedWeapon=1 to FishGun; Ammo=2
stays unsupported; append Broom=3. Do not add a reserve weapon, switching or reload.
The existing drop/loot kind carries exact identity; validate resources against
that kind on recovery. Existing serialized club references become slipper models
through an explicit asset migration, retaining GUIDs.

Add broom to the existing obtainable melee pool, including melee-only mode.
Offer all three kinds in the initial ranged-enabled pool, respecting the existing
four-world-item cap, placement clearance and renewal delay. In melee-only rounds,
start with slipper and alternate broom/slipper on successive lease renewals.
An uninterrupted held lease postpones the other kind; it does not force a renewal.
Retain the existing melee-only single weapon lease rather than silently creating
extra simultaneous weapons there. These scheduling choices are builder proposals.

Increment ReconnectProtocol.Version from 5 to 6 for the added wire state. Update
the documented combat/reconnect contract and require matching rebuilt client and
server binaries. Mirror spawn state and reconnect baselines carry the same weapon
identity, protection deadline, and any still-pending melee action.

## Authoritative timing and displacement

On equipped-melee acceptance, capture kind, profile, damage, aim, session, life, binding,
sequence and server start/contact deadlines before consuming durability. Keep at
most one pending melee per actor. Reserve its cooldown immediately and broadcast
the accepted event once. At contact time, use current authoritative root position
and captured aim/range with the existing collision/cover path; validate current
session, life, binding, phase and attacker eligibility again. Targets are selected
at contact time, with current target life/protection checked by the damage gate.
A broken last-use weapon remains visible through its captured swing, then hides;
its captured profile still determines the hit. Cancel pending contact on invalid
life/binding, death, teardown or phase end. No animation awards damage.

Publish a separate impact for delayed melee using the same accepted sequence.
Owner hit confirmation is sent at resolution, not as a premature acceptance miss.
Late observers/reconnect receive only an unexpired pending action with its original
timestamps. Clear pending state after contact; do not replay resolved attacks.

Apply knockback only after damage returns accepted and HP decreases. Use melee
attacker-to-victim direction; projectile/throw use the actual incoming segment
velocity at impact, not shooter-to-impact origin. Project onto the ground plane;
normalize safely, fall back to captured authoritative heading for coincident
positions, and reject nonfinite values. Lethal hits enter death and clear motion
impulses rather than moving a dead body during the respawn countdown.

Use a small pure-C# impulse calculation shared by the two existing movement paths.
Expose trusted force notification across assembly boundaries through a narrow
existing-style Protocol interface; never introduce Client -> Server references.
ServerPlayerMovement and offline PlayerController add the bounded impulse to their
normal collision-aware motion. Give the stationary offline bot a minimal
collision-aware displacement adapter using the same calculation and a
CharacterController compatible with its existing capsule dimensions. It has no
new AI or input. Do not translate colliders directly, disable them for impulses,
or clamp away the current arena fall-death behavior. Existing walls/floor/bounds
remain in the collision path. Clear force state on life/phase/binding reset,
disable and teardown. Cosmetic transforms never influence force, muzzle or aim.

Recoil is applied once only after a shot has passed all acceptance gates and
launched. Use the negative authoritative shot direction. Empty, cooldown-rejected,
stale or invalid shots have neither gameplay recoil nor firing animation.

## Presentation and lifecycle

Reuse CombatModels for a thick slipper sole with visible V straps; a long broom
handle with a broad bristle fan; and a fish body, eye, mouth ring, fins and tail.
Use the same shapes for held/world/thrown models. Named child pivots allow one
deterministic damped slipper flop, broom flex and fish squash/tail wiggle per event.
Align the fish mouth with the root-derived authoritative muzzle in its held rest
pose. Recoil animates a child away from that reference and never moves the server
muzzle. Throw poses and world spin differ by kind, retaining current flight rules.

Priority: death > respawn entrance > hurt > attack/recoil > locomotion > idle.
Expressions compose with movement without writing the authoritative root. Death
always hides normal pupils/eyes, shows two visible X marks and a tongue, and
cannot be overwritten by a later hurt or blink callback. Living match winners
retain their current terminal behavior. Restore all authored transforms and
expression visibility when a new life starts or visuals are re-enabled.

Replicate protection deadline on NetworkHealth and retain it in baseline state.
Drive descent, landing, halo and pulse from synchronized time, not a local
coroutine. Reconnect halfway through shows only the remaining portion. Offline
uses its local authoritative start clock: angel entrance on initial play/Replay,
one-second protection through Health, but no new automatic death/respawn loop.
Do not change the existing online attack restriction during protection or add a
movement/input lock. Damage rejection means no HP/score/hit-confirm success,
hurt expression or knockback for melee, projectile or throw. Colliders stay active.

BeanVisual listens once to accepted actions and health/lifecycle changes, using
HP decrease for hurt and current HP/life for death priority. Initialize HP without
fabricating a hurt on join. Deduplicate action identity (session/life/binding/
sequence), use authoritative event age, and do not animate from both the server
callback and host RPC. Preserve fixed-step host gait sampling. Reset offsets,
pending effects and subscriptions symmetrically; no per-frame scene searches,
allocations or random jitter. Server builds must not instantiate render props.

## Delivery slices and verification

1. Identity/profiles/resource and transfer/reconnect contracts, tests first.
2. Delayed melee resolution, accepted-hit impulses, shot recoil and protection.
3. Shared weapon geometry, held/attack/throw motion and muzzle alignment.
4. Hurt, death, angel entrance, deadline-driven protection presentation.
5. Saved assets/builders/HUD wording, integration regression and rendered evidence.

Test range/cooldown/contact and expiry boundaries, final durability use, resource/
deadline recovery, miss/cover/protected/rejected outcomes, directional and bounded
impulses with collision, fall rules, recoil acceptance, life/binding cancellation,
reconnect protection/pending actions, host deduplication, death priority and reset,
Replay/rematch/teardown and server compile compatibility. Update fixtures that
previously assumed immediate equipped-melee damage without weakening assertions.

Use repository Verify-Scaffold/Input/ArenaLayout/ArenaConfiguration scripts,
Compile-UnityAssemblies, Run-DomainTests, native EditMode/PlayMode and existing XML
quality checks with current floors. Build Windows x64 Mono and compile the
UNITY_SERVER path. Unity is installed at the expected location; runtime/test
availability is not yet proven. No Unity Editor process was observed at inspection.
If one appears, do not force-close it or overwrite an unsaved scene.

Rendered validation must use actual offline and separate host/client Windows
processes on KCP loopback, with both perspectives captured. Exercise all weapon
types, throw/recovery, successful hurt, misses, lethal death, angel respawn,
protection expiry, recoil, ordinary and high render rates. Capture short clips
with timestamps and source diff/commit plus managed-DLL/build hashes. Use a
temporary opt-in QA harness if necessary; never present scripted QA as human
playtesting. Keep results/builds out of tracked sources. Store requested final
clips and their manifest under docs/testing/evidence if feasible.

No test, build, rendered clip, multi-machine LAN, Linux runtime or reconnect
execution has passed merely because it appears in this plan. Record actual
commands/results and exact remaining gaps during implementation.

## Design review

A fresh builder check raised two planning ambiguities: unarmed contact timing and
what melee-only weapon availability means with one lease. Both are resolved above
as builder proposals: preserve immediate unarmed contact and alternate kinds only
on normal lease renewals. No additional product scope or user decision is needed
beyond approval or correction of this proposed design and tuning.
