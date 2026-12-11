using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SmallArena.Domain
{
    public readonly struct VerifiedPlayerIdentity
    {
        public string UserId { get; }
        public string Username { get; }
        public string DisplayName { get; }
        public string AuthSessionId { get; }
        public VerifiedPlayerIdentity(string userId, string username, string displayName, string authSessionId)
        {
            if (!TokenId(userId) || !TokenId(authSessionId) || username == null || username.Length < 3 || username.Length > 20
                || !username.All(c => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_')
                || !ValidDisplayName(displayName)) throw new ArgumentException("Invalid verified identity.");
            UserId = userId; Username = username; DisplayName = displayName; AuthSessionId = authSessionId;
        }
        private static bool TokenId(string value) => value != null && value.Length == 43
            && value.All(c => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_');
        private static bool ValidDisplayName(string value)
        {
            if (value == null || value != value.Trim()) return false;
            var count = 0;
            for (var i = 0; i < value.Length; i++, count++)
            {
                if (char.IsSurrogate(value[i]) && (!char.IsHighSurrogate(value[i]) || i + 1 == value.Length || !char.IsLowSurrogate(value[i + 1]))) return false;
                var category = CharUnicodeInfo.GetUnicodeCategory(value, i);
                if (category == UnicodeCategory.Control || category == UnicodeCategory.Format || category == UnicodeCategory.OtherNotAssigned
                    || category == UnicodeCategory.LineSeparator || category == UnicodeCategory.ParagraphSeparator) return false;
                if (char.IsHighSurrogate(value[i])) i++;
            }
            return count >= 2 && count <= 24;
        }
    }
    public static class TicketAdmissionPolicy
    {
        public static bool IsDuplicateUser(string userId, IEnumerable<string> admittedUsers)
            => !string.IsNullOrEmpty(userId) && admittedUsers.Contains(userId, StringComparer.Ordinal);
    }
    [Serializable] public sealed class TicketConsumptionRequest
    { public string ticket, roomId, admissionAttemptId; public ulong allocationGeneration; public int protocolVersion = 5; }
    [Serializable] public sealed class TicketConsumptionResponse
    {
        public string userId, username, displayName, authSessionId;
        public VerifiedPlayerIdentity Verified() => new VerifiedPlayerIdentity(userId, username, displayName, authSessionId);
    }
}
