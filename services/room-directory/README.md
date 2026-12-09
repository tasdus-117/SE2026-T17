# Central Room Directory — M5-03

> Client release configuration (TV3): CLI `--directory-url` > env `SMALLARENA_DIRECTORY_URL` > optional `StreamingAssets/ClientDirectory.json` (`{"directoryUrl":""}`) > Online unavailable. Only the public URL belongs in this file; no server/admin credentials. Missing/malformed packaged config preserves LAN/offline. Dedicated configuration is unchanged. See [current TV3 setup and verification](../../docs/testing/tv3-online-hub.md).

Dịch vụ Go `net/http`, RAM + `sync.RWMutex`, không DB/dependency ngoài standard library. Directory HTTP không thay thế KCP gameplay.

## Chạy local

```powershell
cd services/room-directory
go test -race -v ./...
go run ./cmd/room-directory
```

Bind mặc định `:8080`, đổi bằng `ROOM_DIRECTORY_ADDR`. `ROOM_DIRECTORY_AUTH_TOKEN` bật Bearer authentication cho mọi API quản trị; dedicated server dùng cùng secret qua `SMALLARENA_DIRECTORY_TOKEN`. Không ghi secret thật vào log/history. Nếu token trống, API quản trị mở: chỉ dùng loopback/mạng tin cậy khi phát triển.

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
| GET /v1/rooms | Public | `{rooms:[...]}`, tối đa 64, sorted RoomCode |
| GET /v1/rooms/code/{roomCode} | Public | Lookup không phân biệt hoa/thường; 404 nếu mất/hết TTL |
| POST /v1/rooms/allocate | Public | Body `{"protocolVersion":5}`, reserve idle server atomically |

Registration: `roomId`, `roomCode`, `roomName`, `host`, `port`, `currentPlayers`, `maxPlayers`, `state`, `protocolVersion`, optional `ownerKeyVerifier`, `ownerPending`. Heartbeat: `currentPlayers`, `state`, `ownerPending`. States: `Starting`, `WaitingForPlayers`, `Countdown`, `InProgress`, `Ended`, `Draining`. Heartbeat 5s, TTL 15s inclusive, sweep 2s; lookup cũng prune. Heartbeat 404 yêu cầu re-register. Code collision trả 409; store tối đa 256 instances.

Allocation chỉ chọn Waiting/zero players/unleased/no owner pending. Sinh CSPRNG 256-bit URL-safe owner key (43 chars), giữ lease 60s + SHA-256 verifier. Heartbeat trả `allocated`, `ownerKeyVerifier`, `leaseExpiresAtUtc` (Unix ms). Server arm verifier **trước** ACK; allocate chờ tối đa 8s trước khi trả endpoint + owner key. Public list/code không trả key/verifier/token. Idle/unclaimed room ẩn khỏi browser để khách không chiếm initial leader trước creator.

503 `no_available_rooms` khi hết idle server; `allocation_not_ready` khi chưa ACK. Timeout/cancel không giải phóng lease sớm, tránh cấp kép; chờ lease 60s/room epoch reset. Restart dịch vụ mất RAM store; reporter đăng ký lại, lease đã arm vẫn được dedicated server bảo vệ. Không có persistence/orchestrator M6.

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
