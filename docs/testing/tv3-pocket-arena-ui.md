# TV3 Pocket Arena UI — implementation and evidence ledger

> Current-state note (08/12/2026): this ledger describes the pre-M5-03 branch. Production HTTP allocate/list/resolve is now integrated. See [the current TV3 Online Hub handoff](tv3-online-hub.md) for client configuration, lobby UX and fresh verification; historical evidence/blockers below are retained unchanged.

Status: INCOMPLETE acceptance. Implementation and automated verification completed;
post-change visual/physical-input acceptance is blocked by stopped Computer Use.
User approved direction A on05/12/2026.
Base: `1ae4d350964d64ad3f54ad390a29da5c220fc3cc`; worktree
`.worktrees/tv3-ui-m5`, branch `codex/tv3-ui-m5`. Implementation handoff initially kept changes uncommitted. The user subsequently authorized commit, push and a new PR.
Do not treat the base SHA as an unchanged-build identity; final source/content
hashes belong in the local build manifest.

## Implemented surface

- Existing Main Menu/Hub/Lobby, error modal, offline/online HUD, pause, result,
  scoreboard, loading and reconnect use Pocket Arena colors/type/layout.
- Main Menu exposes three working actions. The inactive Tutorial object remains
  hidden to preserve existing serialized compatibility, without appearing in navigation.
- Hub reuses LAN browser state, code normalization, busy/cancel/generation gates.
  Online is a selectable, explicit unavailable view; it does not launch a host,
  join a server or fabricate room listings. There is no production HTTP adapter
  in this branch; M5-03 end-to-end remains BLOCKED.
- Lobby retains four slots, server CanStart and existing member.IsLeader alias;
  Start explanation distinguishes missing players, Ready and coordinator permission.
  Online vocabulary is testable through SetOnlineSession; actual Online session
  creation remains blocked on TV1. No authority/claim/reconnect rules rewritten.
- Context pickup prompt reads existing ICombatLootPresentationSource through a
  bounded nonalloc query, distinguishes nearby grounded loot and full hands;
  it does not decide collection. Existing HP/uses/cooldown/lifecycle sources remain.
- Modal focus blocks background CanvasGroups and returns valid previous focus;
  Escape and Tab operate on existing menu controls. Gameplay collectors and neutral
  gates are unchanged.
- UI-only editor upgrader retains existing objects/events/meta/GUIDs. Historical
  builders call a final visual upgrade; intermediate-builder compatibility is
  part of the regression work, not assumed from a completed modern prefab.

## Commands and observed results so far

All paths below are local ignored artifacts relative to the worktree.

| Check | Observed result | Evidence |
|---|---|---|
| Clean baseline Windows64 Mono | Succeeded,0errors/15warnings | TestResults/UI/baseline-build.log; TestResults/UI/Baseline/build-report.json |
| First4 new UI tests before behavior changes |0passed/4failed, expected missing modes/Start explanation/modal focus | TestResults/UI/pocket-red.xml |
| Initial mode/modal/Start tests |4/4pass | TestResults/UI/pocket-green.xml |
| Escape regression | failed before implementation, then5/5UI cases pass | TestResults/UI/escape-red.xml; later native report |
| Overlay lock lifetime regression | failed when earlier overlay restored background; then pass in33-case selection | TestResults/UI/overlap-red.xml; TestResults/UI/ui-wide-green.xml |
| Focused UI/navigation/menu/combat selection |33passed,0failed,0skipped | TestResults/UI/ui-wide-green.xml |
| Nearby-loot prompt | failed before property/behavior, then5/5presentation cases pass | TestResults/UI/pickup-red.xml; TestResults/UI/presentation-green.xml |
| Seven project assemblies, Roslyn | PASS, warnings treated as errors | TestResults/Compilation/results.json |
| Pure domain runner |369passed/0failed/0skipped | TestResults/Domain (runner output); not native Unity |
| Scaffold (final) | PASS,7assemblies/1605metadata pairs | Verify-Scaffold.ps1 -SkipEditorCheck |
| Input saved-asset verifier | PASS,45assertions | Verify-Input.ps1 -SkipCompilation |
| Arena configuration | PASS,5403assertions | TestResults/ArenaConfiguration/results.json |
| Saved layout (final) | PASS,6727assertions | TestResults/ArenaLayout/results.json |
| UI upgrade | PASS | TestResults/UI/upgrade.log |
| First Pocket Arena Windows64 Mono build | Succeeded,0errors/0warnings | TestResults/UI/build.log; Builds/WindowsStandalone/build-report.json |
| Full native EditMode |393passed,0failed/0skipped; XML gate pass | TestResults/UI/editmode-final.xml |
| Full native PlayMode |563total,561passed/0failed/2existing vendor skips;559project passes/no project skips; strict XML gate pass | TestResults/UI/playmode-final.xml |
| Supplemental UI after final editor-only fix |10passed/0failed/0skipped; XML gate pass | TestResults/UI/ui-final.xml |
| Repeated visual upgrade | Five UI scene/prefab hashes identical | TestResults/UI/upgrade-idempotence.json |
| Final Windows64 Mono | Succeeded,0errors; full binary/content hashes recorded | TestResults/UI/build-manifest.json |

