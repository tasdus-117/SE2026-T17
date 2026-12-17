using System;
using System.Threading;
using Mirror;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.UIElements;

namespace SmallArena.Client.UI
{
    /// <summary>Scene-owned nameplate following the existing uGUI character artwork; no account overlay.</summary>
    public sealed class MainMenuProfileView : MonoBehaviour
    {
        private ClientAccountRuntime runtime;
        private RectTransform artwork;
        private CanvasGroup menuGroup;
        private MainMenuController menuController;
        private GameObject caption;
        private bool captionWasActive;
        private UIDocument document;
        private AccountPanelResources panel;
        private VisualElement plate;
        private TextField nameField;
        private Label feedback;
        private CancellationTokenSource request;
        private int changed;
        private bool saving;
        private double savedUntil;
        private bool CanApply => this != null && isActiveAndEnabled && document != null;
        private void Start()
        {
            if (!ClientAccountRuntime.CanCreateAccountView) return;
            runtime = ClientAccountRuntime.Instance ?? ClientAccountRuntime.EnsureForMenu();
            if (runtime == null) return;
            artwork = FindAnchorTransform();
            if (artwork == null) return;
            var captionTransform = artwork.parent != null ? artwork.parent.Find("Caption") : null;
            if (captionTransform != null) { caption = captionTransform.gameObject; captionWasActive = caption.activeSelf; caption.SetActive(false); }
            menuGroup = GetComponent<CanvasGroup>();
            menuController = GetComponent<MainMenuController>();
            panel = new AccountPanelResources(800, scaleWithScreen: true);
            document = gameObject.AddComponent<UIDocument>(); document.panelSettings = panel.Settings;
            var root = document.rootVisualElement; root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1; root.style.unityFontDefinition = FontDefinition.FromSDFFont(panel.Font);
            root.AddToClassList("profile-root");
            root.AddToClassList("party-profile");
            plate = new VisualElement { name = "CharacterNameplate" }; plate.AddToClassList("profile-nameplate"); root.Add(plate);
            nameField = new TextField("DISPLAY NAME") { name = "MainMenuDisplayName", maxLength = 96, tooltip = "2-24 characters. Press Enter or leave the field to save." };
            plate.Add(nameField);
            feedback = new Label { name = "DisplayNameFeedback", enableRichText = false }; feedback.AddToClassList("profile-feedback"); plate.Add(feedback);
            nameField.RegisterValueChangedCallback(e =>
            {
                // Caption Label changes also bubble through TextField when Refresh changes its read-only caption.
                if (e.target != nameField) return;
                feedback.text = ""; feedback.RemoveFromClassList("sa-saved"); savedUntil = 0; nameField.RemoveFromClassList("invalid");
            });
            nameField.RegisterCallback<FocusOutEvent>(_ => Save());
            nameField.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Return) { Save(); e.StopPropagation(); } });
            runtime.Store.Changed += QueueRefresh; Refresh();
        }
        private void QueueRefresh() => Interlocked.Exchange(ref changed, 1);
        private void Refresh()
        {
            var session = runtime.Store.Current;
            var focused = nameField.focusController?.focusedElement as VisualElement;
            if (!saving && (session == null || focused == null || focused != nameField && !nameField.Contains(focused)))
                nameField.SetValueWithoutNotify(session?.DisplayName ?? "Guest");
            nameField.isReadOnly = session == null || runtime.Auth == null || runtime.Auth.IsEndingSession || saving;
            nameField.label = nameField.isReadOnly ? "GUEST" : "DISPLAY NAME  [EDIT]";
            if (session == null) { savedUntil = 0; feedback.RemoveFromClassList("sa-saved"); feedback.text = "Sign in to edit your Online name"; }
        }
        private void LateUpdate()
        {
            if (!CanApply || plate == null) return;
            if (savedUntil > 0 && Time.realtimeSinceStartupAsDouble >= savedUntil) { savedUntil = 0; feedback.text = ""; feedback.RemoveFromClassList("sa-saved"); }
            if (Interlocked.Exchange(ref changed, 0) != 0) Refresh();
            var visible = artwork != null && artwork.gameObject.activeInHierarchy && !NetworkClient.active && !NetworkServer.active
                && (menuGroup == null || menuGroup.interactable) && (menuController == null || !menuController.IsTutorialOpen);
            plate.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) { request?.Cancel(); return; }
            var root = document.rootVisualElement;
            if (root.panel == null) return;
            var rootW = root.layout.width;
            var rootH = root.layout.height;
            if (float.IsNaN(rootW) || rootW <= 1f || float.IsNaN(rootH) || rootH <= 1f) return;
            var normCenterX = (artwork.anchorMin.x + artwork.anchorMax.x) * 0.5f;
            var normTopY = 1f - artwork.anchorMax.y;
            var width = Mathf.Clamp((artwork.anchorMax.x - artwork.anchorMin.x) * rootW, 280f, 380f);
            var height = plate.layout.height;
            if (float.IsNaN(height) || height <= 0) height = 112f;
            var maxLeft = Mathf.Max(12f, rootW - width - 16f);
            var maxTop = Mathf.Max(12f, rootH - height - 16f);
            plate.style.width = width;
            plate.style.left = Mathf.Clamp(normCenterX * rootW - width * 0.5f, 12f, maxLeft);
            plate.style.top = Mathf.Clamp(normTopY * rootH, 12f, maxTop);
        }

        private RectTransform FindAnchorTransform()
        {
            foreach (var rect in GetComponentsInChildren<RectTransform>(true))
                if (rect.name == "NameplateAnchor") return rect;
            foreach (var rect in GetComponentsInChildren<RectTransform>(true))
                if (rect.name == "CharacterSpotlight") return rect;
            foreach (var image in GetComponentsInChildren<UnityEngine.UI.RawImage>(true))
                if (image.name == "CharacterArtwork") return image.rectTransform;
            return null;
        }
        public async void Save()
        {
            if (!CanApply || saving || runtime.Auth == null || !runtime.OnlineAuthorized) return;
            var value = nameField.value.Trim(); var error = AuthInputValidator.ValidateDisplayName(value);
            if (error.Length > 0) { feedback.text = error; nameField.AddToClassList("invalid"); return; }
            if (value == runtime.Store.Current?.DisplayName) return;
            var operation = new CancellationTokenSource(); request = operation; saving = true;
            var epoch = runtime.Store.Generation; feedback.text = "Saving..."; Refresh();
            try
            {
                await runtime.Auth.UpdateDisplayNameAsync(value, operation.Token);
                if (CanApply && !operation.IsCancellationRequested && runtime.Store.Generation == epoch)
                { feedback.text = "Saved"; feedback.AddToClassList("sa-saved"); savedUntil = Time.realtimeSinceStartupAsDouble + 2; }
            }
            catch (ClientServiceException failure)
            { if (CanApply && !operation.IsCancellationRequested && runtime.Store.Generation == epoch) feedback.text = failure.Message + (failure.RetryAfterSeconds > 0 ? " Retry in " + failure.RetryAfterSeconds + "s." : ""); }
            catch (Exception failure) when (failure is OperationCanceledException || failure is System.Net.Http.HttpRequestException || failure is ArgumentException)
            { if (CanApply && !operation.IsCancellationRequested && runtime.Store.Generation == epoch) feedback.text = "Name could not be saved. Please try again."; }
            finally
            {
                if (request == operation) { request = null; saving = false; if (CanApply) Refresh(); }
                operation.Dispose();
            }
        }
        private void OnDisable()
        {
            if (!ReferenceEquals(runtime, null)) runtime.Store.Changed -= QueueRefresh;
            request?.Cancel();
            if (caption != null) caption.SetActive(captionWasActive);
            if (document != null) document.enabled = false;
        }
        private void OnEnable()
        {
            if (runtime == null || document == null) return;
            if (caption != null) caption.SetActive(false);
            runtime.Store.Changed -= QueueRefresh; runtime.Store.Changed += QueueRefresh;
            document.enabled = true; QueueRefresh();
        }
        private void OnDestroy()
        {
            if (!ReferenceEquals(runtime, null)) runtime.Store.Changed -= QueueRefresh;
            request?.Cancel();
            if (document != null) { document.rootVisualElement?.Clear(); document.enabled = false; document.panelSettings = null; Destroy(document); }
            panel?.Dispose();
        }
    }
}
