# Unity CI

Workflow [Unity CI](unity-ci.yml) chạy khi mở hoặc cập nhật PR vào `main` và khi
`main` nhận commit mới. Trên PR, GitHub Actions kiểm tra bản merge thử với `main`
(`cancel-in-progress` chỉ bật cho PR, không hủy push trên `main`).

## Các job bắt buộc trong Unity CI

1. **`Git diff`** (`diff`, `ubuntu-24.04`): phát hiện lỗi khoảng trắng / dấu xung đột
   (`git diff --check "$BASE_SHA" HEAD --`) và phân loại PR chỉ sửa tài liệu (`docs/*`, `*.md`).
2. **`Go auth and room directory`** (`go`, `ubuntu-24.04`): chạy `go test -race -v ./...`
   và build tĩnh `CGO_ENABLED=0`.
3. **`Static quality (ubuntu-24.04)` / `Static quality (windows-2022)`** (`static`):
   chạy 67 ca hồi quy `Test-AssertUnityTestResults.ps1` (pwsh 7 + PowerShell 5.1),
   `Verify-Scaffold.ps1`, `Verify-Input.ps1`, `Test-WindowsStandaloneBuild.ps1` và
   `Assert-WindowsStandaloneBuild.ps1 -ScenesOnly` không cần license.
4. **`Unity EditMode, Static Gates and Windows Build`** (`unity-editmode`, `windows-2022`):
   restore/save `Library` cache, pin digest ảnh `unityci/editor:windows-<version>-windows-il2cpp-3`,
   chạy native **EditMode**, kiểm XML theo **exact project inventory** (`tools/unity-test-inventory.json`)
   + freshness (`-NotOlderThanUtc`), chạy gộp cả 4 gate trong Editor (`Invoke-UnityCIGate.ps1 -Gate All`:
   Scaffold, Strict 7-asmdef Compilation, ArenaConfiguration, ArenaLayout), rồi build và
   đóng gói **Windows x64 Mono** (`SmallArena-Windows-x64.zip` + `SHA256SUMS.txt`).
5. **`Unity PlayMode (Shard 1/2)` & `Unity PlayMode (Shard 2/2)`** (`unity-playmode`, `windows-2022`):
   chạy song song 2 shard PlayMode phân tách tuyệt đối (zero-overlap) từ
   `tools/Get-UnityPlayModeShardFilter.ps1`, kiểm XML + freshness ở từng shard và tải lên
   artifact `unity-playmode-shard-1` / `unity-playmode-shard-2`.
6. **`CI Quality Gate`** (`quality`, `ubuntu-24.04`, `if: always()`):
   - Tải cả 2 shard PlayMode XML và kiểm hợp nhất bằng `Assert-UnityTestResults.ps1 -XmlPaths ... -InventoryPath tools/unity-test-inventory.json -RequireExactInventory` (từ chối mọi test thiếu, trùng giữa shard, bỏ qua trái phép hoặc lỗi ẩn).
   - Bắt buộc `diff`, `go`, `static` đều `success`.
   - Khi PR có thay đổi code/asset/tool/workflow hoặc push `main`, bắt buộc cả `unity-editmode` và `unity-playmode` đều `success`. Chỉ chấp nhận `skipped` khi classifier xác nhận PR docs-only.

## Workflow chẩn đoán tách biệt

[Unity CI Diagnostics](unity-ci-diagnostics.yml) (`workflow_dispatch` + lịch hằng tuần
Chủ nhật 20:00 UTC) chạy các workload nặng như cold-cache import hoặc lọc fixture mục tiêu
mà không làm chậm PR CI.

## Cập nhật Test Inventory

Khi cố ý thêm hoặc xóa test Unity (`EditMode` hoặc `PlayMode`), cập nhật
`tools/unity-test-inventory.json` tường minh trong cùng PR để review qua Git diff:

```powershell
# Thêm test mới (mặc định từ chối xóa test):
./tools/Update-UnityTestInventory.ps1 -ResultsRoot TestResults/Local

# Khi cố ý xóa test:
./tools/Update-UnityTestInventory.ps1 -ResultsRoot TestResults/Local -AllowRemovals
```

## Thiết lập giấy phép một lần

1. Kích hoạt Unity Personal trong Unity Hub và lấy tệp `.ulf` theo
   [hướng dẫn GameCI](https://game.ci/docs/github/activation/#personal-license).
2. Trong repo GitHub, mở **Settings → Secrets and variables → Actions** và cấu hình
   3 secrets: `UNITY_LICENSE`, `UNITY_EMAIL`, `UNITY_PASSWORD`.

PR code từ fork chạy `Git diff`, `Go auth and room directory` và `Static quality`,
nhưng `CI Quality Gate` thất bại vì GitHub không cấp secrets Unity cho fork.
Chi tiết kiến trúc, đo đạc và quy tắc bảo vệ nhánh xem tại
[CI Pipeline & Audit](../../docs/ci/ci-pipeline.md).
