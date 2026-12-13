using System;
using System.Threading;
using Mirror;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.UIElements;
using ToolkitButton = UnityEngine.UIElements.Button;

namespace SmallArena.Client.UI
{
    /// <summary>Runtime UI Toolkit account gate; no scene-auth fields or persisted credentials.</summary>
    public sealed class ClientAccountView : MonoBehaviour
    {
        private ClientAccountRuntime runtime;
        private UIDocument document;
        private AccountPanelResources panel;
        private int mainThread, refreshPending, viewGeneration;
        private bool disposed;
        private void Awake() => mainThread = Thread.CurrentThread.ManagedThreadId;
        private void QueueRefresh() => Interlocked.Exchange(ref refreshPending, 1);
        private bool CanApply(int generation) => Thread.CurrentThread.ManagedThreadId == mainThread
            && this != null && !disposed && isActiveAndEnabled && generation == viewGeneration && document != null;
        private VisualElement modal, form;
        private Label message, title, usernameError, passwordError, passwordHint;
        private TextField username, password;
        private ToolkitButton submit, loginTab, registerTab, guest;
        private CancellationTokenSource request;
        private bool register, busy, endingSession;
        private bool usernameTouched, passwordTouched;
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
            if (panel == null) panel = new AccountPanelResources(900);
            if (document == null) document = gameObject.AddComponent<UIDocument>();
            document.enabled = true; document.panelSettings = panel.Settings;
            var root = document.rootVisualElement; root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1; root.style.color = Color.white;
            root.style.unityFontDefinition = FontDefinition.FromSDFFont(panel.Font);
            root.AddToClassList("account-root");
            modal = new VisualElement { name = "AccountGate" }; modal.AddToClassList("account-screen"); root.Add(modal);
            modal.AddToClassList("sa-split-showcase");
            var left = new ScrollView(ScrollViewMode.Vertical) { name = "AuthPanel" }; left.AddToClassList("account-panel"); modal.Add(left);
            left.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            left.verticalScrollerVisibility = ScrollerVisibility.Auto;
            left.verticalScroller.slider.focusable = true;
            form = new VisualElement { name = "AccountCard" }; form.AddToClassList("account-card"); left.Add(form);
            left.AddToClassList("sa-scroll-dark"); form.AddToClassList("sa-panel");
            var brand = new Label("SMALL ARENA"); brand.AddToClassList("account-brand"); form.Add(brand);
            var subtitle = new Label("Account & Online Access"); subtitle.AddToClassList("account-subtitle"); form.Add(subtitle);
            var tabs = new VisualElement(); tabs.AddToClassList("account-tabs"); form.Add(tabs);
            loginTab = Button("Sign In", () => SelectMode(false)); registerTab = Button("Create Account", () => SelectMode(true));
            tabs.Add(loginTab); tabs.Add(registerTab);
            title = new Label(); title.AddToClassList("account-title"); form.Add(title);
            username = Field("Username", "AuthUsername"); password = Field("Password", "AuthPassword");
            password.isPasswordField = true;
            usernameError = FieldError(username); passwordError = FieldError(password);
            passwordHint = new Label(); passwordHint.AddToClassList("account-helper"); form.Add(passwordHint);
            message = new Label { name = "AuthFeedback", enableRichText = false, focusable = true }; message.AddToClassList("account-feedback"); form.Add(message);
            submit = Button("Sign In", Submit); submit.name = "AuthSubmit"; submit.AddToClassList("btn-primary"); form.Add(submit);
            submit.AddToClassList("sa-btn-primary");
            var divider = new Label("or"); divider.AddToClassList("account-divider"); form.Add(divider);
            guest = Button("Continue as Guest", EnterGuest); guest.name = "AuthGuest"; guest.AddToClassList("account-secondary"); form.Add(guest);
            guest.AddToClassList("sa-btn-secondary");
            var guestHint = new Label("Offline / LAN / Direct Connect only. Online rooms require an account."); guestHint.AddToClassList("account-helper"); form.Add(guestHint);
            BuildShowcase();
            modal.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return && !busy) { Submit(); e.StopPropagation(); }
            }, TrickleDown.TrickleDown);
        }
        private Label FieldError(TextField field)
        {
            field.AddToClassList("sa-input");
            form.Add(field);
            var error = new Label { name = field.name + "Error", enableRichText = false }; error.AddToClassList("account-field-error"); form.Add(error);
            field.RegisterValueChangedCallback(_ => FieldEdited(field));
            field.RegisterCallback<FocusOutEvent>(_ => FieldEdited(field));
            return error;
        }
        private void BuildShowcase()
        {
            var stage = new VisualElement { name = "AuthShowcase", pickingMode = PickingMode.Ignore };
            stage.AddToClassList("auth-showcase"); modal.Add(stage);
            var grid = new VisualElement(); grid.AddToClassList("showcase-grid"); stage.Add(grid);
            for (var i = 1; i <= 4; i++)
            {
                var line = new VisualElement(); line.AddToClassList("showcase-line"); line.style.top = Length.Percent(i * 20); grid.Add(line);
                var column = new VisualElement(); column.AddToClassList("showcase-column"); column.style.left = Length.Percent(i * 20); grid.Add(column);
            }
            var heading = new VisualElement { name = "ShowcaseHeading" }; heading.AddToClassList("showcase-heading"); stage.Add(heading);
            var kicker = new Label("SMALL CAST. BIG SCUFFLES."); kicker.AddToClassList("showcase-kicker"); heading.Add(kicker);
            var headline = new Label("A LITTLE\nARENA.\nA LOT OF CHAOS."); headline.AddToClassList("showcase-title"); heading.Add(headline);
            stage.RegisterCallback<GeometryChangedEvent>(e => headline.style.fontSize = Mathf.Clamp(Mathf.Min(e.newRect.width * .055f, e.newRect.height * .075f), 20, 64));
            var area = new VisualElement { name = "ShowcaseArtArea" }; area.AddToClassList("showcase-art-area"); stage.Add(area);
            var scene = new VisualElement { name = "ShowcaseHero" }; scene.AddToClassList("showcase-hero"); area.Add(scene);
            area.RegisterCallback<GeometryChangedEvent>(e =>
            {
                // The halo extends outside the 420x440 body; fit the entire 480x480 illustration.
                var scale = Mathf.Clamp01(Mathf.Min(e.newRect.width, e.newRect.height) / 480f);
                scene.style.scale = new Scale(new Vector3(scale, scale, 1));
                scene.style.right = 12 * scale;
            });
            foreach (var part in new[] { "halo", "platform", "shadow", "bean", "eye-left", "eye-right", "shine" })
            { var shape = new VisualElement { pickingMode = PickingMode.Ignore }; shape.AddToClassList("hero-" + part); scene.Add(shape); }
            var bottom = new VisualElement(); bottom.AddToClassList("showcase-bottom"); stage.Add(bottom);
            var footer = new Label("Quick rounds. Real rivals. Your arena."); footer.AddToClassList("showcase-footer"); bottom.Add(footer);
            var status = new Label("v" + Application.version + " / " + (runtime.Auth != null ? "Directory configured" : "Offline / LAN available"));
            status.AddToClassList("showcase-status"); bottom.Add(status);
            status.AddToClassList("sa-pill");
        }
        private void FieldEdited(TextField field)
        {
            if (busy) return;
            if (field == username) usernameTouched = true;
            else passwordTouched = true;
            ValidateFields(false); RenderForm();
        }
        private static ToolkitButton Button(string text, Action clicked) => new ToolkitButton(clicked) { text = text };
        private static TextField Field(string label, string name) => new TextField(label) { name = name, maxLength = 256 };
        public void SelectMode(bool registration)
        {
            if (busy || runtime.Auth?.IsEndingSession == true || !CanApply(viewGeneration)) return;
            register = registration; password.SetValueWithoutNotify(""); message.text = "";
            usernameTouched = passwordTouched = false;
            usernameError.text = passwordError.text = "";
            username.RemoveFromClassList("invalid"); password.RemoveFromClassList("invalid");
            ValidateFields(); RenderForm();
        }
        private AuthFormValidation Validation => AuthInputValidator.ValidateForm(username.value.Trim(), password.value, register);
        private bool FormReady => Validation.IsValid;
        private bool ValidateFields(bool showAll = true)
        {
            var validation = Validation;
            var userError = validation.UsernameError; var passError = validation.PasswordError;
            if (showAll || usernameTouched) { usernameError.text = userError; username.EnableInClassList("invalid", userError.Length > 0); }
            if (showAll || passwordTouched) { passwordError.text = passError; password.EnableInClassList("invalid", passError.Length > 0); }
            if (showAll) usernameTouched = passwordTouched = true;
            return validation.IsValid;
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
            title.text = register ? "Create Account" : "Sign In";
            password.label = "Password";
            passwordHint.text = register ? "Password must have 15-128 characters. Spaces and paste are welcome." : "Enter your account password.";
            submit.text = endingSession ? "Signing out..." : busy ? "Please wait..." : register ? "Create Account" : "Sign In";
            loginTab.EnableInClassList("selected", !register); registerTab.EnableInClassList("selected", register);
            submit.SetEnabled(FormReady && !busy && !endingSession && Time.realtimeSinceStartupAsDouble >= retryAt);
            username.SetEnabled(!busy); password.SetEnabled(!busy);
            loginTab.SetEnabled(!busy && !endingSession); registerTab.SetEnabled(!busy && !endingSession); guest.SetEnabled(!busy && !endingSession);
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
                    await runtime.Auth.RegisterAsync(username.value.Trim(), secret, operation.Token);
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
            if (!CanApply(viewGeneration) || busy || runtime.Auth?.IsEndingSession == true) return;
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
            panel?.Dispose(); panel = null;
        }
    }
}
