# Runbook vận hành: M7.1-BOOTSTRAP — Chuyển đổi VPS ban đầu sang kiến trúc Production Release

> **Phạm vi:** Chuyển đổi VPS Azure Ubuntu 24.04 (`smallarena-vps`, `azureuser`, 2 vCPU / 887 MiB RAM / 2 GiB swap) từ cài đặt legacy `/opt/smallarena/{server,directory}` sang kiến trúc release có phiên bản (`/opt/smallarena/releases/<SHA>`, symlink `current`, verifier root-owned) bằng release đã xác minh từ run `51657630547` (artifact `17798256526`, commit `14d605a3956df66770d4e97d29588cb237010458`, originating CI `51654189489`).
> **Quy ước:** Mọi lệnh có thể thay đổi trạng thái trên VPS đều được gắn nhãn **`[MUTATES VPS]`**. Tuyệt đối giữ `PROD_DEPLOY_ENABLED=false` cho tới khi PO xác nhận xong bước nghiệm thu hậu bootstrap.

---

## 1. Điều kiện tiên quyết & đầu vào cần chuẩn bị trước

| Hạng mục | Giá trị / Placeholder | Ghi chú |
|---|---|---|
| VPS Host | `<VPS_HOST>` | Chưa xác minh domain/IP công khai từ repo |
| Public HTTPS Health | `https://<PUBLIC_DOMAIN>/healthz` | Caddy reverse proxy → `127.0.0.1:18080` |
| Expected Advertised Host | `<EXPECTED_ADVERTISED_HOST>` | Host/IP mà client Windows & probe dùng kết nối UDP `7777` |
| Release Commit | `14d605a3956df66770d4e97d29588cb237010458` | Run `51657630547`, Artifact `17798256526` |
| Pinned Bundle SHA-256 | `<PINNED_BUNDLE_SHA256>` | Tính trên máy trạm operator sau khi xác minh provenance (Mục 3) |
| Release Signing Key | **RSA-3072** (OpenSSL SHA-256) | Tương thích `openssl dgst -sha256 -sign/-verify` trong `production-deploy.yml` & `deploy.py` |
| Deploy SSH Key | **Ed25519** riêng cho `smallarena-deploy` | Tách biệt hoàn toàn với `azureuser` |
| Probe Credentials | `<PROBE_USERNAME>` / `<PROBE_PASSWORD>` | Tài khoản riêng cho probe, chỉ lưu trong `/etc/smallarena-probe/probe.json` (`0640`) |

### Ranh giới tin cậy (Trust Boundary)
- **VPS không cần token GitHub hay quyền truy cập GitHub API.**
- Operator tải và xác minh provenance + checksum trên máy trạm quản trị đáng tin cậy bằng `provenance.py` và `release.py verify-artifact`, ghi lại `<PINNED_BUNDLE_SHA256>`, sau đó chuyển artifact qua kênh SSH/SCP quản trị (`azureuser`).
- Trên VPS, `bootstrap.py prepare` sao chép không theo symlink (`O_NOFOLLOW`) vào vùng staging thuộc `root` (`/var/lib/smallarena-bootstrap`, `0700`) **ngoài `/opt/smallarena`**, rồi mới xác minh lại toàn bộ artifact và đối chiếu `<PINNED_BUNDLE_SHA256>`.

### Chuẩn bị tài nguyên trên VPS (RAM 887 MiB)
Trước khi chạy bảo trì, **đóng toàn bộ phiên VS Code Remote / Copilot** trên VPS để giải phóng RAM/swap (tránh OOM khi khởi động lại Unity Dedicated Server).

---

## 2. Tạo cặp khóa ký (RSA-3072) & khóa SSH deploy (Ed25519) trên máy trạm quản trị

> Không lưu private key trong repo hay trên VPS.

```bash
# 1) Khóa ký release authorization — BẮT BUỘC RSA-3072 tương thích openssl dgst -sha256
umask 077
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out release-signing.key
openssl pkey -in release-signing.key -pubout -out release-signing.pub

# 2) Khóa SSH riêng cho user smallarena-deploy (Ed25519)
ssh-keygen -t ed25519 -C "smallarena-deploy-github-actions" -f smallarena-deploy-ed25519 -N ""

# 3) Thu thập và xác minh độc lập SSH host key của VPS
ssh-keyscan -t ed25519 <VPS_HOST> > vps-known-hosts.txt
# Đối chiếu fingerprint với console Azure trước khi nạp vào GitHub Secret!
ssh-keygen -lf vps-known-hosts.txt
```

---

## 3. Tải, xác minh provenance trên máy trạm operator & chuyển artifact lên VPS

Chạy trên máy trạm operator đã đăng nhập `gh` (có quyền đọc Actions của `tasdus-117/SE2026-T17`):