The old menu test expected four visible actions including an unimplemented
Tutorial. It now checks the exact three allowed names and additionally asserts
Tutorial is inactive and noninteractable. All routing/input/scene assertions are
retained. The saved-layout allowlist now accepts exactly one ModalFocus on the
offline victory banner; unrelated scene scripts are still rejected.

The first wider UI run was31/32 because of the intentionally changed menu-action
contract; it is retained as TestResults/UI/ui-first-wide.xml. A first modal test
also exposed Unity's missing-component fake-null behavior; the helper uses Unity
null comparison instead of null-coalescing when adding CanvasGroup.

## Review ledger

Independent read-only review found three concrete cases requiring regressions:
foreground reconnect disabled by later loading; room content height still using
old96-unit rows after a132-unit layout; upgrader called before lifecycle/score
builders have created their nodes. Added tests cover both modal opening orders,
four scrollable rooms and an intermediate HUD. All reproduced before fixes;
review-red.xml has four expected failures including busy mode buttons. After
fixes, the focused UI/presentation/occlusion selection passed19/19.

The first full PlayMode run had560total/557passed/1failed/2vendor skips. Its one
failure was the existing PlayerPresentation bottom-anchor assertion: the upgrade
changed that anchor. Restored bottom anchors in the builder; did not weaken the
assertion. Report retained as TestResults/UI/full-playmode-first.xml.

A further review found duplicate obsolete nested clock/phase labels when a
legacy lifecycle builder runs again. The new repeat-upgrade regression failed
with2labels before the fix. The upgrader now follows the view's serialized
references, removes obsolete duplicates, then reparents the bound objects.
Supplemental10/10UItests passed. Final independent static re-review: APPROVE,
no remaining concrete blockers found; no independent runtime/visual claim.

## First implementation source/build identity (historical; superseded below)

- Base commit: `1ae4d350964d64ad3f54ad390a29da5c220fc3cc`, uncommitted branch changes.
- Canonical source SHA256: `535e722130d6b1b57c69c0e955a94a1bebb346f44bb36b2aa2077bee57b855e6`.
- Production input SHA256: `c1debd35f5863a59a0e5128f49db0c1c32930bcda4d64505228c0863897fa671`.
- Player content SHA256: `430ca4be51df33a16f7723739a763b26a5946c3e785904ca5e6a0e0eb11d8c19`.
- Executable SHA256: `8060790b33cf3ca520e289bf961094e2ed5473c7fad5d6148d8489e96055d27b`.

Full PlayMode preceded the last **editor-only** clock regeneration fix and its
additional test. The manifest verifies all production inputs exactly match the
full-run snapshot; only PocketArenaUIBuilder.cs and PocketArenaUiTests.cs changed
afterward, covered by the supplemental10-case native run. Do not mislabel that
supplemental run as a second full563-case run on the final editor/test files.

Canonical text hashes normalize CRLF to LF; binary/content hashes use raw bytes.
The source snapshot covers2970Assets/Packages/ProjectSettings inputs. Ephemeral
Unity Test Runner initialization scenes are excluded and are absent after tests.
Final build manifest checks the source snapshot and unchanged production inputs.
Six settings files rewritten by Unity only in line endings were restored; the
canonical source hash stayed unchanged. No pipeline/settings changes remain.

Final verifiers: scaffold1605metadata, input45assertions, arena configuration5403,
saved layout6727, strict seven-assembly compilation and git diff --check pass.
No changes to asmdefs, Packages, Mirror/vendor or CI. English font audit found
all95printableASCIIglyphs plus en/em dash, ellipsis and bullet in LiberationSans SDF.
Declared opaque text/surface contrast12.69:1, secondary8.28:1, primary9.63:1,
selected secondary button5.33:1; composited runtime contrast remains unverified.

Reproduce native runs from this worktree using Run-Tv31Unity.ps1 with Phase
EditMode/PlayMode. For the final editor regression, TestFilter
SmallArena.Tests.PlayMode.PocketArenaUiTests. Use Assert-UnityTestResults.ps1 with
full PlayMode minimum561passed/559project/max2vendor skips and EditMode393/393/max0.
Run the UI-only upgrader with Unity execute method
SmallArena.Tools.PocketArenaUIBuilder.Build; build with
SmallArena.Tools.SmallArenaBuildPipeline.BuildWindowsStandalone. The UI-only
upgrader was checked for byte-for-byte repeatability; entire historical gameplay
builder chains were not executed against modern M5 gameplay/network assets.

## Visual/input evidence and acceptance boundaries

