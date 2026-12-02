# Single weapon, offline combat parity and orbit camera

## Implementation contract

User-specified scope: retain the offline scene/lifecycle and seven assemblies;
reuse domain loadout rules and client presentation without starting Mirror in
singleplayer. No dependency, lobby minimum, transport or CI workflow changes.

Defaults: club 12 accepted attacks (including misses), gun 12 rounds, no reload
or ammo pickups. Club damage 2, unarmed/gun damage 1, HP 10, existing 1 second
cooldown, melee 1.8 m and gun 30 m/projectile speed 24 m/s remain unchanged.
Consumed final club attack resolves with its captured damage before breaking.
An empty gun remains equipped. Pickup rejects while holding either weapon.
Throws/recovery retain remaining uses and the authoritative cooldown deadline.

Spawn budget: replenish only below 4 world weapon pickups, 30 second replenishment interval,
retry unsafe placement after 0.5 seconds. Reuse 24 candidate/maximin selection,
1 m wall margin, 0.9 m clearance, 2.5 m player separation and 2 m pickup spacing.
Accepted throws retain their resources and are bounded separately by the existing
64 round-object limit and 30 second drop lifetime; they are never refilled or
destroyed merely to make room for a fresh spawn. Only newly spawned weapons start
full. Match end/leave/replay cancels spawning
and clears round-owned items and flights.

Melee-only sessions (`EnableRangedWeapons == false`) retain the single-pickup
lease. Breaking the club releases that lease on the next server loot tick and
starts the full configured respawn delay (30 seconds by default), even while its
former carrier remains alive. The accepted attack cooldown is preserved; the
broken club does not become a dropped pickup.

Camera aims horizontally along screen centre; pitch changes the view, not the
weapon's vertical trajectory. Movement uses camera forward/right on XZ, clamped
to unit length. Camera look while idle does not turn the actor. Accepted attack
facing briefly takes priority over locomotion facing. Input invalidation requires
held controls to return to neutral before gameplay resumes.

## Ordered implementation and verification

- [x] Domain: reject second weapon, legacy toggle and ammo; finite club/gun;
  preserve resources/deadline on transfers; death/reconnect/reset coverage.
  Edit `CombatBallistics.cs`, `MatchSessionRuntime.cs` and
  `CombatBallisticsDomainTests.cs`. Run `tools/Run-DomainTests.ps1` red then green.
- [x] Network: SyncVar/baseline resources, capture last-hit state, atomic pickup,
  periodic fair loot and flight ownership. Test contested pickup, exhausted gun,
  club break, death and reconnect in native PlayMode.
- [x] Offline: `CombatController` integrates the shared domain via protocol
  interfaces; one attack collector, same props/HUD/effects, local loot/flights;
  preserve Bot, readiness, victory/defeat and replay. Run offline native tests.
- [x] Camera/input: orbit, camera-relative movement/aim, input release gates,
  menu cursor and reconnect safety. Native camera/input tests red then green.
- [x] Wire saved scenes/prefabs and generation tools; strict seven-assembly
  compile, scaffold/input verifiers, full EditMode/PlayMode and runtime smoke.

## Review focus

Last club hit must not read the already-cleared loadout. Rejected pickups must
not destroy a world item. Recovered weapons never refill. Revoked connections,
old lives and unacknowledged baselines cannot spend resources. Focus/menu changes
must not replay held fire. Spawn timers and local camera subscriptions must stop
on teardown. Results below must distinguish actual native runs from static checks.

## Verification record

- Baseline domain runner: 364 passed, 0 failed.
- Domain RED: 5 expected failures for single-weapon, finite club and ammo removal.
- Camera/input native RED: 49 cases, 43 passed, 6 failed before implementation.
- Domain GREEN: 369 passed, 0 failed; native EditMode: 369 passed, no skips.
- Camera/input, presentation and offline native RED reports were captured before
  implementation. Later review exposed cursor capture, offline body heading,
  overlapping wall/actor sweep priority and the missing offline player HP bar;
  each was reproduced and corrected.
- Regression selection: 105/105 native PlayMode cases passed after updating the
  intentional movement, camera-aim and runtime-loot contracts.
- MainMenu → Single Player → club/gun/shared HP/uses HUD → replay integration:
  native pass; HP updates from 10 to 9, replay restores 10 and unarmed state.
- Windows x64 Mono development build: Succeeded, 0 errors, 15 existing Mirror
  analyzer warnings; no vendor source/dependency changes.
- Rendered two-process localhost KCP smoke: PASSED. Both observers received the
  same 46 action/impact events, zero duplicates, first projectile travel 163.91 ms.
  Checked rejected second/empty-gun pickups and legacy switching, finite gun and
  club, empty-gun retention, retained ammo/durability on transfers, cooldown races,
  contested pickup, replenishment/no ammo and StopHost teardown.
- First rendered smoke found an invalid recovery fixture: its
  empty-gun throw pointed off the open floor. The fixture now throws inward;
  production void cleanup is still covered by the native regression.
- Final full native PlayMode: 538 total, 536 passed, 0 failed, 2 existing vendor
  skips. All 534 project cases passed, with no project skips. XML validated using
  `Assert-UnityTestResults.ps1` with minimum 536 overall / 534 project / max 2 vendor
  skips. Final report: `TestResults/gameplay-playmode-final.xml`.