```bash
export GITHUB_REPOSITORY="tasdus-117/SE2026-T17"
RELEASE_RUN="51657630547"

# 1) Xác minh workflow Production Release + nhánh main + commit
COMMIT=$(python3 tools/production/provenance.py "$RELEASE_RUN" production-release.yml workflow_dispatch)
test "$COMMIT" = "14d605a3956df66770d4e97d29588cb237010458"

# 2) Tải artifact và xác minh toàn bộ file + ELF + manifest
gh run download "$RELEASE_RUN" --name "production-release-$COMMIT" --dir ./release-artifact
python3 tools/production/release.py verify-artifact --dir ./release-artifact --commit "$COMMIT"

# 3) Xác minh originating Unity CI run
CI_RUN=$(python3 -c 'import json; print(json.load(open("release-artifact/manifest.json"))["ci_run"])')
python3 tools/production/provenance.py "$CI_RUN" unity-ci.yml push "$COMMIT" ci-proof

# 4) Ghi nhận SHA-256 tin cậy của deployment.tar.gz (dùng cho --bundle-sha256)
PINNED_BUNDLE_SHA256=$(sha256sum ./release-artifact/deployment.tar.gz | cut -d ' ' -f1)
echo "PINNED_BUNDLE_SHA256=$PINNED_BUNDLE_SHA256"
```

Chuyển artifact, script bootstrap và public key ký lên VPS (`azureuser`):

```bash
# [MUTATES VPS] Chép file lên thư mục tạm trong home của azureuser (chưa chạm /opt/smallarena)
ssh azureuser@<VPS_HOST> 'mkdir -p ~/m7-bootstrap/tools ~/m7-bootstrap/artifact'
scp tools/production/release.py tools/production/deploy.py tools/production/bootstrap.py \
    azureuser@<VPS_HOST>:~/m7-bootstrap/tools/
scp ./release-artifact/* azureuser@<VPS_HOST>:~/m7-bootstrap/artifact/
scp release-signing.pub azureuser@<VPS_HOST>:~/m7-bootstrap/release-signing.pub
```

---

## 4. Pha 1 — Preflight chỉ đọc (không thay đổi VPS)

```bash
# Chỉ đọc: kiểm tra OS/arch, RAM/swap, disk, dịch vụ, DB integrity & migrations, health, trạng thái bootstrap
sudo python3 -B ~/m7-bootstrap/tools/bootstrap.py preflight \
  --database /var/lib/smallarena/auth.db \
  --https-health https://<PUBLIC_DOMAIN>/healthz
```

- Dừng ngay nếu `blockers` không rỗng (`exit code != 0`).
- Ghi nhận `db_migrations` và kiểm tra khớp với `manifest.json` của release `14d605a...`.
- Nếu `bootstrap_phase` là `ACTIVATING` hoặc `RECOVERING`, chuyển thẳng tới **Mục 9 (Phục hồi giao dịch bị gián đoạn)**.

---

## 5. Pha 2 — Chuẩn bị không gián đoạn (`prepare`)

`prepare` **không ghi vào `/opt/smallarena`** (vẫn thuộc `smallarena:smallarena`), không dừng dịch vụ và lưu bản release đã xác minh tại `/var/lib/smallarena-bootstrap/releases/<SHA>` (`root:root 0700`).

```bash
# 1) Dry-run (không ghi hệ thống, không in tham số bí mật)
sudo python3 -B ~/m7-bootstrap/tools/bootstrap.py prepare \
  --artifact ~/m7-bootstrap/artifact \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --bundle-sha256 <PINNED_BUNDLE_SHA256> \
  --database /var/lib/smallarena/auth.db \
  --https-health https://<PUBLIC_DOMAIN>/healthz \
  --signing-pub ~/m7-bootstrap/release-signing.pub \
  --dry-run

# 2) [MUTATES VPS] Chạy prepare thật: backup SQLite Online Backup, copy .config an toàn (O_NOFOLLOW),
#    cài /usr/local/lib/smallarena/{release.py,deploy.py,bootstrap.py,admission-probe},
#    tạo wrapper /usr/local/sbin/smallarena-deploy, /etc/smallarena/deploy.json và state PREPARED.
sudo python3 -B ~/m7-bootstrap/tools/bootstrap.py prepare \
  --artifact ~/m7-bootstrap/artifact \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --bundle-sha256 <PINNED_BUNDLE_SHA256> \
  --database /var/lib/smallarena/auth.db \
  --https-health https://<PUBLIC_DOMAIN>/healthz \
  --signing-pub ~/m7-bootstrap/release-signing.pub
```

### 5.1 Khắc phục khi `prepare` trước đó dừng giữa chừng với lỗi `/home/smallarena-deploy` (HF01)

