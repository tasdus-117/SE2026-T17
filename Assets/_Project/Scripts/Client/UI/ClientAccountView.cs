using System;
using System.Threading;
using Mirror;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.TextCore.Text;
using ToolkitButton = UnityEngine.UIElements.Button;

namespace SmallArena.Client.UI
{
    /// <summary>Runtime UI Toolkit account gate; no scene-auth fields or persisted credentials.</summary>
    public sealed class ClientAccountView : MonoBehaviour
    {
        private ClientAccountRuntime runtime;
        private UIDocument document;
        private PanelSettings settings;
        private PanelTextSettings textSettings;
        [Serializable] private sealed class DefaultFontBinding { public FontAsset m_DefaultFontAsset; }
        private FontAsset fontAsset;
        private int mainThread, refreshPending, viewGeneration;
        private bool disposed;
        private void Awake() => mainThread = Thread.CurrentThread.ManagedThreadId;
        private void QueueRefresh() => Interlocked.Exchange(ref refreshPending, 1);
        private bool CanApply(int generation) => Thread.CurrentThread.ManagedThreadId == mainThread
            && this != null && !disposed && isActiveAndEnabled && generation == viewGeneration && document != null;
        private static PanelTextSettings CreateTextSettings(FontAsset defaultFont)
        {
            var result = ScriptableObject.CreateInstance<PanelTextSettings>();
            // Unity 6000.6 ATG still reads this serialized default; its C# setter is obsolete.
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new DefaultFontBinding { m_DefaultFontAsset = defaultFont }), result);
            return result;
        }
        private VisualElement modal, form;
        private Label message, title, usernameError, displayError, passwordError, passwordHint;
        private TextField username, displayName, password;
        private ToolkitButton submit, loginTab, registerTab, guest;
        private CancellationTokenSource request;
        private bool register, busy, endingSession;
        private bool usernameTouched, displayTouched, passwordTouched;
        private double retryAt;
        private int lastRetry;
        private string retryReason = "";
        public bool GateVisible => modal != null && modal.style.display != DisplayStyle.None;
        public void Bind(ClientAccountRuntime service)
        {
            if (Thread.CurrentThread.ManagedThreadId != mainThread) throw new InvalidOperationException("Bind account visuals on the Unity main thread.");
            if (!ClientAccountRuntime.CanCreateAccountView) return;
            if (disposed) throw new ObjectDisposedException(nameof(ClientAccountView));
            if (!ReferenceEquals(runtime, null)) runtime.Store.Changed -= QueueRefresh;
            runtime = service ?? throw new ArgumentNullException(nameof(service));
            if (!isActiveAndEnabled) return;
            runtime.Store.Changed += QueueRefresh;
            if (document == null || document.rootVisualElement == null || document.rootVisualElement.childCount == 0) Build();
            Refresh();
        }
        private void Build()
        {
            if (settings == null)
            {
                // Text jobs must receive a prepared FontAsset, never lazily resolve Font.GetDefault on a worker.
                var theme = Resources.Load<ThemeStyleSheet>("UI/AccountTheme");
                var sourceFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (theme == null || sourceFont == null) throw new InvalidOperationException("Account UI requires its theme and default font.");
                // Built-in LegacyRuntime has no embedded font face; resolve its OS fallback explicitly.
                fontAsset = FontAsset.CreateFontAsset(sourceFont.fontNames[0], "Regular");
                if (fontAsset == null) throw new InvalidOperationException("Account UI requires an available system font.");
                fontAsset.TryAddCharacters("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 .,!?-_/():", out _);
                textSettings = CreateTextSettings(fontAsset);
                settings = ScriptableObject.CreateInstance<PanelSettings>();
                settings.themeStyleSheet = theme; settings.textSettings = textSettings;
                settings.sortingOrder = 900;
                settings.scaleMode = PanelScaleMode.ScaleWithScreenSize; settings.referenceResolution = new Vector2Int(1920, 1080);
            }
            if (document == null) document = gameObject.AddComponent<UIDocument>();
            document.enabled = true; document.panelSettings = settings;
            var root = document.rootVisualElement; root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1; root.style.color = Color.white;
            root.style.unityFontDefinition = FontDefinition.FromSDFFont(fontAsset);
            root.AddToClassList("account-root");
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("account-scroll"); root.Add(scroll);
            modal = new VisualElement { name = "AccountGate" }; modal.AddToClassList("account-screen"); scroll.Add(modal);
            form = new VisualElement { name = "AccountCard" }; form.AddToClassList("account-card"); modal.Add(form);
            var brand = new Label("SMALL ARENA"); brand.AddToClassList("account-brand"); form.Add(brand);
            var subtitle = new Label("Account & Online Access"); subtitle.AddToClassList("account-subtitle"); form.Add(subtitle);
            var tabs = new VisualElement(); tabs.AddToClassList("account-tabs"); form.Add(tabs);
            loginTab = Button("Login", () => SelectMode(false)); registerTab = Button("Register", () => SelectMode(true));
            tabs.Add(loginTab); tabs.Add(registerTab);
            title = new Label(); title.AddToClassList("account-title"); form.Add(title);
            username = Field("Username", "AuthUsername"); displayName = Field("Display Name", "AuthDisplayName"); password = Field("Passphrase (15-128 chars)", "AuthPassword");
            password.isPasswordField = true;
            usernameError = FieldError(username); displayError = FieldError(displayName); passwordError = FieldError(password);
            passwordHint = new Label(); passwordHint.AddToClassList("account-helper"); form.Add(passwordHint);
            message = new Label { name = "AuthFeedback", enableRichText = false, focusable = true }; message.AddToClassList("account-feedback"); form.Add(message);
            submit = Button("Sign In", Submit); submit.name = "AuthSubmit"; submit.AddToClassList("btn-primary"); form.Add(submit);
            var divider = new Label("or"); divider.AddToClassList("account-divider"); form.Add(divider);
            guest = Button("Continue as Guest", EnterGuest); guest.name = "AuthGuest"; guest.AddToClassList("account-secondary"); form.Add(guest);
            var guestHint = new Label("Offline / LAN / Direct Connect only. Online rooms require an account."); guestHint.AddToClassList("account-helper"); form.Add(guestHint);
            modal.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return && !busy) { Submit(); e.StopPropagation(); }
            }, TrickleDown.TrickleDown);
        }
        private Label FieldError(TextField field)
        {
            form.Add(field);
            var error = new Label { name = field.name + "Error", enableRichText = false }; error.AddToClassList("account-field-error"); form.Add(error);
            field.RegisterValueChangedCallback(_ => FieldEdited(field));
            field.RegisterCallback<FocusOutEvent>(_ => FieldEdited(field));
            return error;
        }
        private void FieldEdited(TextField field)
        {
            if (busy) return;
            if (field == username) usernameTouched = true;
            else if (field == displayName) displayTouched = true;
            else passwordTouched = true;
            ValidateFields(false); RenderForm();
        }
        private static ToolkitButton Button(string text, Action clicked) => new ToolkitButton(clicked) { text = text };
        private static TextField Field(string label, string name) => new TextField(label) { name = name, maxLength = 256 };
        public void SelectMode(bool registration)
        {
            if (busy || !CanApply(viewGeneration)) return;
            register = registration; password.SetValueWithoutNotify(""); message.text = "";
            usernameTouched = displayTouched = passwordTouched = false;
            usernameError.text = displayError.text = passwordError.text = "";
            username.RemoveFromClassList("invalid"); displayName.RemoveFromClassList("invalid"); password.RemoveFromClassList("invalid");
            RenderForm();
        }
        private bool FormReady => register
            ? AuthInputValidator.Validate(username.value.Trim(), displayName.value, password.value, true).Length == 0
            : AuthInputValidator.ValidateLogin(username.value, password.value).Length == 0;
        private bool ValidateFields(bool showAll = true)
        {
            var userError = string.IsNullOrWhiteSpace(username.value) ? "Enter your username."
                : AuthInputValidator.Validate(username.value.Trim(), "Player", "a valid long passphrase", false);
            var nameError = register ? AuthInputValidator.Validate("player", displayName.value, "a valid long passphrase", true) : "";
            var count = AuthInputValidator.PassphraseLength(password.value);
            var passError = !register ? (password.value.Length == 0 ? "Enter your password." : "")
                : count < 0 ? "Password contains invalid text."
                : count < 15 || count > 128 ? "Password must be 15-128 characters (currently " + count + "/" + (count < 15 ? 15 : 128) + ")." : "";
            if (showAll || usernameTouched) { usernameError.text = userError; username.EnableInClassList("invalid", userError.Length > 0); }
            if (showAll || displayTouched) { displayError.text = nameError; displayName.EnableInClassList("invalid", nameError.Length > 0); }
            if (showAll || passwordTouched) { passwordError.text = passError; password.EnableInClassList("invalid", passError.Length > 0); }
            if (showAll) usernameTouched = displayTouched = passwordTouched = true;
            return FormReady;
        }
        public void Open()
        {
            if (!CanApply(viewGeneration) || NetworkClient.active || NetworkServer.active) return;
            modal.style.display = DisplayStyle.Flex;
            register = false; retryAt = 0; message.text = runtime.Auth == null ? "Room service is not configured. Offline / LAN are available." : "Sign in for Online rooms. Guest can play Offline / LAN / Direct Connect.";
            RenderForm(); username.Focus();
        }
        private void RenderForm()
        {
            endingSession = runtime.Auth?.IsEndingSession == true;
            title.text = register ? "Create your account" : "Welcome back";
            password.label = register ? "Passphrase (15-128 chars)" : "Password";
            passwordHint.text = register ? "Use 15-128 characters. Spaces and paste are welcome." : "Enter your account password.";
            submit.text = endingSession ? "Signing out..." : busy ? "Please wait..." : register ? "Create Account" : "Sign In";
            loginTab.EnableInClassList("selected", !register); registerTab.EnableInClassList("selected", register);
            displayName.style.display = displayError.style.display = register ? DisplayStyle.Flex : DisplayStyle.None;
            submit.SetEnabled(FormReady && !busy && !endingSession && Time.realtimeSinceStartupAsDouble >= retryAt);
            username.SetEnabled(!busy); displayName.SetEnabled(!busy); password.SetEnabled(!busy);
            loginTab.SetEnabled(!busy); registerTab.SetEnabled(!busy); guest.SetEnabled(!busy);
        }
        private async void Submit()
        {
            if (!CanApply(viewGeneration) || busy || runtime.Auth?.IsEndingSession == true || Time.realtimeSinceStartupAsDouble < retryAt) return;
            if (!ValidateFields()) { message.text = "Please check the highlighted fields."; message.Focus(); return; }
            if (runtime.Auth == null) { message.text = "Room service is not configured. Offline / LAN are available through Guest."; return; }
            request?.Dispose(); request = new CancellationTokenSource(); var operation = request; var generation = viewGeneration;
            busy = true; RenderForm(); message.text = "Please wait...";
            var secret = password.value; password.SetValueWithoutNotify("");
            try
            {
                if (register)
                {
                    await runtime.Auth.RegisterAsync(username.value.Trim(), displayName.value, secret, operation.Token);
                    if (operation.IsCancellationRequested || !CanApply(generation)) return;
                    register = false; RenderForm();
                    await runtime.Auth.LoginAsync(username.value.Trim(), secret, operation.Token);
                    if (operation.IsCancellationRequested || !CanApply(generation)) return;
                    runtime.CompleteAccountSelection();
                }
                else
                {
                    await runtime.Auth.LoginAsync(username.value.Trim(), secret, operation.Token);
                    if (operation.IsCancellationRequested || !CanApply(generation)) return;
                    runtime.CompleteAccountSelection();
                }
            }
            catch (ClientServiceException failure)
            { if (!operation.IsCancellationRequested && CanApply(generation)) { ShowFieldFailure(failure.Message); lastRetry = -1; retryAt = failure.RetryAfterSeconds > 0 ? Time.realtimeSinceStartupAsDouble + failure.RetryAfterSeconds : 0; } }
            catch (ArgumentException failure) { if (!operation.IsCancellationRequested && CanApply(generation)) ShowFieldFailure(failure.Message); }
            catch (Exception failure) when (failure is OperationCanceledException || failure is System.Net.Http.HttpRequestException)
            { if (!operation.IsCancellationRequested && CanApply(generation)) message.text = "Service unavailable or timed out. Please try again."; }
            finally
            {
                secret = null;
                if (request == operation) { request = null; busy = false; if (CanApply(generation)) { RenderForm(); Refresh(); } }
                operation.Dispose();
            }
        }
        private void ShowFieldFailure(string reason)
        {
            message.text = retryReason = reason;
            usernameTouched = passwordTouched = true;
            usernameError.text = passwordError.text = reason;
            username.AddToClassList("invalid"); password.AddToClassList("invalid");
        }
        public void EnterGuest()
        {
            if (!CanApply(viewGeneration) || busy) return;
            runtime.CancelOnlineAction(); runtime.Store.EnterGuestMode(); runtime.CompleteAccountSelection();
        }
        private void CancelVisualRequest()
        {
            viewGeneration++; var pending = request; request = null; busy = false; pending?.Cancel();
        }
        public void Close()
        {
            if (!CanApply(viewGeneration)) return;
            CancelVisualRequest(); password.SetValueWithoutNotify(""); modal.style.display = DisplayStyle.None;
        }
        private void Refresh()
        {
            if (runtime == null || !CanApply(viewGeneration)) return;
            RenderForm();
        }
        private void Update()
        {
            if (!CanApply(viewGeneration)) return;
            if (endingSession != (runtime.Auth?.IsEndingSession == true)) RenderForm();
            if (Interlocked.Exchange(ref refreshPending, 0) != 0) Refresh();
            if (!GateVisible || retryAt <= 0) return;
            var remaining = Math.Max(0, (int)Math.Ceiling(retryAt - Time.realtimeSinceStartupAsDouble));
            if (remaining != lastRetry) { lastRetry = remaining; message.text = retryReason + (remaining > 0 ? " Retry in " + remaining + "s." : " You can retry now."); RenderForm(); }
        }
        private void OnEnable()
        {
            if (runtime == null || !ClientAccountRuntime.CanCreateAccountView) return;
            runtime.Store.Changed -= QueueRefresh; runtime.Store.Changed += QueueRefresh;
            Build(); Open(); Refresh();
        }
        private void OnDisable()
        {
            if (!ReferenceEquals(runtime, null)) runtime.Store.Changed -= QueueRefresh;
            CancelVisualRequest();
            if (password != null) password.SetValueWithoutNotify("");
            if (modal != null) modal.style.display = DisplayStyle.None;
            if (document != null) { document.rootVisualElement?.Clear(); document.enabled = false; }
        }
        private void OnDestroy()
        {
            disposed = true;
            if (!ReferenceEquals(runtime, null)) runtime.Store.Changed -= QueueRefresh;
            CancelVisualRequest();
            if (document != null) { document.rootVisualElement?.Clear(); document.enabled = false; document.panelSettings = null; Destroy(document); }
            if (settings != null) Destroy(settings);
            if (textSettings != null) Destroy(textSettings);
            if (fontAsset != null)
            {
                if (fontAsset.material != null) Destroy(fontAsset.material);
                if (fontAsset.atlasTextures != null) foreach (var atlas in fontAsset.atlasTextures) if (atlas != null) Destroy(atlas);
                Destroy(fontAsset);
            }
        }
    }
}
