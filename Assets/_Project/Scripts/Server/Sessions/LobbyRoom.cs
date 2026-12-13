using System.Collections.Generic;
using System.Linq;
using SmallArena.Networking;
using SmallArena.Domain;

namespace SmallArena.Server.Sessions
{
    /// <summary>Server-owned membership/readiness rules. Connection IDs come from Mirror, never client payloads.</summary>
    public sealed class LobbyRoom
    {
        public const int Capacity = LobbyLimits.Capacity;
        private readonly Dictionary<int, LobbyMember> members = new Dictionary<int, LobbyMember>();
        private RoomLeadershipState leadership;
        private readonly Dictionary<int, VerifiedPlayerIdentity> identities = new Dictionary<int, VerifiedPlayerIdentity>();
        public VerifiedPlayerIdentity? IdentityFor(int id) => identities.TryGetValue(id, out var identity) ? identity : (VerifiedPlayerIdentity?)null;
        public bool HasUser(string userId) => TicketAdmissionPolicy.IsDuplicateUser(userId, members.Values.Select(m => m.UserId));
        public int? LeaderConnectionId => leadership != null ? leadership.LeaderConnectionId : members.Values.Where(m => m.IsHost).Select(m => (int?)m.ConnectionId).FirstOrDefault();
        public LobbyPhase Phase { get; private set; } = LobbyPhase.Offline;
        public int Count => members.Count;
        public event System.Action<string> VerifiedUserRemoved;
        public bool CanStart => Phase == LobbyPhase.Waiting && Count >= 2 && AllReady;
        public bool AllReady => Count > 0 && members.Values.All(member => member.IsReady && !member.IsDisconnectedGrace);
        public LobbyMember[] Members => members.Values.OrderBy(member => member.SlotIndex).ToArray();

        public void Open(bool dedicated = false) { members.Clear(); identities.Clear(); leadership = dedicated ? new RoomLeadershipState() : null; Phase = LobbyPhase.Waiting; }
        public void Close() { members.Clear(); identities.Clear(); leadership = null; Phase = LobbyPhase.Offline; }
        public bool TryJoin(int id, bool isHost, VerifiedPlayerIdentity? identity = null, string guestDisplayName = "Guest")
        {
            if (Phase != LobbyPhase.Waiting || members.ContainsKey(id) || Count >= Capacity || HasUser(identity?.UserId)) return false;
            var slot = Enumerable.Range(0, Capacity).First(index => !members.Values.Any(member => member.SlotIndex == index));
            members.Add(id, new LobbyMember { ConnectionId = id, SlotIndex = slot, IsHost = isHost, UserId = identity?.UserId, Username = identity?.Username, DisplayName = identity?.DisplayName ?? guestDisplayName });
            if (identity.HasValue) identities.Add(id, identity.Value);
            if (leadership != null) { leadership.Add(id); PromoteNextLeader(); }
            return true;
        }
        public bool Remove(int id)
        {
            if (!members.Remove(id)) return false;
            if (identities.TryGetValue(id, out var identity)) VerifiedUserRemoved?.Invoke(identity.UserId);
            identities.Remove(id);
            leadership?.Remove(id); PromoteNextLeader(); return true;
        }
        public void PromoteNextLeader()
        {
            if (leadership == null) return;
            var leader = leadership.PromoteNextLeader();
            foreach (var id in members.Keys.ToArray())
            { var member = members[id]; member.IsHost = id == leader; members[id] = member; }
        }
        public bool RemoveSession(string session)
        {
            if (string.IsNullOrEmpty(session)) return false;
            var member = members.Values.FirstOrDefault(m => m.PlayerSessionId == session);
            return member.PlayerSessionId == session && Remove(member.ConnectionId);
        }
        public bool AssignSession(int id, string session)
        {
            if (!members.TryGetValue(id, out var member)) return false;
            member.PlayerSessionId = session; members[id] = member; return true;
        }
        public bool Retain(int id)
        {
            if (!members.TryGetValue(id, out var member)) return false;
            member.IsDisconnectedGrace = true; member.IsReady = false; members[id] = member;
            leadership?.SetEligible(id, false); PromoteNextLeader(); return true;
        }
        public bool Rebind(string session, int newConnection)
        {
            var found = members.Values.FirstOrDefault(m => m.PlayerSessionId == session);
            if (string.IsNullOrEmpty(found.PlayerSessionId) || !found.IsDisconnectedGrace || members.ContainsKey(newConnection) && newConnection != found.ConnectionId) return false;
            if (leadership != null && !leadership.Rebind(found.ConnectionId, newConnection)) return false;
            if (identities.TryGetValue(found.ConnectionId, out var identity))
            { identities.Remove(found.ConnectionId); identities[newConnection] = identity; }
            members.Remove(found.ConnectionId); found.ConnectionId = newConnection; found.IsReady = false;
            members.Add(newConnection, found); PromoteNextLeader(); return true;
        }
        public void CommitBinding(string session)
        {
            foreach (var id in members.Keys.ToArray())
            { var member = members[id]; if (member.PlayerSessionId == session) { member.IsDisconnectedGrace = false; members[id] = member; leadership?.SetEligible(id, true); } }
            PromoteNextLeader();
        }
        public bool SetReady(int id, bool ready)
        {
            if (Phase != LobbyPhase.Waiting || !members.TryGetValue(id, out var member) || member.IsDisconnectedGrace || member.IsReady == ready) return false;
            member.IsReady = ready;
            members[id] = member;
            return true;
        }
        public bool TryStart(int requester)
        {
            if (!CanStart || !members.TryGetValue(requester, out var member) || !member.IsHost) return false;
            Phase = LobbyPhase.Loading;
            return true;
        }
        public bool FinishLoading()
        {
            if (Phase != LobbyPhase.Loading) return false;
            Phase = LobbyPhase.Playing;
            return true;
        }
        public bool FailLoading()
        {
            if (Phase != LobbyPhase.Loading) return false;
            Phase = LobbyPhase.Failed;
            return true;
        }
        public bool RecoverDedicatedStart()
        {
            if (leadership == null || Phase != LobbyPhase.Failed) return false;
            foreach (var id in members.Keys.ToArray())
            { var member = members[id]; member.IsReady = false; members[id] = member; }
            Phase = LobbyPhase.Waiting; return true;
        }
        public bool ReturnToWaiting()
        {
            if (Phase != LobbyPhase.Playing) return false;
            foreach (var id in members.Keys.ToArray())
            { var member = members[id]; member.IsReady = false; members[id] = member; }
            Phase = LobbyPhase.Waiting; return true;
        }
    }
}
