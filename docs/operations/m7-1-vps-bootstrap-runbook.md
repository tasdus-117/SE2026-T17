# Runbook M7.1-BOOTSTRAP — Khởi tạo & Chuyển đổi VPS Production lần đầu

> **Phạm vi:** Chuyển đổi VPS Azure Ubuntu 24.04 (`smallarena-vps`, `azureuser`, 2 vCPU / 887 MiB RAM / 2 GiB swap) từ cài đặt legacy `/opt/smallarena/{server,directory}` sang kiến trúc release có phiên bản (`/opt/smallarena/releases/<SHA>`, symlink `current`, verifier root-owned) bằng release đã xác minh từ run `51657630547` (artifact `17798256526`, commit `14d605a3956df66770d4e97d29588cb237010458`).
> **Quy ước:** Mọi lệnh thay đổi trạng thái trên VPS được đánh dấu **`[MUTATES VPS]`**. Không ghi mật khẩu/token/private key thật vào repo hoặc nhật ký chia sẻ. Không chạy hai tiến trình Unity đồng thời trên VPS 887 MiB RAM.

---

## 1. Chuẩn bị phía máy Windows (Operator)

1. Đóng **VS Code Remote / Copilot** đang kết nối tới `smallarena-vps` để giải phóng RAM/swap trước khi bảo trì.
2. Xác định các giá trị chưa xác minh trên VPS (dùng làm placeholder bên dưới):
   - `<VPS_HOST>`: IP hoặc hostname SSH của `smallarena-vps`.
   - `<PUBLIC_DOMAIN>`: tên miền HTTPS công khai do Caddy phục vụ (kiểm tra bằng `sudo cat /etc/caddy/Caddyfile` trên VPS).
   - `<EXPECTED_ADVERTISED_HOST>`: địa chỉ public mà Dedicated Server quảng bá trong `/etc/smallarena/secrets.env` hoặc systemd unit.
3. Tạo **2 cặp khóa riêng biệt** trên máy admin tin cậy (tuyệt đối không dùng chung khóa SSH và khóa ký release):

```powershell
mkdir C:\smallarena-keys
# 1) Khóa ký authorization release (RSA-3072):
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out C:\smallarena-keys\release-signing.key
openssl pkey -in C:\smallarena-keys\release-signing.key -pubout -out C:\smallarena-keys\release-signing.pub

# 2) Khóa SSH riêng cho tài khoản smallarena-deploy (Ed25519):
ssh-keygen -t ed25519 -C "smallarena-deploy-ci" -f C:\smallarena-keys\smallarena-deploy.key
```

---

## 2. Tải & Xác minh Release Artifact (Run `51657630547`)

Tải artifact **`production-release-14d605a3956df66770d4e97d29588cb237010458`** (ID `17798256526`) từ GitHub Actions run `51657630547` về thư mục cục bộ (ví dụ `C:\tmp\release-14d605a`) rồi kiểm chứng toàn vẹn:

```powershell
python tools\production\release.py verify-artifact `
  --dir C:\tmp\release-14d605a `
  --commit 14d605a3956df66770d4e97d29588cb237010458
```

Phải in `Release artifact verified` (xác minh `SHA256SUMS.txt`, `deployment.tar.gz`, `manifest.json`, `SmallArena-Windows-x64.zip`, `admission-probe` ELF x86-64, `SmallArenaServer_Data/MonoBleedingEdge`, protocol `13`).

---

## 3. Chuyển file lên VPS qua SSH

```powershell
ssh azureuser@<VPS_HOST> "mkdir -p ~/m7-bootstrap/artifact ~/m7-bootstrap/tools"
scp C:\tmp\release-14d605a\* azureuser@<VPS_HOST>:~/m7-bootstrap/artifact/
scp tools\production\release.py tools\production\deploy.py tools\production\bootstrap.py azureuser@<VPS_HOST>:~/m7-bootstrap/tools/
scp C:\smallarena-keys\release-signing.pub C:\smallarena-keys\smallarena-deploy.key.pub azureuser@<VPS_HOST>:~/m7-bootstrap/
```

---

## 4. VPS Preflight (Read-Only — không dừng dịch vụ)

Đăng nhập `ssh azureuser@<VPS_HOST>` và chạy kiểm tra chỉ đọc (không in secret):

```bash
sudo python3 -B ~/m7-bootstrap/tools/bootstrap.py preflight \
  --database /var/lib/smallarena/auth.db \
  --https-health https://<PUBLIC_DOMAIN>/healthz
```

Kiểm tra thêm listener và RAM/swap:

```bash
free -m && df -h /opt/smallarena /var/lib/smallarena /var/backups
ss -lntu
```

**Dừng lại ngay** nếu JSON báo `"ok": false` (có `blockers`). Xử lý các `warnings` (đặc biệt đóng VS Code Remote/Copilot nếu swap > 256 MiB).

---

## 5. Backup & Chuẩn bị hạ tầng (Không gián đoạn dịch vụ)

