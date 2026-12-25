using System;
using System.Threading;
using Mirror;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.UIElements;

namespace SmallArena.Client.UI
{
    /// <summary>Scene-owned display-name editor anchored to the MainMenu account header.</summary>
    public sealed class MainMenuProfileView : MonoBehaviour
    {
        private ClientAccountRuntime runtime;
        private RectTransform accountAnchor, settingsAnchor;
        private UnityEngine.UI.Image accountSurface;
        private CanvasGroup menuGroup;
        private GameObject caption;
        private bool captionWasActive;
        private UIDocument document;
        private AccountPanelResources panel;
        private VisualElement plate;
        private TextField nameField;
        private VisualElement defaultRow, editRow;
        private Label displayName;
        private Button editButton, confirmButton, cancelButton;
        private bool editing;
        private long editGeneration;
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
            accountAnchor = FindAnchorTransform("IdentityPill");
            settingsAnchor = FindAnchorTransform("SettingsButton");
            if (accountAnchor == null || settingsAnchor == null) return;
            accountSurface = accountAnchor.GetComponent<UnityEngine.UI.Image>();
            if (accountSurface != null) accountSurface.enabled = false;
            var captionTransform = accountAnchor.parent.Find("HeaderIdentity");
            if (captionTransform != null) { caption = captionTransform.gameObject; captionWasActive = caption.activeSelf; caption.SetActive(false); }
            menuGroup = GetComponent<CanvasGroup>();
            panel = new AccountPanelResources(800, scaleWithScreen: true);
            document = gameObject.AddComponent<UIDocument>(); document.panelSettings = panel.Settings;
            var root = document.rootVisualElement; root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1; root.style.unityFontDefinition = FontDefinition.FromSDFFont(panel.Font);
            root.AddToClassList("profile-root");
            root.AddToClassList("party-profile");
            plate = new VisualElement { name = "CharacterNameplate" }; plate.AddToClassList("profile-nameplate"); plate.AddToClassList("party-account-profile"); root.Add(plate);
            defaultRow = new VisualElement { name = "AccountDisplayRow" };
            defaultRow.AddToClassList("account-row");
            displayName = new Label { name = "AccountDisplayName", enableRichText = false };
            displayName.AddToClassList("account-display-name");
            defaultRow.Add(displayName);
            editButton = IconButton("EditDisplayName", "Edit display name", BeginEdit, 0);
            defaultRow.Add(editButton);
            plate.Add(defaultRow);
            editRow = new VisualElement { name = "AccountEditRow" };
            editRow.AddToClassList("account-row");
            nameField = new TextField { name = "MainMenuDisplayName", maxLength = 96, tooltip = "2-24 characters" };
            editRow.Add(nameField);
            confirmButton = IconButton("ConfirmDisplayName", "Save display name", Save, 1);
            cancelButton = IconButton("CancelDisplayName", "Cancel editing", () => EndEdit(true), 2);
            editRow.Add(confirmButton);
            editRow.Add(cancelButton);
            plate.Add(editRow);
            feedback = new Label { name = "DisplayNameFeedback", enableRichText = false }; feedback.AddToClassList("profile-feedback"); plate.Add(feedback);
            nameField.RegisterValueChangedCallback(e =>
            {
                if (e.target != nameField) return;
                ClearFeedback();
                nameField.RemoveFromClassList("invalid");
            });
            plate.RegisterCallback<KeyDownEvent>(e =>
            {
                if (!editing || saving) return;
                if (e.keyCode == KeyCode.Return && (e.target == nameField || nameField.Contains(e.target as VisualElement))) Save();
                else if (e.keyCode == KeyCode.Escape) EndEdit(true);
                else return;
                e.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            plate.RegisterCallback<NavigationCancelEvent>(e =>
            {
                if (!editing || saving) return;
                EndEdit(true);
                e.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            ClearFeedback();
            runtime.Store.Changed += QueueRefresh; Refresh();
        }
        private void QueueRefresh() => Interlocked.Exchange(ref changed, 1);
        private static Button IconButton(string name, string tooltip, Action click, int icon)
        {
            var button = new Button(click) { name = name, tooltip = tooltip };
            button.AddToClassList("account-icon-button");
            button.generateVisualContent += context =>
            {
                var painter = context.painter2D;
                var center = button.contentRect.center;
                var size = Mathf.Min(button.contentRect.width, button.contentRect.height) * 0.32f;
                if (!(size > 0f)) return;
                painter.strokeColor = button.resolvedStyle.color;
                painter.lineWidth = Mathf.Max(1.5f, size * 0.16f);
                painter.lineCap = LineCap.Round;
                painter.lineJoin = LineJoin.Round;
                painter.BeginPath();
                if (icon == 0)
                {
                    painter.MoveTo(center + new Vector2(-size, size));
                    painter.LineTo(center + new Vector2(-size * .7f, size * .25f));
                    painter.LineTo(center + new Vector2(size * .6f, -size));
                    painter.LineTo(center + new Vector2(size, -size * .6f));
                    painter.LineTo(center + new Vector2(-size * .25f, size * .7f));
                    painter.ClosePath();
                }
                else if (icon == 1)
                {
                    painter.MoveTo(center + new Vector2(-size, 0f));
                    painter.LineTo(center + new Vector2(-size * .25f, size * .65f));
                    painter.LineTo(center + new Vector2(size, -size * .65f));
                }
                else
                {
                    painter.MoveTo(center + new Vector2(-size * .7f, -size * .7f));
                    painter.LineTo(center + new Vector2(size * .7f, size * .7f));
                    painter.MoveTo(center + new Vector2(size * .7f, -size * .7f));
                    painter.LineTo(center + new Vector2(-size * .7f, size * .7f));
                }
                painter.Stroke();
            };
            return button;
        }
        private void ClearFeedback()
        {
            feedback.text = "";
            feedback.RemoveFromClassList("sa-saved");
            feedback.style.display = DisplayStyle.None;
            savedUntil = 0;
        }
        private void ShowFeedback(string message)
        {
            feedback.text = message;
            feedback.style.display = DisplayStyle.Flex;
        }
        private void ClearEditValidation()
        {
            if (feedback != null) ClearFeedback();
            nameField?.RemoveFromClassList("invalid");
        }
        private void AbandonEdit()
        {
            editing = false;
            request?.Cancel();
            ClearEditValidation();
        }
        private void BeginEdit()
        {
            if (!CanApply || saving || !runtime.OnlineAuthorized || runtime.Auth == null || runtime.Auth.IsEndingSession) return;
            editGeneration = runtime.Store.Generation;
            editing = true;
            ClearEditValidation();
            Refresh();
            nameField.schedule.Execute(() => { if (CanApply && editing && !saving) nameField.Focus(); });
        }
        private void EndEdit(bool restoreFocus)
        {
            if (saving) return;
            editing = false;
            ClearEditValidation();
            Refresh();
            if (restoreFocus) RestoreEditFocus();
        }
        private void RestoreEditFocus()
        {
            editButton.schedule.Execute(() => { if (CanApply && !editing && editButton.enabledSelf) editButton.Focus(); });
        }
        private void Refresh()
        {
            var session = runtime.Store.Current;
            var isGuest = runtime.IsGuest;
            var activeName = runtime.ActiveDisplayName;
            var allowed = !isGuest && session != null && runtime.Auth != null && !runtime.Auth.IsEndingSession && runtime.OnlineAuthorized;
            if (editing && (!allowed || editGeneration != runtime.Store.Generation))
                AbandonEdit();
            displayName.text = string.IsNullOrEmpty(activeName) ? "SIGN IN" : activeName;
            displayName.tooltip = displayName.text;
            if (!editing) nameField.SetValueWithoutNotify(string.IsNullOrEmpty(activeName) ? "Player" : activeName);
            plate.EnableInClassList("account-editing", editing);
            defaultRow.style.display = editing ? DisplayStyle.None : DisplayStyle.Flex;
            editRow.style.display = editing ? DisplayStyle.Flex : DisplayStyle.None;
            editButton.style.display = isGuest ? DisplayStyle.None : DisplayStyle.Flex;
            editButton.SetEnabled(allowed && !saving);
            nameField.isReadOnly = !allowed || saving;
            confirmButton.SetEnabled(allowed && !saving);
            cancelButton.SetEnabled(!saving);
        }
        private void LateUpdate()
        {
            if (!CanApply || plate == null) return;
            if (savedUntil > 0 && Time.realtimeSinceStartupAsDouble >= savedUntil) ClearFeedback();
            if (Interlocked.Exchange(ref changed, 0) != 0) Refresh();
            var visible = accountAnchor != null && accountAnchor.gameObject.activeInHierarchy && !NetworkClient.active && !NetworkServer.active
                && (menuGroup == null || menuGroup.interactable);
            plate.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) { if (editing || saving) { AbandonEdit(); Refresh(); } else request?.Cancel(); return; }
            var root = document.rootVisualElement;
            if (root.panel == null) return;
            var rootW = root.layout.width;
            var rootH = root.layout.height;
            if (float.IsNaN(rootW) || rootW <= 1f || float.IsNaN(rootH) || rootH <= 1f) return;
            var normTopY = 1f - settingsAnchor.anchorMax.y;
            var width = (accountAnchor.anchorMax.x - accountAnchor.anchorMin.x) * rootW;
            var headerHeight = (settingsAnchor.anchorMax.y - settingsAnchor.anchorMin.y) * rootH;
            // The editor grows toward the empty header space. Keep the Settings edge and the default pill unchanged.
            if (editing) width = Mathf.Min((accountAnchor.anchorMax.x - 0.39f) * rootW, Mathf.Max(width, 300f));
            plate.style.width = width;
            plate.style.minHeight = editing ? headerHeight : 0f;
            plate.style.height = editing ? new StyleLength(StyleKeyword.Auto) : new StyleLength(headerHeight);
            plate.style.left = accountAnchor.anchorMax.x * rootW - width;
            plate.style.top = normTopY * rootH;
        }

        private RectTransform FindAnchorTransform(string name)
        {
            foreach (var rect in GetComponentsInChildren<RectTransform>(true))
                if (rect.name == name) return rect;
            return null;
        }
        public async void Save()
        {
            if (!CanApply || !editing || saving || runtime.Auth == null || !runtime.OnlineAuthorized || editGeneration != runtime.Store.Generation) return;
            var value = nameField.value.Trim(); var error = AuthInputValidator.ValidateDisplayName(value);
            if (error.Length > 0) { ShowFeedback(error); nameField.AddToClassList("invalid"); return; }
            if (value == runtime.Store.Current?.DisplayName) { EndEdit(true); return; }
            var operation = new CancellationTokenSource(); request = operation; saving = true;
            var epoch = runtime.Store.Generation; ShowFeedback("Saving..."); Refresh();
            try
            {
                await runtime.Auth.UpdateDisplayNameAsync(value, operation.Token);
                if (CanApply && !operation.IsCancellationRequested && runtime.Store.Generation == epoch)
                { editing = false; ShowFeedback("Saved"); feedback.AddToClassList("sa-saved"); savedUntil = Time.realtimeSinceStartupAsDouble + 2; }
            }
            catch (ClientServiceException failure)
            { if (CanApply && !operation.IsCancellationRequested && runtime.Store.Generation == epoch) ShowFeedback(failure.Message + (failure.RetryAfterSeconds > 0 ? " Retry in " + failure.RetryAfterSeconds + "s." : "")); }
            catch (Exception failure) when (failure is OperationCanceledException || failure is System.Net.Http.HttpRequestException || failure is ArgumentException)
            { if (CanApply && !operation.IsCancellationRequested && runtime.Store.Generation == epoch) ShowFeedback("Name could not be saved. Please try again."); }
            finally
            {
                if (request == operation) { request = null; saving = false; if (CanApply) { Refresh(); if (!editing && editButton.enabledSelf) RestoreEditFocus(); } }
                operation.Dispose();
            }
        }
        private void OnDisable()
        {
            if (!ReferenceEquals(runtime, null)) runtime.Store.Changed -= QueueRefresh;
            AbandonEdit();
            if (caption != null) caption.SetActive(captionWasActive);
            if (accountSurface != null) accountSurface.enabled = true;
            if (document != null) document.enabled = false;
        }
        private void OnEnable()
        {
            if (runtime == null || document == null) return;
            if (caption != null) caption.SetActive(false);
            if (accountSurface != null) accountSurface.enabled = false;
            runtime.Store.Changed -= QueueRefresh; runtime.Store.Changed += QueueRefresh;
            document.enabled = true;
            var root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1;
            root.style.unityFontDefinition = FontDefinition.FromSDFFont(panel.Font);
            root.AddToClassList("profile-root");
            root.AddToClassList("party-profile");
            if (plate.parent != root) root.Add(plate);
            QueueRefresh();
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
