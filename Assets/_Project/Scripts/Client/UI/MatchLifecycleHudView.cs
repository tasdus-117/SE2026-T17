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

        private void Awake()
        {
            if (clockPanel != null)
            {
                var background = clockPanel.GetComponent<Image>();
                if (background != null) background.enabled = false;
                foreach (var border in clockPanel.GetComponents<Outline>()) border.enabled = false;
            }
            if (clockText == null) return;
            var shadow = clockText.GetComponent<Shadow>() ?? clockText.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, .7f); shadow.effectDistance = new Vector2(1, -1);
        }

        public void RenderClock(double remainingSeconds)
        {
            var seconds = (int)Math.Ceiling(Math.Max(0, remainingSeconds));
            clockText.text = $"{seconds / 60:00}:{seconds % 60:00}";
            clockText.color = remainingSeconds > 0 && remainingSeconds <= 10 ? PocketArenaStyle.Error : PocketArenaStyle.Text;
        }

        private void OnEnable() => EnsureStageBanner();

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
            rect.anchoredPosition = new Vector2(0f, -120f);
            rect.sizeDelta = new Vector2(760f, 112f);
            var bg = stageBannerPanel.GetComponent<Image>();
            bg.color = new Color(PocketArenaStyle.Surface.r, PocketArenaStyle.Surface.g, PocketArenaStyle.Surface.b, 0.92f);
            bg.sprite = null;
            PocketArenaStyle.EnsureBorder(stageBannerPanel, PocketArenaStyle.Border);
            bg.type = Image.Type.Sliced;
            bg.raycastTarget = false;

            var titleGo = new GameObject("StageTitle", typeof(RectTransform), typeof(TextMeshProUGUI));
            titleGo.transform.SetParent(stageBannerPanel.transform, false);
            var titleRect = titleGo.GetComponent<RectTransform>();
            titleRect.anchorMin = new Vector2(0f, 0.45f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.offsetMin = new Vector2(20f, 0f);
            titleRect.offsetMax = new Vector2(-20f, -8f);
            stageTitleText = titleGo.GetComponent<TextMeshProUGUI>();
            stageTitleText.fontSize = 34f;
            stageTitleText.alignment = TextAlignmentOptions.Center;
            stageTitleText.raycastTarget = false;
            PocketArenaStyle.ApplyPlayfulStyle(stageTitleText);

            var subGo = new GameObject("StageSubtitle", typeof(RectTransform), typeof(TextMeshProUGUI));
            subGo.transform.SetParent(stageBannerPanel.transform, false);
            var subRect = subGo.GetComponent<RectTransform>();
            subRect.anchorMin = new Vector2(0f, 0f);
            subRect.anchorMax = new Vector2(1f, 0.48f);
            subRect.offsetMin = new Vector2(20f, 8f);
            subRect.offsetMax = new Vector2(-20f, 0f);
            stageSubtitleText = subGo.GetComponent<TextMeshProUGUI>();
            stageSubtitleText.fontSize = 20f;
            stageSubtitleText.alignment = TextAlignmentOptions.Center;
            stageSubtitleText.color = PocketArenaStyle.Text;
            stageSubtitleText.raycastTarget = false;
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
                rect.anchoredPosition = new Vector2(0f, -135f);
                rect.sizeDelta = new Vector2(800f, 118f);
                stageTitleText.fontSize = 34f;
                stageTitleText.text = active.StageName;
                stageSubtitleText.gameObject.SetActive(true);
                stageSubtitleText.text = $"{active.StageSubtitle}  •  Chuẩn bị: {countdownSec}s";
            }
        }
    }
}
