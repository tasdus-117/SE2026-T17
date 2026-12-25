using System;
using System.Threading;
using System.Threading.Tasks;
using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Client.UI;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SmallArena.Client
{
    /// <summary>One RAM-only account service across menu/arena transitions. Account expiry never tears down a game session.</summary>
    public sealed class ClientAccountRuntime : MonoBehaviour
    {
        public static ClientAccountRuntime Instance { get; private set; }
        public ClientAuthSessionStore Store { get; } = new ClientAuthSessionStore();
        public AuthDirectoryClient Auth { get; private set; }
        public string LastError { get; private set; } = "";
        public bool OnlineAuthorized => !signingOut && Auth?.IsEndingSession != true &&
            Store.Current is AuthenticatedUserSession session && DateTimeOffset.UtcNow < session.RefreshExpiresAtUtc;
        public bool IsGuest => !signingOut && Store.IsGuest;
        public bool HasLocalOrLanSession => OnlineAuthorized || IsGuest;
        public string ActiveDisplayName => OnlineAuthorized ? Store.Current?.DisplayName ?? "" : IsGuest ? Store.Guest?.DisplayName ?? "" : "";
        public bool GateVisible => CanCreateAccountView && SceneManager.GetActiveScene().name == "AuthMenu";
        public bool EnterGuestMode()
        {
            if (NetworkClient.active || NetworkServer.active || signingOut) return false;
            LastError = "";
            CancelOnlineAction();
            ClientSettingsService.Shared.Activate(null);
            ClientSettingsService.Shared.ResetLocalSessionValues();
            settingsActive = false;
            Store.EnterGuestMode();
            if (SceneManager.GetActiveScene().name == "AuthMenu")
                return SceneManager.LoadSceneAsync("MainMenu") != null;
            return true;
        }
        public void ExitGuestToAuth()
        {
            if (NetworkClient.active || NetworkServer.active || signingOut) return;
            signingOut = true;
            try { CancelOnlineAction(); Store.ExitGuestMode(); }
            finally { signingOut = false; }
            ClientSettingsService.Shared.Activate(null);
            ClientSettingsService.Shared.ResetLocalSessionValues();
            settingsActive = false;
            if (SceneManager.GetActiveScene().name != "AuthMenu") SceneManager.LoadSceneAsync("AuthMenu");
        }
        public void ShowLogin()
        {
            if (!CanCreateAccountView || NetworkClient.active || NetworkServer.active || signingOut) return;
            signingOut = true;
            try { Store.Clear(); }
            finally { signingOut = false; }
            ClientSettingsService.Shared.Activate(null);
            settingsActive = false;
            SceneManager.LoadSceneAsync("AuthMenu");
        }
        public async void SignOutToAuth()
        {
            if (!CanCreateAccountView || NetworkClient.active || NetworkServer.active || signingOut) return;
            signingOut = true; ClientSettingsService.Shared.Activate(null); CancelOnlineAction(); var epoch = Store.Generation;
            try { if (Auth != null) await Auth.LogoutAsync(); else Store.Clear(); }
            catch (Exception error) when (error is ClientServiceException || error is OperationCanceledException || error is System.Net.Http.HttpRequestException) { }
            finally
            {
                signingOut = false;
                if (this != null && !Store.IsAuthenticated && Store.Generation >= epoch)
                    _ = SceneManager.LoadSceneAsync("AuthMenu");
            }
        }
        public bool CompleteAccountSelection(long generation)
        {
            var selection = Store.CurrentAtGeneration(generation);
            if (selection == null || !CanCreateAccountView || !OnlineAuthorized
                || NetworkClient.active || NetworkServer.active || SceneManager.GetActiveScene().name != "AuthMenu") return false;
            if (routedSelection == generation) return true;
            if (selection.TutorialStatus == FirstRunTutorialStatus.Unknown)
                throw new ClientServiceException(503, "tutorial_status_unavailable");
            if (selection.TutorialStatus == FirstRunTutorialStatus.Pending)
            {
                if (!SceneNavigation.TryLoadTutorial(generation)) return false;
            }
            else if (SceneManager.LoadSceneAsync("MainMenu") == null) return false;
            routedSelection = generation;
            return true;
        }
        private long? routedSelection;
        private RoomDirectoryClient rooms;
        private ArenaNetworkManager manager;
        private string configuredUrl = "";
        private bool refreshing, signingOut, settingsActive;
        private double nextSilentRefresh;
        private NetworkReachability reachability;
        private int mainThread, accountChangePending;
        public static bool CanCreateAccountView => !Application.isBatchMode && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
        public static bool RequirePlayer()
        {
            if (ArenaNetworkManager.EditorFixture || Instance != null && Instance.HasLocalOrLanSession) return true;
            if (!NetworkServer.active && !NetworkClient.active) SceneManager.LoadSceneAsync("AuthMenu");
            return false;
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void GuardDirectEntry()
        {
            SceneManager.sceneLoaded -= GuardScene;
            SceneManager.sceneLoaded += GuardScene;
        }
        private static void GuardScene(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "Arena_MVP" || NetworkClient.active || NetworkServer.active ||
                ArenaLaunchOptions.ReadProcessOptions().DedicatedServer.Enabled) return;
            if (!RequirePlayer())
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
        }
        private void Awake() => mainThread = Thread.CurrentThread.ManagedThreadId;
        public static ClientAccountRuntime EnsureForMenu()
        {
            var launch = ArenaLaunchOptions.ReadProcessOptions();
            if (launch.Role != ArenaNetworkRole.None || launch.DedicatedServer.Enabled) return null;
            if (Instance == null)
            {
                var root = new GameObject("ClientAccountSession");
                DontDestroyOnLoad(root); Instance = root.AddComponent<ClientAccountRuntime>();
            }
            Instance.Configure(launch.Directory.Url); return Instance;
        }
        public static ClientAccountRuntime Ensure(ArenaNetworkManager manager)
        {
            var launch = ArenaLaunchOptions.ReadProcessOptions();
            if (manager == null || manager.IsDedicatedServer || launch.Role != ArenaNetworkRole.None || launch.DedicatedServer.Enabled) return null;
            if (Instance == null)
            {
                var root = new GameObject("ClientAccountSession");
                DontDestroyOnLoad(root); Instance = root.AddComponent<ClientAccountRuntime>();
            }
            Instance.Bind(manager); return Instance;
        }
        private void Bind(ArenaNetworkManager target)
        {
            if (manager != target) Unbind();
            manager = target;
            manager.ClientAllocateRoom = Allocate;
            manager.ClientAllocateRoomWithOptions = AllocateWithOptions;
            manager.ClientJoinTicket = Ticket;
            manager.ClientOnlineError = () => LastError;
            manager.ClientSignedIn = () => OnlineAuthorized;
            manager.ClientCanUseLan = () => HasLocalOrLanSession;
            manager.ClientGuestSession = () => IsGuest ? Store.Guest : null;
            manager.ClientLocalAccountIdentity = () => OnlineAuthorized && Store.Current is AuthenticatedUserSession session
                ? new VerifiedPlayerIdentity(session.UserId, session.Username, session.DisplayName, ReconnectTokenGenerator.Generate())
                : (VerifiedPlayerIdentity?)null;
            manager.IssueLanProof = IssueProof;
            manager.ConsumeLanProof = ConsumeProof;
            manager.ClientDisplayName = () => ActiveDisplayName;
            manager.ClientUserId = () => OnlineAuthorized ? Store.Current?.UserId ?? "" : "";
            Configure(target.ClientDirectoryUrl);
        }
        [Serializable] private sealed class LanProofIssue { public string challenge, hostUserId; }
        [Serializable] private sealed class LanProofConsume { public string challenge, ticket; }
        [Serializable] private sealed class LanProofReply { public string ticket = ""; }
        private async Task<string> IssueProof(string challenge, string hostUserId)
        {
            if (!OnlineAuthorized || Auth == null) return null;
            try
            {
                var response = await Auth.SendAuthenticatedAsync("POST", "/v1/auth/lan-proof", new LanProofIssue { challenge = challenge, hostUserId = hostUserId });
                return JsonUtility.FromJson<LanProofReply>(response.Body)?.ticket;
            }
            catch (Exception ex) when (ProofFailed(ex)) { return null; }
        }
        private async Task<VerifiedPlayerIdentity?> ConsumeProof(string challenge, string ticket)
        {
            if (!OnlineAuthorized || Auth == null) return null;
            try
            {
                var response = await Auth.SendAuthenticatedAsync("POST", "/v1/auth/lan-consume", new LanProofConsume { challenge = challenge, ticket = ticket });
                return JsonUtility.FromJson<TicketConsumptionResponse>(response.Body)?.Verified();
            }
            catch (Exception ex) when (ProofFailed(ex)) { return null; }
        }
        private static bool ProofFailed(Exception ex) => ex is ClientServiceException || ex is OperationCanceledException ||
            ex is System.Net.Http.HttpRequestException || ex is ArgumentException || ex is ObjectDisposedException;

        private void Configure(string url)
        {
            if (url == configuredUrl) return;
            CancelOnlineAction(); Auth?.Dispose(); Auth = null; rooms = null;
            configuredUrl = url;
            if (Store.IsAuthenticated) Store.Clear();
            if (url.Length > 0) { Auth = new AuthDirectoryClient(url, Store); rooms = new RoomDirectoryClient(Auth); }
        }
        private void Update()
        {
            if (Interlocked.Exchange(ref accountChangePending, 0) != 0) AccountChanged();
            if (manager != null)
            {
                Configure(manager.ClientDirectoryUrl);
                // A dedicated root can become active after the menu's OnEnable during CLI startup.
                if (manager.IsDedicatedServer) { Unbind(); return; }
            }
            if (signingOut || Auth?.IsEndingSession == true) return;
            if (settingsActive && reachability != Application.internetReachability)
            {
                reachability = Application.internetReachability;
                if (reachability != NetworkReachability.NotReachable && ClientSettingsService.Shared.SyncStatus == "Sync failed")
                    ClientSettingsService.Shared.Retry();
            }
            var utcNow = DateTimeOffset.UtcNow;
            var session = Store.Current;
            if (session != null && utcNow >= session.RefreshExpiresAtUtc)
            {
                LastError = "Session expired. Sign in again to start a new game.";
                NotificationBannerView.Show(NotificationSeverity.Warning, LastError);
                Store.Clear();
                return;
            }
            if (Auth != null && !refreshing && Time.realtimeSinceStartupAsDouble >= nextSilentRefresh
                && session != null && utcNow.AddSeconds(60) < session.AbsoluteExpiresAtUtc
                && Store.NeedsProactiveRefresh(utcNow, TimeSpan.FromSeconds(60))) RefreshSilently();
        }
        private async void RefreshSilently()
        {
            refreshing = true; nextSilentRefresh = Time.realtimeSinceStartupAsDouble + 30;
            try { await Auth.RefreshAsync(); }
            catch (ClientServiceException error) { LastError = error.Message; }
            catch (OperationCanceledException) { }
            catch (System.Net.Http.HttpRequestException) { LastError = "Connection lost. Sign in again for Online rooms."; }
            finally { refreshing = false; }
        }
        public void CancelOnlineAction() { if (manager != null) manager.CancelRoomCodeJoin(); }
        private Action Allocate(Action<DirectoryRoomDto, RoomJoinFailureReason> done) => RunRoomAction(token => rooms.AllocateRoomAsync(token), done);
        private Action AllocateWithOptions(string roomName, bool isPublic, Action<DirectoryRoomDto, RoomJoinFailureReason> done)
            => RunRoomAction(token => rooms.AllocateRoomAsync(roomName, isPublic, token), done);
        private Action Ticket(string roomId, string roomCode, Action<DirectoryRoomDto, RoomJoinFailureReason> done) => RunRoomAction(token => rooms.RequestJoinTicketAsync(roomId, roomCode, token), done);
        private Action RunRoomAction(Func<CancellationToken, Task<DirectoryRoomDto>> action, Action<DirectoryRoomDto, RoomJoinFailureReason> done)
        {
            LastError = "";
            if (!OnlineAuthorized || rooms == null)
            { LastError = "Sign in to create or join rooms."; done(null, RoomJoinFailureReason.Unauthorized); return () => { }; }
            var cancellation = new CancellationTokenSource(); var epoch = Store.Generation;
            var finished = false;
            CompleteRoomAction(action, done, cancellation, epoch, () => finished = true);
            return () => { if (!finished && !cancellation.IsCancellationRequested) cancellation.Cancel(); };
        }
        private async void CompleteRoomAction(Func<CancellationToken, Task<DirectoryRoomDto>> action, Action<DirectoryRoomDto, RoomJoinFailureReason> done,
            CancellationTokenSource cancellation, long epoch, Action finished)
        {
            DirectoryRoomDto room = null;
            try
            {
                room = await action(cancellation.Token);
                if (cancellation.IsCancellationRequested || Store.Generation != epoch) return;
                done(room, RoomJoinFailureReason.None);
            }
            catch (ClientServiceException error)
            {
                if (cancellation.IsCancellationRequested || Store.Generation != epoch) return;
                LastError = error.Message + (error.RetryAfterSeconds > 0 ? " Retry in " + error.RetryAfterSeconds + "s." : "");
                done(null, DirectoryFailure.Map(error.Status, error.Code));
            }
            catch (OperationCanceledException)
            {
                if (!cancellation.IsCancellationRequested && Store.Generation == epoch)
                { LastError = "Room request timed out. Please try again."; done(null, RoomJoinFailureReason.ServiceUnavailable); }
            }
            catch (Exception error) when (error is System.Net.Http.HttpRequestException || error is ArgumentException)
            {
                if (cancellation.IsCancellationRequested || Store.Generation != epoch) return;
                LastError = "Room service unavailable. Check your connection and try again."; done(null, RoomJoinFailureReason.ServiceUnavailable);
            }
            finally { if (room != null) room.ownerKey = room.admissionTicket = null; finished(); cancellation.Dispose(); }
        }
        private void OnEnable() { Store.Changed += AccountChanged; }
        private void OnDisable() { Store.Changed -= AccountChanged; }
        private void AccountChanged()
        {
            if (Thread.CurrentThread.ManagedThreadId != mainThread) { Interlocked.Exchange(ref accountChangePending, 1); return; }
            if (!Store.HasLocalOrLanSession)
            {
                CancelOnlineAction();
                if (!signingOut && !ArenaNetworkManager.EditorFixture && !NetworkClient.active && !NetworkServer.active
                    && SceneManager.GetActiveScene().name == "MainMenu") SceneManager.LoadSceneAsync("AuthMenu");
            }
            if (!signingOut && (Auth != null || settingsActive))
            {
                ClientSettingsService.Shared.Activate(Store.IsAuthenticated ? Auth : null);
                settingsActive = Store.IsAuthenticated;
            }
        }
        private void Unbind()
        {
            if (manager == null) return;
            manager.CancelRoomCodeJoin(); manager.ClientAllocateRoom = null; manager.ClientAllocateRoomWithOptions = null; manager.ClientJoinTicket = null; manager.ClientOnlineError = null; manager.ClientDisplayName = null;
            manager.ClientSignedIn = null; manager.ClientCanUseLan = null; manager.ClientGuestSession = null; manager.ClientLocalAccountIdentity = null; manager.ClientUserId = null; manager.IssueLanProof = null; manager.ConsumeLanProof = null;
            manager = null;
        }
        private void OnApplicationFocus(bool focused)
        {
            if (focused && settingsActive && !signingOut && !ClientSettingsService.Shared.HasKeybindConflict)
                ClientSettingsService.Shared.Retry();
        }
        private void OnDestroy()
        {
            if (settingsActive) ClientSettingsService.Shared.Activate(null);
            Unbind(); Auth?.Dispose(); Store.Clear();
            if (Instance == this) Instance = null;
        }
    }
}
