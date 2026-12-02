# Small Arena (GAME-3D-03) — SE2026-T17

Arena 3D góc nhìn thứ ba, tối đa **4 người/phòng**, dùng **Unity 6000.6.8f1**, **Mirror 96.0.1 + KCP Transport**, URP, New Input System và TextMeshPro/uGUI. Server quyết định vị trí, sát thương, HP, pickup, vòng đời và thời gian trận; client gửi ý định và hiển thị trạng thái được đồng bộ.

Baseline runtime: main `1c9b641a285c05bfb1783f76d8ffb4c57d677289` (PR #60, sau PR #57 reconnect, #58–#59 combat). M1–M3 và M4.1–M4.4 đã tích hợp; PR #13 movement và #39 cooldown đã merge. [Single weapon/offline/orbit](docs/testing/single-weapon-orbit.md) là tham chiếu gameplay hiện hành; [contract/runtime](docs/protocol/tv2-004-contracts.md) và [M4 contracts](docs/protocol/tv1-m4-contracts.md) giữ ranh giới giao thức. Implemented không đồng nghĩa đã nghiệm thu LAN/visual: #24 oracle, #26 cửa sổ thật và #27 vẫn cần chốt trên cùng SHA/build.

## 1. Tính năng và trạng thái hiện tại

| Phần | Hành vi đã triển khai |
|---|---|
| Lobby M2 + Hub M4 | MainMenu → MultiplayerHub → LobbyRoom; LAN discovery/public list, Join Code và Copy Code. Bốn slot đồng bộ ID/Host/Ready; chỉ Host Start khi ≥2 người và tất cả Ready. Người thứ 5 bị từ chối, kể cả khi slot đang được giữ trong reconnect grace. |
| Di chuyển và camera | Mouse orbit; WASD theo camera forward/right trên XZ, tối đa 5 m/s; Space nhảy khi grounded. Server clamp intent và mô phỏng CharacterController theo FixedUpdate; client không quyết định pose. Nhìn quanh khi đứng yên không tự xoay actor. |
| HP và single-weapon loadout | **10 HP**, unarmed **1 DMG**; một weapon slot: **Club 12 uses / 2 DMG** hoặc **Gun 12 rounds / 1 DMG**. Cooldown **1,0 s**, melee reach **1,8 m**; miss cũng tiêu hao use/round. Club hết use thì vỡ; gun hết đạn vẫn chiếm slot. Không reload, reserve ammo, ammo pickup hoặc Q toggle. |
| Aim/held-fire | Giữ **LMB**, aim ngang theo tâm màn hình/camera yaw; pitch chỉ đổi góc nhìn. Multiplayer qua `IShotIntentSink` → reliable owner Command → life/phase/generation/baseline ACK/sequence/age ≤0,25 s/cooldown/aim gate. Gun projectile **24 m/s**, range **30 m**, swept collision server chặn cover. J là fresh attack legacy; không dùng J để chứng nhận đường LMB/projectile. Click UI không attack; Esc mở menu và nhả cursor. |
| Pickup, throw và replenishment | **E** trong 1,5 m, claim atomic phía server; đang cầm weapon thì không nhặt weapon thứ hai. **G** ném weapon, contact damage 1 tối đa một lần; nhặt lại giữ ammo/durability/cooldown. Production bật ranged, khởi tạo club/gun và bổ sung mỗi 30 s khi dưới **4 world weapon pickups**, tính cả dropped weapons. Không có chỗ an toàn thì retry. Melee-only giữ lease riêng: carrier loss hoặc club vỡ mới bắt đầu full delay 30 s. |
| Fair Weapon Respawn | Server xét 24 candidate trên đúng sàn, tránh cover/tường/player, biên sàn 1 m và clearance 0,9 m; chọn **Maximin** khoảng cách X/Z tới người Alive gần nhất. Không có điểm an toàn thì chờ/retry; Ended hủy pending respawn. |
| Match Lifecycle M3.1 + audit | `WaitingForPlayers → Countdown → InProgress → Ended`; binding **Connection–Session–Participant–Life**, clock `MM:SS` đồng bộ. Mặc định spawn grace 10 s, countdown 3 s, trận 180 s; chỉ InProgress + Alive được di chuyển/đánh/nhặt/chịu fall damage. Peer chưa spawn quá hạn bị loại; trước FIGHT còn dưới 2 người hợp lệ thì abort về Lobby, không tạo winner/score. |
| Chết và hồi sinh | Mặc định respawn sau 3 s tại marker an toàn, đầy HP/base damage và life ID mới; từ chối command của mạng sống cũ. `ArenaNetworkTransform` teleport đồng bộ physics, xóa interpolation cũ và giữ lịch sử delta compression để sửa TH2. Có cấu hình stocks hữu hạn; mặc định vô hạn. |
| Arena TV3 | `Arena_MVP`: sàn mở 16×16 m, 3–6 vật cản Cube/Sphere/Capsule sinh theo server và đồng bộ collider layout qua SyncList. Falling dưới Y=-5 gây chết trên server; spawn tránh cover và mép sàn. |
| Score và kết quả M3.2 | Server ghi Kills/Deaths/actual DamageDealt; sort Kills DESC → Deaths ASC → Damage DESC → SlotIndex ASC. Đạt 5 kills, hết giờ hoặc finite-life kết thúc sẽ chốt Rank 1/Winner. Giữ Tab xem bảng điểm, kill feed fade sau 4 s, result VICTORY / DEFEAT — Rank #X. |
| HUD và điều hướng | HUD HP/damage, overhead health, clock/phase/respawn; Escape mở menu, Resume hoặc Leave Match với teardown Host/Client. Room mode Ended đợi 10 s hoặc Host Return to Lobby: giữ connection/slot, reset Ready, bắt đầu round mới với điểm 0. |
| Hiển thị và offline | F11: FullScreenWindow native ↔ Windowed **nửa chiều rộng/cao** màn hình. Single Player dùng chung finite loadout, projectile/throw, placement/replenishment và HUD qua offline adapters; giữ Bot, readiness, Victory/Defeat và replay, không khởi động Mirror. |
| Retained-session reconnect M4.3 | **ReconnectProtocol v5**, unexpected disconnect giữ participant/score/LifeId/body trong grace mặc định **15 s**. Token CSPRNG + verifier, `BindingGeneration` fencing; baseline snapshot/ACK và server commit xong mới mở movement/fire. Voluntary Leave cleanup ngay; không host migration hoặc phục hồi credential sau process restart. |
| Offline readiness | Initializing/readiness Fail khóa movement/jump/attack/pickup; input vẫn khởi tạo. GameManager cấp quyền sau Playing; readiness probe kiểm technical readiness độc lập để tránh vòng phụ thuộc. |
| Authoritative presentation TV3 | `IPlayerPresentationSource` map HP/life/buff/cooldown/K/D/Damage/Rank/clock/phase/result/rejection từ state replicated; HUD bind thật qua PlayerPresentationBinding. Context/revision và feedback reset khi respawn/despawn/round/Lobby; không dự đoán HP hoặc hit. |

Server runtime tạo snapshot `GameplayConfiguration` phù hợp arena 10 HP/1 DMG. Constructor mặc định của model TV2 `rules-v0.1` vẫn là 100 HP/25 damage; không dùng các giá trị đó để mô tả tuning arena hiện hành.

Room directory/code và retained-session reconnect đã triển khai cho LAN; chưa chứng nhận Internet matchmaking, NAT relay, host migration, client prediction/reconciliation hoặc Dedicated Server build. Native loopback không thay kiểm chứng nhiều OS process/KCP/LAN/latency. PREP-02 cần chốt E/G parity và test reconnect khi flight đang bay; PREP-03 cập nhật harness/oracle; PREP-04 nghiệm thu Radmin VPN/LAN nhiều PC. Xem [baseline PR #60](docs/testing/single-weapon-orbit.md); các báo cáo M3 giữ giá trị lịch sử theo SHA riêng.

## 2. Kiến trúc và thư mục

Có đúng **7 asmdef của nhóm**: năm production và hai test. `SmallArena.Client.UI` là **namespace trong SmallArena.Client**, không có asmdef riêng.

```text
Assets/_Project/
|-- Scenes/                 MainMenu.unity, Bootstrap.unity, Arena_MVP.unity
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
4. [Unity CI](.github/workflows/unity-ci.yml) có bốn job ID: `diff` (**Git diff**), `static` (**Static quality**, matrix Ubuntu/Windows), `unity` (**Unity EditMode and PlayMode**) và `quality` (**CI Quality Gate**). Job `unity` trên **windows-2022** chạy GameCI `testMode: all`, kiểm hai XML, strict compiler cho 7 asmdef, cấu hình vật lý/URP và arena/prefab; sau khi các gate đạt, build production **Windows x64 Mono** trong cùng job, tái sử dụng Windows Editor image đã pin digest và Library đã import. Hai bước XML dùng `if: always()`, giữ minimum 261 EditMode/408 PlayMode pass, trong đó project pass floors là **261/406**, không cho project skip; hai vendor skip được kiểm theo policy và không tính pass. Test artifacts giữ 7 ngày. Xem [CI Phase 1–2](docs/ci/ci-pipeline.md).
5. PR chỉ thay đổi đường dẫn khớp `docs/*` hoặc `*.md` được classifier bỏ qua **toàn job `unity`**, gồm cả tests và Windows build; **Git diff**, **Static quality** và **CI Quality Gate** vẫn chạy. Code/asset/tool/workflow PR và mọi push `main` yêu cầu Unity verification thành công. PR từ fork cần Unity thì job này bị skip do không có secrets và quality gate không đạt; thành viên review rồi đưa lên nhánh nội bộ để kiểm chứng có license. CI dùng `UNITY_LICENSE`, `UNITY_EMAIL`, `UNITY_PASSWORD`; xem [hướng dẫn CI](.github/workflows/README.md). Production build kiểm output/BuildReport, đóng ZIP kèm SHA256/source commit và giữ player/build diagnostics 3 ngày; không còn job Ubuntu cross-build riêng. CI giới hạn **Phase 1 + Phase 2**, chưa tự phát hành player/server hoặc chạy harness nhiều process. Xem [CLI build và artifact](docs/ci/ci-pipeline.md#7-phase-2--windows-standalone-build). Branch protection cần quản trị viên cấu hình; YAML không chứng minh một lượt CI đã thành công.

Commit mã, asset + `.meta`, `Packages/`, `ProjectSettings/` và tài liệu. Không commit `Library/`, `Temp/`, build binaries, `TestResults/`, log hoặc secrets. `AGENTS.md` được track để hướng dẫn review; `PROJECT_CONTEXT.md` là context local bị ignore, không phải dependency của fresh clone. Giữ quy ước PascalCase; tránh gom mọi trách nhiệm vào một NetworkPlayer monolith.

## 4. Quickstart

### Chuẩn bị

- Unity Hub với **Unity 6000.6.8f1** đã kích hoạt license; Windows Build Support cho bài thử Editor + Windows Standalone. Mở đúng gốc có `Assets/`, `Packages/`, `ProjectSettings/`, chờ import và Mirror weaving hoàn tất.
- Mirror/KCP đã ở `Assets/Mirror`; package manifest có URP/Input System/TMP/uGUI. Giữ manifest/lock và GUID, không cài thêm một bản Mirror trùng.
- PowerShell cho công cụ kiểm chứng. Domain runner cần .NET SDK/Roslyn: script hiện dùng **SDK 8.0.318, runtime/reference 8.0.21 đi kèm Editor**, qua `-EditorRoot`; không có dự án `dotnet test` riêng để gọi thay script.
- Scene build order đã đăng ký: **MainMenu 0 → Bootstrap 1 → Arena_MVP 2**. MainMenu là điểm vào thường lệ; Bootstrap trực tiếp là đường debug networking cũ.

### Single Player

1. Mở `Assets/_Project/Scenes/MainMenu.unity`, nhấn Play → **Single Player**.
2. Chuột orbit camera; WASD theo camera yaw, Space nhảy grounded. Giữ LMB attack theo hướng ngang tâm màn hình; E nhặt club/gun, G ném. HP 10; unarmed D1, club D2/12 uses, gun D1/12 rounds. Không có Q/reload/ammo pickup; gun rỗng phải ném bỏ trước khi nhặt weapon khác.
3. Bot chết → Victory; rơi void → Defeat. Dùng Play Again hoặc Main Menu; Escape mở menu/Resume/Leave Match. Tutorial hiện vẫn Coming Soon.

### Hai client: Editor + Standalone

1. Build Windows Standalone bằng Unity Editor với scene list trên; build lại sau thay đổi protocol, prefab hoặc teleport. Server/Editor/client phải cùng phiên bản mã.
2. Editor mở MainMenu → Play → Multiplayer → **MultiplayerHub → Host Room**. Host nhận room code CSPRNG **6 ký tự** và có Copy Code trong LobbyRoom. Executable mở Hub, Refresh public room list rồi Join, hoặc nhập code → Join Code; không cần nhập IP. LAN discovery dùng **UDP 47777**, gameplay KCP mặc định **UDP 7777**; cho phép các cổng qua firewall trên LAN. Code chỉ resolve khi directory/discovery tới được host, không thay NAT relay. Raw-IP/`--arena-*` là compatibility/debug path.
3. Cả hai Ready; Host Start chỉ mở khi đủ ít nhất 2 người và tất cả Ready. Đợi loading và countdown 3 s, rồi kiểm tra movement/HP/clock trên cả hai. Phòng tối đa 4 người; người thứ 5 nhận room-full notice.
4. Trong standalone, F11 chuyển fullscreen/native ↔ cửa sổ rộng/cao bằng nửa màn hình để đặt cạnh Editor. Kiểm tra độ phân giải cửa sổ ở standalone; Game view trong Editor không phải cửa sổ player độc lập.
5. Sau FIGHT, nhả rồi giữ LMB, xoay camera để aim ngang tâm màn hình. E nhặt, G ném; một slot Club 12 uses/D2 hoặc Gun 12 rounds/D1. Cooldown 1 s; melee 1,8 m, projectile 24 m/s/range30 m. Miss vẫn tiêu hao resource; throw/recovery không refill hoặc reset deadline. Weapon replenish dưới cap4 mỗi30s theo placement Maximin. Chết mất loadout, respawn mặc định3s với10HP/unarmed. Xem [combat PR #60](docs/testing/single-weapon-orbit.md).
6. Giữ Tab xem Kills/Deaths/Damage và trạng thái; nhả để ẩn. Lethal hit hiện kill feed hai bên. Đạt 5 kills hoặc hết giờ: input khóa, hiện VICTORY / DEFEAT và bảng xếp hạng theo bốn khóa.
7. Đợi 10 s hoặc Host bấm Return to Lobby: cả hai trở về phòng cũ, giữ slot nhưng Not Ready. Ready/Start lần nữa, điểm/feed phải reset. Escape → Leave Match vẫn dọn phiên; Host rời dừng server và client quay về menu.
8. Unexpected client disconnect: overlay retry/leave trong grace15s. Reconnect v5 giữ session/resource, reset held input; chỉ resume khi baseline ACK/commit hoàn tất. Hai build phải cùng protocol. Voluntary Leave không giữ grace; host dừng không thể migrate sang client.

Chi tiết: [M1 nhiều client](docs/testing/m1-multi-client-testing.md), [lobby governance](docs/testing/m2-lobby-governance.md), [M3.1/TH2](docs/testing/m3.1-match-lifecycle.md), [Fair Weapon Respawn](docs/testing/weapon-respawn-fair-spawn.md), [M3.2 score và rematch](docs/testing/m3.2-scoreboard-and-win-loop.md).

## 5. Kiểm thử và biên dịch

### Baseline hiện hành — PR #60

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
| Runtime post-PR #60 | [Single weapon/offline/orbit, finite loadout và reconnect v5](docs/testing/single-weapon-orbit.md) |
| Vận hành và CI | [Runbook](docs/operations/runbook.md), [Test plan](docs/testing/test-plan.md), [CI setup](.github/workflows/README.md) |

Một số tài liệu cũ chứa scaffold, ví dụ hoặc evidence theo từng mốc. Dùng README này và single-weapon-orbit cho baseline PR #60; M3.1/loot/M3.2 và PR #58 là lịch sử theo SHA riêng, không dùng mô tả Q/ammo/hitscan cũ làm luật hiện hành.
