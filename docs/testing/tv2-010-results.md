# TV2-010 / Sections 0–2 verification — 12-Dec-2026

Session 2 (Sections 3–4 only): [build attempts, pinned inputs and scenario status](tv2-session2-results.md).
Both fresh instrumented-build attempts exited198; no four-player acceptance run is claimed.

Codex-assisted source/expectation audit for Long (TV2); not human approval or a four-player run.
Base/source: `9b41173ec0607adaad5018a418435592b9f675ed`, Unity6000.6.8f1,
Windows x64 Mono, Mirror/KCP. Branch `feature/TV2-010-current-oracle`, isolated worktree
`C:/Long/3D_arena_game/SE2026-T17/.tv2-010`. Existing changes/worktrees preserved.
Only oracle and PowerShell tooling/tests changed; product source/assets/configuration unchanged.
The final pushed head and live PR/review/CI status are recorded in local TASKS.md and the linked issues.

## Deliverable and current status

[Active oracle](tv2-four-player-oracle.md) preserves PREP-03/M3 as dated history and supplies
P01–P23 with source, literal expected server/client outcomes, FR/AC/TC/O traceability and
native/harness/separate-process/window coverage. It covers current Slipper/Broom/FishGun,
sprint threshold/multipliers/reset, five islands, scoring, respawn and reconnect v7.
Runner now expects three initial kinds, excludes all three from renewal interval checks,
and requires telemetry game protocol7. Build label identifies TV2-010/v7. Five new regression
checks reject the obsolete two-kind pool, duplicated kind, dropped substitute and absent worker,
and accept the actual initial pool. No production tuning or pending policy was changed.

| Task / criteria | Implementation integrated at base | Automated verification this session | Team acceptance |
|---|---|---|---|
| TV2-010 / FR/AC/TC-202–209, P01–P23 | Runtime dependencies present; oracle/tooling delivered for review in this PR | PASS Domain393, harness67, configuration5535; native/import/build blocked below | Pending TV1 measurability/fixture review and TV3 visible-outcome review under #24 |
| TV2-003 / FR/AC/TC-202, P21/P23 | #13 merged; current v7 source retains receipt-time contract | PASS static source audit and existing-suite mapping; native movement execution BLOCKED | #40 remains open for current owner confirmation and real input restoration |
| TV2-008 / FR/AC/TC-206/208, P11/P22 | #79 merged; retry cleanup present | PASS source audit; existing TV2008 flat edge/blocked/retry/protection coverage identified; fresh Unity execution BLOCKED | #78 policy/lifecycle/actual island marker and visible respawn pending |

