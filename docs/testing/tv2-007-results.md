# TV2-007 — authoritative HP and one death per life (FR-205)

Codex-assisted verification for TV2 / HoangLong205, 08-Dec-2026. Human review,
merge and team acceptance remain separate from these local executions.

## Identity and scope

Baseline `origin/main`: `1e360daf0f2739f66beec3a2b103a069694ed000`, fetched
08-Dec; includes #9, #68 and #72. Main CI [47869458581](https://github.com/tasdus-117/SE2026-T17/actions/runs/47869458581)
was completed/success at that exact SHA. Worktree `.tv2-007`, branch
`feature/TV2-007-hp-death-once`; original checkout/worktrees preserved.
Unity **6000.6.8f1 (237b6593792b)**, Mirror/KCP, reconnect protocol **v6**,
Windows x64 Mono, seven project assemblies. No tuning or wire changes.

The current arena has HP10, unarmed damage1/range1.8/cooldown1s; slipper
damage2/range1.35/cooldown.45/windup.08; broom damage2/range2.4/cooldown.95/
windup.20; gun damage1/range30/speed24/cooldown1, 12 rounds. Melee weapons have
12 accepted uses. See [expressive combat](expressive-combat.md) and
[FR-204](tv2-006-results.md). H100/D25 and raycast-only descriptions are historical.

## Reproduction and smallest fix

Unchanged baseline focused PlayMode: **69/69 passed**, duration104.5498376s,
Editor exit0, strict XML validator passed. Added two production-path tests before
changing runtime: **0/2 passed, 2 failed**, duration3.1240275s, Editor exit2.
Both aimed and legacy delayed broom contact expected replacement HP **10** but
actually produced **8**. Raw `melee-reproduction.xml`, log and invocation receipt
are preserved under ignored `TestResults/TV2-007/`.

The owner Command accepted a swing, spent one use, and captured attacker identity.
Automatic FixedUpdate was paused; real Mirror messages, lifecycle Update and
server time continued. The victim died through `NetworkHealth.TakeDamage`,
respawned through `ServerMatchLifecycleController.Update`, and passed protection.
Releasing the original `NetworkCombat.FixedUpdate` then resolved the *current*
target life. Thus current-life Domain validation alone could not identify the
old accepted operation. No time tolerance, eligibility gate or test skip changed.

Pending melee now captures same-session target netId/LifeId pairs at publication,
as flights already do. Both legacy overlap and aimed contact reject a replaced
target life before `ResolveExecution`. Selection geometry still runs at contact;
a captured same-life target may enter range later. Target binding generation is
deliberately excluded: retained same-life reconnect remains damageable. Attacker
session/life/binding checks remain mandatory. Accepted resource consumption and
rejected impact are different outcomes; the old swing still spends its one use.

## Source trace and identity ownership

Paths below are under `Assets/_Project/Scripts/`.

- Owner ingress: `Networking/NetworkShotIntentAdapter.CmdSubmitShot` and
  `NetworkPlayer` legacy Command validate authenticated current connection,
  ownership, binding, current life, phase, freshness/sequence and attack eligibility.
- Delayed melee: `Networking/NetworkCombat.FixedUpdate` checks captured attacker
  session/life/binding and captured target life. Immediate melee resolves and
  damages synchronously in the same server callback, deduplicating colliders.
- Bullets/throws: `Server/Combat/ServerCombatFlights.Launch` captures target lives;
  `Tick` checks round/session; `CurrentAttacker` checks attacker session/life/binding;
  `Impact` checks target dispatch life against current life and trace life;
  `Confirm` consumes `DamagePending` before publication. Rebinding only the target
  retains valid same-life semantics; rebinding the attacker cancels old authority.
- `Networking/NetworkBallistics.PublishImpact` accepts a target object and
  `ResolveExecution` reads its current life. It is synchronous, not a standalone
  stale-operation guard: its production callers must establish identity first.
  Those callers are the flight simulator above and delayed melee now guarded here.
