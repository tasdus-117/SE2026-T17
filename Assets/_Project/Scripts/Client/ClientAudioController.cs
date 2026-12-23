using System;
using System.Collections.Generic;
using Mirror;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UiButton = UnityEngine.UI.Button;
using UtkButton = UnityEngine.UIElements.Button;

namespace SmallArena.Client
{
    public enum BgmTrack { None, Menu, Lobby, ArenaMain, ArenaFinale }

    public enum AudioCue
    {
        UiClick,
        Slap,
        SlipperThrow,
        BroomSwing,
        FishGunShot,
        Hit,
        Pickup,
        CountdownTick,
        FallKo,
        MatchStart,
        Victory,
        Defeat,
        SlapHit,
        SlipperHit,
        BroomButtHit,
        Hurt
    }

    /// <summary>Runtime DontDestroyOnLoad audio coordinator: BGM crossfade/ducking/tension, stingers, and core SFX.</summary>
    public sealed class ClientAudioController : MonoBehaviour
    {
        public const float CrossfadeSeconds = 0.8f;
        public const float BgmMaxGain = 0.65f;
        public const float DefaultAuthMenuMusicVolume = 0.5f;
        public const float DuckVolumeMultiplier = 0.5f;
        public const float TensionPitchMultiplier = 1.06f;
        public const double TensionClockThresholdSeconds = 10.0;

        public static bool CanRunRuntimeAudio(bool isBatchMode, GraphicsDeviceType graphicsDeviceType, bool isDedicatedServer)
        {
#if UNITY_SERVER
            return false;
#else
            return !isBatchMode && graphicsDeviceType != GraphicsDeviceType.Null && !isDedicatedServer;
#endif
        }

        public static BgmTrack ResolveBgmTrack(string sceneName, bool lobbyOrHubVisible, bool hasMatchState, int stageIndex, int stageCount)
        {
            if (string.Equals(sceneName, "AuthMenu", StringComparison.Ordinal)) return BgmTrack.Menu;
            if (string.Equals(sceneName, "MainMenu", StringComparison.Ordinal))
                return lobbyOrHubVisible ? BgmTrack.Lobby : BgmTrack.Menu;
            if (string.Equals(sceneName, "Arena_MVP", StringComparison.Ordinal))
            {
                var finaleIndex = stageCount >= MatchStageRules.TotalStages ? stageCount - 1 : MatchStageRules.TotalStages - 1;
                return hasMatchState && stageIndex >= finaleIndex ? BgmTrack.ArenaFinale : BgmTrack.ArenaMain;
            }
            return BgmTrack.None;
        }

        public static float ResolveDuckMultiplier(bool pauseOrSettingsOpen, bool resultVisible)
            => pauseOrSettingsOpen || resultVisible ? DuckVolumeMultiplier : 1f;

        public static float ResolveTensionPitch(MatchLifecyclePhase phase, double displayClock)
            => phase == MatchLifecyclePhase.InProgress && displayClock > 0.0 && displayClock <= TensionClockThresholdSeconds
                ? TensionPitchMultiplier
                : 1f;

        public static AudioCue ResolveAttackCue(AttackExecutedEvent attack)
        {
            if (attack.IsThrow) return AudioCue.SlipperThrow;
            if (attack.Weapon == WeaponMode.Ranged || attack.Kind == WeaponKind.FishGun) return AudioCue.FishGunShot;
            if (attack.Kind == WeaponKind.Broom) return AudioCue.BroomSwing;
            return AudioCue.Slap;
        }

        public static AudioCue ResolveImpactCue(AttackExecutedEvent impact)
        {
            if (impact.IsThrow || impact.Kind == WeaponKind.Slipper) return AudioCue.SlipperHit;
            if (impact.Kind == WeaponKind.Broom && impact.HitZone == HitZone.Butt) return AudioCue.BroomButtHit;
            if (impact.Kind == WeaponKind.Unarmed) return AudioCue.SlapHit;
            return AudioCue.Hit;
        }

        public static string ResourcePathFor(BgmTrack track)
        {
            switch (track)
            {
                case BgmTrack.Menu: return "Audio/Music/bgm_menu";
                case BgmTrack.Lobby: return "Audio/Music/bgm_lobby";
                case BgmTrack.ArenaMain: return "Audio/Music/bgm_arena_main";
                case BgmTrack.ArenaFinale: return "Audio/Music/bgm_arena_finale";
                default: return null;
            }
        }

