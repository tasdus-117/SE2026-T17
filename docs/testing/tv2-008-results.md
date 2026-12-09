# TV2-008 — respawn and safe spawn

Verification started 08-Dec-2026 UTC (09-Dec in Asia/Bangkok). AI-assisted work,
not human gameplay acceptance. Implementation [#77](https://github.com/tasdus-117/SE2026-T17/issues/77),
review [#78](https://github.com/tasdus-117/SE2026-T17/issues/78).

Selected/tested baseline and initial fetched origin/main:
`1e360daf0f2739f66beec3a2b103a069694ed000`, identical at task start.
Final fetch found origin/main advanced to `624e41fbfad81c7d95896a4e4419bde5d03b63b6`
by PR #76 (four commits,17files: LAN fallback, Hub scrolling and a victory-test
fixture). None of the three changed TV2-008 source/test files changed upstream.
The branch retains its tested baseline; local native/build/process results do
not certify the later-main delta. PR CI checks the resulting integration.
Branch `feature/TV2-008-respawn-safe-spawn`, isolated worktree `.tv2-008`.
Existing worktrees and user changes were preserved. Editor **6000.6.8f1
(237b6593792b)**, Mirror96.0.1, reconnect protocol6, Windows x64 Mono.
The final publication receipt in the PR identifies the pushed SHA and exact-head
CI/Codex state; raw evidence remains ignored in `TestResults/TV2-008/`.

## Requirements, current policy and ownership

Local sources read: canonical `docs/TV2/TASKS.md`, current handoffs/work log,
`docs/reference/TV2-001/Long_document/srs.md`, source `docs/TESTING.md`,
`docs/DECISIONS.md` and rules-v0.1. The historical TV2-008 TODO describes the
original plan. The newer canonical table correctly records M3 implementation
through #21/#23 with unsafe/stale integrated evidence still outstanding.

AC-206's original wording requires one respawn per life, no early spawn, safe
placement, full configured HP, retained score/deaths/cooldown and cleared held
input. Its detailed v0.1 vector specifies delay3s, horizontal distance>=5m,
max-nearest/stable-index selection, sequential reservation, retry0.5s and
protection1s blocking fire/damage. AC-208 requires the same authoritative session,
life/timers/ledger through reconnect, no duplicate respawn/death/score, no offline
respawn, and old-connection revocation. TC-206 supplies before/at/after deadlines,
unsafe placement/collision, stale callbacks and protection boundaries; TC-208
supplies disconnect/grace/ACK/expiry cases.

The current M3 profile intentionally differs from that old design:

| Value or rule | Actual production source / verification expectation |
|---|---|
| HP / delay / protection / retry | 10 / 3s / 1s / 0.5s. `ArenaNetworkRoot.prefab` overrides delay3; `BeginSession` supplies config, with optional pre-session `Configure` snapshot. |
| Player separation | `BeginSession` overrides constructor5m with1.5m. Actual comparator is 3D `Vector3.Distance`, inclusive at1.5m, against another actor with `CanAct`. |
| Candidate ordering | Slot-first marker iteration with first valid candidate; not max-nearest ranking. |
| Geometry | Designated enabled arena floor, full capsule footprint strictly inside floor bounds, ground normal>=.7, Environment/Player capsule clearance; marker Y is not authoritative. |
| Loot | Separate2.5m rule; no loot distance is used as a respawn expected value. |
| Protection | Movement allowed; attack/damage rejected before expiry, allowed at expiry if other gates pass. |
| Retention | Offline/grace and AwaitingBaselineAck remain pending; current-generation ACK required before eligible server Update. |

These values are runtime evidence, not a new tuning approval. The newer local
TASKS records the1.5m profile, but no separate human decision reconciling all of
horizontal/3D,5m/1.5m and max-nearest/slot-first was verified. TV1/TV3 must confirm
the acceptance policy under #78. No distance/selection/geometry tuning changed.
GD-01–08 retain the08-Nov owner acceptance record; GD-09 baseline acceptance
does not close its technical/build/budget or human acceptance questions.

## Existing implementation and scoped fix

`GameplayConfiguration` → `OnlineCharacterState` → `MatchSessionRuntime` →
`ServerMatchLifecycleController.Update` already implements authoritative timing,
safe placement and new-life publication. A corpse stays gated during input reset,
pose commit and `ArenaNetworkTransform.ServerTeleport`; only then does
`TryRespawn(expectedLifeId, now, true)` commit HP/new life/protection. `Publish`
updates health, loadout, binding and observer state. No client respawn RPC or
independent delayed respawn queue was introduced.

New native coverage reproduced a cross-life retry leak: after an earlier
successful spawn, `nextSpawnAttempt` still throttled a later life's first eligible
attempt when configured delay0.3s was shorter than retry0.5s. The stale callback
was correctly rejected, but the valid positive control expected LifeId3 and got2.
The smallest fix removes that connection's retry entry only after successful
respawn. Unsafe attempts still wait0.5s. The active3s delay is unchanged.

All seven assembly boundaries, protocol6, loadout/combat/scoring/loot/reconnect
rules and assets remain unchanged. Revert the scoped change to roll back; no
persistent data or wire migration is involved.

## Acceptance and independent checks

| Criterion | Evidence / expected result / limitation |
|---|---|
| One timely respawn for the intended life | `TV2008_DeadlineCommitsOnce_ProtectionHasInclusiveExpiry`: production Update immediately before/at/after deadline; HP0/Life1 before, HP10/Life2 at, unchanged after; pose observed at new-life publication, ledger retained, empty loadout; protection blocks attack/damage before1s and permits at1s, movement permitted. Existing moving-death tests cover input watermarks, grounded placement, client collision policy and pose convergence. |
| Safe placement and retry | `TV2008_AllBlockedWaitsUntilExactRetry_ThenPublishesOneLife`: all blocked at deadline stays HP0/Life1/no teleport; making one safe cannot activate before retry; at retry exactly Life2/HP10 and proxy convergence. `TV2008_GeometryRejectsFootprintCoverCapsule_AndAcceptsDistanceBoundary`: high marker valid, disabled floor/edge footprint/cover/Player-layer overlap invalid,1.499m rejected and1.5/1.501m accepted. Existing unsafe-marker test also rejects an out-of-arena platform. Policy acceptance remains owner-pending. |
| Stale work / cancellation | `TV2008_StaleCallbackDuringNextDeathCannotReviveOrTeleport`: actual session respawn entry rejects previous expected life during a second death, no revive/pose publication, valid Update positive control succeeds, duplicate rejected. `TV2008_RetainedPendingLifeCannotSpawnBeforeAck_OrAfterReset`: grace/unacked/stale ACK remain dead; current ACK permits one spawn; teardown rejects old runtime. Three new Domain vectors separately cover prior-life callbacks, binding ACK and exact coincident match-end/teardown. Existing reconnect/old-life Command/projectile regressions stay distinct. |

The reflection clock helper is confined to native tests: it drives the existing
monotonic controller clock/Update without yielding between boundary assertions.
Expected values are literals from the profiles and requirements, not outputs of
a second copy of the production algorithm. Native fixtures use real Unity physics,
Mirror serializer/replicas and virtual connections inside one engine; they are
not independent KCP processes or human device observations.

## Baseline and dependency audit

Live GitHub metadata and local `git merge-base --is-ancestor` confirmed each
merged prerequisite in this baseline:

| PR | Merge / integrated commit |
|---|---|
| #9 | `d939568aae110668df5f0114541e4498593b6108` |
| #14 | `24bdf3eddc2975a7a8646f343ca62af0311badec` |
| #21 | `7723ea9b9ff125242215a273208bb758bd4fc807` |
| #23 | `995e6a47931637fdcb1cd9a90a47a5c377f8f46a` |
| #30 | `89f2674fa993ff13e30fcd56cca46cec5333494c` |
| #31 | `49ab265836217886046c3d2a4a1d20c4356d0b96` |
| #37 | `8fba1c127f650615faec4f14b34b16da7552c858` |
| #57 | `4e12e9811bf2f84614968251e6f060c7be236bb6` |
| #62 | `9149ab61f40265046e5d97b238e0de1b15a0e783` |
| #66 | `1ae4d350964d64ad3f54ad390a29da5c220fc3cc` |
| #68 | `ff51f66eb1112f00834058d67da36e8e9d063168` |
| #72 | `1e360daf0f2739f66beec3a2b103a069694ed000` |

#57/#62 require pending offline respawn and current baseline ACK, preserve retained
body/life and reject old bindings/flights. #66 draining disables gameplay/respawn,
room reset cancels runtime. #68 adds angel/presentation lifecycle and scheduled
melee, without transferring respawn authority to clients.

PR #75 remains open at `887ea1ca7bd64a1b8522d0d163aa97dab54ad36f`;
[CI48053148447](https://github.com/tasdus-117/SE2026-T17/actions/runs/48053148447)
completed successfully and its Codex receipt is historical evidence on that head.
Its delayed-melee target-life fix is excluded from this branch. Respawn criteria
are independently testable; full old-life delayed-melee acceptance requires #75
integration and re-verification. No disposable stacked test was needed or run.

#73 Online Hub remains open (latest observed head
`1aee45e893da14ec75f6a10e1b5a312babbad764`); #76 concurrent-LAN-room fallback
merged during verification at `624e41f`. They affect manual UI/setup but do not
supply respawn fixes here. On the selected baseline use one LAN host,
explicit ports for automation, and configure the existing Online directory before
attempting Online mode. #24 remains broader oracle coordination. Closed #26/#27
are prior acceptance records only. PREP-03 predates #68; its old loot pool, club
timing and protocol5 expectations cannot certify this build. No general four-player
happy-path result is substituted for unsafe/stale cases.

## Run commands and evidence

| Run | Actual result / artifact under `TestResults/TV2-008/` |
|---|---|
| Clean baseline focused native | 34/34 passed,0failed/skip; `baseline-clean-play.xml`, `.log`. Original baseline test sources restored for this run. |
| Reproduction / fix native | Before:4pass/1fail (`focused-new.xml`), expectedLife3/actual2. After:5/5pass (`focused-fixed.xml`), exit0. |
| Full native EditMode | 412/412pass,0failed/skip/inconclusive, exit0; `full-edit.xml`, `.log`, `-receipt.json`. |
| Full native PlayMode | 607total,605pass (603project+2vendor),0failed/inconclusive,2existing Input System vendor skips, exit0; `full-play.xml`, `.log`, `-receipt.json`. Both skips reason `Unstable due to 1252825`; no project skips. |
| XML acceptance gates | Edit project floor261 and Play project floor406 pass, no policy/floor changes. |
| Pure Domain runner | 381passed,0failed/skip/inconclusive. This is separate from native412. |
| Compilation / repository gates | Strict7/7 and UNITY_SERVER5/5 compile-only; scaffold/GUID/input pass; config5463/layout7717 assertions pass; XMLvalidator55/55 and buildvalidator30/30; final diff check pass. `strict-final.log`, `server-final.log`, `scaffold.log`, `input.log`, `configuration.log`, `layout.log`, validator logs. |
| Production Windows x64 Mono | Succeeded,0errors/15vendor warnings,114329453bytes; `production-build-receipt.json`, `production-inputs.json`, `production-files.json`; build report/log at `Builds/WindowsStandalone/build-report.json`, `Logs/WindowsStandalone/`. No QA types in production assemblies. |
| Separate QA Windows Mono | Succeeded,0errors/14warnings,184477124bytes; `qa-build-summary.json`, `qa-files.json`, `qa-build.log`. Temporary harness sources removed afterward. |
| Two-process targeted KCP | 14/14checks,27.878s, UTC17:46:34.3775392–17:47:02.2558674 on08-Dec; hostPID14720/clientPID16908, UDP27948. Both exit0, port reusable. `Smoke/result.json`, both frame JSONL/logs, `smoke-timeline.json`. |

Production executable SHA256:
`8060790B33CF3CA520E289BF961094E2ED5473C7FAD5D6148D8489E96055D27B`.
Complete production output-manifest SHA256:
`42876F4E3E72D25BF4EA0E86F8CE620113EDB5B9ACDE419F9FA0860E147B1AF4`.
Executable hash alone does not identify external managed assemblies/data; use the
complete manifest. QA output-manifest SHA256:
`37CE4A0201D515F0A7B8F4ECA52598314C797FFE3A73000206FA0106B6A7615C`.
QA driver SHA256:
`AACDCED5ED971B43B271C6B81CAA6772D321086B29D4D72B7B8417D5B9000096`.

The instrumented run reuses the repository's CombatStandaloneSmoke/MainMenu
Host/Join/Ready/Start flow, with disposable server-only fixture actions for blockers,
environmental lethal damage and the actual `MatchSessionRuntime.TryRespawn`
entry. It does not modify production respawn logic. Both processes stayed HP0
past3s with all markers blocked, then converged to HP10/Life2 after clearance.
During the next death an expectedLife1 callback returned false, left HP0/Life2
and unchanged XZ on both, then the valid current-life retry produced HP10/Life3.
Two environmental deaths retained deathcount2, killcount0 and two feed entries.
First-seen host death→respawn intervals were4.002s and4.500s, late because of the
deliberately unsafe fixture. Sample timestamps are telemetry observations, not
exact deadline proof; exact boundaries are the deterministic native cases.

Topology: shared host authority/host replica plus one independent owning client,
localhost KCP, hidden960x640, real server physics and replica convergence. These
targeted unsafe/stale cases are not four-player, real-window or physical-input QA.
The native teardown/ACK cases are not process-level reconnect certification.

Testing/builds ran on baseline plus the scoped uncommitted patch. Source receipts
name that baseline honestly. `test-inputs.json` and the post-commit parity receipt
tie source/test hashes to the published commit; `build-source-parity.json`
confirms368 runtime/prefab/scene/package files unchanged since production build.
Generated render/settings serialization and Standalone build defaults remain
unstaged and excluded from the PR; their actual diffs/manifests are retained.
No gameplay/physics/profile asset changes are published. Raw logs/builds/personal
records are not committed.

Preserved preparation failures: initial sandbox license exit198; the first
licensed import picked up a test edit calling the wrong method and exited3
before any tests. That fixture call was corrected to `TryBeginRuntimeAttack`,
proposed tests saved separately and clean baseline sources restored for34/34.
The reproduced4/5 failure is separate from those setup failures. A shell wrapper
printed Git newline warnings as PowerShell NativeCommandError records; actual
Editor BuildReport, exit and validators passed. QA receipt's verbose PowerShell
provider metadata is normalized in `qa-build-summary.json`. Python's launcher
exists but no Python runtime is installed, so the optional skill checker could
not run; repository scaffold/GUID validation passed. Unity CLI beta13 reported
latest1.3.0; the user's pinned Editor and repository Windows workflow were used,
without installing/upgrading tools, activating licenses or changing CI.

Run in the TV2-008 worktree. `TestResults/TV2-008/native.ps1` is an ignored local
wrapper recording full absolute arguments, UTC interval, process, exit and source;
it calls the pinned Editor with `-batchmode -nographics -projectPath ... -runTests
-testPlatform ... -testResults ... -logFile ...`, without `-quit` for tests.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV2-008/native.ps1 -Label focused-fixed -Platform PlayMode -Filter TV2008_
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV2-008/native.ps1 -Label full-edit -Platform EditMode
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV2-008/native.ps1 -Label full-play -Platform PlayMode
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Assert-UnityTestResults.ps1 -XmlPath TestResults/TV2-008/full-edit.xml -MinPassedCount 261 -MinProjectPassedCount 261
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Assert-UnityTestResults.ps1 -XmlPath TestResults/TV2-008/full-play.xml -MinPassedCount 408 -MinProjectPassedCount 406
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Run-DomainTests.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Compile-UnityAssemblies.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Compile-ExpressiveServer.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-Scaffold.ps1 -SkipEditorCheck
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-Input.ps1 -SkipCompilation
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-ArenaConfiguration.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-ArenaLayout.ps1 -SkipCompilation
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-AssertUnityTestResults.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-WindowsStandaloneBuild.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV2-008/production-build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV2-008/build-qa.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV2-008/smoke.ps1
git diff --check
```

## Manual Windows gameplay recipe — NOT RUN by a human

1. Launch two matching Windows players from the verified build. MainMenu →
   Multiplayer → LAN Host in A; B joins the host's advertised room/code (raw
   `127.0.0.1` is the compatibility fixture path). Both Ready, Host Start.
   Record source/build identity, port, window/PID and1280x720 or1920x1080.
2. After Countdown/protection, arrange a clear attack lane. Kill B through valid
   server combat. Both HUDs should show HP0, one death/feed entry, a respawn
   countdown/angel presentation, and no movement/attack/pickup while pending.
   Hold input across death: old intent must not replay on the new life.
3. With a safe marker, first eligible Update after3s gives one new life, HP10,
   empty loadout and retained match ledger. Camera/root pose should converge;
   movement works during protection, attack/damage only at or after1s expiry.
4. For unsafe layout use a disposable Editor fixture/build: keep the designated
   floor and add solid Environment-layer cubes (3x4x3) over **every registered
   NetworkStartPosition**, centered at marker X/Z and floor-top+1m. Do not alter
   production assets. Kill B, wait beyond3s: HP0/same life/no teleport remains.
   Disable one cube: no activation before the next0.5s retry; then one safe spawn.
   Also test a marker whose center is inside the floor but footprint crosses its
   edge, an unrelated platform, and a Player-layer overlap. Restore the fixture.
5. Repeat death and inspect stale callback rejection with the targeted native/
   instrumented harness; normal UI cannot manufacture a server callback. During
   dead grace, reconnect must remain pending until current-generation baseline ACK.
   End/reset/leave cancels the old pending work. TV1 owns session confirmation;
   TV3 owns arena/presentation/device observations.
6. Record expected/actual, authoritative timestamps and both views. No human
   result, LAN-across-machines, impairment or four-player certificate is inferred
   from automation. Team retains merge and sign-off.