- A randomized arena cover could cross the diagonal camera-accuracy fixture's
  lane; the fixture now explicitly clears/checks that lane. Obstacle-blocking
  regressions remain unchanged and pass.
- Final static gates: diff whitespace clean; scaffold 7 assemblies / 1592 metadata
  pairs; input 45 assertions; strict compile all seven project assemblies; domain
  369/369; arena configuration 5377 assertions; saved layout 6178 assertions.
- Final comparison: all 519 non-Markdown gameplay asset/source files match the
  native validation project (`TestResults/gameplay-source-manifest.json`). No
  dependency, Mirror, Packages, assembly definition or CI workflow changes.
- Independent read-only review found lifecycle/presentation defects during work;
  fixes were rechecked without further actionable findings. Test/build artifacts remain local and ignored; the PR includes source, saved
  assets, tests and documentation only.


## Files and regeneration

Core rules: `Shared/Domain/CombatBallistics.cs`, `MatchSessionRuntime.cs`.
Replication: `Networking/NetworkHealth.cs`, `NetworkCombat.cs`, `NetworkLoot*`,
`Shared/Protocol/ReconnectContracts.cs` (version 5), `ServerReconnectController`.
Offline integration: `Server/Combat/CombatController.cs`, `OfflineCombatFlights`,
`OfflineLootRespawnController`, `WeaponPickup`, `GameManager` readiness distinction
between authored dependencies and round-owned loot. Shared Unity queries live in
`CombatRaycastTrace`, `CombatPhysicsTrace` and `LootSpawnPlacement`.
Client: `PlayerInputHandler`, `HeldFireInput`, `NetworkCombatInput`, `CameraAim`,
`PlayerController`, `ThirdPersonCameraController`, `BeanVisual`, shared loot and
combat/HP presenters. Bot and local HP panels have separate positions.

Saved prefab/scene wiring is part of the change. For regeneration after historical
builders, copy `tools/Build-SingleWeaponOrbit.cs` temporarily into
`Assets/_Project/Scripts/Editor/Build`, run editor execute method
`SmallArena.Tools.SingleWeaponOrbitBuilder.Build`, then remove that temporary
source and its metadata. The tool preserves network fire sinks/asset IDs and
normalizes YAML whitespace. `ArenaLayoutVerifier` now checks the exact new fire,
loot, feedback and HP bindings instead of removed offline damage fields.

## Reproduce verification

Run from the repository root; use the Editor resolved from ProjectVersion:

```powershell
$editor = powershell -NoProfile -ExecutionPolicy Bypass -File tools/Resolve-UnityEditor.ps1
git diff --check
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-Scaffold.ps1 -SkipEditorCheck
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-Input.ps1 -SkipCompilation
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Compile-UnityAssemblies.ps1 -EditorRoot $editor
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Run-DomainTests.ps1 -EditorRoot $editor
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-ArenaConfiguration.ps1 -EditorRoot $editor
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-ArenaLayout.ps1 -EditorRoot $editor -SkipCompilation
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Run-Tv31Unity.ps1 -Phase EditMode
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Run-Tv31Unity.ps1 -Phase PlayMode
```

Do not add `-quit` to `-runTests`. Native runs used the isolated
`TestResults/GameplayValidation` project after the main checkout's Editor was
opened. Production C# and asset source files were compared with the main checkout
before the final run; the standalone instrumented build is isolated under
`TestResults/GameplaySmokeValidation`. Raw reports, screenshots and builds remain
ignored under `TestResults`; none are staged. `gameplay-editmode-final.xml`,
`singleplayer-hud-green.xml`, `gameplay-playmode-final.xml`,
`GameplaySmokeRun-2/summary.json` and native logs
record the runs on 02/12/2026. Domain runner and Roslyn results are not presented
as native tests.

PR #60 follow-up: the new melee-only club-break test failed before the fix with
`CarriedByPlayer` instead of `RespawningAfterDeath`. After the fix, the loot
PlayMode group passed 7/7 and the full native PlayMode run passed 537/539 (535
project cases, zero failures, two existing vendor skips), validated by the strict
XML checker. Reports: `review60-lease-red.xml`, `review60-loot-green.xml` and
`review60-playmode.xml` under ignored `TestResults`. Seven-assembly compilation,
369 domain tests, scaffold, input and `git diff --check` also passed.

## Quick manual check and limits

Open MainMenu, Play, Single Player. Mouse looks around; WASD follows camera yaw;
Space jumps, LMB holds attack and J is a fresh attack, E picks up, G throws, Esc
opens/resumes the menu. Looking while stationary does not turn the actor. Both
weapon types and HP/uses bars are visible; a full loadout rejects E; an empty gun
stays equipped, a club disappears after its twelfth accepted attack (misses count).
Replay and Leave must reset input, pickups and flights.

For multiplayer use Host/Join, two Ready players, Start. Observe resources and
props on both windows, then death/respawn and reconnect. Both builds must use
protocol v5. Camera pitch changes the view while combat aim remains horizontal;
this does not add vertical aiming or client hit authority.

The rendered smoke used localhost without injected latency/loss. Reconnect,
revoked bindings and baseline ACK gates were verified by native loopback tests;
this is not a two-machine LAN or adverse-network certification. Physical cursor
lock and camera feel should also be tried in a normal focused game window;
headless tests validate capture state and release behavior.