        public static string ResourcePathFor(AudioCue cue)
        {
            switch (cue)
            {
                case AudioCue.UiClick: return "Audio/Sfx/sfx_ui_click";
                case AudioCue.Slap: return "Audio/Sfx/sfx_slap";
                case AudioCue.SlipperThrow: return "Audio/Sfx/sfx_slipper_throw";
                case AudioCue.BroomSwing: return "Audio/Sfx/sfx_broom_swing";
                case AudioCue.FishGunShot: return "Audio/Sfx/sfx_fishgun_shot";
                case AudioCue.Hit: return "Audio/Sfx/sfx_hit";
                case AudioCue.SlapHit: return "Audio/Sfx/sfx_slap_hit";
                case AudioCue.SlipperHit: return "Audio/Sfx/sfx_slipper_hit";
                case AudioCue.BroomButtHit: return "Audio/Sfx/sfx_broom_butt_hit";
                case AudioCue.Hurt: return "Audio/Sfx/sfx_hurt";
                case AudioCue.Pickup: return "Audio/Sfx/sfx_pickup";
                case AudioCue.CountdownTick: return "Audio/Sfx/sfx_countdown_tick";
                case AudioCue.FallKo: return "Audio/Sfx/sfx_fall_ko";
                case AudioCue.MatchStart: return "Audio/Sfx/stinger_match_start";
                case AudioCue.Victory: return "Audio/Sfx/stinger_victory";
                case AudioCue.Defeat: return "Audio/Sfx/stinger_defeat";
                default: return null;
            }
        }

#if UNITY_SERVER
        public static ClientAudioController Instance => null;
        public static void PlayUiClick() { }
        public static void PlayCue(AudioCue cue) { }
        public static void RegisterButton(UiButton button) { }
        public static void RegisterDocument(UIDocument document) { }
        public static void UnregisterDocument(UIDocument document) { }
        public static float? AuthMenuMusicVolume { get; private set; }
        public static void SetAuthMenuMusicVolume(float? volume) { }
        public static void SetAuthMenuMusicVolume(float? volume, object owner) { }
        public static void ClearAuthMenuMusicVolume(object owner) { }
#else
        private struct EventStamp
        {
            public int SourceId;
            public uint ShooterNetId;
            public ulong Sequence;
            public bool IsImpact;
        }

        private readonly struct OfflineBotBinding
        {
            public readonly ICombatPresentationSource Source;
            public readonly Action<AttackExecutedEvent> OnAttack;
            public readonly Action<AttackExecutedEvent> OnImpact;

            public OfflineBotBinding(ICombatPresentationSource source, Action<AttackExecutedEvent> onAttack, Action<AttackExecutedEvent> onImpact)
            {
                Source = source;
                OnAttack = onAttack;
                OnImpact = onImpact;
            }
        }

        private static ClientAudioController instance;
        private static readonly Dictionary<BgmTrack, AudioClip> BgmClips = new Dictionary<BgmTrack, AudioClip>(4);
        private static readonly Dictionary<AudioCue, AudioClip> CueClips = new Dictionary<AudioCue, AudioClip>(16);

        private readonly AudioSource[] bgmSources = new AudioSource[2];
        private readonly ClientAudioChannel[] bgmChannels = new ClientAudioChannel[2];
        private readonly float[] slotWeights = new float[2];
        private readonly float[] lastAppliedVolume = { -1f, -1f };
        private readonly EventStamp[] recentEvents = new EventStamp[16];
        private readonly HashSet<UiButton> hookedButtons = new HashSet<UiButton>();
        private readonly HashSet<VisualElement> hookedRoots = new HashSet<VisualElement>();
        private readonly List<OfflineBotBinding> offlineBotCombats = new List<OfflineBotBinding>(4);

        private AudioListener fallbackListener;
        private AudioSource sfxSource;
        private AudioSource uiSource;
        private int activeSlot;
        private int recentEventCursor;
        private int nextOfflineSourceId;
        private int localCombatSourceId;
        private int lastHitSourceId;
        private BgmTrack currentTrack = BgmTrack.None;
        private float duckCurrent = 1f;
        private float pitchCurrent = 1f;
        private double lastUiClickAt;
        private double lastHitAt;
        private double lastHurtAt;
        private bool pendingUiBind;

        private string cachedSceneName = "";
        private LobbyRoomView lobbyView;
        private MultiplayerHubView hubView;
        private MainMenuController mainMenu;
        private SettingsOverlayView menuSettings;
        private MatchLifecycleHudView lifecycleHud;
        private InGameMenuController inGameMenu;
        private MatchResultHudView matchResultHud;
        private ICombatPresentationSource localCombat;
        private NetworkHealth localHealth;

