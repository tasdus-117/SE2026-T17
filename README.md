# Small Arena (GAME-3D-03) — SE2026-T17

Arena 3D góc nhìn thứ ba, tối đa **4 người/phòng**, dùng **Unity 6000.6.8f1**, **Mirror 96.0.1 + KCP Transport**, URP, New Input System và TextMeshPro/uGUI. Server quyết định vị trí, sát thương, HP, pickup, vòng đời và thời gian trận; client gửi ý định và hiển thị trạng thái được đồng bộ.

Baseline kiểm tra tài liệu ngày **12/12/2026**: `origin/main` **`9b41173ec0607adaad5018a418435592b9f675ed`**, gồm **Arena Islands & Sprint PR #88** (`bd3e0124422ceef971f7302d6178829d93035440`) và **M5.4-E PR #90**. M1–M4, dedicated boot/leadership, HTTP directory, Direct Connect Host + Port, Go Auth/SQLite, verified admission và AuthMenu/MainMenu đã tích hợp. [Baseline arena/Sprint, QA và debt](docs/testing/arena-islands-sprint-baseline.md) đối chiếu source hiện hành; [expressive combat](docs/testing/expressive-combat.md) giữ tuning weapon, [PR #60](docs/testing/single-weapon-orbit.md) giữ evidence lịch sử. [Security ADR](docs/architecture/m5-4-security-auth-adr.md) phân biệt implementation đã merge với nghiệm thu Linux/VPS/TLS/encrypted KCP còn mở. Không suy source đã merge thành smoke LAN/visual/Internet đã PASS trên cùng build.

## 1. Tính năng và trạng thái hiện tại

| Phần | Hành vi đã triển khai |
|---|---|
| Lobby M2 + Hub M4 | MainMenu → MultiplayerHub → LobbyRoom; LAN discovery/public list, Join Code, Direct Connect Host + Port và Copy Code. Bốn slot đồng bộ; Leader Start khi ≥2 người và tất cả Ready (LAN Listen Host là Leader). Người thứ 5 bị từ chối, kể cả slot đang giữ trong reconnect grace. Dedicated creator rời không đóng server, quyền Leader chuyển người còn lại. |
| Di chuyển và camera | Dùng chuột xoay camera, WASD di chuyển theo hướng camera và Space để nhảy khi chạm đất. Giữ **Left/Right Shift** và di chuyển với độ lớn input ≥0,5 để chạy nhanh (**5 → 8 m/s**) và nhảy cao hơn (**1,2 → 1,62 m**). Sprint tiêu hao stamina, bắt đầu hồi sau 1 giây ngừng sprint. Khi cạn stamina, sprint mở lại ở **30/100**. Giữ Shift khi đứng yên không tiêu hao stamina. |
| HP và ô vũ khí | **10 HP**, một ô vũ khí. Slipper có 4 độ bền, Broom có 12 lượt vung, FishGun có 12 viên. Phát FishGun đã bắn luôn tốn đạn, kể cả trượt. Broom mất lượt khi vung, Slipper ném mất độ bền khi trúng. FishGun hết đạn vẫn chiếm ô. |
| Tấn công và ngắm | **Chuột trái** tát tay, vung Broom, ném nhanh Slipper hoặc bắn FishGun tùy vũ khí. Giữ chuột trái để FishGun bắn theo hồi chiêu. Ngắm đạn và đồ ném qua tâm ngắm. Khi tay không ở đảo 1 và 5, bấm **chuột phải** ba nhịp để ra đòn vỗ hai tay mạnh hơn. Với Slipper, giữ chuột phải để tụ lực rồi nhả để ném. Lực ném đạt tối đa sau **1,2 giây**. **Esc** mở Match Menu và nhả con trỏ. |
| Nhặt, ném và bổ sung vũ khí | Tutorial, Single Player và Multiplayer tự nhặt vũ khí được phép trong bán kính **1,5 m** khi tay trống. **G** ném vũ khí đang cầm và làm trống ô. Nhặt lại vũ khí đã ném giữ đạn, độ bền và hồi chiêu còn lại. Các đảo đấu có vũ khí bổ sung theo luật spawn của trận. |
| Fair Weapon Respawn | Server xét 24 candidate trên đúng sàn, tránh cover/tường/player, biên sàn 1 m và clearance 0,9 m; chọn **Maximin** khoảng cách X/Z tới người Alive gần nhất. Không có điểm an toàn thì chờ/retry; Ended hủy pending respawn. |
| Match Lifecycle M3.1 + audit | `WaitingForPlayers → Countdown → InProgress → Ended`; binding **Connection–Session–Participant–Life**, clock `MM:SS` đồng bộ. Mặc định spawn grace 10 s, countdown 3 s, trận 180 s; chỉ InProgress + Alive được di chuyển/đánh/nhặt/chịu fall damage. Peer chưa spawn quá hạn bị loại; trước FIGHT còn dưới 2 người hợp lệ thì abort về Lobby, không tạo winner/score. |
| Chết và hồi sinh | Mặc định respawn sau 3 s tại marker an toàn, đầy HP/base damage và life ID mới; từ chối command của mạng sống cũ. `ArenaNetworkTransform` teleport đồng bộ physics, xóa interpolation cũ và giữ lịch sử delta compression để sửa TH2. Có cấu hình stocks hữu hạn; mặc định vô hạn. |
| Arena TV3 | `Arena_MVP`: **5 đảo relief procedural** Center/North/South/East/West, gap **2,4 m**, **12–15 obstacles** seeded/server SyncList; shared deterministic geometry và non-convex MeshCollider ở cả Client/UNITY_SERVER. Visual grass/cliff/tree/rock tách khỏi server physics. Falling dưới Y=-5 gây chết; spawn/loot raycast theo mặt terrain thật, không giả định y=0. |
| Score và kết quả M3.2 | Server ghi Kills/Deaths/actual DamageDealt; sort Kills DESC → Deaths ASC → Damage DESC → SlotIndex ASC. Đạt 5 kills, hết giờ hoặc finite-life kết thúc sẽ chốt Rank 1/Winner. Giữ Tab xem bảng điểm, kill feed fade sau 4 s, result VICTORY / DEFEAT — Rank #X. |
| HUD và điều hướng | HUD HP/damage, overhead health, clock/phase/respawn; Escape mở menu, Resume hoặc Leave Match với teardown Host/Client. Room mode Ended đợi 10 s hoặc Host Return to Lobby: giữ connection/slot, reset Ready, bắt đầu round mới với điểm 0. |
| Hiển thị và offline | F11: FullScreenWindow native ↔ Windowed **nửa chiều rộng/cao** màn hình. Single Player dùng chung finite loadout, projectile/throw, placement/replenishment và HUD qua offline adapters; giữ Bot, readiness, Victory/Defeat và replay, không khởi động Mirror. |
| Retained-session reconnect M4.3 | **ReconnectProtocol v7**, unexpected disconnect giữ participant/score/LifeId/body trong grace mặc định **15 s**. Token CSPRNG + verifier, `BindingGeneration` fencing; baseline snapshot/ACK và server commit xong mới mở movement/fire. Reset cả held Sprint; token này khác HTTP access/refresh token. Voluntary Leave cleanup ngay, không host migration hoặc phục hồi credential sau process restart. |
| Offline readiness | Initializing/readiness Fail khóa movement/jump/attack/pickup; input vẫn khởi tạo. GameManager cấp quyền sau Playing; readiness probe kiểm technical readiness độc lập để tránh vòng phụ thuộc. |
| Authoritative presentation TV3 | `IPlayerPresentationSource` map HP/life/buff/cooldown/K/D/Damage/Rank/clock/phase/result/rejection từ state replicated; HUD bind thật qua PlayerPresentationBinding. Context/revision và feedback reset khi respawn/despawn/round/Lobby; không dự đoán HP hoặc hit. |

