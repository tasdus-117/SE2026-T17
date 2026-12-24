# M5 — Dedicated Server, Go Room Directory và VPS/CD

> Ghi chú hiện hành **12/12/2026**, main `9b41173`: PR #88 Arena Islands & Sprint đã merge tại `bd3e012` (5 đảo, gap2,4m, Sprint shared, gameplay Protocol7); M5.4-A–E đã merge, E tại PR #90. [Security ADR-01–07](m5-4-security-auth-adr.md) mô tả Auth/tickets/Guest/HTTPS guard thực tế; Directory REST5/RoomOwnerClaim2 độc lập gameplay7. Phần M5-00 và roadmap gốc dưới đây giữ nguyên audit/spec `64d1c655`, không dùng trạng thái PLANNED cũ để phủ nhận code mới hoặc tự đóng milestone. [QA/debt/smoke cùng build Protocol7](../testing/arena-islands-sprint-baseline.md), [M5-03](../testing/m5.03-room-directory.md), [TV3 Hub](../testing/tv3-online-hub.md), [runtime commands](../../README.md). Encrypted KCP, Linux/VPS/Internet/CD acceptance còn mở, Project Owner quyết định nghiệm thu.

> **M5-00: quyết định kiến trúc cho triển khai, chưa phải implementation hoặc nghiệm thu.** Baseline source `origin/main` **`64d1c655a7124e82d7df917ee313695887f3e9d5`**, sau PR63; ngày lập 04/12/2026. M5-01–05 bên dưới đều **PLANNED / NOT EXECUTED**. Không suy CI M4 xanh thành Linux Server/WAN đã pass. Quyết định TV1 được ghi theo yêu cầu M5-00; chữ ký reviewer vẫn PENDING.

## 1. Phạm vi, nguồn chuẩn và thuật ngữ

GAME-3D-03 / SE2026-T17; Unity6000.6.8f1, Mirror96.0.1/KCP, URP/Input System; giữ **7 asmdef (5 production + 2 test)**. M5 bàn giao hạ tầng một dedicated room Internet, discovery trung tâm, quyền leader, bảo vệ WAN, đóng container và CD có rollback. Windows client Mono và offline/LAN vẫn hoạt động.

**Ngoài scope:** tuning/rule redesign, weapon/HP/cooldown/loot/score changes, prediction/lag compensation, HUD visual polish, customization, account/database/Redis, final consumer installer/store release. TV2/TV3 tiếp tục sở hữu gameplay/presentation. Giữ HP10, unarmedD1/C1/R1.8, ClubD2/12uses, GunD1/12rounds/24m/s/R30, G→E, noQ, cap4, lifecycle/rematch và v5 fencing.

Nguồn hiện có: [structure](structure.md), [protocol index](../protocol/protocol.md), [M4 CT-401–408](../protocol/tv1-m4-contracts.md), [runtime PR60](../testing/single-weapon-orbit.md), [oracle PREP03](../testing/tv2-four-player-oracle.md), [runbook](../operations/runbook.md), [CI Phase1+2](../ci/ci-pipeline.md). M4 draft/runbook còn câu lịch sử về raw-IP/v3/v4; khi khác source, dùng audit §2 và runtime PR60. Không sửa/ghi đè evidence lịch sử trong M5-00.

**Dedicated Server** là tiến trình authority không có local player; **Room Creator** là client bình thường đã xin cấp phòng; **Lobby Leader** là quyền điều phối hiện tại. Leader migration chỉ đổi quyền trong room sống, **không phải host/server migration**. `RoomInstanceId` là room epoch; `ServerInstanceId` là process epoch; không dùng connectionId làm identity lâu dài. CT-501–508 là hợp đồng M5 mới, không thay số CT-401–408/CT-205.

## 2. Source audit tại 64d1c655 — verified, không phải benchmark

Các đường dẫn source rút gọn trong bảng bắt đầu từ `Assets/_Project/Scripts/`; số dòng thuộc baseline trên.

| Finding | Bằng chứng file:dòng | Hệ quả triển khai |
|---|---|---|
| Đúng7 asmdef; graph không Client→Server ngược | `Shared/Domain/SmallArena.Shared.Domain.asmdef:4,13`, `Shared/Protocol/SmallArena.Shared.Protocol.asmdef:4,13`, `Networking/SmallArena.Networking.asmdef:4`, `Server/SmallArena.Server.asmdef:4`; Client và hai test asmdef tương ứng `:4` | Domain/Protocol engine-free; Server/Networking không reference SmallArena.Client/UI/InputSystem. Quét hai module không thấy Camera.main; không có nghĩa mọi type Camera/Renderer đã bị loại |
| Offline camera readiness vẫn trong Server assembly | `Server/Simulation/GameManager.cs:17,108–121`; `Server/Simulation/OfflineMatchScope.cs:13–26` | Isolate offline entry cho UNITY_SERVER, không làm readiness client/offline luôn true |
| Visual/renderer còn trong actor/arena | `Server/Combat/WeaponPickup.cs:15,40–47,70`; `Client/Presentation/BeanVisual.cs:69–151`; `Networking/ArenaObstacles.cs:42–56,138–151` | Bean chưa có server exclusion; tách visual side effects khỏi collider creation, không xóa obstacle physics |
| Player mang nested Bean | `Assets/_Project/Prefabs/Characters/Player.prefab:517` → `Prefabs/Visuals/Bean.prefab:143` | Server build phải kiểm actor initialization khi không có visual/material; không giả định asmdef independence tự loại prefab components |
| Explicit CLI vào debug Bootstrap | `Networking/ArenaLaunchOptions.cs:20–66`; `ArenaNetworkManager.cs:274–286`; `Assets/_Project/Scenes/Bootstrap.unity:171–184,203,233–259` | --arena-server hiện StartServer nhưng roomEnabled0, không có production lobby/lifecycle coordinators |
| Production root và local host leadership | `Assets/_Project/Prefabs/Network/ArenaNetworkRoot.prefab:127–173`; `Server/Sessions/ServerLobbyController.cs:64–74`; `LobbyRoom.cs:63–66` | Dedicated remotes không trở thành IsHost vì không phải NetworkServer.localConnection; cần CT-502, không bỏ server authorization |
| StopServer seam | `Networking/ArenaNetworkManager.cs:82–91,414–423`; `Networking/MatchSessionNavigation.cs:25–69` | LeaveRoom thiếu ServerOnly branch; navigation có ServerOnly nhưng load MainMenu. Không tìm thấy project SIGTERM/Console.CancelKeyPress hook; không giả định OnApplicationQuit đủ cho service shutdown |
| Physics authority độc lập camera | `Server/Combat/ServerCombatFlights.cs:31–100`; `ServerBallisticsResolver.cs:11–20`; `CombatPhysicsTrace.cs:27–50`; `LootSpawnPlacement.cs:17–45`; `Server/Simulation/ServerPlayerMovement.cs:114–150` | Giữ fixed-step CharacterController/swept collision, server origin/time; không chuyển sang renderer/client hit authority |
| Reconnect hiện có | `Shared/Protocol/ReconnectContracts.cs:5,23–66`; `Shared/Domain/RetainedSessionTracker.cs:14–43,77–119`; `Server/Sessions/ServerReconnectController.cs:160,207–216` | v5, DTO256KiB nhưng sender min8192/reliable packet; token/verifier/generation/ACK phải giữ |
| Transport production | `Assets/_Project/Prefabs/Network/ArenaNetworkRoot.prefab:60–65,98–114`; `Assets/Mirror/Transports/KCP/KcpTransport.cs:13,213` | Plain KCP7777, authenticator null, inactive-disconnect false; chưa encryption wrapper/per-IP application limiter |
| Chỉ Windows player build | `Editor/Build/SmallArenaBuildPipeline.cs:34–70`; `tools/Build-WindowsStandalone.ps1:25–26`; `.github/workflows/unity-ci.yml:93,204–219` | Chưa có StandaloneLinux64/Server subtarget. Docker readiness CI windows hiện có ở workflow:116–149, không phải server deployment |
| Directory adapter seam | `Networking/ArenaRoomDirectory.cs:34–47,71–83`; `Shared/Domain/RoomDirectory.cs:61–100`; `Shared/Domain/MatchViewContracts.cs:12–23` | Có injection/endpoint DTO/Hub port; default LAN, chưa central HTTP allocator |

Không có runtime/build/VPS/load/security test mới trong M5-00. Những finding trên không chứng minh build Server bị crash; chúng là seam/điều kiện phải xử lý và kiểm chứng.

## 3. Chọn mô hình triển khai

| Mô hình | Authority / NAT / creator leave | Chi phí và độ phức tạp | Quyết định |
|---|---|---|---|
| Internet Listen Server | Máy người tạo là server; cần public reachability/port-forward/relay; creator tắt là mất room | Ít compute thuê nhưng vận hành NAT/availability khó | Giữ LAN/legacy; không chọn cho Internet M5 |
| VPS UDP Relay | Forward datagrams tới listen host; relay không tự mô phỏng game hoặc giữ room khi host chết | Thêm bandwidth/hop và security; vẫn có host dependency | Không chọn làm giải pháp Dedicated Server |
| **Method A — một Dedicated Server MVP** | VPS có public UDP endpoint, một Unity process/room tại một thời điểm; creator là regular remote client | Go directory + Unity + TLS proxy trên một VPS; không orchestrator | **Chọn M5** |
| Method C — multi-room orchestrator | Pool/multiple Unity processes, scheduler/port leases/isolation, rolling deployment | Cần đo resource/room, quota, admission/drain/fleet management | **M6**, không thêm Kubernetes/Redis trong M5 |

Directory allocation trong M5 chỉ lease **process Idle đã chạy**, không spawn container theo mỗi click. Một room tối đa4 người, không tốn slot cho server. Khi busy trả NoCapacity, không tự thay đổi gameplay/cap. Room tiếp tục qua rematch cho tới khi hết cả connected members và retained sessions.

