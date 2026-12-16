# TV2 Session 2 resumed — 13-Dec-2026

Latest attempt: [17-Dec current-main startup and expected rules](tv2-session2-20261217.md).
The records below certify only their original inputs; current main uses staged gameplay and v11.

Codex-assisted results for Long/TV2; Sections 3–4 and delivery only. Not human acceptance.
This supersedes the licensing blocker in [the first attempt](tv2-session2-results.md).
**Batch licensing now works. Native suites/builds pass, but actual standalone startup loses
the production network root before hosting. Four-player acceptance remains blocked.**
No TV2-013 final handoff, merge, issue closure or owner approval.

Post-review runner correction: the timeout wait has its own190s watchdog and validates the
literal180s using same-session authoritative initial/terminal clock samples with explicit.75s
observation tolerance. Reconnect requires the server's original binding disconnected/not-ready,
same healthy body/life and matching projectile still in flight; an already observed impact
makes ordering **INCONCLUSIVE**, never a pass. Fourteen new regressions bring the harness
suite to **87/87pass** (`harness-review-fixes.log`). The modes remain process-unvalidated
because the independently reproduced missing-root startup still blocks them.

## Source, account and builds

Worktree `C:/Long/3D_arena_game/SE2026-T17/.tv2-010`; Unity6000.6.8f1/237b6593792b,
Windows x64 Mono/Mirror-KCP, game protocol7, Directory REST5 separate. Sandbox `whoami`
is `EMLONG\codexsandboxoffline`; approved outside-sandbox invocation confirmed **`EMLONG\hoang`**.
`Unity.exe -batchmode -quit -nographics -silent-crashes -projectPath <.tv2-010> -logFile <E/batchmode.log>`
completed **exit0**, resolved entitlement details and finished asset import. No license activation,
return, account switch or credential handling performed. No fresh exit198 on the host account.

Latest fetched main remains `c821aacba5d6c19047d6bfcab2fa2f071f2cddd3`; #92 is still the only
post-Session1 main delta, documentation only. Oracle remains the active PR91 version originating
at `698abd04a2aa54aa5e9b6ed06d7e096d772b39eb`; PR91 is unmerged. Product source, packages,
auth/transport, terrain and gameplay tuning have not been patched.

| Artifact / revision | Actual identity |
|---|---|
| Terrain/scenario tooling + first process source | `631a8fb806368b08a1082048af538e85b5ae3931` |
| Diagnostic player source/tooling | `73484bf7013685c0805e6c937eeafd80b7300506` (adds entry prerequisites; corrects deprecated discovery overload) |
| QA build1 tooling / full content | `afa6df5161e31b958d8afb7ad9d6497ccf557114292f38439d3e797918cc6d20` / `af320b8701ccc2955349672f9f981289b715a81c4b53a3c54a209f3ac1c4f81a` |
| Final diagnostic QA tooling / full content | `66ad2c941ed3912588092505c000edbf545390cde86555f365bfceb6eaab1144` / `65b7d956194a23c09cae7649d9dbc0288accdacd5ba57e75f7fe8e1dd7bbbb42` |
| QA executable SHA256 | `8060790B33CF3CA520E289BF961094E2ED5473C7FAD5D6148D8489E96055D27B`; shared Unity executable alone does not identify managed code/data |
| Production build | Source gameplay at631a8fb, same product Git tree as73484bf;0errors/15warnings/114737779bytes. Full manifest file SHA256 `8C7C8B72239EEB8DE3B870105215583003322CC96A46E868AD483BF560DFA8E4` |
| QA build1 / diagnostic | Both validated0errors/15warnings;114761751 /114762263bytes. Separate player data from production |
| Current build locations | Production `Builds/WindowsStandalone/`; diagnostic QA `TestResults/FourPlayerHarness/ValidationProject-Resume631a8fb/Builds/WindowsStandalone/` |

The earlier QA build output was replaced by the diagnostic rebuild in the SAME QA directory;
its original sidecar/source snapshots remain in its run folder, not a retained binary archive.
Final runner also corrects summary topology reporting: intended1Host+3clients is not an
established topology until all four peers actually join. Runner hashes are archived per run;
the final reporting-only runner correction postdates these two failed attempts.

Config unchanged: HP10; SlipperD2/C.45/R1.35/windup.08/12uses;
BroomD2/C.95/R2.4/windup.20/12uses; FishGunD1/C1/R30/speed24/12rounds;
countdown3/match180/kill5/respawn3/protection1/retry.5/postmatch10/grace15;
safe1.5m Euclidean3D/slot-first; sprint threshold.5, speed1.6/jump-height1.35/throw1.5.
H100/D25 stays design/Configure-seam scope. No policy change.

