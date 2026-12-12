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
            view.Open = CopyButton(button, owner.transform, "Direct Connect", 0, 0, 0);
            SaMenuLayout.Anchor(view.Open.transform, 0.04f, 0.852f, 0.22f, 0.902f);
            var openLabel = view.Open.GetComponentInChildren<TMP_Text>(true);
            if (openLabel != null) { openLabel.text = "DIRECT CONNECT"; openLabel.fontSize = 18f; openLabel.alignment = TextAlignmentOptions.Center; openLabel.margin = Vector4.zero; }
            PocketArenaStyle.EnsureBorder(view.Open.gameObject, PocketArenaStyle.Border);
            view.dialog = new GameObject("DirectConnectDialog", typeof(RectTransform), typeof(Image));
            view.dialog.transform.SetParent(parent, false);
            var box = (RectTransform)view.dialog.transform; box.anchorMin = box.anchorMax = box.pivot = new Vector2(.5f, .5f);
            box.sizeDelta = new Vector2(1040, 460); box.anchoredPosition = Vector2.zero;
            var boxImg = view.dialog.GetComponent<Image>();
            boxImg.color = PocketArenaStyle.Surface; boxImg.sprite = PocketArenaStyle.Angular; boxImg.type = Image.Type.Sliced;
            PocketArenaStyle.EnsureBorder(view.dialog, PocketArenaStyle.Border);
            Label(button, view.dialog.transform, "Direct Connect — Host/IP and Port", 50, 25, 1000);
            Label(button, view.dialog.transform, "Host / IP", 50, 95, 650);
            Label(button, view.dialog.transform, "Port (default 7777)", 760, 95, 300);
            view.Host = CopyInput(input, view.dialog.transform, "Host", 50, 155, 650);
            view.Host.characterLimit = 253; view.Host.text = "127.0.0.1";
            view.Port = CopyInput(input, view.dialog.transform, "Port", 760, 155, 280);
            view.Port.contentType = TMP_InputField.ContentType.IntegerNumber; view.Port.characterLimit = 5; view.Port.text = "7777";
            view.Status = Label(button, view.dialog.transform, "", 50, 235, 1000);
            view.Status.fontSize = 23;
            view.Connect = CopyButton(button, view.dialog.transform, "Connect", 50, 350, 450);
            PocketArenaStyle.SaButton(view.Connect, true);
            view.Cancel = CopyButton(button, view.dialog.transform, "Cancel", 540, 350, 450);
            PocketArenaStyle.EnsureBorder(view.Cancel.gameObject, PocketArenaStyle.Border);
            view.dialog.AddComponent<ModalFocus>(); view.dialog.SetActive(false);
            if (view.isActiveAndEnabled) view.Wire();
            return view;
        }
        private static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(width, height); rect.localScale = Vector3.one;
        }
        private static Button CopyButton(Button source, Transform parent, string title, float x, float y, float width)
        {
            var copy = Instantiate(source, parent); copy.name = title; copy.onClick = new Button.ButtonClickedEvent();
            Place((RectTransform)copy.transform, x, y, width, 70); copy.gameObject.SetActive(true);
            copy.GetComponentInChildren<TMP_Text>(true).text = title; PocketArenaStyle.Button(copy);
            return copy;
        }
        private static TMP_InputField CopyInput(TMP_InputField source, Transform parent, string name, float x, float y, float width)
        {
            var copy = Instantiate(source, parent); copy.name = name; copy.onValueChanged = new TMP_InputField.OnChangeEvent();
            copy.onEndEdit = new TMP_InputField.SubmitEvent(); copy.contentType = TMP_InputField.ContentType.Standard;
            Place((RectTransform)copy.transform, x, y, width, 70); copy.gameObject.SetActive(true);
            var copyBg = copy.GetComponent<Image>();
            if (copyBg != null) { copyBg.color = PocketArenaStyle.Background; copyBg.sprite = PocketArenaStyle.Angular; copyBg.type = Image.Type.Sliced; }
            PocketArenaStyle.EnsureBorder(copy.gameObject, PocketArenaStyle.Border);
            foreach (var txt in copy.GetComponentsInChildren<TMP_Text>(true)) { txt.fontSize = 26f; txt.characterSpacing = 0f; txt.alignment = TextAlignmentOptions.MidlineLeft; txt.margin = new Vector4(16, 0, 12, 0); txt.color = PocketArenaStyle.Text; }
            return copy;
        }
        private static TMP_Text Label(Button source, Transform parent, string text, float x, float y, float width)
        {
            var label = Instantiate(source.GetComponentInChildren<TMP_Text>(true), parent);
            label.text = text; label.fontSize = 27; label.color = PocketArenaStyle.Text; label.raycastTarget = false;
            Place(label.rectTransform, x, y, width, 60); label.gameObject.SetActive(true); return label;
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