- **Nguyên nhân:** Ở phiên bản trước HF01, `useradd --create-home` trên Ubuntu 24.04 tạo `/home/smallarena-deploy` thuộc `smallarena-deploy:smallarena-deploy` (`0750`) kèm file skeleton `.bashrc`, `.profile`, `.bash_logout`, khiến kiểm tra `root:root 0755` ngay sau đó từ chối và dừng `prepare` trước khi ghi `state.json`.
- **Không cần rebuild Production Release** (dùng nguyên artifact run `51657630547`, commit `14d605a3956df66770d4e97d29588cb237010458`, `--bundle-sha256 c79bf1d02149203420198566360bf3a317869e2a5641a636223d180c31607e7c`).
- **Tuyệt đối KHÔNG xóa:** `/var/lib/smallarena/auth.db`, bản backup cũ `/var/backups/smallarena-bootstrap-*`, tài khoản `smallarena-deploy`/`smallarena-probe`, hay thư mục artifact đã xác minh.
- **Trình tự phục hồi & chạy lại `prepare`:**

```bash
# 1) [MUTATES VPS] Chép bản script đã sửa HF01 từ máy trạm lên VPS
scp tools/production/release.py tools/production/deploy.py tools/production/bootstrap.py \
    azureuser@<VPS_HOST>:~/m7-bootstrap/tools/

# 2) Dry-run xác nhận trạng thái partial có thể nhận lại an toàn (không sửa VPS)
sudo python3 -B ~/m7-bootstrap/tools/bootstrap.py prepare \
  --artifact ~/m7-bootstrap/artifact \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --bundle-sha256 c79bf1d02149203420198566360bf3a317869e2a5641a636223d180c31607e7c \
  --database /var/lib/smallarena/auth.db \
  --https-health https://<PUBLIC_DOMAIN>/healthz \
  --signing-pub ~/m7-bootstrap/release-signing.pub \
  --dry-run

# 3) [MUTATES VPS] Chạy lại prepare: tự kiểm tra /home/smallarena-deploy (chỉ cho phép skeleton sạch),
#    chuyển nguyên tử sang root:root 0755 qua O_NOFOLLOW fd, tạo /home/smallarena-deploy/deploy (0700),
#    giữ nguyên backup cũ & dịch vụ đang chạy, và ghi state.json = PREPARED.
sudo python3 -B ~/m7-bootstrap/tools/bootstrap.py prepare \
  --artifact ~/m7-bootstrap/artifact \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --bundle-sha256 c79bf1d02149203420198566360bf3a317869e2a5641a636223d180c31607e7c \
  --database /var/lib/smallarena/auth.db \
  --https-health https://<PUBLIC_DOMAIN>/healthz \
  --signing-pub ~/m7-bootstrap/release-signing.pub

# 4) Nghiệm thu sau prepare (chỉ đọc)
stat -c '%U:%G %a %n' \
  /home/smallarena-deploy /home/smallarena-deploy/deploy \
  /usr/local/lib/smallarena /etc/smallarena-probe /var/lib/smallarena-bootstrap /var/lib/smallarena-bootstrap/state.json
sudo python3 -c 'import json; s=json.load(open("/var/lib/smallarena-bootstrap/state.json")); print(s["phase"], s["commit"])'
```

- **Giá trị kỳ vọng sau `prepare`:** `/home/smallarena-deploy` `root:root 755`, `/home/smallarena-deploy/deploy` `smallarena-deploy:smallarena-deploy 700`, `/usr/local/lib/smallarena` `root:root 755`, `/etc/smallarena-probe` `root:smallarena-probe 750`, `/var/lib/smallarena-bootstrap` `root:root 700`, `state.json` `root:root 600` (`phase = PREPARED`).
- **Điều kiện phải DỪNG ngay:** `prepare` báo có file lạ/symlink trong `/home/smallarena-deploy`, sai `home` của `smallarena-deploy`, `state.json` đang ở `ACTIVATING`/`RECOVERING`, hoặc `db_migrations` không khớp `[1, 2, 3]`.

---

## 6. Cấu hình SSH/sudo tối thiểu cho `smallarena-deploy` & tạo tài khoản probe an toàn

### 6.1 SSH & sudoers đặc quyền tối thiểu cho `smallarena-deploy`

```bash
# [MUTATES VPS] Cấp khóa công khai SSH Ed25519 (tắt port/agent/X11 forwarding)
sudo install -d -m 700 -o smallarena-deploy -g smallarena-deploy /home/smallarena-deploy/.ssh
printf 'no-port-forwarding,no-X11-forwarding,no-agent-forwarding,no-pty %s\n' \
  "$(cat smallarena-deploy-ed25519.pub)" | \
  sudo tee /home/smallarena-deploy/.ssh/authorized_keys >/dev/null
sudo chown smallarena-deploy:smallarena-deploy /home/smallarena-deploy/.ssh/authorized_keys
sudo chmod 600 /home/smallarena-deploy/.ssh/authorized_keys

# [MUTATES VPS] Chỉ cho phép chạy đúng wrapper root-owned, kiểm tra bằng visudo -cf
printf 'Defaults:smallarena-deploy !requiretty\nsmallarena-deploy ALL=(root) NOPASSWD: /usr/local/sbin/smallarena-deploy\n' | \
  sudo tee /etc/sudoers.d/smallarena-deploy >/dev/null
sudo chmod 440 /etc/sudoers.d/smallarena-deploy
sudo visudo -cf /etc/sudoers.d/smallarena-deploy
```