## Terrain fixture and native verification

The previous bridge used `floor.bounds.max.y+1.04` and a global7×7 grid. A native probe on
the actual `ArenaTerrainSurface.BuildMesh()` found **31/49 legacy points over void and the
remaining18 floating above the local floor**; global floor top0.7904751. This is a confirmed
test-fixture defect, not a gameplay terrain regression.

Test-only bridge now raycasts the actual designated floor at nine capsule footprint points,
checks slope/height spread, actual scaled capsule clearance and participants, and checks the
combat corridor along the mesh. Pickup is grounded and must stay within the real1.5m radius.
It never flattens terrain, disables cover or bypasses combat/readiness/ownership gates.
Four native tests passed: unsupported legacy grid, support on all islands, gap/corner rejection,
obstacle/player blocked→clear. Supported test candidates: Meadow154, TwinHills32, Crater68,
Ridge58, Plateau70. These are test mesh samples, not certification of every authored spawn marker.

| Verification | Actual result / evidence under E |
|---|---|
| Focused actual-mesh native PlayMode |4/4pass,exit0; `terrain-tests.xml`, `terrain-tests.log` (includes literal probe output) |
| Full native EditMode |502/502pass,0fail/skip,exit0; `EditMode-full.xml`, `EditMode-full.log` |
| Full native PlayMode |708total/706pass =704project (including4QA tests)+2vendor;2existing vendor skips,0fail/inconclusive,exit0; `PlayMode-full.xml`, `PlayMode-full.log` |
| XML gates | Edit minimum502/project502; Play706/project704/maxvendor2 pass; no project Ignore/skip introduced |
| Harness regressions |73/73pass, including6new timeout/tie negative checks; `harness-regression-final.log` |
| Scaffold / strict / config / layout |7asmdefs,1674metadata pairs during temporary injection; strict7/7; config report and layout7914 assertions pass. `Verify-*.ps1.log`, `Compile-UnityAssemblies.ps1.log` |
| Production build |BuildReport/output validator pass; Mono.Cecil confirms no FourPlayer/Verification types in production Client/Networking. `production-build.log`, `production-build-report.json`, `production-output-manifest.json` |
| QA builds |BuildReport/output/executable/data sidecar validated on both631a8fb and73484bf; native runtime source unchanged, tooling differs as above |

Native runs temporarily copied the bridge (file-local QA define) into Networking and the
tooling tests into the existing PlayMode assembly. Both copies and their metas were removed
before production build; no additional asmdef or verification type is shipped. Full native
runs preceded the entryProbe-only addition; final diagnostic player compilation passed the
same warning gate. No repeated native gameplay run is claimed for an unchanged product tree.
Unity import/build generated six settings changes; preserved separately and excluded from commits.

## Actual process attempts and reproduced startup blocker

| Run / source / requested scenario | Actual topology, commands and outcome |
|---|---|
| `91457e91ee9341989b717c8d6b8d7d09` /631a8fb /ThreeRounds3 | Only worker0 PID21652 launched; intended UDP63090. MainMenu reached, but no MENU_ENTRY/hosting. 90.2236567s timeout;0/3rounds. Owned process stopped by job cleanup, no survivors, UDP reusable; not four clean exits |
| `80b7eb7a205d4f59aa7d7de7f1330eb8` /73484bf /startup diagnostic | Only worker0 PID23316; intended UDP49840. Short10s step watchdog,60s overall;10.1703719s total. `entryProbe="singleton=False;roots=;menu=True;hub=True"` in MainMenu, connected=false/server=false.0rounds; cleanuptrue/UDP reusable |

The historical summary `Topology` string in these runs describes the intended setup, **not
four observed peers**. No Host listener or clients were established. Both run folders retain
`summary.json`, exact worker arguments/PIDs, `build-identity.json`, build/runner source archives,
`player-0.log`, stderr/stdout, `stream-0-*.jsonl`, `observed-0.jsonl`, `events-0.jsonl`.
There are no match combat journals, baseline/score snapshots or terminal standings to certify.
Snapshot `now` stayed0 before networking; those records do not measure10Hz or meaningful
server-clock sample gaps. No timing/latency conclusion is drawn.

**Reproduction:** use the validated QA73484bf player, default Bootstrap first scene, no explicit
legacy arena role, headless args shown by the runner. It automatically routes to MainMenu.
UI controllers exist, but zero `ArenaNetworkManager` components (including inactive) and no
singleton remain. The harness waits for the production manager before invoking HostButton;
it cannot establish a lobby. The diagnostic repeats the original observed symptom.

