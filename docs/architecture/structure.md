# Cấu trúc và trách nhiệm

## Kiến trúc M5 và trạng thái triển khai

[M5 Dedicated Server, Go Room Directory và VPS/CD](m5-dedicated-server-cd.md) giữ thiết kế/audit lịch sử `64d1c655`. Baseline **main `9b41173ec0607adaad5018a418435592b9f675ed` (12/12/2026)** có dedicated build/boot, dynamic leader, HTTP directory và **M5.4-A–E đã merge**: Auth/SQLite, user quota/tickets, Mirror verified admission, AuthMenu/MainMenu và HTTPS/trusted proxy control-plane guard. [Security ADR](m5-4-security-auth-adr.md) giữ trust boundaries và Guest policy. PR #88 Arena Islands & Sprint merge `bd3e012`, M5.4-E merge #90; secure KCP/WAN, Linux/VPS acceptance và CD không được coi đã nghiệm thu.

## Trạng thái sau di trú

Baseline kiểm tra `9b41173`: M1–M4 đã tích hợp, gồm LAN/HTTP directory/Hub, retained reconnect và finite-weapon offline/online. [Arena/Sprint/source/QA/debt](../testing/arena-islands-sprint-baseline.md) mô tả 5 đảo relief, gap2,4m, 12–15 obstacles, Sprint authoritative và Offline parity. [Expressive combat](../testing/expressive-combat.md) giữ tuning Slipper/Broom/FishGun; [PR #60](../testing/single-weapon-orbit.md) giữ evidence cũ. [Protocol](../protocol/protocol.md) và [TV2 contracts](../protocol/tv2-004-contracts.md) phân biệt hiện hành/lịch sử; [di trú](main-migration-audit.md) giữ source/GUID/namespace lịch sử. `PROJECT_CONTEXT.md` local/ignored, không phải dependency fresh clone.

Scene production: **Bootstrap0 → AuthMenu1 → MainMenu2 → Arena_MVP3**; headless/dedicated/automated CLI giữ bypass tương tác AuthMenu. GameManager/readiness ở Server/Simulation; Health/combat/pickup ở Server/Combat; local PlayerController/camera ở Client/Presentation; input ở Client/Input; HUD/menu ở Client/UI. `ArenaTerrain`/`SprintRules` thuộc Shared.Domain thuần C#; `ArenaTerrainSurface` Networking dựng MeshCollider giống nhau Client/UNITY_SERVER, visuals tách `!UNITY_SERVER`; `SprintSpeedFx` Client/UI chỉ local. Không thêm asmdef/tham chiếu Client↔Server.

[TV1.1](tv1.1-network-lifecycle.md) thêm ArenaNetworkManager/NetworkPlayer. [TV1.2](tv1.2-server-movement.md) thêm MovementInput, NetworkMovement và ServerPlayerMovement; ArenaNetworkTransform thực hiện ServerToClient replication và teleport qua NetworkTransformReliable. OfflineMatchScope tách actor/HUD offline. NetworkCombat/NetworkHealth nối Domain với server runtime; MatchSessionRuntime dùng OnlineMatch/OnlineCharacterState qua ServerMatchLifecycleController. **ReconnectProtocol v7 đã triển khai**: grace mặc định15s, retained participant/body/score/LifeId, token CSPRNG/verifier, `BindingGeneration` fencing và baseline snapshot/ACK + server commit trước input unlock. Snapshot sender cap `min(8192 bytes, reliable transport maximum)`, gồm weapon/ammo/durability và loot/flight state. Voluntary Leave không giữ grace; không host migration/process-restart recovery hoặc chứng nhận Internet. Báo cáo M1 là lịch sử theo baseline riêng.

M4 admission qua `ArenaRoomDirectory`/`IRoomBrowserPort`: MainMenu → MultiplayerHub → LobbyRoom, public LAN discovery UDP47777, room code CSPRNG6 ký tự và code+room-instance admission trước roster. `ServerReconnectController` giữ slot trong grace; client `ArenaReconnect`/overlay reset held input, chờ replicated world/baseline rồi ACK. Shared.Domain và Shared.Protocol vẫn engine-free; Networking không reference ngược Server/Client. Production bật ranged; một slot Slipper/Broom12 uses hoặc FishGun12 rounds, server swept projectiles và offline adapters dùng shared rules. Implemented không thay thế nghiệm thu #24/#26/#27 trên cùng SHA/build.

M2 TV1 bổ sung LobbyMessages trong Networking, LobbyRoom/ServerLobbyController trong Server/Sessions, view/controller UI trong Client/UI và ArenaNetworkRoot prefab cho MainMenu. [Phòng chờ cơ bản](m2-lobby-rooms.md) đã kiểm chứng Host/Join/Ready/Start và capacity bốn người; [kết quả native/standalone](../testing/m2-lobby-results.md) ghi rõ phạm vi. Bootstrap M1 trực tiếp và các tính năng offline vẫn giữ riêng.

## Gốc repository

- `Assets/`: mã và tài nguyên Unity nhập vào project.
- `Assets/_Project/`: nội dung do nhóm sở hữu; tiền tố `_` giúp dễ tìm trong Project view.
- `Assets/ThirdParty/`: tài nguyên ngoài nhóm nếu nhà cung cấp cho phép bố trí ở đây. Package và plugin phải giữ cấu trúc cài đặt chính thức; không ép mọi plugin vào thư mục này.
- `docs/`: tài liệu bàn giao và vận hành, không đóng gói vào game.
- `config/`: mẫu cấu hình chạy cho các môi trường, không chứa mật khẩu hoặc token thật.
- `tools/`: công cụ kiểm thử bên ngoài game.
- `scripts/`: tự động hóa build và chạy; khác với mã C# trong Assets.
- `.github/workflows/`: Unity Phase1+2 gồm diff/static/unity/quality; thêm job Go race/static build độc lập. Windows tests/XML/strict7/layout/Mono build cùng job unity. Docs-only skip unity, job Go vẫn chạy; harness nhiều process chỉ local.
- `Packages/`, `ProjectSettings/`: Unity tạo khi khởi tạo project thật; phải quản lý bằng Git.
- `Library/`, `Temp/`, `Builds/`, `TestResults/`, `reports/`: dữ liệu phát sinh; không commit.

## Scenes

Build settings hiện có MainMenu, Bootstrap và Arena_MVP. MainMenu chứa MultiplayerHub và LobbyRoom UI; không có Lobby.unity riêng. Host/Join qua list/code hoặc production Direct Connect Host + Port; legacy `--arena-*` vẫn riêng cho compatibility/debug. Bootstrap là đường chẩn đoán M1, không thay dedicated production root. Arena_MVP phục vụ trận mạng và mẫu offline qua scope riêng.

## Prefabs

- `Characters/`: Player prefab có định danh mạng và các thành phần nhân vật cần thiết.
- `Combat/`: projectile nếu dùng đạn bay, hiệu ứng và vật thể chiến đấu tái sử dụng.
- `Environment/`: vật cản và thành phần bản đồ dùng nhiều lần.
- `UI/`: dòng người chơi trong lobby, bảng điểm, thanh máu.

Không phải prefab nào cũng là network object. UI và hiệu ứng thuần hiển thị thường không cần đồng bộ thành đối tượng mạng.

## Scripts/Shared

`Domain/` chứa kiểu và quy tắc dùng chung, ví dụ `PlayerId.cs`, `MatchPhase.cs`, `WeaponRules.cs`. Ưu tiên kiểu dữ liệu C# thuần khi thực tế cho phép, tránh phụ thuộc giao diện hoặc Mirror.

`Protocol/` chứa hợp đồng ứng dụng như `PlayerInputCommand.cs`, `FireCommand.cs`, `PlayerSnapshot.cs`, mã lỗi và phiên bản giao thức. Đây là ý nghĩa dữ liệu, không phải nơi mở socket. Server luôn kiểm tra lại dữ liệu dù client dùng cùng kiểu hoặc cùng quy tắc.

## Scripts/Client

- `Input/`: đọc bàn phím/chuột, chuyển thành ý định. Ví dụ `PlayerInputReader.cs`.
- `Presentation/`: camera, animation, âm thanh, hiển thị nhân vật; nội suy và dự đoán nếu triển khai. Ví dụ `PlayerCamera.cs`, `RemotePlayerPresenter.cs`.
- `UI/`: menu, lobby, HUD, bảng điểm và thông báo kết nối. Ví dụ `LobbyView.cs`, `MatchHud.cs`.
- `Networking/`: vòng đời kết nối và yêu cầu reconnect phía client. Ví dụ `ClientConnectionController.cs`.

Runtime không cho pure client mô phỏng CharacterController hoặc ghi official root pose; server mô phỏng rồi replicate ServerToClient. Client không quyết định HP/score/kết quả; input khóa khi chưa baseline ACK/commit.

## Scripts/Server

- `Simulation/`: bước mô phỏng, chuyển động hợp lệ, trạng thái trận, spawn/respawn. Ví dụ `MatchSimulation.cs`, `ServerMovementSystem.cs`.
- `Combat/`: thời gian chờ, đạn, sát thương và kiểm tra trúng. Ví dụ `ServerCombatSystem.cs`, `HitValidator.cs`.
- `Sessions/`: danh sách người chơi, ready, vào/rời phòng, giữ chỗ và phục hồi phiên. Ví dụ `LobbyService.cs`, `ReconnectService.cs`.
- `Validation/`: kiểm tra đầu vào, giới hạn tần suất và điều kiện hợp lệ. Ví dụ `InputValidator.cs`, `CommandRateLimiter.cs`.

Quy tắc cụ thể của combat nằm gần combat; chỉ tách kiểm tra dùng lại sang Validation. Không xây hai bộ quy tắc mâu thuẫn.

Spawn/respawn reserves the complete player clearance AABB against generated obstacles' actual world-space collider bounds, in both offline and server stage placement. Exact capsule collision checks remain additional validation. See [arena spawn clearance regression](../testing/arena-spawn-clearance.md) for the invariant, seed diagnostics and reproduction.

## Scripts/Networking

Đây là lớp nối code game với Mirror, dùng ở hai phía theo trách nhiệm.

- `Transport/`: khởi tạo/kết thúc kết nối, adapter cho callback của framework, chuyển thông điệp sang handler. Ví dụ `ArenaNetworkManager.cs`. Tên thư mục không có nghĩa phải tự viết TCP/UDP hoặc thay thế transport có sẵn của Mirror.
- `Replication/`: các NetworkBehaviour, ánh xạ trạng thái server sang dữ liệu đồng bộ và chuyển input hợp lệ đến server. Ví dụ `NetworkPlayer.cs`, `PlayerStateReplicator.cs`.

`NetworkPlayer` là cầu nối, không phải nơi chứa toàn bộ di chuyển, UI, xác thực và tính sát thương. Lớp Networking không tự quyết định một phát bắn được bao nhiêu điểm.

## Editor/Build

`Scripts/Editor/Build/` chứa mã build chỉ chạy trong Unity Editor, ví dụ `ClientBuild.cs`, `ServerBuild.cs`. Đây không phải logic runtime của server. Thư mục Editor và cấu hình assembly phù hợp giúp tách công cụ Editor khỏi player build.

## Art, Audio, Settings

`Art/` chia Models, Materials, Textures, Animations và VFX. `Audio/` lưu nhạc/âm thanh. `Settings/` lưu asset cấu hình do nhóm tạo: cấu hình vũ khí, trận đấu, hiển thị… Dữ liệu quyết định luật trận đấu được server tải và áp dụng; client sửa bản cục bộ không được làm đổi luật server.

Tránh dùng `Resources/` như kho chứa toàn bộ project. Chỉ thêm cơ chế tải tài nguyên đặc biệt khi có nhu cầu cụ thể.

## Tests và tools

`Tests/EditMode/`: kiểm tra quy tắc thuần, giới hạn input, cooldown, vòng đời phiên.

`Tests/PlayMode/`: kiểm tra tích hợp với scene, vật lý và thành phần Unity. Kiểm thử nhiều tiến trình client/server vẫn cần bộ chạy bên ngoài, không mặc định được chứng minh bằng một PlayMode test.

`tools/load/`: tạo nhiều client hoặc bot kiểm thử. Phải phân biệt tải ở mức giao thức với tải đầy đủ của nhân vật và vật lý.

`tools/latency/`: cấu hình/kịch bản áp dụng delay, jitter, loss. Chọn công cụ phù hợp hệ điều hành và transport; công cụ chỉ làm chậm HTTP không đủ đại diện cho transport game.

`tools/cheat/`: client hoặc bộ phát thông điệp sai luật dùng trong môi trường thử nghiệm do nhóm quản lý.

## Quy mô vừa đủ

Một repository, một Unity project; production CI build Windows x64 Mono player có Host/Client, không chứng nhận Dedicated Server artifact riêng. Không cần microservices/database/Redis/Kubernetes. Reconnect giữ phiên trong RAM; server/process khởi động lại mất phiên, ngoài phạm vi M4 hiện tại.

Các tên file ví dụ trong phần định hướng là gợi ý triển khai; không phải tính năng đã hoàn thành. Danh mục thực tế đã có nằm ở mục “Trạng thái sau di trú” đầu tài liệu và PROJECT_CONTEXT.md.

## [Historical Baseline] Runtime audit 25-Nov-2026

Main74a6c56 chứa adapters #31, raycast/feedback/HUD #37 và harness/XML #38. NetworkShotIntentAdapter và NetworkPlayerPresentationAdapter đã gắn production; [source audit](../testing/tv2-current-contract-audit.md) và [oracle](../testing/tv2-four-player-oracle.md) phân biệt implemented/enabled với approved/accepted. #18 đã closed qua #38; #19 còn cần owner TV3 negative fixtures/review. CI vẫn Phase1+2, localhost harness không chạy như required CI acceptance.
