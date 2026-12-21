using UnityEngine;

namespace SmallArena.Client
{
    public enum AudioChannelKind { Sfx, Ui, Music }

    /// <summary>Separate UI/SFX/Music gain without replacing authored source volume or master gain.</summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class ClientAudioChannel : MonoBehaviour
    {
        [SerializeField] private bool uiChannel;
        private AudioSource source;
        private ClientSettingsService settings;
        private AudioChannelKind channelKind;
        private bool kindInitialized;
        private float authoredVolume;
        private float? musicOverride;

        public AudioChannelKind Channel => channelKind;

        private void Awake()
        {
            source = GetComponent<AudioSource>();
            authoredVolume = source.volume;
            if (!kindInitialized)
            {
                uiChannel |= GetComponentInParent<Canvas>() != null;
                channelKind = uiChannel ? AudioChannelKind.Ui : AudioChannelKind.Sfx;
                kindInitialized = true;
            }
        }

        private void OnEnable()
            => Bind(settings ?? ClientSettingsService.Shared, kindInitialized ? channelKind : (uiChannel ? AudioChannelKind.Ui : AudioChannelKind.Sfx));

        public void Bind(ClientSettingsService service, bool isUi)
            => Bind(service, isUi ? AudioChannelKind.Ui : AudioChannelKind.Sfx);

        public void Bind(ClientSettingsService service, AudioChannelKind channel)
        {
            if (settings != null) settings.Changed -= Apply;
            settings = service;
            channelKind = channel;
            uiChannel = channel == AudioChannelKind.Ui;
            kindInitialized = true;
            if (isActiveAndEnabled && settings != null) { settings.Changed += Apply; Apply(); }
        }

        public void SetAuthoredVolume(float volume)
        {
            if (float.IsNaN(volume) || float.IsInfinity(volume)) return;
            authoredVolume = Mathf.Clamp01(volume);
            if (isActiveAndEnabled && settings != null) Apply();
            else if (source != null) source.volume = authoredVolume;
        }

        internal void SetMusicOverride(float? volume)
        {
            musicOverride = volume;
            if (isActiveAndEnabled) Apply();
        }

        private void Apply()
        {
            if (source == null || settings == null) return;
            var gain = channelKind == AudioChannelKind.Music ? musicOverride ?? settings.MusicVolume
                : channelKind == AudioChannelKind.Ui ? settings.UiVolume
                : settings.SfxVolume;
            source.volume = authoredVolume * gain;
        }

        private void OnDisable()
        {
            if (settings != null) settings.Changed -= Apply;
            if (source != null) source.volume = authoredVolume;
        }
    }
}