        private MatchLifecyclePhase lastPhase = (MatchLifecyclePhase)255;
        private int lastStageIndex = -1;
        private int lastCountdownSec = -1;
        private string lastObservedSession;
        private string lastFeedSession;
        private bool hasLastFeedEntry;
        private double lastFeedServerTime;
        private string lastFeedVictimId;
        private string lastFeedAttackerId;
        private string endedStingerSession = "";
        private bool hasWeaponSnapshot;
        private bool lastHasWeapon;
        private WeaponKind lastEquippedKind = WeaponKind.Unarmed;

        public static ClientAudioController Instance => instance;
        public bool FallbackAudioListenerEnabled => fallbackListener != null && fallbackListener.enabled;
        public int HookedButtonCount => hookedButtons.Count;
        public int HookedDocumentCount => hookedRoots.Count;
        public event Action<AudioCue> CuePlayed;
        public void BindCombatSource(ICombatPresentationSource source) => BindLocalCombat(source, null);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatic()
        {
            instance = null;
            BgmClips.Clear();
            CueClips.Clear();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (instance != null) return;
            var dedicated = ArenaLaunchOptions.ReadProcessOptions().DedicatedServer.Enabled;
            if (!CanRunRuntimeAudio(Application.isBatchMode, SystemInfo.graphicsDeviceType, dedicated)
                || !ClientAccountRuntime.CanCreateAccountView) return;

            var host = new GameObject("ClientAudioController");
            DontDestroyOnLoad(host);
            instance = host.AddComponent<ClientAudioController>();
        }

        public static void PlayUiClick()
        {
            if (instance != null) instance.PlayUiClickInternal();
        }

        public static void PlayCue(AudioCue cue)
        {
            if (instance != null) instance.PlayCueInternal(cue);
        }

        public static void RegisterButton(UiButton button)
        {
            if (instance != null) instance.BindButton(button);
        }

        public static void RegisterDocument(UIDocument document)
        {
            if (instance != null) instance.BindDocument(document);
        }

        public static void UnregisterDocument(UIDocument document)
        {
            if (instance != null) instance.UnbindDocument(document);
        }

        private void Awake()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            instance = this;
            fallbackListener = gameObject.AddComponent<AudioListener>();
            fallbackListener.enabled = false;
            var settings = ClientSettingsService.Shared;
            for (var i = 0; i < 2; i++)
            {
                var child = new GameObject("BgmSlot_" + i);
                child.transform.SetParent(transform, false);
                var src = child.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = true;
                src.spatialBlend = 0f;
                src.volume = 0f;
                var ch = child.AddComponent<ClientAudioChannel>();
                ch.Bind(settings, AudioChannelKind.Music);
                ch.SetAuthoredVolume(0f);
                bgmSources[i] = src;
                bgmChannels[i] = ch;
            }
            sfxSource = CreateOneShotSource("SfxSource", settings, AudioChannelKind.Sfx);
            uiSource = CreateOneShotSource("UiSource", settings, AudioChannelKind.Ui);
        }

        private AudioSource CreateOneShotSource(string childName, ClientSettingsService settings, AudioChannelKind kind)
        {
            var child = new GameObject(childName);
            child.transform.SetParent(transform, false);
            var src = child.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = false;
            src.spatialBlend = 0f;
            src.volume = 1f;
            var ch = child.AddComponent<ClientAudioChannel>();
            ch.Bind(settings, kind);
            return src;
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            NetworkPlayer.OnLocalPlayerSpawned += OnLocalPlayerSpawned;
            NetworkPlayer.OnLocalPlayerDespawned += OnLocalPlayerDespawned;
            MatchHudRegistry.OfflineChanged += OnOfflineMatchChanged;
            NetworkCombat.AttackObserved += OnNetworkAttackObserved;
            NetworkCombat.ImpactObserved += OnNetworkImpactObserved;
            BindScene(SceneManager.GetActiveScene());
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            NetworkPlayer.OnLocalPlayerSpawned -= OnLocalPlayerSpawned;
            NetworkPlayer.OnLocalPlayerDespawned -= OnLocalPlayerDespawned;
            MatchHudRegistry.OfflineChanged -= OnOfflineMatchChanged;
            NetworkCombat.AttackObserved -= OnNetworkAttackObserved;
            NetworkCombat.ImpactObserved -= OnNetworkImpactObserved;
            UnbindLocalCombat();
            UnhookUiClicks();
            ClearRecentEvents();
            if (fallbackListener != null) fallbackListener.enabled = false;
        }

        private void OnDestroy()
        {
            UnbindLocalCombat();
            UnhookUiClicks();
            if (fallbackListener != null) fallbackListener.enabled = false;
            if (instance == this) instance = null;
        }

