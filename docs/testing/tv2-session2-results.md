# TV2-009 / TV2-011 / TV2-012 — Session 2, 13-Dec-2026

**Resumed:** [same-account batch/native/build results and reproduced startup blocker](tv2-session2-resume-results.md).
Licensing now passes on the Hub account; this earlier attempt remains history. Four-peer
acceptance is still blocked because the actual player reaches MainMenu without a network root.

Codex-assisted execution record for Long/TV2, not a transcript or human acceptance.
Scope: brief Sections 3–4 and delivery only. **Acceptance BLOCKED before player launch**;
zero complete rounds, no process reconnect, no new gameplay PASS. Stop before TV2-013.

## Pinned inputs and live delta

| Input | Exact revision / result |
|---|---|
| Source, oracle and harness | `698abd04a2aa54aa5e9b6ed06d7e096d772b39eb`, [draft PR #91](https://github.com/tasdus-117/SE2026-T17/pull/91), still open/unmerged at build attempt |
| Source base | `9b41173ec0607adaad5018a418435592b9f675ed` |
| Fetched origin/main | `c821aacba5d6c19047d6bfcab2fa2f071f2cddd3`, merged [#92](https://github.com/tasdus-117/SE2026-T17/pull/92) |
| New main changes | Documentation only: 16 files, including AGENTS, test plan, protocol and oracle baseline notice. No Assets/Packages/ProjectSettings/tools/.github delta. PR #92 confirms five islands, sprint and gamev7; its notice does not change the active independent P01–P23 expectations in PR #91 |
| Editor / peers | Unity6000.6.8f1 (`237b6593792b`), intended Windows x64 Mono/Mirror-KCP, game admission/reconnect7; Directory REST5 separate |
| Build instrumentation identity | `a4dd67e95ee41fbf8265bb1fa21b24a3dd819ff4973636812d80e39d75f3b70a` (build script's canonical tool/oracle hash; runner files separately hashed in `pins.json`) |
| Executable / data / matching builds | **NONE produced**. Binary hash, content hash and build ID unavailable; no production artifact substituted for the instrumented player |

Live linked PRs #13/#39/#72/#75/#79/#88/#90 remain merged. #20/#24/#40/#41/#70/#71/#74/#77/#78
remain open; #26/#27 remain closed historical records, not acceptance for this candidate.
No TV1/TV3 response to Session 1 confirmation requests was present in the fetched issue comments.
The existing PR #91 scope is reused for this associated acceptance/blocker report; no duplicate issue/PR.

Active config retained from [oracle](tv2-four-player-oracle.md): HP10; unarmedD1/C1/R1.8;
SlipperD2/C.45/R1.35/windup.08/12uses; BroomD2/C.95/R2.4/windup.20/12uses;
FishGunD1/C1/R30/speed24/12rounds. Countdown3/match180/kill5/respawn3/protection1/retry.5/
postmatch10/grace15 seconds; safe separation1.5m Euclidean3D/slot-first. Sprint movement
threshold magnitude.5, speed1.6/jump-height1.35/throw1.5. H100/D25 is design/Configure-seam scope.
`pins.json` records source Git tree/blob IDs and file SHA256s, including prefab, profiles,
lifecycle config, protocol, packages, editor and all eight harness source files plus oracle.

## Actual attempts and reused verification

Working directory: `C:/Long/3D_arena_game/SE2026-T17/.tv2-010`.
Evidence root **E**: `TestResults/TV2-Session2/` in that worktree (ignored, not committed).

1. `git fetch origin` failed sandbox write access to FETCH_HEAD. Approved retry succeeded;
   recorded main delta above. Read live PR/issue metadata and PR #91 review/CI status.
2. `powershell -NoProfile -ExecutionPolicy Bypass -File tools/Build-FourPlayerHarness.ps1
   -SourceCommit 698abd04a2aa54aa5e9b6ed06d7e096d772b39eb` exported the exact product snapshot
   to `TestResults/FourPlayerHarness/ValidationProject`, injected only the existing QA scripts
   and build identity, and invoked the pinned Editor. Expected a validated executable/data
   manifest; actual Editor **exit198**, no player/BuildReport. Wrapper exit1.
   `E/build-attempt.txt`, `E/build-sandbox-license198.log` preserve the failure.
3. Approved out-of-sandbox retry used the SAME exported project and pinned Editor directly,
   with `SMALL_ARENA_FOUR_PLAYER_BUILD=1`, `-quit -batchmode -nographics -silent-crashes
   -buildTarget StandaloneWindows64 -projectPath <validation-project>
   -executeMethod SmallArena.Tools.FourPlayerBuild.Build -logFile <E/build-escalated.log>`.
   Actual **exit198** again. Log: `com.unity.editor.headless` not found, zero matching
   entitlements, `No valid Unity Editor license found`. This is an environment/build blocker,
   not a reproduced TV2 gameplay failure. No license activation, login or settings change.

`E/commands.txt` contains commands and results, `E/build-escalated-pid.txt` the actual build
worker PID, `E/process-audit.json` the post-exit observation, `E/export-parity.json` the exported
tracked input comparison, `E/pins.json` the input manifest, `E/main-delta.txt` and
`E/main-relevant-docs.diff` the reopened documentation audit. `E/evidence-sha256.json` hashes evidence.
There is no acceptance PID/UDP port, player log, XML, telemetry stream or combat journal this session.
Expected future run artifacts are `TestResults/FourPlayerHarness/Runs/<run-id>/`:
`summary.json`, `player-*.log`, `stream-*-*.jsonl`, `observed-*.jsonl`, `combat-*.jsonl`,
commands and archived build/runner sources. These paths are a recipe, **not produced evidence**.

Session 1 checks are reused because their inputs are unchanged; they were not rerun here:
Domain393/393, harness67/67, config5535, scaffold/links/diff and validator55/55+30/30.
Local XML/log remains `TestResults/Domain/results.xml`/`results.log`, harness log
`TestResults/TV2-010/harness-regression.log`, config `TestResults/ArenaConfiguration/results.json`.
[CI48983380489](https://github.com/tasdus-117/SE2026-T17/actions/runs/48983380489) live status
reconfirmed completed/success. Session 1 read actual validator/build logs: Edit502/502;
Play702pass (700project+2vendor),2vendor skips,0fail; WindowsMono0errors/15warnings/114736497bytes.
CI merge `88d9f48895b7a36546646ef0c0a0f10ef5cbdfd2` and source have equal tree
`f6c78c92ed60391796fa32eb9c1d13403fbbbf87`. Raw XML/player artifacts were not downloaded in
Session 1 and are not locally certified here. Excerpt: `TestResults/TV2-010/ci-verified-excerpt.txt`.
No new full native runs are justified on unchanged gameplay/tests; the license also blocks them.
The CLI update check failed network/socket access and reported beta13→1.3.0 available;
no update installed and the repository's existing build script was used.

## Scenario results: expected versus actual

All process rows below are **BLOCKED / NOT RUN**: matching instrumented build unavailable.
Topology is explicitly intended, never claimed exercised. No timings/sample gaps can be measured.

| Scenario / FR/AC/TC and oracle | Intended topology and independent expected result | Actual / evidence |
|---|---|---|
| TV2-009/011, rounds1–3: 201/203–208, P01–P15 | One Windows listen Host + three independent clients, localhost KCP; same executable/data. Ready/Start; each round host K5/D0/actualDamage50, victim K0/D5/damage0, idle actors zero; one credit/feed per life, respawn HP10/newLife/base1; exact standings on all4views; Ended freeze → Lobby → fresh scores/feed/Ready/loadout | 0/3 rounds; no game processes/port. E build failure logs. No gameplay actual outcome |
| Once-per-life/respawn/environment: 205/206, P11/P12/P22 | Same four peers; duplicate lethal callback cannot add credit/feed. Gap fall belowY=-5 gives one death, no kill credited to previous attacker, previous actual damage retained; safe respawn once after3s/protection1 | Not exercised; ordinary H does not force environment fall; separate scenario still needed |
| Terminal/rematch/teardown: 207/208, P13–P15 | Three terminal views per client plus host match literals; after third round fourth partial round tests client leave then host leave; MainMenu/no identities/listeners/owned survivors/UDP reusable | Not exercised. Editor worker exit is not socket/player teardown evidence |
| Separate timeout/tie: 207/208, P18/O15 | Fresh four-peer no-combat round,180s: all K/D/damage0 → ranks slots0,1,2,3; slot0 wins (not Draw); freeze/no late damage then Lobby/reset. Separate nonzero tie fixture A K2/D1/dmg21, B K2/D1/dmg20, C K2/D2/dmg30, D K1/D0/dmg40 → A,B,C,D | Not exercised; H has no timeout/tie mode. No shortened production deadline or altered assertions |
| TV2-012 retained target: 204/205/208, P08/P16/P17 | Same build, distinct localhost process scenario. Legitimate transport drop while thrown weapon/bullet in flight, resume within15s via retained credentials and normal baseline ACK. Same participant/body/life/score/resources/deadlines; valid flight impact once, one elimination/credit; current-life respawn; pre-ACK lock then fresh movement/attack works | Not exercised; H has no drop/resume command. Voluntary leave or killing a process that loses RAM-only credentials would not establish legitimate retained reconnect |
| TV2-012 old attacker binding/negative gates | Existing native suites cover wrong protocol/token, pending ACK, old generation/life, stale callback, attacker reconnect in flight and fresh valid control | Reuse Session 1 CI at stated scope; not a new process or impairment result |
| Sprint/geometry/HUD: 202/206/208, P19–P23 | Server walk5/sprint8, no idle/subthreshold sprint, jump1.2→1.62, throw10→15; Shift/focus neutral restore; actual five-island slope/gap/edge support; hit/respawn/HUD/camera feedback | No observable player outcome; all NOT VERIFIED. No screenshot, physical input or visual PASS |
| LAN/multiple PCs, authenticated dedicated/Online, controlled impairment | Only use supported TV1 topology/profile, record server/client hashes and latency/loss settings | NOT RUN: no multi-PC topology/profile used. Local intended topology supplies no WAN/LAN certificate |

Resume command after a successful fresh build/manifest validation, **not executed this session**:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Invoke-FourPlayerHarness.ps1 `
  -ExpectedCommit 698abd04a2aa54aa5e9b6ed06d7e096d772b39eb -Rounds 3
```

Before interpreting a run, validate the existing fixture against actual terrain. Bridge still
uses global `FloorCollider.bounds.max.y + 1.04` and an AABB grid for pickup/combat placement;
support/ground clearance on five islands is NOT VERIFIED (Session 1 finding retained).
Do not flatten terrain, disable obstacles or weaken expected literals. Separate process
timeout/reconnect/environment/sprint scenarios need supported automation or an operator;
normal H is not their substitute. Report full-stream and consumer sample gaps separately;
target10Hz is not evidence, journals establish combat ordering only, and exact respawn/loot
boundaries remain native/server-time checks.

Existing negative/edge routes retained: `MatchScoringAndRankingTests` covers actual overkill,
duplicate elimination, environment credit, full ties/timeout/inclusive deadline and ledger reset;
`NetworkRetainedReconnectTests` covers retention/ACK/proof/version; `NetworkCombatBallisticsTests`
has `TargetReconnectDuringThrowRestoresFlightAndAttributesOneElimination`,
`AttackerReconnectDuringThrowDoesNotReauthorizeOldGenerationImpact`,
`ReconnectBaselineKeepsWeaponAmmoAndFencesFireUntilExactAck` and protection/pending Broom;
movement/input and TV2008 suites cover stale binding/life/neutral/retry cancellation.
These are source/Session 1 CI coverage, not independent Windows process observations.

## Delivery and owner checks

Only documentation changed after the pinned build attempts; runtime, config, harness and oracle
remain byte-identical to the pinned source. Final documentation commit/CI/review receipts and
issue comment links are recorded in local TASKS and PR #91 conversation after publication.
Session 1 Codex receipt applies only to `698abd0`; request a new review for the final docs head.
Keep #24 open and #26/#27 historical; no team acceptance or TV2 task DONE inferred.

- Environment prerequisite: restore a valid local Unity6000.6.8f1 Editor entitlement, then rebuild
  matching instrumented peers and verify native XML/BuildReport/manifests. Build/license logs retained.
- TV1 @xzviett: terrain-aware fixture/measurability, session/baseline ACK/reconnect path,
  actual topology/logs/teardown verdict and any supported LAN/impairment profile.
- TV3 @tasdus-117: same-build 1280×720 and1920×1080 Shift/focus/pause/restoration, camera/occlusion,
  slope/edge marker support, hit/angel/respawn feedback, terminal standings/rematch HUD. No owner evidence received.

TV2-009/011/012 execution remains blocked, implementation integrated, team acceptance pending.
No confirmed TV2 regression to fix/retest. TV2-013 final handoff and #71 optional work not entered.