Chạy kiểm tra khô trước (`--dry-run`, không thay đổi hệ thống):

```bash
sudo python3 -B ~/m7-bootstrap/tools/bootstrap.py prepare \
  --artifact ~/m7-bootstrap/artifact \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --database /var/lib/smallarena/auth.db \
  --https-health https://<PUBLIC_DOMAIN>/healthz \
  --signing-pub ~/m7-bootstrap/release-signing.pub \
  --dry-run
```

Chạy chuẩn bị thật — **`[MUTATES VPS]`** (tạo SQLite Online Backup nhất quán qua `sqlite3.backup()`, snapshot systemd units cũ vào `/var/backups/smallarena-bootstrap-*`, tạo user `smallarena-deploy` & `smallarena-probe`, cài `/usr/local/lib/smallarena/{release.py,deploy.py,admission-probe}`, `/usr/local/sbin/smallarena-deploy`, `/etc/smallarena/{deploy.json,release-signing.pub}`, giải nén `/opt/smallarena/releases/14d605a...`; **không dừng hay khởi động lại dịch vụ**):

```bash
sudo python3 -B ~/m7-bootstrap/tools/bootstrap.py prepare \
  --artifact ~/m7-bootstrap/artifact \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --database /var/lib/smallarena/auth.db \
  --https-health https://<PUBLIC_DOMAIN>/healthz \
  --signing-pub ~/m7-bootstrap/release-signing.pub
```

---

## 6. Cấu hình SSH hạn chế, Sudoers tối thiểu & Admission Probe

### 6.1 Khóa SSH restricted & Sudoers cho `smallarena-deploy` — **`[MUTATES VPS]`**

```bash
sudo install -d -o smallarena-deploy -g smallarena-deploy -m 0700 /home/smallarena-deploy/.ssh
# Prefix restrict (no-port-forwarding, no-agent-forwarding, no-X11-forwarding, no-pty):
printf 'restrict %s\n' "$(cat ~/m7-bootstrap/smallarena-deploy.key.pub)" | \
  sudo tee /home/smallarena-deploy/.ssh/authorized_keys >/dev/null
sudo chown smallarena-deploy:smallarena-deploy /home/smallarena-deploy/.ssh/authorized_keys
sudo chmod 0600 /home/smallarena-deploy/.ssh/authorized_keys

echo 'smallarena-deploy ALL=(root) NOPASSWD: /usr/local/sbin/smallarena-deploy' | \
  sudo tee /etc/sudoers.d/smallarena-deploy >/dev/null
sudo chmod 0440 /etc/sudoers.d/smallarena-deploy
sudo visudo -cf /etc/sudoers.d/smallarena-deploy
```

### 6.2 Tài khoản tổng hợp & `/etc/smallarena-probe/probe.json` — **`[MUTATES VPS]`**

1. Đăng ký 1 tài khoản tổng hợp quyền thấp chuyên dùng cho probe (tuyệt đối **không** dùng tài khoản người chơi thật):

```bash
curl -fsS -X POST https://<PUBLIC_DOMAIN>/v1/auth/register \
  -H 'Content-Type: application/json' \
  -d '{"username":"prod_readiness_probe","displayName":"Probe","password":"<GENERATE_24+_CHAR_RANDOM_PASSWORD>"}'
```

2. Ghi `/etc/smallarena-probe/probe.json` (`root:smallarena-probe`, mode `0640`):

```bash
sudo tee /etc/smallarena-probe/probe.json >/dev/null <<'EOF'
{"url":"https://<PUBLIC_DOMAIN>","username":"prod_readiness_probe","password":"<PROBE_PASSWORD>","gameHost":"<EXPECTED_ADVERTISED_HOST>","gamePort":7777}
EOF
sudo chown root:smallarena-probe /etc/smallarena-probe/probe.json
sudo chmod 0640 /etc/smallarena-probe/probe.json
```

3. Kiểm tra hợp đồng probe trước khi kích hoạt:

```bash
sudo runuser -u smallarena-probe -- /usr/local/lib/smallarena/admission-probe --contract
```

---

## 7. Kích hoạt lần đầu trong Maintenance Window (Được PO duyệt)

1. Kiểm tra khô (`--dry-run`, xác nhận đối số `ExecStart` legacy được bảo toàn):

```bash
sudo python3 -B ~/m7-bootstrap/tools/bootstrap.py activate \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --maintenance-approved --dry-run
```

2. Kích hoạt thật — **`[MUTATES VPS]`** (chuyển `/opt/smallarena` non-recursive sang `root:root 0755`, dừng `dedicated` rồi `directory`, backup SQLite, đặt symlink `current -> releases/14d605a...`, tạo systemd drop-in `10-smallarena-release.conf`, `daemon-reload`, bật lại `directory` rồi `dedicated`, và chạy `deploy.health()` + `admission-probe`. Nếu bất kỳ bước nào lỗi, script **tự động rollback về legacy**):