### 6.2 Tạo tài khoản probe & `/etc/smallarena-probe/probe.json` (không lộ mật khẩu qua history/argv/log)

Schema đã xác minh từ `services/room-directory/internal/auth/handler.go` (`POST /v1/auth/register`: `username`, `displayName`, `password`) và `tools/production/probe/Program.cs` (`probe.json`: `url`, `username`, `password`, `gameHost`, `gamePort`):

```bash
# [MUTATES VPS] Nhập mật khẩu ẩn (không lưu lịch sử shell, không truyền qua argv, không in response body)
sudo bash -c '
  set -euo pipefail
  umask 077
  read -r -p "Probe username (vd: sa_probe): " PROBE_USER
  read -r -s -p "Probe password (>= 16 ky tu, manh): " PROBE_PASS; echo
  export PROBE_USER PROBE_PASS
  export PROBE_URL="https://<PUBLIC_DOMAIN>"
  export GAME_HOST="<EXPECTED_ADVERTISED_HOST>"

  # Đăng ký tài khoản probe qua public HTTPS endpoint (HTTP :18080 trả 403 https_required trên VPS production)
  python3 - << "PY"
import json, os, urllib.request
req = urllib.request.Request(
    os.environ["PROBE_URL"].rstrip("/") + "/v1/auth/register",
    data=json.dumps({
        "username": os.environ["PROBE_USER"],
        "displayName": "Readiness Probe",
        "password": os.environ["PROBE_PASS"],
    }).encode("utf-8"),
    headers={"Content-Type": "application/json"},
    method="POST",
)
with urllib.request.urlopen(req, timeout=10) as resp:
    assert resp.status in (200, 201), f"Unexpected HTTP {resp.status}"
print("Registered probe account via HTTPS (HTTP", resp.status, ")")
PY

  # Ghi /etc/smallarena-probe/probe.json quyền 0640 root:smallarena-probe
  python3 - << "PY"
import json, os, pwd
cfg = {
    "url": os.environ["PROBE_URL"],
    "username": os.environ["PROBE_USER"],
    "password": os.environ["PROBE_PASS"],
    "gameHost": os.environ["GAME_HOST"],
    "gamePort": 7777,
}
path = "/etc/smallarena-probe/probe.json"
with open(path, "w", encoding="utf-8") as f:
    json.dump(cfg, f, indent=2)
    f.flush()
    os.fsync(f.fileno())
acct = pwd.getpwnam("smallarena-probe")
os.chown(path, 0, acct.pw_gid)
os.chmod(path, 0o640)
PY
  unset PROBE_USER PROBE_PASS
'
```

---

## 7. Pha 3 — Kích hoạt trong cửa sổ bảo trì đã được duyệt (`activate`)

Chỉ thực hiện sau khi PO duyệt cửa sổ downtime ngắn và đã đóng VS Code Remote/Copilot.

```bash
# 1) Dry-run kiểm tra toàn bộ điều kiện trước cắt chuyển (không dừng dịch vụ, không in secret)
sudo python3 -B /usr/local/lib/smallarena/bootstrap.py activate \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --maintenance-approved \
  --dry-run

# 2) [MUTATES VPS] Chuyển đổi thực sự (PREPARED -> ACTIVATING -> ACTIVE)
#    Tự động khóa deployment.lock, kiểm tra toàn bộ file release, dừng dịch vụ,
#    backup SQLite lần 2, tạo symlink current (KHÔNG tạo previous giả),
#    ghi drop-in 10-smallarena-release.conf, chạy systemd-analyze verify,
#    khởi động lại và chạy deploy.health() + admission-probe.
sudo python3 -B /usr/local/lib/smallarena/bootstrap.py activate \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --maintenance-approved
```

---

## 8. Kiểm tra nghiệm thu hậu bootstrap

