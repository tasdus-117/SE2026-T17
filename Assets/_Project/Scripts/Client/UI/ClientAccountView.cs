using System;
using System.Threading;
using System.Threading.Tasks;
using Mirror;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEngine.TextCore.Text;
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
            if (Thread.CurrentThread.ManagedThreadId != mainThread) throw new InvalidOperationException("Bind account visuals on the Unity main thread.");
            if (!ClientAccountRuntime.CanCreateAccountView) return;
            if (disposed) throw new ObjectDisposedException(nameof(ClientAccountView));
            if (!ReferenceEquals(runtime, null)) runtime.Store.Changed -= QueueRefresh;
            runtime = service ?? throw new ArgumentNullException(nameof(service));
            loading = GetComponent<ArenaLoadingOverlay>(); reconnect = GetComponent<ReconnectOverlay>();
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
            if (focusLock == null) focusLock = new GameObject("AccountModalFocus", typeof(RectTransform), typeof(Canvas));
            focusLock.transform.SetParent(transform, false);
            var canvas = focusLock.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 900; focusLock.SetActive(false); if (focusLock.GetComponent<ModalFocus>() == null) focusLock.AddComponent<ModalFocus>();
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
            if (!CanApply(viewGeneration) || NetworkClient.active || NetworkServer.active) return;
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
            if (!CanApply(viewGeneration) || busy || runtime.Auth == null || Time.realtimeSinceStartupAsDouble < retryAt) return;
            var error = AuthInputValidator.Validate(username.value.Trim(), displayName.value, password.value, register);
            if (error.Length > 0) { message.text = error; return; }
            request?.Dispose(); request = new CancellationTokenSource(); var operation = request; var generation = viewGeneration;
            busy = true; RenderForm(); message.text = "Please wait...";
            var secret = password.value; password.value = "";
            try
            {
                if (register)
                {
                    await runtime.Auth.RegisterAsync(username.value.Trim(), displayName.value, secret, operation.Token);
                    if (operation.IsCancellationRequested || !CanApply(generation)) return;
                    register = false; message.text = "Account created. Sign in with your passphrase.";
                }
                else
                {
                    await runtime.Auth.LoginAsync(username.value.Trim(), secret, operation.Token);
                    if (operation.IsCancellationRequested || !CanApply(generation)) return;
                    Close();
                }
            }
            catch (ClientServiceException failure)
            { if (!operation.IsCancellationRequested && CanApply(generation)) { message.text = retryReason = failure.Message; lastRetry = -1; retryAt = Time.realtimeSinceStartupAsDouble + failure.RetryAfterSeconds; } }
            catch (ArgumentException failure) { if (!operation.IsCancellationRequested && CanApply(generation)) message.text = failure.Message; }
            catch (Exception failure) when (failure is OperationCanceledException || failure is System.Net.Http.HttpRequestException)
            { if (!operation.IsCancellationRequested && CanApply(generation)) message.text = "Service unavailable or timed out. Please try again."; }
            finally
            {
                secret = null;
                if (request == operation) { request = null; busy = false; if (CanApply(generation)) { RenderForm(); Refresh(); } }
                operation.Dispose();
            }
        }
        private async void EndSession(bool switchUser)
        {
            if (!CanApply(viewGeneration) || busy || NetworkClient.active || NetworkServer.active) return;
            var generation = viewGeneration; var store = runtime.Store; var epoch = store.Generation; var auth = runtime.Auth;
            busy = true; runtime.CancelOnlineAction(); Refresh();
            try { if (auth != null) await auth.LogoutAsync(); }
            catch (Exception error) when (error is ClientServiceException || error is OperationCanceledException || error is System.Net.Http.HttpRequestException) { }
            finally
            {
                if (auth == null && store.Generation == epoch) store.Clear();
                if (CanApply(generation)) { busy = false; Refresh(); if (switchUser) Open(); }
            }
        }
        private void EnterGuest() { runtime.CancelOnlineAction(); runtime.Store.EnterGuestMode(); Close(); }
        private void CancelVisualRequest()
        {
            viewGeneration++; var pending = request; request = null; busy = false; pending?.Cancel();
        }
        public void Close()
        {
            if (!CanApply(viewGeneration)) return;
            CancelVisualRequest(); password.value = ""; modal.style.display = DisplayStyle.None; focusLock.SetActive(false);
        }
        private void Refresh()
        {
            if (runtime == null || !CanApply(viewGeneration)) return;
            var session = runtime.Store.Current;
            var signedIn = session != null;
            badge.text = signedIn ? "Signed in as " + session.DisplayName : runtime.Store.IsGuestMode ? "Guest Mode (Offline / LAN)" : "Signed out (Offline / LAN available)";
            signIn.style.display = signedIn ? DisplayStyle.None : DisplayStyle.Flex;
            logout.style.display = switchAccount.style.display = signedIn ? DisplayStyle.Flex : DisplayStyle.None;
            signIn.SetEnabled(!busy); logout.SetEnabled(!busy); switchAccount.SetEnabled(!busy);
        }
        private void Update()
        {
            if (!CanApply(viewGeneration)) return;
            if (Interlocked.Exchange(ref refreshPending, 0) != 0) Refresh();
            var visible = SceneManager.GetActiveScene().name == "MainMenu" && !NetworkClient.active && !NetworkServer.active
                && (loading == null || !loading.IsVisible) && (reconnect == null || !reconnect.IsVisible);
            document.rootVisualElement.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible && GateVisible) Close();
            if (!GateVisible || retryAt <= 0) return;
            var remaining = Math.Max(0, (int)Math.Ceiling(retryAt - Time.realtimeSinceStartupAsDouble));
            if (remaining != lastRetry) { lastRetry = remaining; message.text = retryReason + (remaining > 0 ? " Retry in " + remaining + "s." : " You can retry now."); RenderForm(); }
        }
        private void OnEnable()
        {
            if (runtime == null || !ClientAccountRuntime.CanCreateAccountView) return;
            runtime.Store.Changed -= QueueRefresh; runtime.Store.Changed += QueueRefresh;
            Build(); Refresh();
        }
        private void OnDisable()
        {
            if (!ReferenceEquals(runtime, null)) runtime.Store.Changed -= QueueRefresh;
            CancelVisualRequest();
            if (password != null) password.value = "";
            if (modal != null) modal.style.display = DisplayStyle.None;
            if (focusLock != null) focusLock.SetActive(false);
            if (document != null) { document.rootVisualElement?.Clear(); document.enabled = false; }
        }
        private void OnDestroy()
        {
            disposed = true;
            if (!ReferenceEquals(runtime, null)) runtime.Store.Changed -= QueueRefresh;
            CancelVisualRequest();
            if (document != null) { document.rootVisualElement?.Clear(); document.enabled = false; document.panelSettings = null; Destroy(document); }
            if (focusLock != null) Destroy(focusLock);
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
