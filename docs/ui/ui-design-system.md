# SA-UI — Small Arena tactile UI

Mandatory for M6/M7 map, character, lobby, Settings, HUD and scoreboard work. Party Animals informs the unobstructed character stage and toybox surfaces; Boomerang Fu informs the dark canvas, clear cards and four-player accents. Preserve existing authority, auth and input contracts when applying this visual system.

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
| Meadow Green / Bevel | `#80A967` / `#567A40` | Secondary CTA (`SINGLE PLAYER`, Guest) |
| Warm Neutral / Coral | `#F0DFC2` / `#DF7061` | Neutral & disabled actions, invalid borders |

- **AuthMenu (Static Key Art — M6-UI-02-R02):** Fullscreen static artwork (`Assets/_Project/Resources/UI/Backgrounds/AuthMenuKeyArt.png`, `1672×941`, sRGB, MipMaps Off, Clamp, Bilinear, MaxSize 2048, NPOT None, CompressedHQ) rendered behind `AccountGate` via `AuthStaticBackdrop` (`PickingMode.Ignore`, `background-size: cover`, `background-position: 74% 50%`); zero 3D presentation resources allocated on AuthMenu.
- **MainMenu (Concept A — Cinematic Character Showcase):** Live 3D stage (`MainMenuBackgroundStage`, transferred verbatim from original M6-UI-01 3D composition: single green meadow Island 0, scenic tree & boulder, ENV-02 atmosphere, Mint & Peach Beans with inactive-holder strip, `SetStageActive` Hub suspend/resume); left Warm Cream navigation card with **5-button contract** (`MultiplayerButton`, `SinglePlayerButton`, disabled/unbound `TutorialButton` showing `COMING SOON`, `LogoutButton`, plus `SettingsButton` exclusively in upper-right); Warm Cream `MainMenuProfileView` nameplate (`ScaleWithScreenSize`) anchored beneath the primary character. Legacy `PocketArenaStyle` tokens remain intact for screens outside M6-UI-02.

Use dark text on cyan/green actions, light text on dark surfaces. Minimum 44px interactive targets; 48px setting rows. Focus must remain visible independently of hover and selection; do not use color alone to describe errors. Keep password masking and inline text errors. Reuse the bundled font, avoid remote font dependencies and preserve headless font isolation.

### M6-UI-03 — Party Room Browser

- uGUI Hub uses the same `PartyUiTheme` cards, buttons and cached sprites: Warm Cream panels, Soft Ivory rows/inputs, Deep Navy text, Meadow Create, Amber Join/selected mode and Warm Neutral secondary actions. `SaRoomCard.UsePartyTheme()` adds persistent control boundaries and a darker keyboard/hover ring without changing its legacy palette.
- Header + approximately 32/68 action/browser columns retain existing Online/LAN, admission, code normalization, Direct Connect and Guest authorization callbacks. Counts, refresh indicators and connection feedback come from `RoomBrowserState`; a mode label never claims a network connection. Room rows remain pooled, private rooms stay filtered, long names use native TMP truncation (the bundled font lacks the ellipsis glyph).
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
  - **LAN:** Local rooms are always discoverable in the LAN browser (`LAN ROOMS`) with no Public/Private selector, no Join by Code action, no user-facing 6-character room code on cards or lobby, and no Copy Code / Eye toggle. Internal `RoomCode` + `RoomInstanceId` remain under the hood for ARD1 discovery deduplication and Mirror v11 admission without introducing a second identity system. Direct Connect (IP + Port) and Guest support remain unchanged.
  - **Online Public:** Dedicated Server Pool allocation (`POST /v1/rooms/allocate`, `visibility: "public"` default, optional `roomName` 1–32 chars); listed in `GET /v1/rooms` with 6-character code visible on room cards and plain text in lobby + Copy Code (no eye toggle).
  - **Online Private:** Dedicated Server Pool allocation (`visibility: "private"`); strictly excluded from `GET /v1/rooms` and client public caches, joinable only via exact 6-character room code (`GET /v1/rooms/code/{code}` with per-IP rate limiting + authenticated `POST /v1/rooms/{id}/tickets` admission carrying the correct `roomCode`). Lobby shows `ONLINE` + `PRIVATE` badge, defaults code to `******` with eye-off/eye-open toggle (`PartyUiTheme.EyeOffSprite`/`EyeOpenSprite`), copies actual 6-char code without revealing, and resets local masking on room change, leave, or reconnect. UI masking is presentation privacy only, not a separate authentication or ACL mechanism.