        public void SyncFallbackAudioListener()
        {
            if (fallbackListener == null) return;
            if (!isActiveAndEnabled) { fallbackListener.enabled = false; return; }
            var hasOtherActive = false;
            var listeners = FindObjectsByType<AudioListener>();
            for (var i = 0; i < listeners.Length; i++)
            {
                var listener = listeners[i];
                if (listener != null && listener != fallbackListener && listener.isActiveAndEnabled)
                {
                    hasOtherActive = true;
                    break;
                }
            }
            fallbackListener.enabled = !hasOtherActive;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => BindScene(scene);

        private static object authMenuMusicOwner;
        public static float? AuthMenuMusicVolume { get; private set; }

        public static void SetAuthMenuMusicVolume(float? volume) => SetAuthMenuMusicVolume(volume, null);

        public static void SetAuthMenuMusicVolume(float? volume, object owner)
        {
            if (volume.HasValue && SceneManager.GetActiveScene().name != "AuthMenu") return;
            AuthMenuMusicVolume = volume;
            authMenuMusicOwner = volume.HasValue ? owner : null;
            if (instance == null) return;
            foreach (var channel in instance.bgmChannels)
                if (channel != null) channel.SetMusicOverride(volume);
        }

        public static void ClearAuthMenuMusicVolume(object owner)
        {
            if (owner != null && authMenuMusicOwner != null && !ReferenceEquals(authMenuMusicOwner, owner)) return;
            SetAuthMenuMusicVolume(null, null);
        }

        private void BindScene(Scene scene)
        {
            UnhookUiClicks();
            UnbindLocalCombat();

            cachedSceneName = scene.name ?? "";
            SetAuthMenuMusicVolume(cachedSceneName == "AuthMenu" ? DefaultAuthMenuMusicVolume : (float?)null);
            lobbyView = null;
            hubView = null;
            mainMenu = null;
            menuSettings = null;
            lifecycleHud = null;
            inGameMenu = null;
            matchResultHud = null;

            lastPhase = (MatchLifecyclePhase)255;
            lastStageIndex = -1;
            lastCountdownSec = -1;
            lastObservedSession = null;
            lastFeedSession = null;
            ClearFeedCursor();
            ClearRecentEvents();
            endedStingerSession = "";
            hasWeaponSnapshot = false;
            lastHasWeapon = false;
            lastEquippedKind = WeaponKind.Unarmed;
            pitchCurrent = 1f;
            ApplyBgmPitch(1f);

            if (string.Equals(cachedSceneName, "MainMenu", StringComparison.Ordinal))
            {
                lobbyView = FindAnyObjectByType<LobbyRoomView>();
                hubView = FindAnyObjectByType<MultiplayerHubView>();
                mainMenu = FindAnyObjectByType<MainMenuController>();
            }
            else if (string.Equals(cachedSceneName, "Arena_MVP", StringComparison.Ordinal))
            {
                lifecycleHud = FindAnyObjectByType<MatchLifecycleHudView>();
                inGameMenu = FindAnyObjectByType<InGameMenuController>();
                matchResultHud = FindAnyObjectByType<MatchResultHudView>();
                TryBindLocalCombat();
                if (!NetworkClient.active && !NetworkServer.active) RefreshOfflineBotCombats();
            }

            SyncFallbackAudioListener();
            // Defer button binding by one Update so runtime-built menus finish Awake/Start first.
            pendingUiBind = true;
        }

        private void OnLocalPlayerSpawned(NetworkPlayer player)
        {
            if (player == null || !player.isLocalPlayer) return;
            BindLocalCombat(player.GetComponent<NetworkCombat>(), player.GetComponent<NetworkHealth>());
        }

        private void OnLocalPlayerDespawned(NetworkPlayer player)
        {
            if (player != null && localHealth != null && player.gameObject == localHealth.gameObject)
                UnbindLocalCombat();
        }

        private void OnOfflineMatchChanged()
        {
            if (NetworkClient.active || NetworkServer.active) return;
            if (MatchHudRegistry.OfflineState == null)
            {
                UnbindOfflineBotCombats();
                return;
            }
            TryBindLocalCombat();
            RefreshOfflineBotCombats();
        }

        private void TryBindLocalCombat()
        {
            if (NetworkClient.localPlayer != null)
            {
                BindLocalCombat(NetworkClient.localPlayer.GetComponent<NetworkCombat>(),
                    NetworkClient.localPlayer.GetComponent<NetworkHealth>());
                return;
            }
            if (NetworkClient.active || NetworkServer.active) return;

            var playerInput = FindAnyObjectByType<SmallArena.Input.PlayerInputHandler>();
            if (playerInput != null && playerInput.TryGetComponent<ICombatPresentationSource>(out var offlineCombat))
                BindLocalCombat(offlineCombat, null);
        }

        private void BindLocalCombat(ICombatPresentationSource combat, NetworkHealth health)
        {
            if (ReferenceEquals(localCombat, combat) && ReferenceEquals(localHealth, health)) return;
            UnbindLocalCombat();
            localCombat = combat;
            localHealth = health;
            localCombatSourceId = combat == null || combat is NetworkCombat ? 0 : ++nextOfflineSourceId;
            if (localCombat != null)
            {
                localCombat.AttackExecuted += OnLocalAttackExecuted;
                localCombat.ImpactConfirmed += OnLocalImpactConfirmed;
                hasWeaponSnapshot = true;
                lastHasWeapon = localCombat.HasEquippedWeapon;
                lastEquippedKind = localCombat.EquippedKind;
            }
        }

        private void UnbindLocalCombat()
        {
            if (localCombat != null)
            {
                localCombat.AttackExecuted -= OnLocalAttackExecuted;
                localCombat.ImpactConfirmed -= OnLocalImpactConfirmed;
            }
            localCombat = null;
            localHealth = null;
            localCombatSourceId = 0;
            hasWeaponSnapshot = false;
            UnbindOfflineBotCombats();
            ClearRecentEvents();
        }

        private void RefreshOfflineBotCombats()
        {
            if (NetworkClient.active || NetworkServer.active)
            {
                UnbindOfflineBotCombats();
                return;
            }
            for (var i = offlineBotCombats.Count - 1; i >= 0; i--)
            {
                var binding = offlineBotCombats[i];
                if (binding.Source == null || ReferenceEquals(binding.Source, localCombat)
                    || (binding.Source is UnityEngine.Object obj && obj == null))
                {
                    if (binding.Source != null)
                    {
                        binding.Source.AttackExecuted -= binding.OnAttack;
                        binding.Source.ImpactConfirmed -= binding.OnImpact;
                    }
                    offlineBotCombats.RemoveAt(i);
                }
            }
            var behaviours = FindObjectsByType<MonoBehaviour>();
            for (var i = 0; i < behaviours.Length; i++)
            {
                var behaviour = behaviours[i];
                if (behaviour == null || behaviour is NetworkCombat || !(behaviour is ICombatPresentationSource source)) continue;
                if (ReferenceEquals(source, localCombat)) continue;
                var alreadyBound = false;
                for (var j = 0; j < offlineBotCombats.Count; j++)
                {
                    if (ReferenceEquals(offlineBotCombats[j].Source, source)) { alreadyBound = true; break; }
                }
                if (alreadyBound) continue;

                var sourceId = ++nextOfflineSourceId;
                Action<AttackExecutedEvent> onAttack = ev => HandleAttackEvent(ev, sourceId);
                Action<AttackExecutedEvent> onImpact = ev => HandleImpactEvent(ev, sourceId);
                source.AttackExecuted += onAttack;
                source.ImpactConfirmed += onImpact;
                offlineBotCombats.Add(new OfflineBotBinding(source, onAttack, onImpact));
            }
        }

        private void UnbindOfflineBotCombats()
        {
            for (var i = 0; i < offlineBotCombats.Count; i++)
            {
                var binding = offlineBotCombats[i];
                if (binding.Source == null) continue;
                binding.Source.AttackExecuted -= binding.OnAttack;
                binding.Source.ImpactConfirmed -= binding.OnImpact;
            }
            offlineBotCombats.Clear();
        }

        private void Update()
        {
            if (pendingUiBind)
            {
                pendingUiBind = false;
                HookUiClicks();
                SyncFallbackAudioListener();
            }

            if (localCombat == null && string.Equals(cachedSceneName, "Arena_MVP", StringComparison.Ordinal))
                TryBindLocalCombat();

            var matchState = lifecycleHud != null ? lifecycleHud.ActiveState : MatchHudRegistry.OfflineState;
            var hasMatch = matchState != null && matchState.IsLocalBound;

            var lobbyOrHub = (lobbyView != null && (lobbyView.RoomVisible || lobbyView.ConnectionVisible))
                || (hubView != null && hubView.Visible);
            var desiredTrack = ResolveBgmTrack(cachedSceneName, lobbyOrHub, hasMatch,
                hasMatch ? matchState.StageIndex : 0,
                hasMatch ? matchState.StageCount : MatchStageRules.TotalStages);
            if (desiredTrack != currentTrack) BeginCrossfade(desiredTrack);

            if (mainMenu != null && menuSettings == null)
                mainMenu.TryGetComponent(out menuSettings);

            var pauseOrSettings = (inGameMenu != null && (inGameMenu.IsPaused || inGameMenu.IsSettingsOpen))
                || (menuSettings != null && menuSettings.IsVisible);
            var resultVisible = (matchResultHud != null && matchResultHud.IsVisible)
                || (inGameMenu != null && inGameMenu.CompetitiveResultVisible);

            var dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            UpdateBgmCrossfadeAndDuck(dt, ResolveDuckMultiplier(pauseOrSettings, resultVisible));

            if (hasMatch) ObserveMatchState(matchState, dt);
            else if (!Mathf.Approximately(pitchCurrent, 1f)) { pitchCurrent = 1f; ApplyBgmPitch(1f); }

            ObserveLocalPickup(hasMatch ? matchState : null);
        }

        private void BeginCrossfade(BgmTrack next)
        {
            currentTrack = next;
            var incoming = 1 - activeSlot;
            activeSlot = incoming;

            var clip = LoadBgmClip(next);
            var source = bgmSources[incoming];
            source.Stop();
            source.clip = clip;
            source.pitch = 1f;
            slotWeights[incoming] = 0f;
            if (clip != null) source.Play();
        }

        private void UpdateBgmCrossfadeAndDuck(float dt, float targetDuck)
        {
            duckCurrent = Mathf.MoveTowards(duckCurrent, targetDuck, dt * 4f);
            var step = CrossfadeSeconds > 0f ? dt / CrossfadeSeconds : 1f;

            for (var i = 0; i < 2; i++)
            {
                var targetWeight = i == activeSlot && currentTrack != BgmTrack.None && bgmSources[i].clip != null ? 1f : 0f;
                slotWeights[i] = Mathf.MoveTowards(slotWeights[i], targetWeight, step);
                if (i != activeSlot && slotWeights[i] <= 0.0001f && bgmSources[i].isPlaying)
                    bgmSources[i].Stop();

                var desiredVol = slotWeights[i] * duckCurrent * BgmMaxGain;
                if (Mathf.Abs(desiredVol - lastAppliedVolume[i]) > 0.0005f)
                {
                    lastAppliedVolume[i] = desiredVol;
                    bgmChannels[i].SetAuthoredVolume(desiredVol);
                }
            }
        }

        private void ObserveMatchState(IMatchHudState state, float dt)
        {
            var session = state.SessionId ?? "";
            if (!string.Equals(lastObservedSession, session, StringComparison.Ordinal))
            {
                if (lastObservedSession != null) ClearRecentEvents();
                lastObservedSession = session;
            }

            var phase = state.Phase;
            var stage = state.StageIndex;
            var stageOrPhaseChanged = stage != lastStageIndex || phase != lastPhase;

            // Reset tension pitch immediately on any stage or phase transition.
            if (stageOrPhaseChanged)
            {
                pitchCurrent = 1f;
                ApplyBgmPitch(1f);
                if (stage != lastStageIndex) lastCountdownSec = -1;
            }
            else
            {
                var targetPitch = ResolveTensionPitch(phase, state.DisplayClock);
                var nextPitch = targetPitch > 1f
                    ? Mathf.MoveTowards(pitchCurrent, targetPitch, dt * 0.25f)
                    : Mathf.MoveTowards(pitchCurrent, 1f, dt * 2f);
                if (Mathf.Abs(nextPitch - pitchCurrent) > 0.0005f)
                {
                    pitchCurrent = nextPitch;
                    ApplyBgmPitch(pitchCurrent);
                }
            }

            if (phase == MatchLifecyclePhase.Countdown)
            {
                // Tick on the final 3 seconds (3, 2, 1) for both 3s online countdown and 10s island prep.
                var sec = (int)Math.Ceiling(state.CountdownRemaining);
                if (sec > 0 && sec <= 3 && sec != lastCountdownSec)
                {
                    lastCountdownSec = sec;
                    PlayCueInternal(AudioCue.CountdownTick);
                }
            }
            else
            {
                lastCountdownSec = -1;
            }

            if (lastPhase == MatchLifecyclePhase.Countdown && phase == MatchLifecyclePhase.InProgress)
                PlayCueInternal(AudioCue.MatchStart);

            if (phase == MatchLifecyclePhase.Ended && lastPhase != MatchLifecyclePhase.Ended
                && !string.Equals(endedStingerSession, state.SessionId, StringComparison.Ordinal))
            {
                endedStingerSession = state.SessionId ?? "";
                var localId = state.IsOfflineMatch ? state.LocalParticipantId
                    : localHealth != null ? localHealth.ParticipantId : "";
                var won = !string.IsNullOrEmpty(state.WinnerParticipantId)
                    && string.Equals(state.WinnerParticipantId, localId, StringComparison.Ordinal);
                PlayCueInternal(won ? AudioCue.Victory : AudioCue.Defeat);
            }

            ObserveVoidFalls(state);
            lastPhase = phase;
            lastStageIndex = stage;
        }

        private void ObserveVoidFalls(IMatchHudState state)
        {
            var feed = state.Feed;
            if (feed == null) return;
            var session = state.SessionId ?? "";
            if (!string.Equals(lastFeedSession, session, StringComparison.Ordinal))
            {
                lastFeedSession = session;
                if (feed.Count > 0) SeedFeedCursor(feed[feed.Count - 1]);
                else ClearFeedCursor();
                return;
            }
            if (feed.Count == 0)
            {
                ClearFeedCursor();
                return;
            }

            var startIndex = 0;
            if (hasLastFeedEntry)
            {
                for (var i = feed.Count - 1; i >= 0; i--)
                {
                    if (MatchesLastFeedEntry(feed[i]))
                    {
                        startIndex = i + 1;
                        break;
                    }
                }
            }

            if (startIndex >= feed.Count) return;

            var playFall = false;
            for (var i = startIndex; i < feed.Count; i++)
            {
                var entry = feed[i];
                if (string.IsNullOrEmpty(entry.AttackerId) && state.FeedClockNow - entry.ServerTime < 1.5)
                    playFall = true;
            }
            SeedFeedCursor(feed[feed.Count - 1]);
            if (playFall) PlayCueInternal(AudioCue.FallKo);
        }

        private void SeedFeedCursor(MatchKillFeedEntry entry)
        {
            hasLastFeedEntry = true;
            lastFeedServerTime = entry.ServerTime;
            lastFeedVictimId = entry.VictimId ?? "";
            lastFeedAttackerId = entry.AttackerId ?? "";
        }

        private void ClearFeedCursor()
        {
            hasLastFeedEntry = false;
            lastFeedServerTime = 0;
            lastFeedVictimId = null;
            lastFeedAttackerId = null;
        }

        private bool MatchesLastFeedEntry(MatchKillFeedEntry entry)
            => entry.ServerTime == lastFeedServerTime
                && string.Equals(entry.VictimId ?? "", lastFeedVictimId ?? "", StringComparison.Ordinal)
                && string.Equals(entry.AttackerId ?? "", lastFeedAttackerId ?? "", StringComparison.Ordinal);

        private void ClearRecentEvents()
        {
            Array.Clear(recentEvents, 0, recentEvents.Length);
            recentEventCursor = 0;
            lastHitAt = 0;
            lastHitSourceId = -1;
            lastHurtAt = 0;
            lastUiClickAt = 0;
        }

        private void ObserveLocalPickup(IMatchHudState state)
        {
            if (localCombat == null) return;
            var equipped = localCombat.HasEquippedWeapon;
            var kind = localCombat.EquippedKind;
            var aliveInMatch = state == null
                || (state.Phase == MatchLifecyclePhase.InProgress && state.LocalLifeState == ParticipantLifeState.Alive);

            if (hasWeaponSnapshot && aliveInMatch && equipped && (!lastHasWeapon || kind != lastEquippedKind))
                PlayCueInternal(AudioCue.Pickup);

            hasWeaponSnapshot = true;
            lastHasWeapon = equipped;
            lastEquippedKind = kind;
        }

        private void ApplyBgmPitch(float pitch)
        {
            if (bgmSources[activeSlot] != null) bgmSources[activeSlot].pitch = pitch;
        }

        private void OnLocalAttackExecuted(AttackExecutedEvent attack) => HandleAttackEvent(attack, localCombatSourceId);
        private void OnNetworkAttackObserved(AttackExecutedEvent attack) => HandleAttackEvent(attack, 0);
        private void OnLocalImpactConfirmed(AttackExecutedEvent impact) => HandleImpactEvent(impact, localCombatSourceId);
        private void OnNetworkImpactObserved(AttackExecutedEvent impact) => HandleImpactEvent(impact, 0);

        private void HandleAttackEvent(AttackExecutedEvent attack, int sourceId)
        {
            if (IsDuplicateEvent(sourceId, attack.ShooterNetId, attack.Sequence, false)) return;
            PlayCueInternal(ResolveAttackCue(attack));
        }

        private void HandleImpactEvent(AttackExecutedEvent impact, int sourceId)
        {
            if (impact.Outcome != HitOutcome.Normal && impact.Outcome != HitOutcome.Buffed && impact.Outcome != HitOutcome.Elimination)
                return;
            if (IsDuplicateEvent(sourceId, impact.ShooterNetId, impact.Sequence, true)) return;
            var now = Time.unscaledTimeAsDouble;
            if (sourceId == lastHitSourceId && now - lastHitAt < 0.04) return;
            // Source 0 is a real network source. Allow the first hit even during startup.
            var playHurt = lastHitSourceId == -1 || now - lastHurtAt >= 0.12;
            lastHitSourceId = sourceId;
            lastHitAt = now;
            PlayCueInternal(ResolveImpactCue(impact));
            if (playHurt)
            {
                lastHurtAt = now;
                PlayCueInternal(AudioCue.Hurt);
            }
        }

        private bool IsDuplicateEvent(int sourceId, uint shooterNetId, ulong sequence, bool isImpact)
        {
            if (sequence == 0) return false;
            for (var i = 0; i < recentEvents.Length; i++)
            {
                var stamp = recentEvents[i];
                if (stamp.SourceId == sourceId && stamp.Sequence == sequence
                    && stamp.ShooterNetId == shooterNetId && stamp.IsImpact == isImpact)
                    return true;
            }
            recentEvents[recentEventCursor] = new EventStamp
            {
                SourceId = sourceId,
                ShooterNetId = shooterNetId,
                Sequence = sequence,
                IsImpact = isImpact
            };
            recentEventCursor = (recentEventCursor + 1) % recentEvents.Length;
            return false;
        }

        private void BindButton(UiButton button)
        {
            if (button == null) return;
            hookedButtons.RemoveWhere(b => b == null);
            if (!hookedButtons.Add(button)) return;
            button.onClick.AddListener(PlayUiClickInternal);
        }

        private void BindDocument(UIDocument document)
        {
            var root = document != null ? document.rootVisualElement : null;
            if (root == null) return;
            hookedRoots.RemoveWhere(r => r == null);
            if (!hookedRoots.Add(root)) return;
            root.RegisterCallback<ClickEvent>(OnToolkitClick, TrickleDown.TrickleDown);
        }

        private void UnbindDocument(UIDocument document)
        {
            var root = document != null ? document.rootVisualElement : null;
            if (root == null) return;
            if (hookedRoots.Remove(root))
                root.UnregisterCallback<ClickEvent>(OnToolkitClick, TrickleDown.TrickleDown);
        }

        private void HookUiClicks()
        {
            UnhookUiClicks();
            var buttons = FindObjectsByType<UiButton>(FindObjectsInactive.Include);
            for (var i = 0; i < buttons.Length; i++) BindButton(buttons[i]);
            var documents = FindObjectsByType<UIDocument>(FindObjectsInactive.Include);
            for (var i = 0; i < documents.Length; i++) BindDocument(documents[i]);
        }

        private void UnhookUiClicks()
        {
            foreach (var button in hookedButtons)
                if (button != null) button.onClick.RemoveListener(PlayUiClickInternal);
            hookedButtons.Clear();

            foreach (var root in hookedRoots)
                root?.UnregisterCallback<ClickEvent>(OnToolkitClick, TrickleDown.TrickleDown);
            hookedRoots.Clear();
        }

        private void OnToolkitClick(ClickEvent evt)
        {
            for (var element = evt.target as VisualElement; element != null; element = element.parent)
            {
                if (element is UtkButton || element is Toggle || element is DropdownField)
                {
                    PlayUiClickInternal();
                    return;
                }
            }
        }

        private void PlayUiClickInternal()
        {
            var now = Time.unscaledTimeAsDouble;
            if (now - lastUiClickAt < 0.04) return;
            lastUiClickAt = now;
            PlayCueInternal(AudioCue.UiClick);
        }

        private void PlayCueInternal(AudioCue cue)
        {
            CuePlayed?.Invoke(cue);
            var clip = LoadCueClip(cue);
            if (clip == null) return;
            var target = IsUiChannelCue(cue) ? uiSource : sfxSource;
            if (target != null) target.PlayOneShot(clip);
        }

        private static bool IsUiChannelCue(AudioCue cue)
            => cue == AudioCue.UiClick || cue == AudioCue.CountdownTick
                || cue == AudioCue.MatchStart || cue == AudioCue.Victory || cue == AudioCue.Defeat;

        private static AudioClip LoadBgmClip(BgmTrack track)
        {
            if (track == BgmTrack.None) return null;
            if (BgmClips.TryGetValue(track, out var cached)) return cached;
            var path = ResourcePathFor(track);
            var loaded = string.IsNullOrEmpty(path) ? null : Resources.Load<AudioClip>(path);
            BgmClips[track] = loaded;
            return loaded;
        }

        private static AudioClip LoadCueClip(AudioCue cue)
        {
            if (CueClips.TryGetValue(cue, out var cached)) return cached;
            var path = ResourcePathFor(cue);
            var loaded = string.IsNullOrEmpty(path) ? null : Resources.Load<AudioClip>(path);
            CueClips[cue] = loaded;
            return loaded;
        }
#endif
    }
}
