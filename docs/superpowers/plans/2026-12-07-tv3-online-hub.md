# TV3 Online Hub implementation plan

**Goal:** Finish Online Hub feedback, dedicated lobby context and release client directory configuration.
**Architecture:** Keep the existing HTTP allocate/resolve/admission path and server snapshots. Separate list feedback from action feedback; add presentation only notifications and URL fallback.
**Tech stack:** Unity 6000.6.8f1, Mirror/KCP, uGUI/TMP, Windows x64 Mono, seven assemblies.
**Spec:** User authorized scope A/B/C in this task; baseline origin/main 1e360daf0f2739f66beec3a2b103a069694ed000.

## Design decisions

Extend existing state/view rather than replace the Hub or add a settings framework. A public JSON file in StreamingAssets can travel with each environment build; CLI > env > file > unavailable. No endpoint supplied, so no endpoint is packaged. Reject unsafe URLs with the existing validator. Invalid/missing packaged config must leave LAN/offline available. Keep directory version 5 separate from reconnect versioning; change neither contract. No retry countdown: public errors expose no Retry-After/deadline.

Use stable PlayerSessionId plus room epoch for leader notices, never infer leadership from reconnect or creator status. First render and new room reset notice history. Leave hints distinguish LAN host, LAN guest, dedicated guest/leader and offline. Preserve modal/input authority.

## Global constraints

No server/backend/CI/vendor/dependency/combat/wire changes. The initial delivery excluded commits/pushes/PRs. The user subsequently authorized committing, pushing and opening a PR; issue changes, merge and deployment remain outside scope. Preserve the original checkout and render texture. Maintain GUIDs/bindings and update the UI builder with asset changes.

## Review focus

Late resolve/allocation after Back/mode switch; list failure after local validation; persistent errors followed by successful retry; leader reconnect on new connection ID; malformed/missing release configuration with LAN still available.

### Task 1: Hub feedback

- [x] Add native regressions for validation/progress versus background replies, retry admission, loading/empty/unavailable and focus.
- [x] Run failing cases before implementation; baseline selected PlayMode suite is 23/23, zero skips.
- [x] Add list status to browser port/HTTP adapter and keep action status independent; improve recovery copy and keyboard focus.
- [x] Re-run OnlineDirectoryIntegrationTests, MultiplayerHubUiTests and MultiplayerHubIntegrationTests.

### Task 2: Lobby and leave context

- [x] Add failing UI tests for initial/changed/reconnected leader and LAN/dedicated leave hints; exercise pause/input behavior.
- [x] Bind notice/hint labels, update builder and regenerate only affected MainMenu/menu assets.
- [x] Re-run PocketArenaUiTests, lobby authority, menu/teardown and retained reconnect fixtures.

### Task 3: Release configuration and delivery

- [x] Add failing fallback precedence and packaged JSON validation tests.
- [x] Add optional public URL fallback using existing validation, CLI/env overrides and a small StreamingAssets reader. Document the missing TV1 URL.
- [x] Run native full EditMode/PlayMode and existing strict XML gates, scaffold/input/7-assembly compilation/configuration/layout, Windows build.
- [x] Record base SHA plus source/diff manifest for evidence. Try local multi-process player at 720p/1080p if available; never describe loopback as Internet acceptance.
- [x] Review final diff and document exact results/remaining dependencies. Keep changes uncommitted for initial delivery; publish in a PR after user authorization.

## Delivery limits

Implementation and automated verification are complete for this scope; rendered loopback Create/Join/leader transfer and a round were observed at 720p/1080p. Physical keyboard acceptance remains unconfirmed because injected Escape did not trigger either match or lobby handlers. Public deployment/WAN acceptance still needs TV1 and the public URL. See `docs/testing/tv3-online-hub.md` for exact evidence and limits. Evidence records the verified working tree before publication; user authorization now covers the commit, push and PR.
