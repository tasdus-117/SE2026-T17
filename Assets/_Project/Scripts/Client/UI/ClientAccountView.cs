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
        public const string StaticKeyArtResourcePath = "UI/Backgrounds/AuthMenuKeyArt";
        private const int DefaultMusicPercent = (int)(ClientAudioController.DefaultAuthMenuMusicVolume * 100f);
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
        private Label message, title, usernameError, passwordError, passwordHint, guestHint;
        private TextField username, password;
        private ToolkitButton submit, loginTab, registerTab, guestButton;
        private ToolkitButton musicButton;
        private VisualElement musicUtility, musicPopover;
        private SliderInt musicSlider;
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
            if (runtime != service) CancelVisualRequest();
            if (!ReferenceEquals(runtime, null)) runtime.Store.Changed -= QueueRefresh;
            runtime = service ?? throw new ArgumentNullException(nameof(service));
            if (!isActiveAndEnabled) return;
            runtime.Store.Changed += QueueRefresh;
            if (document == null || document.rootVisualElement == null || document.rootVisualElement.childCount == 0) Build();
            Refresh();
        }
        private void Build()
        {
            if (panel == null) panel = new AccountPanelResources(900, scaleWithScreen: true);
            if (document == null) document = gameObject.AddComponent<UIDocument>();
            document.enabled = true; document.panelSettings = panel.Settings;
            var root = document.rootVisualElement; root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1; root.style.color = Color.white;
            root.style.unityFontDefinition = FontDefinition.FromSDFFont(panel.Font);
            root.AddToClassList("account-root");
            root.AddToClassList("auth-redesign");
            var backdrop = new VisualElement { name = "AuthStaticBackdrop", pickingMode = PickingMode.Ignore };
            backdrop.AddToClassList("auth-static-backdrop");
            var keyArt = Resources.Load<Texture2D>(StaticKeyArtResourcePath);
            if (keyArt != null) backdrop.style.backgroundImage = new StyleBackground(keyArt);
            root.Add(backdrop);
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
            guestButton = Button("Play as Guest", EnterGuest); guestButton.name = "AuthGuest";
            guestButton.AddToClassList("auth-guest-btn"); guestButton.AddToClassList("sa-btn-secondary"); form.Add(guestButton);
            guestHint = new Label("Offline & LAN only") { name = "AuthGuestHint" };
            guestHint.AddToClassList("auth-guest-hint"); form.Add(guestHint);
            BuildShowcase();
            BuildMusicControl(root);
            modal.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return && !busy) { Submit(); e.StopPropagation(); }
            }, TrickleDown.TrickleDown);
        }
        private void BuildMusicControl(VisualElement root)
        {
            musicUtility = new VisualElement { name = "AuthMusicUtility", pickingMode = PickingMode.Ignore };
            musicUtility.AddToClassList("auth-music-utility");
            root.Add(musicUtility);
            musicButton = new ToolkitButton(() =>
            {
                var open = musicPopover.style.display == DisplayStyle.None;
                musicPopover.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
                if (open) musicSlider.Focus();
            }) { name = "AuthMusicButton", tooltip = "Background music volume" };
            musicButton.AddToClassList("auth-music-button");
            musicButton.generateVisualContent += DrawSpeaker;
            musicUtility.Add(musicButton);
            musicPopover = new VisualElement { name = "AuthMusicPopover" };
            musicPopover.AddToClassList("auth-music-popover");
            musicUtility.Add(musicPopover);
            var label = new Label($"Music volume · {DefaultMusicPercent}%") { name = "AuthMusicVolumeLabel" };
            musicPopover.Add(label);
            musicSlider = new SliderInt(0, 100) { name = "AuthMusicVolume", value = DefaultMusicPercent, tooltip = "Background music volume (0–100%)" };
            musicPopover.Add(musicSlider);
            musicSlider.RegisterValueChangedCallback(e =>
            {
                label.text = $"Music volume · {e.newValue}%";
                musicButton.EnableInClassList("auth-music-silent", e.newValue == 0);
                musicButton.MarkDirtyRepaint();
                ClientAudioController.SetAuthMenuMusicVolume(e.newValue / 100f, this);
            });
            musicPopover.style.display = DisplayStyle.None;
            root.RegisterCallback<PointerDownEvent>(MusicOutsideClick, TrickleDown.TrickleDown);
            root.RegisterCallback<KeyDownEvent>(MusicEscape, TrickleDown.TrickleDown);
        }
        private void MusicOutsideClick(PointerDownEvent e)
        {
            if (musicPopover.style.display != DisplayStyle.None && e.target is VisualElement target
                && target != musicButton && !musicButton.Contains(target) && target != musicPopover && !musicPopover.Contains(target))
                musicPopover.style.display = DisplayStyle.None;
        }
        private void MusicEscape(KeyDownEvent e)
        {
            if (e.keyCode != KeyCode.Escape || musicPopover.style.display == DisplayStyle.None) return;
            musicPopover.style.display = DisplayStyle.None;
            musicButton.Focus();
            e.StopImmediatePropagation();
        }
        private void DrawSpeaker(MeshGenerationContext context)
        {
            var painter = context.painter2D;
            var center = musicButton.contentRect.center;
            var size = Mathf.Min(musicButton.contentRect.width, musicButton.contentRect.height) * .28f;
            if (size <= 0) return;
            painter.strokeColor = musicButton.resolvedStyle.color;
            painter.lineWidth = 2.5f; painter.lineCap = LineCap.Round; painter.lineJoin = LineJoin.Round;
            void Point(float x, float y, bool start = false)
            {
                var point = center + new Vector2(x, y) * size;
                if (start) painter.MoveTo(point); else painter.LineTo(point);
            }
            painter.BeginPath();
            Point(-1, -.32f, true); Point(-.55f, -.32f); Point(0, -.85f); Point(0, .85f);
            Point(-.55f, .32f); Point(-1, .32f); painter.ClosePath();
            if (musicSlider.value == 0)
            { Point(-1, -1, true); Point(1, 1); }
            else
            { Point(.35f, -.38f, true); Point(.55f, 0); Point(.35f, .38f); Point(.72f, -.72f, true); Point(1, 0); Point(.72f, .72f); }
            painter.Stroke();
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
            var bottom = new VisualElement { pickingMode = PickingMode.Ignore };
            bottom.AddToClassList("showcase-bottom"); stage.Add(bottom);
            var status = new Label("v" + Application.version + " / " + (runtime.Auth != null ? "Online ready" : "Service not configured"));
            status.pickingMode = PickingMode.Ignore;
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
            musicUtility.style.display = DisplayStyle.Flex;
            var volume = ClientAudioController.AuthMenuMusicVolume ?? ClientAudioController.DefaultAuthMenuMusicVolume;
            var percent = Mathf.Clamp(Mathf.RoundToInt(volume * 100f), 0, 100);
            musicSlider.SetValueWithoutNotify(percent);
            musicPopover.Q<Label>("AuthMusicVolumeLabel").text = $"Music volume · {percent}%";
            musicButton.EnableInClassList("auth-music-silent", percent == 0);
            musicButton.MarkDirtyRepaint();
            musicPopover.style.display = DisplayStyle.None;
            ClientAudioController.SetAuthMenuMusicVolume(percent / 100f, this);
            register = false; retryAt = 0; message.text = runtime.Auth == null ? "Account service not configured. Play as Guest for Offline & LAN." : "Sign in to play. Your controls and preferences travel with you.";
            RenderForm(); username.Focus();
        }
        private void RenderForm()
        {
            endingSession = runtime.Auth?.IsEndingSession == true;
            form.EnableInClassList("auth-busy", busy || endingSession);
            title.text = register ? "Create Account" : "Sign In";
            password.label = "Password";
            passwordHint.text = register ? "Password must have 15-128 characters. Spaces and paste are welcome." : "Enter your account password.";
            submit.text = endingSession ? "Signing out..." : busy ? "Please wait..." : register ? "Create Account" : "Sign In";
            loginTab.EnableInClassList("selected", !register); registerTab.EnableInClassList("selected", register);
            submit.SetEnabled(FormReady && !busy && !endingSession && Time.realtimeSinceStartupAsDouble >= retryAt);
            guestButton?.SetEnabled(!busy && !endingSession);
            username.SetEnabled(!busy); password.SetEnabled(!busy);
            loginTab.SetEnabled(!busy && !endingSession); registerTab.SetEnabled(!busy && !endingSession);
        }
        private void EnterGuest()
        {
            if (!CanApply(viewGeneration) || busy || runtime.Auth?.IsEndingSession == true) return;
            CancelVisualRequest();
            password.SetValueWithoutNotify("");
            ClientAudioController.ClearAuthMenuMusicVolume(this);
            if (!runtime.EnterGuestMode()) message.text = "Unable to start Guest session. Please try again.";
        }
        private async void Submit()
        {
            if (!CanApply(viewGeneration) || busy || runtime.Auth?.IsEndingSession == true || Time.realtimeSinceStartupAsDouble < retryAt) return;
            if (!ValidateFields()) { message.text = "Please check the highlighted fields."; message.Focus(); return; }
            if (runtime.Auth == null) { message.text = "Service not configured. Set --directory-url and restart."; return; }
            request?.Dispose(); request = new CancellationTokenSource(); var operation = request; var generation = viewGeneration;
            busy = true; RenderForm(); message.text = "Please wait...";
            var account = runtime;
            var auth = account.Auth;
            var submittedUsername = username.value.Trim();
            var previousSelection = account.Store.Generation;
            long? selected = null;
            var routed = false;
            var secret = password.value; password.SetValueWithoutNotify("");
            try
            {
                if (register)
                {
                    await auth.RegisterAsync(submittedUsername, secret, operation.Token);
                    if (operation.IsCancellationRequested || !CanApply(generation) || account.Store.Generation != previousSelection
                        || account.Auth != auth || auth.IsEndingSession) return;
                    register = false; RenderForm();
                }
                selected = await auth.LoginAsync(submittedUsername, secret, operation.Token);
                if (operation.IsCancellationRequested || !CanApply(generation)) return;
                routed = account.CompleteAccountSelection(selected.Value);
                if (routed) ClientAudioController.ClearAuthMenuMusicVolume(this);
                if (!routed) message.text = "Please sign in again to continue.";
            }
            catch (ClientServiceException failure)
            {
                if (!operation.IsCancellationRequested && CanApply(generation))
                {
                    if (selected.HasValue) message.text = failure.Message;
                    else ShowFieldFailure(failure.Message);
                    lastRetry = -1; retryAt = failure.RetryAfterSeconds > 0 ? Time.realtimeSinceStartupAsDouble + failure.RetryAfterSeconds : 0;
                }
            }
            catch (ArgumentException failure) { if (!operation.IsCancellationRequested && CanApply(generation)) ShowFieldFailure(failure.Message); }
            catch (Exception failure) when (failure is OperationCanceledException || failure is System.Net.Http.HttpRequestException || failure is ObjectDisposedException)
            { if (!operation.IsCancellationRequested && CanApply(generation)) message.text = "Service unavailable or timed out. Please try again."; }
            finally
            {
                secret = null;
                if (selected.HasValue && !routed) account.Store.TryClear(selected.Value);
                if (request == operation) { request = null; busy = routed; if (CanApply(generation)) Refresh(); }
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
        private void CancelVisualRequest()
        {
            viewGeneration++; var pending = request; request = null; busy = false; pending?.Cancel();
        }
        public void Close()
        {
            if (!CanApply(viewGeneration)) return;
            CancelVisualRequest(); password.SetValueWithoutNotify(""); modal.style.display = DisplayStyle.None;
            musicUtility.style.display = DisplayStyle.None;
            musicPopover.style.display = DisplayStyle.None;
            ClientAudioController.ClearAuthMenuMusicVolume(this);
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
            ClientAudioController.ClearAuthMenuMusicVolume(this);
            if (document != null)
            {
                var root = document.rootVisualElement;
                root?.UnregisterCallback<PointerDownEvent>(MusicOutsideClick, TrickleDown.TrickleDown);
                root?.UnregisterCallback<KeyDownEvent>(MusicEscape, TrickleDown.TrickleDown);
                root?.Clear(); document.enabled = false;
            }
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