- **Verification:** Local M6-UI-04 execution ran `M6LobbyRoomRedesignTests` (6 tests, PlayMode `833 → 839`); M6-UI-04-R02 adds `SmallArena.Tests.PlayMode.M6RoomVisibilityRedesignTests` (6 tests, PlayMode `839 → 845`, 0 removals, 0 duplicates) and Go tests in `internal/directory/visibility_test.go`. Fixture-driven screenshots under `TestResults/M6RoomVisibility/screenshots/`.

## Required layouts

| Archetype | Contract | Reference |
|---|---|---|
| Stage-Hub | Party Casual MainMenu with the five-button contract above, unobstructed 3D character stage and editable nameplate; the Multiplayer variant uses a static organic backdrop with a header and approximately 32/68 quick-action/public-browser cards | MainMenu (M6-UI-02), Multiplayer Hub (M6-UI-03) |
| Split-Showcase | 380–420px left form card, 6px arrowless dark scrollbar, remaining space for model/map showcase and bottom status pills | AuthMenu retains Username/Password, explicit Guest selection and existing showcase illustration |
| Tabbed-Sheet | Centered sheet at most 1020×640px; pill tabs; two-column 48px setting rows on left, description card on right, footer actions | Settings: Gameplay, Controls, Video, Audio |

No overlap at 1280×720 and 1920×1080. Short windows scroll the form/list; do not clip actions or reset scroll every refresh. Preview graphics must fit their allocated stage. F11 retains centered windowing. Loading (1000) and reconnect (1100) remain above Settings (950).

## Components and integration

[SmallArenaTheme.tss](../../Assets/_Project/UI/Styles/SmallArenaTheme.tss) imports Unity's runtime theme, tokens, components and layouts. Resources/UI/AccountTheme.tss imports it and keeps auth-specific compatibility selectors. UITK components use `.sa-panel`, `.sa-card`, `.sa-card--selected`, `.sa-btn-primary`, `.sa-btn-play`, `.sa-btn-secondary`, `.sa-btn-danger`, `.sa-btn-ghost`, `.sa-input`, `.sa-input--error`, `.sa-pill`, `.sa-setting-row`, `.sa-scroll-dark`.

Existing MainMenu/Hub are uGUI. `PocketArenaStyle.SaButton` and `SaMenuLayout` adapt the same palette to their existing rounded sprite, TMP labels, Button ColorBlocks and serialized callbacks. USS classes do not apply to uGUI. Keep room row pooling/scroll preservation, non-blocking directory refresh and exact LAN/Online labels. `PocketArenaUIBuilder.UpgradeSaMenu` updates only the saved menu; full builder calls the same layout helper.

Settings uses the scene-owned `SettingsOverlayView` and `ClientSettingsService`, storing only presentation preferences under `SmallArena.UI.*` PlayerPrefs. No auth tokens or credentials enter this store. Close/Esc restores the underlying menu and selection. No new match pause routing is introduced.

Approved baseline exceptions: camera FOV defaults to **60°**, slider **60–100°**; sensitivity multiplier defaults to 1. Controls show actual bindings: WASD, Space, Shift, LMB Attack/Shoot, G Throw, E Pick up, F11. Settings does not rebind input or alter sprint physics. Sprint Screen FX controls local speed lines/FOV boost. Nameplates toggle remote roster labels while health bars stay visible.

Master volume uses AudioListener; `ClientAudioChannel` applies SFX/UI gain relative to authored AudioSource volume (Canvas sources default to UI). Scene-load wiring supports existing sources; dynamically created sound prefabs should carry the component. The current project has no authored sound playback/mixer assets; do not imply new sound content. Video requests share ScreenDisplayController with F11 and respect explicit startup screen CLI flags.

## Acceptance

Run strict seven-assembly compilation and only the test fixtures authorized by the active task. Graphical runs verify target resolutions; headless runs preserve auth semantics without constructing UIDocument/PanelSettings. Preserve production scene order and the current source protocol version; no backend, security or gameplay changes belong in a styling task.

- **UI-04-R03 hosting lifecycle:** Host opens configuration; only Create submits. The shared/independent UI fixtures confirm Create explicitly. Pending allocation keeps Cancel usable, aborts through the existing browser generation fence, ignores late credentials, and restores browser focus; reopening or re-enabling must not duplicate subscriptions. Party Casual readiness/notice assertions use semantic theme tokens and the actual disabled color state.
- **Private compatibility:** Allocation must explicitly return Private visibility before the client connects; an older Public-only response fails closed. Missing/wrong Private join codes produce readable feedback without issuing a ticket or reserving quota. Public discovery, LAN endpoint joining and authenticated reconnect keep their existing contracts.
