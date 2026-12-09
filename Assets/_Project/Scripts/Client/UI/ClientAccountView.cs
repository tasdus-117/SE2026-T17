using System;
using System.Threading;
using System.Threading.Tasks;
using Mirror;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using ToolkitButton = UnityEngine.UIElements.Button;

namespace SmallArena.Client.UI
{
    /// <summary>Runtime UI Toolkit account gate; no scene-auth fields or persisted credentials.</summary>
    public sealed class ClientAccountView : MonoBehaviour
    {
        private ClientAccountRuntime runtime;
        private ArenaLoadingOverlay loading;
        private ReconnectOverlay reconnect;
        private UIDocument document;
        private PanelSettings settings;
        private VisualElement bar, modal, form;
        private Label badge, message, title;
        private TextField username, displayName, password;
        private ToolkitButton signIn, logout, switchAccount, submit, switchForm, guest;
        private GameObject focusLock;
        private CancellationTokenSource request;
        private bool register, busy;
        private double retryAt;
        private int lastRetry;
        private string retryReason = "";
        public bool GateVisible => modal != null && modal.style.display != DisplayStyle.None;
        public void Bind(ClientAccountRuntime service)
        {
            if (runtime != null) runtime.Store.Changed -= Refresh;
            runtime = service; runtime.Store.Changed += Refresh;
            loading = GetComponent<ArenaLoadingOverlay>(); reconnect = GetComponent<ReconnectOverlay>();
            if (document == null) Build();
            Refresh();
        }
        private void Build()
        {
            settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/AccountTheme");
            settings.sortingOrder = 900;
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize; settings.referenceResolution = new Vector2Int(1920, 1080);
            document = gameObject.AddComponent<UIDocument>(); document.panelSettings = settings;
            var root = document.rootVisualElement; root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1; root.style.color = Color.white;
            root.style.unityFontDefinition = FontDefinition.FromFont(Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
            bar = new VisualElement { name = "AccountStatusBar" };
            bar.style.position = Position.Absolute; bar.style.top = 12; bar.style.right = 12; bar.style.width = 420;
            bar.style.backgroundColor = new Color(.05f, .09f, .15f, .96f); bar.style.paddingLeft = bar.style.paddingRight = 12;
            badge = new Label { enableRichText = false }; bar.Add(badge);
            var actions = new VisualElement(); actions.style.flexDirection = FlexDirection.Row; bar.Add(actions);
            signIn = Button("Sign In", Open); logout = Button("Logout", () => EndSession(false)); switchAccount = Button("Switch Account", () => EndSession(true));
            actions.Add(signIn); actions.Add(logout); actions.Add(switchAccount); root.Add(bar);
            modal = new VisualElement { name = "AccountGate" };
            modal.style.position = Position.Absolute; modal.style.left = modal.style.right = modal.style.top = modal.style.bottom = 0;
            modal.style.backgroundColor = new Color(0, 0, 0, .8f); modal.style.alignItems = Align.Center; modal.style.justifyContent = Justify.Center;
            form = new VisualElement(); form.style.width = 520; form.style.paddingTop = form.style.paddingBottom = 24;
            form.style.paddingLeft = form.style.paddingRight = 24; form.style.backgroundColor = new Color(.07f, .12f, .2f);
            title = new Label(); title.style.fontSize = 26; form.Add(title);
            username = Field("Username (3-20)"); displayName = Field("Display Name (2-20)"); password = Field("Passphrase (15-128)");
            password.isPasswordField = true;
            form.Add(username); form.Add(displayName); form.Add(password);
            message = new Label { enableRichText = false }; message.style.whiteSpace = WhiteSpace.Normal; message.style.minHeight = 52; form.Add(message);
            submit = Button("Sign In", Submit); switchForm = Button("Create an account", ToggleForm);
            guest = Button("Continue as Guest (Offline / LAN)", EnterGuest);
            form.Add(submit); form.Add(switchForm); form.Add(guest); form.Add(Button("Cancel", Close));
            modal.Add(form); root.Add(modal); modal.style.display = DisplayStyle.None;
            modal.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Escape) { Close(); e.StopPropagation(); }
                else if (e.keyCode == KeyCode.Return && !busy) { Submit(); e.StopPropagation(); }
            });
            focusLock = new GameObject("AccountModalFocus", typeof(RectTransform), typeof(Canvas));
            focusLock.transform.SetParent(transform, false);
            var canvas = focusLock.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 900; focusLock.SetActive(false); focusLock.AddComponent<ModalFocus>();
        }
        private static ToolkitButton Button(string text, Action clicked)
        {
            var result = new ToolkitButton(clicked) { text = text };
            result.style.minHeight = 36; result.style.marginTop = result.style.marginBottom = 4; result.style.flexGrow = 1;
            result.style.backgroundColor = new Color(.2f, .7f, .9f); result.style.color = Color.black;
            return result;
        }
        private static TextField Field(string label)
        {
            var field = new TextField(label); field.style.marginTop = field.style.marginBottom = 8; field.maxLength = 256;
            return field;
        }
        public void Open()
        {
            if (NetworkClient.active || NetworkServer.active) return;
            modal.style.display = DisplayStyle.Flex; focusLock.SetActive(true);
            register = false; retryAt = 0; message.text = runtime.Auth == null ? "Room service is not configured. Offline / LAN are available." : "Sign in for Online rooms. Guest can play Offline / LAN / Direct Connect.";
            RenderForm(); username.Focus();
        }
        private void ToggleForm() { if (busy) return; register = !register; password.value = ""; message.text = ""; RenderForm(); }
        private void RenderForm()
        {
            title.text = register ? "Create Account" : "Sign In"; submit.text = register ? "Register" : "Sign In";
            switchForm.text = register ? "Already registered? Sign In" : "Create an account";
            displayName.style.display = register ? DisplayStyle.Flex : DisplayStyle.None;
            submit.SetEnabled(!busy && runtime.Auth != null && Time.realtimeSinceStartupAsDouble >= retryAt);
            username.SetEnabled(!busy); displayName.SetEnabled(!busy); password.SetEnabled(!busy);
            switchForm.SetEnabled(!busy); guest.SetEnabled(!busy);
        }
        private async void Submit()
        {
            if (busy || runtime.Auth == null || Time.realtimeSinceStartupAsDouble < retryAt) return;
            var error = AuthInputValidator.Validate(username.value.Trim(), displayName.value, password.value, register);
            if (error.Length > 0) { message.text = error; return; }
            request?.Dispose(); request = new CancellationTokenSource(); var operation = request;
            busy = true; RenderForm(); message.text = "Please wait...";
            var secret = password.value; password.value = "";
            try
            {
                if (register)
                {
                    await runtime.Auth.RegisterAsync(username.value.Trim(), displayName.value, secret, operation.Token);
                    if (operation.IsCancellationRequested) return;
                    register = false; message.text = "Account created. Sign in with your passphrase.";
                }
                else
                {
                    await runtime.Auth.LoginAsync(username.value.Trim(), secret, operation.Token);
                    if (operation.IsCancellationRequested) return;
                    Close();
                }
            }
            catch (ClientServiceException failure)
            { if (!operation.IsCancellationRequested) { message.text = retryReason = failure.Message; lastRetry = -1; retryAt = Time.realtimeSinceStartupAsDouble + failure.RetryAfterSeconds; } }
            catch (ArgumentException failure) { if (!operation.IsCancellationRequested) message.text = failure.Message; }
            catch (Exception failure) when (failure is OperationCanceledException || failure is System.Net.Http.HttpRequestException)
            { if (!operation.IsCancellationRequested) message.text = "Service unavailable or timed out. Please try again."; }
            finally
            {
                secret = null;
                if (request == operation) { request = null; busy = false; if (this != null) { RenderForm(); Refresh(); } }
                operation.Dispose();
            }
        }
        private async void EndSession(bool switchUser)
        {
            if (busy || NetworkClient.active || NetworkServer.active) return;
            busy = true; runtime.CancelOnlineAction(); Refresh();
            try { if (runtime.Auth != null) await runtime.Auth.LogoutAsync(); }
            catch (Exception error) when (error is ClientServiceException || error is OperationCanceledException || error is System.Net.Http.HttpRequestException) { }
            finally { runtime.Store.Clear(); busy = false; if (this != null) { Refresh(); if (switchUser) Open(); } }
        }
        private void EnterGuest() { runtime.CancelOnlineAction(); runtime.Store.EnterGuestMode(); Close(); }
        public void Close()
        {
            request?.Cancel(); password.value = ""; modal.style.display = DisplayStyle.None; focusLock.SetActive(false);
        }
        private void Refresh()
        {
            if (runtime == null || document == null) return;
            var signedIn = runtime.Store.IsAuthenticated;
            badge.text = signedIn ? "Signed in as " + runtime.Store.Current.DisplayName : runtime.Store.IsGuestMode ? "Guest Mode (Offline / LAN)" : "Signed out (Offline / LAN available)";
            signIn.style.display = signedIn ? DisplayStyle.None : DisplayStyle.Flex;
            logout.style.display = switchAccount.style.display = signedIn ? DisplayStyle.Flex : DisplayStyle.None;
            signIn.SetEnabled(!busy); logout.SetEnabled(!busy); switchAccount.SetEnabled(!busy);
        }
        private void Update()
        {
            if (document == null) return;
            var visible = SceneManager.GetActiveScene().name == "MainMenu" && !NetworkClient.active && !NetworkServer.active
                && (loading == null || !loading.IsVisible) && (reconnect == null || !reconnect.IsVisible);
            document.rootVisualElement.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible && GateVisible) Close();
            if (!GateVisible || retryAt <= 0) return;
            var remaining = Math.Max(0, (int)Math.Ceiling(retryAt - Time.realtimeSinceStartupAsDouble));
            if (remaining != lastRetry) { lastRetry = remaining; message.text = retryReason + (remaining > 0 ? " Retry in " + remaining + "s." : " You can retry now."); RenderForm(); }
        }
        private void OnEnable()
        { if (runtime != null) { runtime.Store.Changed -= Refresh; runtime.Store.Changed += Refresh; Refresh(); } }
        private void OnDisable()
        {
            if (runtime != null) runtime.Store.Changed -= Refresh;
            request?.Cancel(); if (password != null) password.value = "";
            if (modal != null) modal.style.display = DisplayStyle.None;
            if (focusLock != null) focusLock.SetActive(false);
            if (document != null) document.rootVisualElement.style.display = DisplayStyle.None;
        }
        private void OnDestroy() { if (focusLock != null) Destroy(focusLock); if (settings != null) Destroy(settings); }
    }
}
