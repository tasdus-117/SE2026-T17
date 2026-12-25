using System;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace SmallArena.Domain
{
    public enum FirstRunTutorialStatus { Unknown, Legacy, Pending, Completed }

    /// <summary>RAM-only ephemeral Guest identity for Offline and local LAN play. Holds zero auth tokens.</summary>
    public sealed class GuestSession
    {
        private const string CodeAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
        public string GuestId { get; }
        public string Username { get; }
        public string DisplayName { get; }

        public GuestSession(string guestId, string username, string displayName)
        {
            if (!AuthInputValidator.IsValidProfile(guestId, username, displayName))
                throw new ArgumentException("Invalid guest session.");
            GuestId = guestId;
            Username = username;
            DisplayName = displayName;
        }

        public static GuestSession Create(Func<string, bool> isDisplayNameTaken = null, Func<string, bool> isIdTaken = null)
        {
            var code = GenerateCode(isDisplayNameTaken);
            var id = GenerateId(isIdTaken);
            return new GuestSession(id, "guest_" + code.ToLowerInvariant(), "Guest-" + code);
        }

        public static VerifiedPlayerIdentity CreateEphemeralLanIdentity(
            IEnumerable<string> existingDisplayNames = null,
            IEnumerable<string> existingUserIds = null,
            GuestSession preferred = null)
        {
            var takenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (existingDisplayNames != null)
                foreach (var name in existingDisplayNames)
                    if (!string.IsNullOrEmpty(name)) takenNames.Add(name);
            var takenIds = new HashSet<string>(StringComparer.Ordinal);
            if (existingUserIds != null)
                foreach (var id in existingUserIds)
                    if (!string.IsNullOrEmpty(id)) takenIds.Add(id);

            var selected = preferred != null && !takenNames.Contains(preferred.DisplayName) && !takenIds.Contains(preferred.GuestId)
                ? preferred
                : Create(takenNames.Contains, takenIds.Contains);
            return new VerifiedPlayerIdentity(selected.GuestId, selected.Username, selected.DisplayName, ReconnectTokenGenerator.Generate());
        }

        private static string GenerateCode(Func<string, bool> isDisplayNameTaken)
        {
            var bytes = new byte[4];
            var chars = new char[4];
            using (var random = RandomNumberGenerator.Create())
            {
                for (var attempt = 0; attempt < 64; attempt++)
                {
                    random.GetBytes(bytes);
                    for (var i = 0; i < 4; i++) chars[i] = CodeAlphabet[bytes[i] % CodeAlphabet.Length];
                    var code = new string(chars);
                    if (isDisplayNameTaken == null || !isDisplayNameTaken("Guest-" + code)) return code;
                }
            }
            return new string(chars);
        }

        private static string GenerateId(Func<string, bool> isIdTaken)
        {
            for (var attempt = 0; attempt < 64; attempt++)
            {
                var id = ReconnectTokenGenerator.Generate();
                if (isIdTaken == null || !isIdTaken(id)) return id;
            }
            return ReconnectTokenGenerator.Generate();
        }
    }

    public sealed class AuthenticatedUserSession
    {
        public string UserId { get; }
        public long SettingsRevision { get; }
        public FirstRunTutorialStatus TutorialStatus { get; internal set; }
        public string Username { get; }
        public string DisplayName { get; private set; }
        public string AccessToken { get; private set; }
        public string RefreshToken { get; private set; }
        public DateTimeOffset AccessExpiresAtUtc { get; }
        public DateTimeOffset RefreshExpiresAtUtc { get; }
        public DateTimeOffset AbsoluteExpiresAtUtc { get; }
        public AuthenticatedUserSession(string userId, string username, string displayName, string accessToken, string refreshToken,
            DateTimeOffset accessExpiresAtUtc, DateTimeOffset refreshExpiresAtUtc, DateTimeOffset absoluteExpiresAtUtc,
            long settingsRevision = 0, FirstRunTutorialStatus tutorialStatus = FirstRunTutorialStatus.Unknown)
        {
            if (!AuthInputValidator.IsValidProfile(userId, username, displayName) || !ValidToken(accessToken) || !ValidToken(refreshToken) || accessExpiresAtUtc > absoluteExpiresAtUtc
                || refreshExpiresAtUtc > absoluteExpiresAtUtc) throw new ArgumentException("Invalid auth session.");
            SettingsRevision = settingsRevision; UserId = userId; Username = username; DisplayName = displayName; AccessToken = accessToken; RefreshToken = refreshToken;
            TutorialStatus = tutorialStatus;
            AccessExpiresAtUtc = accessExpiresAtUtc; RefreshExpiresAtUtc = refreshExpiresAtUtc; AbsoluteExpiresAtUtc = absoluteExpiresAtUtc;
        }
        private static bool ValidToken(string token)
        {
            if (token == null || token.Length != 43) return false;
            foreach (var c in token) if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_')) return false;
            return true;
        }
        internal void ClearSecrets() { AccessToken = RefreshToken = null; }
        internal void SetDisplayName(string value) { DisplayName = value; }
    }

    /// <summary>Process memory only. Epoch changes fence login/refresh and room responses after account changes.</summary>
    public sealed class ClientAuthSessionStore
    {
        private readonly object sync = new object();
        private AuthenticatedUserSession current;
        private GuestSession guest;
        private long generation;
        private long profileRevision;
        public event Action Changed;
        public AuthenticatedUserSession Current { get { lock (sync) return current; } }
        public GuestSession Guest { get { lock (sync) return guest; } }
        public AuthenticatedUserSession CurrentAtGeneration(long expectedGeneration)
        { lock (sync) return generation == expectedGeneration ? current : null; }
        public long Generation { get { lock (sync) return generation; } }
        public long ProfileRevision { get { lock (sync) return profileRevision; } }
        public bool IsAuthenticated { get { lock (sync) return current != null; } }
        public bool IsGuest { get { lock (sync) return current == null && guest != null; } }
        public bool HasLocalOrLanSession { get { lock (sync) return current != null || guest != null; } }
        public string ActiveDisplayName { get { lock (sync) return current?.DisplayName ?? guest?.DisplayName; } }
        public bool NeedsProactiveRefresh(DateTimeOffset utcNow, TimeSpan leadWindow)
        { lock (sync) return current != null && utcNow + leadWindow >= current.AccessExpiresAtUtc; }
        public void SetAuthenticatedSession(AuthenticatedUserSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            lock (sync) { current?.ClearSecrets(); current = session; guest = null; generation++; }
            Changed?.Invoke();
        }
        public GuestSession EnterGuestMode(GuestSession session = null)
        {
            var next = session ?? GuestSession.Create();
            lock (sync) { current?.ClearSecrets(); current = null; guest = next; generation++; }
            Changed?.Invoke();
            return next;
        }
        public void ExitGuestMode()
        {
            lock (sync)
            {
                if (guest == null) return;
                guest = null;
                generation++;
            }
            Changed?.Invoke();
        }
        internal long? TryCompleteLogin(long expectedGeneration, AuthenticatedUserSession session)
        {
            long selected;
            lock (sync)
            {
                if (generation != expectedGeneration) { session.ClearSecrets(); return null; }
                current?.ClearSecrets();
                current = session;
                guest = null;
                selected = ++generation;
            }
            Changed?.Invoke();
            return selected;
        }
        public bool TryReplace(long expectedGeneration, AuthenticatedUserSession session, long? expectedProfileRevision = null)
        {
            lock (sync)
            {
                if (generation != expectedGeneration || current == null || current.UserId != session.UserId) { session.ClearSecrets(); return false; }
                if (expectedProfileRevision.HasValue && profileRevision != expectedProfileRevision.Value) session.SetDisplayName(current.DisplayName);
                // A refresh started before the completion write may still return Pending.
                if (current.TutorialStatus == FirstRunTutorialStatus.Completed) session.TutorialStatus = FirstRunTutorialStatus.Completed;
                current.ClearSecrets(); current = session;
            }
            Changed?.Invoke(); return true;
        }
        internal bool TryMarkTutorialCompleted(long expectedGeneration)
        {
            lock (sync)
            {
                if (generation != expectedGeneration || current == null) return false;
                if (current.TutorialStatus != FirstRunTutorialStatus.Pending) return true;
                current.TutorialStatus = FirstRunTutorialStatus.Completed;
            }
            Changed?.Invoke();
            return true;
        }
        public bool TryUpdateProfile(long expectedGeneration, string userId, string username, string displayName)
        {
            if (displayName == null || displayName != displayName.Trim() || AuthInputValidator.ValidateDisplayName(displayName).Length != 0) return false;
            lock (sync)
            {
                if (generation != expectedGeneration || current == null || current.UserId != userId || current.Username != username) return false;
                current.SetDisplayName(displayName); profileRevision++;
            }
            Changed?.Invoke(); return true;
        }
        public bool TryClear(long expectedGeneration)
        {
            lock (sync)
            {
                if (generation != expectedGeneration) return false;
                current?.ClearSecrets(); current = null; guest = null; generation++;
            }
            Changed?.Invoke(); return true;
        }
        public void Clear() => BeginLogin();

        internal long BeginLogin()
        {
            long selected;
            lock (sync) { current?.ClearSecrets(); current = null; guest = null; selected = ++generation; }
            Changed?.Invoke();
            return selected;
        }
    }
}