- `Networking/NetworkHealth.TakeDamageFrom` checks server/attacker eligibility and
  same session. `Server/Sessions/ServerMatchLifecycleController.Damage` binds the
  runtime participant and calls `Shared/Domain/MatchSessionRuntime.TryDamage`.
  Domain rejects non-positive/dead/protected/phase/life/attacker-invalid effects,
  credits only `min(amount, remaining HP)`, commits death before callbacks, and
  `RecordElimination` guards `LastScoredDeathLife`. `OnlineCharacterState` checks
  expected life and creates the next life only through lifecycle respawn.
- `Server/Simulation/FallDamage.FixedUpdate` synchronously calls environmental
  `TakeDamage(current HP)` on an eligible server actor. No previous attacker is
  carried into that call. Self/environment death awards no foreign kill.
- `Networking/NetworkMatchController` publishes score rows and a retained five-entry
  feed SyncList. `NetworkHealth.PublishRuntime` produces the server death event
  only on positive HP→0; client HP hooks, presentation adapter/binding and HUD
  consume authoritative state. Feed entries, impact RPCs and local presentation
  triggers are distinct; a remote `OnDeath` invocation is not claimed.

## FR-205 / AC-205 / TC-205 matrix

Expected values are literal arithmetic/policy, not computed using production helpers.
Test classes: **D** MatchScoringAndRankingTests; **L** MatchLifecycleDomainTests;
**B** NetworkCombatBallisticsTests; **S** NetworkScoreboardAndRematchTests;
**N** NetworkMatchLifecycleTests; **R** NetworkRematchRoomTests.

