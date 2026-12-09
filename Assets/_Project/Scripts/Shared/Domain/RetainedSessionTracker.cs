using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SmallArena.Domain
{
    public enum SessionConnectionState : byte { Connected, DisconnectedGrace, AwaitingBaselineAck, Expired }
    public enum ReconnectRejectedReason : byte { None, InvalidToken, GraceExpired, SessionNotFound, RoomMismatch, MatchEnded, Busy, ProtocolMismatch, BaselineTimeout }

    public static class ReconnectTokenGenerator
    {
        public static string Generate()
        {
            var bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
        internal static byte[] Verifier(string token)
        { using (var hash = SHA256.Create()) return hash.ComputeHash(Encoding.UTF8.GetBytes(token ?? "")); }
        public static bool ConstantTimeEquals(string expected, string supplied)
            => Compare(Verifier(expected), Verifier(supplied)) & ValidToken(expected) & ValidToken(supplied);
        private static bool ValidToken(string token) => token != null && token.Length == 43
            && token.All(c => c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-' || c == '_');
        internal static bool Compare(byte[] left, byte[] right)
        {
            var difference = 0;
            for (var i = 0; i < 32; i++) difference |= left[i] ^ right[i];
            return difference == 0;
        }
    }

    public sealed class RetainedPlayerSession
    {
        internal RetainedPlayerSession(string id, string room, string instance, string token, long binding, string userId)
        { PlayerSessionId = id; RoomCode = room; RoomInstanceId = instance; TokenVerifier = ReconnectTokenGenerator.Verifier(token); ConnectionKey = binding; UserId = userId; }
        internal byte[] TokenVerifier { get; }
        public string PlayerSessionId { get; }
        public string UserId { get; }
        public string RoomCode { get; }
        public string RoomInstanceId { get; }
        public long ConnectionKey { get; internal set; }
        public uint BindingGeneration { get; internal set; } = 1;
        public SessionConnectionState State { get; internal set; }
        public double GraceDeadline { get; internal set; }
        public double ClaimDeadline { get; internal set; }
        public string RequestId { get; internal set; }
        public string SnapshotId { get; internal set; }
        public string SnapshotContext { get; internal set; }
        public ulong SnapshotRevision { get; internal set; }
        public bool CanAcceptInput(long binding, uint generation) => State == SessionConnectionState.Connected
            && ConnectionKey == binding && BindingGeneration == generation;
    }

    /// <summary>One main-thread transaction per request; callers supply a monotonic server clock and unique connection-instance keys.</summary>
    public sealed class RetainedSessionTracker
    {
        private readonly Dictionary<string, RetainedPlayerSession> sessions = new Dictionary<string, RetainedPlayerSession>(StringComparer.Ordinal);
        private readonly double grace;
        private double lastTime;
        public RetainedSessionTracker(double graceSeconds)
        { OnlineMatch.RequireTime(graceSeconds); if (graceSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(graceSeconds)); grace = graceSeconds; }
        public IReadOnlyList<RetainedPlayerSession> Sessions => sessions.Values.ToArray();
        public int ReservedCount => sessions.Values.Count(s => s.State != SessionConnectionState.Expired);
        public RetainedPlayerSession Find(string id) => id != null && sessions.TryGetValue(id, out var session) ? session : null;
        private void Observe(double now)
        { OnlineMatch.RequireTime(now); if (now < lastTime) throw new ArgumentOutOfRangeException(nameof(now)); lastTime = now; }
        public RetainedPlayerSession Register(string room, string instance, long binding, out string token, string userId = null)
        {
            if (!RoomCodeGenerator.IsValid(room) || !Guid.TryParseExact(instance, "N", out _) || binding <= 0 || ReservedCount >= 4
                || sessions.Values.Any(s => s.State != SessionConnectionState.Expired && s.ConnectionKey == binding)) throw new InvalidOperationException("Invalid session admission.");
            foreach (var old in sessions.Values.Where(s => s.State == SessionConnectionState.Expired).Take(Math.Max(0, sessions.Count - 15)).ToArray()) sessions.Remove(old.PlayerSessionId);
            token = ReconnectTokenGenerator.Generate();
            var record = new RetainedPlayerSession(Guid.NewGuid().ToString("N"), room, instance, token, binding, userId);
            sessions.Add(record.PlayerSessionId, record); return record;
        }
        public bool Disconnect(RetainedPlayerSession record, long binding, double now, bool eligible, bool voluntary, double? graceSeconds = null)
        {
            Observe(now);
            if (record == null || Find(record.PlayerSessionId) != record || record.State == SessionConnectionState.Expired || record.ConnectionKey != binding) return false;
            if (voluntary || !eligible) { Expire(record); return false; }
            if (record.State == SessionConnectionState.Connected) record.GraceDeadline = OnlineMatch.AddDuration(now, graceSeconds ?? grace);
            record.State = SessionConnectionState.DisconnectedGrace; record.ConnectionKey = 0;
            record.SnapshotId = null; record.SnapshotContext = null; record.RequestId = null;
            return true;
        }
        public ReconnectRejectedReason BeginResume(string room, string instance, string id, string token, string requestId, long binding, double now, out RetainedPlayerSession record, string userId = null)
        {
            Observe(now); record = Find(id);
            if (record == null) return ReconnectRejectedReason.SessionNotFound;
            if (!ReconnectTokenGenerator.Compare(record.TokenVerifier, ReconnectTokenGenerator.Verifier(token))) return ReconnectRejectedReason.InvalidToken;
            if (!string.Equals(record.UserId, userId, StringComparison.Ordinal)) return ReconnectRejectedReason.InvalidToken;
            if (record.RoomCode != room || record.RoomInstanceId != instance) return ReconnectRejectedReason.RoomMismatch;
            if (record.State == SessionConnectionState.Expired || now >= record.GraceDeadline && record.State != SessionConnectionState.Connected) return ReconnectRejectedReason.GraceExpired;
            if (record.State == SessionConnectionState.AwaitingBaselineAck && now >= record.ClaimDeadline) return ReconnectRejectedReason.BaselineTimeout;
            if (record.State == SessionConnectionState.AwaitingBaselineAck && record.ConnectionKey == binding && record.RequestId == requestId) return ReconnectRejectedReason.None;
            if (record.State != SessionConnectionState.DisconnectedGrace) return ReconnectRejectedReason.Busy;
            if (binding <= 0 || !Guid.TryParseExact(requestId, "N", out _) || token == null || token.Length != 43 || record.BindingGeneration == uint.MaxValue) return ReconnectRejectedReason.ProtocolMismatch;
            record.BindingGeneration++;
            record.ConnectionKey = binding; record.RequestId = requestId;
            record.State = SessionConnectionState.AwaitingBaselineAck;
            record.ClaimDeadline = Math.Min(record.GraceDeadline, now + 5);
            return ReconnectRejectedReason.None;
        }
        public bool PrepareSnapshot(RetainedPlayerSession record, long binding, string snapshotId, string context, ulong revision, double now)
        {
            Observe(now);
            if (record == null || Find(record.PlayerSessionId) != record || record.State != SessionConnectionState.AwaitingBaselineAck || record.ConnectionKey != binding
                || now >= record.ClaimDeadline || !Guid.TryParseExact(snapshotId, "N", out _) || string.IsNullOrEmpty(context)) return false;
            record.SnapshotId = snapshotId; record.SnapshotContext = context; record.SnapshotRevision = revision; return true;
        }
        public bool Acknowledge(RetainedPlayerSession record, long binding, uint generation, string snapshot, string context, ulong revision, double now)
        {
            Observe(now);
            if (record == null || Find(record.PlayerSessionId) != record || string.IsNullOrEmpty(snapshot) || string.IsNullOrEmpty(context)
                || record.ConnectionKey != binding || record.BindingGeneration != generation
                || record.SnapshotId != snapshot || record.SnapshotContext != context || record.SnapshotRevision != revision) return false;
            if (record.State == SessionConnectionState.Connected) return true; // Exact duplicate ACK is harmless.
            if (record.State != SessionConnectionState.AwaitingBaselineAck || now >= record.ClaimDeadline) return false;
            record.State = SessionConnectionState.Connected; return true;
        }
        public IReadOnlyList<RetainedPlayerSession> Due(double now)
        {
            Observe(now);
            return sessions.Values.Where(s => s.State == SessionConnectionState.DisconnectedGrace && now >= s.GraceDeadline
                || s.State == SessionConnectionState.AwaitingBaselineAck && now >= s.ClaimDeadline).ToArray();
        }
        public void Expire(RetainedPlayerSession record)
        { if (record == null) return; record.State = SessionConnectionState.Expired; record.ConnectionKey = 0; record.SnapshotId = null; record.RequestId = null; }
        public void Clear() { foreach (var session in sessions.Values) Expire(session); sessions.Clear(); }
    }
}