```bash
sudo python3 -B ~/m7-bootstrap/tools/bootstrap.py activate \
  --commit 14d605a3956df66770d4e97d29588cb237010458 \
  --maintenance-approved
```

---

## 8. Xác minh Health, Admission Probe & Dọn staging tạm

```bash
readlink -f /opt/smallarena/current
systemctl is-active smallarena-directory.service smallarena-dedicated.service caddy.service
curl -fsS http://127.0.0.1:18080/healthz && echo
curl -fsS https://<PUBLIC_DOMAIN>/healthz && echo
sudo runuser -u smallarena-probe -- /usr/local/lib/smallarena/admission-probe \
  --timeout 55 /etc/smallarena-probe/probe.json /opt/smallarena/current/manifest.json
free -m
# Dọn thư mục staging tạm sau khi xác minh thành công [MUTATES VPS]:
rm -rf ~/m7-bootstrap
```

---

## 9. Cấu hình GitHub Environment `production`

Trên GitHub (`Settings → Environments → production`, chỉ cho nhánh `main`, bật **Required reviewers**):

- **Secrets:**
  - `PROD_RELEASE_SIGNING_KEY`: nội dung `C:\smallarena-keys\release-signing.key` (sau đó lưu bản sao ngoại tuyến an toàn; không đưa lên VPS).
  - `PROD_SSH_PRIVATE_KEY`: nội dung `C:\smallarena-keys\smallarena-deploy.key`.
  - `PROD_SSH_KNOWN_HOSTS`: lấy host public key trực tiếp trên VPS (`cat /etc/ssh/ssh_host_ed25519_key.pub`) rồi ghép `<VPS_HOST> <key>` và đối chiếu fingerprint out-of-band (`ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub`); **không** tin mù `ssh-keyscan`.
- **Variables:**
  - `PROD_SSH_HOST`: `<VPS_HOST>`.
  - `PROD_DEPLOY_ENABLED`: **giữ `false`** cho tới khi hoàn tất mục 8 và mục 12.

**Xoay khóa (Rotation):** Tạo cặp khóa mới trên máy admin → cập nhật public key trên VPS (`/etc/smallarena/release-signing.pub` hoặc `authorized_keys`) → cập nhật secret trên GitHub Environment → gỡ khóa cũ.

---

## 10. Kích hoạt Production Deploy thường lệ

Chỉ đặt `PROD_DEPLOY_ENABLED=true` sau khi PO ký duyệt mục 12. Từ thời điểm đó, mọi đợt triển khai mới chạy qua workflow **Production deploy** (`workflow_dispatch`, nhánh `main`, `release_run`, `maintenance-approved`) gọi `/usr/local/sbin/smallarena-deploy` — **không** dùng lại `bootstrap.py activate`.

---

## 11. Rollback & Phục hồi khẩn cấp về Legacy

Nếu cần quay về cài đặt legacy nguyên bản — **`[MUTATES VPS]`**:

```bash
sudo python3 -B /usr/local/lib/smallarena/bootstrap.py rollback-legacy --maintenance-approved
```

*(Hoặc thủ công: `sudo systemctl stop smallarena-dedicated smallarena-directory`, xóa `/etc/systemd/system/smallarena-{directory,dedicated}.service.d/10-smallarena-release.conf`, `sudo rm -f /opt/smallarena/current`, `sudo chown smallarena:smallarena /opt/smallarena`, `sudo systemctl daemon-reload`, `sudo systemctl start smallarena-directory smallarena-dedicated`.)*
Không ghi đè `/var/lib/smallarena/auth.db` bằng backup khi DB đang chứa dữ liệu mới mà chưa đối chiếu bản sao độc lập.

---

## 12. Checklist nghiệm thu cuối cùng (PO duyệt)

- [ ] `bootstrap.py preflight` đạt `"ok": true`; VS Code Remote/Copilot đã đóng.
- [ ] Backup SQLite nhất quán trong `/var/backups/smallarena-bootstrap-*` & `/opt/smallarena/backups/bootstrap-*.sqlite` có `PRAGMA integrity_check = ok`.
- [ ] `readlink -f /opt/smallarena/current` trỏ đúng `/opt/smallarena/releases/14d605a3956df66770d4e97d29588cb237010458` (không tạo `previous` giả).
- [ ] `smallarena-directory`, `smallarena-dedicated`, `caddy` đều `active`; `/proc/<pid>/exe` trỏ đúng binary trong `current`.
- [ ] `admission-probe` chạy bằng `smallarena-probe` báo `Authenticated admission and voluntary leave verified` (login → allocate → KCP admission → `VoluntaryLeaveAck`/`Confirm` → room `404` → logout).
- [ ] Tài khoản/cài đặt người chơi cũ còn nguyên vẹn trong `/var/lib/smallarena/auth.db`.
- [ ] RAM/swap ổn định sau kích hoạt (không OOM/swap-thrash).
- [ ] GitHub Environment `production` đã cấu hình khóa tách biệt và `Required reviewers`; PO xác nhận bật `PROD_DEPLOY_ENABLED=true`.
