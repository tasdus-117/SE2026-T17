using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Client-only radial speed-lines perimeter overlay for local sprinting.</summary>
    [DisallowMultipleComponent]
    public sealed class SprintSpeedFx : MonoBehaviour
    {
        public const int OverlaySortingOrder = 5;

        public float Intensity { get; private set; }
#if UNITY_SERVER
        public bool IsVisible => false;
        public int SortingOrder => -1;
        public bool HasRaycastTarget => false;

        public void SetSprinting(bool active, float dt) => Intensity = 0f;
        public void ResetImmediate() => Intensity = 0f;
#else
        private GameObject overlayRoot;
        private Canvas overlayCanvas;
        private RawImage overlayImage;
        private RectTransform overlayRect;
        private Texture2D speedTexture;
        private float pulsePhase;

        public bool IsVisible => overlayImage != null && overlayImage.enabled && Intensity > 0.001f;
        public int SortingOrder => overlayCanvas != null ? overlayCanvas.sortingOrder : -1;
        public bool HasRaycastTarget => overlayImage != null && overlayImage.raycastTarget;

        private void Awake() => EnsureOverlay();

        private void OnDisable() => ResetImmediate();

        private void EnsureOverlay()
        {
            if (overlayRoot != null) return;
            overlayRoot = new GameObject("SprintSpeedOverlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            overlayRoot.transform.SetParent(transform, false);
            overlayCanvas = overlayRoot.GetComponent<Canvas>();
            overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            overlayCanvas.sortingOrder = OverlaySortingOrder;
            var scaler = overlayRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            var imageObject = new GameObject("SpeedLines", typeof(RectTransform), typeof(RawImage));
            imageObject.transform.SetParent(overlayRoot.transform, false);
            overlayRect = imageObject.GetComponent<RectTransform>();
            overlayRect.anchorMin = Vector2.zero;
            overlayRect.anchorMax = Vector2.one;
            overlayRect.offsetMin = Vector2.zero;
            overlayRect.offsetMax = Vector2.zero;

            speedTexture = CreateSpeedLinesTexture();
            overlayImage = imageObject.GetComponent<RawImage>();
            overlayImage.texture = speedTexture;
            overlayImage.raycastTarget = false;
            overlayImage.color = new Color(1f, 1f, 1f, 0f);
            overlayImage.enabled = false;
        }

        public void SetSprinting(bool active, float dt)
        {
            if (overlayImage == null) EnsureOverlay();
            var rate = active ? 8f : 10f;
            Intensity = Mathf.MoveTowards(Intensity, active ? 1f : 0f, rate * Mathf.Max(0f, dt));
            if (Intensity <= 0.001f)
            {
                Intensity = 0f;
                if (overlayImage.enabled) overlayImage.enabled = false;
                overlayRect.localScale = Vector3.one;
                return;
            }

            pulsePhase += dt * 18f;
            if (pulsePhase > Mathf.PI * 200f) pulsePhase -= Mathf.PI * 200f;
            var flicker = 0.88f + 0.12f * Mathf.Sin(pulsePhase);
            overlayImage.enabled = true;
            overlayImage.color = new Color(0.95f, 0.98f, 1f, 0.48f * Intensity * flicker);
            var scale = 1.04f - 0.03f * Intensity + 0.012f * Mathf.Sin(pulsePhase * 1.3f);
            overlayRect.localScale = new Vector3(scale, scale, 1f);
        }

        public void ResetImmediate()
        {
            Intensity = 0f;
            pulsePhase = 0f;
            if (overlayImage != null)
            {
                overlayImage.color = new Color(1f, 1f, 1f, 0f);
                overlayImage.enabled = false;
            }
            if (overlayRect != null) overlayRect.localScale = Vector3.one;
        }

        private static Texture2D CreateSpeedLinesTexture()
        {
            const int size = 256;
            const float half = size * 0.5f;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                name = "SprintSpeedLinesTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                var ny = (y + 0.5f - half) / half;
                for (var x = 0; x < size; x++)
                {
                    var nx = (x + 0.5f - half) / half;
                    var dist = Mathf.Sqrt(nx * nx + ny * ny);
                    var angle = Mathf.Atan2(ny, nx);
                    // Crisp multi-frequency radial streaks confined to the outer screen perimeter.
                    var waveA = Mathf.Pow(Mathf.Max(0f, Mathf.Cos(angle * 36f)), 10f);
                    var waveB = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(angle * 54f + 0.9f)), 14f);
                    var streak = Mathf.Clamp01(waveA * 0.85f + waveB * 0.65f);
                    var innerRadius = 0.62f + 0.12f * Mathf.Sin(angle * 17f);
                    var radialFade = Mathf.InverseLerp(innerRadius, 1.05f, dist);
                    var edgeVignette = Mathf.InverseLerp(0.86f, 1.32f, dist) * 0.25f;
                    var alpha = Mathf.Clamp01(streak * radialFade + edgeVignette);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return tex;
        }

        private void OnDestroy()
        {
            if (speedTexture != null) { Destroy(speedTexture); speedTexture = null; }
            if (overlayRoot != null) { Destroy(overlayRoot); overlayRoot = null; }
        }
#endif
    }
}
