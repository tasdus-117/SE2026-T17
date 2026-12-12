using UnityEngine;

namespace SmallArena.Client
{
    /// <summary>Separate UI/SFX gain without replacing authored source volume or master gain.</summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class ClientAudioChannel : MonoBehaviour
    {
        [SerializeField] private bool uiChannel;
        private AudioSource source;
        private ClientSettingsService settings;
        private float authoredVolume;
        private void Awake() { source = GetComponent<AudioSource>(); authoredVolume = source.volume; uiChannel |= GetComponentInParent<Canvas>() != null; }
        private void OnEnable() => Bind(settings ?? ClientSettingsService.Shared, uiChannel);
        public void Bind(ClientSettingsService service, bool isUi)
        {
            if (settings != null) settings.Changed -= Apply;
            settings = service; uiChannel = isUi;
            if (isActiveAndEnabled && settings != null) { settings.Changed += Apply; Apply(); }
        }
        private void Apply() { if (source != null) source.volume = authoredVolume * (uiChannel ? settings.UiVolume : settings.SfxVolume); }
        private void OnDisable() { if (settings != null) settings.Changed -= Apply; if (source != null) source.volume = authoredVolume; }
    }
}
