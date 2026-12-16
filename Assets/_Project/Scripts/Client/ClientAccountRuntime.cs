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
        public bool OnlineAuthorized => Store.IsAuthenticated && Auth?.IsEndingSession != true;
        public bool GateVisible => CanCreateAccountView && SceneManager.GetActiveScene().name == "AuthMenu";
        public void ShowLogin()
        {
            if (CanCreateAccountView && !NetworkClient.active && !NetworkServer.active && !signingOut)
            { CancelOnlineAction(); Store.Clear(); SceneManager.LoadSceneAsync("AuthMenu"); }
        }
        public async void SignOutToAuth()
        {
            if (!CanCreateAccountView || NetworkClient.active || NetworkServer.active || signingOut) return;
            signingOut = true; CancelOnlineAction(); var epoch = Store.Generation;
            try { if (Auth != null) await Auth.LogoutAsync(); else Store.Clear(); }
            catch (Exception error) when (error is ClientServiceException || error is OperationCanceledException || error is System.Net.Http.HttpRequestException) { }
            finally
            {
                signingOut = false;
                if (this != null && !Store.IsAuthenticated && !Store.IsGuestMode && Store.Generation >= epoch)
                    _ = SceneManager.LoadSceneAsync("AuthMenu");
            }
        }
        public void CompleteAccountSelection()
        {
            if (CanCreateAccountView && (Store.IsAuthenticated || Store.IsGuestMode)
                && SceneManager.GetActiveScene().name == "AuthMenu") SceneManager.LoadSceneAsync("MainMenu");
        }
        private RoomDirectoryClient rooms;
        private ArenaNetworkManager manager;
        private string configuredUrl = "";
        private bool refreshing, signingOut;
        private double nextSilentRefresh;
        private int mainThread, accountChangePending;
        public static bool CanCreateAccountView => !Application.isBatchMode && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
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
            var launch = ArenaLaunchOptions.Read(Environment.GetCommandLineArgs(), Environment.GetEnvironmentVariable);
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
            manager.ClientDisplayName = () => Store.Current?.DisplayName ?? "Guest";
            Configure(target.ClientDirectoryUrl);
        }
        private void Configure(string url)
        {
            if (url == configuredUrl) return;
            CancelOnlineAction(); Auth?.Dispose(); Auth = null; rooms = null;
            Store.Clear(); configuredUrl = url;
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
            var utcNow = DateTimeOffset.UtcNow;
            var session = Store.Current;
            if (session != null && utcNow >= session.RefreshExpiresAtUtc)
            {
                LastError = "Session expired. Sign in again for Online rooms.";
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
            { LastError = "Sign in to create or join Online rooms. Guest can use Offline, LAN and Direct Connect."; done(null, RoomJoinFailureReason.Unauthorized); return () => { }; }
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
            if (!Store.IsAuthenticated) CancelOnlineAction();
        }
        private void Unbind()
        {
            if (manager == null) return;
            manager.CancelRoomCodeJoin(); manager.ClientAllocateRoom = null; manager.ClientAllocateRoomWithOptions = null; manager.ClientJoinTicket = null; manager.ClientOnlineError = null; manager.ClientDisplayName = null;
            manager = null;
        }
        private void OnDestroy()
        {
            Unbind(); Auth?.Dispose(); Store.Clear();
            if (Instance == this) Instance = null;
        }
    }
}