```bash
# 1) Trạng thái dịch vụ, symlink và quyền
ls -ld /opt/smallarena /opt/smallarena/current /opt/smallarena/releases/14d605a3956df66770d4e97d29588cb237010458
sudo systemctl is-active smallarena-directory smallarena-dedicated caddy

# 2) Health cục bộ & công khai
curl -fsS http://127.0.0.1:18080/healthz
curl -fsS https://<PUBLIC_DOMAIN>/healthz

# 3) Xác nhận state đã là ACTIVE và kiểm tra integrity DB
sudo python3 -c 'import json; s=json.load(open("/var/lib/smallarena-bootstrap/state.json")); print(s["phase"], s["commit"])'
sudo python3 -c 'import sqlite3; c=sqlite3.connect("file:/var/lib/smallarena/auth.db?mode=ro", uri=True); print(c.execute("PRAGMA integrity_check").fetchone(), c.execute("SELECT COUNT(*) FROM users").fetchone())'

# 4) Dọn thư mục tạm trong home của azureuser sau khi xác nhận ổn định
# [MUTATES VPS]
rm -rf ~/m7-bootstrap
```

Tiếp theo, chạy **Windows Client** từ artifact `17798256526` kết nối thật vào `https://<PUBLIC_DOMAIN>` và tạo/vào phòng KCP UDP `7777` để xác nhận tài khoản & settings cũ vẫn nguyên vẹn.

### 8.1 Cấu hình Production Client & Nghiệm thu Extract-and-Play (HF04)

- **Nguồn cấu hình phát hành:** `SmallArena_Data/StreamingAssets/ClientDirectory.json` (chỉ chứa `{"directoryUrl": "https://smallarena17.eastasia.cloudapp.azure.com"}`, giới hạn `<= 4096 B`, tuyệt đối không chứa token, credential hay khóa ký). Tệp này được chèn xác định lúc đóng gói release bởi `tools/production/release.py pack --client-directory-url "https://smallarena17.eastasia.cloudapp.azure.com"` mà **không làm biến đổi** artifact CI gốc (`Artifacts/WindowsStandalone/SmallArena-Windows-x64.zip`).
- **Quy tắc chuẩn hóa & xác thực endpoint production (`validate_production_directory_url`):**
  - Bắt buộc `https://`, tên miền FQDN hoặc IP công khai hợp lệ, không có userinfo (`@`), path ngoài `/` tùy chọn, query, fragment, ký tự điều khiển, khoảng trắng hoặc `\`.
  - Kiểm tra cổng tường minh (`1..65535`, cấm cổng rỗng/`:0`/có số 0 đầu/ngoài dải/không phải số), cấm mọi bí danh `localhost` (kể cả `localhost.`, `*.localhost`), IPv4/IPv6 loopback & unspecified (kể cả IPv4-mapped IPv6 `::ffff:127.0.0.1`, `::ffff:0.0.0.0`) và dạng số rút gọn (`127.1`, `2130706433`).
  - Chuẩn hóa xác định: hạ chữ thường scheme/host, bỏ `/` cuối và lược bỏ cổng mặc định `:443` (giữ nguyên cổng non-default như `:8443`), đảm bảo tương thích 100% với `DirectoryTransportPolicy.Validate` của C# client.
- **Thứ tự ưu tiên cấu hình (xác định):**
  1. Tham số dòng lệnh `--directory-url <URL>` (cao nhất).
  2. Biến môi trường `SMALLARENA_DIRECTORY_URL` (chuỗi rỗng `""` chủ động tắt fallback đóng gói).
  3. Tệp cấu hình phát hành `SmallArena_Data/StreamingAssets/ClientDirectory.json`.
  4. Chưa cấu hình (`""` → `AuthMenu` báo `"Service not configured"`).
  - Nếu `--directory-url` hoặc `SMALLARENA_DIRECTORY_URL` không hợp lệ (ví dụ `http://` không phải loopback, sai cổng hoặc sai cú pháp), client **từ chối fail-closed** và không âm thầm fallback về production. HTTP loopback (`http://127.0.0.1:...`) vẫn được giữ nguyên cho dev/test. Dedicated Server (`--dedicated-server` / `UNITY_SERVER`) bỏ qua hoàn toàn `ClientDirectory.json`.
