using System;

namespace SmallArena.Domain
{
    // Read-only contracts keep presentation independent of Runtime and Server implementations.
    public interface IMatchStateSource
    {
        MatchState CurrentState { get; }
        event Action<MatchState> OnMatchStateChanged;
    }

    public interface IRoomBrowserPort
    {
        RoomSessionMode DirectoryMode { get; }
        RoomSessionMode ActiveSessionMode { get; }
        bool OnlineConfigured { get; }
        bool DirectoryBusy { get; }
        bool DirectoryRefreshing { get; }
        string DirectoryStatus { get; }
        string DirectoryListStatus { get; }
        bool SelectDirectoryMode(RoomSessionMode mode);
        string CurrentRoomCode { get; }
        bool IsRoomPublic { get; }
        event Action RoomsDiscovered;
        void SetBrowsing(bool active);
        void StartHostedRoom(string roomName = null, bool isPublic = true);
        void JoinDirectRoom(string host, ushort port = 7777);
        bool TryJoinRoomByCode(string roomCode, out RoomJoinFailureReason failureReason);
        void JoinRoomByCode(string roomCode, Action<RoomJoinFailureReason> completed);
        void CancelRoomCodeJoin();
        System.Collections.Generic.IReadOnlyList<RoomListingInfo> GetDiscoveredPublicRooms();
        void RefreshDiscoveredRooms();
    }

    public interface IHealthSource
    {
        int CurrentHealth { get; }
        int MaxHealth { get; }
        event Action<int, int> OnHealthChanged;
    }

    public interface IDamageSource
    {
        int CurrentDamage { get; }
        event Action<int> OnDamageChanged;
    }

    public interface IMatchEndParticipant
    {
        void EndMatch();
    }

    public interface IMatchGameplayParticipant
    {
        void SetGameplayAllowed(bool allowed);
    }

    public interface IMatchHudReadiness
    {
        bool IsReady { get; }
        bool IsBoundTo(IMatchStateSource manager, IHealthSource health, IDamageSource combat);
    }
}
