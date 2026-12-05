# TV3 UI/UX + M5 — approved direction A

Date: 05 December 2026. User approved direction A (Pocket Arena). This is a
design and integration inventory, not an implementation or acceptance report.
The user's expanded TV3 scope supersedes historical restrictions on HUD polish;
gameplay, server authority, protocol fencing and the seven assemblies stay fixed.

## Verified baseline and available evidence

- `git fetch origin` confirmed `HEAD == origin/main ==
  1ae4d350964d64ad3f54ad390a29da5c220fc3cc`; original main checkout was clean.
- Isolated worktree: `.worktrees/tv3-ui-m5`, branch `codex/tv3-ui-m5`.
- Read architecture structure/M5 spec, protocol index, single-weapon/orbit contract,
  four-player oracle, TV3 input/HUD and M4.2 Hub reports, UI/input/presentation
  source and UI builders. Historical roadmap text does not override implemented code.
- GitHub #26, #27 and #28 remain open. Their older melee-only/HUD restrictions
  do not narrow the user's explicitly expanded scope. No GitHub writes were made.
- Existing `Builds/WindowsStandalone/SmallArena.exe` opened successfully. Observed
  Main Menu, LAN Hub and Single Player arena/bean/HUD. Report says Unity6000.6.8f1,
  Windows64/Mono, build succeeded; file date 01 December. **Source SHA unknown**.
  This old player is visual reconnaissance, not validation of current main.
- Before images: `TestResults/TV3-UI-20261205/before-menu.jpg`, `before-hub.jpg`,
  `before-hud.jpg` in the original checkout. All binary evidence stays ignored.
- Fresh isolated baseline `Verify-Scaffold.ps1 -SkipEditorCheck`: PASS, seven
  assemblies and 1601 metadata pairs. No new Unity test/build claim.

## Two visual directions

| Proposal | Look and tradeoff |
|---|---|
| A — Pocket Arena (recommended) | Ink/navy panels, warm yellow action, rounded shapes echo the bean silhouette. Character spotlight on Main Menu; practical list layout in Hub; compact opaque HUD islands. Closest to existing yellow/dark palette. |
| B — Arena Circuit | Dark graphite, cyan action, small corner radii, horizontal menu composition. More competitive/technical; less playful. Same information architecture and runtime capabilities. |

Both proposals retain English. Mockups are programmatically drawn illustrations,
not Unity screenshots. Bean and arena geometry is diagrammatic; no new character,
level, physics, camera pose or collision geometry is proposed. Mockup typography
uses local Segoe UI as an illustration fallback; Unity will reuse existing
LiberationSans SDF after an English glyph audit. Font appearance is not yet pixel
matched. Reuse existing Bean prefab for menu art if a separate local preview
camera can avoid gameplay/network initialization; otherwise use a simple static
UI silhouette. Do not add character customization or a preview framework.

Full mockups in original checkout `TestResults/TV3-UI-20261205/`:
`A-menu.png`, `A-hub.png`, `A-hud.png`, `B-menu.png`, `B-hub.png`, `B-hud.png`.
`direction-A.png` and `direction-B.png` each collect the three screens.

Proposed A colors: background `#101B25`, surface `#1D2D3C`, raised `#2C4052`,
text `#F7F3E8`, secondary text `#B8C9D5`, primary fill `#F4C449`, primary text
`#172431`, health fill `#A8DCBC`. B uses cyan `#6DDFEA` with dark text `#10212A`.
Computed opaque mockup pairs: A text/surface12.69, secondary/surface8.28,
primary-text/fill9.63; B14.18/9.10/10.52. Actual composited Unity surfaces, focus
boundaries, disabled states and world-space labels still need measurement.

UI/UX Pro Max design-system search returned a landing-page layout: rejected.
The narrower gaming result suggests vibrant/block-based styling, while the
keyboard-focus result supports visible focus. Only portable design principles
are applied. No React/CSS/DOM/ARIA/GSAP implementation is proposed.

## Layout, interaction and text rules

Use one reference layout (1920x1080 CanvasScaler) with anchored HUD corners and
scaled margins; verify 1280x720 and1920x1080, not mobile/web breakpoints. Begin
with an8-unit spacing rhythm,24-unit group gaps,48-unit outer margin,52px minimum
visible button height at720p; keep all text legible at the smaller resolution.
Proposed sizes at720p: body20–22, supporting18, section28, screen40, title64–84.
Resolve these into canvas units, not raw screen pixels. Clock/resource digits
use TMP monospacing only if the font lacks stable numeral advances.

