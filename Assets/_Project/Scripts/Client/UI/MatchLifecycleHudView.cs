using System;
using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Projects synchronized deadlines and active 5-island stage banners; never mutates match state.</summary>
    public sealed class MatchLifecycleHudView : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI clockText = null;
        [SerializeField] private TextMeshProUGUI phaseText = null;
        [SerializeField] private TextMeshProUGUI respawnText = null;
        [SerializeField] private GameObject clockPanel = null;
        private NetworkMatchController state;
        private GameObject stageBannerPanel;
        private TextMeshProUGUI stageTitleText;
        private TextMeshProUGUI stageSubtitleText;
        private TextMeshProUGUI stageInfo = null;
        private Image stageIcon;
        private IMatchHudState summaryState;
        private int summaryStage = -1;
        private int clockSecond = -1;
        private bool clockDanger;
        private int lastStageIndex = -1;
        private int lastCountdownSec = -1;
        private MatchLifecyclePhase lastBannerPhase = (MatchLifecyclePhase)255;
        public NetworkMatchController State => state;
        public IMatchHudState ActiveState => (IMatchHudState)state ?? MatchHudRegistry.OfflineState;
        public string ClockText => clockText.text;
        public string PhaseText => phaseText.text;
        public string RespawnText => respawnText.text;
        public bool StageBannerVisible => stageBannerPanel != null && stageBannerPanel.activeSelf;
        public string StageBannerTitle => stageTitleText != null ? stageTitleText.text : "";
        public string StageBannerSubtitle => stageSubtitleText != null ? stageSubtitleText.text : "";

        private void Awake() => EnsurePartyLayout();

        public void EnsurePartyLayout()
        {
#if UNITY_SERVER
            enabled = false;
#else
            if (clockText == null || phaseText == null) return;
            if (clockPanel != null)
            {
                var background = clockPanel.GetComponent<Image>();
                if (background != null) background.enabled = false;
                foreach (var border in clockPanel.GetComponents<Outline>()) border.enabled = false;
                var plate = (RectTransform)clockPanel.transform;
                plate.anchorMin = plate.anchorMax = plate.pivot = new Vector2(.5f, 1);
                plate.anchoredPosition = new Vector2(0, -28); plate.sizeDelta = new Vector2(480, 150);
                var info = clockPanel.transform.Find("StageInfo");
                if (info == null) { info = new GameObject("StageInfo", typeof(RectTransform), typeof(TextMeshProUGUI)).transform; info.SetParent(clockPanel.transform, false); }
                stageInfo = info.GetComponent<TextMeshProUGUI>(); stageInfo.font = clockText.font;
                stageInfo.fontSize = 22; stageInfo.fontStyle = FontStyles.Bold; stageInfo.color = PartyUiTheme.SurfaceHighlight;
                stageInfo.alignment = TextAlignmentOptions.Center; stageInfo.raycastTarget = false;
                SaMenuLayout.Anchor(info, 0, 0, 1, .24f);
                AddShadow(stageInfo);
                SaMenuLayout.Anchor(clockText.transform, 0, .24f, 1, .70f);
                SaMenuLayout.Anchor(phaseText.transform, 0, .72f, 1, 1);
            }
            clockText.fontSize = 48; clockText.fontStyle = FontStyles.Bold; clockText.alignment = TextAlignmentOptions.Center;
            phaseText.fontSize = 22; phaseText.color = PartyUiTheme.SurfaceHighlight;
            AddShadow(clockText); AddShadow(phaseText);
            if (respawnText != null) { respawnText.color = PartyUiTheme.SurfaceHighlight; AddShadow(respawnText); }
#endif
        }
        private static void AddShadow(TMP_Text label)
        {
            var shadow = label.GetComponent<Shadow>() ?? label.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(PartyUiTheme.DeepOcean.r, PartyUiTheme.DeepOcean.g, PartyUiTheme.DeepOcean.b, .85f);
            shadow.effectDistance = new Vector2(1, -1);
            if (Application.isPlaying) { label.outlineColor = PartyUiTheme.DeepOcean; label.outlineWidth = .14f; label.fontMaterial.EnableKeyword("OUTLINE_ON"); }
        }

        public void RenderClock(double remainingSeconds)
        {
            var seconds = (int)Math.Ceiling(Math.Max(0, remainingSeconds));
            var danger = remainingSeconds > 0 && remainingSeconds <= 10;
            if (seconds != clockSecond) { clockSecond = seconds; clockText.text = $"{seconds / 60:00}:{seconds % 60:00}"; }
            if (clockText.color != (danger ? PartyUiTheme.SoftCoral : PartyUiTheme.SurfaceHighlight) || clockDanger != danger)
                clockText.color = danger ? PartyUiTheme.SoftCoral : PartyUiTheme.SurfaceHighlight;
            clockDanger = danger;
        }

        private void OnEnable()
        {
#if !UNITY_SERVER
            EnsureStageBanner();
#endif
        }

        private void OnDisable() { if (stageBannerPanel != null) stageBannerPanel.SetActive(false); }

        private void OnDestroy()
        {
            if (stageBannerPanel != null) { Destroy(stageBannerPanel); stageBannerPanel = null; }
        }

        private void EnsureStageBanner()
        {
            if (stageBannerPanel != null) return;
            stageBannerPanel = new GameObject("StageBannerPanel", typeof(RectTransform), typeof(Image));
            stageBannerPanel.transform.SetParent(transform, false);
            var rect = stageBannerPanel.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -200f);
            rect.sizeDelta = new Vector2(660f, 116f);
            var bg = stageBannerPanel.GetComponent<Image>();
            PartyUiTheme.StyleCard(bg, PartyUiTheme.WarmCreamPanel);
            bg.raycastTarget = false;

            var titleGo = new GameObject("StageTitle", typeof(RectTransform), typeof(TextMeshProUGUI));
            titleGo.transform.SetParent(stageBannerPanel.transform, false);
            var titleRect = titleGo.GetComponent<RectTransform>();
            titleRect.anchorMin = new Vector2(0f, 0.45f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.offsetMin = new Vector2(100f, 0f);
            titleRect.offsetMax = new Vector2(-20f, -8f);
            stageTitleText = titleGo.GetComponent<TextMeshProUGUI>();
            stageTitleText.fontSize = 34f;
            stageTitleText.alignment = TextAlignmentOptions.Center;
            stageTitleText.raycastTarget = false;
            stageTitleText.fontStyle = FontStyles.Bold; stageTitleText.color = PartyUiTheme.DeepOcean;

            var subGo = new GameObject("StageSubtitle", typeof(RectTransform), typeof(TextMeshProUGUI));
            subGo.transform.SetParent(stageBannerPanel.transform, false);
            var subRect = subGo.GetComponent<RectTransform>();
            subRect.anchorMin = new Vector2(0f, 0f);
            subRect.anchorMax = new Vector2(1f, 0.48f);
            subRect.offsetMin = new Vector2(100f, 8f);
            subRect.offsetMax = new Vector2(-20f, 0f);
            stageSubtitleText = subGo.GetComponent<TextMeshProUGUI>();
            stageSubtitleText.fontSize = 20f;
            stageSubtitleText.alignment = TextAlignmentOptions.Center;
            stageSubtitleText.color = PartyUiTheme.DeepOcean;
            stageSubtitleText.raycastTarget = false;
            var icon = new GameObject("StageWeaponIcon", typeof(RectTransform), typeof(Image));
            icon.transform.SetParent(stageBannerPanel.transform, false);
            var iconRect = (RectTransform)icon.transform; iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(0, .5f);
            iconRect.anchoredPosition = new Vector2(16, 0); iconRect.sizeDelta = new Vector2(80, 80);
            stageIcon = icon.GetComponent<Image>(); stageIcon.preserveAspect = true; stageIcon.raycastTarget = false;
            stageBannerPanel.SetActive(false);
        }
        private void Update()
        {
            if (state == null && NetworkClient.active)
                foreach (var identity in NetworkClient.spawned.Values)
                    if (identity != null && identity.TryGetComponent<NetworkMatchController>(out var found)) { state = found; break; }
            var active = ActiveState;
            var visible = active != null && active.IsLocalBound;
            if (clockPanel != null) clockPanel.SetActive(visible);
            clockText.gameObject.SetActive(visible); phaseText.gameObject.SetActive(visible); respawnText.gameObject.SetActive(visible);
            if (!visible)
            {
                if (stageBannerPanel != null) stageBannerPanel.SetActive(false);
                return;
            }
            RenderClock(active.DisplayClock);
            if (stageInfo != null && (!ReferenceEquals(summaryState, active) || summaryStage != active.StageIndex))
            {
                summaryState = active; summaryStage = active.StageIndex;
                var summary = $"{active.StageIndex + 1} / {active.StageCount}  •  {active.StageName}";
                if (stageInfo.text != summary) stageInfo.text = summary;
            }
            var countdownSec = (int)Math.Ceiling(active.CountdownRemaining);
            phaseText.text = active.Phase == MatchLifecyclePhase.Countdown ? $"STARTING IN {countdownSec}..."
                : active.Phase == MatchLifecyclePhase.WaitingForPlayers ? "WAITING FOR PLAYERS..."
                : active.Phase == MatchLifecyclePhase.Ended ? "MATCH ENDED" : "";
            respawnText.text = active.Phase != MatchLifecyclePhase.InProgress ? ""
                : active.LocalLifeState == ParticipantLifeState.Respawning ? $"Respawning in {active.LocalRespawnRemainingSeconds:0.0}s..."
                : active.LocalLifeState == ParticipantLifeState.Eliminated ? "ELIMINATED" : "";

            EnsureStageBanner();
            var showBanner = MatchStageRules.ShowsBanner(active.Phase, active.PrepElapsedSeconds);
            stageBannerPanel.SetActive(showBanner);
            if (!showBanner) return;
            if (lastStageIndex != active.StageIndex || lastBannerPhase != active.Phase || lastCountdownSec != countdownSec)
            {
                lastStageIndex = active.StageIndex;
                lastBannerPhase = active.Phase;
                lastCountdownSec = countdownSec;
                var rect = stageBannerPanel.GetComponent<RectTransform>();
                rect.anchoredPosition = new Vector2(0f, -200f);
                rect.sizeDelta = new Vector2(660f, 116f);
                stageTitleText.fontSize = 30f;
                stageTitleText.text = active.StageName;
                var key = active.StageIndex == 1 ? WeaponIconCatalog.SlipperKey : active.StageIndex == 2 ? WeaponIconCatalog.BroomKey
                    : active.StageIndex == 3 ? WeaponIconCatalog.FishGunKey : WeaponIconCatalog.FistKey;
                stageIcon.sprite = WeaponIconCatalog.Load(key); stageIcon.enabled = stageIcon.sprite != null;
                stageSubtitleText.gameObject.SetActive(true);
                stageSubtitleText.text = $"{active.StageSubtitle}  •  Chuẩn bị: {countdownSec}s";
            }
        }
    }
}
