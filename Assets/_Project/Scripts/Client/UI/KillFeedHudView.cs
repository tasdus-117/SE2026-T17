using System;
using System.Text;
using Mirror;
using TMPro;
using UnityEngine;

namespace SmallArena.Client.UI
{
    public sealed class KillFeedHudView : MonoBehaviour
    {
        [SerializeField] private MatchLifecycleHudView lifecycleHud = null;
        [SerializeField] private TextMeshProUGUI feedText = null;
        public string FeedText => feedText.text;
        private void Update()
        {
            var state = lifecycleHud != null ? lifecycleHud.ActiveState : null;
            var text = new StringBuilder();
            if (state != null) foreach (var entry in state.Feed)
            {
                var remaining = 4 - (state.FeedClockNow - entry.ServerTime);
                if (remaining <= 0) continue;
                var alpha = (int)(Math.Min(1, remaining) * 255);
                text.Append("<alpha=#").Append(alpha.ToString("X2")).Append('>');
                var victim = state.DisplayNameFor(entry.VictimSlot);
                if (string.IsNullOrEmpty(entry.AttackerId)) text.Append($"{victim} fell into the void");
                else text.Append($"{state.DisplayNameFor(entry.AttackerSlot)} eliminated {victim}");
                text.Append("\n");
            }
            feedText.text = text.ToString();
        }
    }
}
