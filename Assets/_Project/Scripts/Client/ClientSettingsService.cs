using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmallArena.Client
{
    public enum ClientSetting { FieldOfView, LookSensitivity, MasterVolume, SfxVolume, UiVolume, MusicVolume }
    public enum ClientToggle { SprintFx, Nameplates, InvertY, VSync, ShowFps, ShowPing }

    /// <summary>Runtime presentation values. The shared service persists device and account scopes separately.</summary>
    public sealed partial class ClientSettingsService : IDisposable
    {
        public const float DefaultFov = 60f;
        public const float DefaultMusicVolume = 0.7f;
        private static ClientSettingsService shared;
        public static ClientSettingsService Shared => shared ?? (shared = new ClientSettingsService("SmallArena.UI.", true));
        private readonly string prefix;
        private readonly bool applyRuntime;
        private ScreenDisplayController display;
        public event Action Changed;
        public float FieldOfView { get; private set; }
        public float LookSensitivity { get; private set; }
        public float MasterVolume { get; private set; }
        public float SfxVolume { get; private set; }
        public float UiVolume { get; private set; }
        public float MusicVolume { get; private set; } = DefaultMusicVolume;
        public bool SprintFx { get; private set; }
        public bool Nameplates { get; private set; }
        public bool InvertY { get; private set; }
        public bool VSync { get; private set; }
        public bool ShowFps { get; private set; }
        public bool ShowPing { get; private set; }
        public bool Fullscreen { get; private set; }
        public Vector2Int Resolution { get; private set; }

        public ClientSettingsService(string preferencePrefix, bool applyToRuntime = false, string settingsRoot = null, ClientKeybindService bindings = null)
        {
            if (string.IsNullOrEmpty(preferencePrefix)) throw new ArgumentException(nameof(preferencePrefix));
            prefix = preferencePrefix; applyRuntime = applyToRuntime;
            if (applyRuntime || settingsRoot != null || preferencePrefix == "SmallArena.UI.")
            {
                var envRoot = settingsRoot == null ? Environment.GetEnvironmentVariable("SMALLARENA_SETTINGS_DIR") : null;
                root = settingsRoot ?? (!string.IsNullOrWhiteSpace(envRoot) ? envRoot : System.IO.Path.Combine(
                    SmallArena.Networking.ArenaNetworkManager.EditorFixture ? Application.temporaryCachePath : Application.persistentDataPath, "Settings"));
                keys = bindings ?? ClientKeybindService.Shared;
                keys.Changed += KeysChanged;
                ApplyAccount(new AccountValues());
                LoadDevice();
            }
            else
            {
                FieldOfView = Read("Fov", DefaultFov, 60, 100); LookSensitivity = Read("Sensitivity", 1, .2f, 3);
                MasterVolume = Read("Master", 1, 0, 1); SfxVolume = Read("Sfx", 1, 0, 1); UiVolume = Read("Ui", 1, 0, 1);
                MusicVolume = Read("Music", DefaultMusicVolume, 0, 1);
                SprintFx = Flag("SprintFx", true); Nameplates = Flag("Nameplates", true); InvertY = Flag("InvertY", false); VSync = Flag("VSync", true);
                ShowFps = Flag("ShowFps", false); ShowPing = Flag("ShowPing", false);
                Fullscreen = Flag("Fullscreen", Screen.fullScreen);
                var width = PlayerPrefs.GetInt(prefix + "Width", 1280);
                Resolution = width == 1600 ? new Vector2Int(1600, 900) : width == 1920 ? new Vector2Int(1920, 1080) : new Vector2Int(1280, 720);
            }
            if (applyRuntime)
            {
                ApplyAudioVideo(); SceneManager.sceneLoaded += SceneLoaded; Application.quitting += Dispose;
                BindDisplay();
                var args = Environment.GetCommandLineArgs();
                var explicitScreen = Array.Exists(args, a => a.StartsWith("-screen-", StringComparison.OrdinalIgnoreCase));
                if (explicitScreen) Fullscreen = Screen.fullScreen;
                // Explicit player CLI dimensions remain authoritative for fixtures and multi-window launches.
                if (ClientAccountRuntime.CanCreateAccountView && hasDevice
                    && !explicitScreen) ApplyDisplay();
            }
        }
        private float Read(string key, float fallback, float min, float max) => Clamp(PlayerPrefs.GetFloat(prefix + key, fallback), min, max, fallback);
        private bool Flag(string key, bool fallback) => PlayerPrefs.GetInt(prefix + key, fallback ? 1 : 0) != 0;
        private static float Clamp(float value, float min, float max, float fallback)
            => float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp(value, min, max);
        public void SetFloat(ClientSetting setting, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return;
            var isDevice = setting == ClientSetting.MusicVolume;
            if (!isDevice && IsAccountCacheLocked) return;
            var clamped = setting switch
            {
                ClientSetting.FieldOfView => Clamp(value, 60, 100, DefaultFov),
                ClientSetting.LookSensitivity => Clamp(value, .2f, 3, 1),
                ClientSetting.MasterVolume => Clamp(value, 0, 1, 1),
                ClientSetting.SfxVolume => Clamp(value, 0, 1, 1),
                ClientSetting.UiVolume => Clamp(value, 0, 1, 1),
                ClientSetting.MusicVolume => Clamp(value, 0, 1, DefaultMusicVolume),
                _ => throw new ArgumentOutOfRangeException(nameof(setting))
            };
            switch (setting)
            {
                case ClientSetting.FieldOfView: if (FieldOfView == clamped) return; FieldOfView = clamped; break;
                case ClientSetting.LookSensitivity: if (LookSensitivity == clamped) return; LookSensitivity = clamped; break;
                case ClientSetting.MasterVolume: if (MasterVolume == clamped) return; MasterVolume = clamped; break;
                case ClientSetting.SfxVolume: if (SfxVolume == clamped) return; SfxVolume = clamped; break;
                case ClientSetting.UiVolume: if (UiVolume == clamped) return; UiVolume = clamped; break;
                case ClientSetting.MusicVolume: if (MusicVolume == clamped) return; MusicVolume = clamped; deviceDirtyMask |= DeviceMusicBit; break;
            }
            SaveAndApply(isDevice);
        }
        public void SetToggle(ClientToggle setting, bool value)
        {
            var isDevice = setting == ClientToggle.VSync;
            if (!isDevice && IsAccountCacheLocked) return;
            switch (setting)
            {
                case ClientToggle.SprintFx: if (SprintFx == value) return; SprintFx = value; break;
                case ClientToggle.Nameplates: if (Nameplates == value) return; Nameplates = value; break;
                case ClientToggle.InvertY: if (InvertY == value) return; InvertY = value; break;
                case ClientToggle.VSync: if (VSync == value) return; VSync = value; deviceDirtyMask |= DeviceVSyncBit; break;
                case ClientToggle.ShowFps: if (ShowFps == value) return; ShowFps = value; break;
                case ClientToggle.ShowPing: if (ShowPing == value) return; ShowPing = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(setting));
            }
            SaveAndApply(isDevice);
        }
        public void SetDisplay(bool fullscreen, Vector2Int resolution)
        {
            var targetRes = resolution == new Vector2Int(1600, 900) || resolution == new Vector2Int(1920, 1080) ? resolution : new Vector2Int(1280, 720);
            if (Fullscreen == fullscreen && Resolution == targetRes) return;
            if (Fullscreen != fullscreen) { Fullscreen = fullscreen; deviceDirtyMask |= DeviceFullscreenBit; }
            if (Resolution != targetRes) { Resolution = targetRes; deviceDirtyMask |= DeviceWidthBit; }
            SaveAndApply(true); if (applyRuntime) ApplyDisplay();
        }
        public void ResetDefaults()
        {
            if (root != null) { ResetScope(false); return; }
            FieldOfView = DefaultFov; LookSensitivity = MasterVolume = SfxVolume = UiVolume = 1; MusicVolume = DefaultMusicVolume;
            SprintFx = Nameplates = VSync = Fullscreen = true; InvertY = ShowFps = ShowPing = false; Resolution = new Vector2Int(1280, 720);
            SaveAndApply(true); if (applyRuntime) ApplyDisplay(); Flush();
        }
        public void ResetScope(bool device)
        {
            if (device)
            {
                VSync = true; MusicVolume = DefaultMusicVolume; Fullscreen = true; Resolution = new Vector2Int(1280, 720);
                deviceDirtyMask |= DeviceAllBits;
                SaveAndApply(true);
                if (applyRuntime) ApplyDisplay();
            }
            else
            {
                if (IsAccountCacheLocked) return;
                if (profile != null && !string.IsNullOrEmpty(profile.conflict)) { profile.conflict = ""; localDirty = true; }
                ApplyAccount(new AccountValues());
                SaveAndApply();
            }
            Flush();
        }
        private void SaveAndApply(bool device = false)
        {
            if (root != null)
            {
                if (device)
                {
                    deviceDirty = true;
                    SaveDevice();
                }
                else
                {
                    RecordEdits();
                    // Persist the edit journal immediately before the cloud debounce.
                    if (!SaveAccountLocal()) ScheduleAccountRecovery();
                    else Schedule();
                }
                if (applyRuntime) ApplyAudioVideo();
                Changed?.Invoke(); return;
            }
            PlayerPrefs.SetFloat(prefix + "Fov", FieldOfView); PlayerPrefs.SetFloat(prefix + "Sensitivity", LookSensitivity);
            PlayerPrefs.SetFloat(prefix + "Master", MasterVolume); PlayerPrefs.SetFloat(prefix + "Sfx", SfxVolume);
            PlayerPrefs.SetFloat(prefix + "Ui", UiVolume); PlayerPrefs.SetFloat(prefix + "Music", MusicVolume);
            PlayerPrefs.SetInt(prefix + "SprintFx", SprintFx ? 1 : 0); PlayerPrefs.SetInt(prefix + "Nameplates", Nameplates ? 1 : 0);
            PlayerPrefs.SetInt(prefix + "InvertY", InvertY ? 1 : 0); PlayerPrefs.SetInt(prefix + "VSync", VSync ? 1 : 0);
            PlayerPrefs.SetInt(prefix + "ShowFps", ShowFps ? 1 : 0); PlayerPrefs.SetInt(prefix + "ShowPing", ShowPing ? 1 : 0);
            PlayerPrefs.SetInt(prefix + "Fullscreen", Fullscreen ? 1 : 0); PlayerPrefs.SetInt(prefix + "Width", Resolution.x);
            if (applyRuntime) ApplyAudioVideo(); Changed?.Invoke();
        }
        private void ApplyAudioVideo() { AudioListener.volume = MasterVolume; QualitySettings.vSyncCount = VSync ? 1 : 0; }
        private void BindDisplay()
        {
            if (display != null) return;
            display = UnityEngine.Object.FindAnyObjectByType<ScreenDisplayController>();
            if (display != null) display.FullscreenRequested += DisplayChanged;
        }
        private void ApplyDisplay() { BindDisplay(); display?.RequestDisplay(Fullscreen, Resolution); }
        private void DisplayChanged(bool fullscreen) { if (Fullscreen == fullscreen) return; Fullscreen = fullscreen; deviceDirtyMask |= DeviceFullscreenBit; SaveAndApply(true); }
        private void SceneLoaded(Scene scene, LoadSceneMode mode) { BindDisplay(); BindAudioSources(); }
        private void BindAudioSources()
        {
            foreach (var source in UnityEngine.Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include))
                if (source.GetComponent<ClientAudioChannel>() == null) source.gameObject.AddComponent<ClientAudioChannel>();
        }
        public void Flush()
        {
            if (root == null) { PlayerPrefs.Save(); return; }
            if (deviceDirty || deviceNeedsRead) SaveDevice();
            if (IsAccountCacheLocked && auth != null) { Activate(auth); return; }
            if (!SaveAccountLocal()) { ScheduleAccountRecovery(); return; }
            if (profile != null && (profile.pending != 0 || needsRead)) Retry();
            else if (profile != null && !localDirty && SyncStatus == "Sync failed" && !string.IsNullOrEmpty(profile.confirmed?.settings?.keys?[0]))
                Status(string.IsNullOrEmpty(profile.conflict) ? "Synced" : "Keybind conflict", profile.conflict);
        }
        public void Dispose()
        {
            disposed = true;
            deviceRetry?.Cancel(); deviceRetry = null;
            if (applyRuntime)
            {
                SceneManager.sceneLoaded -= SceneLoaded; Application.quitting -= Dispose;
                if (display != null) display.FullscreenRequested -= DisplayChanged;
            }
            if (root != null)
            {
                keys.Changed -= KeysChanged;
                if (deviceDirty) SaveDevice();
                Detach();
            }
            else Flush();
            if (ReferenceEquals(shared, this)) shared = null;
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatic() { shared?.Dispose(); shared = null; }
    }
}
