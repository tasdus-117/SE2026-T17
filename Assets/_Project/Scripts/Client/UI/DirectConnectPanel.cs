using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Party Casual Compact Connection Card for LAN Direct Connect over the shared Hub background.</summary>
    public sealed class DirectConnectPanel : MonoBehaviour
    {
        public TMP_InputField Host { get; private set; }
        public TMP_InputField Port { get; private set; }
        public Button Open { get; private set; }
        public Button Connect { get; private set; }
        public Button Cancel { get; private set; }
        public TMP_Text Status { get; private set; }
        public bool IsOpen => dialog != null && dialog.activeSelf;
        public event Action<string, string> JoinRequested;
        private GameObject dialog;
        private RectTransform cardRect;
        private TMP_Text hostLabel, portLabel;
        private bool stacked;

        public static DirectConnectPanel Create(Transform parent, TMP_InputField input, Button button)
        {
            var owner = new GameObject("DirectConnect", typeof(RectTransform), typeof(DirectConnectPanel));
            owner.transform.SetParent(parent, false);
            owner.layer = parent.gameObject.layer;
            var rect = (RectTransform)owner.transform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var view = owner.GetComponent<DirectConnectPanel>();
            view.Open = CopyButton(button, owner.transform, "Direct Connect");
            SaMenuLayout.Anchor(view.Open.transform, 0.04f, 0.852f, 0.22f, 0.902f);
            PartyUiTheme.StyleNeutralButton(view.Open, "DIRECT CONNECT", 18f);
            CenterLabel(view.Open, PartyUiTheme.DeepOcean);

            // Soft navy scrim so shared MultiplayerHubBackground remains visible behind the Compact Connection Card.
            view.dialog = new GameObject("DirectConnectDialog", typeof(RectTransform), typeof(Image));
            view.dialog.transform.SetParent(parent, false);
            view.dialog.layer = parent.gameObject.layer;
            var bgRect = (RectTransform)view.dialog.transform; bgRect.anchorMin = Vector2.zero; bgRect.anchorMax = Vector2.one;
            bgRect.offsetMin = bgRect.offsetMax = Vector2.zero;
            var bgImg = view.dialog.GetComponent<Image>();
            bgImg.color = new Color(37f / 255f, 61f / 255f, 96f / 255f, 0.45f);
            bgImg.raycastTarget = true;

            var card = new GameObject("DirectConnectCard", typeof(RectTransform), typeof(Image));
            card.transform.SetParent(view.dialog.transform, false);
            card.layer = parent.gameObject.layer;
            view.cardRect = (RectTransform)card.transform;
            SaMenuLayout.Anchor(card.transform, 0.24f, 0.25f, 0.76f, 0.75f);
            PartyUiTheme.StyleCard(card.GetComponent<Image>(), PartyUiTheme.WarmCream);

            var title = Label(button, card.transform, "DirectTitle", "DIRECT CONNECT", 32f, FontStyles.Bold, PartyUiTheme.DeepOcean);
            SaMenuLayout.Anchor(title.transform, 0.055f, 0.06f, 0.945f, 0.17f);

            var subtitle = Label(button, card.transform, "DirectSubtitle", "Join a local host directly by IP address and port.", 18f, FontStyles.Normal, PartyUiTheme.OceanMuted);
            SaMenuLayout.Anchor(subtitle.transform, 0.055f, 0.165f, 0.945f, 0.235f);

            view.hostLabel = Label(button, card.transform, "HostLabel", "HOST / IP ADDRESS", 17f, FontStyles.Bold, PartyUiTheme.DeepOcean);
            view.portLabel = Label(button, card.transform, "PortLabel", "PORT (7777)", 17f, FontStyles.Bold, PartyUiTheme.DeepOcean);

            view.Host = CopyInput(input, card.transform, "Host");
            view.Host.characterLimit = 253; view.Host.text = "127.0.0.1";
            if (view.Host.placeholder is TMP_Text hPh) { hPh.text = "127.0.0.1"; hPh.color = PartyUiTheme.OceanMuted; }

            view.Port = CopyInput(input, card.transform, "Port");
            view.Port.contentType = TMP_InputField.ContentType.IntegerNumber; view.Port.characterLimit = 5; view.Port.text = "7777";
            if (view.Port.placeholder is TMP_Text pPh) { pPh.text = "7777"; pPh.color = PartyUiTheme.OceanMuted; }

            view.Status = Label(button, card.transform, "DirectStatus", "", 19f, FontStyles.Bold, PartyUiTheme.DeepOcean);
            view.Status.textWrappingMode = TextWrappingModes.Normal;

            view.Connect = CopyButton(button, card.transform, "Connect");
            SaMenuLayout.Anchor(view.Connect.transform, 0.055f, 0.77f, 0.56f, 0.915f);
            PartyUiTheme.StylePrimaryButton(view.Connect, "CONNECT", 23f);
            CenterLabel(view.Connect, PartyUiTheme.DeepOcean);

            view.Cancel = CopyButton(button, card.transform, "Cancel");
            SaMenuLayout.Anchor(view.Cancel.transform, 0.59f, 0.77f, 0.945f, 0.915f);
            PartyUiTheme.StyleNeutralButton(view.Cancel, "CANCEL", 22f);
            CenterLabel(view.Cancel, PartyUiTheme.DeepOcean);

            foreach (var control in new Selectable[] { view.Host, view.Port, view.Connect, view.Cancel })
                (control.GetComponent<SaRoomCard>() ?? control.gameObject.AddComponent<SaRoomCard>()).UsePartyTheme();

            view.ApplyResponsiveFields(force: true);
            view.dialog.AddComponent<ModalFocus>(); view.dialog.SetActive(false);
            if (view.isActiveAndEnabled) view.Wire();
            return view;
        }

        private void ApplyResponsiveFields(bool force = false)
        {
            if (cardRect == null || Host == null || Port == null) return;
            var narrow = cardRect.rect.width > 10f && cardRect.rect.width < 600f;
            if (!force && narrow == stacked) return;
            stacked = narrow;
            if (narrow)
            {
                SaMenuLayout.Anchor(hostLabel.transform, 0.055f, 0.24f, 0.945f, 0.305f);
                SaMenuLayout.Anchor(Host.transform, 0.055f, 0.31f, 0.945f, 0.43f);
                SaMenuLayout.Anchor(portLabel.transform, 0.055f, 0.445f, 0.945f, 0.51f);
                SaMenuLayout.Anchor(Port.transform, 0.055f, 0.515f, 0.945f, 0.635f);
                SaMenuLayout.Anchor(Status.transform, 0.055f, 0.65f, 0.945f, 0.755f);
            }
            else
            {
                SaMenuLayout.Anchor(hostLabel.transform, 0.055f, 0.265f, 0.64f, 0.335f);
                SaMenuLayout.Anchor(portLabel.transform, 0.67f, 0.265f, 0.945f, 0.335f);
                SaMenuLayout.Anchor(Host.transform, 0.055f, 0.35f, 0.64f, 0.50f);
                SaMenuLayout.Anchor(Port.transform, 0.67f, 0.35f, 0.945f, 0.50f);
                SaMenuLayout.Anchor(Status.transform, 0.055f, 0.54f, 0.945f, 0.73f);
            }
        }

        private void LateUpdate() { if (IsOpen) ApplyResponsiveFields(); }

        private static Button CopyButton(Button source, Transform parent, string title)
        {
            var copy = Instantiate(source, parent); copy.name = title; copy.onClick = new Button.ButtonClickedEvent();
            ClientAudioController.RegisterButton(copy);
            copy.gameObject.SetActive(true);
            var label = copy.GetComponentInChildren<TMP_Text>(true);
            if (label != null) { label.text = title; label.fontSize = 22f; label.fontStyle = FontStyles.Bold; label.alignment = TextAlignmentOptions.Center; label.margin = Vector4.zero; }
            return copy;
        }

        private static TMP_InputField CopyInput(TMP_InputField source, Transform parent, string name)
        {
            var copy = Instantiate(source, parent); copy.name = name; copy.onValueChanged = new TMP_InputField.OnChangeEvent();
            copy.onEndEdit = new TMP_InputField.SubmitEvent(); copy.contentType = TMP_InputField.ContentType.Standard;
            copy.gameObject.SetActive(true);
            var copyBg = copy.GetComponent<Image>();
            if (copyBg != null) { copyBg.color = PartyUiTheme.SurfaceHighlight; copyBg.sprite = PartyUiTheme.ButtonSprite; copyBg.type = Image.Type.Sliced; }
            PartyUiTheme.EnsureOutline(copy.gameObject, PartyUiTheme.WarmNeutralBorder, new Vector2(2f, -2f));
            foreach (var txt in copy.GetComponentsInChildren<TMP_Text>(true))
            {
                txt.fontSize = 24f; txt.fontStyle = FontStyles.Normal; txt.characterSpacing = 0f;
                txt.alignment = TextAlignmentOptions.MidlineLeft; txt.margin = new Vector4(16f, 0f, 12f, 0f);
                txt.color = txt == copy.placeholder ? PartyUiTheme.OceanMuted : PartyUiTheme.DeepOcean;
            }
            copy.customCaretColor = true; copy.caretColor = PartyUiTheme.DeepOcean;
            copy.selectionColor = new Color(PartyUiTheme.GoldenAmber.r, PartyUiTheme.GoldenAmber.g, PartyUiTheme.GoldenAmber.b, 0.35f);
            return copy;
        }

        private static TMP_Text Label(Button source, Transform parent, string name, string text, float fontSize, FontStyles style, Color color)
        {
            var label = Instantiate(source.GetComponentInChildren<TMP_Text>(true), parent);
            label.name = name; label.text = text; label.fontSize = fontSize; label.fontStyle = style; label.color = color;
            label.alignment = TextAlignmentOptions.MidlineLeft; label.margin = Vector4.zero; label.raycastTarget = false; label.richText = false;
            label.gameObject.SetActive(true); return label;
        }

        private static void CenterLabel(Button button, Color color)
        {
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label == null) return;
            label.alignment = TextAlignmentOptions.Center; label.margin = Vector4.zero; label.color = color;
        }

        public void Render(bool busy, string status)
        {
            Open.interactable = Connect.interactable = Host.interactable = Port.interactable = Cancel.interactable = !busy;
            Status.text = status ?? "";
            Status.color = !string.IsNullOrEmpty(status) && (status.IndexOf("valid", StringComparison.OrdinalIgnoreCase) >= 0
                || status.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0
                || status.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0
                || status.IndexOf("sign in", StringComparison.OrdinalIgnoreCase) >= 0)
                ? PartyUiTheme.SoftCoral : PartyUiTheme.DeepOcean;
            CenterLabel(Connect, Connect.interactable ? PartyUiTheme.DeepOcean : PartyUiTheme.DisabledText);
        }

        private void Show() { dialog.SetActive(true); ApplyResponsiveFields(force: true); Host.Select(); }
        public void Hide() { if (dialog != null) dialog.SetActive(false); }
        private void Submit() { if (Connect.interactable) JoinRequested?.Invoke(Host.text, Port.text); }
        private void Wire() { if (Open == null) return; Open.onClick.AddListener(Show); Cancel.onClick.AddListener(Hide); Connect.onClick.AddListener(Submit); }
        private void OnEnable() => Wire();
        private void OnDisable() { if (Open == null) return; Open.onClick.RemoveListener(Show); Cancel.onClick.RemoveListener(Hide); Connect.onClick.RemoveListener(Submit); Hide(); }
        private void OnDestroy() { if (dialog != null) Destroy(dialog); }
    }
}