Live GitHub audit: #13/#39/#72/#75/#79/#88/#90 merged; no open matching PR existed at start.
#20/#24/#40/#41/#70/#71/#74/#77/#78 open; #26/#27 closed by owner-confirmed completion
record dated07-Dec (not a fresh agent run). Their old results do not certify this source.
Base [CI48823499472](https://github.com/tasdus-117/SE2026-T17/actions/runs/48823499472)
is completed/success on the exact base; it is distinct from this branch's local results and PR CI.
Historical #88 Codex review failed due quota on an older head; do not call that a final-head receipt.

## Commands, evidence and limits

Commands run from the isolated worktree using Windows PowerShell5.1 and
`powershell -NoProfile -ExecutionPolicy Bypass -File tools/<script>` unless shown otherwise.
Results are on the base production tree plus this PR's tooling/docs; all runtime inputs remain
identical to the base. Raw outputs remain ignored under `TestResults/`, not committed.

| Result | Check / command | Evidence / expected versus actual |
|---|---|---|
| PASS | `Run-DomainTests.ps1` | `TestResults/Domain/results.xml`, `results.log`:393 passed,0failed/skipped/inconclusive,12954asserts. Includes current sprint threshold, terrain/gaps, loadout, death, scoring, reconnect logic. This custom pure-C# runner is not native Unity EditMode |
| PASS | `Test-InvokeFourPlayerHarness.ps1` | `TestResults/TV2-010/harness-regression.log`:67/67, including five new initial-pool cases and existing real Windows process-job watchdog/cleanup checks. Earlier unchanged suite62/62 retained in session output |
| PASS | `Verify-Scaffold.ps1` | Seven project asmdefs, acyclic graph,1671asset/folder metadata pairs, unique GUIDs, scene routing, package closure and six required docs |
| PASS | `Verify-ArenaConfiguration.ps1` | `TestResults/ArenaConfiguration/results.json`:5535 assertions; saved YAML/settings/collision matrix, configuration probe compile only |
| PASS | `Build-WindowsStandalone.ps1 -ValidateOnly` | Pinned Editor/module/build entry/scene preflight passes. Scene order Bootstrap/AuthMenu/MainMenu/Arena_MVP. No executable or BuildReport produced |
| PASS | `Test-AssertUnityTestResults.ps1`, `Test-WindowsStandaloneBuild.ps1` | Validator regressions55/55 and30/30; fixture reports, not native gameplay or product-build results |
| PASS | Relative-link audit and `git diff --check` | All14relative file links in active oracle/report resolve; no whitespace errors. Historical text preserved |
| BLOCKED | `Verify-Input.ps1` / strict compilation | Saved-asset/adapter assertions50 and46declared cases printed, then compilation stopped at missing `Mirror.Components` after Domain/Protocol. Successful licensed import required. No full input/7-assembly compile PASS claimed |
| BLOCKED | `Verify-ArenaLayout.ps1 -SkipCompilation` | `Library/PackageCache` absent in fresh unimported worktree. No layout PASS claimed |
| BLOCKED | Native Unity EditMode | First sandbox launch and escalated retry both exit198: no valid local Editor headless entitlement; no result XML. Logs `TestResults/TV2-010/editmode-sandbox-license198.log`, `editmode.log`. No activation/credential change attempted |
| BLOCKED | Native PlayMode; production/instrumented player build | Not launched after confirmed license failure; same Editor/license prerequisite. No new binary, content manifest or build ID exists |
| NOT RUN | Four-player3rounds; separate reconnect/timeout/sloped spawn; W device/window checks | Deliberate Sections0–2 stop. No PIDs/port/sample gaps/combat journal for an acceptance run; no LAN/impairment claim |

The attempted native command was the pinned Editor's `Unity.exe -batchmode -nographics
-silent-crashes -projectPath <isolated-worktree> -runTests -testPlatform EditMode
-testResults <worktree>/TestResults/TV2-010/editmode-results.xml -logFile
<worktree>/TestResults/TV2-010/editmode.log`. The first resolver invocation was blocked by
PowerShell execution policy before launching Unity; process-scope Bypass recovered that
invocation, after which both actual launches failed licensing. None ran tests.

## Verified contracts and remaining decisions

#40: Current `NetworkMovement.CmdSubmitMovement` has Mirror owner authority and binding gate;
`ServerPlayerMovement.ReceiveInput` checks enabled actor, `AcceptsBinding`, `CanAct`, newer serial,
current life and finite/clamped intent, then stores server receipt time. ClearIntent clears sprint,
move/freshness/pending jump/vertical, retains watermarks. Therefore a previously unseen newer
same-life/current-binding packet arriving after temporary restoration can work, including its
grounded jump edge. No send timestamp/revoke epoch exists. This agrees with
[TV1's conclusion](https://github.com/tasdus-117/SE2026-T17/issues/40#issuecomment-7238936048).
Client Shift and all gameplay controls require neutral release after focus/menu/lifecycle loss;
existing `PlayerInputHandlerTests` have positive release/repress controls. This session confirms
source behavior, not a new native/device observation. Viet confirms continued protocol suitability;
Tu confirms held Shift/release/restoration on the same Session2 build. A stricter in-flight fence
remains a separate protocol decision, not an unapproved patch.

#78: `BeginSession`1.5m; `TrySpawnPosition` Euclidean3D and slot-first cyclic candidates;
designated floor normal≥0.7, AABB capsule footprint, capsule Environment/Player clearance,
blocked retry0.5s, teleport-before-new-life and consumed retry removal are present. Existing
TV2008 tests explicitly cover1.499/1.5/1.501m, full footprint at a flat edge, cover/player capsule,
all blocked→clear→single publication, old-life callback, protection1s and baseline ACK cancellation.
They do not prove every curved edge or slope on #88's islands. Center floor ray plus AABB
footprint is not a complete curved support guarantee. Viet owns retry/lifecycle/ACK review;
Tu owns actual marker support/geometry and angel/HUD/input in real windows. Historical5m
horizontal/max-nearest/stable-index versus active1.5m3D/slot-first remains **pending team policy**.
Loot2.5m horizontal/maximin is a separate rule. No policy retuning performed.

## Session 2 source and configuration

Use the **final pushed head of this PR** (exact SHA in TASKS.md/#24), not local main or old worktrees.
Product tree is base9b41173; use final revised tools/oracle from that same head. Resolve the local
Unity6000.6.8f1 license, import this worktree, rerun native EditMode/PlayMode, strict/input/layout
gates and production build; inspect actual XML/BuildReport before acceptance. Build fresh isolated
instrumentation with `tools/Build-FourPlayerHarness.ps1 -SourceCommit <final-SHA>`.
Keep prefab ranged enabled; HP10, current profiles, countdown3/match180/target5/respawn3/
protection1/retry0.5/postmatch10, five-island layout and gamev7. Directory RESTv5 is separate.
Pin executable/data/tooling/oracle hashes for all peers. Never edit sidecar to accept old binaries.

Before running, TV1/TV3 must check `FourPlayerHarnessBridge.AtPickup/Arrange` terrain support:
it still uses global floor bounds height/grid from the earlier flat arena. Unsafe fixture setup
must fail and be repaired in instrumentation, without disabling cover or changing gameplay.
This specific limitation remains NOT VERIFIED; this PR does not claim the harness is acceptance-ready.
Then use refreshed P01–P23 and record which H/S/N/W cases actually execute. Broom combat,
sprint jump/throw in process, actual reconnect, timeout/tie and sloped/edge spawn need their mapped
separate checks. Record real sample gaps and combat journal ordering per oracle; exact timing
still needs native/server event evidence. Stop point this session is before any four-player launch.