Fresh baseline real-window1280x720 images:
TestResults/UI/before-menu-1280.jpg, before-hub-1280.jpg, before-hud-1280.jpg.
These come from the baseline player built before runtime UI edits, replacing
the older01/12player as the source-grounded comparison. Window capture includes
the OS title bar. Main Menu→Hub→Back→Single Player was operated through native
window input. This does not certify post-change UI or held-input behavior.

Windows Firewall initially blocked Hub interaction; the user manually chose Allow.
Computer Use was stopped in the earlier turn and resumed on the later visual-polish
request. The following evidence supersedes the earlier missing-after-image status.

## Visual polish revision, 2026-12-05

Replaced the magnified UI-knob illustration with the existing actual Bean meshes,
rendered through an isolated menu camera/RenderTexture. Preview objects contain
no gameplay scripts, network identities or colliders; the camera is disabled on
menu teardown and in graphics-null tests. Added a small shared rounded uGUI sprite
instead of the beveled built-in UISprite. Kept saved scenes/prefabs and their UI
builder consistent. No new framework, package or assembly.

Main Menu and Hub now share real character artwork and clean button/panel surfaces.
Online selection stays on one line; disabled Create text remains readable, and
Online copy states that its room service is not connected. Offline bot HP no longer
duplicates the player's damage stat; the controls panel is narrower. A native test
first reproduced two visible Damage labels and now asserts exactly one.

Current base commit: 1ae4d350964d64ad3f54ad390a29da5c220fc3cc, uncommitted branch
codex/tv3-ui-m5. Current canonical source SHA256:
1a1edb9185af221b14288ae27b4bd0d1ddd52021815e605a6f09cf51ed89d1c1.
Current complete player-content SHA256:
d50e3bb0a6bb5f6fe1e1e1d8869bf5e3839c865404437e2ac94e1bd655dd3ccb.
The executable wrapper hash stays unchanged; the complete player-content hash
identifies the changed scenes/scripts. Details: TestResults/UI/Polish/build-manifest.json.

Windows build succeeded. Native focused PlayMode: 42/42 passed, zero skipped,
strict XML gate passed, including menu navigation, preview isolation, Hub,
modal focus, dedicated boot, combat presentation and teardown fixtures.
Seven-assembly compile, scaffold1609, input45, layout7541, configuration5411 and
git diff --check passed. The earlier full393/563 suites are historical evidence;
they were not rerun on this polish revision.

Real player screenshots in TestResults/UI/Polish (ignored, not committed):

- before-menu.jpg and before-hub.jpg: first implementation before this polish.
- after-menu-1280.jpg, after-hub-1280.jpg, after-online-1280.jpg,
  after-hud-1280.jpg: actual1280x720 client, OS title bar included.
- after-menu-1920.jpg, after-hub-1920.jpg, after-lobby-1920.jpg,
  after-hud-1920.jpg: actual1920x1080 fullscreen, launched with standard Unity
  screen-size/fullscreen arguments. No scaling mockup was substituted.
- after-pause-1280.jpg: actual Match menu, gameplay-input pause explanation.

Native injected window clicks exercised Menu/Hub/Online/Back/Single Player and
Host Lobby/Leave Room. A one-host lobby displayed1/4, Host/You and the minimum-two
Start reason. This is not a multiplayer-match or multi-machine LAN acceptance.
Keyboard F11 injection did not establish a reliable toggle result; startup
fullscreen evidence does not certify F11 or physical keyboard behavior.

| Status | Item | Remaining dependency / next step |
|---|---|---|
| DONE | Main Menu, Hub, unavailable Online, offline HUD visual polish; saved UI/builder consistency | Review the actual before/after screenshots. |
| DONE | Actual720p windowed and1080p fullscreen images; one-host Lobby | Current build and hashes above. |
| DONE | Targeted42-case native regression; build and static quality checks | Full-suite evidence is from the prior revision only. |
| NOT TESTED | F11 toggle, physical input/focus/death/rematch acceptance #26 | Human hardware input and remaining scenarios. |
| NOT TESTED | Multiplayer match screenshots at both resolutions; #27same-build coordinated acceptance | Real participants on this build. |
| BLOCKED | #28three novice playtests | Three real new participants; no observations fabricated. |
| BLOCKED | M5-03real Online allocation/list/resolve | TV1 directory HTTP adapter/service and status/cancellation contract. |
| BLOCKED | M5-04security/reconnect errors; M5-05dedicated+4remoteclients/3rounds | TV1 infrastructure/security and real remote clients. |

No token or owner proof is added to UI/clipboard/logs. No package, asmdef,
Mirror/vendor, pipeline, gameplay/server or CI changes. At the implementation handoff, no commit, push or PR had been made. The user
subsequently authorized publishing this branch as a PR; merge and deployment
remain outside the request.

Publication preparation: staged diff checking also covered newly added Unity
resources and metadata. Removed generated trailing whitespace from five such
files; their serialized values, GUIDs and rendered content are unchanged. Build
hashes above identify the pre-formatting tested player/source snapshot.
