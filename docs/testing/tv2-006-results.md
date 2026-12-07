# TV2-006 — FR/AC/TC-204 projectile verification

Tracking: [#70](https://github.com/tasdus-117/SE2026-T17/issues/70).
Baseline/main: `ff51f66eb1112f00834058d67da36e8e9d063168` (#68).
Tested implementation: `83f44239393f339494397862bccb2446c8602f12`;
subsequent report/oracle/contract changes are documentation only.
Unity **6000.6.8f1**, Windows x64 Mono; reconnect **v6**, matching binaries required.
This is an AI-assisted verification summary, not human acceptance.

## Finding and minimal fix

`ServerCombatFlights.Tick` previously checked `NetworkTime.time >= Expires`
before the next sweep. Range30 / speed24 = 1.25 seconds, which is not a multiple
of the default .02-second fixed step. Wall-clock scheduling could discard the
remaining travel before sweeping it. The baseline native run with the nine new
tests passed eight and failed `FR204_ElapsedClockCannotSkipFinalRangeSweep`:
expected HP9, actual HP10. Original XML/logs remain preserved. The test advances
the real simulator to 28.56m, lets 1.3s of real network clock elapse with physics
paused, then requests its final .07s step. It proves the ordering defect, not a
measured frequency of failures in ordinary unpaused games.

The fix makes bullet expiry depend on simulated distance and uses
`WeaponProfile.Ranged.Range` for the existing clamp/removal. It sweeps the final
remaining distance before reporting miss. Speed, damage, radius, resources,
cooldown, throw deadlines, scheduled melee, impulses, room startup, wire and
seven-assembly boundaries are retained. A paused physics simulation does not age
bullets out by wall clock; session/round teardown still clears them and invalid
attacker life/binding still revokes damage. Offline's similar clock-before-sweep
ordering needs its own fixture; tracked separately in [#71](https://github.com/tasdus-117/SE2026-T17/issues/71).

## Production path and measured geometry

Owner `NetworkShotIntentAdapter.CmdSubmitShot` validates authenticated connection,
life, binding/ACK, phase, sequence and age. `NetworkCombat.PerformRanged` accepts
resources/shared deadline and derives `MuzzlePosition` from the server actor;
`PublishExecution` launches through `ServerMatchLifecycleController`'s callback.
`ServerCombatFlights.Launch/Tick` → `ServerBallisticsResolver.Trace` →
`CombatPhysicsTrace.Trace` performs the authoritative sweep. `PublishImpact` →
`NetworkHealth.TakeDamageFrom` → lifecycle `Damage` →
`MatchSessionRuntime.TryDamage/RecordElimination` owns HP and score. RPC/target
feedback follows this result; launch alone is not impact confirmation.

Saved `ArenaNetworkRoot.prefab` enables ranged and wires the lifecycle/spawner;
the network player has the combat/shot adapters. Existing saved-layout and prefab
tests verify this wiring. Fish profile remains damage1, cooldown1s, magazine12,
range30m, speed24m/s. Chest offset is (0,.25,0); muzzle adds -.42m along right and
.65m along facing. AimDistance is direction input [0,30], not travel distance.

New tests use an ordinary host owner shot, with Mirror message pumping active.
Only automatic fixed updates are paused, using the existing native-fixture
technique; the actual round-owned `ServerCombatFlights` is ticked directly.
Shooter root=(0,5,-15), forward=+Z; target is a measured box of half-depth .5m
with two colliders. Its front is muzzleZ +30 +.04 +offset. Thus projectile-centre
contact distances are **29.99 / 30.00 / 30.01m**, not target-centre distances.
All target centres are beyond30m. The radius is .04m; fixtures verify their
computed contact distance to .00001m. .02s steps move .48m; .07s steps move1.68m
and the last step clamps to1.44m. Exact endpoint contact is included. Endpoint
position assertion tolerance .0001m is numerical observation tolerance, not an
extra gameplay range allowance. No Physics setting or acceptance timing tolerance
was widened.

## FR / AC / TC-204 matrix

Paths are under `Assets/_Project/`. Test abbreviations: **B** =
[NetworkCombatBallisticsTests](../../Assets/_Project/Tests/PlayMode/NetworkCombatBallisticsTests.cs),
**S** = [NetworkShotAndPresentationIntegrationTests](../../Assets/_Project/Tests/PlayMode/NetworkShotAndPresentationIntegrationTests.cs).
Original raycast FR/AC/TC IDs remain traceability; their historical tests stay intact.

| Criterion | Production source / entry point | Existing test / added regression | Fresh result | Gap |
|---|---|---|---|---|
| FR/AC/TC-204 inside / exact / outside range | `ServerCombatFlights.Tick`, `CombatPhysicsTrace.Trace` | Existing S `GunRules_ServerMuzzleColliderRangeAndCustomDamage` exercises legacy `PerformShot`, not a live fish flight. Added B six `FR204_*Range*Step` cases | Six baseline passes; candidate focused pass | Independent-process exact-range measurement not claimed |
| Final clamp and expiry ordering | `ServerCombatFlights.Tick` | Added B `FR204_ElapsedClockCannotSkipFinalRangeSweep` | Baseline fail HP10/expected9; candidate pass | Delayed native fixture, not network impairment certification |
| Server origin / cover before muzzle | `NetworkCombat.MuzzlePosition`, `ServerCombatFlights.Launch` chest-to-muzzle sweep | Added B `FR204_ChestCoverBlocksLaunchThenClearShotSucceeds`, `FR204_MuzzleOverlapBlocksLaunchThenClearShotSucceeds` | Baseline and candidate pass; blocked HP10/score0, next clear shot HP9/score1 | TV3 real-window geometry review |
| Nearer cover / overlap trace | `CombatPhysicsTrace`, `ServerBallisticsResolver` | B `WallBlocksDamageButConsumesExactlyOneRoundAndCooldown`, `SweptOriginInsideWallAndTargetAlwaysStopsAtObstacle`, `OriginInsideWallOrTargetAndMultiColliderSweepStopAtFirstSolid` | Focused pass | Arena/human visual QA #26 |
| Invalid aim/distance then valid | `NetworkShotIntentAdapter.CmdSubmitShot`, `NetworkCombat.PerformAimedShot` | B `InvalidCursorDistanceCannotSpendAmmoOrLaunchAndValidDistanceStillHits`; S `ReliableShot_RejectsInvalidAimExpiredWrongLifeAndReplay_WithoutSpendingCooldown` | Focused pass | Legacy S coverage distinguished from live B |
| Acceptance vs delayed HP/confirmation | `PerformRanged`, `PublishExecution`, `PublishImpact` | B `ProjectileSpendsAmmoBeforeImpactAndCannotDamageImmediately`; new measured range cases assert ammo11/shared cooldown, HP10/score0/no confirmation before contact | Focused pass | No four-player conclusion |
| One authoritative effect, multiple colliders, miss | `ServerCombatFlights.Confirm`, `NetworkHealth`, lifecycle/Domain score | New measured range cases assert two target colliders, one actual damage1/ledger1/confirmation/observer impact; misses HP10/score0; extra ticks cannot duplicate | Focused pass | Lethal attribution independently covered by existing lifecycle/throw cases |
| Real network and visible feedback | `RpcImpact`, `TargetHitConfirmed`, HUD presenter | B `RangedCommandDealsExactDamageScoresAndConfirmsOnHud`; S real owner/transport/presentation cases | Focused pass | Native fixture uses virtual remote; separate-process smoke recorded below |
| Protection / replacement life / round cleanup | `CurrentAttacker`, captured target lives, `CanBeDamaged`, session/phase gates | B `ExpressiveProtectedProjectileCannotDamageOrKnockBack`, `BulletNeverDamagesReplacementLife`, `BareHandsCannotThrowAndDeathCancelsPendingBullet`, `VoidDropIsRemovedAndRoundTeardownDestroysFlights`; lifecycle suite | Focused pass | TV1 integrated acceptance #27 |
| Reconnect in flight / ACK / binding | `CurrentAttacker`, captured target lives, reconnect v6 | B `TargetReconnectDuringThrowRestoresFlightAndAttributesOneElimination`, `AttackerReconnectDuringThrowDoesNotReauthorizeOldGenerationImpact`, `ReconnectBaselineKeepsWeaponAmmoAndFencesFireUntilExactAck` | Focused pass | In-flight reconnect fixtures use throws; do not claim separate bullet/reconnect or impaired transport run |
| Shared rules and trace compatibility | engine-free `CombatBallistics`, Domain gates; shared physics trace | `CombatBallisticsDomainTests`, existing S legacy raycast and trace cases | Full results below | Domain pass alone does not certify physics |

## Fresh verification and receipts

Ignored evidence root: `.tv2-006/TestResults/TV2-006/` in the main checkout;
commands below run from `.tv2-006`. Raw XML/logs/builds and personal records are
excluded from the PR. Existing branches/worktrees and generated settings remain intact.

| Check | Result / receipt |
|---|---|
| Baseline plus new tests | 9 total,8 passed,1 failed; `baseline.xml`, `baseline-licensed.log`, exit2 |
| Focused native combat/shot/lifecycle/reconnect | 90/90 passed; `focused.xml/log`, exit0; XML gate passed |
| Full native EditMode | 409/409 passed,0 skipped/failed/inconclusive; `editmode.xml/log`, exit0; XML gate passed |
| Full native PlayMode | 602 discovered,600 passed (598 project,2 vendor),0 failed/inconclusive,2 existing vendor skips; `playmode.xml/log`, exit0; unchanged XML gate passed |
| Strict compile | All7 project assemblies passed, project warnings as errors; `compilation.log`, `TestResults/Compilation/results.json` |
| Dedicated compatibility | All5 production assemblies with `UNITY_SERVER` passed; `server-compilation.log`; compile only, no Linux player/runtime claim |
| Scaffold / input | Passed;7 asmdefs/1635 metadata pairs;45 input assertions |
| Physics config / saved layout | Passed;5463 config assertions;7717 layout assertions/21 YAML files; logs `Verify-ArenaConfiguration.log`, `Verify-ArenaLayout.log` |
| XML / Windows builder validator regressions | 55/55 and30/30 passed under Windows PowerShell5.1 |
| Production Windows x64 player | Passed pinned `tools/Build-WindowsStandalone.ps1` and executable/data/BuildReport validator; x64Mono2x,0 errors,14 warnings,114329453 bytes; `Builds/WindowsStandalone/build-report.json`, `Logs/WindowsStandalone/editor.log`; full payload hashes `production-content-manifest.json` |
| Separate-process localhost smoke | Passed9 checks; one host + one independent client, localhost KCP port27946, hidden960x640 windows/telemetry only; both exit0, no owned survivors, UDP port reusable; `Smoke-NoCapture/result.json`, process/event logs |
| Scoped `git diff --check` | Passed |

Commands: pinned `Unity.exe -batchmode -nographics -projectPath <worktree>
-runTests -testPlatform PlayMode -testFilter
'NetworkCombatBallisticsTests;NetworkShotAndPresentationIntegrationTests;NetworkMatchLifecycleTests;Reconnect'
-testResults TestResults/TV2-006/focused.xml -logFile TestResults/TV2-006/focused.log`.
Full runs omit `-testFilter` and select EditMode/PlayMode. XML gates use
`powershell -NoProfile -ExecutionPolicy Bypass -File tools/Assert-UnityTestResults.ps1
-XmlPath <xml> -MinPassedCount <261|408> -MinProjectPassedCount <261|406>`.
Static scripts are `Compile-UnityAssemblies`, `Compile-ExpressiveServer`,
`Verify-Scaffold`, `Verify-Input -SkipCompilation`, `Verify-ArenaConfiguration`,
`Verify-ArenaLayout -SkipCompilation`, `Test-AssertUnityTestResults`, and
`Test-WindowsStandaloneBuild` under `tools/`, using the same PowerShell invocation.
The two vendor skips are `IntegrationTests.WindowsInput_MouseMovements_AreDetected`
and `IntegrationTests.WindowsInput_RemoteDesktopMouseMovements_AreDetected`, both
with the existing reason "Unstable due to 1252825". No project test is skipped.
Applied Unity guidance: `using-unity/SKILL.md`, `unity-cli.md` and its
`build-run-test.md` reference, with repository-supported pinned Editor commands.

Recovery receipts: first sandboxed native launch exited198, no valid license in
the sandbox; authorized launch used the existing local license without activation
or license changes. Initial static invocation hit PowerShell execution policy;
process-scoped `-ExecutionPolicy Bypass` succeeded. The local full-run wrapper
stopped after successful EditMode because it requested `editmode-results.xml`
instead of the actual `editmode.xml`; corrected explicit `-XmlPath` gate passed,
without rerunning EditMode or changing product/tests. Initial focused XML gate
mixed mutually exclusive parameter sets; the corrected invocation passed.
The first separate-process smoke stopped in the temporary driver's automatic
`ReadPixels` screenshot coroutine: hidden windows did not provide a drawing frame.
Original `Smoke/result.json`, both process logs and `qa-build-capture-failure.log`
are retained. The retry removes only automatic screenshot calls from the
disposable QA driver; application-error detection, commands and event journaling
remain active. This is a telemetry-based process check, not a visual certificate.

The smoke uses the existing `tools/CombatStandaloneSmoke.cs`,
`CombatSmokeSetup.cs` and `Build-LobbyStandalone.cs` as disposable QA sources,
with only automatic screenshots disabled. Reproducible local orchestration is
`TestResults/TV2-006/build-smoke-production.ps1` and `smoke.ps1` (PowerShell5.1,
process-scoped execution-policy bypass). QA config is the saved production
ranged-enabled profile, no latency/loss or alternate gameplay tuning. Fixture
teleport places a clear5m lane; normal pickup and owner shot Commands do the work.
Both observers show ammo12→11 and targetHP10→9, with exactly one impact/damage1
journal entry each and stable HP afterward. This exercises the changed projectile
path with real KCP processes; it does not measure the30m boundary, reconnect,
physical input, rendered correctness or four-player acceptance. QA build identity
and all payload hashes are in `qa-content-manifest.json`; the executable-stub hash
alone is insufficient to distinguish managed gameplay payloads. Temporary QA
sources/metadata were removed before the production build.
QA retry build:0 errors/0 warnings,184474108 bytes (development/instrumented,
not the production player). QA payload-manifest SHA256:
`1a7098204dd56d0fccf89ed723b1bc697d439e41d853a98aabbafd5fbf889383`.
The original capture-failure run retains its log/result and executable-stub hash;
its full managed-payload manifest was not captured before the retry build.

Baseline CI [#107](https://github.com/tasdus-117/SE2026-T17/actions/runs/47610193097)
was rechecked at `ff51f66`: all jobs successful, including actual native tests,
strict/static gates and Windows production build steps. These CI results are
separate from this report's fresh local counts. PR-head CI/reviews are recorded
in the PR/tracking issue after publication.

## Acceptance limits and owners

Latest comments inspected on #24/#27 still reference older builds and do not
provide post-#68 final acceptance. PREP-03's two-kind pool, immediate club and v5
claims are stale; an applicability notice now points to expressive rules and
[#24](https://github.com/tasdus-117/SE2026-T17/issues/24) for a coordinated runner/
expectation refresh (TV2/TV1/TV3). Do not run its old literals as a current oracle.
TV1 @xzviett reviews origin/session/life authority and owns final
[#27](https://github.com/tasdus-117/SE2026-T17/issues/27); TV3 @tasdus-117 reviews
geometry/feedback and owns real-window
[#26](https://github.com/tasdus-117/SE2026-T17/issues/26). LAN, latency/loss,
four-player/three-round and human/device QA are not certified by this work.
[#20](https://github.com/tasdus-117/SE2026-T17/issues/20) remains the documentation
reconciliation tracker. #70 stays open pending review/its stated acceptance;
no other owner's checklist or approval is supplied, and this PR is not merged.
