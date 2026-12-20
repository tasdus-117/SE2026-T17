# Central Room Directory — M5-03

> Trạng thái: M5.4-A đã merge (PR #82); tài liệu này mô tả source M5.4-B trên PR #83, gồm allocation authorization và admission tickets. C/D vẫn cần tích hợp Mirror/client; chưa phải admission Online end-to-end. Xem [SEC-ADR-01–07](../../docs/architecture/m5-4-security-auth-adr.md) và [lệnh Dedicated/Client](../../README.md).

> Client release configuration (TV3): CLI `--directory-url` > env `SMALLARENA_DIRECTORY_URL` > optional `StreamingAssets/ClientDirectory.json` (`{"directoryUrl":""}`) > Online unavailable. Only the public URL belongs in this file; no server/admin credentials. Missing/malformed packaged config preserves LAN/offline. Dedicated configuration is unchanged. See [current TV3 setup and verification](../../docs/testing/tv3-online-hub.md).

Dịch vụ Go `net/http`: directory vẫn dùng RAM + `sync.RWMutex`; module auth riêng dùng SQLite pure-Go (`modernc.org/sqlite`) và Argon2id (`golang.org/x/crypto`). Directory HTTP không thay thế KCP gameplay.

## Chạy local

```powershell
cd services/room-directory
go test -race -v ./...
$env:ROOM_DIRECTORY_ADDR = '127.0.0.1:18080'
$env:AUTH_DB_PATH = Join-Path (Get-Location) 'data/smallarena.db'
$secret = Read-Host 'Management token' -AsSecureString
$env:ROOM_DIRECTORY_AUTH_TOKEN = [Net.NetworkCredential]::new('', $secret).Password
go run ./cmd/room-directory
```

Bind mặc định `127.0.0.1:8080`, đổi bằng `ROOM_DIRECTORY_ADDR`. `ROOM_DIRECTORY_AUTH_TOKEN` bật Bearer authentication cho mọi API quản trị; dedicated server dùng cùng secret qua `SMALLARENA_DIRECTORY_TOKEN`. Không ghi secret thật vào log/history. Nếu token trống, chỉ các API quản trị legacy ở loopback-dev giữ semantics mở; `/v1/internal/*` luôn fail-closed. Non-loopback cần HTTPS reverse proxy được allowlist và management token.

Windows với TDM-GCC thiếu synchronization symbols khi link race runtime: đặt `$env:CGO_LDFLAGS='-lsynchronization'` cho lệnh test. Linux không cần workaround này.

## REST contract

JSON camelCase; request tối đa 8192 byte; lỗi `{"code":"..."}`. Room ID là GUID `N` 32 hex; code đúng 6 ký tự alphabet `ABCDEFGHJKLMNPQRSTUVWXYZ23456789`; `maxPlayers=4`, `protocolVersion=5`.

| Method / Path | Quyền | Hành vi |
|---|---|---|
| GET /healthz | Public | 200 `{"status":"ok"}` |
| POST /v1/rooms/register | Bearer | Register/refresh cùng room epoch/endpoint/code |
| POST /v1/rooms/{roomId}/heartbeat | Bearer | Count/state + refresh TTL, trả pending assignment |
| POST /v1/rooms/{roomId}/allocation-ack | Bearer | ACK `ownerKeyVerifier` sau khi server arm lease |
| DELETE /v1/rooms/{roomId} | Bearer | Unpublish khi drain |
| GET /v1/rooms | Public | `{rooms:[...]}`, chỉ phòng `visibility: "public"` hợp lệ, tối đa 64, sorted RoomCode |
| GET /v1/rooms/code/{roomCode} | Public (rate-limited 30/IP/phút) | Lookup chính xác cho cả phòng Public và Private không phân biệt hoa/thường; 404 nếu mất/hết TTL; 429 `rate_limited` nếu vượt ngưỡng |
| POST /v1/rooms/allocate | User Bearer | Body `{"protocolVersion":5,"visibility":"public"|"private","roomName":"..."}` (`visibility` mặc định `"public"`, `roomName` tùy chọn 1–32 ký tự); reserve idle server atomically; optional `Idempotency-Key` |
| POST /v1/rooms/{roomId}/tickets | User Bearer | Body `{"protocolVersion":5}`, ticket cho joiner |
| POST /v1/internal/tickets/consume | Management Bearer | Atomically consume ticket và trả verified identity |

Registration: `roomId`, `roomCode`, `roomName`, `host`, `port`, `currentPlayers`, `maxPlayers`, `state`, `protocolVersion`, optional `ownerKeyVerifier`, `ownerPending`. Heartbeat: `currentPlayers`, `state`, `ownerPending`. States: `Starting`, `WaitingForPlayers`, `Countdown`, `InProgress`, `Ended`, `Draining`. Heartbeat 5s, TTL 15s inclusive, sweep 2s; lookup cũng prune. Heartbeat 404 yêu cầu re-register. Code collision trả 409; store tối đa 256 instances.

Allocation chỉ chọn Waiting/zero players/unleased/no owner pending. Sinh CSPRNG 256-bit URL-safe owner key (43 chars), giữ reservation 30s + SHA-256 verifier. Heartbeat trả `allocated`, `ownerKeyVerifier`, `leaseExpiresAtUtc` (Unix ms). Server arm verifier **trước** ACK; allocate chờ tối đa 8s trước khi trả endpoint + owner key + admission ticket. Public list/code không trả key/verifier/token. Idle/unclaimed room ẩn khỏi browser để khách không chiếm initial leader trước creator.

503 `no_available_rooms` khi hết idle server; `allocation_not_ready` khi chưa ACK. Timeout/cancel không giải phóng reservation sớm, tránh cấp kép; chờ 30s/room epoch reset. Restart dịch vụ mất RAM registry/tickets/quota; reporter đăng ký lại, lease đã arm vẫn được dedicated server bảo vệ. Chỉ accounts/auth sessions được persist ở SQLite; không có room persistence/orchestrator M6.

## Unity và container

- Client: `--directory-url https://directory.example.com` hoặc `SMALLARENA_DIRECTORY_URL`, chọn Online trong Hub. Remote URL bắt buộc HTTPS; HTTP chỉ cho loopback.
- Dedicated: thêm URL, `SMALLARENA_DIRECTORY_TOKEN`, `SMALLARENA_PUBLIC_HOST`, cùng `--dedicated-server --port 7777`. URL trống giữ direct-connect; LAN giữ UDP47777.
- Online Create → allocate → `JoinDedicatedRoom(endpoint, ownerKey)` → StartClient; không StartHost/fallback LAN. Session mode giữ qua rematch/reconnect; UI dùng IsLeader.
- Hủy/mode switch fence HTTP generation. Hide sau admission không dừng client đã commit. Drain chờ DELETE trong deadline hiện có; crash/StopServer trực tiếp dựa TTL làm fallback.

```sh
docker build -t smallarena-room-directory services/room-directory
docker run --rm -p 127.0.0.1:8080:8080 --env ROOM_DIRECTORY_AUTH_TOKEN smallarena-room-directory
```

Multi-stage static Go, scratch/non-root 65532, healthcheck `/room-directory healthcheck`. Đặt TLS reverse proxy trước public HTTP; server token không đưa vào client. `public-host` phải reachable; không có NAT traversal/UDP relay. TLS directory **không mã hóa KCP/reconnect**. WAN encryption/rate limits/CD thuộc M5-04, chưa chứng nhận Internet acceptance.

## M5.4-A — Auth và persistence

Auth là control plane độc lập; M5.4-B bên dưới yêu cầu user token tại allocation/ticket issuance. Directory v5, RoomOwnerClaim v2 và Reconnect v6 không đổi. Không dùng server management token làm user token.

| Route | JSON / quyền | Kết quả |
|---|---|---|
| POST /v1/auth/register | `username`, `password`; `displayName` optional (blank defaults to username) | 201 `{id,username,displayName}`; trùng username 409 |
| POST /v1/auth/login | `username`, `password`, optional `clientFingerprint` | 200 `{accessToken,refreshToken,expiresInSeconds,user,settingsRevision,tutorialStatus}` |
| POST /v1/auth/refresh | `refreshToken` | 200 token pair mới cùng trạng thái tài khoản; reuse token đã dùng thu hồi toàn session |
| POST /v1/auth/logout | Bearer access token; body rỗng hoặc `{}` | 204, thu hồi session và xóa access tokens |
| PUT /me/tutorial-completion | Bearer access token; body rỗng hoặc `{}` | 204, hoàn thành Tutorial cho tài khoản trong phiên; gọi lại an toàn |
| PATCH /v1/auth/display-name | Bearer access token; `{displayName}` (trimmed, 2–24 printable characters) | 200 `{userId,username,displayName}`; 400 invalid, 401 unauthenticated, 429 rate limit |
| GET /v1/auth/me | Bearer access token | 200 `{id,username,displayName}` |

Lỗi auth dùng `{"error":"..."}`; unknown user/wrong password cùng 401 `invalid_credentials`. JSON tối đa 8192 byte, cấm unknown/trailing fields, phản hồi `no-store`. Tokens là 32-byte CSPRNG Base64URL; DB chỉ giữ SHA-256, không ghi token/password vào log. `clientFingerprint` chỉ metadata, không phải bằng chứng xác thực.

Migration 003 gán `tutorialStatus: "legacy"` cho tài khoản hiện hữu. Đăng ký mới lưu `"pending"` cùng hàng tài khoản và chỉ chuyển sang `"completed"` khi client báo đã thực hiện đủ các bước hướng dẫn. Trạng thái này phục vụ onboarding, không cấp quyền hay phần thưởng. Nâng cấp tất cả instance Directory trước khi phát hành client mới. Client cũ vẫn đọc được phản hồi có trường bổ sung. Client mới cần trạng thái hợp lệ để chọn cảnh sau đăng nhập.

- `AUTH_DB_PATH`: đường dẫn tuyệt đối đến file SQLite. Nếu không cấu hình, dùng `os.UserConfigDir()/SmallArena/room-directory/smallarena.db` (ổn định khi đổi working directory). Nếu phát hiện DB cũ `./data/smallarena.db` khi chưa đặt biến, startup dừng và yêu cầu chỉ rõ đường dẫn tuyệt đối của DB cũ; không tự di chuyển/ghi đè. Migration nhúng/versioned, WAL, synchronous=FULL, busy_timeout=5000, foreign_keys=ON; Settings CAS chỉ trả thành công sau commit. Một connection, transaction ngắn, không giữ DB khi hash. Folder mới 0700, file 0600 (POSIX); parent đã có phải 0700 hoặc startup từ chối. Windows `Chmod` không thiết lập NTFS ACL. `data/`, `*.db`, `*.db-wal`, `*.db-shm` được ignore trong service; không commit DB, không đặt vào share/public directory.
- `AUTH_ARGON2_MEMORY_KIB=32768`, `AUTH_ARGON2_TIME=2`, `AUTH_ARGON2_THREADS=2`; salt 16 byte, key 32 byte, PHC Argon2id v19. Username ASCII 3–20; displayName tùy chọn khi register: trim/printable 2–20 rune; profile update 2–24 rune; password 15–128 rune + denylist nhúng, không ép composition.
- `AUTH_MAX_HASH_CONCURRENCY=2`, `AUTH_HASH_QUEUE_SIZE=16`; hàng đợi chờ tối đa 3s, quá tải trả 503 + Retry-After. Config bị giới hạn CPU/memory, tổng Argon2 memory tối đa 512 MiB.
- Profile updates: 10/user/phút và 30/IP/phút, `429 Retry-After`; không đổi token/session, tên mới được đọc khi cấp admission ticket tiếp theo.
- Login 5/IP/phút, register 3/IP/giờ, exponential backoff 1–32s theo IP + normalized username; maps giới hạn 8192 entries và expiry. Chỉ dùng peer `RemoteAddr`, **không tin** X-Forwarded-For. Sau reverse proxy, các client dùng chung IP quota cho đến khi có trusted-proxy policy; thêm edge limits khi triển khai. Limits là process-local, không tự chia sẻ giữa replica.
- Access 15 phút; refresh idle 60 phút, session tuyệt đối 8 giờ. Refresh atomic rotation cập nhật activity; `/me` không kéo dài refresh window. Token cũ được giữ đến hết session để phát hiện replay. Cleanup mỗi phút, dừng theo server context; DB đóng sau HTTP drain.
- Docker có `/data` private thuộc UID 65532, `AUTH_DB_PATH=/data/smallarena.db`. **Mount persistent volume** tại `/data` (quyền UID 65532); không mount thì dữ liệu mất khi thay container. Scratch/static build không cần CGO; Go race tests vẫn cần C compiler.
- VPS/systemd: đặt `AUTH_DB_PATH=/var/lib/smallarena/auth.db` (ví dụ), tạo thư mục riêng 0700 thuộc tài khoản chạy service, giữ nguyên path và mount qua restart/redeploy. Kiểm tra dòng startup `auth database opened` trước và sau restart; dùng SQLite Online Backup API khi service chạy để sao lưu có WAL, không chỉ copy file DB chính. Nếu phục hồi bản backup cũ hơn revision client đã xác nhận, client giữ snapshot hợp lệ và báo lỗi để kiểm tra DB/retry. Không xóa DB để xử lý sync. Local Windows launcher mặc định dùng `%LOCALAPPDATA%/SmallArena/local-online-stack/auth.db`; chỉ cần `-DatabasePath` nếu muốn chỉ rõ file khác, ưu tiên đường dẫn tuyệt đối. Các client đăng nhập tài khoản khác nhau có thể dùng chung Settings root: lease riêng theo User ID bảo vệ profile JSON, `device.json` dùng khóa ngắn hạn và merge các trường thiết bị vừa thay đổi. Nếu nhiều client đăng nhập cùng một User ID, dùng `SMALLARENA_SETTINGS_DIR` riêng, ổn định qua khởi động lại. Không cho bản client dùng cơ chế khóa cũ và bản mới ghi chung một thư mục cache.
- CI thêm job `Go auth and room directory` (Go 1.23.x, race tests + CGO_ENABLED=0 build), giữ nguyên bốn job hiện tại và `CI Quality Gate`. Muốn job Go thành branch-protection required check cần cấu hình repository riêng.

```powershell
go mod tidy
go test -race -v ./...
go test -bench=BenchmarkArgon2id -benchmem ./internal/auth
$env:CGO_ENABLED='0'
go build -o "$env:TEMP/room-directory-test.exe" ./cmd/room-directory
```

Benchmark dùng profile production mặc định; functional tests dùng profile nhẹ để không biến race suite thành load test. Không trả account credentials qua directory listing; chưa triển khai login UI, Guest policy, JWT, email/reset-password hoặc WAN KCP encryption ở work package này.

## M5.4-B — Allocation authorization và single-use admission

`POST /v1/rooms/allocate` và `POST /v1/rooms/{roomId}/tickets` bắt buộc `Authorization: Bearer <accessToken>` từ login. `auth.Service.AuthenticateAccessToken` chạy **trước** registry lock; shared `internal/identity.User` có AuthSessionID nội bộ, không thêm field vào JSON `/me`. Directory không gọi SQLite hay Argon2 dưới mutex.

- Quota: mỗi UserID tối đa một room, tính cả owner reservation, joiner ticket chờ và membership đã consume. Pending reservation/ticket hết hạn inclusive sau 30s giải phóng quota nếu chưa active. DELETE, room TTL và heartbeat Idle/WaitingForPlayers zero players/unleased xóa memberships, quota, outstanding tickets và retry cache.
- `Idempotency-Key`: optional 1–128 printable ASCII, scoped theo UserID, cache tối đa 60s. Retry cùng auth session chia sẻ pending ACK và trả cùng room/ownerKey/generation/**cùng ticket chưa dùng**. Không gia hạn reservation; key khác hoặc quota đang giữ trả 409. Sau consume/cleanup hoặc từ auth session khác, retry không tái cấp admission (409 khi allocation không còn retryable). Cache được xóa cùng room lifecycle; không giữ endpoint cũ sau eviction.
- Allocation response giữ `Room`, `ownerKey`, `expiresInSeconds`, thêm `leaseExpiresInSeconds`, `allocationGeneration`, `admissionTicket`. Generation uint64 do registry tăng đơn điệu khi cấp lease, kể cả room ID bị remove/re-register trong cùng process. Restart làm mất toàn bộ tickets nên proof cũ không thể replay.
- Ticket: 32-byte CSPRNG/43-char Base64URL, bound `(UserID,AuthSessionID,RoomID,AllocationGeneration,ProtocolVersion=5)`, TTL tối đa 30s. Ticket store chỉ giữ SHA-256 và claims; để trả đúng ticket khi retry, lease giữ bản sao **AES-GCM encrypted** với key RAM riêng của process, không lưu plaintext ticket/cache vào DB/log. Maps giới hạn 2048 tickets/4096 retry entries. Quá tải trả 503.
- Joiner chỉ nhận ticket cho room Waiting có owner/members, không owner pending, đủ slot (tính cả pending tickets), và chưa giữ quota. Response 201 `{ticket,expiresInSeconds,allocationGeneration,room}`. Idle pool room không cho joiner chiếm initial leader.
- Consume: `POST /v1/internal/tickets/consume`, management Bearer riêng, JSON `{"ticket":"...","roomId":"...","allocationGeneration":1,"protocolVersion":5}`. Bắt buộc cấu hình `ROOM_DIRECTORY_AUTH_TOKEN`; endpoint mới fail-closed nếu secret trống (management routes cũ giữ semantics dev). Atomic check hash/TTL/room/state/generation/protocol/duplicate user, delete ticket, commit membership. 200 `{userId,username,displayName,authSessionId}`, `no-store`; không trả access/refresh token, password hash hay management secret. Replay 401, binding/duplicate/quota conflict 409.
- Identity là snapshot lúc issue, không kéo dài auth session; TTL ticket độc lập và tối đa 30s. M5.4-C chuyển ticket tới Dedicated và consume trước lobby admission; client auth UX/Bearer/ticket issuance flow đầy đủ thuộc M5.4-D. Client Online cũ chưa có Bearer vẫn nhận 401; không fallback Guest. Access/refresh token không đi qua Mirror hoặc Dedicated.
- Heartbeat trả thêm `allocationGeneration` kể cả khi `allocated=false`; Dedicated so sánh generation backend trước khi consume. Request consume hỗ trợ thêm `admissionAttemptId` (GUID 32 hex do Dedicated tạo, không lấy từ client). Response identity giữ nguyên; REST v5 / RoomOwnerClaim v2 / Reconnect v6 giữ số phiên bản. Cần triển khai Go mới trước Dedicated mới và rebuild client/server cùng revision do admission/roster Mirror có thêm fields.
- Heartbeat management nhận optional `releasedAdmissions`: tối đa 32 mục `{ticketHash,allocationGeneration,admissionAttemptId}`; Unity gửi từng batch tối đa 16. SHA-256 receipt giải phóng đúng membership/quota khi admission thất bại, client rời lobby hoặc grace hết hạn; không release khi đang reconnect grace/rematch. Retry idempotent; sai generation/attempt không được xóa admission khác. Pending proof bị hủy trước consume cũng bị vô hiệu hóa; replay thất bại không thể release membership của lần consume thành công trước đó. Không suy user departure từ giảm player count. Request vẫn strict/max8192, dùng management Bearer; không phát receipt/claims nhạy cảm trong public listing. Registry/tickets/quota volatile, chưa có multi-replica/restart reconciliation; room DELETE/TTL vẫn là fallback cleanup khi mất kết nối control plane.

Errors vẫn là Directory `{"code":"..."}`: 401 `unauthorized`/`invalid_ticket`; 409 `active_room_quota`, `owner_pending`, `room_full`, `allocation_expired`, `ticket_binding_mismatch`, `already_admitted`; 400 `invalid_idempotency_key`/`invalid_request`; 503 giữ các mã availability cũ. JSON strict/max8192 và no-store giữ nguyên.

Client cũ thiếu Bearer hoặc ticket không thể tham gia. Không dùng management token thay thế.

Xem [README gốc](../../README.md) và [Security ADR](../../docs/architecture/m5-4-security-auth-adr.md). Không thay kết quả test lịch sử bằng mô tả contract này.

## M5.4-E — HTTPS reverse proxy boundary

- Public/LAN client Directory URL phải HTTPS; HTTP chỉ loopback dev. Backend Go không tự terminate TLS.
- Non-loopback `ROOM_DIRECTORY_ADDR` yêu cầu `ROOM_DIRECTORY_TRUSTED_PROXIES` (comma-separated exact IP/CIDR, cấm `/0`) và `ROOM_DIRECTORY_AUTH_TOKEN`; lỗi cấu hình được từ chối trước khi mở DB/listener.
- Proxy phải overwrite `X-Forwarded-Proto: https` và `X-Forwarded-For: <single client IP>`. Chỉ peer thuộc allowlist được tin; duplicate/comma chains bị từ chối. Client IP đã xác minh cấp cho rate limiter; header từ peer khác không đổi identity.

## M6-UI-04-R02 — Online Room Visibility (Public / Private)

- `Room` và `Assignment` bổ sung metadata tương thích ngược `visibility` (`"public"` mặc định khi bỏ trống, hoặc `"private"`) và tùy chọn `roomName` (1–32 Unicode scalar in được sau khi trim; không đếm byte UTF-8 hoặc UTF-16 code unit). Không tăng `protocolVersion` (giữ `5`), `RoomOwnerClaim` (giữ `2`), hay `ReconnectProtocol.Version` (giữ `11`).
- `GET /v1/rooms` chỉ trả phòng `public` hợp lệ (`visible`); phòng `private` không bao giờ xuất hiện trong danh sách công khai hoặc cache danh sách phía client.
- `GET /v1/rooms/code/{roomCode}` phân giải chính xác theo mã 6 ký tự cho cả phòng `public` và `private` đang hoạt động, kèm giới hạn tốc độ 30 yêu cầu/IP/phút (`429 rate_limited` + `Retry-After`) để chống dò mã. Admission thực sự vẫn bắt buộc user Bearer tại `POST /v1/rooms/{roomId}/tickets` và management Bearer tại `POST /v1/internal/tickets/consume`. Với Private, body ticket phải có `roomCode` đúng (được normalize như resolve); thiếu/sai trả `403 room_code_required` trước khi tạo ticket/quota. Ticket Private và code resolve dùng chung bucket 30/IP/phút (`429` + `Retry-After`); Public vẫn nhận body chỉ có `protocolVersion`. Owner ticket và reconnect không đi qua joiner code gate.
- Khi phòng trống và được thu hồi (`clearRoomLocked` / `ResetDedicatedRoomIdentity`), `visibility` tự đặt lại `"public"` và khôi phục `roomName` mặc định của dedicated server.
- **Giới hạn bảo mật:** Private room là phòng unlisted truy cập qua mã 6 ký tự (CSPRNG 32^6 ≈ 1,07 tỷ mã) kết hợp xác thực tài khoản và rate limiting, không phải cơ chế mật khẩu riêng hay ACL danh sách mời; việc che mã `******` trên UI Lobby chỉ là che hiển thị cục bộ (presentation privacy).
- Host-local deployment: bind `127.0.0.1:18080`, allowlist `127.0.0.1/32,::1/128`; HTTPS frontend chuyển private HTTP upstream. Container deployment phải set bind và proxy allowlist rõ ràng, không publish port8080 ra public. Upstream off-host cần TLS/mTLS/tunnel.
- `/healthz` cho phép private HTTP readiness; auth và internal calls không đi qua insecure public HTTP. Internal bearer luôn bắt buộc kể cả local. `nosniff`, `no-store`, CSP và referrer policy áp dụng cả lỗi; HSTS trên HTTPS/trusted proxy.
- Không đặt password/token thật vào log, URL hoặc commit. Xem [SEC-ADR-02 và M6 contract](../../docs/architecture/m5-4-security-auth-adr.md). Encrypted KCP/server identity và VPS/WAN acceptance vẫn là release blockers M6.

### Private allocation compatibility (R03)

A Private allocation succeeds on the client only when the returned allocation explicitly confirms `visibility: "private"`. Missing or Public visibility is rejected, owner credentials are cleared, and Mirror transport never starts. An older service may reject unsupported fields outright; the client never silently downgrades a Private request to Public. Any unclaimed backend reservation follows the existing bounded 30-second cleanup.

Custom room names use 1-32 printable Unicode scalars after trimming on both C# and Go boundaries, including Vietnamese diacritics and supplementary characters. Combining marks count separately; controls and malformed text are rejected. Default server room listings retain their 64-scalar limit. These are REST validation/optional-field corrections; gameplay protocol v11, RoomOwnerClaim v2 and REST v5 remain unchanged.

## M6-UI-09

Migration SQLite 002 thêm `user_settings` theo khóa chính `user_id` tham chiếu `users.id`, các cột `settings_json`, `revision`, `schema_version`, `updated_at` và bảng `lan_proofs` cho proof tạm. Sao lưu nhất quán DB trước nâng cấp. Khi rollback, dừng ghi, triển khai bộ client/server tương thích và giữ bản sao dữ liệu mới. Không reset DB để hạ phiên bản.

- Login và refresh trả `settingsRevision`. GET và PUT `/me/settings` yêu cầu Bearer. Chủ sở hữu luôn do session xác định. GET trả `{schemaVersion, revision, settings}`, mặc định schema 1 revision 0. PUT gửi cùng cấu trúc đầy đủ (tối đa 8 KiB), CAS trên revision hiện tại, trả snapshot revision +1 hoặc 409 nếu có ghi cạnh tranh. Trường lạ, User ID và cấu hình máy bị từ chối.
- Schema 1 gồm `fov` (60–100), `sensitivity` (0.2–3), `master/sfx/ui` (0–1), boolean `sprintFx/nameplates/invertY/showFps/showPing` và `keys` theo thứ tự tiến, lùi, trái, phải, nhảy, đánh, nhặt, ném, chạy nhanh, tích lực. Phím phải hợp lệ và duy nhất, tránh Escape, Tab, F11, J và Right Shift.
- Unity lưu `Settings/device.json` (width theo preset 16:9, fullscreen, vsync) và `Settings/users/<hex UTF-8 User ID>.json` dưới persistentDataPath. Chỉ chuyển tùy chọn máy từ PlayerPrefs. Hồ sơ giữ snapshot xác nhận, giá trị hiện tại và bitmask pending theo từng trường/phím. Khớp revision và sạch thì không GET khi đăng nhập. Sau 500 ms hoặc khi đóng, lưu file nguyên tử trước PUT. Xung đột thì GET, phủ phần pending lên snapshot mới và thử lại có giới hạn. Tổ hợp phím xung đột giữ pending để sửa. Không dùng đồng hồ client để phân xử.
- LAN và Direct Connect tới listen host dùng POST `/v1/auth/lan-proof` với `challenge` và POST `/v1/auth/lan-consume` với `challenge, ticket`. Hai bên xác thực HTTP riêng. Proof chỉ dùng một lần trong 10 giây. Host nhận danh tính đã xác minh. Triển khai reverse proxy cho cả `/me/settings` và `/v1/*`.