| Test ID / scenario | Literal expected result | Source / executable test | Actual evidence |
|---|---|---|---|
| TC-205-01 nonlethal | HP10→7; actual credit3; K0/D0/feed0 | TryDamage; S `FR205_ExactLethalCallbacksPublishOnceAndNewLifeCanDieAgain` | Passed: final native suites |
| TC-205-02 exact lethal | HP7→0 by7; total credit10; K1/D1/feed1 | TakeDamageFrom→TryDamage; same S test | Passed: final native suites |
| TC-205-03 overkill | HP7→0 by int.MaxValue; total credit10; K1/D1/feed1 | S `FR205_OverkillCallbacksPublishOnceAndNewLifeCanDieAgain` | Passed: final native suites |
| TC-205-04 re-entry / second lethal | Reentrant OnDeath callback, next lethal and environmental replay reject; HP0/life1/credit10/K1/D1/feed1; server death event1. Two accepted bullets spend12→10 rounds against HP1 but commit only1 total damage, K1/D1/feed1 and one elimination among two distinct confirmations | Same S tests; B `FR205_TwoAcceptedBulletsAgainstOneLifeApplyOnlyOneLethalEffect`; RecordElimination guard | Passed: targeted and final native suites |
| TC-205-05 two attackers, same server time | First attacker K1/credit10; second K0/credit0; victim D1; elimination event1 | D `FR205_TwoAttackersAndReentrantEliminationCreditOnlyFirstLethalHit` | Passed: final native suites; three identities at Domain layer |
| TC-205-06 stale aimed/legacy melee | One accepted use12→11; old life1 contact cannot alter life2 HP10 after protection; fresh swing HP10→8/credit2 | B `FR205_AimedMeleeCannotHitReplacementLifeAfterProtection`, `FR205_LegacyMeleeCannotHitReplacementLifeAfterProtection` | Baseline both failed HP8; final native passed |
| TC-205-07 stale bullet/new life | Old dispatch cannot alter eligible life2 HP10 or credit0; fresh shot HP9/credit1; victim D1 | B `BulletNeverDamagesReplacementLife`, deterministic simulator | Passed: final native suites |
| TC-205-08 invalid amount/client/session | Amount0/-1, client replica, unbound foreign attacker and otherwise eligible bound foreign-session attacker reject at HP10/credit0/feed0; valid same-session positive control gives HP9/credit1 | S lethal tests, `ClientAndForeignUnboundAttackerCannotMutateOfficialStats`; D/L gates | Passed: targeted and final native suites |
| TC-205-09 protected/dead/phase | Protected melee/bullet/throw leave HP10 and add no hurt impulse; dead/Ended reject; Countdown then live valid attack | B `ExpressiveProtected*`; N `CountdownRejectsAttack_ThenLiveAcceptsAttack`; S target-two-kills | Passed: baseline and final native suites |
| TC-205-10 environmental/self credit | Earlier foreign hit3 remains credit3/K0; fall yields victim D1/feed1 with empty attacker; self damage K0/credit0 | S `FR205_EnvironmentAfterNonlethalAttackDoesNotInheritCredit`; D self-death | Passed: final native suites |
| TC-205-11 recovery and later death | Full HP10/life2; second eligible lethal gives cumulative credit20/K2/D2/feed2/death events2 | S lethal tests; N lifecycle/respawn | Passed: final native suites |
| TC-205-12 authority/observer | Independent native client converges to HP0, matching life, score10/K1/D1 and exactly one feed entry; bounded fixture wait | S lethal tests, separate replica assertion in Begin | Passed: final native suites |
| TC-205-13 stale attacker identity / valid retained target | Old attacker life/generation causes HP10/credit0/K0, fresh context hits toHP9/credit1; retained target same life still takes one valid elimination; pending melee survives only target rebind and gives HP8/credit2/feed0 | B `FR205_BulletFromOldAttackerLifeCannotDamageAfterRespawn`, `AttackerReconnectDuringThrowDoesNotReauthorizeOldGenerationImpact`, `TargetReconnectDuringThrowRestoresFlightAndAttributesOneElimination`, `FR205_PendingMeleeStillHitsRetainedSameLifeAfterRebind` | Passed: targeted and final native suites |
| TC-205-14 session replacement | Round teardown removes flights; rematch uses new session and reset score/feed; old input cannot mutate new session | B `VoidDropIsRemovedAndRoundTeardownDestroysFlights`; R `AutomaticReturnKeepsConnectionsAndSlots_ThenStartsFreshSecondMatch` | Passed: final native suites |

## Execution record and limits

Raw evidence: `.tv2-007/TestResults/TV2-007/` (ignored). `native.ps1` records
UTC times, duration, PID, exact Editor arguments and exit code per invocation.
All native runs use `-batchmode -nographics -runTests` without `-quit`.
The first sandbox launch failed license access (198), before tests; rerunning
with access to the installed existing license succeeded. No activation changed.

| Execution / raw artifact | Actual result |
|---|---|
| `baseline-focused-licensed.xml` | 69/69 passed; 104.5498376s test duration; Editor exit0 |
| `melee-reproduction.xml` | 0/2 passed, 2 failed HP10/HP8; 3.1240275s; Editor exit2 (expected reproduction) |
| `focused-edit.xml` / `focused-final.xml` | 82/82 EditMode; 91/91 PlayMode, 120.5934465s; Editor exits0 |
| `full-edit.xml` / `full-play.xml` (before final coverage expansion) | 410/410 EditMode; PlayMode609 total/607 passed (605 project +2 vendor), 2 vendor skips, 0 failures; 492.2600997s; exits0; strict XML floors passed |
| `coverage-final.xml` | 9/9 passed; 11.4561951s; exit0, XML gate passed; includes bound foreign-session positive control and two accepted projectiles |
| `final-edit.xml` / `final-play.xml` | **EditMode410/410 passed**, .4624215s tests/18.7718412s Editor wall; **PlayMode610 total/608 passed (606 project +2 vendor), 2 existing vendor skips, 0 failed/inconclusive**, 495.4062292s tests/513.9700573s wall; both Editor exits0 and strict project-count XML gates passed |
| Strict compiler / server compile | All7 asmdefs passed `/warnaserror+` (`strict-final2.log`); `UNITY_SERVER` all5 production asmdefs passed (`server-compile.log`), compile-only |
| Static/config/layout | Scaffold7 asmdefs/1636 metadata pairs; input45 assertions; final configuration5463 assertions; final layout7717 assertions; XML validator55/55; build validator30/30; all exit0 |
| Production Windows build | StandaloneWindows64/Mono2x/Player, Unity6000.6.8f1, **0 errors/15 Mirror vendor warnings**, 114329965 bytes; Editor exit0; both build validators passed |
| Separate QA build | Development/instrumented, same production sources; 0 errors/14 vendor warnings, 184474847 bytes; Editor exit0; all temporary sources/metas removed after build |
| KCP two-process smoke | **41 checks passed**, 31.6159523s; both player exits0; UDP27947 reusable; no player survivor |