Profile thực thi từ `Assets/_Project/Scripts/Shared/Domain/CombatBallistics.cs` (`WeaponProfile.For`, `CombatLoadout`):

| WeaponKind | Damage | Range | Cooldown | Resource |
|---|---:|---:|---:|---|
| Unarmed | 1 | 1,8 m | 1,0 s | Không giới hạn |
| Slipper | 2 | 1,35 m | 0,45 s | 4 độ bền; wind-up 0,08 s |
| Broom | 2 | 2,4 m | 0,95 s | 12 uses; wind-up 0,20 s |
| FishGun | 1 | 30 m | 1,0 s | 12 rounds; projectile 24 m/s |

Tên `ClubDurability`, `DamageBuff` và `RangedWeapon` còn trong code để tương thích; không phải ba weapon bổ sung. `DamageBuff` pickup map Slipper, `RangedWeapon` map FishGun. Server runtime tạo snapshot `GameplayConfiguration` phù hợp arena 10 HP/1 DMG; default model TV2 100 HP/25 damage không phải tuning arena.

Ném bằng **G** có tốc độ ngang cơ bản **10 m/s**, tăng lên **15 m/s** khi đang sprint. Slipper tụ lực tăng tốc độ và sát thương theo mức tụ lực. Tốc độ đạn FishGun giữ nguyên khi sprint.

