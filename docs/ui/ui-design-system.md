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

## Required layouts

| Archetype | Contract | Reference |
|---|---|---|
| Stage-Hub | Full-width `#0B131C` header (`SMALL ARENA` wordmark, identity, `Settings`, `Logout`), left cinematic action panel (`ENTER THE ARENA` / `FIGHT. SURVIVE.` / coral `#ED7657` `MULTIPLAYER`, dark `SINGLE PLAYER`, visible `TUTORIAL · COMING SOON`) with readability gradient, large right-side 3D character stage with editable nameplate centered beneath the character | MainMenu (Cinematic Character) & Split-Panel Multiplayer Hub (`40%` actions / `60%` structured 4-segment public room browser) |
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

Run strict seven-assembly compilation and targeted MenuNavigationTests, ClientAuthOnlineHubTests and SettingsUiTests. Graphical runs verify both target resolutions; headless runs must exercise settings persistence and auth semantics without constructing UIDocument/PanelSettings. Preserve production scene order and Protocol 7; no backend, security or gameplay changes belong in a styling task.
