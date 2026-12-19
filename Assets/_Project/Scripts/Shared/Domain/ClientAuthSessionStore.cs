using System;

namespace SmallArena.Domain
{
    public enum FirstRunTutorialStatus { Unknown, Legacy, Pending, Completed }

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
        private long generation;
        private long profileRevision;
        public event Action Changed;
        public AuthenticatedUserSession Current { get { lock (sync) return current; } }
        public AuthenticatedUserSession CurrentAtGeneration(long expectedGeneration)
        { lock (sync) return generation == expectedGeneration ? current : null; }
        public long Generation { get { lock (sync) return generation; } }
        public long ProfileRevision { get { lock (sync) return profileRevision; } }
        public bool IsAuthenticated { get { lock (sync) return current != null; } }
        public bool NeedsProactiveRefresh(DateTimeOffset utcNow, TimeSpan leadWindow)
        { lock (sync) return current != null && utcNow + leadWindow >= current.AccessExpiresAtUtc; }
        public void SetAuthenticatedSession(AuthenticatedUserSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            lock (sync) { current?.ClearSecrets(); current = session; generation++; }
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
                current?.ClearSecrets(); current = null; generation++;
            }
            Changed?.Invoke(); return true;
        }
        public void Clear() => BeginLogin();

        internal long BeginLogin()
        {
            long selected;
            lock (sync) { current?.ClearSecrets(); current = null; selected = ++generation; }
            Changed?.Invoke();
            return selected;
        }
    }
}