Production output is `Builds/WindowsStandalone/SmallArena.exe`; QA output is
`Builds/TV2-007-QA/SmallArena.exe`. Production sources were built before any QA
driver was copied into Assets. The production managed assemblies contain no
CombatStandaloneSmoke/CombatSmokeSetup/FourPlayer harness types or test assemblies.
`production-inputs.json`, `production-files.json` and `production-build-receipt.json`
record input/config/output identity. Production exe SHA256:
`8060790B33CF3CA520E289BF961094E2ED5473C7FAD5D6148D8489E96055D27B`;
complete output manifest SHA256:
`F154D6B7A75130C05963D1E29FB9718C61A1956C396AFA924AEF1D4C785C909B`.
QA exe SHA256:
`AB35ACA49C0E90C26B211ACED621B60F0C615CFF948BF758C4163BFA642DC6E4`.
QA driver hash and build identity are separate in `qa-build-summary.json`
(the original receipt retains verbose PowerShell metadata; no build failure).

The smoke ran 11:26:35.7917630–11:27:07.4077153 UTC, host PID21892 and independent
client PID2416, localhost KCP27947. It used actual MainMenu/Host/Join/Ready/Start,
production pickup and owner shot Commands. Disposable telemetry/placement was
derived from the existing CombatStandaloneSmoke/CombatSmokeSetup tools; automatic
screenshots were disabled for hidden windows. Host state is the shared host
replica/authority; join state is an independent process replica. Each of10 gun
hits yielded exact matching HP9…0, ammo11…2; both ledgers converged to actual
damage10/K1/D1/feed1, then fullHP10/LifeId2 and a fresh hitHP9/damage11, unchanged
K1/D1/feed1. Each observer journal has11 unique damage1 impacts and exactly one
elimination. Maximum measured HP/ammo convergence wait was.2879961s; the30s
watchdog is a bounded test allowance, not a network SLA. `Smoke/result.json`
records commands, launch/PIDs, timestamps and teardown/port reuse; each process
has frames/events/logs. Agent-operated telemetry is not human visual/input QA.
Replay/overkill timing is attributed to native production-path tests, not this
ordinary-hit process run.

Validation ran before the scoped commit, on baseline plus uncommitted changes;
receipts correctly name the baseline SHA. The final test additions change only
PlayMode coverage; both full suites and strict compilation are rerun. Player
runtime/build inputs did not change. Source/config manifests and the post-commit
parity receipt distinguish tested source from the eventual published commit.
`build-source-parity.json` verifies464 runtime/prefab/scene/package input files
are byte-identical to the successful production build inputs after the final
test-only additions. Final source/test/config hashes are in `final-inputs.json`.
Generated Unity settings remain unstaged: import/build runtime-settings cache
and QA builder's explicit Standalone Mono/disabled-stripping defaults. These are
excluded from the PR; raw config hashes/diffs are retained, rather than claiming
byte-identical serialized settings. No gameplay/physics/profile settings changed.
Personal records and raw outputs stay out of the PR. #71 offline expiry and #73
Online Hub remain outside this task.

