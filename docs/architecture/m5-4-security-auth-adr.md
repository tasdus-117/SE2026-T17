# M5.4 — Security-First Auth và User System (SEC-ADR-01–07)

Ngày đối chiếu: **10/12/2026**. Đây là các quyết định kiến trúc theo scope M5.4; trạng thái code và acceptance được tách riêng. Không thay luật combat, 7 asmdef, Directory REST v5, RoomOwnerClaim v2 hoặc ReconnectProtocol v6.

## Trạng thái và nguồn chuẩn

| Phần | Source đã xác minh | Trạng thái |
|---|---|---|
| M5-03/M5-01–02 | Dedicated boot/build seam, leader, HTTP directory | Đã có trên main; không đồng nghĩa Linux/VPS/WAN nghiệm thu |
| M5.4-A | `origin/main` `b6af25886545931b4aee8d6644c55454fec802f8`, merge PR #82 | Auth/SQLite đã merge |
| M5.4-B | [Source b75d2ac](https://github.com/tasdus-117/SE2026-T17/tree/b75d2ac005d0088b440b5a9208f825a6b3161fbc/services/room-directory), nhánh `feat/m5-4b-authenticated-allocation-tickets` | Đã triển khai trên nhánh; **chưa có trên origin/main tại lần fetch này** |
| M5.4-C/D/E | Ticket → Mirror, client auth UX, transport/VPS hardening | Chờ triển khai và review/acceptance |

Không ghi M5.4-B đã merge chỉ từ context hoặc kết quả test nhánh. Trên main hiện tại chưa có `internal/directory/allocation.go`/`tickets.go`; các mô tả B bên dưới thuộc revision nhánh đã ghi. [M5-00](m5-dedicated-server-cd.md) là spec/audit lịch sử, gồm giới hạn “account/database ngoài scope” của thời điểm đó; M5.4 bổ sung phạm vi này, không sửa lại evidence lịch sử.

Nguồn A: `services/room-directory/internal/auth/{config,store,migrate,password,throttle,service,handler}.go`, `migrations/001_init_auth.sql`, `cmd/room-directory/main.go`. Nguồn B: `internal/directory/{allocation,tickets,directory}.go`, `internal/identity/user.go`, thay đổi `auth.Service.AuthenticateAccessToken`. Nguồn Unity: `ArenaDedicatedServer`, `ArenaLaunchOptions`, `DirectoryConnectionOptions`, `ArenaNetworkManager`, `ServerReconnectController`. Lệnh runtime và env: [README gốc](../../README.md), [Go README](../../services/room-directory/README.md).

## Trust boundaries và invariants

```mermaid
flowchart LR
    C["Unity Client — D: user tokens chỉ trong RAM"]
    subgraph Go["Go modular monolith control plane"]
        A["Auth HTTP API"]
        S[("SQLite WAL — users/auth sessions/hash verifiers")]
        D["Directory HTTP API"]
        R["RAM Registry — rooms/quota/tickets"]
        A --> S
        D -. "authenticate trước Registry lock" .-> A
        D --> R
    end
    U["Unity Dedicated — C: consume ticket, giữ identity claims"]
    C <-->|"HTTPS public; HTTP chỉ loopback dev"| A
    C <-->|"HTTPS allocate / joiner ticket"| D
    C -->|"ticket qua game admission; encrypted WAN yêu cầu ở E"| U
    U -->|"HTTPS management Bearer / internal consume"| D
```

- Game state vẫn do Unity server quyết định. Go quản lý account/auth session và quyền vào room, không tính damage/HP/score hay chạy physics.
- Shared.Domain/Shared.Protocol thuần C#, không thêm asmdef; Go packages không thay Unity assembly graph. Networking/Server không tham chiếu ngược Client/UI.
- User access/refresh token, management token, owner proof và reconnect token là **bốn loại credential khác nhau**; không dùng thay nhau. `UserID`, `AuthSessionID`, `RoomInstanceId`, `PlayerSessionId` và `BindingGeneration` cũng không phải cùng identity/epoch.
- **Policy D:** client giữ user tokens trong RAM, không PlayerPrefs, file, URL, clipboard, log hoặc serialized asset. Hiện Unity chưa có user-token holder/login UI; đây là acceptance requirement cho D, không phải tính năng đã kiểm chứng.
- Dedicated không nhận password hash hay user access/refresh token. C chỉ chuyển admission ticket tới Go, nhận identity đã xác minh; management secret riêng cấp cho server và không phát cho client.

## SEC-ADR-01 — HTTP Auth tách Mirror/KCP admission

**Quyết định:** đăng nhập HTTPS không tự tạo Mirror connection/authority. Client xin quyền room bằng access token, nhận ticket 32-byte CSPRNG (43 ký tự Base64URL), single-use, tối đa **30s**, bound `(UserID, AuthSessionID, RoomID, AllocationGeneration, ProtocolVersion=5)`.

**B đã triển khai trên nhánh:**

| Endpoint | Credential / body | Kết quả |
|---|---|---|
| `POST /v1/rooms/allocate` | User Bearer; `{"protocolVersion":5}`, optional `Idempotency-Key` | Room/ownerKey + `admissionTicket`, `allocationGeneration`, `expiresInSeconds`, `leaseExpiresInSeconds` |
| `POST /v1/rooms/{roomId}/tickets` | User Bearer; `{"protocolVersion":5}` | 201 `{ticket,expiresInSeconds,allocationGeneration,room}` |
| `POST /v1/internal/tickets/consume` | Management Bearer; `{ticket,roomId,allocationGeneration,protocolVersion}` | 200 `{userId,username,displayName,authSessionId}` |

Consume dưới một Registry transaction/lock: hash tồn tại, còn TTL, đúng room/generation/protocol, room active/đủ slot và user chưa admitted → xóa ticket, ghi membership → trả claims. Replay 401/409, wrong binding 409. Request strict JSON, max8192 bytes, response no-store. Endpoint consume mới **fail-closed nếu management secret trống**; các management route cũ vẫn giữ dev semantics.

Ticket store giữ SHA-256 + claims. Retry cần cùng proof chưa dùng nên có **bản sao AES-GCM encrypted trong RAM** của lease, key RAM riêng per process; không lưu plaintext retry proof vào SQLite/log. Ticket/registry/quota không survive restart. Identity trong ticket là snapshot khi issue; logout sau issuance không tự thu hồi proof đã issue trong cửa sổ tối đa 30s hiện tại.

**C còn phải làm:** gửi ticket từ client qua admission envelope, consume server-to-server trước roster/spawn/leader claim; map claims vào participant, giữ phòng 4 người và binding/life fences. Không tin `displayName`, `userId`, generation do client tự khai. Không dùng `connection.isAuthenticated` hoặc RoomCode như bằng chứng account. Cần xử lý consume thành công nhưng Mirror admission thất bại và đồng bộ user departure; không retry consume như thao tác idempotent.

## SEC-ADR-02 — Transport security

**Quyết định:** public Auth/Directory/internal consume phải qua HTTPS; plaintext HTTP chỉ dùng loopback dev. Unity `DirectoryConnectionOptions.Read` đã từ chối public HTTP URL, userinfo/path/query/fragment. Go `main.go` vẫn dùng TCP/HTTP, **chưa tự terminate TLS**; reverse proxy/certificate là deployment requirement ở E.

HTTPS Directory không mã hóa KCP. Trước public WAN cần encrypted game transport, xác thực/pin server identity và bảo vệ management endpoint; không coi RoomCode/token ngắn hạn là encryption. Đánh giá wrapper EncryptionTransport hiện có trước khi chọn cấu hình, không mặc định đã bật trên prefab. Không mở internal consume công khai thiếu secret, không bật trust mọi forwarded headers. Client không được mang management secret để “sửa” 401.

**E còn phải kiểm chứng:** TLS/cert rotation, encrypted KCP và server identity, trusted-proxy IP/rate budget, secret provisioning/drain/rollback, Linux/VPS và impairment acceptance. Không thêm flag hay hứa public endpoint khi chưa triển khai.

## SEC-ADR-03 — HTTP session lifecycle độc lập GameSession

**A đã merge:** access token opaque CSPRNG32 byte, TTL **15 phút**; refresh token opaque, idle **60 phút**, session tuyệt đối **8 giờ**. SQLite chỉ lưu SHA-256 token hashes. Refresh rotation atomic: token cũ `consumed_at`, token mới `replaced_by`, cùng family/session; dùng lại proof đã consume thu hồi session và xóa access tokens. Logout thu hồi session, `/me` kiểm active user/session/TTL. `/me` không kéo dài idle window; refresh có cập nhật activity. Cleanup mỗi phút gắn server context, giữ consumed proofs đến hết session để phát hiện replay.

`AuthSessionID` là identifier, không phải bearer token. `RetainedSessionTracker` là game-session RAM khác, dùng `PlayerSessionId`, reconnect proof, grace15s, `BindingGeneration`, baseline ACK/commit. HTTP refresh thất bại không được client tự sửa authoritative HP/score hoặc lấy lại authority cũ. D khóa các thao tác Online mới khi hết auth; C/D phải giữ reconnect/game-session contract thay vì dùng access token làm reconnect proof. Không tự động phá trận hiện tại chỉ vì UI cần đăng nhập lại.

## SEC-ADR-04 — Password và bounded hashing

**A đã merge:** username ASCII `[a-zA-Z0-9_]` 3–20; displayName trim, 2–20 printable/non-control rune; password UTF-8 **15–128 rune**, không ép composition, denylist common passwords nhúng. Argon2id PHC v19: salt CSPRNG16 byte, mặc định `m=32768 KiB,t=2,p=2`, hash32 byte.

- Env: `AUTH_ARGON2_MEMORY_KIB`, `AUTH_ARGON2_TIME`, `AUTH_ARGON2_THREADS`, `AUTH_MAX_HASH_CONCURRENCY=2`, `AUTH_HASH_QUEUE_SIZE=16`; config có upper bounds, tổng Argon2 memory tối đa512MiB.
- Semaphore + queue hữu hạn, chờ tối đa3s; quá tải 503 `auth_busy` + `Retry-After`. Không spawn goroutine hash vô hạn.
- Login **5/IP/phút**, register **3/IP/giờ**; backoff progressive **1–32s** theo `(peer IP, normalized username)` trước hash. Maps hữu hạn/TTL; policy hiện process-local, không chia sẻ replica.
- Unknown user vẫn chạy dummy Argon2 verification; wrong password/unknown user cùng 401 `invalid_credentials`. Không tuyên bố latency tuyệt đối bằng nhau chỉ từ unit test.
- Chỉ dùng `RemoteAddr`; X-Forwarded-For chưa được tin. Sau proxy, quota có thể gom về IP proxy cho đến khi E thêm trusted-proxy policy.

## SEC-ADR-05 — SQLite và lock isolation

**A đã merge:** `modernc.org/sqlite` pure-Go; default `AUTH_DB_PATH=./data/smallarena.db`, migrations nhúng/versioned trong `schema_migrations`; bảng users, auth_sessions, refresh_tokens, access_tokens và FK cascade/indexes. WAL, busy_timeout5000, foreign_keysON, một DB connection; transaction ngắn, data values parameterized, không hash trong transaction.

Parent POSIX phải **0700**, DB **0600**; parent đã tồn tại không private bị từ chối, không hạ check để test pass. Windows Chmod không thay NTFS ACL. DB/WAL/SHM/data không commit; Docker UID65532 cần private persistent volume `/data`, không mount thì thay container mất accounts. Graceful shutdown dừng worker và HTTP drain trước Close DB.

Directory chỉ biết authenticator/verified identity seam. **B authenticate SQLite trước Registry lock**; Registry chỉ thao tác RAM, không query DB/Argon2 dưới mutex. Không thêm room/account data vào cùng Registry transaction để né lock ordering.

## SEC-ADR-06 — Quota, retries và authoritative identity

**B đã triển khai trên nhánh:** mỗi UserID giữ tối đa **1** room, gồm owner reservation, joiner ticket pending, membership đã consume. Reservation **30s**; abandoned proof hết hạn giải phóng quota chưa active. Idle pool không cấp joiner ticket để bỏ qua owner allocation; pending joiner tickets tính capacity4.

`Idempotency-Key` optional, 1–128 printable ASCII, scoped UserID, cache tối đa60s; retry cùng auth session chia sẻ pending ACK và cùng proof chưa dùng, không reserve thêm server hoặc gia hạn lease. Sau consume/cleanup hoặc đổi auth session không tái cấp admission bằng retry. `AllocationGeneration` uint64 do registry tăng cho lease mới, không tái dùng khi remove/re-register cùng room ID trong process. OwnerKey/HB/ACK giữ tương thích; fields expiry cũ giữ lại, không tự đổi Directory v5 thành Reconnect v6.

DELETE, TTL, heartbeat Idle/Waiting zero players/unleased xóa memberships/tickets/quota/retry cache. Maps giới hạn2048 tickets/4096 retry entries; quá tải503. **Giới hạn B:** reporter chưa gửi danh sách user departure; quota active giữ đến room cleanup, không đoán identity từ giảm count. Restart/multi-replica presence/quota reconciliation chưa có. C/E phải chốt trước public acceptance.

**Identity:** A sở hữu UserID và DisplayName trong users; B trả verified claims. C phải bind chúng vào room/participant và server snapshots; D hiển thị snapshot, không gán quyền Leader bằng account name. Hiện lobby Unity vẫn có game identity/labels riêng; chưa tuyên bố Auth DisplayName đã đồng bộ HUD.

## SEC-ADR-07 — Guest và Direct Connect

| Topology | Policy đích | Tình trạng source Unity hiện tại |
|---|---|---|
| Offline | Guest local, không gọi Online allocation | Luồng offline hiện hữu |
| LAN Listen Host | Guest LAN, lobby/governance như cũ | Luồng LAN hiện hữu, không dùng user auth |
| Direct Dedicated dev được admin cho phép | Guest chỉ trong cấu hình dev được kiểm soát | Direct Host + Port đã có; chưa có production auth/Guest guard |
| Production Dedicated, kể cả Direct IP | **Fail-closed** nếu thiếu/invalid ticket/identity | C còn phải enforce, không được suy từ UI chọn Online/LAN |

Direct Connect là cách chọn endpoint, **không phải** quyền Guest và không phải bằng chứng room là dev. Dedicated topology tách discovery origin (`Lan`/`Online`). Không có flag `--allow-guests`/production-auth flag được đặc tả là đã tồn tại; C/D/E phải bổ sung và review config thật trước khi viết lệnh sử dụng. CLI `--arena-*` compatibility/fixtures phải được bảo toàn và không thành production bypass.

## Ownership và acceptance gates

| Owner | Bàn giao / điều kiện |
|---|---|
| TV1 @xzviett | Go backend/persistence/quota/ticket lifecycle; Mirror binding/presence, transport/security, VPS/operations và test evidence theo SHA |
| TV3 @tasdus-117 | Login/Register/Guest UX, RAM-only tokens, refresh/logout, Hub error/cancel/retry; không đưa server credential vào client |
| TV2 @HoangLong205 | GameRules/combat không đổi bởi auth; phối hợp test lifecycle/identity/reconnect, không đổi tuning để làm acceptance pass |

- A: migrations/persistence, policy, bounded overload, rotation/reuse/logout/expiry, race tests và CGO0 build.
- B: 401/no authority trước auth, quota/idempotency concurrency, single consume winner, TTL/generation/wrong-room/protocol fences, room cleanup; auth ngoài mutex.
- C: production Dedicated từ chối Guest/invalid proof; verified identity trước roster/spawn/leader; lỗi admission sau consume được cleanup, departure/rematch/reconnect không rò quota hoặc stale binding.
- D: login/register lỗi rõ ràng, token RAM-only, refresh/logout/cancel không late-response join; Guest không gọi Online allocator, không fallback LAN im lặng khi auth lỗi.
- E: TLS/encrypted WAN, proxy/rate/secret isolation, restart/drain, Linux/VPS/impairment và nhiều client thật cùng SHA. Local Go race tests không thay chứng nhận WAN.

PR docs này chỉ đối chiếu source/links/UTF-8/diff; không chạy Go/Unity/build/deploy và không tạo evidence runtime mới. Team review/sign-off C/D/E và public acceptance vẫn PENDING.
