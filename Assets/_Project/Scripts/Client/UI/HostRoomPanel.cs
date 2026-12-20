using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Party Casual Room Configuration Card for hosting LAN or Online rooms using existing IRoomBrowserPort contracts.</summary>
    public sealed class HostRoomPanel : MonoBehaviour
    {
        public TMP_InputField RoomName { get; private set; }
        public Button PublicButton { get; private set; }
        public Button PrivateButton { get; private set; }
        public Button Create { get; private set; }
        public Button Cancel { get; private set; }
        public TMP_Text ModeBadge { get; private set; }
        public TMP_Text CapacityBadge { get; private set; }
        public TMP_Text Status { get; private set; }
        public bool IsOpen => dialog != null && dialog.activeSelf;
        public bool IsPublic { get; private set; } = true;
        public bool OnlineMode { get; private set; }
        public bool VisibilitySectionVisible => PublicButton != null && PublicButton.gameObject.activeSelf;
        public event Action<string, bool> CreateRequested;
        private GameObject dialog;
        private RectTransform cardRect;
        private TMP_Text visibilityLabel;
        private TMP_Text visibilityHint;
        private string currentDefaultName = "Player's room";
        private bool customNameEdited;

        public static HostRoomPanel CreateView(Transform parent, TMP_InputField inputSource, Button buttonSource)
        {
            var owner = new GameObject("HostRoom", typeof(RectTransform), typeof(HostRoomPanel));
            owner.transform.SetParent(parent, false);
            owner.layer = parent.gameObject.layer;
            var rect = (RectTransform)owner.transform;
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var view = owner.GetComponent<HostRoomPanel>();

            view.dialog = new GameObject("HostRoomDialog", typeof(RectTransform), typeof(Image));
            view.dialog.transform.SetParent(parent, false);
            view.dialog.layer = parent.gameObject.layer;
            var bgRect = (RectTransform)view.dialog.transform;
            bgRect.anchorMin = Vector2.zero; bgRect.anchorMax = Vector2.one;
            bgRect.offsetMin = bgRect.offsetMax = Vector2.zero;
            var bgImg = view.dialog.GetComponent<Image>();
            bgImg.color = new Color(37f / 255f, 61f / 255f, 96f / 255f, 0.45f);
            bgImg.raycastTarget = true;

            var card = new GameObject("HostRoomCard", typeof(RectTransform), typeof(Image));
            card.transform.SetParent(view.dialog.transform, false);
            card.layer = parent.gameObject.layer;
            view.cardRect = (RectTransform)card.transform;
            SaMenuLayout.Anchor(card.transform, 0.25f, 0.17f, 0.75f, 0.83f);
            PartyUiTheme.StyleCard(card.GetComponent<Image>(), PartyUiTheme.WarmCream);

            var title = MakeLabel(buttonSource, card.transform, "HostTitle", "CREATE ROOM", 32f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.MidlineLeft);
            SaMenuLayout.Anchor(title.transform, 0.06f, 0.05f, 0.62f, 0.14f);

            var subtitle = MakeLabel(buttonSource, card.transform, "HostSubtitle", "Set up your next party!", 19f, FontStyles.Normal, PartyUiTheme.OceanMuted, TextAlignmentOptions.MidlineLeft);
            SaMenuLayout.Anchor(subtitle.transform, 0.06f, 0.135f, 0.62f, 0.20f);

            view.ModeBadge = MakePill(buttonSource, card.transform, "ModeBadge", "LAN ROOM", PartyUiTheme.GoldenAmber, PartyUiTheme.DeepOcean, 0.63f, 0.06f, 0.94f, 0.13f);
            view.CapacityBadge = MakePill(buttonSource, card.transform, "CapacityBadge", "4 PLAYERS MAX", PartyUiTheme.WarmNeutral, PartyUiTheme.DeepOcean, 0.63f, 0.14f, 0.94f, 0.20f);

            var nameLbl = MakeLabel(buttonSource, card.transform, "RoomNameLabel", "ROOM NAME", 18f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.MidlineLeft);
            SaMenuLayout.Anchor(nameLbl.transform, 0.06f, 0.23f, 0.94f, 0.29f);

            view.RoomName = CopyInput(inputSource, card.transform, "RoomNameInput");
            SaMenuLayout.Anchor(view.RoomName.transform, 0.06f, 0.30f, 0.94f, 0.415f);
            view.RoomName.characterLimit = 64; // Up to 32 Unicode scalars can occupy 64 UTF-16 code units.
            view.RoomName.SetTextWithoutNotify(view.currentDefaultName);
            if (view.RoomName.placeholder is TMP_Text ph) { ph.text = view.currentDefaultName; ph.color = PartyUiTheme.OceanMuted; }

            view.visibilityLabel = MakeLabel(buttonSource, card.transform, "VisibilityLabel", "VISIBILITY", 18f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.MidlineLeft);
            SaMenuLayout.Anchor(view.visibilityLabel.transform, 0.06f, 0.44f, 0.94f, 0.50f);

            view.PublicButton = CopyButton(buttonSource, card.transform, "PublicButton", "PUBLIC");
            SaMenuLayout.Anchor(view.PublicButton.transform, 0.06f, 0.51f, 0.485f, 0.61f);
            view.PrivateButton = CopyButton(buttonSource, card.transform, "PrivateButton", "PRIVATE");
            SaMenuLayout.Anchor(view.PrivateButton.transform, 0.515f, 0.51f, 0.94f, 0.61f);

            view.visibilityHint = MakeLabel(buttonSource, card.transform, "VisibilityHint",
                "Visible in the online room list. Players can join from the list or by room code.",
                17f, FontStyles.Normal, PartyUiTheme.OceanMuted, TextAlignmentOptions.MidlineLeft);
            view.visibilityHint.textWrappingMode = TextWrappingModes.Normal;
            SaMenuLayout.Anchor(view.visibilityHint.transform, 0.06f, 0.62f, 0.94f, 0.695f);

            view.Status = MakeLabel(buttonSource, card.transform, "HostStatus", "", 19f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.MidlineLeft);
            view.Status.textWrappingMode = TextWrappingModes.Normal;
            SaMenuLayout.Anchor(view.Status.transform, 0.06f, 0.695f, 0.94f, 0.79f);

            view.Create = CopyButton(buttonSource, card.transform, "CreateRoomConfirm", "CREATE ROOM");
            SaMenuLayout.Anchor(view.Create.transform, 0.06f, 0.81f, 0.56f, 0.935f);
            PartyUiTheme.StyleSecondaryButton(view.Create, "CREATE ROOM", 23f);
            CenterLabel(view.Create, PartyUiTheme.SurfaceHighlight);

            view.Cancel = CopyButton(buttonSource, card.transform, "CancelHostRoom", "CANCEL");
            SaMenuLayout.Anchor(view.Cancel.transform, 0.59f, 0.81f, 0.94f, 0.935f);
            PartyUiTheme.StyleNeutralButton(view.Cancel, "CANCEL", 22f);
            CenterLabel(view.Cancel, PartyUiTheme.DeepOcean);

            foreach (var control in new Selectable[] { view.RoomName, view.PublicButton, view.PrivateButton, view.Create, view.Cancel })
                (control.GetComponent<SaRoomCard>() ?? control.gameObject.AddComponent<SaRoomCard>()).UsePartyTheme();

            view.dialog.AddComponent<ModalFocus>();
            view.dialog.SetActive(false);
            view.ApplyVisibilityStyle();
            if (view.isActiveAndEnabled) view.Wire();
            return view;
        }

        public void Show(bool online, bool busy, string status, string defaultRoomName = null)
        {
            OnlineMode = online;
            IsPublic = true;
            var resolvedDefault = !string.IsNullOrWhiteSpace(defaultRoomName) ? defaultRoomName.Trim() : currentDefaultName;
            var identityChanged = !string.Equals(resolvedDefault, currentDefaultName, StringComparison.Ordinal);
            currentDefaultName = resolvedDefault;
            if (identityChanged) customNameEdited = false;
            if (RoomName != null)
            {
                if (RoomName.placeholder is TMP_Text ph) ph.text = resolvedDefault;
                if (!customNameEdited || string.IsNullOrWhiteSpace(RoomName.text))
                {
                    RoomName.SetTextWithoutNotify(resolvedDefault);
                    customNameEdited = false;
                }
            }
            if (Status != null) Status.text = "";
            dialog.SetActive(true);
            Render(online, busy, status);
            if (RoomName.interactable) RoomName.Select();
            else if (Create.interactable) Create.Select();
        }

        public void Hide() { if (dialog != null) dialog.SetActive(false); }

        public void Render(bool online, bool busy, string status)
        {
            OnlineMode = online;
            if (!online) IsPublic = true;
            if (ModeBadge != null) ModeBadge.text = online ? "ONLINE (DEDICATED)" : "LAN (LOCAL)";
            RoomName.interactable = !busy;
            if (visibilityLabel != null) visibilityLabel.gameObject.SetActive(online);
            if (PublicButton != null) { PublicButton.gameObject.SetActive(online); PublicButton.interactable = !busy && online; }
            if (PrivateButton != null) { PrivateButton.gameObject.SetActive(online); PrivateButton.interactable = !busy && online; }
            if (visibilityHint != null)
            {
                visibilityHint.gameObject.SetActive(online);
                visibilityHint.text = IsPublic
                    ? "Visible in the online room list. Players can join from the list or by room code."
                    : "Hidden from the online room list. Share the room code with friends.";
            }
            if (cardRect != null)
            {
                if (online)
                {
                    SaMenuLayout.Anchor(cardRect, 0.25f, 0.17f, 0.75f, 0.83f);
                    SaMenuLayout.Anchor(Status.transform, 0.06f, 0.70f, 0.94f, 0.79f);
                    SaMenuLayout.Anchor(Create.transform, 0.06f, 0.81f, 0.56f, 0.935f);
                    SaMenuLayout.Anchor(Cancel.transform, 0.59f, 0.81f, 0.94f, 0.935f);
                }
                else
                {
                    SaMenuLayout.Anchor(cardRect, 0.25f, 0.24f, 0.75f, 0.76f);
                    SaMenuLayout.Anchor(Status.transform, 0.06f, 0.46f, 0.94f, 0.61f);
                    SaMenuLayout.Anchor(Create.transform, 0.06f, 0.67f, 0.56f, 0.86f);
                    SaMenuLayout.Anchor(Cancel.transform, 0.59f, 0.67f, 0.94f, 0.86f);
                }
            }
            Create.interactable = !busy;
            Cancel.interactable = true;
            ApplyVisibilityStyle();
            if (Status != null && !string.IsNullOrEmpty(status))
            {
                Status.text = status;
                Status.color = status.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0
                    || status.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0
                    || status.IndexOf("unavailable", StringComparison.OrdinalIgnoreCase) >= 0
                    ? PartyUiTheme.SoftCoral : PartyUiTheme.DeepOcean;
            }
            CenterLabel(Create, Create.interactable ? PartyUiTheme.SurfaceHighlight : PartyUiTheme.DisabledText);
        }

        private void SelectPublic() { if (!OnlineMode) return; IsPublic = true; ApplyVisibilityStyle(); Render(OnlineMode, !Create.interactable, ""); }
        private void SelectPrivate() { if (!OnlineMode) return; IsPublic = false; ApplyVisibilityStyle(); Render(OnlineMode, !Create.interactable, ""); }

        private void ApplyVisibilityStyle()
        {
            PartyUiTheme.StyleNeutralButton(PublicButton, "PUBLIC", 20f);
            PartyUiTheme.StyleNeutralButton(PrivateButton, "PRIVATE", 20f);
            if (IsPublic) PartyUiTheme.StylePrimaryButton(PublicButton, "PUBLIC", 20f);
            else PartyUiTheme.StylePrimaryButton(PrivateButton, "PRIVATE", 20f);
            CenterLabel(PublicButton, PublicButton.interactable ? PartyUiTheme.DeepOcean : PartyUiTheme.DisabledText);
            CenterLabel(PrivateButton, PrivateButton.interactable ? PartyUiTheme.DeepOcean : PartyUiTheme.DisabledText);
        }

        private void OnRoomNameChanged(string value)
        {
            customNameEdited = !string.IsNullOrWhiteSpace(value)
                && !string.Equals(value.Trim(), currentDefaultName, StringComparison.Ordinal);
        }

        private void Submit()
        {
            if (!Create.interactable) return;
            var trimmed = RoomName != null ? RoomName.text.Trim() : currentDefaultName;
            if (SmallArena.Domain.AuthInputValidator.ValidateRoomName(trimmed).Length > 0)
            {
                if (Status != null) { Status.text = SmallArena.Domain.AuthInputValidator.ValidateRoomName(trimmed); Status.color = PartyUiTheme.SoftCoral; }
                return;
            }
            if (Status != null) { Status.text = "Creating room..."; Status.color = PartyUiTheme.DeepOcean; }
            customNameEdited = false;
            CreateRequested?.Invoke(trimmed, OnlineMode ? IsPublic : true);
        }

        private static TMP_Text MakePill(Button src, Transform parent, string name, string text, Color bg, Color fg, float x0, float y0, float x1, float y1)
        {
            var pill = new GameObject(name, typeof(RectTransform), typeof(Image));
            pill.transform.SetParent(parent, false); pill.layer = parent.gameObject.layer;
            SaMenuLayout.Anchor(pill.transform, x0, y0, x1, y1);
            var img = pill.GetComponent<Image>(); img.raycastTarget = false;
            PartyUiTheme.StylePillSurface(img, bg);
            var lbl = MakeLabel(src, pill.transform, name + "Text", text, 15f, FontStyles.Bold, fg, TextAlignmentOptions.Center);
            SaMenuLayout.Anchor(lbl.transform, 0.04f, 0.04f, 0.96f, 0.96f);
            return lbl;
        }

        private static Button CopyButton(Button source, Transform parent, string name, string title)
        {
            var copy = Instantiate(source, parent); copy.name = name; copy.onClick = new Button.ButtonClickedEvent();
            ClientAudioController.RegisterButton(copy);
            copy.gameObject.SetActive(true);
            var label = copy.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = title;
            return copy;
        }

        private static TMP_InputField CopyInput(TMP_InputField source, Transform parent, string name)
        {
            var copy = Instantiate(source, parent); copy.name = name; copy.onValueChanged = new TMP_InputField.OnChangeEvent();
            copy.onEndEdit = new TMP_InputField.SubmitEvent(); copy.contentType = TMP_InputField.ContentType.Standard;
            copy.gameObject.SetActive(true);
            var bg = copy.GetComponent<Image>();
            if (bg != null) { bg.sprite = PartyUiTheme.ButtonSprite; bg.type = Image.Type.Sliced; bg.color = PartyUiTheme.SurfaceHighlight; }
            PartyUiTheme.EnsureOutline(copy.gameObject, PartyUiTheme.WarmNeutralBorder, new Vector2(2f, -2f));
            copy.customCaretColor = true; copy.caretColor = PartyUiTheme.DeepOcean;
            foreach (var txt in copy.GetComponentsInChildren<TMP_Text>(true))
            {
                txt.fontSize = 22f; txt.fontStyle = FontStyles.Normal; txt.characterSpacing = 0f;
                txt.alignment = TextAlignmentOptions.MidlineLeft; txt.margin = new Vector4(16f, 0f, 12f, 0f);
                txt.color = txt == copy.placeholder ? PartyUiTheme.OceanMuted : PartyUiTheme.DeepOcean;
            }
            return copy;
        }

        private static TMP_Text MakeLabel(Button source, Transform parent, string name, string text, float fontSize, FontStyles style, Color color, TextAlignmentOptions align)
        {
            var label = Instantiate(source.GetComponentInChildren<TMP_Text>(true), parent);
            label.name = name; label.text = text; label.fontSize = fontSize; label.fontStyle = style; label.color = color;
            label.alignment = align; label.margin = Vector4.zero; label.raycastTarget = false; label.richText = false;
            label.gameObject.SetActive(true);
            return label;
        }

        private static void CenterLabel(Button button, Color color)
        {
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label == null) return;
            label.alignment = TextAlignmentOptions.Center; label.margin = Vector4.zero; label.color = color;
        }

        private void Wire()
        {
            if (Create == null) return;
            if (RoomName != null) RoomName.onValueChanged.AddListener(OnRoomNameChanged);
            PublicButton.onClick.AddListener(SelectPublic);
            PrivateButton.onClick.AddListener(SelectPrivate);
            Create.onClick.AddListener(Submit);
            Cancel.onClick.AddListener(Hide);
        }

        private void OnEnable() => Wire();
        private void OnDisable()
        {
            if (Create == null) return;
            if (RoomName != null) RoomName.onValueChanged.RemoveListener(OnRoomNameChanged);
            PublicButton.onClick.RemoveListener(SelectPublic);
            PrivateButton.onClick.RemoveListener(SelectPrivate);
            Create.onClick.RemoveListener(Submit);
            Cancel.onClick.RemoveListener(Hide);
            Hide();
        }
        private void OnDestroy() { if (dialog != null) Destroy(dialog); }
    }
}