**Binary compatibility:** rebuild Windows Client và Windows/Linux **UNITY_SERVER cùng source/Protocol 7**; v6 peers bị từ chối ở lobby admission/reconnect. Wire `MovementInput`: `Sequence, MoveX, MoveZ, JumpSequence, Sprint, LifeId, BindingGeneration`. Đây không phải Directory REST v5 / RoomOwnerClaim v2 / HTTP `/v1/*`; không đổi HTTP `protocolVersion` thành 7. [Checklist trước triển khai](docs/testing/arena-islands-sprint-baseline.md#qa-01--trạng-thái-và-smoke-trước-triển-khai) gồm LAN discovery/Direct, Online admission, Auth/Directory, reconnect retention và terrain/Sprint parity; docs task chưa chạy lại smoke.

Dedicated build target/boot và HTTP directory đã có; không suy ra Linux/VPS/WAN đã nghiệm thu. Không có NAT relay, host migration hoặc client prediction/reconciliation. PREP-02/03 đã tích hợp code, PREP-04 vẫn cần nghiệm thu nhiều PC. Các báo cáo M3/PR #60 giữ giá trị lịch sử theo SHA riêng.

## 2. Kiến trúc và thư mục

Có đúng **7 asmdef của nhóm**: năm production và hai test. `SmallArena.Client.UI` là **namespace trong SmallArena.Client**, không có asmdef riêng.

```text
Assets/_Project/
|-- Scenes/                 Bootstrap.unity, AuthMenu.unity, MainMenu.unity, Arena_MVP.unity
|-- Scripts/
|   |-- Shared/
|   |   |-- Domain/         SmallArena.Shared.Domain.asmdef
|   |   `-- Protocol/       SmallArena.Shared.Protocol.asmdef
|   |-- Networking/         SmallArena.Networking.asmdef; Mirror bridges/state/transport
|   |-- Server/             SmallArena.Server.asmdef
|   |   |-- Sessions/       ServerLobbyController, ServerMatchLifecycleController
|   |   |-- Simulation/     ServerPlayerMovement, ServerPlayerSeparation
|   |   |-- Combat/         ServerLootRespawnController, offline combat adapters
|   |   `-- Validation/     MovementInputValidator
|   |-- Client/             SmallArena.Client.asmdef
|   |   |-- Input/          PlayerInputHandler, NetworkCombatInput
|   |   |-- Presentation/   PlayerController, camera, health presentation
|   |   |-- UI/             namespace SmallArena.Client.UI: menu/lobby/HUD
|   |   `-- Networking/     vung mo rong client networking
|   `-- Editor/             vung cong cu Editor
|-- Prefabs/                Characters/, Combat/, Network/, Environment/, UI/
|-- Settings/               cau hinh/tai nguyen Unity cua nhom
`-- Tests/
    |-- EditMode/           SmallArena.EditMode.Tests.asmdef
    `-- PlayMode/           SmallArena.PlayMode.Tests.asmdef

Assets/Mirror/              Mirror va KCP duoc cai trong repository
Packages/                   manifest va package lock
ProjectSettings/            phien ban Unity, build scenes, input/physics/render settings
docs/                       kien truc, ket qua kiem chung, van hanh
tools/                      compiler, Domain runner, layout/XML verifiers, smoke tools
.github/workflows/          unity-ci.yml
```

Chiều tham chiếu nội bộ dưới đây là **A → B: A phụ thuộc B**; các đích rút gọn tiền tố `SmallArena.`:

```text
SmallArena.Shared.Domain      (khong tham chieu module khac hoac engine)
SmallArena.Shared.Protocol -------> Shared.Domain
SmallArena.Networking ------------> Shared.Protocol, Shared.Domain
SmallArena.Server ----------------> Networking, Shared.Protocol, Shared.Domain
SmallArena.Client ----------------> Networking, Shared.Protocol, Shared.Domain
SmallArena.EditMode.Tests --------> Shared.Domain
SmallArena.PlayMode.Tests --------> Server, Client, Networking, Shared.Protocol, Shared.Domain
```

- **Shared.Domain và Shared.Protocol thuần C#**, `noEngineReferences: true`; Domain không tham chiếu UnityEngine/Mirror. TV2 models và runtime/loot selector có thể kiểm thử không cần engine.
- Networking và Server dùng `Mirror`/`Mirror.Components`; Client dùng Mirror, Input System, TMP/uGUI. Test assemblies dùng NUnit/Unity Test Runner và package test tương ứng, production không tham chiếu test.
- **Không có tham chiếu vòng hoặc Server ↔ Client.** `NetworkPlayer` là bridge Command/lifecycle mỏng; input/camera/HUD nằm ở Client, movement/separation và điều phối loot ở Server. `NetworkCombat`/`NetworkHealth` nằm trong Networking nhưng xử lý hit/HP chỉ trên server, kết hợp hợp đồng Domain và replication.
- Pure client, kể cả owner, không chạy CharacterController physics hoặc ghi official pose; server mô phỏng rồi replicate ServerToClient. UI chỉ quan sát và gọi điều hướng, không chuyển phase hay xác nhận hit.

## 3. Ba thành viên tích hợp công việc thế nào?

Đây là phân công vai trò TV1–TV3; không suy diễn danh tính cá nhân hoặc độc quyền tác giả từ tên nhánh/commit.

| Vai trò | Trách nhiệm và điểm tích hợp hiện hữu |
|---|---|
| **TV1 — Server/Networking/Integration** | KCP connection lifecycle/spawn/authority; server movement, validation và separation; lobby 4 slot, Ready/Start, pause/teardown; tích hợp melee geometry, E pickup và respawn Maximin 30 s. `ServerMatchLifecycleController` nối session/participant/life với model TV2; `NetworkMatchController` đồng bộ clock/score/feed/winner, `ArenaNetworkTransform` sửa teleport; điều phối Ended → Lobby và rematch. Phối hợp UI/input/arena với TV3 và giữ luật/config theo TV2. |
| **TV2 — Domain/Rules** | Model thuần C# `GameplayConfiguration`, `OnlineCharacterState`, `OnlineMatch` và định nghĩa `rules-v0.1` (PR #9). Server runtime giữ snapshot config, dùng deadline/life/cooldown/HP contracts; TV2 tiếp tục sở hữu quy tắc combat/validation để tránh hai bộ luật mâu thuẫn. |
| **TV3 — Client/UI/Arena** | Arena layout, `ArenaObstacles`, cover/collider và layout/collision verification (PR #7/#11); loading/recovery lobby → arena (PR #12). Giữ biên presentation/input/UI/scene/prefab, phối hợp TV1 để collider descriptions và vùng spawn được server kiểm chứng và client dựng nhất quán. |

Lịch sử tích hợp tiêu biểu: PR #10 cho M2 lobby; PR #8 cho Unity CI; PR #9 cho model TV2; PR #11/#12 cho arena/loading TV3; `a07db32` cho M3.1/TH2; `d936b9a` cho Fair Weapon Respawn. Xem `git log --oneline -n 20` và `git branch -a` để đối chiếu checkout đang dùng.

### Git, PR và cổng chất lượng

1. Tạo nhánh theo vai trò/chức năng, ví dụ `feature/tv1-...`, `feature/tv2-...`, `feature/tv3-...` → PR được review → `main`. Lịch sử cũng có `feature/TV2-...` và `codex/tv3-...`; chọn mẫu nhất quán cho công việc mới, không đổi tên các nhánh đang tồn tại chỉ vì tài liệu.
2. PR mô tả vấn đề, hành vi cuối, module/asset ảnh hưởng và bằng chứng test. Thay đổi luật/config cần review TV2; thay đổi giao thức/lifecycle cần TV1; scene/UI/collider cần TV3 phối hợp. Đổi hoặc di chuyển asset phải giữ `.meta`/GUID.
3. Trước merge: `git diff --check`, graph/GUID/build-order hợp lệ, **7/7 assembly không lỗi/cảnh báo compiler mã nhóm**, native EditMode và PlayMode không lỗi. Ghi rõ skip vendor và phạm vi smoke nhiều tiến trình; Roslyn không thay native physics/weaving.
4. [Unity CI](.github/workflows/unity-ci.yml) có bốn job Unity/quality ID: `diff` (**Git diff**), `static` (**Static quality**, matrix Ubuntu/Windows), `unity` (**Unity EditMode and PlayMode**) và `quality` (**CI Quality Gate**). Job `unity` trên **windows-2022** chạy GameCI `testMode: all`, kiểm hai XML, strict compiler cho 7 asmdef, cấu hình vật lý/URP và arena/prefab; sau khi các gate đạt, build production **Windows x64 Mono** trong cùng job, tái sử dụng Windows Editor image đã pin digest và Library đã import. Hai bước XML dùng `if: always()`, giữ minimum 261 EditMode/408 PlayMode pass, trong đó project pass floors là **261/406**, không cho project skip; hai vendor skip được kiểm theo policy và không tính pass. Test artifacts giữ 7 ngày. Xem [CI Phase 1–2](docs/ci/ci-pipeline.md).
5. PR chỉ thay đổi đường dẫn khớp `docs/*` hoặc `*.md` được classifier bỏ qua **toàn job `unity`**, gồm cả tests và Windows build; **Git diff**, **Static quality** và **CI Quality Gate** vẫn chạy. Code/asset/tool/workflow PR và mọi push `main` yêu cầu Unity verification thành công. PR từ fork cần Unity thì job này bị skip do không có secrets và quality gate không đạt; thành viên review rồi đưa lên nhánh nội bộ để kiểm chứng có license. CI dùng `UNITY_LICENSE`, `UNITY_EMAIL`, `UNITY_PASSWORD`; xem [hướng dẫn CI](.github/workflows/README.md). Production build kiểm output/BuildReport, đóng ZIP kèm SHA256/source commit và giữ player/build diagnostics 3 ngày; không còn job Ubuntu cross-build riêng. CI giới hạn **Phase 1 + Phase 2**, chưa tự phát hành player/server hoặc chạy harness nhiều process. Xem [CLI build và artifact](docs/ci/ci-pipeline.md#7-phase-2--windows-standalone-build). Branch protection cần quản trị viên cấu hình; YAML không chứng minh một lượt CI đã thành công.

Job `go` (**Go auth and room directory**) chạy `go test -race -v ./...` và build `CGO_ENABLED=0` độc lập trên Ubuntu/Go 1.23.x, kể cả PR docs-only. `quality.needs` vẫn là diff/static/unity; required check Go cần branch protection cấu hình riêng.

Commit mã, asset + `.meta`, `Packages/`, `ProjectSettings/` và tài liệu. Không commit `Library/`, `Temp/`, build binaries, `TestResults/`, log hoặc secrets. `AGENTS.md` được track để hướng dẫn review; `PROJECT_CONTEXT.md` là context local bị ignore, không phải dependency của fresh clone. Giữ quy ước PascalCase; tránh gom mọi trách nhiệm vào một NetworkPlayer monolith.

## 4. Quickstart

### Chuẩn bị

- Unity Hub với **Unity 6000.6.8f1** đã kích hoạt license; Windows Build Support cho bài thử Editor + Windows Standalone. Mở đúng gốc có `Assets/`, `Packages/`, `ProjectSettings/`, chờ import và Mirror weaving hoàn tất.
- Mirror/KCP đã ở `Assets/Mirror`; package manifest có URP/Input System/TMP/uGUI. Giữ manifest/lock và GUID, không cài thêm một bản Mirror trùng.
- PowerShell cho công cụ kiểm chứng. Domain runner cần .NET SDK/Roslyn: script hiện dùng **SDK 8.0.318, runtime/reference 8.0.21 đi kèm Editor**, qua `-EditorRoot`; không có dự án `dotnet test` riêng để gọi thay script.
- Scene build order đã đăng ký: **MainMenu 0 → Bootstrap 1 → Arena_MVP 2**. MainMenu là điểm vào thường lệ; Bootstrap trực tiếp là đường debug networking cũ.

### Tutorial

Tài khoản mới vào Tutorial ở lần đăng nhập đầu tiên. Bạn cũng có thể mở **Main Menu → Tutorial** để tập lại. Bài tập chạy offline với một người chơi và một mục tiêu đứng yên. Thẻ ở giữa phía dưới hiển thị thao tác, phím đang dùng và thời gian còn lại. Mỗi đảo có **30 giây tập**, đồng hồ dừng khi mở Match Menu. Rơi khỏi khu tập sẽ đưa bạn về điểm bắt đầu của đảo.

1. **Đảo 1** — Xoay camera, đi đến vòng vàng, giữ phím Sprint trong lúc di chuyển rồi quan sát thanh stamina hồi lại. Nhảy, tiến sát và tát trúng bằng phím tấn công chính. Dùng phím phụ ba nhịp đều để đòn vỗ hai tay trúng mục tiêu.
2. **Đảo 2** — Đi gần để nhặt Slipper. Ném nhanh bằng phím chính, đợi dép tập xuất hiện lại, rồi giữ phím phụ để tụ lực. Nhả khi đã tụ đủ lực và ném trúng mục tiêu.
3. **Đảo 3** — Nhặt Broom, bước tới gần và vung trúng bằng phím chính. Đợi hết hồi chiêu, sau đó dùng phím **Throw** (mặc định **G**) để ném chổi và làm trống tay.
4. **Đảo 4** — Nhặt FishGun, đặt tâm ngắm lên mục tiêu và bắn trúng. Giữ phím chính để tiếp tục bắn theo hồi chiêu. Súng tập được thay khi hết đạn.
5. **Đảo 5** — Chọn Slipper, Broom hoặc FishGun. Làm theo hướng dẫn cho món đang cầm để hoàn thành.

Hết giờ, chọn **Retry Island** để tập lại đảo đó hoặc **Leave Tutorial** để về menu. Trong khi tập, dùng **Esc → Match Menu** để tiếp tục, rời bài tập hoặc vào **Settings → Keybind**. Hoàn thành lần đầu sẽ lưu tiến độ. Nếu rời trước khi hoàn thành, lần đăng nhập sau vẫn đưa bạn vào Tutorial. Màn hình kết quả có **Replay Tutorial** và **Return to Main Menu**. Tutorial và các trận đấu đều dùng nhặt tự động khi tay trống. Tutorial cấp lại vũ khí phục vụ bài tập, còn trận đấu dùng đồ đang có trên sân theo luật spawn.

### Single Player

Chọn **Main Menu → Single Player** để đấu với 3 bot qua 5 đảo. Mỗi đảo có 10 giây chuẩn bị. Thứ hạng dựa trên kills trừ deaths, rồi số kills, sát thương và vị trí slot. Giữ **Tab** để xem bảng điểm trong trận. Khi có kết quả, dùng **Play Again** hoặc **Leave Match**.

### Hai client: Editor + Standalone

1. Build Windows Standalone bằng Unity Editor với scene list trên; build lại sau thay đổi protocol, prefab hoặc teleport. Server/Editor/client phải cùng phiên bản mã.
2. Editor mở MainMenu → Play → Multiplayer → **MultiplayerHub → LAN → Create/Host Room**. Host nhận room code CSPRNG **6 ký tự** và có Copy Code trong LobbyRoom. Executable mở Hub, Refresh rồi Join hoặc Join Code. LAN discovery dùng **UDP 47777**; GUI host thử gameplay **7777–7784** khi port bận, còn CLI/dedicated port không tự đổi. Có thể dùng **Direct Connect**, nhập riêng Host/IP và Port (trống port mặc định 7777), admission qua lobby thật; `--arena-*` vẫn là compatibility/debug path. Room code không thay NAT relay.
3. Cả hai Ready; Host Start chỉ mở khi đủ ít nhất 2 người và tất cả Ready. Đợi loading và countdown 3 s, rồi kiểm tra movement/HP/clock trên cả hai. Phòng tối đa 4 người; người thứ 5 nhận room-full notice.
4. Trong standalone, F11 chuyển fullscreen/native ↔ cửa sổ rộng/cao bằng nửa màn hình để đặt cạnh Editor. Kiểm tra độ phân giải cửa sổ ở standalone; Game view trong Editor không phải cửa sổ player độc lập.
5. Sau FIGHT, tiếp cận vũ khí khi tay trống để tự nhặt. Dùng chuột trái để tấn công hoặc bắn theo vũ khí, giữ rồi nhả chuột phải để tụ lực ném Slipper, hoặc dùng G để ném vũ khí đang cầm. Ngắm đạn và đồ ném qua tâm ngắm. Chết sẽ mất trang bị, hồi sinh mặc định sau 3 giây với 10 HP và tay không. [Chi tiết combat](docs/testing/expressive-combat.md).
6. Giữ Tab xem Kills/Deaths/Damage và trạng thái; nhả để ẩn. Lethal hit hiện kill feed hai bên. Đạt 5 kills hoặc hết giờ: input khóa, hiện VICTORY / DEFEAT và bảng xếp hạng theo bốn khóa.
7. Đợi 10 s hoặc Leader bấm Return to Lobby: về phòng cũ, giữ slot nhưng Not Ready; round mới reset điểm/feed. Escape → Leave Match dọn phiên. LAN Listen Host rời đóng room; client rời Dedicated chỉ rời phiên của mình, Leader được chuyển cho người còn lại.
8. Unexpected client disconnect: overlay retry/leave trong grace15s. Reconnect v7 giữ session/resource, reset held move/fire/Shift; chỉ resume khi baseline ACK/commit hoàn tất. Client và server rebuild cùng source/protocol7. Voluntary Leave không giữ grace; Listen Host dừng không thể migrate server sang client.

Chi tiết: [M1 nhiều client](docs/testing/m1-multi-client-testing.md), [lobby governance](docs/testing/m2-lobby-governance.md), [M3.1/TH2](docs/testing/m3.1-match-lifecycle.md), [Fair Weapon Respawn](docs/testing/weapon-respawn-fair-spawn.md), [M3.2 score và rematch](docs/testing/m3.2-scoreboard-and-win-loop.md).

### M5 local: khởi động stack bằng một lệnh

Cần Go 1.23+ trên `PATH` và Windows player build cùng revision (`tools/Build-WindowsStandalone.ps1`). Double-click `tools\Start-LocalOnlineStack.bat`, hoặc chạy từ root repo:

```powershell
.\tools\Start-LocalOnlineStack.bat
.\tools\Start-LocalOnlineStack.ps1 -ServerExe '.\Builds\WindowsStandalone\SmallArena.exe' -DirectoryPort 18080 -GamePort 7777
```

Helper build Go trước, đợi `/healthz` tối đa 30s rồi launch Dedicated Server. Default: Directory `http://127.0.0.1:18080`, KCP `127.0.0.1:7777`, room `LACAL2` / `Local Test Arena`, 4 players. `LOCAL1` không hợp lệ vì alphabet RoomCode loại `O`/`1`; dùng `-RoomCode ABC234` để đổi. `-RoomName` đổi tên phòng; `-MaxPlayers` hiện chỉ nhận `4`.

SQLite nằm tại `%LOCALAPPDATA%/SmallArena/local-online-stack/auth.db` (gitignored), giữ dữ liệu giữa các lượt trừ khi dùng `-ResetDb`; dừng stack trước khi reset. Management token CSPRNG 32-byte mới mỗi lượt chỉ truyền qua môi trường/CLI, không hardcode, không lưu file hay in ra summary; môi trường shell gọi được khôi phục.

Client chạy riêng với `--directory-url http://127.0.0.1:18080`, vào AuthMenu đăng ký/đăng nhập rồi Multiplayer → Online. Đợi console Dedicated báo đăng ký room trước khi Create Room. Ctrl+C tại console Dedicated trước, rồi console Go; summary có PID console và lệnh force-stop theo từng process tree nếu cần. Đóng launcher không tự dừng hai service. Đây là loopback dev, không phải cấu hình triển khai WAN.

### M5 local: Go + Dedicated + Client (ba terminal, thao tác thủ công)

Chạy từ root repo, dùng binary Windows đã build cùng revision. Các lệnh dưới đây là hướng dẫn, không phải evidence đã chạy trong PR docs. `127.0.0.1` chỉ phục vụ cùng máy; LAN/Internet cần public host reachable và cấu hình firewall/TLS riêng.

**Terminal A — Go Room Directory + Auth (Go 1.23+):**

```powershell
Push-Location services/room-directory
$env:ROOM_DIRECTORY_ADDR = '127.0.0.1:18080'
$env:AUTH_DB_PATH = Join-Path (Get-Location) 'data/smallarena.db'
$secret = Read-Host 'Management token (nhap cung gia tri o terminal B)' -AsSecureString
$env:ROOM_DIRECTORY_AUTH_TOKEN = [Net.NetworkCredential]::new('', $secret).Password
go run ./cmd/room-directory
# Ctrl+C de graceful shutdown; sau khi process dung:
Pop-Location
```

Không in secret/token ra console, không commit SQLite/WAL/SHM. Folder DB mới được tạo private; POSIX yêu cầu parent 0700/file0600, Windows cần bảo vệ NTFS ACL. Accounts/auth sessions persist; room registry không persist. Xem [Go API và env đầy đủ](services/room-directory/README.md).

**Terminal B — Dedicated Online, vẫn chưa phải chứng nhận public WAN:**

```powershell
$secret = Read-Host 'Management token (cung gia tri terminal A)' -AsSecureString
$env:SMALLARENA_DIRECTORY_TOKEN = [Net.NetworkCredential]::new('', $secret).Password
.\Builds\WindowsStandalone\SmallArena.exe -batchmode -nographics `
    --dedicated-server --port 7778 --public-host 127.0.0.1 `
    --room-code ABC234 --room-name 'Dev Online' --max-players 4 `
    --directory-url http://127.0.0.1:18080
```

`--directory-token` là flag được hỗ trợ, tương đương `SMALLARENA_DIRECTORY_TOKEN`; ưu tiên env để không đưa secret vào process arguments/history. CLI thắng env. `--room-code` có thể bỏ để sinh tự động; nếu đặt, phải là 6 ký tự hợp lệ và không trùng room khác. `--max-players` hiện chỉ nhận 4. Production root/lobby được giữ, không dùng Bootstrap debug để thay dedicated.

**Direct Dedicated không dùng Go, dành local/LAN/dev:**

```powershell
Remove-Item Env:SMALLARENA_DIRECTORY_URL -ErrorAction SilentlyContinue
.\Builds\WindowsStandalone\SmallArena.exe -batchmode -nographics `
    --dedicated-server --port 7778 --room-name 'Dev Direct' --max-players 4
```

Không truyền `--directory-url`; dedicated không đọc fallback `ClientDirectory.json`. Đây là phương án thay terminal B ở trên, không chạy hai listener cùng port. Client chọn Hub → Direct Connect, nhập Host `127.0.0.1`, Port `7778` (máy khác dùng IP server). LAN Listen Host chỉ cần GUI LAN → Create Room, không cần process Dedicated hoặc Go.

**Terminal C — client Online:**

```powershell
Remove-Item Env:SMALLARENA_DEDICATED_SERVER -ErrorAction SilentlyContinue
.\Builds\WindowsStandalone\SmallArena.exe --directory-url http://127.0.0.1:18080
```

Client URL: **CLI `--directory-url` > env `SMALLARENA_DIRECTORY_URL` > `StreamingAssets/ClientDirectory.json` > Online unavailable**. JSON chỉ chứa public URL: `{"directoryUrl":"https://directory.example.com"}` (thay bằng URL triển khai thật); source file ở `Assets/StreamingAssets/ClientDirectory.json`, player file ở `SmallArena_Data/StreamingAssets/ClientDirectory.json`. Không đặt secret, user tokens hoặc owner proof vào file. HTTP chỉ được client validator chấp nhận trên loopback. Env có mặt với giá trị rỗng tắt fallback; hành vi gán env rỗng phụ thuộc PowerShell/OS, không dùng nó thay việc kiểm tra config.

M6-UI-09 yêu cầu đăng nhập trước cả Tutorial, Singleplayer, LAN, Direct Connect và Online. Cấu hình cùng dịch vụ Auth cho các máy LAN. Host và người vào phòng phải liên lạc được với dịch vụ khi vào. Client và Dedicated cần cùng gameplay protocol 12. Luồng Online giữ ticket và owner claim hiện hành. Đường dẫn HTTP ngoài loopback yêu cầu HTTPS, KCP vẫn chưa mã hóa.

Settings đồng bộ theo User ID. Độ phân giải, fullscreen và VSync chỉ lưu tại máy. Khi đồng bộ lỗi, tiếp tục chơi và chọn Retry trong Settings. Xem [API, migration và xử lý xung đột](services/room-directory/README.md#m6-ui-09).

### Lộ trình M5 và trạng thái xác minh

| Hạng mục | Phạm vi | Trạng thái tại lần kiểm tra |
|---|---|---|
| M5-03 | Go HTTP directory, reporter, Online Hub | Đã có trên main |
| M5.4-A | Go Auth, SQLite, tokens/hash limits | Đã merge PR #82 trên main `b6af258` |
| M5.4-B | Authenticated allocation, quota, single-use tickets | Đã merge; không đổi Directory REST v5 |
| M5.4-C | Mirror server ticket admission, identity/presence mapping | Đã merge; Dedicated Guest mặc định fail-closed |
| M5.4-D/D2/D3 | Login/Register, RAM-only tokens, AuthMenu/MainMenu/profile UX | Đã merge; D3 PR #89 |
| Arena Islands & Sprint (PR #88) | 5 đảo, shared SprintRules, ReconnectProtocol7 | Đã merge `bd3e012`; không tạo milestone mới hoặc tự đóng acceptance |
| M5.4-E | HTTPS control-plane guard, trusted proxy/internal token/security gate | Đã merge PR #90; **không** chứng nhận encrypted KCP/VPS/WAN |

Chi tiết quyết định và acceptance gates: [SEC-ADR-01–07](docs/architecture/m5-4-security-auth-adr.md). Số test dưới đây là evidence lịch sử, không phải kết quả chạy lại trong PR này.

## 5. Kiểm thử và biên dịch

### Evidence lịch sử — PR #60

[CI run #89](https://github.com/tasdus-117/SE2026-T17/actions/runs/46928523235) tại `1c9b641a285c05bfb1783f76d8ffb4c57d677289` ngày 02/12/2026:

| Bộ kiểm chứng | Kết quả tại SHA trên |
|---|---|
| EditMode project | **369/369 passed**, 0 failed, 0 skipped |
| PlayMode project | **535/535 passed**, 0 failed, 0 skipped |
| PlayMode gồm package | **539 total: 537 passed, 0 failed, 2 vendor skipped**; trong pass có 2 vendor tests |
| Strict compilation | **7/7 project assemblies**, warnings-as-errors; build Windows x64 Mono thành công |

Đây là evidence CI đã có, không phải kết quả chạy lại khi sửa docs. XML floors vẫn **261 EditMode / 406 project PlayMode** (408 PlayMode pass tổng), không đổi theo số test hiện hành. Full details và giới hạn smoke ở [single-weapon-orbit](docs/testing/single-weapon-orbit.md).

### Evidence lịch sử — network adapters 22/11/2026

Các tổng dưới đây thuộc baseline adapters cũ, không phải tổng hiện tại; có XML/log và manifest SHA-256 nguồn/asset/metadata của bản sao kiểm chứng:

| Bộ kiểm chứng | Kết quả lịch sử |
|---|---|
| EditMode của nhóm | **261/261 đạt**, 0 lỗi, 0 skip |
| PlayMode của nhóm | **406/406 đạt**, 0 lỗi, 0 skip |
| PlayMode gồm package | **410 tổng: 408 đạt, 0 lỗi, 2 skip vendor** |
| Strict compilation | **7/7 asmdef**, 0 lỗi/cảnh báo compiler mã nhóm; native import/Mirror weaving thành công |
| Kiểm chứng loot mới | **25 Domain + 6 PlayMode**, đã nằm trong tổng; có ca đợi thật 30 s và 20 chu kỳ respawn |
| Kiểm chứng M3.2 mới | **24 Domain + 7 PlayMode**, đã nằm trong tổng; thêm 7 ca cấu hình hợp lệ/không hợp lệ. Có scoring/replication, Tab/feed/result, nonzero-score reset và round hai giữ nguyên connection. |
| Kiểm chứng Audit F1–F3 mới | Thêm **5 EditMode + 11 PlayMode**, nâng ca InitialState thành assertion hành vi thật; focused **56/56** đạt. F1 được xác nhận đã có guard đúng từ M3.1; F2/F3 có bằng chứng Red trước fix. |
| Kiểm chứng adapters | **20 EditMode + 9 PlayMode mới**, đã nằm trong tổng; current main còn có test TV3 #22. Wire/authority/age/replay, held-fire/cursor, HUD, life/session feedback/context và Lobby reset đều có native assertions. |

Hai skip thuộc package Input System, mouse Windows/RDP, lý do `Unstable due to 1252825`; không tính thành pass. Native M3.1/loot dùng Host hoặc client engine thật cùng connection/observer guest ảo. Kết quả hai cửa sổ/KCP và các giới hạn được ghi riêng trong từng báo cáo, không suy từ số test native.

### Unity Test Runner và CLI

Trong Editor: mở **Test Runner**, chọn EditMode → Run All và PlayMode → Run All. Trên Windows, chạy block sau từ gốc repository **đã đóng Editor**, hoặc từ một bản sao riêng đã đồng bộ sạch; không chạy hai Editor trên cùng project. Các lệnh thực thi tuần tự và kiểm exit code:

```powershell
$editorRoot = 'C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor'
$projectPath = (Get-Location).Path
$resultRoot = Join-Path $projectPath 'TestResults/Local'
$logRoot = Join-Path $projectPath 'Logs'
New-Item -ItemType Directory -Force -Path $resultRoot, $logRoot | Out-Null

foreach ($platform in @('EditMode', 'PlayMode')) {
    $xml = Join-Path $resultRoot ($platform.ToLowerInvariant() + '-results.xml')
    $log = Join-Path $logRoot ('Local-' + $platform + '.log')
    $arguments = @('-batchmode', '-nographics',
        '-projectPath', ('"{0}"' -f $projectPath), '-runTests', '-testPlatform', $platform,
        '-testResults', ('"{0}"' -f $xml), '-logFile', ('"{0}"' -f $log))
    $process = Start-Process -FilePath (Join-Path $editorRoot 'Unity.exe') `
        -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw "$platform failed: exit $($process.ExitCode). See $log" }
}
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Assert-UnityTestResults.ps1 -ResultsRoot $resultRoot
```

Không thêm `-quit` vào `-runTests`. Nếu license trả exit 198, kích hoạt lại trong Unity Hub trước khi chạy lại. Lọc riêng bằng `-testFilter SmallArena.Tests.EditMode.FairLootSpawnTests` hoặc `SmallArena.Tests.PlayMode.WeaponRespawnAndObstaclesTests`; suite đầy đủ mới bao phủ các regression M1/M2/M3.1.

### Công cụ cục bộ trước PR

```powershell
$editorRoot = 'C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor'
git diff --check
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-Scaffold.ps1 -EditorRoot $editorRoot
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Compile-UnityAssemblies.ps1 -EditorRoot $editorRoot
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Run-DomainTests.ps1 -EditorRoot $editorRoot
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-ArenaLayout.ps1 -EditorRoot $editorRoot
```

Roslyn compiler coi cảnh báo mã nhóm là lỗi; baseline PR #60 có **369 Domain/EditMode cases**. Domain runner dùng SDK của Editor, không thay native Test Runner. Layout verifier kiểm YAML/scene/prefab; dùng `-SkipCompilation` cho thay đổi docs-only để tránh compile assemblies. Báo cáo thô/log nằm trong `TestResults/` và `Logs/` bị ignore; kết quả phải gắn SHA và phạm vi chạy, không cộng evidence lịch sử thành một run mới.

## 6. Tài liệu liên quan

| Chủ đề | Nguồn |
|---|---|
| Kiến trúc và authority | [Cấu trúc](docs/architecture/structure.md), [Authority](docs/architecture/authority.md), [Protocol](docs/protocol/protocol.md) |
| Kết nối và movement | [TV1.1](docs/architecture/tv1.1-network-lifecycle.md), [TV1.2](docs/architecture/tv1.2-server-movement.md), [M1 verification](docs/testing/tv1.3-results.md) |
| Lobby, combat, navigation | [M2 lobby](docs/architecture/m2-lobby-rooms.md), [Combat/HUD](docs/architecture/network-combat-and-hud.md), [Melee/F11](docs/testing/melee-reliability-and-display.md), [Pause/teardown](docs/testing/in-game-menu-and-teardown.md) |
| Arena và loading | [TV3.1 arena](docs/testing/tv3-1-open-arena.md), [Lobby → Arena](docs/testing/lobby-arena-loading.md) |
| Runtime và kết quả theo mốc | [M3.1 + TH2](docs/testing/m3.1-match-lifecycle.md), [Fair Weapon Respawn: 205/337](docs/testing/weapon-respawn-fair-spawn.md), [M3.2 score/rematch: 236/344](docs/testing/m3.2-scoreboard-and-win-loop.md) |
| Audit lịch sử | [F1 #15 / F2 #16 / F3 #17: spawn barrier, timeout và offline readiness — 241/355](docs/testing/audit-f1-f2-f3.md) |
| Network adapters lịch sử | [TV1–TV3: held-fire, authoritative raycast/presentation — 261/406](docs/testing/network-adapters-tv3.md) |
| Gameplay hiện hành / lịch sử | [Expressive combat: Slipper/Broom/FishGun](docs/testing/expressive-combat.md); [PR #60 single weapon/orbit/reconnect v5 — lịch sử](docs/testing/single-weapon-orbit.md) |
| M5 và auth | [Dedicated/VPS spec lịch sử](docs/architecture/m5-dedicated-server-cd.md), [Security ADR-01–07](docs/architecture/m5-4-security-auth-adr.md), [Go service](services/room-directory/README.md) |
| Vận hành và CI | [Runbook](docs/operations/runbook.md), [Test plan](docs/testing/test-plan.md), [CI setup](.github/workflows/README.md) |
| Âm thanh và bản quyền | [Audio credits (CC0 / CC-BY 4.0)](docs/audio/credits.md) |

Một số tài liệu chứa scaffold, ví dụ hoặc evidence theo mốc. Dùng README này, expressive-combat và Security ADR cho source/status hiện tại; PR #60/M3/PR #58 là lịch sử theo SHA riêng, không dùng mô tả Club/Gun, Q/ammo/hitscan cũ làm luật hiện hành.
