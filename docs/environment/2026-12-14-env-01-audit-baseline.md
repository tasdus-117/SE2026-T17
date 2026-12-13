# Báo cáo Kiểm toán Môi trường & Baseline Kỹ thuật — Phase ENV-01 (`GAME-3D-03 — Small Arena`)

- **Ngày thực hiện:** 2026-12-14
- **Nhánh:** `docs/m6-env-01-audit-baseline`
- **Baseline commit (`main`):** `73effc5` (*Merge pull request #95 from tasdus-117/feat/m6-ui-parity-and-hud-polish*)
- **Phạm vi:** Read-only audit toàn bộ kiến trúc hiển thị, địa hình 5 đảo, vật cản, ràng buộc CI/Verifier và biên tách Dedicated Server trên `Arena_MVP.unity` để làm cơ sở kỹ thuật cho **ENV-02** (`feat/m6-env-02-global-sky-and-void`) và **ENV-03** (`feat/m6-env-03-five-island-biomes`).

---

## 1. Hiện trạng Rendering, Lighting & Camera của `Arena_MVP.unity`

### 1.1. RenderSettings (`Assets/_Project/Scenes/Arena_MVP.unity`)
| Thuộc tính | Giá trị hiện tại | Ghi chú kỹ thuật |
|---|---|---|
| **Skybox Material** | Built-in `Default-Skybox` (`fileID: 10304`, `guid: 0000000000000000f000000000000000`) | Chưa có skybox tùy biến theo phong cách stylized/sky-island. |
| **Fog** | `m_Fog: 0` (Tắt), `m_FogMode: 3` (Exp2), `m_FogColor: (0.5, 0.5, 0.5)`, `m_FogDensity: 0.01`, `Linear: 0–300` | Bật Linear/Exp2 fog màu xanh khí quyển trong ENV-02 sẽ tạo chiều sâu cho khoảng không (The Void) và đảo xa. |
| **Ambient Lighting** | `m_AmbientMode: 0` (Skybox), `m_AmbientIntensity: 1.0`, `Sky: (0.212, 0.227, 0.259)`, `Equator: (0.114, 0.125, 0.133)`, `Ground: (0.047, 0.043, 0.035)` | Có thể chuyển sang `Trilight` (`AmbientMode: 1`) hoặc đồng bộ với Skybox tùy biến để tránh mặt tối bị bệt xám. |
| **Sun Source** | `m_Sun: {fileID: 410087040}` (`Directional Light`) | Đã gắn trực tiếp với nguồn sáng chính của scene. |
| **Baked / Realtime GI** | `m_EnableBakedLightmaps: 1`, `m_EnableRealtimeLightmaps: 0`, `m_BakeOnSceneLoad: 0` | Địa hình 5 đảo và vật cản được tạo procedural tại runtime → không phụ thuộc baked lightmap. |

### 1.2. Directional Light (`Directional Light`, `fileID: 410087040`)
- **Loại:** Directional (`m_Type: 1`), `m_Intensity: 2.0`, `m_Color: (1, 1, 1, 1)`, `m_UseColorTemperature: 1`, `m_ColorTemperature: 5000K` (trắng hơi ấm).
- **Hướng sáng:** `LocalEulerAnglesHint: (50, -30, 0)`, `LocalPosition: (0, 3, 0)`.
- **Bóng đổ:** `m_Shadows.m_Type: 2` (Soft Shadows), `m_Strength: 1.0`, `m_Bias: 0.05`, `m_NormalBias: 0.4`, `m_NearPlane: 0.2`, `m_UsePipelineSettings: 1`, `m_SoftShadowQuality: 1` (URP Additional Light Data).

### 1.3. Main Camera (`Main Camera`, `fileID: 330585543`)
- **Clear Flags:** `1` (Skybox), `BackgroundColor: (0.192, 0.302, 0.475, 0)`.
- **Frustum:** `FOV: 60°`, `near clip plane: 0.3`, `far clip plane: 1000`.
- **Follow & Occlusion:** `ThirdPersonCameraController` (`followOffset = (0, 4.5, -6)`, `pitchAngle = 30°`, `smoothTime = 0.15s`) + `CameraOcclusionController` (`occlusionLayers = Layer 6 / Environment`).
- **Tầm nhìn tối đa:** Với `far = 1000m`, camera thừa khả năng hiển thị toàn bộ cụm 5 đảo (`[-43m, +43m]`), mây trôi (`R = 80–250m`) và các đảo/núi nền xa (`R = 120–450m`) mà không cần nới `farClipPlane`.

### 1.4. URP Pipeline, Quality Settings & Global Volume
- **Color Space:** Linear (`m_ActiveColorSpace: 1`).
- **Quality Levels (`ProjectSettings/QualitySettings.asset`):**
  - `0: Mobile` → `Assets/_Project/Settings/Mobile_RPAsset.asset` (`RenderScale: 0.8`, `ShadowMap: 1024`, `Cascades: 1`, `SoftShadows: Off`, `Depth/OpaqueTexture: Off`).
  - `1: PC` (mặc định `m_CurrentQuality: 1`) → `Assets/_Project/Settings/PC_RPAsset.asset`:
    - **Renderer:** `Assets/_Project/Settings/PC_Renderer.asset` (Forward+, `UseNativeRenderPass: 1`, **SSAO bật**: `Intensity: 0.4`, `Radius: 0.3`, `DirectLightingStrength: 0.25`, `Downsample: 0`).
    - **Batching:** `m_UseSRPBatcher: 1`, `m_SupportsDynamicBatching: 0`, `m_MSAA: 1` (Off), `m_SupportsHDR: 1`, `m_RequireDepthTexture: 1`, `m_RequireOpaqueTexture: 1`.
    - **Shadows:** `MainLightShadowmapResolution: 2048`, `ShadowDistance: 50m`, `ShadowCascadeCount: 4`, `SoftShadowQuality: 3`.
- **Global Volume (`Global Volume`, `sharedProfile` → `Assets/_Project/Settings/SampleSceneProfile.asset`):**
  - `Bloom`: bật (`threshold: 1.0`, `intensity: 0.25`, `scatter: 0`, `highQualityFiltering: 1`).
  - `Vignette`: bật (`intensity: 0.2`, `smoothness: 0.2`).
  - `Tonemapping`: bật (`mode: 1` — Neutral).
  - `MotionBlur`: tắt (`active: 0`).

---

## 2. Tài sản Tái sử dụng & Hook Procedural Hiện có

### 2.1. `ArenaTerrain.cs` (`Assets/_Project/Scripts/Shared/Domain/ArenaTerrain.cs` — thuần C#)
Nguồn chân lý duy nhất cho địa hình 5 đảo, dùng chung giữa Server và Client:
- **5 đảo hữu cơ (Polar harmonic contour `RadiusAt(angle)` với 5 sóng điều hòa):**
  1. `Islands[0]` — **Đảo 1 — Đảo Tát** (`Center: (0, 0)`, `baseR = 11.2m`, `IslandReliefKind.UndulatingMeadow`, `±0.25m` có làm phẳng vùng spawn `SpawnPads`, thời lượng **60s**).
  2. `Islands[1]` — **Đảo 2 — Đảo Dép** (`North`, `baseR = 10.4m`, `IslandReliefKind.TwinHills`, thời lượng **60s**).
  3. `Islands[2]` — **Đảo 3 — Đảo Chổi** (`South`, `baseR = 10.2m`, `IslandReliefKind.CraterBowl`, thời lượng **60s**).
  4. `Islands[3]` — **Đảo 4 — Đảo Súng** (`East`, `baseR = 10.4m`, `IslandReliefKind.DiagonalRidge`, thời lượng **60s**).
  5. `Islands[4]` — **Đảo 5 — Đảo Tổng Lực** (`West`, `baseR = 10.4m`, `IslandReliefKind.SteppedPlateau`, thời lượng **120s**).
- **Thông số hình học chuẩn:** `JumpGap = 10.0m` (khoảng cách biên tối thiểu giữa đảo trung tâm và 4 đảo vệ tinh, lớn hơn tầm nhảy chạy tối đa `~6.44m`), `IslandBottomY = -2.2m`, `ArenaObstacles.FallHeight = -5.0m`, tổng diện tích chơi `> 1,600 m²`, biên thế giới khoảng `[-43m, +43m]` theo X/Z.
- **API có thể tái sử dụng trực tiếp cho ENV-02 / ENV-03:**
  - `IslandShape.Contains(x, z, margin)` & `ContainsFootprint(minX, minZ, maxX, maxZ, margin)` — kiểm tra đặt prop không tràn mép đảo.
  - `IslandShape.HeightAt(x, z)` & `ArenaTerrain.Height(x, z)` — bám sát độ cao mặt đất khi rải prop trang trí/cỏ/đá.
  - `IslandShape.NormalizedRadius(x, z)` — phân vùng trung tâm vs viền rìa đảo (`0.75..0.95`) để đặt prop rìa an toàn, không chắn tầm nhìn chiến đấu.
  - `ArenaTerrain.GapMidpoints` & `TotalHalfExtent` — xác định tâm 4 khe vực và bán kính vòng ngoài để bố trí mây/hiệu ứng vực/đảo nền xa.

### 2.2. `ArenaTerrainSurface.cs` (`Assets/_Project/Scripts/Networking/ArenaTerrainSurface.cs`)
- **Cấu trúc Submesh:** Tạo 1 mesh thống nhất `ArenaTerrainSurface` với **6 submesh**: `0..4` là mặt trên của từng đảo (đã tách sẵn từng biome!), `5` là vách đá + đáy kín dùng chung.
- **Màu sắc & Material hiện tại (`#if !UNITY_SERVER`):**
  - Đã tạo 5 material `URP/Lit` riêng biệt theo từng đảo (`ArenaIsland1_Meadow`, `ArenaIsland2_Sandstone`, `ArenaIsland3_AutumnGrove`, `ArenaIsland4_VolcanicSlate`, `ArenaIsland5_GoldenHighland`) + `ArenaCliffSurface` + `ArenaGrassTufts`, dùng 2 texture procedural (`ArenaGrassTex` 128×128, `ArenaCliffTex` 64×64).
  - Đã có đối tượng con `GrassTufts` (Layer `0`, `ShadowCastingMode.Off`, không có Collider) và dọn dẹp đầy đủ trong `OnDestroy()`.
  - **Cơ hội nâng cấp cho ENV-03:** Vì 5 đảo đã có sẵn 5 submesh và 5 material riêng, ENV-03 có thể thay đổi texture/detail map hoặc rải prop đặc trưng theo từng `islandIndex` (0..4) mà không phá vỡ `MeshCollider` hay `ArenaLayoutTests`.

### 2.3. `ArenaObstacles.cs` (`Assets/_Project/Scripts/Networking/ArenaObstacles.cs`)
- Tạo **25–28 vật cản** đồng bộ mạng (`SyncList<ArenaObstacle>`): Đảo 0 (`4–7` hỗn hợp), Đảo 1 & 3 (`7` đá mỗi đảo), Đảo 2 (`3` trong đó `≥ 2` cây), Đảo 4 (`4` hỗn hợp).
- Tách sạch phần server (`#if UNITY_SERVER` chỉ gắn Collider primitive, không tạo Mesh/Renderer) và client (`#if !UNITY_SERVER` sinh `ObstacleTrunkMesh`, `ObstacleBoulderMesh`, `ObstacleCliffMesh`, `TreeCanopy` 5 hình cầu, `RockButtress`), cùng 5 material `URP/Lit` dùng chung và dọn dẹp trong `OnDestroy()`.
- **Điểm cần lưu ý cho ENV-03:** `TreeCanopy` hiện đang dùng 5 Unity built-in `Sphere` (`760 tris × 5 = 3,800 tris/cây`). Có thể cân nhắc giữ nguyên hoặc tối ưu bằng icosphere low-poly nếu cần tiết kiệm thêm triangle budget (phải giữ nguyên tỷ lệ `lossyScale` để qua `ArenaLayoutTests.cs:223-224`).

### 2.4. Kho Tài sản Mỹ thuật Hiện có (`Assets/_Project/Art/` & `Assets/_Project/Prefabs/`)
- **Materials nền tảng:** `FloorSlate.mat`, `WallGray.mat`, `PlayerBlue.mat`, `BotRed.mat`, `PickupGold.mat` (URP/Lit), cùng bộ màu stylized trong `Assets/_Project/Art/Bean/` (`Mint`, `Peach`, `Lavender`, `Cream`, `Prop_*.mat`).
- **Prefabs:** Chưa có prefab môi trường nào (`Assets/_Project/Prefabs/Environment/.gitkeep` đang trống).
- **Textures / Shaders / VFX:** Chưa có skybox custom, cloud mesh, hay particle prefab môi trường (`Assets/_Project/Art/VFX/.gitkeep` và `Models/.gitkeep` đang trống).

---

## 3. Ràng buộc CI / Verifier & Biên tách Dedicated Server

Mọi bổ sung cho `WorldEnvironment` trong ENV-02 và ENV-03 **bắt buộc** tuân thủ các luật khóa cứng sau để không làm gãy `tools/Verify-ArenaLayout.ps1`, `tools/Verify-Scaffold.ps1`, `ArenaLayoutTests`, và bản build Linux Dedicated Server:

### 3.1. Các Luật Cứng trong `tools/ArenaLayoutVerifier.cs` (9,710 assertions)
1. **Whitelist MonoBehaviour trong `Arena_MVP.unity` (`ArenaLayoutVerifier.cs:503-506`):**
   - Mọi script không thuộc package trong `Arena_MVP.unity` đều bị kiểm tra chặt. Nếu đặt thêm một `MonoBehaviour` mới trực tiếp vào scene, verifier sẽ báo lỗi `"Unexpected scene gameplay script."`.
   - **Giải pháp kiến trúc đề xuất:** Khởi tạo toàn bộ `WorldEnvironment` ở **runtime phía Client** (bên trong `#if !UNITY_SERVER` qua một component client-only hoặc hook từ `ArenaTerrainSurface` / một scene bootstrapper duy nhất đã được whitelist tường minh trong `ArenaLayoutVerifier.cs` nếu cần cấu hình trong Inspector).
2. **Số lượng `PrefabInstance` khóa cứng bằng `5` (`ArenaLayoutVerifier.cs:291`):**
   - Không được kéo thêm Prefab mới trực tiếp vào `Arena_MVP.unity` (hiện có đúng 5: `Player`, `Bot`, `WeaponPickup`, `InGameMenu`, `NetworkHUD`).
3. **`ArenaGeometry` chỉ được có duy nhất 1 con là `Floor` (`ArenaLayoutVerifier.cs:281`):**
   - Tuyệt đối không đặt `WorldEnvironment` làm con của `ArenaGeometry`.
4. **Cấm thêm Collider / Rigidbody lưu trong scene (`ArenaLayoutVerifier.cs:274`):**
   - `MeshCollider == 1` (`Floor`), `BoxCollider == 0`, `Rigidbody == 0`. Mọi prop trang trí môi trường phải **không có Collider/Rigidbody**.
5. **Khóa cứng 1 Camera và 1 Directional Light (`ArenaLayoutVerifier.cs:389`):**
   - Không được thêm `Directional Light` thứ hai hay `Camera` phụ vào `Arena_MVP.unity`.
6. **Quy ước Layer (`ProjectSettings/TagManager.asset`, `ArenaLayoutTests.cs:96-144`, `CameraOcclusionController`):**
   - Layer `6 (Environment)` chỉ dành cho `Floor` và `Obstacle_*` vì `CameraOcclusionController` raycast vào Layer 6 và `ArenaLayoutTests` raycast kiểm tra 4 khe vực (`GapMidpoints`) trên Layer 6.
   - Mọi mesh trang trí `WorldEnvironment` **bắt buộc đặt ở Layer `0 (Default)`** (hoặc `2: Ignore Raycast`) và không gắn Collider.
7. **Khóa cứng 7 Assembly (`AGENTS.md` & `Verify-Scaffold.ps1`):**
   - Không tạo `.asmdef` mới. Code môi trường client-only phải đặt trong `SmallArena.Client` (`Assets/_Project/Scripts/Client/Presentation/` hoặc `Client/Environment/`) hoặc `SmallArena.Networking` (chỉ khi cần gắn với `ArenaTerrainSurface`, bọc `#if !UNITY_SERVER`).

### 3.2. Các Luật trong `ArenaLayoutTests.cs`
- `Floor` phải giữ đúng **6 submesh**, **6 material `URP/Lit`**, 5 màu `_BaseColor` phân biệt trên 5 đảo, mỗi đảo có `_BaseMap != null`, Đảo 0 có `g > r && g > b` (`ArenaLayoutTests.cs:166-183`).
- `GrassTufts` phải tồn tại dưới `Floor`, không có Collider, normal hướng lên (`normal.y > 0.5`), mọi đỉnh nằm trong `ArenaTerrain.ContainsHorizontal` (`ArenaLayoutTests.cs:185-195`).
- Không được có GameObject nào có tên bắt đầu bằng `"Wall"` (`ArenaLayoutTests.cs:228`).
- `ArenaObstacles` phải giữ đúng `25–28` collider, không thêm collider vào chi tiết visual (`ArenaLayoutTests.cs:199, 243`).

### 3.3. Biên tách Dedicated Server (`#if !UNITY_SERVER` & Headless)
- `ArenaNetworkManager.cs` nạp trực tiếp `Assets/_Project/Scenes/Arena_MVP.unity` trên Dedicated Server qua `ServerChangeScene(onlineScene)`.
- Nếu đặt sẵn mesh/material/particle trực tiếp trong `Arena_MVP.unity`, Dedicated Server vẫn sẽ phải deserialize và cấp phát RAM cho chúng.
- **Nguyên tắc bắt buộc:** Toàn bộ hệ thống `WorldEnvironment` (Skybox/Fog runtime override, Cloud ring, Void mist/particles, Distant islands, Biome decorative props) phải được **sinh/nạp hoàn toàn phía Client bên trong `#if !UNITY_SERVER`** và kiểm tra `SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null` (để headless CI / Dedicated Server chịu **0 overhead CPU/RAM/GPU**), đồng thời giải phóng sạch mọi `Mesh`/`Material`/`Texture` runtime trong `OnDestroy()`.

---

## 4. Baseline Metrics & Ngân sách Hiệu năng Đề xuất (2 Client song song trên máy 8GB RAM)

### 4.1. Trạng thái Baseline trên `main@73effc5`
- `tools/Compile-UnityAssemblies.ps1`: **PASS** (`0` errors, `0` warnings trên toàn bộ 7 assembly + Mirror).
- `tools/Verify-ArenaLayout.ps1`: **PASS** (`9,710` saved-layout assertions, 22 tệp YAML hợp lệ).

### 4.2. Thống kê Hình học & Tài nguyên Baseline của `Arena_MVP`
| Thành phần | Vertices | Triangles | Materials | Textures (VRAM) | Colliders |
|---|---:|---:|---:|---|---:|
| **5 Đảo (`ArenaTerrainSurface`, 6 submeshes)** | 6,100 | 10,880 | 6 (`URP/Lit`) | 2 (`128²` + `64²` RGBA32 ≈ 106 KB) | 1 (`MeshCollider`) |
| **Cỏ trang trí (`GrassTufts`, ~168 cụm)** | ~3,024 | ~1,008 | 1 (`URP/Lit`) | 0 | 0 |
| **Vật cản đá (~22 đá × 2 phần)** | ~8,448 | ~2,816 | 2 (`URP/Lit`) | 0 | ~22 (`Box`/`Sphere`) |
| **Vật cản cây (~5 cây: thân + 5 tán cầu)** | ~13,155 | ~19,350 | 3 (`URP/Lit`) | 0 | ~5 (`Capsule`) |
| **4 Nhân vật Bean + Vũ khí + HUD** | ~8,000 | ~12,000 | ~12 | UI/Icons (~1–2 MB) | 4 (`CharacterController`) |
| **Tổng Baseline Ước tính** | **~38.7k** | **~46.1k** | **~24** | **~2.1 MB** | **~32** |

- **Lights hoạt động:** `1` Directional Light (Soft Shadows, 2048px, 4 cascades, `ShadowDistance = 50m`).
- **SRP Batcher:** Đang bật (`m_UseSRPBatcher: 1`), toàn bộ vật liệu nền dùng `URP/Lit` nên gom batch hiệu quả.

### 4.3. Ngân sách Hiệu năng Đề xuất cho M6 Environment (ENV-02 + ENV-03)
Mục tiêu: chạy mượt **2 client song song** trên máy **8GB RAM / iGPU hoặc GPU phổ thông** ở 60 FPS (1080p/720p):

| Hạng mục | Ngân sách Tối đa (Toàn cảnh `Arena_MVP`) | Phần bổ sung cho ENV-02 + ENV-03 | Quy tắc kiểm soát |
|---|---|---|---|
| **Triangles (Total)** | **≤ 95,000 tris** | **≤ 45,000 tris** (ENV-02: ≤ 15k; ENV-03: ≤ 30k) | Gộp mesh tĩnh theo biome (1 combined mesh / material) để giảm draw calls; tắt `ShadowCastingMode` cho mây, nền xa, cỏ và prop nhỏ. |
| **Draw Calls / SetPass** | **≤ 120 draw calls** / **≤ 40 SetPass** | **≤ +25 draw calls** / **≤ +12 SetPass** | Dùng chung material `URP/Lit` & `URP/Unlit` (tương thích SRP Batcher), ưu tiên vertex color hoặc palette texture nhỏ (`64²–256²`). |
| **Additional Lights** | **0** realtime additional lights | **0** | Không thêm Point/Spot light realtime; dùng emissive/ambient + Rim/Unlit cho điểm nhấn biome (đặc biệt Đảo 4 Volcanic Slate & Đảo 5 Golden Highland). |
| **Textures / RAM bổ sung** | **≤ 8 MB VRAM** cho Environment | **≤ 6 MB VRAM** | Chỉ dùng procedural/small stylized textures (`≤ 256×256`, `makeNoLongerReadable: true`), không dùng texture 4K/2K nặng. |
| **Dedicated Server Overhead** | **0 B / 0 ms** | **0 B / 0 ms** | 100% bọc trong `#if !UNITY_SERVER` + guard `GraphicsDeviceType.Null`. |

---

## 5. Bản thiết kế Kỹ thuật Đề xuất cho ENV-02 & ENV-03 (Chờ PO phê duyệt)

### 5.1. Kiến trúc Chung: `ArenaWorldEnvironment` (Client-only, Zero Server Overhead)
- **Vị trí code:** `Assets/_Project/Scripts/Client/Presentation/ArenaWorldEnvironment.cs` (assembly `SmallArena.Client`, hoặc kích hoạt từ một bootstrapper client-only gắn vào `ArenaTerrainSurface` trong `#if !UNITY_SERVER` để **không cần sửa whitelist scene** của `ArenaLayoutVerifier.cs` và giữ `PrefabInstance == 5`).
- **Tách pha sạch sẽ:**
  - `ArenaGlobalAtmosphere` (**ENV-02**): quản lý Skybox gradient stylized, Atmospheric Fog, Lighting/Ambient tuning (trên runtime copy, không phá scene YAML gốc), Void mist/cloud deck bên dưới `y = -12m..-35m`, và vành đai mây + đảo nền xa (`R = 95m..320m`).
  - `ArenaBiomeDecorator` (**ENV-03**): quản lý hệ thống prop trang trí procedural gộp mesh theo từng đảo (0..4), dùng API `ArenaTerrain.Islands[i]` (`Contains`, `HeightAt`, `NormalizedRadius`) và kiểm tra khoảng cách an toàn với `ArenaObstacles.Layout` + `SpawnPads`.
- **Vòng đời tài nguyên:** Mọi `Mesh`, `Material`, `Texture2D` sinh tại runtime được lưu trong danh sách sở hữu và hủy sạch trong `OnDestroy()` (đối xứng, không rò rỉ khi quay về `MainMenu`).

### 5.2. Kế hoạch `ENV-02` (`feat/m6-env-02-global-sky-and-void`)
1. **Stylized Sky & Atmosphere:**
   - Tạo shader/material Skybox gradient tươi sáng (xanh trời trên đỉnh → xanh pastel chân trời → ánh ấm gần mặt trời) đồng bộ với `Directional Light` (`50°, -30°`).
   - Bật Atmospheric Fog (`Linear`, bắt đầu `65m`, kết thúc `380m`) hòa quyện màu chân trời, che mượt biên thế giới mà không làm mờ 5 đảo chơi (`R ≤ 43m`).
   - Cân chỉnh `RenderSettings.ambientMode = AmbientMode.Trilight` với màu Sky/Equator/Ground tươi sáng để giảm bóng đen gắt trên nhân vật Bean.
2. **The Void & Cloud Sea (Bên dưới các đảo):**
   - Lớp mây/sương tầng thấp ở `y = -14m` và `y = -28m` (mesh gộp unlit/soft-alpha, `ShadowCastingMode.Off`, Layer `0`) tạo cảm giác đảo bay lơ lửng trên biển mây thay vì rơi vào khoảng trống đơn điệu.
   - Đám mây stylized low-poly trôi chậm quanh vành đai `R = 85m..220m`, `y = -10m..+35m` (1 mesh gộp hoặc ≤ 12 cụm di chuyển nhẹ trong `Update()` không cấp phát bộ nhớ).
3. **Distant Scenery (Cảnh quan nền xa):**
   - 6–8 đảo bay/cột đá silhouette thấp chi tiết ở vòng ngoài `R = 130m..300m` (1 mesh gộp duy nhất, `ShadowCastingMode.Off`, không Collider, hòa vào Fog).
4. **Kiểm thử ENV-02:**
   - PlayMode test xác nhận `WorldEnvironment` sinh đúng trên Client (graphical), có 0 Collider, Layer `0`, không chạm Layer `6 (Environment)`, dọn sạch tài nguyên khi unload scene, và không sinh visuals khi headless/server.

### 5.3. Kế hoạch `ENV-03` (`feat/m6-env-03-five-island-biomes`)
Tận dụng 5 submesh và API `ArenaTerrain.Islands[0..4]` để tạo bản sắc thị giác rõ ràng cho từng đảo mà vẫn giữ **100% độ tương phản nhân vật/vũ khí** (không che khuất tầm nhìn chiến đấu):

| Đảo | Chủ đề (`MatchStageRules`) | Prop rìa & Chi tiết đặc trưng (Gộp mesh, 0 Collider, Layer `0`) |
|---|---|---|
| **Đảo 1 (Center)** | **Đảo Tát — Undulating Meadow** | Cụm hoa dại nhỏ rực rỡ, đá cuội rìa đảo, cọc gỗ/cờ hiệu nhẹ quanh mép ngoài (`NormalizedRadius 0.80..0.94`). |
| **Đảo 2 (North)** | **Đảo Dép — Warm Sandstone** | Phiến đá sa thạch xếp tầng ven rìa, bụi cỏ khô vàng, cột đá nhỏ đánh dấu hai ngọn đồi (`TwinHills`). |
| **Đảo 3 (South)** | **Đảo Chổi — Autumn Grove** | Lá rụng/bụi cây sắc thu cam-vàng quanh vành miệng hố (`CraterBowl`), gốc cây/nấm trang trí rìa đảo. |
| **Đảo 4 (East)** | **Đảo Súng — Volcanic Slate** | Tinh thể/đá bazan góc cạnh ven rìa sống núi (`DiagonalRidge`), khe phát sáng emissive nhẹ (không dùng thêm Point Light). |
| **Đảo 5 (West)** | **Đảo Tổng Lực — Golden Highland** | Cột cờ/bệ đá cổ trang trí quanh mép bậc thang (`SteppedPlateau`), cỏ vàng cao nguyên tạo không khí vòng chung kết 2 phút. |

- **Quy tắc an toàn gameplay cho ENV-03:**
  - Mọi prop chỉ đặt khi `island.Contains(x, z, margin: 0.75)` và không đè lên `SpawnPads` (bán kính `≥ 2.0m`) hay `ArenaObstacles.Layout` (đệm `≥ 1.0m`).
  - Toàn bộ prop đặt trên Layer `0`, `ShadowCastingMode.Off` với prop nhỏ, và **0 Collider**.
  - Bảo toàn toàn bộ assertion hiện tại của `ArenaLayoutTests` (6 submeshes, 5 màu phân biệt, Đảo 0 `g > r && g > b`, `GrassTufts` hợp lệ).
