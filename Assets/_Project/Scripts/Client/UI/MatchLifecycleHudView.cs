using System;
using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Projects synchronized deadlines; never changes match or participant state.</summary>
    public sealed class MatchLifecycleHudView : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI clockText = null;
        [SerializeField] private TextMeshProUGUI phaseText = null;
        [SerializeField] private TextMeshProUGUI respawnText = null;
        [SerializeField] private GameObject clockPanel = null;
        private NetworkMatchController state;
        public NetworkMatchController State => state;
        public string ClockText => clockText.text;
        public string PhaseText => phaseText.text;
        public string RespawnText => respawnText.text;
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
            clockText.color = remainingSeconds > 0 && remainingSeconds <= 5 ? PocketArenaStyle.Error : PocketArenaStyle.Text;
        }
        private void Update()
        {
            if (state == null && NetworkClient.active)
                foreach (var identity in NetworkClient.spawned.Values)
                    if (identity != null && identity.TryGetComponent<NetworkMatchController>(out var found)) { state = found; break; }
            var health = NetworkClient.localPlayer != null ? NetworkClient.localPlayer.GetComponent<NetworkHealth>() : null;
            var visible = state != null && health != null && health.IsLifecycleBound;
            if (clockPanel != null) clockPanel.SetActive(visible);
            clockText.gameObject.SetActive(visible); phaseText.gameObject.SetActive(visible); respawnText.gameObject.SetActive(visible);
            if (!visible) return;
            RenderClock(state.DisplayClock);
            phaseText.text = state.Phase == MatchLifecyclePhase.Countdown ? $"STARTING IN {Math.Ceiling(state.CountdownRemaining)}..."
                : state.Phase == MatchLifecyclePhase.WaitingForPlayers ? "WAITING FOR PLAYERS..."
                : state.Phase == MatchLifecyclePhase.Ended ? "MATCH ENDED" : "";
            respawnText.text = state.Phase != MatchLifecyclePhase.InProgress ? ""
                : health.LifeState == ParticipantLifeState.Respawning ? $"Respawning in {health.RespawnRemainingSeconds:0.0}s..."
                : health.LifeState == ParticipantLifeState.Eliminated ? "ELIMINATED" : "";
        }
    }
}
