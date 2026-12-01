# TV3 source review — 27-Nov-2026

The [01-Dec source follow-up](#source-follow-up--01-dec-2026) reviews the current
merged candidate and supersedes only current-status questions, not historical evidence.

Agent-assisted review for TV3 @tasdus-117. Recommendation: **needs more evidence**
for final acceptance. This is source review, not a human PR approval, runtime
certification or rollout decision. No production changes, merge or cherry-pick.

## Reviewed identities

| Tracker | Reviewed revision | Scope |
|---|---|---|
| #40 / #13 | `1bc4e4a90900255e080f6c3ec65f9fd99dc12b2c` and merged `89f2674fa993ff13e30fcd56cca46cec5333494c` | No script diff between these revisions; #13 is merged, superseding open/draft wording in #40 |
| #20/#24 / #30 | `d34ecfae1bed68a7552c381e2b1f9504b92a7eb1` and merged `89f2674fa993ff13e30fcd56cca46cec5333494c` | Current audit/oracle preserved; historical text retains its dated scope; movement report differs after integration |
| #41 / #39 | `78130ba39c503476f91845df200ef6020966c7d9` | Fetched current open head; review diff against its own base `74a6c56f8e9baeddfa2ef11273b2bf5f21cf9837`, not a reverse diff removing merged movement/contracts |

## Movement / #40

`PlayerController.Update` submits world XZ intent and jump edges, with network
physics confined to server. `ServerPlayerMovement.ClearIntent` zeros move,
vertical velocity, pending jump, freshness and receipt time while retaining
sequence/jump watermarks. Disable, server stop, lost CharacterController and
CanAct revocation reach it. ReceiveInput rejects disabled/old sequence/wrong
life/non-finite input; jump edges are consumed airborne, not queued for landing.
FixedUpdate uses server delta, configured capped speed and receipt freshness.
`PlayerInputHandler` clears edges and raises GameplayInvalidated on focus,
pause/menu/disable/lifecycle changes; Value movement may perform its normal
initial held-state check on re-enable, as documented in source.

Existing tests cover restored fresh sequence, revoked jump, counter wrap,
grounded/airborne jump and replica authority. Source inspection found no new
TV3 defect requiring a production patch. Real held movement/jump through focus,
pause, disable, death/respawn and rematch remains unverified in this review.
Do not call #13 merge a reviewer approval. Original HP9/HP10 CI failure and
#42/#43 follow-ups remain separate; an unchanged retry is not root-cause proof.

The unseen higher-sequence/current-life packet delayed across temporary revoke
can still qualify by **server receipt time** after restore. Whether this is
permitted is the existing TV1/TV2 contract question in #40, not a TV3 protocol fix.

## Camera, aim, layers, HUD and oracle / #20/#24

`ThirdPersonCameraController` fixes yaw0/pitch30 and follows only the local
actor. `MouseAim` intersects the camera ray with a horizontal plane at the
serialized muzzle; zero/invalid rays are rejected. Player.prefab's ShotMuzzle
is `(0,.25,0)`, matching `NetworkCombat.ShotMuzzleOffset`; server derives its own
origin. Environment6/Player7/Bot8 ray layers ignore triggers/self, nearest
collider determines hit/block, Environment overlap handles origin inside cover.

Enabled HeldFireInput references the existing shot sink. NetworkCombatInput
suppresses bound mouse fallback while that adapter is active; E and legacy J
remain in the existing collector. No second LMB collector is introduced.
Presentation adapter joins matching session/life/phase health/combat/score
replicas; binding rejects stale context/revision and clears on detach. HP and
score are authoritative, never predicted. HUD maps Hit/Missed/Blocked/rejection
to literal copy; kill feed distinguishes environment death, fades after4s.
Tab is hold-to-show, hidden when paused; result follows replicated standings.

Oracle O06–O18 literal HP, actual damage, K/D, environment feed, respawn,
protection, loot30s, ranked result and Ready/feed reset align with inspected
consumers. O19 requires device/window evidence. M3 remains **H10/D1/C1/R1.8**,
pickup adds1, 5kills/180s; gun **H100/D25/C.5/R30** is a Configure-seam profile,
not the expected M3 HUD. Maintainers own #29 acceptance/rollout; enabled wiring
does not settle that decision. No claim of LAN or four-client convergence here.

## Cooldown candidate / #41

Reviewed new tests first: independent before/exact/after.5 boundaries, invalid
config, .75 custom interval, future timestamp, collider-surface30m, D17/custom
and D25/profile, protected victim, normal Command and shared melee deadline.
Reviewed all three changed runtime files and unchanged client consumers.

`BeginAttack` samples ServerNow once, commits through Session.TryAttack, then
Publish copies Character.NextShotAtSeconds into the existing combat SyncVar.
Bound TryBeginAttack delegates to runtime; legacy/unbound still uses local
deadline. ResetForLife preserves bound deadline while resetting damage. Accepted
hit/miss/cover consumes once; rejection does not publish a new gameplay deadline.
Client cadence remains a traffic limiter using replicated configured interval;
it does not decide server hit/cooldown. Cadence reset requires release before
held-fire resumes; it drops accumulated time rather than bursting. Feedback
is shooter-only and guarded by session/life/phase, with lifecycle invalidation.

No concrete regression found in the scoped source review across correctness,
readability, architecture, authority/security and performance. BeginAttack's
Publish is an existing bounded four-player path; no new dependency/protocol.
Fresh focused native verification used a separate exported `Candidate39` project,
never merged/cherry-picked into main or the acceptance branch. Command:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV3-20261127/Candidate39-run/Run-Native.ps1 -Phase PlayMode -Filter SmallArena.Tests.PlayMode.NetworkShotAndPresentationIntegrationTests
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Assert-UnityTestResults.ps1 -XmlPath TestResults/TV3-20261127/Candidate39-run/playmode.xml -MinPassedCount 12 -MinProjectPassedCount 12 -MaxVendorSkippedCount 0
```

Unity/runner exit0, gate exit0, **12/12 project pass**, 0 fail/skip/inconclusive.
All 2915 exported tracked paths checked against Git blob hashes and post-test
files. Scripts/tests/prefabs match head; Unity import cleared only the serialized
`m_RuntimeSettings.m_List` in UniversalRenderPipelineGlobalSettings.asset. Actual
tested file hashes and this config deviation are in ignored
`candidate39-source-manifest.json`; original is preserved separately. This is
native head-code evidence with that recorded import setting, not a candidate
player build or exact unchanged serialized-config certification.

Deliberate mutation in this isolated copy replaced bound TryBeginAttack's
runtime guard with `return true`. The single existing test
`GunRules_DeterministicRuntimeBoundaryAndOutcomeCooldown` failed (Unity exit2,
one failure); original bytes restored in `finally` and SHA256 equality checked.
Successful original 12-test run and red mutation use separate output directories;
this is a sensitivity check, not an unchanged retry to hide a failure. One early
launch before extraction finished failed with missing runner and ran no test.

Raw ignored [focused XML](../../TestResults/TV3-20261127/Candidate39-run/playmode.xml),
log/args/exit and [mutation XML](../../TestResults/TV3-20261127/Candidate39-mutation/playmode.xml).
Author/CI counts remain historical, not added to these totals. No candidate
build, full native suites, hardware held-fire/cadence, latency/LAN or lifecycle
window evidence. Recommendation remains needs more evidence for final #41/#26/#27;
no human approval or profile/rollout decision inferred.

## Source follow-up — 01-Dec-2026

### Overview

Reviewed candidate `92f0e4a2e223c918bacc0fc9a1f433beea5680dd`, agent-assisted
TV3 review plus an independent read-only agent review. Assemblies inspected:
Client, Networking, Server and pure Domain/Protocol contracts; no runtime diff
is proposed. [Fresh execution/limits](tv3-acceptance-20261127.md#technical-follow-up--01-dec-2026)
and [machine-readable receipt](evidence/tv3-20261201.json) belong to this source.
Owner baseline confirmation and human PR approvals remain pending.

| Review | Source evidence / result |
|---|---|
| #40 / #13 | `ServerPlayerMovement.cs` matches final#13 `1bc4e4a`; clear/revoke/restore, watermarks, current-life/order/finite validation retained. Receipt freshness remains server receipt time per [TV1 conclusion](https://github.com/tasdus-117/SE2026-T17/issues/40#issuecomment-7238936048); no in-flight revoke fence is promised |
| #41 / final#39 | Reviewed head `2243451d7a0f8cdf679074db340a0a196ae283b7`, merge `b26326f3f613c98468e095177c95bb902a13db61`. Three cooldown runtime files match prior-reviewed `78130ba` and current candidate. Later revision integrated#13/#30 and documentation; not a separate cooldown runtime patch |
| Single cooldown authority | `ServerMatchLifecycleController.cs:104` samplesServerNow once and commits runtime; `NetworkHealth.cs:113` publishesCharacter.NextShotAtSeconds; `NetworkCombat.cs:32` keeps bound deadline over life reset and delegates eligibility to runtime |
| #20/#24 axes/aim | WorldXZ movement, camera yaw0/pitch30; camera-ray horizontal muzzle plane; `Characters/Player.prefab` input/sink/muzzle wiring, offset(0,.25,0), authoritative muzzle and layers6/7/8 agree. No new LMB collector; fallback suppressed by installed adapter |
| Feedback/HUD/replicas | Owner/life/phase/revision gates retained; HP/score from server replicas, shooter-only feedback, context reset on respawn/session/lobby, feedSyncList notRPC; HUD copy maps Hit/Missed/Blocked/rejection |
| #53 reuse | Hub state/controller events and teardown inspected; Hide cancels join/browsing. Existing native tests cover Back stopping polling, code-only join, Copy confirmation and public/full/in-game rows. No directory/Hub rebuild |
| Rollback history | `git diff --quiet b26326f 628fc07` exits0: #51 restored the pre#50 tree. Current oracle/audit match#30 `d34ecfa`; #48/#49/#52/#53 are present |

Input interpretation: `PlayerInputHandler.cs` intentionally keeps the Value
action's initial-state check for movement. Existing
`ReenableWhileHeld_RestoresMovement_ButDoesNotReplayButtons` expects a direction
still physically held to resume. Test stale/released input separately from that
case. Jump/Punch/Interact do not replay pending presses; held fire uses the
release latch in `HeldFireCadence`. This is distinct from the server's documented
receipt-time limitation and does not add a protocol epoch.

### Actionable findings

Không phát hiện vấn đề runtime TV3 mới nào cần khắc phục trong phạm vi rà tĩnh.
Known documentation follow-up, ownerTV2: oracle
`docs/testing/tv2-four-player-oracle.md:52` says snapshots about0.1s, while
`tools/FourPlayerAutomation.cs:108` schedules `nextSample = now + .2`.
This gives readers the wrong sampling rationale. Use0.2s/5Hz nominal plus
scheduling jitter, with the [TV1 tolerance/coverage policy](https://github.com/tasdus-117/SE2026-T17/issues/24#issuecomment-7238963125).
The mismatch was already reported in#24; no cross-owner patch or tracker closure.

### Test assessment / review conclusion

No runtime behavior changed, so no new regression test was added. Fresh full
PlayMode includes passing movement38, match-lifecycle17, shot/presentation12,
input39, raycast/HUD5, scoreboard/rematch5, Hub4 and TV3presentation4. Those
subsets are included in466passes, not additional tests. Full EditMode329,
strict7assembly compile and current XML gates pass; details/limits are in the
linked acceptance follow-up. No new mutation run was needed for a docs-only diff.

**INCOMPLETE for final integrated acceptance**: source/native results do not
certify held physical input, every visible state at both sizes, LAN/impairment
or three novices. New localhost harness evidence retains those limits. No
human approval, rollout change or owner checklist completion is inferred.
