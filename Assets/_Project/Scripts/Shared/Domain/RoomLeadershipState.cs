using System;
using System.Collections.Generic;

namespace SmallArena.Domain
{
    /// <summary>One room-epoch owner proof. Only its SHA-256 verifier is retained by the server.</summary>
    public sealed class RoomOwnerKeyValidator
    {
        private readonly byte[] verifier;
        public string RoomInstanceId { get; }
        public double Deadline { get; }
        public string ClaimedPlayerSessionId { get; private set; }
        public bool IsClaimed => ClaimedPlayerSessionId != null;
        public static string Generate() => ReconnectTokenGenerator.Generate();
        public static byte[] ComputeVerifier(string key)
        {
            if (!WellFormed(key)) throw new ArgumentException("Owner key must be a 256-bit Base64URL token.");
            return ReconnectTokenGenerator.Verifier(key);
        }
        public RoomOwnerKeyValidator(string roomInstanceId, byte[] expectedVerifier, double now, double lifetimeSeconds = 60)
        {
            OnlineMatch.RequireTime(now);
            if (!Guid.TryParseExact(roomInstanceId, "N", out _) || expectedVerifier == null || expectedVerifier.Length != 32
                || double.IsNaN(lifetimeSeconds) || lifetimeSeconds <= 0 || lifetimeSeconds > 60)
                throw new ArgumentException("A room epoch, SHA-256 verifier and lease of at most 60 seconds are required.");
            RoomInstanceId = roomInstanceId; verifier = (byte[])expectedVerifier.Clone();
            Deadline = OnlineMatch.AddDuration(now, lifetimeSeconds);
        }
        public bool HasPendingLease(double now) { OnlineMatch.RequireTime(now); return !IsClaimed && now < Deadline; }
        public bool Verify(string roomInstanceId, string key, double now)
        {
            OnlineMatch.RequireTime(now);
            return ReconnectTokenGenerator.Compare(verifier, ReconnectTokenGenerator.Verifier(key))
                & WellFormed(key) & (roomInstanceId == RoomInstanceId) & HasPendingLease(now);
        }
        public bool TryClaim(string roomInstanceId, string key, string playerSessionId, double now)
        {
            lock (verifier)
            {
                if (!Guid.TryParseExact(playerSessionId, "N", out _) || !Verify(roomInstanceId, key, now)) return false;
                ClaimedPlayerSessionId = playerSessionId; return true;
            }
        }
        private static bool WellFormed(string key)
        {
            if (key == null || key.Length != 43) return false;
            foreach (var c in key)
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_')) return false;
            return true;
        }
    }

    /// <summary>Server-assigned join order survives rebinds; returning peers never preempt an eligible leader.</summary>
    public sealed class RoomLeadershipState
    {
        private sealed class Member { public ulong Ordinal; public bool Eligible; }
        private readonly Dictionary<int, Member> members = new Dictionary<int, Member>();
        private ulong nextOrdinal;
        public int? LeaderConnectionId { get; private set; }
        public ulong Revision { get; private set; }
        public void Add(int connectionId)
        {
            members.Add(connectionId, new Member { Ordinal = checked(++nextOrdinal), Eligible = true });
            PromoteNextLeader();
        }
        public void Remove(int connectionId) { members.Remove(connectionId); PromoteNextLeader(); }
        public void SetEligible(int connectionId, bool eligible)
        { if (members.TryGetValue(connectionId, out var member)) member.Eligible = eligible; PromoteNextLeader(); }
        public bool Rebind(int oldConnectionId, int newConnectionId)
        {
            if (!members.TryGetValue(oldConnectionId, out var member) || oldConnectionId != newConnectionId && members.ContainsKey(newConnectionId)) return false;
            members.Remove(oldConnectionId); member.Eligible = false; members.Add(newConnectionId, member);
            PromoteNextLeader(); return true;
        }
        public int? PromoteNextLeader()
        {
            if (LeaderConnectionId.HasValue && members.TryGetValue(LeaderConnectionId.Value, out var current) && current.Eligible) return LeaderConnectionId;
            int? selected = null; var ordinal = ulong.MaxValue;
            foreach (var pair in members)
                if (pair.Value.Eligible && pair.Value.Ordinal < ordinal) { selected = pair.Key; ordinal = pair.Value.Ordinal; }
            if (selected != LeaderConnectionId) { LeaderConnectionId = selected; Revision = checked(Revision + 1); }
            return selected;
        }
        public static bool CanReset(int activeMembers, int retainedSessions, bool pendingOwnerLease = false)
        {
            if (activeMembers < 0 || retainedSessions < 0) throw new ArgumentOutOfRangeException();
            return activeMembers == 0 && retainedSessions == 0 && !pendingOwnerLease;
        }
    }
}