- **An toàn archive Windows ZIP & xác minh cấu hình nghiêm ngặt:**
  - Bộ kiểm tra dùng chung cho cả `pack` và `verify-artifact` từ chối đường dẫn tuyệt đối, ổ đĩa (`C:`), UNC (`//`), `..`/`.`/segment rỗng, `\`, NTFS ADS (`:`), tên thiết bị Windows (`CON`, `NUL`, `COM1`..`LPT9`), dấu chấm/khoảng trắng cuối tên, trùng lặp không phân biệt hoa/thường, va chạm file/thư mục (kể cả thư mục cha ngầm), symlink/special file và `ClientDirectory.json` (hoặc alias khác chữ hoa/thường) đã đóng sẵn trong CI zip.
  - Sao chép streaming có chặn kích thước thực tế (`<= 2 GiB`/entry, `<= 4 GiB` tổng), ghi tạm `.tmp` rồi `os.replace` nguyên tử để lỗi giữa chừng không tạo gói hỏng.
  - `verify-artifact` bắt buộc kiểm tra đúng 1 entry chuẩn `SmallArena_Data/StreamingAssets/ClientDirectory.json` (`<= 4096 B` cả metadata lẫn đọc `4096+1` byte), UTF-8 hợp lệ, JSON không trùng khóa, chỉ chứa duy nhất `directoryUrl` kiểu chuỗi khớp chuẩn `manifest["client_directory_url"]`, và khớp `SHA256SUMS.txt` / `windows_sha256`. Các release mới không thể bỏ qua kiểm tra này nếu thiếu `client_directory_url` (cờ `--allow-legacy-no-client-config` chỉ dành riêng cho kiểm tra thủ công release tiền-HF04 `14d605a3`).
- **Tương thích với tooling tin cậy HF03 đang cài trên VPS (`cdca3a5`):**
  - Đã kiểm chứng trên WSL với `release.py` & `deploy.py` nguyên bản từ `cdca3a5`: `release.verify` và `deploy.deploy` chấp nhận trường bổ sung `client_directory_url` trong `manifest.json`, tương thích nâng cấp từ `14d605a3` (protocol v13, Directory v5, owner claim v2, SQLite migrations `[1, 2, 3]`) và rollback tự động giữ nguyên `auth.db`. **Không bắt buộc nâng cấp `/usr/local/lib/smallarena/{release,deploy}.py` trước đợt Production Deploy đầu tiên của HF04**; operator chỉ cần đảm bảo chạy `Production release` từ commit `main` đã merge HF04 rồi triển khai qua workflow `Production deploy`.
- **Cách người chơi khởi chạy bản production chính thức:** Giải nén `SmallArena-Windows-x64.zip` từ artifact `Production release` và mở trực tiếp `SmallArena.exe` (không cần truyền tham số dòng lệnh).
- **Cách lập trình viên/QA ghi đè endpoint cho local/staging:**
  - Qua CLI: `.\SmallArena.exe --directory-url http://127.0.0.1:18080`
  - Qua biến môi trường: `$env:SMALLARENA_DIRECTORY_URL = 'http://127.0.0.1:18080'; .\SmallArena.exe` (hoặc `$env:SMALLARENA_DIRECTORY_URL = ''` để kiểm thử trạng thái chưa cấu hình).
- **Nghiệm thu client hậu triển khai cho PO:**
  1. Tải `production-release-<SHA>` từ workflow `Production release` mới (sau khi merge HF04) và chạy `python tools/production/release.py verify-artifact --dir <dir> --commit <SHA>`.
  2. Giải nén `SmallArena-Windows-x64.zip` sang thư mục sạch và kiểm tra tồn tại `SmallArena_Data/StreamingAssets/ClientDirectory.json` với đúng `https://smallarena17.eastasia.cloudapp.azure.com`.
  3. Mở trực tiếp `SmallArena.exe` **không có tham số**, xác nhận `AuthMenu` hiển thị `Online ready` (không hiện `"Service not configured"`), đăng nhập tài khoản hiện có, xác nhận settings đồng bộ và tạo/vào phòng Online KCP bình thường.

---

## 9. Pha 4 — Phục hồi khi giao dịch bootstrap bị gián đoạn (`recover`)

> **Lưu ý:** Python `except` chỉ xử lý lỗi trong tiến trình; nếu mất điện, `SIGKILL`, đứt SSH hoặc reboot VPS giữa lúc `ACTIVATING`, trạng thái bền vững tại `/var/lib/smallarena-bootstrap/state.json` vẫn giữ `phase = "ACTIVATING"` (hoặc `"RECOVERING"`).

```bash
# [MUTATES VPS] Idempotent: chạy lại an toàn kể cả khi bị ngắt giữa chừng.
# Gỡ drop-in 10-smallarena-release.conf, xóa current/candidate dang dở,
# khôi phục owner/mode gốc của /opt/smallarena, khởi động lại bản legacy,
# rồi kiểm chứng lại executable MainPID, AUTH_DB_PATH, DB migrations và HTTP/HTTPS health.
sudo python3 -B /usr/local/lib/smallarena/bootstrap.py recover --maintenance-approved
```

### 9.1 Nâng cấp tooling & thử kích hoạt lại sau khi đã rollback thành công về `LEGACY` (HF02)

Khi bản sửa chỉ nằm ở production tooling (`deploy.py`, `bootstrap.py`), **KHÔNG cần rebuild Production Release** (`51657630547` / `14d605a3956df66770d4e97d29588cb237010458`), **KHÔNG sửa tay `state.json`**, **KHÔNG xóa release đã stage hay backup cũ**, **KHÔNG tạo lại khóa ký/tài khoản probe**, và **KHÔNG khôi phục DB cũ**.

