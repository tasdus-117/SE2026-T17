using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Unified Party Casual confirmation modal for destructive/irreversible client actions.</summary>
    public sealed class ConfirmDialogView : MonoBehaviour
    {
        private static int dismissedFrame = -1;

        public static ConfirmDialogView Active { get; private set; }
        public static bool IsAnyOpen => Active != null && Active.IsOpen;
        public static bool WasDismissedThisFrame => dismissedFrame == Time.frameCount;

        private Action onConfirm;
        private Action onCancel;
        private InputAction cancelAction;
        private bool resolved;
        private Component owner = null;

        public bool IsOpen => this != null && gameObject.activeSelf && !resolved;
        public TMP_Text TitleText { get; private set; }
        public TMP_Text MessageText { get; private set; }
        public Button ConfirmButton { get; private set; }
        public Button CancelButton { get; private set; }
        public RectTransform CardRect { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatic()
        {
            Active = null;
            dismissedFrame = -1;
        }

        public static ConfirmDialogView Show(
            string title,
            string message,
            string confirmLabel,
            string cancelLabel,
            Action onConfirm,
            Action onCancel = null)
            => Show(null, title, message, confirmLabel, cancelLabel, onConfirm, onCancel);

        public static ConfirmDialogView Show(
            Component owner,
            string title,
            string message,
            string confirmLabel,
            string cancelLabel,
            Action onConfirm,
            Action onCancel = null)
        {
#if UNITY_SERVER
            return null;
#else
            if (IsAnyOpen) return null;

            var rootObj = new GameObject(
                "ConfirmDialogOverlay",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            SceneManager.MoveGameObjectToScene(rootObj, SceneManager.GetActiveScene());

            var canvas = rootObj.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1050;
            PocketArenaStyle.Scale(rootObj.GetComponent<CanvasScaler>());

            var view = rootObj.AddComponent<ConfirmDialogView>();
            view.owner = owner;
            view.onConfirm = onConfirm;
            view.onCancel = onCancel;
            view.Build(
                string.IsNullOrWhiteSpace(title) ? "CONFIRM" : title.Trim(),
                string.IsNullOrWhiteSpace(message) ? "Are you sure you want to continue?" : message.Trim(),
                string.IsNullOrWhiteSpace(confirmLabel) ? "CONFIRM" : confirmLabel.Trim(),
                string.IsNullOrWhiteSpace(cancelLabel) ? "CANCEL" : cancelLabel.Trim());

            Active = view;
            SceneNavigation.ShowMenuCursor();
            rootObj.AddComponent<ModalFocus>();
            if (EventSystem.current != null && view.CancelButton != null)
                EventSystem.current.SetSelectedGameObject(view.CancelButton.gameObject);
            return view;
#endif
        }

        public static void DismissActive()
        {
            if (Active != null) Active.Cancel();
        }

        public static void DismissOwned(Component owner)
        {
            if (owner != null && Active != null && ReferenceEquals(Active.owner, owner)) Active.Cancel();
        }

        private void Build(string title, string message, string confirmLabel, string cancelLabel)
        {
            var scrim = new GameObject("Scrim", typeof(RectTransform), typeof(Image));
            scrim.transform.SetParent(transform, false);
            var scrimRect = (RectTransform)scrim.transform;
            scrimRect.anchorMin = Vector2.zero;
            scrimRect.anchorMax = Vector2.one;
            scrimRect.offsetMin = scrimRect.offsetMax = Vector2.zero;
            var scrimImg = scrim.GetComponent<Image>();
            scrimImg.color = new Color(37f / 255f, 61f / 255f, 96f / 255f, 0.62f);
            scrimImg.raycastTarget = true;

            var card = new GameObject("ConfirmCard", typeof(RectTransform), typeof(Image));
            card.transform.SetParent(transform, false);
            CardRect = (RectTransform)card.transform;
            CardRect.anchorMin = CardRect.anchorMax = CardRect.pivot = new Vector2(0.5f, 0.5f);
            CardRect.anchoredPosition = Vector2.zero;
            CardRect.sizeDelta = new Vector2(600f, 310f);
            PartyUiTheme.StyleCard(card.GetComponent<Image>(), PartyUiTheme.WarmCream);
            PartyUiTheme.EnsureOutline(card, PartyUiTheme.SoftCoral, new Vector2(2f, -2f));

            var bar = new GameObject("AccentBar", typeof(RectTransform), typeof(Image));
            bar.transform.SetParent(card.transform, false);
            var barRect = (RectTransform)bar.transform;
            barRect.anchorMin = new Vector2(0.04f, 1f);
            barRect.anchorMax = new Vector2(0.96f, 1f);
            barRect.pivot = new Vector2(0.5f, 1f);
            barRect.anchoredPosition = Vector2.zero;
            barRect.sizeDelta = new Vector2(0f, 6f);
            var barImg = bar.GetComponent<Image>();
            barImg.color = PartyUiTheme.SoftCoral;
            barImg.raycastTarget = false;

            TitleText = CreateLabel(card.transform, "ConfirmTitle", title, 28f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.Center);
            SaMenuLayout.Anchor(TitleText.transform, 0.06f, 0.09f, 0.94f, 0.27f);

            MessageText = CreateLabel(card.transform, "ConfirmMessage", message, 20f, FontStyles.Normal, PartyUiTheme.OceanMuted, TextAlignmentOptions.Center);
            MessageText.textWrappingMode = TextWrappingModes.Normal;
            SaMenuLayout.Anchor(MessageText.transform, 0.07f, 0.28f, 0.93f, 0.64f);

            CancelButton = CreateButton(card.transform, "CancelButton", cancelLabel, isDanger: false);
            SaMenuLayout.Anchor(CancelButton.transform, 0.07f, 0.69f, 0.47f, 0.89f);
            CancelButton.onClick.AddListener(Cancel);

            ConfirmButton = CreateButton(card.transform, "ConfirmButton", confirmLabel, isDanger: true);
            SaMenuLayout.Anchor(ConfirmButton.transform, 0.53f, 0.69f, 0.93f, 0.89f);
            ConfirmButton.onClick.AddListener(Confirm);

            cancelAction = new InputAction("ConfirmDialogCancel", InputActionType.Button, "<Keyboard>/escape");
            cancelAction.performed += OnEscapePerformed;
            cancelAction.Enable();
        }

        private void OnEscapePerformed(InputAction.CallbackContext context)
        {
            if (!resolved) Cancel();
        }

        private static TMP_Text CreateLabel(Transform parent, string name, string text, float fontSize, FontStyles style, Color color, TextAlignmentOptions align)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            obj.transform.SetParent(parent, false);
            var label = obj.GetComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = fontSize;
            label.fontStyle = style;
            label.color = color;
            label.alignment = align;
            label.raycastTarget = false;
            label.richText = false;
            label.enableAutoSizing = false;
            return label;
        }

        private static Button CreateButton(Transform parent, string name, string labelText, bool isDanger)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            obj.transform.SetParent(parent, false);
            var label = CreateLabel(obj.transform, "Label", labelText, 21f, FontStyles.Bold, isDanger ? PartyUiTheme.SurfaceHighlight : PartyUiTheme.DeepOcean, TextAlignmentOptions.Center);
            var labelRect = label.rectTransform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;

            var button = obj.GetComponent<Button>();
            if (isDanger) PartyUiTheme.StyleDangerButton(button, labelText, 21f);
            else PartyUiTheme.StyleNeutralButton(button, labelText, 21f);
            label.alignment = TextAlignmentOptions.Center;
            label.margin = Vector4.zero;
            (button.GetComponent<SaRoomCard>() ?? button.gameObject.AddComponent<SaRoomCard>()).UsePartyTheme();
            ClientAudioController.RegisterButton(button);
            return button;
        }

        private void DisableCancelAction()
        {
            if (cancelAction == null) return;
            cancelAction.performed -= OnEscapePerformed;
            cancelAction.Disable();
        }

        private void DisposeCancelAction()
        {
            if (cancelAction == null) return;
            cancelAction.performed -= OnEscapePerformed;
            cancelAction.Disable();
            cancelAction.Dispose();
            cancelAction = null;
        }

        public void Confirm()
        {
            if (resolved) return;
            resolved = true;
            dismissedFrame = Time.frameCount;
            var callback = onConfirm;
            CleanupAndDestroy();
            callback?.Invoke();
        }

        public void Cancel()
        {
            if (resolved) return;
            resolved = true;
            dismissedFrame = Time.frameCount;
            var callback = onCancel;
            CleanupAndDestroy();
            callback?.Invoke();
        }

        private void CleanupAndDestroy()
        {
            DisableCancelAction();
            onConfirm = null;
            onCancel = null;
            if (ConfirmButton != null) ConfirmButton.onClick.RemoveListener(Confirm);
            if (CancelButton != null) CancelButton.onClick.RemoveListener(Cancel);
            if (ReferenceEquals(Active, this)) Active = null;
            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            resolved = true;
            DisposeCancelAction();
            onConfirm = null;
            onCancel = null;
            if (ConfirmButton != null) ConfirmButton.onClick.RemoveListener(Confirm);
            if (CancelButton != null) CancelButton.onClick.RemoveListener(Cancel);
            if (ReferenceEquals(Active, this)) Active = null;
        }
    }
}
