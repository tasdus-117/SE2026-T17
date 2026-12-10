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
            if (code == "no_available_rooms") return "No rooms available. Try Create Room again later.";
            if (code == "active_room_quota") return "A room or reservation is already active. Leave the room or wait up to 30s before retrying.";
            if (code == "username_unavailable") return "Username is already in use.";
            if (status == 429) return "Too many attempts. Please wait before retrying.";
            if (status == 400 || status == 422) return "Check the fields and use an uncommon 15-128 character passphrase.";
            if (status == 409) return "Room or account state changed. Refresh and try again.";
            if (status == 404) return "Room not found. Check the room code.";
            return "Service unavailable. Check your connection and try again.";
        }
    }
    [Serializable] public sealed class AuthProfileDto { public string id, username, displayName; }
    [Serializable] public sealed class AuthTokensDto { public string accessToken, refreshToken; public int expiresInSeconds; public AuthProfileDto user; }
    [Serializable] public sealed class AuthCredentialsDto { public string username, password, clientFingerprint; }
    [Serializable] public sealed class AuthRegistrationDto { public string username, displayName, password; }
    [Serializable] public sealed class AuthRefreshDto { public string refreshToken; }
    [Serializable] public sealed class AuthErrorDto { public string error, code; }
    [Serializable] public sealed class DirectoryProtocolRequest { public int protocolVersion = 5; }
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
            var body = new AuthRegistrationDto { username = username, displayName = displayName.Trim(), password = password };
            try { Check(await Http.SendAsync("POST", "/v1/auth/register", body, Headers(), cancellation)); }
            finally { body.password = null; }
        }
        public async Task LoginAsync(string username, string password, CancellationToken cancellation = default)
        {
            // Registration policy must not prevent submitting existing credentials to the server.
            var error = AuthInputValidator.ValidateLogin(username, password);
            if (error != "") throw new ArgumentException(error);
            Store.Clear(); var epoch = Store.Generation; var started = now();
            var body = new AuthCredentialsDto { username = username, password = password, clientFingerprint = fingerprint };
            try
            {
                var response = await Http.SendAsync("POST", "/v1/auth/login", body, Headers(), cancellation);
                Check(response); cancellation.ThrowIfCancellationRequested();
                if (epoch != Store.Generation) throw new OperationCanceledException();
                Store.SetAuthenticatedSession(Session(response.Body, started, started.AddHours(8)));
            }
            finally { body.password = null; }
        }
        private AuthenticatedUserSession Session(string json, DateTimeOffset started, DateTimeOffset absolute)
        {
            var dto = Http.Read<AuthTokensDto>(json);
            try
            {
                if (dto?.user == null || dto.expiresInSeconds <= 0 || dto.expiresInSeconds > 900) throw new ArgumentException();
                return new AuthenticatedUserSession(dto.user.id, dto.user.username, dto.user.displayName, dto.accessToken, dto.refreshToken,
                    Min(started.AddSeconds(dto.expiresInSeconds), absolute), Min(started.AddMinutes(60), absolute), absolute);
            }
            catch (ArgumentException) { throw new ClientServiceException(503, "invalid_auth_response"); }
            finally { if (dto != null) dto.accessToken = dto.refreshToken = null; }
        }
        private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
        public Task RefreshAsync()
        {
            lock (refreshSync)
            {
                if (refreshFlight == null || refreshFlight.IsCompleted || refreshGeneration != Store.Generation)
                { refreshGeneration = Store.Generation; refreshFlight = RefreshCoreAsync(); }
                return refreshFlight;
            }
        }
        private async Task RefreshCoreAsync()
        {
            var session = Store.Current; var epoch = Store.Generation; var started = now();
            if (session == null || started >= session.RefreshExpiresAtUtc) { Store.Clear(); throw new ClientServiceException(401, "session_expired"); }
            var body = new AuthRefreshDto { refreshToken = session.RefreshToken };
            try
            {
                // A caller cancelling a room request must not cancel a rotating refresh shared by other requests.
                var response = await Http.SendAsync("POST", "/v1/auth/refresh", body, Headers(), CancellationToken.None);
                Check(response);
                if (epoch != Store.Generation) throw new OperationCanceledException();
                var replacement = Session(response.Body, started, session.AbsoluteExpiresAtUtc);
                if (replacement.UserId != session.UserId || !Store.TryReplace(epoch, replacement)) throw new OperationCanceledException();
            }
            catch
            {
                // An ambiguous transport failure may have rotated the proof. Never retry that old refresh token.
                if (epoch == Store.Generation) Store.Clear();
                throw;
            }
            finally { body.refreshToken = null; }
        }
        public async Task<ClientHttpResponse> SendAuthenticatedAsync(string method, string path, object body,
            string idempotencyKey = null, CancellationToken cancellation = default)
        {
            var epoch = Store.Generation;
            if (!Store.IsAuthenticated || IsEndingSession && path != "/v1/auth/logout") throw new ClientServiceException(401, "sign_in_required");
            if (Store.NeedsProactiveRefresh(now(), TimeSpan.FromSeconds(60))) await RefreshAsync();
            cancellation.ThrowIfCancellationRequested();
            if (epoch != Store.Generation || Store.Current == null) throw new OperationCanceledException();
            var usedToken = Store.Current.AccessToken;
            var response = await Http.SendAsync(method, path, body, Headers(usedToken, idempotencyKey), cancellation);
            if (epoch != Store.Generation) throw new OperationCanceledException();
            if (response.Status == 401)
            {
                if (Store.Current?.AccessToken == usedToken) await RefreshAsync();
                cancellation.ThrowIfCancellationRequested();
                if (epoch != Store.Generation || Store.Current == null) throw new OperationCanceledException();
                response = await Http.SendAsync(method, path, body, Headers(Store.Current.AccessToken, idempotencyKey), cancellation);
                if (epoch != Store.Generation) throw new OperationCanceledException();
                if (response.Status == 401) Store.Clear();
            }
            Check(response); return response;
        }
        public async Task<AuthProfileDto> GetMeAsync(CancellationToken cancellation = default)
        {
            var response = await SendAuthenticatedAsync("GET", "/v1/auth/me", null, cancellation: cancellation);
            return Http.Read<AuthProfileDto>(response.Body);
        }
        public async Task LogoutAsync(CancellationToken cancellation = default)
        {
            var epoch = Store.Generation; IsEndingSession = true;
            try { if (Store.IsAuthenticated) await SendAuthenticatedAsync("POST", "/v1/auth/logout", null, cancellation: cancellation); }
            finally { if (epoch == Store.Generation) Store.Clear(); IsEndingSession = false; }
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