Actual local invocations (Windows PowerShell5.1, process-local ExecutionPolicy Bypass):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV2-007/native.ps1 -Label coverage-final -Platform PlayMode -Filter 'FR205_;ClientAndForeignUnboundAttackerCannotMutateOfficialStats'
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV2-007/native.ps1 -Label final-edit -Platform EditMode
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV2-007/native.ps1 -Label final-play -Platform PlayMode
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Assert-UnityTestResults.ps1 -XmlPath TestResults/TV2-007/final-edit.xml -MinPassedCount 261 -MinProjectPassedCount 261
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Assert-UnityTestResults.ps1 -XmlPath TestResults/TV2-007/final-play.xml -MinPassedCount 408 -MinProjectPassedCount 406
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Compile-UnityAssemblies.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Compile-ExpressiveServer.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-Scaffold.ps1 -SkipEditorCheck
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-Input.ps1 -SkipCompilation
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-ArenaConfiguration.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-ArenaLayout.ps1 -SkipCompilation
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-AssertUnityTestResults.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-WindowsStandaloneBuild.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV2-007/production-build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV2-007/build-qa.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV2-007/smoke.ps1
git diff --check
```

The ignored native wrapper preserves full absolute Editor arguments in each
`*-receipt.json` and refuses existing XML names. The production wrapper calls
`tools/Build-WindowsStandalone.ps1` and `Assert-WindowsStandaloneBuild.ps1`.
Initial shell execution-policy rejection was recovered using the documented
per-process flag, without changing machine policy. Unity guidance read:
`using-unity/SKILL.md`, `unity-cli.md`, `build-run-test.md`,
`build-multiplayer-game.md`; the user's pinned repo scripts were retained.

The only skipped tests are the two existing Input System Windows mouse-movement
vendor cases, both reason `Unstable due to 1252825`; no project skip or floor was
added/changed. Full logs and XML were read; intentional negative-fixture logs
are not misreported as suite failures. Native/server compile, local production
build and scoped process checks satisfy the local publication gate. Final scoped
self-review covered stale identity, lethal re-entry, credit/publication and
cleanup; no further blocking finding. Human review/merge/acceptance remain pending.
`origin/main` was re-fetched before delivery and remained the baseline above;
the feature branch adds no #71/#73 or other task changes. Revert the scoped commit
to roll back: no persistent data or wire migration is introduced.

Live #20/#24/#70 are open; #26/#27 closed. Their old-SHA acceptance material
does not certify this candidate. No four-player/LAN/impaired-network/device or
visual certification is inferred from a localhost or native automated test.

## Kiểm hình ảnh/input bằng tay — TV3 hoặc người vận hành

Chưa có người dùng thực hiện/xác nhận checklist này trong phiên Codex.

1. Mở hai cửa sổ của production `Builds/WindowsStandalone/SmallArena.exe`.
   Cửa sổ A: Multiplayer → Host; B: Join `127.0.0.1`; cả hai Ready, A Start.
2. A nhặt súng bằng E, đứng cùng đường ngắm không có cover, chờ hết protection.
   Click bắn một lần, chờ hơn1s giữa hai lần. Kiểm HP ở HUD của cả hai: 10→9.
3. Bắn đủ10 hit hợp lệ: HP0, một kill/death và một dòng feed; quan sát một
   death/respawn presentation. Không suy số lần presentation từ số dòng SyncList.
4. Chờ respawn đầy HP10 và hết protection1s; bắn một hit mới, cả hai phải HP9.
   Ghi thời gian, source/build hash, expected/actual, cửa sổ/resolution và ảnh/video.
5. Ghi người thực hiện, kết quả từng bước và lỗi nếu có; thoát cả hai cửa sổ.
   Checklist này không thay nghiệm thu bốn người, LAN hoặc latency/loss của nhóm.
