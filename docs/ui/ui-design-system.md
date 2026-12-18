# SA-UI — Small Arena tactile UI

Mandatory for M6/M7 map, character, lobby, Settings, HUD and scoreboard work. Party Animals informs the unobstructed character stage and toybox surfaces; Boomerang Fu informs the dark canvas, clear cards and four-player accents. Preserve existing authority, auth and input contracts when applying this visual system.

## M6-UI-07 integration acceptance

Baseline: `main@1f86f0f`, including UI-06 (#113) and non-finite numeric validation (#115). Party Casual tokens and existing screen compositions remain authoritative; final polish does not require another palette or animation system.

| Area | Durable contract | Verification |
|---|---|---|
| POL-01 shared design | Reuse PartyUiTheme and scoped Party USS; retain accepted typography, icons and button semantics | M6 screen/theme fixtures and source audit |
| POL-02 responsive | 1280×720, 1366×768, 1600×900, 1920×1080, 2560×1440, 3440×1440 ultrawide; scroll intentional lists rather than clipping actions | Headless Hub anchor bounds; graphical Settings bounds and screen captures |
| POL-03 navigation | Auth, Hub, host/code/direct join, lobby, match, result and Settings keep their existing callbacks | Existing navigation, lobby, auth and menu integration fixtures |
| POL-04 interaction | Preserve pending-operation locks, focus restoration, owner-specific confirmation cleanup and safe notification text | Settings/dialog, allocation and room visibility fixtures |
| POL-05 motion | Retain existing short unscaled button/Hub/toast transitions; no new gameplay delay | Existing lifecycle and repeated-activation fixtures |
| POL-06 consistency | Singleplayer and multiplayer consume actual health, loadout, clock and result state | HUD/offline lifecycle plus local Mirror/HTTP integration fixtures |
| POL-07 lifecycle | No additional presentation roots, network subscriptions, render targets or off-screen stages in production | Existing teardown and stage suspend/resume fixtures |
| POL-08 acceptance | Numeric NaN/Infinity rejection, mandatory authentication, Private masking, readiness and reconnect remain required | Targeted local regression XML; live WAN acceptance is separate |

When an authoritative match result arrives, close Settings and cancel only the Match Menu's own confirmation before presenting the result. This must not confirm a leave operation, navigate away, or unblock gameplay input. Apply the same rule to competitive results, the existing result hook, and offline terminal-state notifications. Ordinary Settings close continues to return to Match Menu.

Runtime screenshots use the existing graphical fixtures at 1920×1080 and 1280×720. Deterministic service/roster screenshots demonstrate presentation, not a live WAN session. Source inspection, layout bounds, graphical rendering and live multiplayer acceptance are distinct evidence; do not report one as another. No full build or scene regeneration is needed for this presentation-only correction.

Local graphical acceptance must retain failures from combined runs: Unity Input System's `InputForUI` provider can retain invalid state across `InputTestFixture` resets. Confirm suspected ordering failures in fresh Editor processes without suppressing logs or changing CI filters. A successful isolated fixture does not turn the combined run into a PASS. Also inspect numeric input in the live Game View: RenderTexture captures in this Editor can omit its text despite a non-empty, correctly sized and colored TextElement. Keep value/content-box assertions and report this capture limitation explicitly.

## Tokens

Source: [SaDesignTokens.uss](../../Assets/_Project/UI/Styles/SaDesignTokens.uss). Use the variables rather than independent screen palettes.

| Token | Value |
|---|---|
| `--sa-bg-canvas` | `#0C101A` |
| `--sa-bg-panel` | `rgba(21, 26, 38, 0.94)` |
| `--sa-bg-card` / `--sa-bg-card-hover` | `#1E2536` / `#283147` |
| `--sa-accent-primary` / `--sa-accent-play` | `#38BDF8` / `#22C55E` |
| `--sa-accent-mint` / `--sa-accent-gold` / `--sa-accent-danger` | `#7FD1AE` / `#FBBF24` / `#F43F5E` |
| P1 / P2 / P3 / P4 | `#38BDF8` / `#7FD1AE` / `#FB7185` / `#FBBF24` |
| Text / secondary text / text on bright actions | `#F8FAFC` / `#CBD5E1` / `#0C101A` |
| `--sa-border` / `--sa-border-subtle` | `#64748B` / `rgba(148, 163, 184, 0.25)` |
| Spacing | `4 / 8 / 16 / 24 / 32px` |
| Input and scrollbar / button and row / card and modal / pill radius | `8 / 12 / 18 / 999px` |

## Shared Party Casual Theme (M6-UI-01 / M6-UI-02+)

Additive tokens in [SaDesignTokens.uss](../../Assets/_Project/UI/Styles/SaDesignTokens.uss) (`--sa-party-*`), UITK components in [SaComponents.uss](../../Assets/_Project/UI/Styles/SaComponents.uss) (`.sa-party-card`, `.sa-party-btn-primary`, `.sa-party-btn-secondary`, `.sa-party-btn-neutral`, `.sa-party-input`, `.sa-party-pill`, `.sa-party-badge`), and uGUI helpers in `PartyUiTheme.cs` (`SmallArena.Client.UI`):

| Token | Value | Role |
|---|---|---|
| Warm Cream / Highlight | `#FFF3DE` / `#FFFDF8` | Cards, pills, input surfaces |
| Deep Ocean / Muted | `#253D60` / `#566D8A` | Primary & secondary text, focus ring |
| Golden Amber / Bevel | `#F6C453` / `#C98E20` | Primary CTA (`MULTIPLAYER`, Auth submit) |
| Meadow Green / Bevel | `#80A967` / `#567A40` | Secondary CTA (`SINGLE PLAYER`) |
| Warm Neutral / Coral | `#F0DFC2` / `#DF7061` | Neutral & disabled actions, invalid borders |

- **AuthMenu (Static Key Art — M6-UI-02-R02):** Fullscreen static artwork (`Assets/_Project/Resources/UI/Backgrounds/AuthMenuKeyArt.png`, `1672×941`, sRGB, MipMaps Off, Clamp, Bilinear, MaxSize 2048, NPOT None, CompressedHQ) rendered behind `AccountGate` via `AuthStaticBackdrop` (`PickingMode.Ignore`, `background-size: cover`, `background-position: 74% 50%`); zero 3D presentation resources allocated on AuthMenu.
- **MainMenu (Concept A — Cinematic Character Showcase):** Live 3D stage (`MainMenuBackgroundStage`, transferred verbatim from original M6-UI-01 3D composition: single green meadow Island 0, scenic tree & boulder, ENV-02 atmosphere, Mint & Peach Beans with inactive-holder strip, `SetStageActive` Hub suspend/resume); left Warm Cream navigation card with **5-button contract** (`MultiplayerButton`, `SinglePlayerButton`, active `TutorialButton` launching the guided offline arena, `LogoutButton`, plus `SettingsButton` exclusively in upper-right); Warm Cream `MainMenuProfileView` nameplate (`ScaleWithScreenSize`) anchored beneath the primary character. The arena tutorial uses a Warm Cream HUD card that does not receive pointer events. Prompts reflect current keybindings and advance after the local player moves, jumps and performs an attack. Legacy `PocketArenaStyle` tokens remain intact for screens outside M6-UI-02.

Use dark text on cyan/green actions, light text on dark surfaces. Minimum 44px interactive targets; 48px setting rows. Focus must remain visible independently of hover and selection; do not use color alone to describe errors. Keep password masking and inline text errors. Reuse the bundled font, avoid remote font dependencies and preserve headless font isolation.

### M6-UI-03 — Party Room Browser

- uGUI Hub uses the same `PartyUiTheme` cards, buttons and cached sprites: Warm Cream panels, Soft Ivory rows/inputs, Deep Navy text, Meadow Create, Amber Join/selected mode and Warm Neutral secondary actions. `SaRoomCard.UsePartyTheme()` adds persistent control boundaries and a darker keyboard/hover ring without changing its legacy palette.
- Header + approximately 32/68 action/browser columns retain existing Online/LAN, admission, code normalization, Direct Connect and account authorization callbacks. Counts, refresh indicators and connection feedback come from `RoomBrowserState`; a mode label never claims a network connection. Room rows remain pooled, private rooms stay filtered, long names use native TMP truncation (the bundled font lacks the ellipsis glyph).
- Original [editable SVG](art-source/MultiplayerHubBackground.svg) contains hand-authored cubic curves and sparse edge doodles, rasterized with existing Pillow tooling at 3x and reduced to [1920x1080 PNG](../../Assets/_Project/Resources/UI/Backgrounds/MultiplayerHubBackground.png). Background-only colors: `#F5E7CE`, `#E7EEDB`, `#B8CDA5`, `#F3D99C`, `#E9B6A8`, `#FFFDF8`. No stock/AI imagery, map capture or embedded UI.
- PNG import: sRGB, non-readable, no mipmaps, Clamp/Bilinear, max 2048, NPOT None, CompressedHQ. One non-raycasting RawImage uses `AspectRatioFitter.EnvelopeParent`; graphical clients load the shared resource, headless/dedicated runs leave it unassigned. No camera, RenderTexture background or additional 3D stage.
- Existing navigation suspends/resumes the same MainMenu stage and hides/restores its nameplate. `PocketArenaUIBuilder.UpgradeMultiplayerHub()` updates only MainMenu Hub presentation and canonicalizes stretch rectangles for byte-identical repeated saves.
- Local M6-UI-03 execution selects only `SmallArena.Tests.PlayMode.M6MultiplayerHubRedesignTests`. Fixture-driven screenshots cover Online/LAN, populated/empty/error/Guest states and 1280x720, 1440x1080, 1920x1080, 2560x1440 under `TestResults/M6MultiplayerHub/screenshots/`. They show deterministic service fixtures, not live-server acceptance. Existing tests/full regression/builds remain CI responsibilities; register new identities without removing old inventory entries.

### Lobby & Room UI (M6-UI-04)

- **Shared Backdrop:** `HostRoomPanel`, `DirectConnectPanel`, and `LobbyRoomView` reuse the exact UI-03 `MultiplayerHubBackground.png` texture (`Resources.Load`, `AspectRatioFitter.EnvelopeParent`, `raycastTarget = false`, guarded by `Application.isPlaying && ClientAccountRuntime.CanCreateAccountView`). Zero new cameras, RenderTextures, or 3D stages.
- **Host Room (`HostRoomPanel.cs`):** Centered Warm Cream `#FFF3DE` Room Configuration Card (`CREATE ROOM`, `Set up your next party!`, Online/LAN mode badge, `4 PLAYERS MAX`, Room Name input with 1–32 printable Unicode scalar validation, Public/Private selector reflecting LAN vs server-allocated Online contracts, Meadow Green `CREATE ROOM` + Warm Neutral `CANCEL`, `ModalFocus`, single-submission lock).
- **Direct Connect (`DirectConnectPanel.cs`):** Centered Warm Cream `#FFF3DE` Compact Connection Card with Soft Ivory `#FFFDF8` side-by-side Host/IP + Port inputs (auto-stacking below `600px` card width), Deep Navy `#253D60` text/caret, Golden Amber `CONNECT`, and Warm Neutral `CANCEL`.
- **Room Lobby (`LobbyRoomView.cs`, Concept A — Party Player Cards):** Three Warm Cream/Soft Ivory regions — Header (`ROOM LOBBY`, `ROOM X / 4`, `LAN`/`ONLINE` & `PUBLIC`/`PRIVATE` pills, prominent 6-char `ROOM CODE` pill + `Copy Code`), Central 4-slot Party Player Cards (4 horizontal cards on widescreen, responsive 2×2 grid when aspect `< 1.45` e.g. `1440×1080`), and Footer (`LEAVE ROOM`, status/start reason, `Ready`/`Not Ready`, host-only Meadow Green `START MATCH`).
- **Static 2D Bean Portraits:** Five original `256×256` transparent PNGs under `Assets/_Project/Resources/UI/Portraits/` (`BeanPortrait_Slot0..3.png` matching authoritative `Mint`/`Peach`/`Cream`/`Lavender` slot materials + `BeanPortrait_Empty.png`, editable source at `docs/ui/art-source/BeanPortraits.svg`), bounded inside `PortraitFrame` so `AspectRatioFitter.FitInParent` never overlaps player names.
- **Connection & Error Overlays:** `LobbyRoomView.StyleErrorModal()`, `ArenaLoadingOverlay`, and `ReconnectOverlay` use Warm Cream `#FFF3DE` cards, Deep Navy `#253D60` typography, Soft Coral `#DF7061` error/leave accents, and Golden Amber primary actions.
- **M6-UI-04-R02 — LAN Simplification & Online Room Privacy:**
  - **LAN:** Local rooms are always discoverable in the LAN browser (`LAN ROOMS`) with no Public/Private selector, no Join by Code action, no user-facing 6-character room code on cards or lobby, and no Copy Code / Eye toggle. Internal `RoomCode` + `RoomInstanceId` remain under the hood for ARD1 discovery deduplication and Mirror v12 admission without introducing a second identity system. Direct Connect to a LAN host requires an authenticated one-use proof.
  - **Online Public:** Dedicated Server Pool allocation (`POST /v1/rooms/allocate`, `visibility: "public"` default, optional `roomName` 1–32 chars); listed in `GET /v1/rooms` with 6-character code visible on room cards and plain text in lobby + Copy Code (no eye toggle).
  - **Online Private:** Dedicated Server Pool allocation (`visibility: "private"`); strictly excluded from `GET /v1/rooms` and client public caches, joinable only via exact 6-character room code (`GET /v1/rooms/code/{code}` with per-IP rate limiting + authenticated `POST /v1/rooms/{id}/tickets` admission carrying the correct `roomCode`). Lobby shows `ONLINE` + `PRIVATE` badge, defaults code to `******` with eye-off/eye-open toggle (`PartyUiTheme.EyeOffSprite`/`EyeOpenSprite`), copies actual 6-char code without revealing, and resets local masking on room change, leave, or reconnect. UI masking is presentation privacy only, not a separate authentication or ACL mechanism.
- **Verification:** Local M6-UI-04 execution ran `M6LobbyRoomRedesignTests` (6 tests, PlayMode `833 → 839`); M6-UI-04-R02 adds `SmallArena.Tests.PlayMode.M6RoomVisibilityRedesignTests` (6 tests, PlayMode `839 → 845`, 0 removals, 0 duplicates) and Go tests in `internal/directory/visibility_test.go`. Fixture-driven screenshots under `TestResults/M6RoomVisibility/screenshots/`.

## Required layouts

| Archetype | Contract | Reference |
|---|---|---|
| Stage-Hub | Party Casual MainMenu with the five-button contract above, unobstructed 3D character stage and editable nameplate; the Multiplayer variant uses a static organic backdrop with a header and approximately 32/68 quick-action/public-browser cards | MainMenu (M6-UI-02), Multiplayer Hub (M6-UI-03) |
| Split-Showcase | 380–420px left form card, 6px arrowless dark scrollbar, remaining space for model/map showcase and bottom status pills | AuthMenu retains Username/Password, Login/Register only and existing showcase illustration |
| Tabbed-Sheet | Centered sheet at most 1020×640px; pill tabs; two-column 48px setting rows on left, description card on right, footer actions | Settings: Gameplay, Controls, Video, Audio |

No overlap at 1280×720 and 1920×1080. Short windows scroll the form/list; do not clip actions or reset scroll every refresh. Preview graphics must fit their allocated stage. F11 retains centered windowing. Loading (1000) and reconnect (1100) remain above Settings (950).

## Components and integration

[SmallArenaTheme.tss](../../Assets/_Project/UI/Styles/SmallArenaTheme.tss) imports Unity's runtime theme, tokens, components and layouts. Resources/UI/AccountTheme.tss imports it and keeps auth-specific compatibility selectors. UITK components use `.sa-panel`, `.sa-card`, `.sa-card--selected`, `.sa-btn-primary`, `.sa-btn-play`, `.sa-btn-secondary`, `.sa-btn-danger`, `.sa-btn-ghost`, `.sa-input`, `.sa-input--error`, `.sa-pill`, `.sa-setting-row`, `.sa-scroll-dark`.

Existing MainMenu/Hub are uGUI. `PocketArenaStyle.SaButton` and `SaMenuLayout` adapt the same palette to their existing rounded sprite, TMP labels, Button ColorBlocks and serialized callbacks. USS classes do not apply to uGUI. Keep room row pooling/scroll preservation, non-blocking directory refresh and exact LAN/Online labels. `PocketArenaUIBuilder.UpgradeSaMenu` updates only the saved menu; full builder calls the same layout helper.

M6-UI-09 keeps Login/Register as the only human entry points. Form errors retain keyboard retry and the shorter form scrolls only when needed. The Settings footer shows Synced, Saving, Pending or Sync failed with Retry. Reset Account resets only the signed-in profile, including keybindings and FPS/ping. Video offers Reset Device for resolution, fullscreen and VSync. FPS/ping remain explicitly marked account controls there. Close/Esc flushes local edits and restores the underlying menu and selection.

Approved baseline exceptions: camera FOV defaults to **60°**, slider **60–100°**; sensitivity multiplier defaults to 1. Controls show actual bindings: WASD, Space, Shift, LMB Attack/Shoot, G Throw, E Pick up, F11. Settings does not rebind input or alter sprint physics. Sprint Screen FX controls local speed lines/FOV boost. Nameplates toggle remote roster labels while health bars stay visible.

Master volume uses AudioListener; `ClientAudioChannel` applies SFX/UI gain relative to authored AudioSource volume (Canvas sources default to UI). Scene-load wiring supports existing sources; dynamically created sound prefabs should carry the component. The current project has no authored sound playback/mixer assets; do not imply new sound content. Video requests share ScreenDisplayController with F11 and respect explicit startup screen CLI flags.

## Acceptance

Run strict seven-assembly compilation and only the test fixtures authorized by the active task. Graphical runs verify target resolutions; headless runs preserve auth semantics without constructing UIDocument/PanelSettings. Preserve production scene order and the current source protocol version; no backend, security or gameplay changes belong in a styling task.

- **UI-04-R03 hosting lifecycle:** Host opens configuration; only Create submits. The shared/independent UI fixtures confirm Create explicitly. Pending allocation keeps Cancel usable, aborts through the existing browser generation fence, ignores late credentials, and restores browser focus; reopening or re-enabling must not duplicate subscriptions. Party Casual readiness/notice assertions use semantic theme tokens and the actual disabled color state.
- **Private compatibility:** Allocation must explicitly return Private visibility before the client connects; an older Public-only response fails closed. Missing/wrong Private join codes produce readable feedback without issuing a ticket or reserving quota. Public discovery, LAN endpoint joining and authenticated reconnect keep their existing contracts.

## M6-UI-05 — Minimal Combat HUD (binding contract)

- **Layout:** uGUI/TMP retains the 1920x1080 CanvasScaler and centered crosshair. A compact Warm Cream player card occupies top-left (name, immediate HP text/fill, existing damage value); stage/clock sits top-center, Match Menu top-right, and the single primary weapon/uses/cooldown/Slipper-charge card bottom-left. Existing kill feed and K/D move below the menu region. Deep Ocean typography, Meadow HP, Coral low-health/final-ten-second warnings, Amber stage/charge accents reuse PartyUiTheme caches.
- **Health/name:** NetworkHealthHUD binds NetworkHealth or the existing offline IHealthSource; NetworkHealthBarView renders exact current/max and keeps <=30% warning + existing short damage flash. Network names come from the verified lobby roster; Offline uses the selected account display name. IDamageSource.CurrentDamage remains the only damage/buff readout; no invented buff timers or statuses. The top-left card (`344x152`, `TutorialView` offset `-196` at `matchWidthOrHeight = 0.5`) also renders the authoritative local sprint stamina row (`SkyCyan` `#38BDF8`, `GoldenAmber` below 30%, `SoftCoral` `LOCKED` while exhausted, non-raycasted, hidden during prep/pause/result and guarded by `#if !UNITY_SERVER`).
- **Loadout/feedback:** CombatFeedbackPresenter observes ICombatPresentationSource.HasEquippedWeapon/EquippedKind/RemainingUses/MaximumUses/CooldownRemaining and ISlipperChargePresentationSource. Static hand-authored fist/slipper/broom/fish-water-gun icons use the existing WeaponIconCatalog resource keys, preserve aspect, and never infer equipment from the island. Hide zero cooldown/unarmed uses and inactive charge. Keep hit, damage, elimination and pickup trigger/message contracts.
- **Match/stages:** MatchLifecycleHudView reads the existing IMatchHudState (NetworkMatchController or OfflineMatchCoordinator): StageIndex/StageCount, localized StageName/StageSubtitle, DisplayClock, CountdownRemaining and PrepElapsedSeconds. MatchStageRules.ShowsBanner alone controls the four-second intro inside the ten-second preparation; the compact preparation line remains until authority activates gameplay. The clock stays borderless `mm:ss`, Coral at <=10 seconds; TMP enables the instance outline shader keyword for sky contrast without editing shared fonts. No independent countdown, new RPC or lifecycle change. Current main stage durations are 60s/90s and PR108 spawn policies/40:30:30 finale weights remain unchanged.
- **Menu/results:** InGameMenuController remains the only menu/input/cursor/navigation owner. Both Offline and Multiplayer currently suppress local gameplay input without changing Time.timeScale; do not label Multiplayer PAUSED or add a new pause rule. Resume/Settings/Leave use the existing callbacks, settings focus/close behavior and teardown. MatchResultHudView/MatchStandingsTable display authoritative winner, rank, KOs, falls, Score, connection status and existing return/replay countdown/actions; no rewards, invented remote latency or new rematch protocol. Shared scoreboard/result styling uses Party surfaces and dark text. Settings and shared reconnect/global notices retain their implementation; global notice redesign belongs to UI-06.
- **Resources/scope:** Keep serialized field names, prefab GUIDs and UI hierarchy identities used by regression tests. Runtime layout and the scoped HUD/menu builder share view methods; regenerate only NetworkHUD/InGameMenu/OpponentHealthBar and their Arena UI references, never MainMenu/Auth/Lobby or gameplay/environment objects. Cached sprites/static icons, bounded existing FX pools, state-keyed updates, symmetric subscriptions and UNITY_SERVER guards prevent duplicate/stale visual resources. Verify all four desktop sizes (1280x720, 1440x1080, 1920x1080, 2560x1440) against the PR109 environment.

- UI-05 scoped regeneration: `SmallArena.Tools.PocketArenaUIBuilder.UpgradeMatchHud` touches only `NetworkHUD.prefab`, `InGameMenu.prefab`, `OpponentHealthBar.prefab` and their UI overrides in `Arena_MVP.unity`. Never use `UpgradeUiParity` for this pass: it also edits server configuration. Persist cached runtime surfaces through the existing rounded sprite asset; retain target GUIDs and check two consecutive SHA-256 results.
- Icons: original editable vector source `docs/ui/art-source/M6HudWeaponIcons.svg`; runtime `Resources/UI/Icons/Weapon_{Fist,Slipper,Broom,FishGun}.png`, preserving existing sprite IDs. Fish Gun is an orange fish with teal grip/tail matching the model, not a rifle. The status-card raycast contract remains intact: UI clicks cannot attack or queue a later attack. World-space overhead HP retains real synced health and the same palette.

## M6-UI-06 — Settings, Dialogs & Notifications

- **Settings Overlay (`SettingsOverlayView.cs`, `.party-settings` in `AccountTheme.tss`):** Unified Party Casual modal (Warm Cream `#FFF3DE` sheet `<=1020×640`, Deep Ocean `#253D60` typography, Golden Amber `#F6C453` active tab/close CTA, Meadow Green `#80A967` checked toggles, Surface Highlight `#FFFDF8` rows and info card, readable Deep Ocean slider value badges, Warm Neutral `#F0DFC2` reset/keybind pills). Accessible from `MainMenu` and `Match Menu`, preserving `ClientSettingsService`, `ClientKeybindService`, focus restoration, and input/pause contracts.
- **Confirmation Dialogs (`ConfirmDialogView.cs`, `PartyUiTheme.StyleDangerButton`):** Unified Warm Cream modal (sorting order `1050`) with Soft Coral `#DF7061` destructive confirm button, Warm Neutral cancel button, `ModalFocus` background blocking & Tab trapping, single-active duplicate-dialog guard, single-fire callback guard, and event-driven `InputAction("<Keyboard>/escape")` dismissal. Wired to `MainMenu` Logout, `LobbyRoom` Leave Room, and `InGameMenu` Leave Match.
- **Notifications (`NotificationBannerView.cs`):** Non-blocking top-center Party Casual toast stack (sorting order `1025`, `blocksRaycasts = false`, max 3 visible) supporting `Success` (Meadow), `Info` (Deep Ocean), `Warning` (Golden Amber), and `Error` (Soft Coral) with deduplication, restrained `CanvasGroup` fade animation, and secret/stack-trace sanitization. Wired to room code copy, leader change, session expiry, and settings reset.
- **Loading & Connection Overlays (`ArenaLoadingOverlay.cs`, `ReconnectOverlay.cs`, `LobbyRoomView.StyleErrorModal`):** Warm Cream cards with lightweight indeterminate loading progress (`ArenaLoadingOverlay`, `1000`), real determinate reconnect countdown bar + Soft Coral danger leave button (`ReconnectOverlay`, `1100`), and Soft Coral top accent bar on error modals.
- **Verification:** Scoped PlayMode suite `M6SettingsDialogsNotificationsTests` (6 tests, PlayMode inventory `874 -> 880`, 0 removed/duplicate) + 6 directly affected fixtures (`71/71` headless PASS, `6/6` graphical PASS), 5 runtime screenshots under `TestResults/M6SettingsDialogsNotifications/screenshots/`. No scene/prefab assets required regeneration.

## M6-UI-07 — Acceptance fixture boundaries

- Keep geometric layout checks separate from runtime resolution acceptance. `GameViewResolutionScope` selects a fixed Editor player resolution, verifies `Screen.width/height` and the production overlay CanvasScaler, and captures the actual Game View target without retargeting UIDocuments or UI canvases. Restore the previous view size and remove the temporary preset. Hub LAN/Online and Lobby LAN/Public/Private must be active when checking their controls at 1280x720, 1366x768, 1600x900, 1920x1080, 2560x1440 and 3440x1440.
- Graphical UI integration fixtures retain the real input manager and InputForUI provider. Isolate synthetic devices and cloned InputSettings, then restore native devices, settings and surviving EventSystem selection. Swapping InputTestFixture managers underneath live/shared UI action assets can leave stale control-state pointers; headless input fixtures retain their normal isolated runtime.
- Numeric Settings acceptance types into the live TextField and checks slider/preferences before capturing Gameplay, Controls and Audio at 1920x1080 and 1280x720. A secondary camera RenderTexture is not proof of missing Game View glyphs. Preserve finite-value clamping and NaN/Infinity/overflow rejection.
- Camera framing samples control target poses independently of random obstacle collision response. Keep all viewport and occlusion assertions: forcing a colliding CharacterController back onto a prescribed Y curve can create discontinuities outside that curve's speed/jump contract. Gameplay collision tests remain separate.
- Orbit/input fixtures save and restore the player's sensitivity while using reference gain 1 for their fixed-angle assertions and aim feedback loop. Valid persisted gain 3 must not turn an eight-revolution test back to its initial heading or destabilize a feedback loop calibrated for gain 1.

## M6-UI-08 — Multiplayer UX, Performance HUD & Camera Aiming Refinement

- **FIX-01 (Default ONLINE Mode):** Entering Multiplayer Hub from Main Menu (`LobbyRoomController.ShowConnectionPanel` → `MultiplayerHubController.PrepareDefaultOnlineMode`) initializes the actual directory mode to `RoomSessionMode.Online` before the first refresh, auto-loading Online rooms for authenticated users, preserving Guest restrictions without silent LAN fallback, and allowing manual `ONLINE` ↔ `LAN` switching with zero duplicate refreshes.
- **FIX-02 (Player-Based Default Room Name):** `AuthInputValidator.FormatDefaultRoomName(displayName)` produces `<player_display_name>'s room` (truncating long names cleanly by Unicode scalar boundary to `<= 25` scalars so `'s room` is never clipped, stripping non-printable characters, fallback `Player's room`). `HostRoomPanel` tracks user edits so custom room names are never overwritten across LAN / Online Public / Online Private.
- **FIX-03 (FPS & Ping Performance HUD):** `ClientSettingsService` adds `ClientToggle.ShowFps` and `ClientToggle.ShowPing` (default `false`, persisted under `SmallArena.UI.*`, exposed in Video Settings). `PerformanceHudView` (`#if !UNITY_SERVER`) renders Party Casual pills immediately left of `MATCH MENU` (`[144 FPS] [24 ms] [MATCH MENU]`, non-blocking, zero per-frame string GC via `TMP_Text.SetText`, Ping hidden in Singleplayer, `-- ms` when disconnected/reconnecting, semantic Meadow/Amber/Coral dot + text). Verified across all 6 Game View resolutions (`1280×720`..`3440×1440`).
- **FIX-04 (Canonical Camera Aiming & Ballistic Throw):** `CameraAim.TryTarget` filters hits behind the throw plane (`hit.distance < along + 0.35f`) so foreground cover behind the character never hijacks downrange aim and close targets are not pushed back. `Ballistics.SolveThrowVelocity` (shared by `ServerCombatFlights` and `OfflineCombatFlights` from actual post-muzzle-check throw origin) solves bounded parabolic elevation (`[-32, 32]` m/s) with NaN/Infinity guards and zero Mirror protocol changes.
