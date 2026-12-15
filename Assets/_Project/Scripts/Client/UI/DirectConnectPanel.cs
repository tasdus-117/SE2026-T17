using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Runtime Hub panel: no scene regeneration or raw-address debug screen required.</summary>
    public sealed class DirectConnectPanel : MonoBehaviour
    {
        public TMP_InputField Host { get; private set; }
        public TMP_InputField Port { get; private set; }
        public Button Open { get; private set; }
        public Button Connect { get; private set; }
        public Button Cancel { get; private set; }
        public TMP_Text Status { get; private set; }
        public event Action<string, string> JoinRequested;
        private GameObject dialog;

        public static DirectConnectPanel Create(Transform parent, TMP_InputField input, Button button)
        {
            var owner = new GameObject("DirectConnect", typeof(RectTransform), typeof(DirectConnectPanel));
            owner.transform.SetParent(parent, false);
            var rect = (RectTransform)owner.transform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var view = owner.GetComponent<DirectConnectPanel>();
            view.Open = CopyButton(button, owner.transform, "Direct Connect");
            SaMenuLayout.Anchor(view.Open.transform, 0.04f, 0.852f, 0.22f, 0.902f);
            var openLabel = view.Open.GetComponentInChildren<TMP_Text>(true);
            if (openLabel != null) { openLabel.text = "DIRECT CONNECT"; openLabel.fontSize = 18f; openLabel.alignment = TextAlignmentOptions.Center; openLabel.margin = Vector4.zero; }
            PocketArenaStyle.EnsureBorder(view.Open.gameObject, PocketArenaStyle.Border);

            // Full-screen dimmed backdrop + centered bounded modal card
            view.dialog = new GameObject("DirectConnectDialog", typeof(RectTransform), typeof(Image));
            view.dialog.transform.SetParent(parent, false);
            var bgRect = (RectTransform)view.dialog.transform; bgRect.anchorMin = Vector2.zero; bgRect.anchorMax = Vector2.one;
            bgRect.offsetMin = bgRect.offsetMax = Vector2.zero;
            var bgImg = view.dialog.GetComponent<Image>(); bgImg.color = new Color(0.04f, 0.07f, 0.11f, 0.88f); bgImg.raycastTarget = true;

            var card = new GameObject("DirectConnectCard", typeof(RectTransform), typeof(Image));
            card.transform.SetParent(view.dialog.transform, false);
            var box = (RectTransform)card.transform; box.anchorMin = box.anchorMax = box.pivot = new Vector2(.5f, .5f);
            box.sizeDelta = new Vector2(920f, 440f); box.anchoredPosition = Vector2.zero;
            var boxImg = card.GetComponent<Image>();
            boxImg.color = PocketArenaStyle.Surface; boxImg.sprite = PocketArenaStyle.Angular; boxImg.type = Image.Type.Sliced;
            PocketArenaStyle.EnsureBorder(card, PocketArenaStyle.Border);

            var title = Label(button, card.transform, "Direct Connect — Host/IP and Port", 28f, FontStyles.Bold, PocketArenaStyle.Text);
            SaMenuLayout.Anchor(title.transform, 0.05f, 0.06f, 0.95f, 0.18f);

            var hostLbl = Label(button, card.transform, "Host / IP", 20f, FontStyles.Bold, PocketArenaStyle.Muted);
            SaMenuLayout.Anchor(hostLbl.transform, 0.05f, 0.22f, 0.65f, 0.30f);

            var portLbl = Label(button, card.transform, "Port (default 7777)", 20f, FontStyles.Bold, PocketArenaStyle.Muted);
            SaMenuLayout.Anchor(portLbl.transform, 0.68f, 0.22f, 0.95f, 0.30f);

            view.Host = CopyInput(input, card.transform, "Host");
            SaMenuLayout.Anchor(view.Host.transform, 0.05f, 0.32f, 0.65f, 0.48f);
            view.Host.characterLimit = 253; view.Host.text = "127.0.0.1";

            view.Port = CopyInput(input, card.transform, "Port");
            SaMenuLayout.Anchor(view.Port.transform, 0.68f, 0.32f, 0.95f, 0.48f);
            view.Port.contentType = TMP_InputField.ContentType.IntegerNumber; view.Port.characterLimit = 5; view.Port.text = "7777";

            view.Status = Label(button, card.transform, "", 20f, FontStyles.Normal, PocketArenaStyle.Muted);
            view.Status.textWrappingMode = TextWrappingModes.Normal;
            SaMenuLayout.Anchor(view.Status.transform, 0.05f, 0.52f, 0.95f, 0.69f);

            view.Connect = CopyButton(button, card.transform, "Connect");
            SaMenuLayout.Anchor(view.Connect.transform, 0.05f, 0.74f, 0.48f, 0.90f);
            PocketArenaStyle.SaButton(view.Connect, true);

            view.Cancel = CopyButton(button, card.transform, "Cancel");
            SaMenuLayout.Anchor(view.Cancel.transform, 0.52f, 0.74f, 0.95f, 0.90f);
            PocketArenaStyle.CancelButton(view.Cancel);

            view.dialog.AddComponent<ModalFocus>(); view.dialog.SetActive(false);
            if (view.isActiveAndEnabled) view.Wire();
            return view;
        }

        private static Button CopyButton(Button source, Transform parent, string title)
        {
            var copy = Instantiate(source, parent); copy.name = title; copy.onClick = new Button.ButtonClickedEvent();
            copy.gameObject.SetActive(true);
            var label = copy.GetComponentInChildren<TMP_Text>(true);
            if (label != null) { label.text = title; label.fontSize = 22f; label.fontStyle = FontStyles.Bold; label.alignment = TextAlignmentOptions.Center; label.margin = Vector4.zero; }
            PocketArenaStyle.Button(copy);
            return copy;
        }

        private static TMP_InputField CopyInput(TMP_InputField source, Transform parent, string name)
        {
            var copy = Instantiate(source, parent); copy.name = name; copy.onValueChanged = new TMP_InputField.OnChangeEvent();
            copy.onEndEdit = new TMP_InputField.SubmitEvent(); copy.contentType = TMP_InputField.ContentType.Standard;
            copy.gameObject.SetActive(true);
            var partyInput = copy.GetComponent<SaRoomCard>() != null;
            var copyBg = copy.GetComponent<Image>();
            if (copyBg != null) { copyBg.color = partyInput ? PartyUiTheme.SurfaceHighlight : PocketArenaStyle.Background; copyBg.sprite = partyInput ? PartyUiTheme.ButtonSprite : PocketArenaStyle.Angular; copyBg.type = Image.Type.Sliced; }
            PocketArenaStyle.EnsureBorder(copy.gameObject, PocketArenaStyle.Border);
            foreach (var txt in copy.GetComponentsInChildren<TMP_Text>(true))
            { txt.fontSize = 24f; txt.fontStyle = FontStyles.Normal; txt.characterSpacing = 0f; txt.alignment = TextAlignmentOptions.MidlineLeft; txt.margin = new Vector4(16, 0, 12, 0); txt.color = partyInput ? PartyUiTheme.DeepOcean : PocketArenaStyle.Text; }
            if (partyInput) { copy.customCaretColor = true; copy.caretColor = PartyUiTheme.DeepOcean; }
            return copy;
        }

        private static TMP_Text Label(Button source, Transform parent, string text, float fontSize, FontStyles style, Color color)
        {
            var label = Instantiate(source.GetComponentInChildren<TMP_Text>(true), parent);
            label.text = text; label.fontSize = fontSize; label.fontStyle = style; label.color = color;
            label.alignment = TextAlignmentOptions.MidlineLeft; label.margin = Vector4.zero; label.raycastTarget = false;
            label.gameObject.SetActive(true); return label;
        }

        public void Render(bool busy, string status)
        { Open.interactable = Connect.interactable = Host.interactable = Port.interactable = Cancel.interactable = !busy; Status.text = status; }
        private void Show() { dialog.SetActive(true); Host.Select(); }
        public void Hide() { if (dialog != null) dialog.SetActive(false); }
        private void Submit() => JoinRequested?.Invoke(Host.text, Port.text);
        private void Wire() { if (Open == null) return; Open.onClick.AddListener(Show); Cancel.onClick.AddListener(Hide); Connect.onClick.AddListener(Submit); }
        private void OnEnable() => Wire();
        private void OnDisable() { if (Open == null) return; Open.onClick.RemoveListener(Show); Cancel.onClick.RemoveListener(Hide); Connect.onClick.RemoveListener(Submit); Hide(); }
        private void OnDestroy() { if (dialog != null) Destroy(dialog); }
    }
}
