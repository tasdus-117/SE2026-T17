using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SmallArena.Client
{
    /// <summary>Global presentation preference, independent of room/gameplay state.</summary>
    [DisallowMultipleComponent]
    public sealed class ScreenDisplayController : MonoBehaviour
    {
        public event Action<bool> FullscreenRequested;
        public bool LastRequestedFullscreen { get; private set; }
        public Vector2Int LastRequestedResolution { get; private set; }
        public FullScreenMode LastRequestedMode { get; private set; }
        private Coroutine centering;
        public static Vector2Int WindowedResolutionFor(int width, int height)
        {
            width = Mathf.Max(1, width); height = Mathf.Max(1, height);
            return new Vector2Int(Mathf.Min(width, Mathf.Max(1280, Mathf.RoundToInt(width * .75f))),
                Mathf.Min(height, Mathf.Max(720, Mathf.RoundToInt(height * .75f))));
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            if (FindAnyObjectByType<ScreenDisplayController>() == null)
                new GameObject("_ScreenDisplay").AddComponent<ScreenDisplayController>();
        }
        private void Awake()
        {
            foreach (var other in FindObjectsByType<ScreenDisplayController>())
                if (other != this) { Destroy(gameObject); return; }
            DontDestroyOnLoad(gameObject);
            LastRequestedFullscreen = Screen.fullScreen;
        }
        private void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f11Key.wasPressedThisFrame) ToggleFullscreen();
        }
        public void ToggleFullscreen()
        {
            // Screen applies asynchronously; retain the last request so fast presses also alternate.
            LastRequestedFullscreen = !LastRequestedFullscreen;
            var nativeWidth = Mathf.Max(1, Display.main.systemWidth);
            var nativeHeight = Mathf.Max(1, Display.main.systemHeight);
            var available = new Vector2Int(nativeWidth, nativeHeight);
            var moveWindow = Application.platform == RuntimePlatform.WindowsPlayer && !Application.isBatchMode;
            if (moveWindow)
            {
                var display = Screen.mainWindowDisplayInfo;
                if (display.width > 0 && display.height > 0) { nativeWidth = display.width; nativeHeight = display.height; }
                var area = display.workArea;
                available = area.width > 0 && area.height > 0 ? new Vector2Int(area.width, area.height) : new Vector2Int(nativeWidth, nativeHeight);
            }
            RequestDisplay(LastRequestedFullscreen, LastRequestedFullscreen ? new Vector2Int(nativeWidth, nativeHeight)
                : WindowedResolutionFor(available.x, available.y));
        }
        public void RequestDisplay(bool fullscreen, Vector2Int resolution)
        {
            LastRequestedFullscreen = fullscreen;
            var width = Display.main.systemWidth; var height = Display.main.systemHeight;
            if (Application.platform == RuntimePlatform.WindowsPlayer && !Application.isBatchMode)
            {
                var display = Screen.mainWindowDisplayInfo;
                if (display.width > 0 && display.height > 0) { width = display.width; height = display.height; }
                if (!fullscreen && display.workArea.width > 0 && display.workArea.height > 0)
                { width = display.workArea.width; height = display.workArea.height; }
            }
            LastRequestedResolution = new Vector2Int(Mathf.Clamp(resolution.x, 1, Mathf.Max(1, width)),
                Mathf.Clamp(resolution.y, 1, Mathf.Max(1, height)));
            LastRequestedMode = LastRequestedFullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
            if (centering != null) { StopCoroutine(centering); centering = null; }
            Screen.SetResolution(LastRequestedResolution.x, LastRequestedResolution.y, LastRequestedMode);
            if (Application.platform == RuntimePlatform.WindowsPlayer && !Application.isBatchMode && !LastRequestedFullscreen)
                centering = StartCoroutine(CenterAfterResize());
            FullscreenRequested?.Invoke(LastRequestedFullscreen);
        }
        private IEnumerator CenterAfterResize()
        {
            yield return null;
            var deadline = Time.realtimeSinceStartupAsDouble + 2;
            while (Time.realtimeSinceStartupAsDouble < deadline && (Screen.fullScreenMode != FullScreenMode.Windowed
                || Screen.width != LastRequestedResolution.x || Screen.height != LastRequestedResolution.y)) yield return null;
            if (!LastRequestedFullscreen && Screen.fullScreenMode == FullScreenMode.Windowed)
            {
                var display = Screen.mainWindowDisplayInfo; var area = display.workArea;
                if (area.width > 0 && area.height > 0)
                    Screen.MoveMainWindowTo(in display, new Vector2Int(area.x + Mathf.Max(0, (area.width - Screen.width) / 2),
                        area.y + Mathf.Max(0, (area.height - Screen.height) / 2)));
            }
            centering = null;
        }
        private void OnDisable()
        { if (centering != null) { StopCoroutine(centering); centering = null; } }
    }
}
