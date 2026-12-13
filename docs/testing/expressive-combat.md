# Expressive combat validation

> Current arena/movement override (12-Dec-2026): [PR #88 baseline](arena-islands-sprint-baseline.md) adds five-island terrain, Shift Sprint, throw10/15 m/s with common upward3.5 m/s and gameplay protocol7. Weapon tuning remains as below. Evidence/counts/capture hashes in this report are historical; they do not certify post-#88/#90 integration.

Implementation baseline: `90ddce21ea6aeac1264d102607520414a100e79f`, branch
`codex/expressive-combat`. Evidence was captured from the uncommitted implementation
before its PR commit; the manifests retain that capture-time identity. The approved design
is [the combat design](../superpowers/specs/2026-12-05-expressive-combat-design.md).

## Behavior and tuning

| Weapon | Damage | Reach | Cooldown | Wind-up / contact / follow-through / recovery | Resource |
|---|---:|---:|---:|---|---|
| Unarmed | 1 | 1.8 m | 1 s | Immediate contact; 0.4 s pose | Existing unarmed rules |
| Slipper | 2 | 1.35 m | 0.45 s | 0.08 / 0.06 / 0.12 / 0.19 s | 12 uses |
| Broom | 2 | 2.4 m | 0.95 s | 0.20 / 0.12 / 0.20 / 0.43 s | 12 uses |
| Fish gun | 1 | 30 m | 1 s | Immediate projectile; 0.05 / 0.07 / 0.14 s firing pose | 12 rounds |

The user approved these proposed values at the design checkpoint. Melee damage
resolves once at the wind-up boundary, with the accepted direction and captured
weapon profile, including the last durability-consuming attack. The prop reaches
its contact heading at that boundary. Cosmetic poses never award damage.

Successful nonlethal damage adds horizontal displacement at 4 m/s, decaying
linearly over 0.18 s (at most 0.36 m in isolation). The latest hurt impulse replaces
the previous hurt and clears recoil. An accepted fish shot adds backward recoil
at 0.75 m/s for 0.10 s (at most 0.0375 m); concurrent channels are capped at 4 m/s.
Integration consumes elapsed intervals once, including irregular render timing.
The existing CharacterController collision path applies the displacement; walls,
floor, bounds and fall-death behavior remain active. Unity's
[CharacterController.Move contract](https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/charactercontroller/move)
requires an explicit motion delta and gravity, which both movement adapters provide.

Slipper straps/sole, broom handle/bristles and fish mouth/fins/tail use the same
procedural shapes in held, world and thrown states. The fish's resting mouth
matches the authoritative muzzle (0.42 m lateral, 0.25 m vertical, 0.65 m forward).
Its cosmetic setback is 0.10 m with a 5-degree body lean and tail recovery.

Presentation priority is death, respawn, hurt, attack/recoil, locomotion, idle.
Pain squeezes both eyes for 0.16 s and flinches for 0.22 s. Death uses a 0.24 s lean
with persistent X eyes and tongue. Respawn animates only the visual child from
0.8 m above the safe root, descends over 0.45 s and lands/recovers over 0.18 s.
The halo and wing accents pulse gently twice per second during the authoritative
one-second protection window. Protection rejects melee, projectiles and throws
through the existing damage gate; neither animation completion nor reconnect
extends its deadline. Offline keeps the existing terminal round and Replay flow.
Offline protection adds no outgoing attack/throw lock. The existing online
protection-related attack gate is preserved; neither path gains a movement stun.

The single-equipped-weapon rule, finite resources, empty equipped gun, throw
cooldown and resource/deadline transfer are retained. Ranged-enabled loot offers
all three kinds under the existing cap. The melee-only lease alternates slipper
and broom on ordinary renewal. No inventory, switching, reload or package was added.

## Contracts and saved assets

Reconnect protocol is **6**, previously 5. Rebuild matching client/server binaries.
`WeaponMode` values and existing pickup IDs remain unchanged; `Broom=3` is appended.
Explicit weapon kind, persistent protection deadline and still-pending accepted
melee state travel through replication/baselines. Ownership, binding generation,
life, sequence, phase and baseline ACK gates remain in place. Pending attacks are
cancelled on invalidation; expired events do not replay on join.

Main code: `CombatBallistics`, `OnlineCharacterState`, `MatchSessionRuntime`,
`NetworkCombat`, `NetworkBallistics`, `NetworkWeaponThrow`, `NetworkHealth`,
reconnect adapters, offline `CombatController`/`Health`, player/server movement,
`OfflineHitMovement`, `BeanVisual.Combat`, `CombatModels` and loot/HUD adapters.
The slipper retains `GoofyStick.prefab`'s GUID; fish retains `FishWaterToy.prefab`'s
GUID. `Broom.prefab` is new. Bot uses one CharacterController, the small stationary
hit motor, and its existing fall/death path. `ExpressiveCombatBuilder` regenerates
these assets and is called by existing visual/orbit builders.

Seven project assemblies remain. Domain and Protocol remain pure C#. Rendering
helpers are excluded from the dedicated-server presentation path. CI policy and
test floors are unchanged. The user's pre-existing `MenuCharacters.renderTexture`
is preserved, SHA256 `27A52B9AA99BA6DFA6501E10B83B5261A075C2CE8C9AC6603D60526D8A586680`.
That pre-existing local render-texture change is excluded from the PR; the recorded
Windows builds used it. No combat source is excluded from the PR.

## Verification receipts

| Check | Actual result |
|---|---|
| Native PlayMode, full suite | 585 total: 583 passed (581 project, 2 vendor), 0 failed, 2 existing vendor skips |
| Native EditMode, full suite | 401/401 passed; no skips |
| Pure domain runner | 377/377 passed |
| Existing XML quality validators | Passed original floors: PlayMode 408 total / 406 project; EditMode 261 / 261 |
| Strict Roslyn compilation | All seven project assemblies passed; project warnings are errors |
| UNITY_SERVER compilation | Five production assemblies passed; compile only |
| Saved layout, after temporary-source cleanup | 7,709 assertions passed; 21 YAML files |
| Scaffold/input/arena configuration | Passed |
| Windows QA build | Unity 6000.6.8f1, x64 Mono2x; 0 errors, 0 warnings, 114,322,525 bytes |
| Final Windows production build | x64 Mono2x; QA driver removed; 0 errors, 0 warnings, 114,307,278 bytes |

Local receipts: `TestResults/expressive-playmode-final.xml`,
`expressive-editmode-final.xml`, `expressive-domain-final.log`,
`expressive-compile-final.log`, `expressive-server-final.log`,
`expressive-layout-final.log`, and `expressive-qa-build-final.log`.
Build, log and test outputs stay outside tracked source. The QA build/source
hash manifest is [qa-build.json](evidence/expressive-combat-20261206/qa-build.json).
Native full PlayMode completed in approximately 444 seconds. No project test was
ignored and no floor/assertion was lowered. Vendor skip reasons remain the two
existing unstable Windows remote-desktop input tests.

## Rendered clips and identity

| Clip | Duration | Measured median render FPS: ordinary / high |
|---|---:|---:|
| [Host](evidence/expressive-combat-20261206/expressive-host.mp4) | 19.67 s | 60.01 / 231.75 |
| [Client](evidence/expressive-combat-20261206/expressive-join.mp4) | 21.40 s | 59.99 / 231.52 |
| [Offline](evidence/expressive-combat-20261206/expressive-offline.mp4) | 14.73 s | 59.93 / 233.71 |

Host/client clips show the slipper hit/flinch, X eyes/tongue, angel descent and
landing, a protected attack doing zero damage, expiry, slipper/broom throw and
resource-preserving recovery, longer broom sweep, fish-mouth firing/recoil, remote
owner recovery/firing, and movement at the higher render rate. Host timestamps:
death 4.06 s, visible angel about 6.72-7.62 s, slipper transfer 7.80 s, broom
9.19 s, fish 12.71 s, remote owner 14.58 s, higher-rate movement 16.50 s.
The offline clip shows all three weapons, hurt, throws, movement/recoil, terminal
death/Victory, Replay and fresh angel/state restoration. The existing Victory
overlay covers part of the offline death pose; the multiplayer view exposes it.

The runner passed all scripted assertions. Timestamped frame sequences were
visually inspected for slap/contact/recovery, broom sweep, fish firing, hurt,
death expression, halo descent/landing and Replay restoration. Both network
perspectives recorded 15 accepted actions and 15 impacts, with no duplicate
action/impact key; the protected slipper impact had damage zero on each side.
See [event audit](evidence/expressive-combat-20261206/event-audit.json).

Video sampling is up to 10 frames/s and encoding is timestamp-resampled H264 at
15 frames/s. The table reports the game's independently sampled render rate,
not the encoded video rate. These clips demonstrate motion over time; they are
not a full-frame-rate motion-quality recording. Phase offsets, frame counts and
clip SHA256 values are in [clips.json](evidence/expressive-combat-20261206/clips.json).

The [QA manifest](evidence/expressive-combat-20261206/qa-build.json) records source
tree `a780987a05e901b2758fd9ca291dfae0665b660cd9e18b6498523d312f9dac8e` and build tree
`ab6248a7cc9964702bcf6560d01e6a641cb4f886843a56e49d7896c401169730`.
The [production manifest](evidence/expressive-combat-20261206/production-build.json)
records source tree `04328e9732eb8978fbba084a26e971f4afab0f15ffa4058950cf71444d1491be`
and build tree `277bbb3e345234978ac178c29fa90d55d707055049f626cc200b5fdd87ad85ff`.
Every file hash and baseline/branch are included. Domain, Protocol, Networking and
Server DLLs are byte-identical between QA and production builds. Client source
differs only by removal of the opt-in capture driver; temporary test logging and
its metadata were also removed, and two URP assets were restored after Unity
changed line endings without content changes. No gameplay source changed after
the native suites/recording. Final strict compilation and static gates were rerun
after cleanup. Test receipt hashes and build summary are in
[verification.json](evidence/expressive-combat-20261206/verification.json).
Before the PR commit, trailing spaces in 15 new Unity `.meta` files were removed
to satisfy `git diff --cached --check`. GUIDs and metadata values are unchanged;
all other validated source/asset bytes still match the production manifest.

The fresh whole-change review identified six issues, each reproduced before its
fix: irregular impulse interval duplication, disabled component accepting fresh
requests, accepted melee heading overridden by later facing, offline action/impact
ordering and contact feedback, stationary bot movement surviving phase exit, and
the last-use pose cut short by collecting another weapon. The focused native
regression run passed 33/33 after fixes. A further contact-pose regression failed
at 65 degrees before the timing-curve correction.

The full regression run also exposed an offline bug where a null-conditional
event invocation skipped evaluation of the damage resolver when no impact
observer was subscribed. Damage resolution now runs before the optional event.
The equivalent projectile/throw path was reproduced separately and corrected too;
the no-observer projectile/throw and melee regression group passed 3/3.
Five existing no-observer tests reproduced this; their damage/resource assertions
are retained and wait for bounded physics contact instead of counting render
frames. All six focused offline cases passed, including a new check that incoming
protection adds no outgoing offline attack/throw lock. A native reconnect case
also passed with active protection and a pending broom action in the baseline.

## Reproducing rendered evidence

`tools/ExpressiveCombatCapture.cs` is an opt-in validation driver, temporarily
copied into the Client assembly for a QA build. It activates only with
`--expressive-qa`; it is removed for the production build. Build using
`tools/Build-WindowsStandalone.ps1`, then run:

```powershell
python -u tools/Run-ExpressiveCombatCapture.py --player Builds/WindowsStandalone/SmallArena.exe --results TestResults/ExpressiveQA/new-capture
```

The Python runner requires the local QA machine's OpenCV/numpy installation; these
are tooling requirements, not game dependencies. It runs actual rendered Windows
host/client processes using KCP loopback and a separate offline process. Placement
is an explicit server/offline fixture; attacks, pickups, throws, damage, movement
and respawn use real game entry points. It captures timestamped RGB frames and
encodes MP4s. This is scripted runtime validation, not a human playtest or a
multi-machine LAN test. Target FPS and measured FPS are reported separately.

## Limits

Linux build/runtime and multi-machine LAN were not executed; this installed
Editor has Windows build support only. UNITY_SERVER checks are compilation only.
Reconnect was exercised by native in-engine suites, including active protection
and in-flight actions, but not captured in separate rendered processes. No human
playtest was performed, and the clips sample motion below the actual render rate.