#### Bước A — Trên máy trạm Windows (PowerShell): xác minh commit đã merge, tính SHA-256 & truyền qua SSH đã ghim `known_hosts`

```powershell
# 1) Cập nhật origin/main sau khi PR HF02 đã merge và kiểm tra đúng revision
git fetch origin --prune
git checkout origin/main -- tools/production/release.py tools/production/deploy.py tools/production/bootstrap.py
git rev-parse origin/main

# 2) Tính SHA-256 cục bộ cho 3 script trước khi chuyển lên VPS
Get-FileHash tools/production/release.py,tools/production/deploy.py,tools/production/bootstrap.py -Algorithm SHA256 | Format-Table -AutoSize

# 3) [MUTATES VPS] Chép 3 script lên VPS bằng SSH host-key verification nghiêm ngặt (dùng file vps-known-hosts.txt đã ghim)
scp -o StrictHostKeyChecking=yes -o UserKnownHostsFile=.\vps-known-hosts.txt `
  tools/production/release.py tools/production/deploy.py tools/production/bootstrap.py `
  azureuser@<VPS_HOST>:~/m7-bootstrap/tools/
```

#### Bước B — Trên Ubuntu VPS (`azureuser`): đối chiếu SHA-256, kiểm trạng thái `LEGACY`, `prepare` & `activate`

```bash
# 1) Đối chiếu SHA-256 trên VPS khớp 100% với kết quả ở Bước A trước khi chạy sudo
sha256sum ~/m7-bootstrap/tools/release.py ~/m7-bootstrap/tools/deploy.py ~/m7-bootstrap/tools/bootstrap.py

# 2) Kiểm tra trạng thái hiện tại là LEGACY, khóa ký & probe.json nguyên vẹn (KHÔNG in nội dung probe.json) và dịch vụ legacy đang khỏe
sudo python3 -c 'import json; s=json.load(open("/var/lib/smallarena-bootstrap/state.json")); print(s["phase"], s["commit"])'
stat -c '%U:%G %a %n' /etc/smallarena/release-signing.pub /etc/smallarena-probe/probe.json
sudo systemctl is-active smallarena-directory smallarena-dedicated caddy
curl -fsS http://127.0.0.1:18080/healthz && echo
curl -fsS https://<PUBLIC_DOMAIN>/healthz && echo

# 3) Dry-run rồi [MUTATES VPS] chạy prepare từ LEGACY (cập nhật /usr/local/lib/smallarena/*,
#    tái xác minh staged release, bảo toàn legacy metadata & backup cũ, chuyển LEGACY -> PREPARED)
sudo python3 -B ~/m7-bootstrap/tools/bootstrap.py prepare \
  --artifact ~/m7-bootstrap/artifact \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --bundle-sha256 c79bf1d02149203420198566360bf3a317869e2a5641a636223d180c31607e7c \
  --database /var/lib/smallarena/auth.db \
  --https-health https://<PUBLIC_DOMAIN>/healthz \
  --dry-run

sudo python3 -B ~/m7-bootstrap/tools/bootstrap.py prepare \
  --artifact ~/m7-bootstrap/artifact \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --bundle-sha256 c79bf1d02149203420198566360bf3a317869e2a5641a636223d180c31607e7c \
  --database /var/lib/smallarena/auth.db \
  --https-health https://<PUBLIC_DOMAIN>/healthz

# 4) Đóng VS Code Remote/Copilot để giải phóng RAM, chạy Activation Dry-run rồi [MUTATES VPS] kích hoạt
sudo python3 -B /usr/local/lib/smallarena/bootstrap.py activate \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --maintenance-approved \
  --dry-run

sudo python3 -B /usr/local/lib/smallarena/bootstrap.py activate \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --maintenance-approved
```

- **Chẩn đoán kỳ vọng khi kích hoạt:**
  - `Readiness: stage=http_health status=ok attempts=... elapsed=...s remaining=...s`
  - `Readiness: stage=dedicated_udp_listener status=ok port=7777 remaining=...s` (chờ Unity mở cổng UDP 7777 mà không tiêu tốn lượt đăng nhập)
  - `Readiness: stage=gameplay_admission status=ok attempt=1 remaining=...s` (nếu phòng chưa kịp đăng ký sẽ thử lại tối đa 4 lần theo nhịp `5s → 15s → 25s`, không vượt giới hạn 5 lần đăng nhập/phút/IP).
- **Kiểm tra chẩn đoán HTTP readiness chỉ đọc (không sửa VPS, không lộ secret):**
  ```bash
  sudo python3 -B -c 'import sys, time; sys.path.insert(0, "/usr/local/lib/smallarena"); import deploy; print(deploy._fetch_health_json("http://127.0.0.1:18080/healthz", time.monotonic() + 5))'
  sudo python3 -B -c 'import sys, time; sys.path.insert(0, "/usr/local/lib/smallarena"); import deploy; print(deploy._fetch_health_json("https://<PUBLIC_DOMAIN>/healthz", time.monotonic() + 5))'
  ```