```text
Windows client -- HTTPS --> TLS proxy --> Go directory (private HTTP)
       |                                  ^ register/heartbeat/assignment (HTTPS + secret)
       +-- authenticated encrypted KCP --> Linux Unity Dedicated Server
                                            1 process / 1 live room
LAN mode --> LanRoomDirectoryService --> existing listen Host (không đổi)
```

## 4. CT-501 — Linux Server build và boot isolation

- Thêm entry point dự kiến `SmallArena.Tools.SmallArenaBuildPipeline.BuildLinuxDedicatedServer`, wrapper riêng trong M5-01. `BuildTarget.StandaloneLinux64`, `subtarget=(int)StandaloneBuildSubtarget.Server`, kiến trúc **linux/amd64**, Mono backend ban đầu; không đổi Windows production settings hoặc7 asmdef. Linux Dedicated Server module đúng6000.6.8f1 là prerequisite. Unity phân biệt Server subtarget/UNITY_SERVER với chỉ -batchmode -nographics [nguồn Unity](https://docs.unity.com/en-us/engine/6000.0/manual/platform-specific/dedicated-server/build).
- Build manifest: sourceSHA40, Unity/Mirror version, backend/subtarget/arch, scene list/config hash, protocol set, content SHA256, ELF x86-64, build errors0. Output `Builds/LinuxServer/SmallArenaServer.x86_64` + toàn bộ Data/Mono/native dependencies. Không ship license hoặc Editor/Library. Không gọi binary Windows là Linux build.
- Server build có entry scene dự kiến `DedicatedServerBootstrap` và Arena_MVP, dùng root server-only có **cùng** production lobby/match/loot/reconnect coordinators; không dùng Bootstrap legacy roomEnabled0. Windows list MainMenu→Bootstrap→Arena giữ nguyên. CLI cũ còn nguyên; explicit `--arena-server` trên Windows debug vẫn giữ behavior, dedicated binary chọn boot bằng UNITY_SERVER + config explicit.
- Disable/remove camera, UI, audio/input collectors, BeanVisual/visual prop creation cho server; giữ NetworkIdentity/NetworkHealth/NetworkCombat/NetworkMovement/motor/CharacterController/colliders. ArenaObstacles tách collider creation khỏi material/renderer branch. Không bọc cả RenderLayout bằng !UNITY_SERVER rồi mất obstacle colliders. Offline GameManager/readiness không được chạy ở server; offline readiness vẫn kiểm camera thật.
- Config mới qua env/file đã mount (hiện loader chưa tồn tại): ServerId, publicHost/publicUdpPort, DirectoryBaseUrl HTTPS, protocol/build identifiers, secret/key **file paths**, local admin bind/port. Không đưa secrets vào argv/log/image/Git. Precedence CLI nonsecret > env > config > safe defaults; missing WAN security/endpoint/secret => readiness false/fail startup, không âm thầm fallback LAN/plain KCP.
- ServerOnly chạy roomEnabled/lobby code nhưng không gọi StartHost hoặc tạo NetworkClient/localPlayer. Boot bind UDP → load server lobby → register Idle. Liveness không phụ thuộc Camera/renderer/client. Unity main thread là nơi mutate runtime; HTTP callbacks/signal callbacks chỉ enqueue work cho main thread.

## 5. CT-502 — Room Owner Key và dynamic Lobby Leader

### 5.1 Allocation và initial claim

1. Hub Online Create gọi Go allocate; Directory chọn Idle process tương thích, atomic lease RoomCode6 + RoomInstanceId và trả endpoint cùng **RoomOwnerKey** CSPRNG32bytes/Base64URL43chars, deadline60s (khác ReconnectToken).
2. Directory gửi **chỉ SHA256 owner-key verifier** + room/assignment epoch/deadline cho đúng server trong heartbeat response đã xác thực. Server ACK assignment qua heartbeat tiếp theo sau khi đã cài room state. Chưa ACK thì allocate chưa trả endpoint như usable.
3. Creator connect bằng encrypted/authenticated KCP, gửi logical `RoomOwnerClaim` chứa room instance/key; server kiểm lease/proof/expiry/phase/cap rồi consume quyền claim bằng transaction một lần. Chỉ sau admission thành công mới gán initial leader cho PlayerSessionId. Invalid proof không cấp leader, không chiếm provisional slot mãi.
4. Không đặt key trong listing, clipboard, query URL, PlayerPrefs, argv hoặc report. Client giữ RAM đến claim ACK rồi xóa. Key expire/replay/wrong room/process epoch không được tái claim. RoomCode vẫn chỉ locator công khai, không phải mật khẩu.

Allocated chưa public-list và fresh join không có owner proof trả RoomNotReady; chỉ creator dùng endpoint trong allocation response để claim trước. Sau claim ACK server mới chuyển Lobby/publish, tránh người khác lấy hết4slot trước creator. Nếu creator không tới, expire allocation rồi reset theo CT-503. Owner expiry gửi ExpiresAtUtcMs cố định; server cần NTP/clock-skew≤1s và chuyển sang monotonic deadline bảo thủ `now + max(0,min(60,expiresUtc-localUtc-2s))`, không gia hạn khi retry/heartbeat. Clock không đạt điều kiện thì không Ready cho allocation; reconnect grace vẫn hoàn toàn server-monotonic.

`OnlineAdmissionVersion=2` là envelope mới **dự kiến**, tách khỏi LAN admissionv1 và ReconnectProtocolv5. Owner claim cần requestId, RoomInstanceId, AssignmentId, key và ClientContractVersion; server identity từ connection, không nhận client IsLeader/slot/score. Không giả vờ extension wire này đã tương thích binary M4. WAN client/server phải cùng manifest contract; LAN v1 giữ compatibility scope riêng.

### 5.2 Leadership và disconnect

Server lưu `LeaderPlayerSessionId` + `LeadershipRevision`, `JoinOrdinal` monotonic server-assigned (không dùng connectionId tái sử dụng hoặc giờ client). Lobby member có `IsLeader`; creator không có special combat authority, HP/score/lives như mọi người.

| Sự kiện | Quy tắc bắt buộc |
|---|---|
| Start Match | Requester là leader Connected/baseline-ready, phòng Waiting, ≥2 và mọi occupied slot Ready; grace slot không Ready nên khóa Start |
| Early Return to Lobby | Chỉ leader, match Ended; server vẫn auto-return theo post-match deadline. Không cho leader abort live match tùy ý |
| Creator/leader Leave trong lobby | Xóa member rồi `LobbyRoom.PromoteNextLeader()` chọn JoinOrdinal nhỏ nhất trong Connected + baseline-ready; không StopServer |
| Creator/leader unexpected disconnect mid-match | Revoke input, giữ session/body/resources15s như v5; promote leader khác ngay, match/clock không restart |
| Voluntary mid-match Leave | Cleanup người đó ngay, không grace; người còn lại tiếp tục luật M3, server process sống |
| Leader reconnect | Khôi phục participant/life/score theo v5; **không tự giành lại leader** đã chuyển cho người khác |
| Chỉ còn retained peers, không connected | Leader rỗng, room không Idle; chờ ACK hoặc expiry. Khi peer ACK đầu tiên, promote earliest eligible ordinal |
| Same-tick nhiều disconnect/reconnect | Main-thread transaction; mỗi snapshot/revision có tối đa1 leader. Callback từ connection/binding cũ không revoke leader mới |

LAN listen Host vẫn có server-host semantics hiện hữu; migration chỉ áp dụng Online dedicated room. Không đổi connection==localConnection thành “connectionId0 được ưu tiên” hoặc “first command wins”. Không thêm quyền kick/đổi luật cho leader trong M5.

Leader snapshot đi reliable theo room epoch/revision (`RoomLeadershipSnapshot` dự kiến); UI bind quyền leader, không infer từ localHost. Baseline v5 `IsHost` của WAN clients vẫn false; không tái diễn giải server-host thành room owner. Leadership snapshot/context phải có trước khi UI mở Start/Return sau reconnect; server authorization vẫn quyết định cuối. Nếu cần đổi v5 payload thì phải version/review riêng, không sửa ngầm schema5.

Sau initial owner claim, mọi join/ACK/remove/disconnect gọi ensure/promote idempotent nếu leader vắng hoặc mất eligibility; fresh member có thể thành leader khi creator đang grace. Recompute theo server JoinOrdinal, không theo packet Ready đến trước. Leadership revision chỉ tăng khi identity leader thật sự đổi.

## 6. CT-503 — Auto-reset và graceful shutdown

Trạng thái process/room: `Starting → Idle → Allocated → Lobby → InMatch → Lobby`, cộng `Draining/Offline`. Game MatchPhase vẫn WaitingForPlayers→Countdown→InProgress→Ended, không thêm phase gameplay.

- Điều kiện **cần** để reset room thành Idle: `activeMembers == 0 && retainedReconnectSessions == 0`. AwaitingBaselineAck tính retained/occupied. Pending allocation60s cũng phải hết/được cancel; không reset ngay khi creator chưa kịp connect. Đây là allocation reservation, không phải người chơi thứ5.
- Khi đủ điều kiện: khóa admission cũ → cancel flights/loot/player respawn/match timers → destroy owned identities, clear score/feed/Ready/loadout/leader/tokens/reservations → release RoomCode/RoomInstanceId → fresh room epoch → heartbeat Idle với assignment ACK/reset revision. Chỉ công bố Idle sau cleanup; delayed heartbeat/ACK không mở lại room cũ.
- Trong room còn người, Ended→Lobby giữ slots/connections, Ready=false và reset round như M3; không trả process về pool chỉ vì trận kết thúc. Creator leave không gọi MatchSessionNavigation load MainMenu/destroy manager.
- SIGTERM/Console.CancelKeyPress/control shutdown: callback chỉ set flag/enqueue, main thread chạy idempotent drain. Readiness false, publish Draining (không bị auto DELETE khi vẫn có người), chặn allocate/new joins, gửi server-closing notice, đóng input/respawn/flights và sessions theo bounded shutdown. Drain deadline25s; Compose stop_grace_period30s, sau đó OS có thể kill. OnApplicationQuit vẫn fallback, không duy nhất.
- M5-02 phải kiểm API signal thật trên Unity Mono; không giả định có .NET6 PosixSignalRegistration. Nếu callback managed không được runtime hỗ trợ, dùng launcher nhỏ forward SIGTERM thành private authenticated drain request và đợi Unity exit trong deadline, reap child; phải có Linux process test cho lựa chọn đó trước chốt packaging.
- Sau cleanup `StopServer()`/transport socket close, directory unpublish/deregister bằng request authenticated có deadline ngắn; lỗi HTTP không chặn process mãi, TTL15s là fallback. Flush log không có secrets, exit0 khi graceful; hard watchdog/crash exit khác0. Never call Unity API trong signal thread. Không dùng grace reconnect như cam kết khôi phục sau server process bị restart.
- Test cấp phát lại cùng UDP port trong10 chu kỳ start/stop, duplicate signal, directory unreachable, quit trong Countdown/InProgress/Ended; mọi cleanup đúng một lần, không rơi sang offline GameManager hoặc vô tình restart network.

## 7. CT-504 — Go Central Room Directory

### 7.1 Process, store, lease

Thư mục **dự kiến** `services/room-directory/`: Go module, standard net/http + encoding/json + crypto/rand + sync/clock abstraction, static linux/amd64 binary (CGO_ENABLED=0). Một replica, in-memory store có mutex, atomic compare-and-claim cho idle server/code/assignment. Không Redis/DB; không tuyên bố HA. Fake monotonic clock cho tests, UTC chỉ hiển thị. Ticker5s prune; logical stale ngay khi age≥15s, không chờ prune mới từ chối resolve.

`ServerRecord`: ServerId, ServerInstanceId(process epoch), LeaseId, BuildCommit, ClientContractVersion, ReconnectProtocolVersion=5, ConfigurationRevision, public endpoint, encryption fingerprint/keyId, assignment ID/room epoch, Ready/Draining/Idle, connected/reserved counts, heartbeat seq/time. RoomListing giữ code/name/displayName/public/phase/current/max4/heartbeat tương thích DTO hiện có; public output tuyệt đối không có owner verifier/key/server secret/reconnect credential.

Mỗi server có secret riêng32bytes provision bằng secret file; `X-Server-Secret` qua HTTPS, constant-time check, so với hash/verifier config. Registry chỉ cho ServerId và public endpoint/port đã provision trong inventory; không tự tin Host/forwarded IP do caller gửi, không fetch arbitrary callback URL. Process restart có epoch mới, revoke old lease; heartbeat phải có matching lease + increasing uint64 sequence. TTL expiry xóa listing nhưng giữ tombstone/assignment fence ít nhất60s, delayed request không refresh epoch cũ.

Heartbeat response mang assignment control data; server báo installedAssignmentId ở lần tiếp theo. Directory giữ mutex chỉ khi cập nhật record, không chờ network dưới lock. Registration retry idempotent với process epoch và authenticated lease. Directory restart mất store: active server heartbeat nhận ReRegisterRequired; re-register kèm room epoch hiện hành bằng server secret để dựng lại listing, **không tạo Idle hoặc đổi live RoomCode**. New allocation chặn tới khi recovery hoàn tất. Unity session không phụ thuộc directory sống để tiếp tục combat; Directory restart không khôi phục Unity process chết.

### 7.2 REST API v1

HTTPS public qua TLS proxy; Go bind private8080. JSON body≤8KiB, DisallowUnknownFields, Content-Type JSON, read-header timeout2s/read-write5s, request deadline4s. Trang list≤64room/16KiB, cursor bounded. IDs server/process/room/assignment là UUID32hex dạngN; lease/proof32randombytes Base64URL43chars; seq uint64≥1, counts int0–4, region từ deployment allowlist. Error body `{code, requestId, retryAfterSeconds?}` không stack/proof. Bad JSON400; wrong secret401; forbidden endpoint403; incompatible409; expired lease410; throttle429+Retry-After; service unavailable503.

| Endpoint | Auth / request | Response và transaction |
|---|---|---|
| `POST /v1/servers/register` | X-Server-Secret; server/process IDs, validated public endpoint, protocol/build/config/fingerprint, current state/room epoch nếu recover | 201 LeaseId+heartbeat5s/TTL15s; same process retry200; conflicting live epoch409. Registration không tự tạo public room |
| `POST /v1/servers/{serverId}/heartbeat` | Secret+LeaseId+process epoch+seq, status/occupancy/assignment ACK | 200 lease expiry và pending assignment/cancel/drain instruction; stale seq409 không gia hạn lease. Count connected+reserved≤4, phase transitions phải cùng room epoch |
| `POST /v1/rooms/allocate` | Public HTTPS; roomName≤64UTF8bytes, hostDisplayName≤32, IsPublic, ProtocolVersion=5, ClientContractVersion, Region; secret256bit Idempotency-Key | Atomic claim một Idle compatible process + unique code, 202 nếu chờ installedAssignment ACK; cùng POST/key poll. 201/200 Ready trả RoomCode/RoomInstanceId/endpoint/fingerprint/AssignmentId/RoomOwnerKey/expiresAt; NoCapacity503. Không trả usable endpoint trước server ACK |
| `GET /v1/rooms` | Public; protocol/clientContract/region/cursor | 200 immutable public live listings; gồm Lobby/InMatch/full để UI disableJoin; không expose server inventory/Idle servers. Không đủ lease/ready thì không list |
| `GET /v1/rooms/{roomCode}` | Public, normalize/validate code, protocol/clientContract | 200 listing+endpoint+room epoch+fingerprint; invalid400, missing404, incompatible409, full409 RoomFull, InMatch409 MatchAlreadyInProgress; DirectoryUnavailable503 khác RoomNotFound. Resolve không cấp quyền join hoặc owner |
| `DELETE /v1/servers/{serverId}` | Secret+matching lease/process epoch | 204 idempotent cùng lease, fence listing/assignment; không cho old lease xóa registration mới. Graceful process stop chỉ gọi sau drain |

`Idempotency-Key` allocate được coi là bearer retry proof, không log; response credential cache trong RAM tối đa60s, bound request body hash và source IP. Cùng key/body trả cùng reservation/key, khác body409; không cấp thêm room khi retry. Sau expiry trả410, không replay owner credential. Disconnect HTTP không tự mở hai allocations; timer cancel reservation nếu creator không join trong60s. Server ACK tới trễ sau cancel bị assignment fence từ chối. Request muốn đổi region/code sau lỗi phải tạo request mới có rate limit.

**Uniqueness:** code6 alphabet32 của M4, CSPRNG không modulo bias; mutex compare-and-claim, tối đa64candidate/allocate, hết budget503, không reuse active code. Reuse chỉ sau release/tombstone; mọi join/owner/reconnect gắn RoomInstanceId. Một VPS Idle duy nhất có thể chỉ phục vụ một room, lỗi NoCapacity phải rõ ở Hub.

### 7.3 Budget khởi điểm cho control-plane (đề xuất, cần benchmark M5-05)

- Allocate: per-IP1/30s, burst2, tối đa1 pending; global10pending. Resolve code: per-IP30/min burst10; list60/min burst10. Cùng NAT có thể ảnh hưởng lớp học, phải đo; không tùy tiện tăng vô hạn.
- Poll/retry cùng valid Idempotency-Key không consume thêm creation budget; có bucket riêng30/min/per-IP, tối đa1/s/key. Client obey Retry-After; unknown key vẫn là create và chịu creation limit, không dùng poll để né quota.
- Register/heartbeat: per-server2/s burst4; invalid-proof per-IP5/min rồi temporary deny60s. Max registered servers16, max public rooms16, body/cache/request bounds; không để attacker ép allocation map phát triển vô hạn. Cleanup rate-limit entries khi idle, max4096IP buckets, overload503.
- TLS proxy là nguồn trusted X-Forwarded-For duy nhất trên private network; bỏ forwarded headers từ client trực tiếp. HTTPS rate limit không bảo vệ KCP UDP, xem CT-506.
- Secret rotation theo server: old/new overlap≤60s qua deployment config, không gửi secret trong response; audit chỉ requestId/ServerId/epoch/status/latency, redact headers và owner response.

## 8. CT-505 — Unity HTTP adapter và admission/leader UX

`HttpRoomDirectoryService : IRoomDirectoryService` đặt Networking, injected qua ArenaRoomDirectory.SetRoomDirectoryService trước session. Domain/Protocol giữ DTO pure C#, không UnityWebRequest/Go dependency. Giữ LAN adapter239.255.42.99:47777 nguyên behavior; **Online/LAN mode explicit**, không tự fallback LAN khi HTTPS lỗi và không merge hai namespace directory.

Interface directory sync hiện tại vẫn đọc immutable cache; Refresh/Tick schedule/pump nonblocking HTTP, không `.Wait()`/`.Result` trên Unity main thread. List/resolve async operation có cancellation/query generation; query5s timeout cho Online, một inflight list, poll5s/manual debounce1s, late response không mở Hub đã đóng. Chỉ commit response hợp lệ, lỗi service không biến cache thành RoomNotFound. WAN2xx validate endpoint/protocol/key fingerprint, expired listing không connect.

Create qua IRoomBrowserPort hiện hữu: LAN StartHostedRoom giữ StartHost; Online branch gọi AllocateAsync trên HTTP adapter, chờ Ready response rồi **StartClient** tới dedicated endpoint và owner claim. Allocation capability bổ sung ở concrete adapter/manager, không bắt LAN PublishRoom phải biết HTTP create. Hủy màn hình cancels local callbacks; reservation chưa join sẽ expire60s nếu không cancel được server-side. Không gửi X-Server-Secret từ client, không mở private server APIs cho Hub.

TV3 chỉ cần: toggle Online/LAN, Create đang allocating/NoCapacity/Retry-After, code/copy (không key), badge Leader thay Host khi Online, disabledStart theo serverReady+leader, thông báo creator/leader leave không đóng room, overlay v5 cũ tiếp tục bind. Không thay layout/polish hoặc preview character. Manual LAN Host Leave vẫn đóng listen server, phải phân biệt label/mode. TV2 review damageability/life/fencing/regression, **không đổi luật combat**.

## 9. CT-506 — Reconnect v5 và WAN security gate

### 9.1 Hiện trạng / giữ invariant

v5 có43char token từ32 random bytes, SHA256 verifier, constant-time compare; reserve15s, claim≤5s, BindingGeneration tăng, ACK/commit trước input unlock. Source: `Shared/Protocol/ReconnectContracts.cs:5`; `Shared/Domain/RetainedSessionTracker.cs:14–43,77–119`; `Server/Sessions/ServerReconnectController.cs:68–105,207–216`. Retained body còn damageable; target reconnect cùngLife vẫn có thể nhận impact hợp lệ; attacker rebind không authorize flight generation cũ (PREP02).

Plain KCP đang dùng trên production root, authenticator null; KCP cookie chống spoofing không phải confidentiality/identity người dùng. Token đi trong SessionCredentialMessage/reconnect request nên có nguy cơ bị nghe lén trên WAN. HTTPS directory **không** mã hóa gameplay UDP. RoomOwnerKey/admission nonce ngắn hạn không thay encryption hoặc bảo vệ ReconnectToken dài hơn.

### 9.2 Chốt hướng bảo vệ Internet

Ưu tiên reuse **EncryptionTransport bọc KcpTransport**, không tự viết crypto. Vendor source `Assets/Mirror/Transports/Encryption/EncryptionTransport.cs:13–54` công bố AES256-GCM và ValidationMode; `:158–167` cho thấy **Off trả true**, vì vậy Off/TOFU không đủ cho public rollout. `:229–234` hỗ trợ load server keypair; `EncryptionCredentials.cs:94` có LoadFromFile dù comment đầu file còn TODO.

- Server private key mount read-only, stable qua restart; fingerprint/keyId provision vào registry inventory. Client lấy trusted fingerprint qua HTTPS directory/resolve và dùng List/Callback validation **trước gửi owner/reconnect credentials**; sai/missing key fail-closed. Không pin fingerprint từ packet chưa authenticated. Rotate bằng allowlist old/new fingerprints có hạn; version/build compatibility explicit.
- M5-04 phải chứng minh wrapper chạy Linux Mono6000.6.8f1, reliable/unreliable Channels, auth callback, PortTransport getter/setter, packet overhead và serialized message limits. Không chỉnh vendor để bỏ lỗi; nếu module/runtime không tương thích, WAN release BLOCKED cho tới lựa chọn transport đã review, LAN mode vẫn giữ giới hạn.
- Admission nonce tùy chọn chỉ bổ sung single-use challenge bound room/process/session/generation, không phải giải pháp thay TLS/AEAD; nếu thêm wire phải version/review. Không tạo challenge tự chế trong M5-00. Reconnect v5 schema giữ nguyên, không tự đổi SHA256 verifier thành homegrown challenge protocol.
- Không expose debug/raw empty-room-code admission trên WAN. Version2 owner/fresh admission bắt buộc đúng room epoch và compatibility; token resume vẫn qua v5. Reject proof unknown/wrong room chung, không log token; no account auth/anti-DDoS guarantee chỉ từ encryption.
- Reconnect dùng cached endpoint + fingerprint đã xác minh trong RAM và exact room epoch; không bắt đi qua fresh-join resolve (InMatch/RoomFull) hoặc reset grace vì directory TTL/HTTP outage. Có thể resume trong15s khi directory tạm offline với pin đã tin cậy; fingerprint/process epoch đổi thì fail-closed, không TOFU/reallocate rồi nạp credential cũ vào room mới.

### 9.3 Application UDP budgets và payload

Budget ban đầu cần cấu hình/đo: pending unauthenticated sockets global32/per-IP4/timeout5s; new connections per-IP6/min burst4; owner/resume failures5/min per-IP. Bound connection/provisional slots không bị tính nhầm capacity4, trusted same-NAT demo phải test. Per-authenticated connection: movement≤90messages/s burst120 (client mục tiêu60), shots/facing/throw/pickup tổng≤20/s burst30; heartbeat/control riêng bounded, drop/strike/kick có log reason redacted. Đây là **abuse limits**, không đổi C1 hoặc input freshness0.25s; không disconnect người hợp lệ chỉ vì KCP retransmit datagram.

Đặt limits logical messages sau transport decrypt, và connection attempts trước cấp avatar; datagram/bytes flood phải có kernel/provider firewall/ingress capacity riêng, không dựa limiter sau deserialize. Bounded payload validation trước cấp phát, malformed disconnect; IP lấy transport endpoint, không client payload. Tránh reflection hoặc CPU/hash nặng vô hạn trước budget. Token/session CAS và replay watermark giữ nguyên khi rate limit.

Baseline giữ **min(8192 bytes, encrypted reliable packet capacity)**; DTO max256KiB không là permission gửi256KiB. Đo serialized bytes + encryption overhead tại4participants/arena layout hợp lệ/64combat objects, long valid names/resources/score/reconnect trong flight; ghi p50/p95/max và baseline/ACK latency. Không truncate roster/layout/loot để fake pass, không hạ gameplay cap64. Nếu worst-valid payload vượt8192: block M5-04, thiết kế chunk/version riêng có reviewer approval, không âm thầm sửa v5. Bound timeout/resend không gia hạn grace15s; test delay/loss có thể legitimately expire, không nới deadline để qua WAN test.

## 10. VPS/provider research và sizing — CT-507

**Tra nguồn chính thức ngày04/12/2026; chưa thuê VPS, chưa đo RTT/RSS/tick, chưa chọn nhà cung cấp.** Giá là tham khảo niêm yết, không cam kết region capacity/tax/IPv4/egress hiện hành; kiểm lại console/quote trước thanh toán. Singapore là candidate so với VN, không suy country thành latency.

| Provider / candidate | Giá/cấu hình xác minh được | Việc phải xác minh trước mua |
|---|---|---|
| Vultr / Singapore candidate | [Official product](https://docs.vultr.com/product-overviews/cloud-compute), [pricing](https://www.vultr.com/pricing/); trang giá không truy xuất được bằng công cụ lần này, **chưa chốt giá** | SKU x86-64/shared vs dedicated CPU, SG capacity, IPv4/egress/UDP policy; quote cùng2vCPU/4GB |
| DigitalOcean / Singapore candidate | [Basic pricing](https://www.digitalocean.com/pricing/droplets): regular1vCPU/2GiB/$12, 2vCPU/4GiB/$24/tháng | Console region/SKU, shared CPU contention, backup/IPv4/egress/tax, billing currency; không coi quảng cáo là game benchmark |
| AWS Lightsail / Singapore candidate | [Linux IPv4 bundles](https://docs.aws.amazon.com/lightsail/latest/userguide/amazon-lightsail-bundles.html):2vCPU/2GB/$12, 2vCPU/4GB/$24/tháng | Region availability, burst credits/baseline CPU, transfer allowance/overage, static IP và snapshots |
| Oracle Free Tier | [Always Free](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm): home-region capacity có thể thiếu; idle instances có thể bị reclaim | **Không dùng ARM Ampere A1 để chạy ELF linux/amd64**. Chỉ thử x86-64 shape đủ RAM, xác nhận quota/terms hiện tại; không chọn free tier làm availability cam kết |
| Viettel Cloud / VN candidate | [Official service/pricing](https://viettelcloud.vn/products/9/20); trang động chỉ hiện Loading trong lần tra, **cần báo giá** | Quote x86-64/2vCPU/4GB, địa điểm VN, domestic/international bandwidth, VAT, public IPv4, UDP/DDoS policy |
| FPT Cloud / VN candidate | [Official Cloud Server](https://fptcloud.com/product/cloud-server/), **cần quote SKU phù hợp**, không lấy plan website làm game result | Dedicated/shared CPU, DC/ISP route, UDP firewall, egress/backup/VAT/support |
| VNPT / VN candidate | [Official Cloud Server](https://cloud.vnpt.vn/dich-vu/cloud-server), **cần quote SKU phù hợp** | Cùng cấu hình/giờ thử/transfer/IP/tax để so công bằng; RTT thực tế Viettel/FPT/VNPT clients |

Research sheet mỗi provider: timestamp/region/architecture/SKU/vCPU/RAM/disk/publicIPv4/includedegress/overage/backup/VAT/hourly-cap/monthly-total/cancellation/UDPpolicy + source/quote. `monthlyTotal = compute + IPv4 + disk + snapshots + excessEgress + tax` (ghi tỷ giá/ngày nếu đổi VND); không cộng free-trial credits thành giá vận hành lâu dài. Chưa xác minh thì UNKNOWN, không tự suy giá hoặc latency.

### Benchmark bắt buộc trước quyết định thuê dài hạn

Candidate thử **2vCPU/4GiB/40GiB SSD x86-64** chung Unity+Go+TLS+OS; đây là hypothesis budget, không sizing đã chứng minh. 1vCPU/2GiB chỉ thử nếu measurements đủ headroom; ARM không thay binary architecture. OS/container limits phải ghi rõ.

| Metric | Phương pháp / dataset | Gate đề xuất để team review ở M5-05 |
|---|---|---|
| RSS/PSS idle/peak, cgroup memory.current/peak/OOM | Idle10min,4players combat30min,3round,10disconnect/reconnect cycles; Unity/Go/proxy và tổng host riêng | Không OOM/swap-thrash; peak tổng≤70% RAM candidate; không leak tăng tuyến tính sau cleanup |
| Server tick/physics ms p50/p95/p99/max | Timestamp server fixed-step + CPU-steal/throttled time, record actual fixedDelta/target rate | p99 simulation work <80% fixed-step budget (vd budget20ms thì16ms); không đổi tick rate để fake pass |
| GC allocation và pause p50/p95/p99/max | Unity profiler/headless counter hoặc validated instrumentation, phase/flight counts cùng log | Không pause vượt100ms trong30min trial; report all outliers/capture overhead, threshold là mục tiêu chưa đo |
| KCP ingress/egress bytes/s và packets/s | Per-process transport counters + host NIC, idle/4players/64flights/reconnect baseline | Không socket drop/queue overflow; dùng p95 với headroom30% để tính transfer bill |
| RTT/jitter/loss/reorder | Ít nhất3 VN ISP/địa điểm tới VN/SG,30min và giờ cao điểm; KCP RTT cộng OS route stats | Báo p50/p95/p99; provisional RTTp95≤120ms/loss≤1% bình thường, chưa có số đo |
| Directory allocate/list/resolve/heartbeat |40concurrent requests + serialized assignment ACK, stale TTL/restart/flood; latency/error/429 riêng | List/resolvep95≤500ms, allocate Ready≤10s healthy pool; no double allocation, bounded store |
| Baseline/ACK | Serialized bytes/decrypt/scene-ready time dưới delay/loss, proof/grace failures phân loại | Healthy reconnect hoàn tất trong grace15s, old binding không mutate; impaired timeout phải rõ, không reset grace |

Bandwidth ước tính decimal GB/tháng = mean measured outbound bytes/s × active seconds /1e9; ghi duty-cycle/egress metering của provider, không dùng p95 thay mean trong hóa đơn hoặc bỏ spike headroom. Mua dài hạn chỉ sau evidence SHA/image digest/config + approved cost ceiling; M5-00 không authorize mua hoặc deploy.

## 11. Docker packaging, firewall và process readiness — CT-508

Các tên sau là **artifact dự kiến cho M5-04**, không được tạo trong M5-00: `Dockerfile.server`, `Dockerfile.directory`, `docker-compose.yml`, deploy scripts và `.github/workflows/deploy-server.yml`.

| Artifact | Contract implementation |
|---|---|
| Dockerfile.server | Nhận Linux Server artifact đã build/verify từ M5-01, glibc-based slim image amd64 pin digest, chỉ runtime libraries đã xác minh bằng ldd; COPY executable/Data/Mono/native libs, USER uid10001, exec-form ENTRYPOINT, stdout log, read-only root + tmpfs writable cache/temp. Không dùng Alpine/musl cho Unity binary chưa kiểm chứng; không cài Editor/license trong runtime |
| Dockerfile.directory | Multi-stage Go build pinned toolchain/digest, CGO_ENABLED=0 GOOS=linux GOARCH=amd64; runtime distroless static nonroot + CA certificates (Alpine chỉ lựa chọn thay thế đã test). /run/secrets read-only, exec binary, no shell assumption trong healthcheck |
| docker-compose.yml | unity-server, directory, TLS reverse proxy; init:true, restart:unless-stopped, cap_drop ALL/no-new-privileges, memory/CPU/PID/log bounds đã benchmark; secret files ngoài Git; stop_signal SIGTERM, stop_grace_period30s. Chỉ gameUDP và proxy443/80 publish; directory8080/admin-health không public |
| Readiness | Go /healthz liveness, /readyz dependency/config ready; Unity private admin /healthz + /readyz báo processSHA/bootEpoch/UDPBound/lobby-ready/draining, không secrets. Ready process != Idle capacity; busy room vẫn healthy. Probe thật trên main-thread heartbeat, không chỉ socket/process tồn tại |

M5-02 implement private Unity health/control adapter, bind loopback hoặc management subnet, authenticated drain endpoint; không mở public HTTP admin tùy ý. Trong container healthcheck phải có binary probe đã bundle, không giả định curl trong distroless/Unity runtime. [Compose init/stop grace](https://docs.docker.com/reference/compose-file/container-spec/) forward signal/reap children; không thay application drain logic.

Firewall deployment contract: SSH key-only, PasswordAuthentication no, disable root login sau khi đã xác minh admin key/backup access. UFW default deny incoming;22/tcp chỉ admin CIDR,443/tcp directory HTTPS public;80/tcp chỉ redirect/ACME nếu dùng. M5 chỉ7777/udp; range7777–7786 là reservation cho M6 và **không mở toàn range trước khi dùng**. Egress cần DNS/HTTPS registry/directory/time-sync theo môi trường. Apply cloud firewall và Docker host forwarding/DOCKER-USER policy; không giả định UFW INPUT tự chặn Docker published ports. Không mount Docker socket vào game/directory.

Directory HTTPS có thể qua Cloudflare HTTP proxy; hostname gameplay dùng DNS-only trỏ public IPv4. **HTTP proxy thông thường không proxy raw KCP UDP**; Spectrum là dịch vụ khác có điều kiện riêng, không mặc định/budget trong M5 ([Cloudflare ports](https://developers.cloudflare.com/fundamentals/reference/network-ports/)). NAT router phía client chỉ cần outbound UDP; public server reachability/MTU/IPv6 phải đo, không quảng cáo tự traversal mọi mạng.

## 12. CD riêng, không đổi unity-ci.yml

Workflow dự kiến **`.github/workflows/deploy-server.yml`**, không gộp vào Phase1+2 `unity-ci.yml` hoặc branch-protection job names. M5-00 chỉ spec, không bật deploy. Initial rollout manual `workflow_dispatch` với approved SHA/target staging, production dùng protected Environment approval.

1. Resolve full SHA thuộc protected main; kiểm **Unity CI success cùng SHA**, không dùng green của parent/PR khác. Không chạy deployment từ fork/PR code với production secrets. Path/name inputs không được shell-interpolate tự do; validate SHA40 và environment allowlist.
2. Job Linux build đúng Unity6000.6.8f1 + Linux Server module và pinned Editor image digest đã được M5-01 chứng minh; ULF/license secrets chỉ ở build job, không artifacts/log/runtime. Giữ Mono và7 asmdef; full regression/gates theo M5 task acceptance trước publish, không hạ XML floors261/406. Không giả định Windows Editor image hiện tại build được Linux Server.
3. Build Go/test race+contract trên trusted SHA, verify server ELF/subtarget/manifest; package images `ghcr.io/tasdus-117/small-arena-server:sha-<40>` và `.../room-directory:sha-<40>`. Pin deployment bằng image **digest**, tag không thay đổi; record game client required contract/build, source+contentSHA256. Actions pin immutable revisions, only publish job có packages:write/contents:read; GHCR qua GITHUB_TOKEN ([GitHub docs](https://docs.github.com/en/actions/tutorials/publish-packages/publish-docker-images)).
4. SSH deploy restricted user, pinned known_hosts/host fingerprint, không StrictHostKeyChecking=no hoặc in secret; VPS read-only registry token riêng nếu image private. Copy manifest/digests, kiểm disk space/CPU arch/secrets/config trước stop old service. Giữ previous manifest/digest sẵn trên disk.
5. Serialize deploy per environment, **cancel-in-progress:false** để không ngắt giữa stop/switch; environment approval là gate triển khai cuối. Set Draining/disable allocations, đợi room empty (active0/retained0) tối đa5min; nếu vẫn busy thì defer/fail, không kill match để CI xanh. Chỉ maintenance override riêng được người vận hành duyệt mới force disconnect có notice.
6. Pull images → compose recreate bằng digests → private healthcheck Go + Unity ready/UDPBound/configSHA (deadline60s) → authenticated register/heartbeat Idle → outside-host KCP encrypted connect/admission probe tới đúng client contract → mở allocate. HTTP200 của directory một mình không đủ chứng minh UDP playable.
7. Nếu bất kỳ gate lỗi: giữ allocation đóng, restore previous **pair server+directory digests/config manifest**, recreate, kiểm lại ready/UDP. Rollback fail thì stop advertising và báo operator, không mark deploy success. Rollback/reset process **không** giữ in-memory match/reconnect sessions; drain trước switch là bắt buộc, không zero-downtime claim.
8. Artifacts/log7days: SHA/digests/health/probe/rollback result, không owner/reconnect/server keys/license. Giữ ít nhất2 previous releases trên VPS; cleanup image có bounds không xóa image đang chạy. Chưa có deployment/SSH action nào thực thi trong M5-00.

## 13. Roadmap, acceptance và phân công

**PM-01 cập nhật 12/12/2026:** Arena Islands & Sprint (#88) đã merge vào main (`bd3e012`), cùng M5.4-A–E tại baseline `9b41173`. Không gán milestone mới cho #88 và không đóng M5-04/M5-05/M6 từ docs sync; các hàng spec M5-00 bên dưới giữ nguyên tiêu chí thiết kế. Trạng thái implementation mới xem ghi chú đầu trang/ADR; [QA-01 và DEBT-01](../testing/arena-islands-sprint-baseline.md) ghi smoke còn thiếu và backlog đã xác nhận, không có kết quả chạy mới.

| Task | Scope / owner | Dependency | Tiêu chí Red/Green / evidence bắt buộc |
|---|---|---|---|
| **M5-01** | TV1 LinuxServer target, boot/root UNITY_SERVER visual/offline isolation | Spec này + Linux module; không cần mua VPS | Build manifest Linux64/Server/amd64/Mono; server không NetworkClient/localPlayer nhưng có collider/flight/lifecycle; no camera dependency; LAN/offline/Windows regressions giữ nguyên; same-SHA native evidence |
| **M5-02** | TV1 OwnerKey claim/leader promotion/Idle reset/health/SIGTERM | M5-01; fake allocator fixture trước M5-03 | Hai contender owner claims chỉ1thắng; leader leave lobby/midmatch không StopServer, deterministic earliest eligible; grace không resetIdle; ACK leader không reclaim; empty reset/no stale room; duplicate SIGTERM/UDP reusable |
| **M5-03** | TV1 Go directory + Unity HTTP adapter; TV3 tối thiểu mode/create/leader UX | Có thể Go/store song song M5-01/02, integration cần assignment/admission | Fake-clock TTL15s, heartbeat5s; race40concurrent allocations không double lease/code; stale seq/epoch reject; directory restart giữ live room; canceled query không đổiUI; NoCapacity/version/full/error mapping; LAN intact |
| **M5-04** | TV1 secure KCP/rate/payload, Docker/CD; TV2 review fencing, TV3 credential UX | M5-01–03; M5-05 thử nghiệm sơ bộ cấp budget | Pin mismatch/MITM/replay/bad owner/stale gen không mutate; encrypted capture không plaintext token; payload max valid≤8192 effectivecap; flood bounded; SIGTERM/container/health/digest rollback pass; CD riêng, không sửa Phase1+2 scope |
| **M5-05** | TV1/TV2 benchmark+Internet integration, TV3 multiwindow QA | M5-04 security gate trước public use; có thể isolated VPS trial đo trước | Chọn provider bằng metrics/cost;4remoteclients/3rounds, creator leave nonfatal, promotion, reconnect/flight/death/ACK, emptyIdle+reallocate, impairment, redeploy/rollback; report SHA/digest/ISP/region/RTT/ports/counts. Chạy thiếu scope ghi BLOCKED/NOT TESTED |

Test allocation: Domain/Go unit fake clocks và concurrency barriers cho state/lease/key; PlayMode serialized Mirror ingress cho leader/fencing/ACK/physics; real Windows clients + Linux process cho headless/ports/crypto; real VN/SG multi-PC cho latency/loss. Không dùng reflection flag test thay ownership ingress, không tính cùng-function expected. M5-00 không chạy các tests này; PREP03 harness1Host+3Clients không tự chứng nhận topology Dedicated+4Clients, cần extension opt-in riêng khi triển khai.

Impairment matrix đề xuất M5-05: RTT added0/50/100/200ms, jitter0/20ms, loss0/1/3/5%, reorder có kiểm soát, outage3/10/20s. Ghi profile theo từng chiều; không coi HTTP throttling là UDP impairment. Healthy và moderate profile phải giữ authority/no duplicate/resource invariants; outage20s có thể hết grace hợp lệ, phải clean failure thay vì đòi mọi reconnect pass. Không sửa0.25s shot-age hoặc15s grace để giấu kết quả.

**M6 Method C:** từ measurements M5 suy RAM/CPU/port/egress mỗi room, pool Nprocess/container, allocation quota/region routing, scheduler/drain/fleet metrics, durable/replicated directory nếu thật sự cần. M5 API có server/process/room epoch và NoCapacity để mở rộng; chưa tạo orchestrator/autoscale/persistence. Không đưa gameplay redesign hoặc installer vào M6 hạ tầng một cách ngầm định.

## 14. Review và giới hạn bàn giao M5-00

| Reviewer | Phạm vi | Trạng thái |
|---|---|---|
| TV1 @xzviett | CT-501–508, startup/authority/lease/security/deploy/rollback | PENDING human review |
| TV2 @HoangLong205 | Không đổi gameplay, life/binding/resource/score invariants, oracle/benchmark | PENDING human review |
| TV3 @tasdus-117 | Online/LAN/create/leader/error/reconnect touchpoints, native client parity | PENDING human review |

M5-00 chỉ thêm Markdown spec, link structure và cập nhật context local. Chỉ chạy Verify-Scaffold, Verify-ArenaLayout -SkipCompilation, git diff --check và UTF-8/link checks; không Unity tests/assembly compilation/build, Go/Docker build, VPS purchase hoặc deployment. Nguồn external ở trên là research, không số đo hệ thống. Không ký hoàn thành M5 hoặc đóng issue từ tài liệu này.

## M7.1 — Release và triển khai native (23/12/2026)

Baseline code: `475d415b8df0663899ee1f2db3c7c957d2f86a6c`. Môi
trường PO xác nhận Ubuntu 24.04.5 x86_64, 2 vCPU, 887 MiB RAM, swap 2 GiB.
Unity chạy trực tiếp trong `smallarena-dedicated.service`, working directory
`/opt/smallarena/server`; Directory chạy riêng trong
`smallarena-directory.service`, Caddy giữ TLS. TCP 18080 chỉ nội bộ,
UDP 7777 và TCP 80/443 public. Tài khoản runtime `smallarena`, admin
`azureuser`. Chưa xác minh trực tiếp unit, drop-in, DB thực tế,
commit đang chạy, server pool thực tế và Caddy routing. Source Go Registry quản lý register/heartbeat/allocate từ room entries; không spawn Unity process. AUTH_DB_PATH bắt buộc tuyệt đối khi cấu hình, fallback user config directory, từ chối legacy data/smallarena.db chưa migrate. Không thực hiện SSH/VPS mutation.

### Release

1. Chờ Unity CI trên main thành công (quality gate và Windows artifact).
2. Chọn main trong workflow **Production release**. Workflow tự chọn Unity CI push
   thành công mới nhất cho SHA đã dispatch. Có thể nhập CI run ID để chọn chủ động,
   nhưng workflow vẫn yêu cầu cùng SHA/nhánh/workflow và artifact thuộc attempt hợp lệ.
   Windows ZIP được lấy lại theo SHA và checksum, Linux Server Mono build trên runner
   Ubuntu riêng với GameCI image digest. Image chính thức ubuntu-6000.6.8f1-linux-il2cpp-3 (tag 3.2.2 đã xác minh cùng digest a39a8efb01ee27972979a7a090e92034ad049cc521ad910b36b92f9ac04883e6); GameCI cài module linux-server cho Linux. Build backend vẫn Mono2x. HF02 kiểm tra đúng linux64_server_nondevelopment_mono (LinuxPlayer, UnityPlayer.so, Data), ghi Unity path/version và danh sách variations; fail-closed nếu thiếu. Layout xác minh từ archive linux-server chính thức Unity 6000.6.8f1, revision 237b6593792b. Không dùng đường dẫn linux64_server_mono cũ; C# builder và PowerShell wrapper dùng cùng variation.
   Go build Linux amd64 CGO=0. BuildReport Configuration đọc BuildSummary.options thay vì Debug.isDebugBuild của Editor.
   Windows artifact có hạn 3 ngày, release artifact 30 ngày.
3. Artifact `production-release-<SHA>` gồm Windows ZIP, deployment.tar.gz, manifest.json,
   SHA256SUMS.txt và admission-probe Linux self-contained. Manifest chứa SHA, CI run, timestamp build, Unity, target,
   protocol gameplay, Directory REST v1, protocol Directory và owner claim đọc từ source authoritative,
   hash migration SQL, SHA256 từng file và Windows ZIP. Tar có thứ tự ổn định,
   timestamp/mode chuẩn hóa; build Unity bản thân không cam kết tái lập từng byte.
   Không đóng DB/conf/secrets. Cùng SHA cho Client/Server; Go build cùng checkout.
4. `python3 tools/production/release.py verify --bundle deployment.tar.gz --sha256 <HASH> --commit <SHA>`
   kiểm tra tar, checksum, member regular file, path, kích thước, runtime, ELF,
   report, protocol. Không dùng tar extractall. Giữ nguyên các CI gate cũ.

Unity Linux 6000.6.8f1 đặt `UnityPlayer.so` cạnh executable và đặt Mono trong
`SmallArenaServer_Data/MonoBleedingEdge`, theo CopyFiles của release 51590395163.
Kiểm tra chính xác bộ thư viện x64 và cấu hình Mono, cùng managed assemblies trong
`SmallArenaServer_Data/Managed`. Khi điều tra lỗi, dùng `release-diagnostics-<SHA>-a<attempt>`
để xem tên, kích thước và mode của runtime cùng build report. Gói
`release-intermediate-<SHA>-a<attempt>` giữ ba ngày để tái chạy smoke với đúng SHA;
xác minh bằng `release.py verify-artifact --dir <dir> --commit <SHA>` trước khi dùng.
Intermediate và `validation-release-<SHA>-a<attempt>` không được production deploy chấp nhận.
Trước khi dùng layout mới trên VPS, admin cập nhật bản `release.py` root-owned
theo bước bootstrap đã duyệt. Bản cũ tìm Mono sai đường dẫn và sẽ từ chối bundle.

Validation trên nhánh audit dùng chính các bước build, pack và smoke của release,
sau đó tải lại bundle để xác minh và diễn tập systemd trên runner dùng một lần.
Rehearsal tạo unit riêng, cài payload đã xác minh, tiêm một candidate lỗi và kiểm
tra phục hồi con trỏ, process cùng bản sao SQLite. Diễn tập dùng Directory
loopback, tách khỏi SSH, Caddy và credential production.
Smoke chạy trên artifact thật đã bắt được lỗi ngắt KCP trước khi gửi
`VoluntaryLeaveAck`. Khi người chơi rời, server vẫn thu hồi session và quyền
input ngay, nhưng dành cửa sổ ngắn cho ACK ra transport trước khi đóng kết nối.
Probe chỉ retry lỗi `no_available_rooms` và yêu cầu logout thành công sau khi
xác minh admission và leave.

### Bootstrap có kiểm soát — admin thực hiện sau PO duyệt

Trước tiên kiểm tra read-only bằng `systemctl show -p MainPID -p FragmentPath -p WorkingDirectory
smallarena-directory.service smallarena-dedicated.service`, `ss -lntu`,
`df -h /opt/smallarena`, `free -m`. Xem unit/drop-in tại máy chủ, kiểm tra
AUTH_DB_PATH tuyệt đối của process Directory mà không đưa secret vào terminal chia sẻ.
Không dùng DB mới nếu có DB cũ; xác nhận schema_migrations, backup SQLite nhất quán,
quyền đọc/ghi của smallarena và đường dẫn durable nằm ngoài releases. Giữ nguyên Caddy,
secret EnvironmentFile, tham số process và pool chính thức đã kiểm tra.

Trong maintenance window đã duyệt, tạo thư mục root-owned
`/opt/smallarena/releases`, `/opt/smallarena/backups`, `/etc/smallarena`,
`/usr/local/lib/smallarena`. Tạo deployment account riêng
`smallarena-deploy`, thư mục staging `/home/smallarena-deploy/deploy` và
authorized_keys restricted (no agent/port/X11 forwarding, no PTY, key riêng).
Không cấp sudo shell hoặc quyền ghi code/config root. Cài release.py và deploy.py
từ commit đã review vào /usr/local/lib/smallarena, root:root mode 0644;
tạo wrapper root-owned /usr/local/sbin/smallarena-deploy mode 0755:

```sh
#!/bin/sh
exec /usr/bin/env -i PATH=/usr/bin:/bin /usr/bin/python3 /usr/local/lib/smallarena/deploy.py "$@"
```

Các lệnh bootstrap (chỉ chạy sau audit và PO duyệt, dùng checkout đã review):

```sh
sudo install -d -o root -g root -m 0755 /opt/smallarena/releases /usr/local/lib/smallarena
sudo install -d -o root -g root -m 0700 /opt/smallarena/backups /etc/smallarena
sudo install -o root -g root -m 0644 tools/production/release.py tools/production/deploy.py /usr/local/lib/smallarena/
# Nếu account chưa tồn tại:
sudo useradd --create-home --shell /bin/bash smallarena-deploy
sudo install -d -o smallarena-deploy -g smallarena-deploy -m 0700 /home/smallarena-deploy/deploy /home/smallarena-deploy/.ssh
# authorized_keys chứa public deployment key đã duyệt, prefix restrict.
sudo visudo -f /etc/sudoers.d/smallarena-deploy
```

Nội dung sudoers: `smallarena-deploy ALL=(root) NOPASSWD: /usr/local/sbin/smallarena-deploy`.
Sudoers kiểm tra bằng visudo: chỉ cho smallarena-deploy chạy wrapper trên;
wrapper giới hạn đúng năm đối số RUN, SHA, checksum, expiry, maintenance-approved.
Không thêm quyền systemctl trực tiếp. Root config /etc/smallarena/deploy.json
mode 0600, chứa đường dẫn DB thực tế, HTTPS URL và executable probe đã xác minh:

```json
{"database":"/absolute/persistent/auth.db","https_health":"https://YOUR_DOMAIN/healthz","probe":"/usr/local/lib/smallarena/admission-probe","probe_sha256":"VERIFIED_64_HEX_SHA256"}
```

**R01 bootstrap — bắt buộc trước triển khai:**

- Root sở hữu toàn bộ ancestors của deployment state, gồm /opt/smallarena
  (trước đây thuộc smallarena), releases, backups, lock, journal, current/previous.
  Sau khi xác minh và di chuyển data/log runtime writable ra ngoài release
  (ví dụ /var/lib/smallarena, journald), admin thực hiện trong maintenance:
  `sudo chown root:root /opt/smallarena` và `sudo chmod 0755 /opt/smallarena`.
  Không chown đệ quy DB hoặc data người dùng. Kiểm tra từng release gồm mọi
  thư mục/file root-owned, không writable bởi group/other, không symlink nội bộ.
  Host từ chối path/ancestor không đạt. Staging vẫn thuộc tài khoản upload;
  mở descriptor nofollow, kiểm tra chữ ký trước copy/giải nén/khôi phục.
- Tạo RSA signing key riêng với SSH key trên máy admin tin cậy:
  `openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out release-signing.key`
  và `openssl pkey -in release-signing.key -pubout -out release-signing.pub`.
  Lưu private key vào secret environment production `PROD_RELEASE_SIGNING_KEY`,
  chỉ cấp CI protected approval; không đưa private key lên VPS/repo.
  Cài public key bằng `sudo install -o root -g root -m 0644 release-signing.pub /etc/smallarena/release-signing.pub`.
  Authorization ký payload domain-separated gồm run, full commit, bundle SHA256,
  expiry; host OpenSSL xác minh với trust root cố định. Sudo wrapper nhận RUN,
  COMMIT, SHA256, EXPIRY, maintenance-approved. Chữ ký upload cùng artifact.
- Probe được build từ `tools/production/probe/AdmissionProbe.csproj.in` (.NET 10,
  vendor KCP của Mirror), sinh project chỉ trong Artifacts/ProbeProject để tuân thủ Scaffold, publish self-contained Linux x64 trong release artifact.
  Admin kiểm chứng provenance/checksum trước khi cài root-owned mode 0755 tại
  /usr/local/lib/smallarena/admission-probe. Tạo user chuyên biệt
  `sudo useradd --system --no-create-home --shell /usr/sbin/nologin smallarena-probe`.
  Tạo thư mục credentials riêng qua `sudo install -d -o root -g smallarena-probe -m 0750 /etc/smallarena-probe`; /etc/smallarena-probe/probe.json root:smallarena-probe mode 0640. Giữ nguyên quyền thư mục config dịch vụ hiện hữu.
  deploy.json vẫn 0600 root; probe_sha256 phải khớp checksum binary đã xác minh từ artifact. Host từ chối probe path/hash khác. Dùng tài khoản kiểm thử hợp lệ, không bao giờ log
  credentials, không dùng token management. Cấu hình probe.json (điền tại host):

```json
{"url":"https://YOUR_DOMAIN","username":"PROBE_ACCOUNT","password":"SET_ON_HOST","gameHost":"EXPECTED_ADVERTISED_HOST","gamePort":7777}
```

  Probe login HTTPS, allocate phòng private từ Dedicated đã register/ack,
  xác minh endpoint, gửi admission qua KCP reliable/Mirror batch, kiểm tra
  LobbySnapshot có room và User ID đăng nhập, gửi voluntary leave và chờ ACK,
  kiểm tra code cũ không còn joinable, logout. Chạy bằng user smallarena-probe
  với timeout 65s sau readiness của service, không in packet/secret.
  Cả candidate và rollback đều dùng probe. Không triển khai nếu probe chưa được
  kiểm chứng live; KCP loopback và Unity wire vectors chỉ là regression evidence.
  Probe cần endpoint đúng server đang deploy, không dùng trên pool có người chơi.
  Trước kích hoạt, admin phải đo memory/CPU trong maintenance trên VPS 887 MiB
  (không có số liệu VPS trực tiếp tại R01).


Migration lần đầu phải giữ nguyên legacy /opt/smallarena/server và executable
Directory hiện hành, xác định SHA thật và migration hashes. Dùng verified release
tương ứng làm baseline (hoặc phục hồi bản build cùng SHA, không tự gán manifest
cho binary chưa xác minh), giải nén an toàn vào releases/<SHA>, cấp quyền
root-owned read/execute cho runtime. Stop dedicated rồi directory, backup DB,
tạo current trỏ baseline; chỉnh systemd drop-in ExecStart/WorkingDirectory sang
current/server và current/directory/room-directory với toàn bộ tham số và
EnvironmentFile đã audit, Restart= policy giữ nguyên. daemon-reload, start
directory rồi dedicated, chạy health/admission, nếu không đạt khôi phục legacy
unit và start lại. Không xóa legacy trước khi baseline và rollback được kiểm chứng.

### Deployment

GitHub environment production chỉ cho main, required reviewer và ngăn self-review
nếu plan hỗ trợ. Secrets PROD_SSH_PRIVATE_KEY, PROD_SSH_KNOWN_HOSTS (host public
key lấy qua admin trusted channel, đối chiếu fingerprint out-of-band), variable
PROD_SSH_HOST; chỉ đặt environment variable PROD_DEPLOY_ENABLED=true sau bootstrap và xác minh protection/probe. Không lấy host key bằng ssh-keyscan rồi tin ngay. Thiết lập key
deployment riêng và sudoers như trên. Workflow Production deploy chọn main,
release_run thành công, nhập maintenance-approved rồi reviewer phê duyệt.
Không kích hoạt từ PR. Workflow kiểm tra provenance main/CI, SHA, upload staging
theo run ID, SSH strict host verification, host lock flock. Host kiểm tra artifact
và DB compatibility trước stop. Journal ghi trước activation, dừng dedicated
rồi directory, SQLite backup, atomic current symlink, start Directory rồi Unity,
health bounded: systemd/PID executable identity/local API/public HTTPS/probe.
Journal lưu old/candidate/previous và phase pending/committed. Pending rollback về old và previous gốc; committed phục hồi candidate và previous=old. Quyết định commit durable trước đổi previous, recovery idempotent. Lỗi giữ journal cho operator. Lần gọi có authorization hợp lệ tiếp theo phục hồi journal trước candidate mới. Không tự
restore DB cũ; migration hashes hoặc Directory/owner protocol khác thì từ chối trước stop. Release thay schema bị BLOCKED cho tới migration/recovery plan do PO duyệt, backup consistency và rollback compatibility được xác minh offline. Cleanup retention lỗi sau commit báo warning riêng, không rollback release đã commit. Retain current,
previous và 5 backup; journald của service theo chính sách OS, cấu hình SystemMaxUse
phù hợp disk. Workflow cố gắng dọn staging cả khi thất bại; admin dọn run bị hủy/mất kết nối còn sót định kỳ.

Recovery thủ công: khóa maintenance, kiểm tra journal/links và nhật ký
`journalctl -u smallarena-directory -u smallarena-dedicated --since today`
(cẩn thận redact thông tin nhạy cảm); xác định release cũ, kiểm tra DB schema,
stop đúng thứ tự, đổi symlink atomic, start đúng thứ tự, kiểm tra probe và
HTTPS. Nếu schema khác, dùng migration/recovery plan được duyệt. Không ghi đè
DB hiện tại bằng backup khi còn dữ liệu mới; phục hồi bản sao độc lập để đối
chiếu trước. Kiểm tra dung lượng staging/releases/backups, Caddy TLS, CPU/RAM/swap.
Không chạy hai Unity server đồng thời trên VPS 887 MiB.

### Trạng thái nghiệm thu

Repo có pipeline, signed authorization, kiểm thử package/backup/lock/recovery, probe thật sử dụng KCP và kiểm thử loopback. Chưa xác minh release Unity Linux thực tế, bootstrapping VPS, probe live end-to-end, acceptance Online và đo tải.
Không triển khai production trong PR này. M7.2 ngoài phạm vi.

Nguồn module runner: [GameCI Dockerfile](https://github.com/game-ci/docker/blob/main/images/ubuntu/editor/Dockerfile). Chỉ dùng container toolchain trên hosted runner, deployment vẫn native systemd.

R01 provenance: checkout full history; release chỉ nhận CI push main exact SHA. Artifact phải unique, non-expired, non-empty; rerun từ chối artifact cũ hơn attempt hiện hành. Deploy kiểm chứng CI job gốc và SHA từ release manifest, không cần tải lại Windows CI artifact đã được đóng gói (CI proof vẫn hợp lệ khi artifact 3 ngày hết hạn). Cần main CI xanh và chạy release thực tế sau review/merge.

HF04: Trước khi dựng Linux Server, Unity xác minh Git HEAD đầy đủ trong checkout GameCI với `GITHUB_SHA`. Ngoại lệ ownership chỉ áp dụng cho checkout đó trong lệnh đọc HEAD. Packaging yêu cầu SHA 40 ký tự trong report Linux mới, đồng thời đối chiếu SHA nguồn đầy đủ và report của Windows CI. Khi có lỗi report, xem tên platform và field trong log `Package verified release`.

### M7.1 R02 — Probe lifecycle, cleanup, deadlines và Linux artifact smoke gate

- **R02-01 (Probe failure cleanup & TTL):** Go Directory không có client cancel API; mỗi allocation private tạo lease + ticket + user quota với TTL phía server `30s` (`pruneLocked` giải phóng tự động khi hết hạn). Khi probe đã KCP-admitted nhưng lỗi/hết hạn trước `VoluntaryLeaveAck`, probe gửi best-effort `VoluntaryLeaveMessage` và kiểm tra `/v1/rooms/code/<code>` về `404` trong ngân sách cleanup; khi lỗi trước admission (sai endpoint/rejection/timeout), probe không kết nối KCP tới endpoint lạ, ghi chẩn đoán redacted về TTL `<= 30s` và luôn chạy logout có giới hạn thời gian mà không che lỗi chính.
- **R02-02 (Versioned probe lifecycle & safe update):** `admission-probe --contract` công bố JSON phiên bản (`probe_schema`, `protocols`, `directory_protocols`, `owner_claims`, `directory_api`). `deploy.py` hỗ trợ bảng `probes` theo protocol trong `/etc/smallarena/deploy.json` (mọi binary bắt buộc nằm trực tiếp trong `/usr/local/lib/smallarena`, root-owned, mode `0755`, khớp SHA-256 đã xác minh; tuyệt đối không chạy artifact từ staging/tarball dưới quyền root):

```json
{"database":"/absolute/persistent/auth.db","https_health":"https://YOUR_DOMAIN/healthz","probes":{"13":{"path":"/usr/local/lib/smallarena/admission-probe-p13","sha256":"VERIFIED_64_HEX"},"14":{"path":"/usr/local/lib/smallarena/admission-probe-p14","sha256":"VERIFIED_64_HEX"}}}
```

  Quy trình nâng cấp an toàn khi tăng protocol: admin xác minh provenance + `SHA256SUMS.txt` của `production-release-<SHA>`, cài song song binary mới vào `/usr/local/lib/smallarena/admission-probe-p<N>`, khai báo cả bản cũ và bản mới trong `deploy.json`, chạy deploy (host kiểm tra hợp đồng `--contract` cho cả `previous` lẫn `candidate` trước khi dừng dịch vụ, nên cả activation lẫn rollback đều dùng đúng probe tương thích), và chỉ gỡ bản cũ sau khi không còn khả năng rollback.
- **R02-03 (End-to-end deadlines & bounded cleanup):** `deploy.py` dùng ngân sách thời gian còn lại (`remaining_budget`) cho từng lệnh `systemctl` (cap `10s`), HTTP health (cap `5s`) và sleep retry trong tổng hạn `90s`, truyền `--timeout` (mặc định `55s`) cho probe dưới hạn ngoài `65s`. `Program.cs` dùng đồng hồ tổng + dự trữ cleanup (`1.5–5s`), mọi HTTP/KCP đều bị ràng buộc bởi `CancellationToken` theo thời gian còn lại và logout luôn bounded.
- **R02-04 (Isolated Linux release artifact smoke gate):** `tools/production/smoke_release.py` chạy ngay trong `production-release.yml` **trước** bước `upload-artifact`: giải nén an toàn `deployment.tar.gz` bằng `release.verify`, kiểm tra `admission-probe --contract`, khởi chạy `room-directory` đóng gói cùng SQLite tạm + token ngẫu nhiên và `SmallArenaServer.x86_64` đóng gói trên cổng loopback tự do, chạy `admission-probe --allow-loopback-http` với tài khoản tổng hợp (không dùng production credentials), xác minh dọn phòng sạch (`GET /v1/rooms` rỗng) và dừng sạch cả hai tiến trình. Thực thi release thật trên `main` diễn ra sau khi PR merge; không tạo phụ thuộc vòng.

### M7.1-AUDIT R01 — Partial rerun, VoluntaryLeaveConfirm và ranh giới nghiệm thu

- **R01-01 (Partial rerun provenance):** `provenance.py` đọc `jobs?filter=latest&per_page=100` để đánh giá trạng thái hiệu lực của từng job bắt buộc trên mọi attempt (hỗ trợ `Re-run failed jobs` và rerun từng job riêng lẻ), sau đó gắn artifact (`windows-standalone-<SHA>` / `production-release-<SHA>`) đúng vào cửa sổ thực thi (`started_at..completed_at`) của job tạo artifact (`Unity EditMode, Static Gates and Windows Build` hoặc `release`). `production-release.yml` truyền `needs.release.outputs.validation_artifact` để rerun riêng `verify-validation-download` vẫn tải đúng bundle của attempt đã tạo. **Bắt buộc full rerun** khi: (1) Windows artifact đã hết hạn (>3 ngày), (2) job tạo artifact đã rerun nhưng artifact mới không tồn tại, (3) xuất hiện nhiều hơn 1 artifact cùng tên trong cùng cửa sổ attempt tạo artifact, hoặc (4) phát hiện concurrent rerun đổi `run_attempt` giữa lúc chọn artifact. Không bao giờ fallback sang commit khác.
- **R01-02 (`VoluntaryLeaveAck` + `VoluntaryLeaveConfirm`):** Khi nhận `VoluntaryLeaveMessage`, server thu hồi `RetainedPlayerSession`, hủy `Actor`, xóa member khỏi `lobby.Room` & `bindings`, gán `isAuthenticated = isReady = false` ngay lập tức, gửi `VoluntaryLeaveAck` trên KCP Reliable và đưa connection vào `pendingVoluntaryDisconnects` với hạn tối đa `2.0s` (không dùng sleep mù `250ms`). Client và `AdmissionProbe` gửi `VoluntaryLeaveConfirm` ngay khi nhận `VoluntaryLeaveAck`; server ngắt kết nối ngay khi nhận `VoluntaryLeaveConfirm`, khi peer tự ngắt (tương thích ngược v13), hoặc khi hết hạn `2.0s`. Reconnect 15s khi ngắt đột ngột và luật Victory giữ nguyên.
- **R01-03 (4 tầng kiểm chứng & nâng cấp verifier trước deploy):**

| Tầng kiểm chứng | Phạm vi & Bằng chứng | Thay thế được nghiệm thu VPS thật? |
|---|---|---|
| 1. Fixture / Unit | `test_release.py`, `test_deploy.py`, `test_smoke_release.py`, `AdmissionProbe --self-test` (gồm KCP delay/loss) | Không |
| 2. Isolated Runtime | `smoke_release.py` chạy `SmallArenaServer.x86_64` + `room-directory` đóng gói + SQLite tạm + KCP probe loopback | Không |
| 3. Disposable Rehearsal | `rehearse_rollback.py` trên runner `ubuntu-24.04` (`/var/lib`, systemd tạm, RSA auth, tamper rejection, probe `--contract`, activation/rollback, SQLite backup) | Không — dùng loopback health & key tạm |
| 4. Real VPS Acceptance | **PENDING / BLOCKED** tới sau merge `main` + `workflow_dispatch` + maintenance window PO duyệt (SSH/sudoers, Caddy HTTPS, live probe, đo RAM 887 MiB) | Bắt buộc trước khi bật `PROD_DEPLOY_ENABLED=true` |

  **Nâng cấp verifier trước deploy:** Trước khi kích hoạt release dùng bố cục `SmallArenaServer_Data/MonoBleedingEdge`, admin bắt buộc cập nhật `/usr/local/lib/smallarena/{release.py,deploy.py}` từ commit `main` đã review (`root:root 0644`) và cài đặt `admission-probe` mới đã xác minh SHA-256 vào `/usr/local/lib/smallarena/` rồi khai báo trong `/etc/smallarena/deploy.json` (`0600`).
