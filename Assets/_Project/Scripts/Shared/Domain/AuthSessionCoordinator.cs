using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SmallArena.Domain
{
    public sealed class ClientHttpResponse
    {
        public int Status;
        public string Body;
        public int RetryAfterSeconds;
    }
    public interface IClientAuthHttp
    {
        Task<ClientHttpResponse> SendAsync(string method, string path, object body, IReadOnlyDictionary<string, string> headers, CancellationToken cancellation);
        T Read<T>(string json) where T : class;
    }
    public sealed class ClientServiceException : Exception
    {
        public int Status { get; }
        public string Code { get; }
        public int RetryAfterSeconds { get; }
        public ClientServiceException(int status, string code, int retryAfter = 0) : base(MessageFor(status, code))
        { Status = status; Code = code; RetryAfterSeconds = retryAfter; }
        private static string MessageFor(int status, string code)
        {
            if (status == 401) return "Session expired or credentials invalid. Please sign in.";
            if (code == "room_code_required") return "Private room requires the correct room code. Check the code and try again.";
            if (code == "no_available_rooms") return "No dedicated rooms available. Try Create Room again later.";
            if (code == "active_room_quota") return "A room or reservation is already active. Leave the room or wait up to 30s before retrying.";
            if (code == "username_unavailable") return "Username is already in use.";
            if (code == "tutorial_status_unavailable") return "The account service did not provide Tutorial status. Please try signing in again.";
            if (status == 429) return "Too many attempts. Please wait before retrying.";
            if (code == "invalid_display_name") return "Display name must have 2-24 printable characters.";
            if (status == 400 || status == 422) return "Check the fields and use an uncommon 15-128 character password.";
            if (status == 409) return "Room or account state changed. Refresh and try again.";
            if (status == 404) return "Room not found. Check the room code.";
            return "Service unavailable. Check your connection and try again.";
        }
    }
    [Serializable] public sealed class AuthProfileDto { public string id, username, displayName; }
    [Serializable] public sealed class AuthTokensDto { public string accessToken, refreshToken, tutorialStatus; public int expiresInSeconds; public long settingsRevision; public AuthProfileDto user; }
    [Serializable] public sealed class AuthCredentialsDto { public string username, password, clientFingerprint; }
    [Serializable] public sealed class AuthRegistrationDto { public string username, displayName, password; }
    [Serializable] public sealed class AuthRefreshDto { public string refreshToken; }
    [Serializable] public sealed class DisplayNameRequest { public string displayName; }
    [Serializable] public sealed class DisplayNameResponse { public string userId, username, displayName; }
    [Serializable] public sealed class AuthErrorDto { public string error, code; }
    [Serializable] public class DirectoryProtocolRequest { public int protocolVersion = 5; }
    [Serializable] public sealed class DirectoryAllocateRequest : DirectoryProtocolRequest { public string visibility = "public"; public string roomName = ""; }
    [Serializable] public sealed class DirectoryTicketRequest : DirectoryProtocolRequest { public string roomCode; }
    [Serializable] public sealed class DirectoryTicketDto { public string ticket; public int expiresInSeconds; public ulong allocationGeneration; public DirectoryRoomDto room; }

    /// <summary>Pure-C# session/request policy; engine adapters supply HTTP and JSON. No credential persistence.</summary>
    public class AuthSessionCoordinator
    {
        protected readonly IClientAuthHttp Http;
        public ClientAuthSessionStore Store { get; }
        public bool IsEndingSession { get; private set; }
        private readonly Func<DateTimeOffset> now;
        private readonly object refreshSync = new object();
        private Task refreshFlight;
        private Task logoutFlight;
        private long refreshGeneration;
        private readonly string fingerprint = Guid.NewGuid().ToString("N");
        public AuthSessionCoordinator(ClientAuthSessionStore store, IClientAuthHttp http, Func<DateTimeOffset> clock = null)
        { Store = store; Http = http; now = clock ?? (() => DateTimeOffset.UtcNow); }
        public static IReadOnlyDictionary<string, string> Headers(string token = null, string idempotencyKey = null)
        {
            var result = new Dictionary<string, string> { { "Cache-Control", "no-store" } };
            if (!string.IsNullOrEmpty(token)) result.Add("Authorization", "Bearer " + token);
            if (idempotencyKey != null) result.Add("Idempotency-Key", idempotencyKey);
            return result;
        }
        public async Task RegisterAsync(string username, string displayName, string password, CancellationToken cancellation = default)
        {
            var error = AuthInputValidator.Validate(username, displayName, password, true);
            if (error != "") throw new ArgumentException(error);
            var body = new AuthRegistrationDto { username = username, displayName = displayName?.Trim(), password = password };
            try { Check(await Http.SendAsync("POST", "/v1/auth/register", body, Headers(), cancellation)); }
            finally { body.password = null; }
        }
        public Task RegisterAsync(string username, string password, CancellationToken cancellation = default)
            => RegisterAsync(username, null, password, cancellation);
        public async Task<long> LoginAsync(string username, string password, CancellationToken cancellation = default)
        {
            // Registration policy must not prevent submitting existing credentials to the server.
            var error = AuthInputValidator.ValidateLogin(username, password);
            if (error != "") throw new ArgumentException(error);
            var epoch = Store.BeginLogin(); var started = now();
            var body = new AuthCredentialsDto { username = username, password = password, clientFingerprint = fingerprint };
            try
            {
                var response = await Http.SendAsync("POST", "/v1/auth/login", body, Headers(), cancellation);
                Check(response); cancellation.ThrowIfCancellationRequested();
                var session = Session(response.Body, started, started.AddHours(8));
                return Store.TryCompleteLogin(epoch, session) ?? throw new OperationCanceledException();
            }
            finally { body.password = null; }
        }
        private AuthenticatedUserSession Session(string json, DateTimeOffset started, DateTimeOffset absolute)
        {
            var dto = Http.Read<AuthTokensDto>(json);
            try
            {
                if (dto?.user == null || dto.expiresInSeconds <= 0 || dto.expiresInSeconds > 900) throw new ArgumentException();
                var tutorial = dto.tutorialStatus switch
                {
                    "legacy" => FirstRunTutorialStatus.Legacy,
                    "pending" => FirstRunTutorialStatus.Pending,
                    "completed" => FirstRunTutorialStatus.Completed,
                    _ => FirstRunTutorialStatus.Unknown
                };
                return new AuthenticatedUserSession(dto.user.id, dto.user.username, dto.user.displayName, dto.accessToken, dto.refreshToken,
                    Min(started.AddSeconds(dto.expiresInSeconds), absolute), Min(started.AddMinutes(60), absolute), absolute, dto.settingsRevision, tutorial);
            }
            catch (ArgumentException) { throw new ClientServiceException(503, "invalid_auth_response"); }
            finally { if (dto != null) dto.accessToken = dto.refreshToken = null; }
        }
        private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
        public Task RefreshAsync() => RefreshAtGeneration(Store.Generation);
        private Task RefreshAtGeneration(long epoch)
        {
            lock (refreshSync)
            {
                if (epoch != Store.Generation) throw new OperationCanceledException();
                if (refreshFlight == null || refreshFlight.IsCompleted || refreshGeneration != epoch)
                { refreshGeneration = epoch; refreshFlight = RefreshCoreAsync(epoch); }
                return refreshFlight;
            }
        }
        private async Task RefreshCoreAsync(long epoch)
        {
            var session = Store.CurrentAtGeneration(epoch); var started = now();
            if (session == null || started >= session.RefreshExpiresAtUtc) { Store.TryClear(epoch); throw new ClientServiceException(401, "session_expired"); }
            var body = new AuthRefreshDto { refreshToken = session.RefreshToken };
            var profileRevision = Store.ProfileRevision;
            try
            {
                // A caller cancelling a room request must not cancel a rotating refresh shared by other requests.
                var response = await Http.SendAsync("POST", "/v1/auth/refresh", body, Headers(), CancellationToken.None);
                Check(response);
                if (epoch != Store.Generation) throw new OperationCanceledException();
                var replacement = Session(response.Body, started, session.AbsoluteExpiresAtUtc);
                if (replacement.UserId != session.UserId || !Store.TryReplace(epoch, replacement, profileRevision)) throw new OperationCanceledException();
            }
            catch
            {
                // An ambiguous transport failure may have rotated the proof. Never retry that old refresh token.
                Store.TryClear(epoch);
                throw;
            }
            finally { body.refreshToken = null; }
        }
        public Task<ClientHttpResponse> SendAuthenticatedAsync(string method, string path, object body,
            string idempotencyKey = null, CancellationToken cancellation = default)
            => SendAtGenerationAsync(Store.Generation, method, path, body, idempotencyKey, cancellation);
        private async Task<ClientHttpResponse> SendAtGenerationAsync(long epoch, string method, string path, object body,
            string idempotencyKey, CancellationToken cancellation)
        {
            var session = Store.CurrentAtGeneration(epoch);
            if (session == null || IsEndingSession && path != "/v1/auth/logout") throw new ClientServiceException(401, "sign_in_required");
            if (now().AddSeconds(60) >= session.AccessExpiresAtUtc) await RefreshAtGeneration(epoch);
            cancellation.ThrowIfCancellationRequested();
            var usedToken = Store.CurrentAtGeneration(epoch)?.AccessToken;
            if (usedToken == null) throw new OperationCanceledException();
            var response = await Http.SendAsync(method, path, body, Headers(usedToken, idempotencyKey), cancellation);
            if (epoch != Store.Generation) throw new OperationCanceledException();
            if (response.Status == 401)
            {
                if (Store.CurrentAtGeneration(epoch)?.AccessToken == usedToken) await RefreshAtGeneration(epoch);
                cancellation.ThrowIfCancellationRequested();
                var retryToken = Store.CurrentAtGeneration(epoch)?.AccessToken;
                if (retryToken == null) throw new OperationCanceledException();
                response = await Http.SendAsync(method, path, body, Headers(retryToken, idempotencyKey), cancellation);
                if (epoch != Store.Generation) throw new OperationCanceledException();
                if (response.Status == 401) Store.TryClear(epoch);
            }
            Check(response); return response;
        }
        public async Task<AuthProfileDto> GetMeAsync(CancellationToken cancellation = default)
        {
            var response = await SendAuthenticatedAsync("GET", "/v1/auth/me", null, cancellation: cancellation);
            return Http.Read<AuthProfileDto>(response.Body);
        }
        public async Task CompleteFirstRunTutorialAsync(long generation)
        {
            var response = await SendAtGenerationAsync(generation, "PUT", "/me/tutorial-completion", null, null, CancellationToken.None);
            if (response.Status != 204) throw new ClientServiceException(503, "invalid_auth_response");
            if (!Store.TryMarkTutorialCompleted(generation)) throw new OperationCanceledException();
        }
        public async Task UpdateDisplayNameAsync(string newDisplayName, CancellationToken cancellation = default)
        {
            var error = AuthInputValidator.ValidateDisplayName(newDisplayName);
            if (error.Length != 0) throw new ArgumentException(error);
            var epoch = Store.Generation;
            var response = await SendAtGenerationAsync(epoch, "PATCH", "/v1/auth/display-name",
                new DisplayNameRequest { displayName = newDisplayName.Trim() }, null, cancellation);
            cancellation.ThrowIfCancellationRequested();
            var profile = Http.Read<DisplayNameResponse>(response.Body);
            if (profile == null) throw new ClientServiceException(503, "invalid_auth_response");
            if (!Store.TryUpdateProfile(epoch, profile.userId, profile.username, profile.displayName)) throw new OperationCanceledException();
        }
        public Task LogoutAsync(CancellationToken cancellation = default)
        {
            lock (refreshSync)
            {
                if (logoutFlight == null || logoutFlight.IsCompleted) logoutFlight = LogoutCoreAsync(cancellation);
                return logoutFlight;
            }
        }
        private async Task LogoutCoreAsync(CancellationToken cancellation)
        {
            var epoch = Store.Generation; IsEndingSession = true;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    var revoke = RevokeAsync(epoch, timeout.Token);
                    var completed = await Task.WhenAny(revoke, Task.Delay(Timeout.Infinite, timeout.Token));
                    if (completed != revoke)
                    {
                        // Observe a late transport failure without allowing it to affect a newer session.
                        _ = revoke.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                        throw new OperationCanceledException(timeout.Token);
                    }
                    await revoke;
                }
                finally { timeout.Cancel(); Store.TryClear(epoch); IsEndingSession = false; }
            }
        }
        private async Task RevokeAsync(long epoch, CancellationToken cancellation)
        {
            Task pending;
            lock (refreshSync) pending = refreshGeneration == epoch ? refreshFlight : null;
            if (pending != null && !pending.IsCompleted) await pending;
            cancellation.ThrowIfCancellationRequested();
            if (epoch != Store.Generation) throw new OperationCanceledException();
            if (Store.IsAuthenticated) await SendAtGenerationAsync(epoch, "POST", "/v1/auth/logout", null, null, cancellation);
        }
        protected void Check(ClientHttpResponse response)
        {
            if (response.Status >= 200 && response.Status < 300) return;
            AuthErrorDto error = null;
            try { error = Http.Read<AuthErrorDto>(response.Body); } catch (ArgumentException) { }
            throw new ClientServiceException(response.Status, error?.error ?? error?.code ?? "service_unavailable", response.RetryAfterSeconds);
        }
    }
}
