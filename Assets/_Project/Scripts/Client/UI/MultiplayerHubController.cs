using System;
using System.Threading;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Client.UI
{
    [RequireComponent(typeof(MultiplayerHubView))]
    public sealed class MultiplayerHubController : MonoBehaviour
    {
        private MultiplayerHubView view;
        private RoomBrowserState state;
        private IRoomBrowserPort port;
        private bool transportConnecting;
        private ClientAccountRuntime account;
        private int accountChangePending;
        private void QueueAccountChanged() => Interlocked.Exchange(ref accountChangePending, 1);
        public Func<bool> OnlineAuthorized;
        public Func<bool> LanAuthorized;
        private bool IsOnlineAuthorized => OnlineAuthorized?.Invoke() == true;
        private bool IsLanAuthorized => IsOnlineAuthorized || LanAuthorized?.Invoke() == true;

        public void BindAccount(ClientAccountRuntime runtime)
        {
            if (!ReferenceEquals(account, null)) account.Store.Changed -= QueueAccountChanged;
            account = runtime;
            OnlineAuthorized = account != null ? () => account.OnlineAuthorized : (Func<bool>)null;
            LanAuthorized = account != null ? () => account.HasLocalOrLanSession : (Func<bool>)null;
            if (account != null) account.Store.Changed += QueueAccountChanged;
            RenderAccount();
        }

        private void RenderAccount()
        {
            if (view != null) view.RenderAccount(account != null, account != null && account.OnlineAuthorized,
                account != null && (account.IsGuest || ClientAccountRuntime.CanCreateAccountView) && !transportConnecting);
        }

        private void SignIn()
        {
            if (transportConnecting || account == null) return;
            if (account.IsGuest) account.ExitGuestToAuth();
            else account.ShowLogin();
        }

        private void AccountChanged()
        {
            RenderAccount();
            if (!view.Visible) return;
            if (!AuthorizeCurrentMode()) return;
            Show();
        }

        private bool AuthorizeCurrentMode()
        {
            if (OnlineSelected ? IsOnlineAuthorized : IsLanAuthorized) return true;
#if UNITY_EDITOR
            if (SmallArena.Networking.ArenaNetworkManager.EditorFixture && port is SmallArena.Networking.ArenaNetworkManager fixture &&
                fixture.FixtureAdmission != null && (!OnlineSelected || !port.OnlineConfigured)) return true;
#endif
            state?.Hide();
            view.ShowOnlineSignInRequired(OnlineSelected && account != null && account.IsGuest);
            view.SetMode(OnlineSelected);
            return false;
        }

        public bool OnlineSelected { get; private set; }

        private void OnEnable()
        {
            if (account != null) { account.Store.Changed -= QueueAccountChanged; account.Store.Changed += QueueAccountChanged; }
            view = GetComponent<MultiplayerHubView>();
            view.EnsureDirectConnectUi();
            view.EnsureHostRoomUi();
            view.EnsureAccountUi();
            if (view.SignInButton != null) view.SignInButton.onClick.AddListener(SignIn);
            if (view.SwitchToLanButton != null) view.SwitchToLanButton.onClick.AddListener(SelectLan);
            RenderAccount();
            view.DirectConnect.JoinRequested += JoinDirect;
            view.HostRoom.CreateRequested += CreateHostedRoom;
            view.HostRoom.Cancel.onClick.AddListener(CancelHosting);
            view.HostButton.onClick.AddListener(Host);
            view.JoinCodeButton.onClick.AddListener(JoinCode);
            view.RefreshButton.onClick.AddListener(RefreshRooms);
            view.RoomCodeInput.onValueChanged.AddListener(NormalizeCode);
            if (view.LanButton != null) view.LanButton.onClick.AddListener(SelectLan);
            if (view.OnlineButton != null) view.OnlineButton.onClick.AddListener(SelectOnline);
            if (state == null && port != null) Bind(port);
        }

        public void Bind(IRoomBrowserPort port)
        {
            state?.Dispose();
            this.port = port;
            OnlineSelected = port.DirectoryMode == RoomSessionMode.Online;
            view = GetComponent<MultiplayerHubView>();
            state = new RoomBrowserState(port); state.Changed += Render;
        }

        public void PrepareDefaultOnlineMode()
        {
            if (transportConnecting || port == null) return;
            var targetMode = !IsOnlineAuthorized && account != null && account.IsGuest
                ? RoomSessionMode.Lan
                : RoomSessionMode.Online;
            var targetOnline = targetMode == RoomSessionMode.Online;
            if (OnlineSelected == targetOnline && port.DirectoryMode == targetMode) return;
            if (!port.SelectDirectoryMode(targetMode)) return;
            view?.HostRoom?.Hide();
            state?.Hide();
            OnlineSelected = targetOnline;
        }

        public void Show() { RenderAccount(); if (!AuthorizeCurrentMode()) return; if (OnlineSelected && port?.OnlineConfigured != true) view.ShowOnlineUnavailable(); else state?.Show(Time.unscaledTimeAsDouble); }

        public void SelectOnline()
        {
            if (transportConnecting) return;
            if (OnlineSelected && port?.DirectoryMode == RoomSessionMode.Online)
            {
                if (view != null && !view.Visible) Show();
                else if (!AuthorizeCurrentMode()) return;
                else if (port?.OnlineConfigured != true) view?.ShowOnlineUnavailable();
                else if (state != null && !state.Visible) Show();
                return;
            }
            if (port?.SelectDirectoryMode(RoomSessionMode.Online) != true) return;
            view?.HostRoom?.Hide();
            state?.Hide();
            OnlineSelected = true; if (AuthorizeCurrentMode()) Show();
        }

        public void SelectLan()
        {
            if (transportConnecting) return;
            if (!OnlineSelected && port?.DirectoryMode == RoomSessionMode.Lan)
            {
                if (view != null && !view.Visible) Show();
                else if (state != null && !state.Visible) Show();
                return;
            }
            if (port?.SelectDirectoryMode(RoomSessionMode.Lan) != true) return;
            view?.HostRoom?.Hide();
            state?.Hide();
            OnlineSelected = false; view.SetMode(false); Show();
        }

        public void Hide() { transportConnecting = false; state?.Hide(); if (view != null) view.SetVisible(false); }

        public void ReportConnectionState(bool connecting, string status)
        { transportConnecting = connecting; RenderAccount(); if (!OnlineSelected || port?.OnlineConfigured == true) state?.ReportConnectionState(connecting, status); }

        private void Update()
        {
            if (Interlocked.Exchange(ref accountChangePending, 0) != 0) AccountChanged();
            state?.Tick(Time.unscaledTimeAsDouble);
        }

        private void Host()
        {
            if (!AuthorizeCurrentMode()) return;
            if (!OnlineSelected || port?.OnlineConfigured == true)
            {
                var displayName = account?.ActiveDisplayName;
                if (string.IsNullOrWhiteSpace(displayName) && port is SmallArena.Networking.ArenaNetworkManager net)
                    displayName = net.ClientDisplayName?.Invoke();
                if (string.IsNullOrWhiteSpace(displayName)) displayName = "Player";
                var defaultRoomName = AuthInputValidator.FormatDefaultRoomName(displayName);
                view.HostRoom.Show(OnlineSelected, state?.Busy ?? transportConnecting, state?.Status ?? "", defaultRoomName);
            }
        }

        private void CreateHostedRoom(string roomName, bool isPublic)
        {
            if (!AuthorizeCurrentMode()) return;
            if (!OnlineSelected || port?.OnlineConfigured == true) state?.Host(roomName, isPublic);
        }
        private void CancelHosting()
        {
            if (transportConnecting) return;
            state?.Hide(); view.HostRoom.Hide(); Show();
        }
        private void JoinCode() { if (!OnlineSelected || !AuthorizeCurrentMode()) return; if (port?.OnlineConfigured == true) state?.Join(view.RoomCodeInput.text); }

        private void JoinDirect(string host, string portText)
        {
            if (transportConnecting || !AuthorizeCurrentMode()) return;
            if (OnlineSelected) SelectLan();
            state?.JoinDirect(host, portText);
        }

        private void RefreshRooms() { if (!AuthorizeCurrentMode()) return; if (!OnlineSelected || port?.OnlineConfigured == true) state?.Refresh(); }

        private void NormalizeCode(string code)
        {
            view.RoomCodeInput.SetTextWithoutNotify(RoomCodeGenerator.Normalize(code));
            view.UpdateCodeJoinInteractable(state?.Busy ?? transportConnecting);
        }

        private void Render() { if (!AuthorizeCurrentMode()) return; if (OnlineSelected && port?.OnlineConfigured != true) return; view.SetMode(OnlineSelected); view.SetVisible(state.Visible); view.Render(state, code => { if (AuthorizeCurrentMode()) state.Join(code); }); }

        private void OnDisable()
        {
            if (view != null)
            {
                if (view.SignInButton != null) view.SignInButton.onClick.RemoveListener(SignIn);
                if (view.SwitchToLanButton != null) view.SwitchToLanButton.onClick.RemoveListener(SelectLan);
                if (view.DirectConnect != null) view.DirectConnect.JoinRequested -= JoinDirect;
                if (view.HostRoom != null)
                { view.HostRoom.CreateRequested -= CreateHostedRoom; view.HostRoom.Cancel.onClick.RemoveListener(CancelHosting); }
                view.HostButton.onClick.RemoveListener(Host);
                view.JoinCodeButton.onClick.RemoveListener(JoinCode);
                view.RefreshButton.onClick.RemoveListener(RefreshRooms);
                view.RoomCodeInput.onValueChanged.RemoveListener(NormalizeCode);
                if (view.LanButton != null) view.LanButton.onClick.RemoveListener(SelectLan);
                if (view.OnlineButton != null) view.OnlineButton.onClick.RemoveListener(SelectOnline);
            }
            state?.Dispose(); state = null;
            if (!ReferenceEquals(account, null)) account.Store.Changed -= QueueAccountChanged;
        }
    }
}