Reuse uGUI Selectable color states. Primary action is filled; other actions are
neutral. Selected mode additionally says Selected/has an underline. Ready,
reconnecting, disabled and full use text, never color alone. Disabled action has
an adjacent reason. Keep one prominent primary action per task group; join-by-code
remains usable as the alternative. Icons supplement labels; no emoji icons.

Navigation: explicit uGUI Navigation links, screen default selection and visible
focus. Modal dimmer fills the canvas and blocks raycasts, disables underlying
Selectables and limits navigation to modal controls; restore valid previous
focus on close. One Escape policy per active screen/modal; reconnect/baseline
gates take precedence over pause. No extra gameplay collector. Noninteractive
HUD graphics use `raycastTarget=false`. UI clicks, lost focus and transitions
must continue to invalidate held controls until neutral.

Motion: instant busy/input changes,80–120ms color feedback, at most150ms opacity
for infrequent overlays. No full-screen travel, bouncing, flashing or delayed
input. Use unscaled time; menu remains functional during pause. No animation
package or settings menu is needed. Platform screen-reader support is not
provided by uGUI automatically and is not claimed from keyboard support.

## Screen and state inventory

| Screen/flow | Proposed behavior | Existing integration / remaining work |
|---|---|---|
| Main Menu | Single Player, Multiplayer, Exit; remove inactive Tutorial. Bean spotlight, concise mode description. | MainMenuController, LobbyRoomController; preserve serialized button events and navigation routes. |
| Single Player | Immediate existing match entry. Compact HP/weapon/control hints, bot HP in a separate region; matching pause/results/replay. | MatchUI, OfflineHealthPresenter, CombatFeedbackPresenter, GameManager interfaces. No fake multiplayer clock/score/feed. |
| Multiplayer Hub | LAN selected initially; Online selectable with explicit unavailable state when capability absent. Host/Create wording follows selected mode. List rows: room name/code, players/4, phase, Join; refresh and labeled six-character input. No placeholder preview column. | MultiplayerHubController/View, RoomBrowserState, IRoomBrowserPort. Preserve LAN and legacy hidden direct-address test seam. |
| Hub busy/error | Disable duplicate Host/Create/Join/Refresh while active; usable Cancel/Back only where cancellation really exists. Inline invalid-code error; empty differs from loading/unavailable. | Existing generation cancellation and busy gating reused; validate teardown and late results. Existing reasons: invalid format/not found/full/in-progress/unavailable. Timeout/version/throttle/NoCapacity need actual adapter statuses, not guessed mappings. |
| Lobby | Four stable slots with You, Host(LAN)/Leader(Online), Ready/Not Ready/Reconnecting; authoritative code and Copy Code. Start shows reason: need2, waiting for Ready or waiting for Host/Leader. | LobbySnapshot.CanStart and member.IsLeader(alias IsHost) already exist. Reuse server permissions; do not reconstruct CanStart client-side. Mode label requires known selected session mode, not client-side IsDedicatedServer. |
| Leader change | Update leader badge/action eligibility from each snapshot. Notice explains dedicated room continues. Reconnect does not reclaim leadership. | M5-02 server/domain already implement leadership. Do not reimplement ownership/claims. Test rendering with real dedicated lifecycle snapshots. |
| Loading | Dimmed blocking overlay, Loading arena / Waiting for players from actual state. No invented progress. | ArenaLoadingOverlay callbacks; preserve abort/finished teardown and cursor/input policy. |
| Reconnect | Remaining grace if supplied, actual status, Retry Now only when manager permits; Leave Match cancels. Failure gives a usable return action. | ReconnectOverlay, ArenaNetworkManager; retain baseline ACK barrier. Never show/copy/log owner proof or reconnect token. |
| HUD | Local HP bottom-left, weapon/uses bottom-right, crosshair unobstructed; context pickup prompt lower center only with a real candidate. Online timer/phase top-center, short feed upper-right, Tab standings. | NetworkHealthHUD, CombatFeedbackPresenter, MatchLifecycleHudView, KillFeedHudView, ScoreboardHudView; offline presentation sources stay mode-correct. |
| Death/protection | Real respawn countdown with gameplay held neutral; protection marker only if a reliable synchronized deadline is accessible. | Health life state/countdown already exposed; verify protection source before adding the label. Do not synthesize a client timer. |
| Pause/Leave | Resume primary; Leave secondary with truthful LAN-host vs dedicated semantics. Modal prevents attacks/focus escape. | InGameMenuController/View and SceneNavigation; offline currently blocks input rather than necessarily pausing simulation. Copy must describe actual behavior. |
| Results/rematch | Shared styling for Victory/Defeat; final standings only online. Server-authorized Return to Lobby and countdown; offline Play Again uses existing replay. | MatchResultHudView, MatchUI. Clear old UI/subscriptions/input on replay/lobby/session changes. |