- **Giải nghĩa mã lỗi chẩn đoán đã lọc sạch (`code=...`):**
  - `connection_refused` (`errno=111`): dịch vụ chưa nghe cổng hoặc đã dừng.
  - `connection_reset` / `truncated`: kết nối bị ngắt giữa chừng hoặc thân phản hồi bị cắt ngắn.
  - `dns_error`: không phân giải được tên miền công khai.
  - `tls_error`: lỗi chứng chỉ/handshake HTTPS (kiểm tra Caddy).
  - `redirect` (`status=3xx`) / `http_status` (`status!=200`): phản hồi chuyển hướng hoặc mã HTTP không hợp lệ.
  - `oversized` (`>16 KiB`) / `empty_body` / `invalid_json` / `protocol_error`: body health không khớp `{"status":"ok"}`, hoặc header framing vi phạm (từ chối fail-closed mọi trùng lặp `Content-Length`, đồng thời `Transfer-Encoding` + `Content-Length`, hoặc `Transfer-Encoding` khác `chunked`).
  - `deadline_exceeded`: vượt quá ngân sách thời gian của yêu cầu (worker `http.client` chạy cô lập `-I -S -B` với `cwd=/`, trình thông dịch thuộc `root`; deadline nghiệm thu là fail-closed, còn thời điểm OS gửi `SIGKILL`/reap tiến trình con tuân theo lập lịch nhân Linux).
- **Khi có lỗi:** `activate` tự động rollback về `LEGACY`, giữ nguyên `auth.db` và in `stage=` + `code=` đã lọc sạch secret; xem thêm `sudo journalctl -u smallarena-dedicated -n 50 --no-pager` để chẩn đoán.

---

## 10. Pha 5 — Rollback khẩn cấp về bản legacy (`rollback-legacy`)

Chỉ áp dụng cho release khởi tạo ban đầu (`previous` chưa tồn tại và `current` vẫn trỏ tới `14d605a...`). Sau khi đã chạy **Production Deploy** thông thường (xuất hiện `previous`), lệnh này bị khóa cứng để tránh xung đột với cơ chế rollback của `deploy.py`.

```bash
# [MUTATES VPS] Rollback khẩn cấp về legacy có xác minh đầy đủ executable, DB & health
sudo python3 -B /usr/local/lib/smallarena/bootstrap.py rollback-legacy --maintenance-approved
```

> **Bảo vệ DB:** `recover` và `rollback-legacy` **không bao giờ tự ghi đè `auth.db` sống bằng bản backup cũ**. Nếu `schema_migrations` đã thay đổi không tương thích, lệnh sẽ dừng fail-closed, giữ nguyên trạng thái `RECOVERING` + bản backup tại `/var/backups/smallarena-bootstrap-*` để operator lập kế hoạch phục hồi có duyệt tránh mất dữ liệu người chơi mới.

---

## 11. Cấu hình GitHub Environment `production` cho các lần Production Deploy kế tiếp

Khớp chính xác với `.github/workflows/production-deploy.yml`:

- **Environment:** `production` (bật Required Reviewers = PO).
- **Secrets (chính xác 3 tên):**
  - `PROD_RELEASE_SIGNING_KEY` — nội dung private key **RSA-3072** (`release-signing.key`).
  - `PROD_SSH_PRIVATE_KEY` — nội dung private key SSH **Ed25519** (`smallarena-deploy-ed25519`).
  - `PROD_SSH_KNOWN_HOSTS` — dòng host key đã đối chiếu (`vps-known-hosts.txt`).
- **Variables (chính xác 2 tên):**
  - `PROD_SSH_HOST` — `<VPS_HOST>` (chỉ chứa hostname/IP khớp `^[a-zA-Z0-9][a-zA-Z0-9.-]+$`).
  - `PROD_DEPLOY_ENABLED` — **giữ `false`** cho tới khi hoàn tất Mục 8 và được PO phê duyệt mở deploy tự động.

---

## 12. Pha 6 — Triển khai Production Deploy thông thường sau bootstrap

Sau khi PO xác nhận Mục 8 và chuyển `PROD_DEPLOY_ENABLED=true`:
1. Chạy workflow `Production release` trên nhánh `main` → lấy `release_run` mới.
2. Chạy workflow `Production deploy` (`workflow_dispatch`) với `release_run` và `maintenance=maintenance-approved`.
3. Từ lần deploy này trở đi, `deploy.py` sẽ tự quản lý `current`, `previous` (trỏ về `14d605a...`), `deployment-pending.json` và tự động rollback qua `smallarena-deploy`.
