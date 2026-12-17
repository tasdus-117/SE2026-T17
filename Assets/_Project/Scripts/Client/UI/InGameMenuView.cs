using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Presentation only: panels do not change match rules or network state.</summary>
    public sealed class InGameMenuView : MonoBehaviour
    {
        [SerializeField] private GameObject pausePanel = null;
        [SerializeField] private GameObject resultPanel = null;
        [SerializeField] private TextMeshProUGUI resultHeader = null;
        [SerializeField] private TextMeshProUGUI pauseHint = null;
        [SerializeField] private Button resumeButton = null;
        [SerializeField] private Button leaveButton = null;
        [SerializeField] private Button resultReturnButton = null;
        [SerializeField] private Button openButton = null;
        public Button OpenButton { get { EnsureDesignSystem(); return openButton; } }
        private Button settingsButton = null;
#if !UNITY_SERVER
        private bool styled;
#endif

        public bool PauseVisible => pausePanel.activeSelf;
        public bool ResultVisible => resultPanel.activeSelf;
        public string ResultHeader => resultHeader.text;
        public Button ResumeButton => resumeButton;
        public Button SettingsButton { get { EnsureDesignSystem(); return settingsButton; } }
        public Button LeaveButton => leaveButton;
        public Button ResultReturnButton => resultReturnButton;

        private void Awake() => EnsureDesignSystem();

        public void EnsureDesignSystem()
        {
#if !UNITY_SERVER
            if (styled || pausePanel == null) return;
            styled = true;
            if (pauseHint != null) { pauseHint.text = ""; pauseHint.gameObject.SetActive(false); }

            var bg = pausePanel.GetComponent<Image>();
            if (bg != null) bg.color = new Color(37f / 255, 61f / 255, 96f / 255, .38f);

            // Remove any legacy "Gameplay input paused..." copy from the pause panel.
            foreach (var txt in pausePanel.GetComponentsInChildren<TMP_Text>(true))
            {
                if (txt.text != null && (txt.text.StartsWith("Gameplay input paused", System.StringComparison.OrdinalIgnoreCase)
                    || txt.text.Contains("keeps running")))
                {
                    txt.text = "";
                    if (txt != pauseHint) txt.gameObject.SetActive(false);
                }
            }

            // Centered geometric card behind the match menu buttons
            var card = pausePanel.transform.Find("MatchMenuCard");
            if (card == null)
            {
                card = new GameObject("MatchMenuCard", typeof(RectTransform), typeof(Image)).transform;
                card.SetParent(pausePanel.transform, false);
                card.SetAsFirstSibling();
            }
            var cardRect = (RectTransform)card;
            cardRect.anchorMin = cardRect.anchorMax = cardRect.pivot = new Vector2(0.5f, 0.5f);
            cardRect.sizeDelta = new Vector2(480f, 460f);
            cardRect.anchoredPosition = Vector2.zero;
            var cardImg = card.GetComponent<Image>();
            PartyUiTheme.StyleCard(cardImg, PartyUiTheme.WarmCream); cardImg.raycastTarget = false;

            var header = card.Find("PauseHeader") ?? pausePanel.transform.Find("PauseHeader");
            if (header != null)
            {
                header.SetParent(card, false);
                SaMenuLayout.Anchor(header, 0.08f, 0.07f, 0.92f, 0.21f);
                var h = header.GetComponent<TMP_Text>();
                if (h != null)
                {
                    h.text = "MATCH MENU";
                    h.fontSize = 24f;
                    h.fontStyle = FontStyles.Bold;
                    h.alignment = TextAlignmentOptions.Center;
                    h.color = PartyUiTheme.DeepOcean;
                    h.enableAutoSizing = false;
                    h.margin = Vector4.zero;
                }
            }

            if (resumeButton != null)
            {
                resumeButton.transform.SetParent(card, false);
                SaMenuLayout.Anchor(resumeButton.transform, 0.10f, 0.27f, 0.90f, 0.42f);
                PartyUiTheme.StyleSecondaryButton(resumeButton, "RESUME GAME", 24f);
                StyleButtonLabel(resumeButton, 24f, PartyUiTheme.DeepOcean);
            }

            settingsButton = card.Find("SettingsButton")?.GetComponent<Button>();
            if (settingsButton == null && leaveButton != null)
            {
                settingsButton = Instantiate(leaveButton, card);
                settingsButton.name = "SettingsButton";
                settingsButton.onClick = new Button.ButtonClickedEvent();
                var lbl = settingsButton.GetComponentInChildren<TMP_Text>(true);
                if (lbl != null) lbl.text = "Settings";
            }
            if (settingsButton != null)
            {
                SaMenuLayout.Anchor(settingsButton.transform, 0.10f, 0.46f, 0.90f, 0.61f);
                PartyUiTheme.StyleNeutralButton(settingsButton, "SETTINGS", 23f);
                StyleButtonLabel(settingsButton, 23f, PartyUiTheme.DeepOcean);
            }

            if (leaveButton != null)
            {
                leaveButton.transform.SetParent(card, false);
                SaMenuLayout.Anchor(leaveButton.transform, 0.10f, 0.65f, 0.90f, 0.80f);
                PartyUiTheme.StyleNeutralButton(leaveButton, "LEAVE MATCH", 23f);
                var colors = leaveButton.colors; colors.normalColor = PartyUiTheme.SoftCoral; colors.highlightedColor = PartyUiTheme.WarmNeutral; colors.selectedColor = PartyUiTheme.WarmNeutral; leaveButton.colors = colors;
                StyleButtonLabel(leaveButton, 23f, PartyUiTheme.DeepOcean);
            }

            if (pauseHint != null)
            {
                pauseHint.transform.SetParent(card, false);
                SaMenuLayout.Anchor(pauseHint.transform, 0.08f, 0.83f, 0.92f, 0.96f);
                pauseHint.fontSize = 18f; pauseHint.color = PartyUiTheme.OceanMuted;
                pauseHint.alignment = TextAlignmentOptions.Center;
                pauseHint.gameObject.SetActive(!string.IsNullOrWhiteSpace(pauseHint.text));
            }

            if (openButton == null && resumeButton != null)
            {
                openButton = Instantiate(resumeButton, transform); openButton.name = "MatchMenuButton";
                openButton.onClick = new Button.ButtonClickedEvent();
            }
            if (openButton != null)
            {
                var menuRect = (RectTransform)openButton.transform; menuRect.anchorMin = menuRect.anchorMax = menuRect.pivot = Vector2.one;
                menuRect.anchoredPosition = new Vector2(-32, -28); menuRect.sizeDelta = new Vector2(210, 48);
                PartyUiTheme.StylePillButton(openButton, "MATCH MENU", 20);
                var bevel = openButton.transform.Find("BevelShadow")?.GetComponent<Image>();
                if (bevel != null) bevel.color = PartyUiTheme.WarmNeutralBevel;
            }
            if (GetComponent<PerformanceHudView>() == null) gameObject.AddComponent<PerformanceHudView>();
            if (resultPanel != null)
            {
                var rBg = resultPanel.GetComponent<Image>();
                if (rBg != null) rBg.color = new Color(0.04f, 0.07f, 0.11f, 0.90f);
                if (resultReturnButton != null)
                {
                    PartyUiTheme.StyleSecondaryButton(resultReturnButton, "Return to Main Menu", 24);
                    StyleButtonLabel(resultReturnButton, 24, PartyUiTheme.DeepOcean);
                }
                var resultCard = resultPanel.transform.Find("LegacyResultCard");
                if (resultCard == null) { resultCard = new GameObject("LegacyResultCard", typeof(RectTransform), typeof(Image)).transform; resultCard.SetParent(resultPanel.transform, false); resultCard.SetAsFirstSibling(); }
                var resultRect = (RectTransform)resultCard; resultRect.anchorMin = resultRect.anchorMax = resultRect.pivot = new Vector2(.5f, .5f); resultRect.sizeDelta = new Vector2(580, 320); resultRect.anchoredPosition = Vector2.zero;
                PartyUiTheme.StyleCard(resultCard.GetComponent<Image>(), PartyUiTheme.WarmCream);
                resultHeader.transform.SetParent(resultCard, false); SaMenuLayout.Anchor(resultHeader.transform, .06f, .10f, .94f, .44f); resultHeader.fontSize = 40; resultHeader.color = PartyUiTheme.DeepOcean;
                resultReturnButton.transform.SetParent(resultCard, false); SaMenuLayout.Anchor(resultReturnButton.transform, .10f, .62f, .90f, .87f);
            }

#endif
        }

        private static void StyleButtonLabel(Button button, float fontSize, Color color)
        {
            var lbl = button.GetComponentInChildren<TMP_Text>(true);
            if (lbl == null) return;
            lbl.fontSize = fontSize; lbl.fontStyle = FontStyles.Bold;
            lbl.alignment = TextAlignmentOptions.Center; lbl.margin = Vector4.zero; lbl.color = color;
        }

        public void SetSessionContext(SmallArena.Domain.RoomSessionMode mode, bool lanHost, bool dedicatedServer = false)
        {
            EnsureDesignSystem();
            if (pauseHint == null) return;
            pauseHint.text = "";
            pauseHint.gameObject.SetActive(!string.IsNullOrWhiteSpace(pauseHint.text));
        }

        public void ShowPause(bool show) { EnsureDesignSystem(); pausePanel.SetActive(show); }
        public void ShowResult(bool winner) => ShowResult(winner ? "VICTORY" : "DEFEAT");
        public void ShowResult(string header)
        {
            EnsureDesignSystem();
            pausePanel.SetActive(false);
            resultHeader.text = header;
            resultPanel.SetActive(true);
        }
        public void SetLeaving()
        {
            resumeButton.interactable = leaveButton.interactable = resultReturnButton.interactable = false;
            if (settingsButton != null) settingsButton.interactable = false;
        }
    }
}