## M5 capability boundary and TV1 dependency

Main has LAN `IRoomDirectoryService` and `IRoomBrowserPort`; default manager creates
LanRoomDirectoryService. `JoinDedicatedRoom(endpoint, roomOwnerKey)` exists and
stores a trusted owner claim in RAM. No Unity HTTP allocation/list/resolve adapter
was found, and RoomJoinFailureReason has no NoCapacity/version/RetryAfter variants.
No open M5 PR was returned by GitHub search at inspection time. This is not a
claim that TV1 has no unpublished work.

Until a real TV1 adapter is present, Online UI can show unavailable and allow
switching back to LAN; it cannot provision or pretend to join an Internet room.
Request TV1's actual allocation/list/resolve result types, bounded text/error
codes, timeout/cancel contract, Retry-After deadline/units, session-mode persistence
and leadership metadata. Bind those types without changing wire/security or
showing proof material. Fake ports belong only in tests. Do not add a speculative
network protocol, public endpoint or independently implemented HTTP service.

## Change surface and checks after design approval

Reuse existing controllers/views and presentation interfaces. Add only a few
shared style/focus helpers if repeated code requires them; no theme/navigation
framework or event bus. Primary files are Client/UI plus directly related
Client/Input/Presentation, MainMenu/Arena_MVP scenes, NetworkHUD/InGameMenu/
OpponentHealthBar UI prefabs, existing TMP/Bean assets, PlayMode tests and UI
generation tools. Preserve object references, GUID/meta and event bindings.

Builders to keep consistent: Build-OfflineMatchUI, Build-MultiplayerHubUI,
Build-LobbyUI/GovernanceUI, Build-NetworkCombatUI, Build-MatchLifecycleUI,
Build-MatchScoreUI and later Build-SingleWeaponOrbit overrides. Do not rerun old
destructive builders across a modern arena; apply a final deterministic UI upgrade
to existing saved assets and update relevant generation entrypoints.

After approval: invoke writing-plans; implement shared components, menu/hub/lobby,
HUD/overlays/results, available M5 bindings, then regression/visual QA in slices.
Each runtime behavior change gets appropriate existing/new tests. Focused suites:
MultiplayerHubUi/Integration, LobbyGovernance/RoomManagement, DedicatedLobbyLifecycle,
LobbyLeadership, MenuNavigation, InGameMenuAndTeardown, PlayerInputHandler,
Tv3Presentation, CombatPresentation, NetworkedCombatAndHUD and reconnect/lifecycle.

Run diff-check/scaffold/input, seven-assembly compile, arena configuration/layout
and relevant native Unity Edit/PlayMode with the existing XML checker and skip
policy. Then Windows Mono build with source baseline plus uncommitted-diff/source
manifest hashes, binary/content hashes; do not label an uncommitted player as an
unchanged Git SHA. Capture before/after on the new baseline at both resolutions,
windowed/fullscreen/F11, offline and multiplayer. Maintain command/config/time/
expected/actual evidence. Old 01 December screenshots are supplementary only.

## Current handoff status

| Status | Item | Next dependency |
|---|---|---|
| DONE | GitHub/workspace check, isolated branch, survey, two directions and six mockups; user approved A | Approval gate satisfied. |
| DONE | Approved A implemented; native tests/static gates/build recorded | See ../testing/tv3-pocket-arena-ui.md; not full visual acceptance. |
| BLOCKED | M5-03 online provisioning and end-to-end integration | TV1 real HTTP directory adapter/service contract and reachable environment. |
| NOT TESTED | Post-change720p/1080p/fullscreen/F11 real-window/physical-input acceptance #26 | Resume Computer Use after physical Escape stop; new player build exists. |
| NOT TESTED | #27 same-build coordinated human multiplayer acceptance | Integrated new build and participants; localhost automation reported separately. |
| BLOCKED | #28 three novice playtests | Three real novice participants after basic QA; no participant data invented. |
| BLOCKED | M5-05 dedicated+4client/3round/leader/reconnect/empty-reset Internet acceptance | TV1 server/security/service infrastructure and real remote clients. |

No source/build test result, screenshot, CI status or historic checklist closes
#26/#27/#28/M5 acceptance by itself. No commit/push/PR/merge/deploy authorized.