Relevant source for TV1 investigation: `AuthMenuController.RouteBootstrap` destroys the debug
Bootstrap root then directly loads MainMenu for headless; `ArenaNetworkManager.Awake` rejects
a duplicate while an existing persistent root remains. These are investigation leads, **not
a proven ordering root cause**. Normal graphical AuthMenu/login/Guest behavior was not tested
by this headless run. No session/transport patch or test-only scene reload workaround applied.

## Scenario verdicts and owner checks

| Task / FR/AC/TC / oracle | Expected | Actual resumed result |
|---|---|---|
| TV2-009/011 /201,203–208/P01–P15 |1listenHost+3clients,3complete rounds; hostK5/actualDamage50, victimD5, one credit/life; healthy new-life respawn; exact4view standings; Ended→Lobby/reset and leave/teardown | **BLOCKED**, two startup attempts,0/3rounds; no gameplay actuals. Process-job cleanup alone passed |
| Separate timeout/tie /207/P18 |Unchanged180s no-combat round; allzero ranks slots0,1,2,3; slot0winner/notDraw; no late mutation | **NOT RUN**, upstream startup blocker. Tool mode added and73regressions pass; native tie/deadline coverage passed in full suite. Mixed nonzero tie remains native-only |
| TV2-012 /204/205/208/P08/P16/P17 |Transport drop while projectile in flight, legitimate retained proof≤15s, matching ACK/commit; same body/life/resources; one impact/credit; current-life respawn/fresh input | **NOT RUN**, upstream startup blocker. Mode prepared, not process-validated; no reconnect certificate |
| Sprint/environment /202/205/206/P19–P23 |Actual walk/sprint pose, real gap fall and one environmental death/respawn | **NOT RUN** in player. Native geometry/physics/Shift/sprint/lifecycle coverage passed; real-key/window behavior not inferred |
| HUD/camera/hit/angel/respawn/input |Same-build1280×720 and1920×1080 visible outcomes/neutral restoration | **NOT VERIFIED**; graphicsNull, no window/screenshot/device evidence |
| Multi-PC/LAN/Online/dedicated/latency-loss |Explicit actual topology/profile and owner verdict | **NOT RUN**, no supported team topology/profile exercised |

TV1 @xzviett owns the missing-root startup/lifecycle investigation, matching supported process
entry and ACK/reconnect/topology/teardown verdict. TV3 @tasdus-117 owns same-build physical
Shift/focus/pause/restoration, actual slope/edge markers and camera/occlusion/HUD feedback.
Keep #24 open, #26/#27 historical, and policy40/78 pending. No owner approval supplied.

## Evidence and delivery

**E** = `C:/Long/3D_arena_game/SE2026-T17/.tv2-010/TestResults/TV2-Session2/Resume-20261213-014359/`.
Commands/account/attempt log: `commands.txt`, `account.txt`, `batchmode-args.txt`,
`batchmode-pid.txt`, `batchmode-result.txt`, `batchmode.log`; native XML/logs/build reports as above.
Original licensing logs remain in parent `TestResults/TV2-Session2/` and are superseded, not removed.
Run folders are under `TestResults/FourPlayerHarness/Runs/` with the two exact IDs above.
Final manifests/source parity/GitHub readback and local records are linked from local TASKS/PR91.
Raw logs, caches, test copies, binaries and personal records remain outside Git.

Other preserved attempts: original validation directory lock rejected before launch (left
untouched; fresh copy used); package stylesheet DirectoryNotFound during initial deep-path import
did not prevent QA BuildReport/output success; diagnostic6082c1d initially failed the project
warning validator (deprecated Unity discovery overload,17warnings), corrected73484bf validates
15vendor warnings. A premature diagnostic invocation rejected the absent identity before any
process launched. First new timeout test setup omitted feedCount on a fixture object; corrected
setup reran73/73, original failure log retained. None is a gameplay PASS or hidden regression.

Resume once TV1 supplies a supported/fixed startup: freshly pin/build the reviewed source and
run `Invoke-FourPlayerHarness.ps1 -ExpectedCommit <matchingSHA> -Rounds 3 -Scenario ThreeRounds`,
then separate `TimeoutTie -StepTimeoutSeconds180`, `Reconnect`, `SprintEnvironment`, all using
the matching `-Player` path. Separate modes are prepared but unvalidated in actual gameplay;
investigate any fixture/measurement failure without weakening production rules.
