using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class ClientAuthSessionTests
    {
        private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1000);
        private static AuthenticatedUserSession Session(int accessSeconds = 900) => new AuthenticatedUserSession(new string('u', 43), "player", "Player",
            new string('a', 43), new string('r', 43), Now.AddSeconds(accessSeconds), Now.AddHours(1), Now.AddHours(8));
        private static AuthTokensDto Tokens() => new AuthTokensDto { accessToken = new string('b', 43), refreshToken = new string('s', 43), expiresInSeconds = 900,
            user = new AuthProfileDto { id = new string('u', 43), username = "player", displayName = "Player" } };
        private sealed class Http : IClientAuthHttp
        {
            public sealed class Request
            {
                public string Method, Path;
                public object Body;
                public IReadOnlyDictionary<string, string> Headers;
                public TaskCompletionSource<ClientHttpResponse> Result = new TaskCompletionSource<ClientHttpResponse>();
            }
            public readonly List<Request> Requests = new List<Request>();
            private readonly Dictionary<string, object> payloads = new Dictionary<string, object>();
            public Task<ClientHttpResponse> SendAsync(string method, string path, object body, IReadOnlyDictionary<string, string> headers, CancellationToken cancellation)
            {
                cancellation.ThrowIfCancellationRequested();
                var request = new Request { Method = method, Path = path, Body = body, Headers = headers };
                Requests.Add(request); return request.Result.Task;
            }
            public T Read<T>(string json) where T : class => payloads.TryGetValue(json ?? "", out var value) ? value as T : null;
            public void Reply(int request, int status, object payload = null, int retry = 0)
            {
                var key = "response-" + request; payloads[key] = payload;
                Requests[request].Result.SetResult(new ClientHttpResponse { Status = status, Body = key, RetryAfterSeconds = retry });
            }
            public async Task Wait(int count)
            { for (var i = 0; i < 1000 && Requests.Count < count; i++) await Task.Yield(); Assert.That(Requests.Count, Is.EqualTo(count)); }
        }
        [Test]
        public void Store_IsRamOnlyAndClearsTokenReferencesAndEpoch()
        {
            var store = new ClientAuthSessionStore(); var session = Session();
            Assert.That(store.IsAuthenticated, Is.False);
            Assert.That(store.Current, Is.Null);
            store.SetAuthenticatedSession(session); var epoch = store.Generation;
            Assert.That(store.IsAuthenticated, Is.True);
            Assert.That(store.NeedsProactiveRefresh(Now.AddSeconds(841), TimeSpan.FromSeconds(60)), Is.True);
            Assert.That(store.NeedsProactiveRefresh(Now.AddSeconds(839), TimeSpan.FromSeconds(60)), Is.False);
            store.Clear();
            Assert.That(store.Current, Is.Null); Assert.That(session.AccessToken, Is.Null); Assert.That(session.RefreshToken, Is.Null);
            Assert.That(!store.IsAuthenticated && store.Generation > epoch, Is.True);
            store.SetAuthenticatedSession(Session()); session = store.Current; store.Clear();
            Assert.That(session.AccessToken, Is.Null); Assert.That(store.IsAuthenticated, Is.False);
            store.SetAuthenticatedSession(Session()); var fresh = store.Current;
            Assert.That(store.CurrentAtGeneration(epoch), Is.Null);
            Assert.That(store.TryClear(epoch), Is.False); Assert.That(store.Current, Is.SameAs(fresh));
        }
        [TestCase(14, false)] [TestCase(15, true)] [TestCase(128, true)] [TestCase(129, false)]
        public void Passphrase_BoundsMatchBackendUnicodeScalarPolicy(int length, bool valid)
            => Assert.That(AuthInputValidator.Validate("player", "Player", new string('x', length), true) == "", Is.EqualTo(valid));
        [Test]
        public async Task Login_NonemptyShortPassword_ReachesServerAndKeepsGenericError()
        {
            var store = new ClientAuthSessionStore(); var http = new Http();
            var auth = new AuthSessionCoordinator(store, http, () => Now);
            Assert.That(AuthInputValidator.ValidateLogin("player", ""), Is.Not.Empty);
            var login = auth.LoginAsync("ab", "short");
            Assert.That(http.Requests[0].Path, Is.EqualTo("/v1/auth/login"));
            http.Reply(0, 401, new AuthErrorDto { error = "invalid_credentials" });
            try { await login; Assert.Fail(); } catch (ClientServiceException error) { Assert.That(error.Status, Is.EqualTo(401)); }
            Assert.That(store.IsAuthenticated, Is.False);
            Assert.That(((AuthCredentialsDto)http.Requests[0].Body).password, Is.Null);
        }
        [Test]
        public async Task FirstRunTutorial_UsesAccountStatusAcrossLoginRefreshAndSwitch()
        {
            var store = new ClientAuthSessionStore();
            var http = new Http();
            var auth = new AuthSessionCoordinator(store, http, () => Now);
            var login = auth.LoginAsync("player", "test passphrase");
            var payload = Tokens(); payload.tutorialStatus = "pending";
            http.Reply(0, 200, payload);
            var generation = await login;
            Assert.That(store.CurrentAtGeneration(generation).TutorialStatus, Is.EqualTo(FirstRunTutorialStatus.Pending));

            var save = auth.CompleteFirstRunTutorialAsync(generation);
            Assert.That(http.Requests[1].Method, Is.EqualTo("PUT"));
            Assert.That(http.Requests[1].Path, Is.EqualTo("/me/tutorial-completion"));
            Assert.That(http.Requests[1].Body, Is.Null);
            Assert.That(http.Requests[1].Headers["Authorization"], Is.EqualTo("Bearer " + new string('b', 43)));
            http.Reply(1, 503);
            try { await save; Assert.Fail("Write failure must remain retryable."); }
            catch (ClientServiceException error) { Assert.That(error.Status, Is.EqualTo(503)); }
            Assert.That(store.CurrentAtGeneration(generation).TutorialStatus, Is.EqualTo(FirstRunTutorialStatus.Pending));
            save = auth.CompleteFirstRunTutorialAsync(generation);
            var refresh = auth.RefreshAsync();
            http.Reply(2, 204);
            await save;
            Assert.That(store.CurrentAtGeneration(generation).TutorialStatus, Is.EqualTo(FirstRunTutorialStatus.Completed));

            payload = Tokens(); payload.tutorialStatus = "pending"; // Snapshot issued before the completion acknowledgment.
            http.Reply(3, 200, payload);
            await refresh;
            Assert.That(store.CurrentAtGeneration(generation).TutorialStatus, Is.EqualTo(FirstRunTutorialStatus.Completed));

            var stale = auth.LoginAsync("player", "test passphrase");
            var second = auth.LoginAsync("other", "another test passphrase");
            payload = Tokens();
            payload.user.id = new string('v', 43); payload.user.username = "other";
            http.Reply(5, 200, payload); // A directory without the extension supplies no status.
            Assert.That(store.CurrentAtGeneration(await second).TutorialStatus, Is.EqualTo(FirstRunTutorialStatus.Unknown));
            payload = Tokens(); payload.tutorialStatus = "pending";
            http.Reply(4, 200, payload);
            try { await stale; Assert.Fail("The earlier login must remain stale."); }
            catch (OperationCanceledException) { }
            try { await auth.CompleteFirstRunTutorialAsync(generation); Assert.Fail("The previous account may not complete Tutorial."); }
            catch (ClientServiceException error) { Assert.That(error.Status, Is.EqualTo(401)); }
            Assert.That(store.Current.Username, Is.EqualTo("other"));
            Assert.That(http.Requests.Count, Is.EqualTo(6));
        }

        [Test]
        public void InputValidation_RejectsInvalidNamesAndCountsEmojiAsOneCharacter()
        {
            Assert.That(AuthInputValidator.Validate("ab", "Player", new string('x', 15), true), Is.Not.Empty);
            Assert.That(AuthInputValidator.Validate("invalid-name", "Player", new string('x', 15), true), Is.Not.Empty);
            Assert.That(AuthInputValidator.Validate("player", "Bad\nName", new string('x', 15), true), Is.Not.Empty);
            Assert.That(AuthInputValidator.Validate("player", "x", new string('x', 15), true), Is.Not.Empty);
            Assert.That(AuthInputValidator.Validate("player", " Player ", new string('x', 13) + "\ud83d\ude00\ud83d\ude00", true), Is.Empty);
            Assert.That(AuthInputValidator.Validate("player", "Player", new string('x', 14) + "\ud800", true), Is.Not.Empty);
        }
        [Test]
        public async Task Refresh_IsSingleFlightAndRotatesProofOnlyOnce()
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session());
            var http = new Http(); var auth = new AuthSessionCoordinator(store, http, () => Now);
            var first = auth.RefreshAsync(); var second = auth.RefreshAsync();
            Assert.That(first, Is.SameAs(second)); Assert.That(http.Requests.Count, Is.EqualTo(1));
            Assert.That(http.Requests[0].Path, Is.EqualTo("/v1/auth/refresh"));
            Assert.That(((AuthRefreshDto)http.Requests[0].Body).refreshToken, Is.EqualTo(new string('r', 43)));
            http.Reply(0, 200, Tokens()); await Task.WhenAll(first, second);
            Assert.That(store.Current.RefreshToken, Is.EqualTo(new string('s', 43)));
            Assert.That(((AuthRefreshDto)http.Requests[0].Body).refreshToken, Is.Null);
        }
        [Test]
        public async Task Refresh401_ClearsSessionAndNeverReusesConsumedProof()
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session());
            var http = new Http(); var auth = new AuthSessionCoordinator(store, http, () => Now);
            var refresh = auth.RefreshAsync(); http.Reply(0, 401, new AuthErrorDto { error = "invalid_credentials" });
            try { await refresh; Assert.Fail("Refresh must reject."); } catch (ClientServiceException error) { Assert.That(error.Status, Is.EqualTo(401)); }
            Assert.That(store.Current, Is.Null); Assert.That(http.Requests.Count, Is.EqualTo(1));
        }
        [Test]
        public async Task Allocation401_RetriesOnceWithSameIdempotencyKeyAndNewBearer()
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session());
            var http = new Http(); var auth = new AuthSessionCoordinator(store, http, () => Now); var rooms = new AuthenticatedRoomRequests(auth, http);
            var allocation = rooms.AllocateRoomAsync();
            var key = http.Requests[0].Headers["Idempotency-Key"];
            Assert.That(http.Requests[0].Headers["Authorization"], Is.EqualTo("Bearer " + new string('a', 43)));
            Assert.That(http.Requests[0].Headers["Cache-Control"], Is.EqualTo("no-store"));
            http.Reply(0, 401, new AuthErrorDto { code = "unauthorized" }); await http.Wait(2);
            http.Reply(1, 200, Tokens()); await http.Wait(3);
            Assert.That(http.Requests[2].Headers["Idempotency-Key"], Is.EqualTo(key));
            Assert.That(http.Requests[2].Headers["Authorization"], Is.EqualTo("Bearer " + new string('b', 43)));
            http.Reply(2, 503, new AuthErrorDto { code = "no_available_rooms" });
            try { await allocation; Assert.Fail(); } catch (ClientServiceException error) { Assert.That(error.Code, Is.EqualTo("no_available_rooms")); }
            Assert.That(http.Requests.Count, Is.EqualTo(3));
        }
        [Test]
        public async Task JoinTicket_UsesAuthenticatedRoomEndpointAndCarriesGeneration()
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session()); var http = new Http();
            var rooms = new AuthenticatedRoomRequests(new AuthSessionCoordinator(store, http, () => Now), http);
            var id = Guid.NewGuid().ToString("N"); var task = rooms.RequestJoinTicketAsync(id);
            Assert.That(http.Requests[0].Path, Is.EqualTo("/v1/rooms/" + id + "/tickets"));
            Assert.That(http.Requests[0].Method, Is.EqualTo("POST"));
            Assert.That(((DirectoryProtocolRequest)http.Requests[0].Body).protocolVersion, Is.EqualTo(5));
            var dto = new DirectoryTicketDto { ticket = new string('t', 43), allocationGeneration = 7, expiresInSeconds = 30,
                room = new DirectoryRoomDto { roomId = id, roomCode = "ABC234", host = "127.0.0.1", port = 7778, maxPlayers = 4, protocolVersion = 5 } };
            http.Reply(0, 201, dto); var room = await task;
            Assert.That(room.admissionTicket, Is.EqualTo(new string('t', 43))); Assert.That(room.allocationGeneration, Is.EqualTo(7));
            Assert.That(dto.ticket, Is.Null); room.admissionTicket = null;
        }
        [Test]
        public async Task PrivateAllocation_RequiresExplicitVisibilityConfirmationAndClearsRejectedCredentials()
        {
            foreach (var visibility in new[] { null, "public", "private" })
            {
                var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session()); var http = new Http();
                var rooms = new AuthenticatedRoomRequests(new AuthSessionCoordinator(store, http, () => Now), http);
                var task = rooms.AllocateRoomAsync("Friends", false);
                Assert.That(((DirectoryAllocateRequest)http.Requests[0].Body).visibility, Is.EqualTo("private"));
                var dto = new DirectoryRoomDto { roomId = Guid.NewGuid().ToString("N"), roomCode = "ABC234", host = "127.0.0.1",
                    port = 7777, maxPlayers = 4, protocolVersion = 5, expiresInSeconds = 30, allocationGeneration = 1,
                    admissionTicket = new string('t', 43), ownerKey = new string('o', 43), visibility = visibility };
                http.Reply(0, 200, dto);
                if (visibility == "private") Assert.That(await task, Is.SameAs(dto));
                else
                {
                    try { await task; Assert.Fail("An older Public-only response must not satisfy a Private request."); }
                    catch (ClientServiceException error) { Assert.That(error.Code, Is.EqualTo("invalid_room_response")); }
                    Assert.That(dto.ownerKey, Is.Null); Assert.That(dto.admissionTicket, Is.Null);
                }
            }
        }
        [Test]
        public async Task PrivateJoinTicket_SendsNormalizedRoomCodeWithAuthenticatedRequest()
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session()); var http = new Http();
            var rooms = new AuthenticatedRoomRequests(new AuthSessionCoordinator(store, http, () => Now), http);
            var id = Guid.NewGuid().ToString("N"); var task = rooms.RequestJoinTicketAsync(id, " abc234 ");
            Assert.That(((DirectoryTicketRequest)http.Requests[0].Body).roomCode, Is.EqualTo("ABC234"));
            Assert.That(http.Requests[0].Headers["Authorization"], Is.EqualTo("Bearer " + new string('a', 43)));
            http.Reply(0, 403, new AuthErrorDto { code = "room_code_required" });
            try { await task; Assert.Fail(); } catch (ClientServiceException error) { Assert.That(error.Status, Is.EqualTo(403)); }
            try { await rooms.RequestJoinTicketAsync(id, "000000"); Assert.Fail(); } catch (ArgumentException) { }
            Assert.That(http.Requests.Count, Is.EqualTo(1));
        }
        [Test]
        public void RoomNameValidation_CountsPrintableUnicodeScalarsRatherThanBytesOrUtf16Units()
        {
            var vietnamese = new string('\u1ec7', 32); var emoji = string.Concat(System.Linq.Enumerable.Repeat("\ud83d\ude00", 32));
            Assert.That(AuthInputValidator.ValidateRoomName(vietnamese), Is.Empty);
            Assert.That(AuthInputValidator.ValidateRoomName(emoji), Is.Empty);
            Assert.That(new RoomListingInfo("ABC234", vietnamese, "Host", 1).RoomName, Is.EqualTo(vietnamese));
            Assert.That(new RoomListingInfo("ABC234", emoji, "Host", 1).RoomName, Is.EqualTo(emoji));
            foreach (var invalid in new[] { "", " ", vietnamese + "x", emoji + "x", "bad\nname", "bad\tname", "bad\u2028name", "\ud800" })
                Assert.That(AuthInputValidator.ValidateRoomName(invalid), Is.Not.Empty, "Reject invalid scalar count/control text.");
        }
        [Test]
        public async Task GuestCannotAllocate_AndCancelledAccountCannotAcceptLateLogin()
        {
            var store = new ClientAuthSessionStore(); var http = new Http(); var auth = new AuthSessionCoordinator(store, http, () => Now);
            try { await new AuthenticatedRoomRequests(auth, http).AllocateRoomAsync(); Assert.Fail(); } catch (ClientServiceException error) { Assert.That(error.Status, Is.EqualTo(401)); }
            Assert.That(http.Requests, Is.Empty);
            var login = auth.LoginAsync("player", new string('x', 15)); store.Clear(); http.Reply(0, 200, Tokens());
            try { await login; Assert.Fail(); } catch (OperationCanceledException) { }
            Assert.That(!store.IsAuthenticated, Is.True);
            Assert.That(((AuthCredentialsDto)http.Requests[0].Body).password, Is.Null);
        }
        [Test]
        public async Task ProactiveRefreshPrecedesMe_AndLogoutClearsTokens()
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session(45)); var http = new Http();
            var auth = new AuthSessionCoordinator(store, http, () => Now); var me = auth.GetMeAsync();
            Assert.That(http.Requests[0].Path, Is.EqualTo("/v1/auth/refresh"));
            http.Reply(0, 200, Tokens()); await http.Wait(2); http.Reply(1, 200, Tokens().user); await me;
            var session = store.Current; var logout = auth.LogoutAsync();
            Assert.That(http.Requests[2].Path, Is.EqualTo("/v1/auth/logout")); http.Reply(2, 204); await logout;
            Assert.That(store.IsAuthenticated, Is.False); Assert.That(session.AccessToken, Is.Null);
        }
        [Test]
        public async Task Register429_PreservesRetryAfterAndClearsPasswordReference()
        {
            var http = new Http(); var auth = new AuthSessionCoordinator(new ClientAuthSessionStore(), http, () => Now);
            var register = auth.RegisterAsync("player", "Player", new string('x', 15)); http.Reply(0, 429, new AuthErrorDto { error = "rate_limited" }, 37);
            try { await register; Assert.Fail(); } catch (ClientServiceException error) { Assert.That(error.RetryAfterSeconds, Is.EqualTo(37)); }
            Assert.That(((AuthRegistrationDto)http.Requests[0].Body).password, Is.Null);
        }
        [TestCase(900, false)] [TestCase(45, false)] [TestCase(900, true)]
        public async Task Logout_RevokesWithCurrentProof_AndSharesInflightRefresh(int accessSeconds, bool alreadyRefreshing)
        {
            var store = new ClientAuthSessionStore(); var original = Session(accessSeconds); store.SetAuthenticatedSession(original);
            var http = new Http(); var auth = new AuthSessionCoordinator(store, http, () => Now);
            var refresh = alreadyRefreshing ? auth.RefreshAsync() : null;
            var logout = auth.LogoutAsync(); Assert.That(auth.LogoutAsync(), Is.SameAs(logout));
            Assert.That(auth.IsEndingSession, Is.True); Assert.That(store.IsAuthenticated, Is.True);
            var index = 0;
            if (accessSeconds < 60 || alreadyRefreshing)
            {
                Assert.That(http.Requests[0].Path, Is.EqualTo("/v1/auth/refresh"));
                http.Reply(0, 200, Tokens()); if (refresh != null) await refresh;
                await http.Wait(2); index = 1;
            }
            Assert.That(http.Requests[index].Path, Is.EqualTo("/v1/auth/logout"));
            Assert.That(http.Requests[index].Headers["Authorization"], Is.EqualTo("Bearer " + new string(index == 0 ? 'a' : 'b', 43)));
            http.Reply(index, 204); await logout;
            Assert.That(store.Current, Is.Null); Assert.That(original.AccessToken, Is.Null);
            Assert.That(auth.IsEndingSession, Is.False);
        }
        [TestCase(false)] [TestCase(true)]
        public async Task Logout_BackendFailureAlwaysClearsLocalSecrets(bool transportFailure)
        {
            var store = new ClientAuthSessionStore(); var original = Session(); store.SetAuthenticatedSession(original);
            var http = new Http(); var auth = new AuthSessionCoordinator(store, http, () => Now);
            var logout = auth.LogoutAsync();
            if (transportFailure) http.Requests[0].Result.SetException(new System.Net.Http.HttpRequestException());
            else http.Reply(0, 503);
            try { await logout; Assert.Fail(); } catch (Exception e) when (e is ClientServiceException || e is System.Net.Http.HttpRequestException) { }
            Assert.That(store.Current, Is.Null); Assert.That(original.RefreshToken, Is.Null); Assert.That(auth.IsEndingSession, Is.False);
        }
        [Test]
        public async Task Logout_TimeoutClearsStore_EvenWhenSharedRefreshNeverCompletes()
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session(45));
            var http = new Http(); var auth = new AuthSessionCoordinator(store, http, () => Now);
            var logout = auth.LogoutAsync();
            try { await logout; Assert.Fail(); } catch (OperationCanceledException) { }
            Assert.That(store.Current, Is.Null); Assert.That(auth.IsEndingSession, Is.False);
            store.SetAuthenticatedSession(Session()); var fresh = store.Current;
            http.Reply(0, 200, Tokens()); await Task.Yield();
            Assert.That(store.Current, Is.SameAs(fresh)); Assert.That(http.Requests.Count, Is.EqualTo(1));
        }
        [TestCase(false)] [TestCase(true)]
        public async Task Logout_LateCompletionCannotClearNewLogin(bool pendingRefresh)
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session(pendingRefresh ? 45 : 900));
            var http = new Http(); var auth = new AuthSessionCoordinator(store, http, () => Now); var logout = auth.LogoutAsync();
            var login = auth.LoginAsync("player", "short"); http.Reply(1, 200, Tokens()); await login;
            var fresh = store.Current; var epoch = store.Generation;
            http.Reply(0, pendingRefresh ? 200 : 204, pendingRefresh ? Tokens() : null);
            try { await logout; } catch (OperationCanceledException) { }
            Assert.That(store.Current, Is.SameAs(fresh)); Assert.That(store.Generation, Is.EqualTo(epoch));
            Assert.That(fresh.AccessToken, Is.Not.Null); Assert.That(http.Requests.Count, Is.EqualTo(2));
        }
        [TestCase("", "", false, false)] [TestCase("ab", "x", false, true)]
        [TestCase("ab", "x", true, false)] [TestCase("bad!", "a long test password", true, false)]
        [TestCase("player", "a long test password", true, true)]
        public void FormValidation_ModePolicyMatchesReadinessAndFieldErrors(string username, string password, bool register, bool ready)
        {
            var result = AuthInputValidator.ValidateForm(username, password, register);
            Assert.That(result.IsValid, Is.EqualTo(ready));
            Assert.That(result.IsValid, Is.EqualTo(result.UsernameError == "" && result.PasswordError == ""));
            Assert.That(result.IsValid, Is.EqualTo((register ? AuthInputValidator.Validate(username, "Player", password, true) : AuthInputValidator.ValidateLogin(username, password)) == ""));
        }
        [Test]
        public async Task CancelledRoomRequest_DoesNotCancelSharedRotatingRefresh()
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session(45)); var http = new Http();
            var auth = new AuthSessionCoordinator(store, http, () => Now);
            using (var cancellation = new CancellationTokenSource())
            {
                var request = auth.GetMeAsync(cancellation.Token); cancellation.Cancel();
                Assert.That(http.Requests[0].Result.Task.IsCompleted, Is.False);
                http.Reply(0, 200, Tokens());
                try { await request; Assert.Fail(); } catch (OperationCanceledException) { }
                Assert.That(store.IsAuthenticated, Is.True); Assert.That(http.Requests.Count, Is.EqualTo(1));
                Assert.That(store.Current.RefreshToken, Is.EqualTo(new string('s', 43)));
            }
        }
        [Test]
        public async Task RegisterWithoutDisplayName_OnlyNeedsUsernameAndPassword()
        {
            var http = new Http(); var auth = new AuthSessionCoordinator(new ClientAuthSessionStore(), http, () => Now);
            var register = auth.RegisterAsync("player", new string('x', 15));
            var body = (AuthRegistrationDto)http.Requests[0].Body;
            Assert.That(body.displayName, Is.Null); http.Reply(0, 201, Tokens().user); await register;
            Assert.That(body.password, Is.Null);
        }
        [TestCase(1, false)] [TestCase(2, true)] [TestCase(24, true)] [TestCase(25, false)]
        public void DisplayNameValidation_UsesSameProfileAndAdmissionLimit(int length, bool valid)
        {
            var name = new string('n', length);
            Assert.That(AuthInputValidator.ValidateDisplayName(name) == "", Is.EqualTo(valid));
            Assert.That(AuthInputValidator.IsValidProfile(new string('u',43), "player", name), Is.EqualTo(valid));
            if (valid) Assert.DoesNotThrow(() => new VerifiedPlayerIdentity(new string('u',43), "player", name, new string('s',43)));
            Assert.That(AuthInputValidator.ValidateDisplayName("bad\nname"), Is.Not.Empty);
        }
        [Test]
        public async Task ProfileUpdate_RefreshesBearerAndKeepsTokenExpiryAndSessionGeneration()
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session(45)); var epoch = store.Generation;
            var http = new Http(); var auth = new AuthSessionCoordinator(store, http, () => Now);
            var update = auth.UpdateDisplayNameAsync(" New Name ");
            Assert.That(http.Requests[0].Path, Is.EqualTo("/v1/auth/refresh")); http.Reply(0, 200, Tokens()); await http.Wait(2);
            Assert.That(http.Requests[1].Method, Is.EqualTo("PATCH")); Assert.That(http.Requests[1].Path, Is.EqualTo("/v1/auth/display-name"));
            Assert.That(http.Requests[1].Headers["Authorization"], Is.EqualTo("Bearer " + new string('b',43)));
            Assert.That(((DisplayNameRequest)http.Requests[1].Body).displayName, Is.EqualTo("New Name"));
            http.Reply(1, 200, new DisplayNameResponse { userId = new string('u',43), username = "player", displayName = "New Name" }); await update;
            Assert.That(store.Current.DisplayName, Is.EqualTo("New Name")); Assert.That(store.Generation, Is.EqualTo(epoch));
            Assert.That(store.Current.RefreshToken, Is.EqualTo(new string('s',43))); Assert.That(store.Current.AccessExpiresAtUtc, Is.EqualTo(Now.AddMinutes(15)));
        }
        [Test]
        public async Task ProfileUpdate401_RetriesOnceWithRotatedProof()
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session());
            var http = new Http(); var auth = new AuthSessionCoordinator(store, http, () => Now);
            var update = auth.UpdateDisplayNameAsync("New Name"); http.Reply(0, 401); await http.Wait(2);
            Assert.That(http.Requests[1].Path, Is.EqualTo("/v1/auth/refresh")); http.Reply(1, 200, Tokens()); await http.Wait(3);
            Assert.That(http.Requests[2].Headers["Authorization"], Is.EqualTo("Bearer " + new string('b',43)));
            http.Reply(2, 200, new DisplayNameResponse { userId = new string('u',43), username = "player", displayName = "New Name" }); await update;
            Assert.That(http.Requests.Count, Is.EqualTo(3)); Assert.That(store.Current.DisplayName, Is.EqualTo("New Name"));
        }
        [TestCase(false)] [TestCase(true)]
        public async Task ProfileUpdate_LateResponseCannotChangeLogoutOrNewLogin(bool relogin)
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session());
            var http = new Http(); var auth = new AuthSessionCoordinator(store, http, () => Now);
            var update = auth.UpdateDisplayNameAsync("Old Name"); store.Clear();
            if (relogin) store.SetAuthenticatedSession(Session());
            http.Reply(0, 200, new DisplayNameResponse { userId = new string('u',43), username = "player", displayName = "Old Name" });
            try { await update; Assert.Fail(); } catch (OperationCanceledException) { }
            Assert.That(store.Current?.DisplayName, Is.EqualTo(relogin ? "Player" : null));
        }
        [Test]
        public async Task ProfileUpdate_DuringRefreshIsNotRevertedByOlderProfileSnapshot()
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session());
            var http = new Http(); var auth = new AuthSessionCoordinator(store, http, () => Now);
            var refresh = auth.RefreshAsync(); var update = auth.UpdateDisplayNameAsync("New Name");
            http.Reply(1, 200, new DisplayNameResponse { userId = new string('u',43), username = "player", displayName = "New Name" }); await update;
            http.Reply(0, 200, Tokens()); await refresh;
            Assert.That(store.Current.DisplayName, Is.EqualTo("New Name")); Assert.That(store.Current.RefreshToken, Is.EqualTo(new string('s',43)));
        }
        [Test]
        public async Task RefreshFromPreviousLogin_CannotOverwriteNewSessionOrBlockItsRefresh()
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session()); var http = new Http();
            var auth = new AuthSessionCoordinator(store, http, () => Now); var old = auth.RefreshAsync();
            store.SetAuthenticatedSession(new AuthenticatedUserSession(new string('u', 43), "player", "Player", new string('c', 43),
                new string('d', 43), Now.AddMinutes(15), Now.AddHours(1), Now.AddHours(8)));
            var fresh = auth.RefreshAsync(); Assert.That(fresh, Is.Not.SameAs(old));
            Assert.That(((AuthRefreshDto)http.Requests[1].Body).refreshToken, Is.EqualTo(new string('d', 43)));
            http.Reply(0, 200, Tokens());
            try { await old; Assert.Fail(); } catch (OperationCanceledException) { }
            Assert.That(store.Current.AccessToken, Is.EqualTo(new string('c', 43)));
            http.Reply(1, 200, Tokens()); await fresh;
            Assert.That(store.Current.AccessToken, Is.EqualTo(new string('b', 43)));
        }
        [Test]
        public async Task AmbiguousRefreshTimeout_ClearsSessionInsteadOfReusingOldProof()
        {
            var store = new ClientAuthSessionStore(); store.SetAuthenticatedSession(Session()); var http = new Http();
            var auth = new AuthSessionCoordinator(store, http, () => Now); var refresh = auth.RefreshAsync();
            http.Requests[0].Result.SetException(new OperationCanceledException());
            try { await refresh; Assert.Fail(); } catch (OperationCanceledException) { }
            Assert.That(store.Current, Is.Null); Assert.That(http.Requests.Count, Is.EqualTo(1));
        }

        [Test]
        public async Task GuestSession_IsSeparateFromAuth_HoldsNoTokens_AndClearsCleanly()
        {
            var store = new ClientAuthSessionStore();
            var http = new Http();
            var auth = new AuthSessionCoordinator(store, http, () => Now);

            Assert.That(store.IsGuest, Is.False);
            Assert.That(store.HasLocalOrLanSession, Is.False);

            var guest = store.EnterGuestMode();
            var epoch = store.Generation;
            Assert.That(store.IsGuest, Is.True);
            Assert.That(store.IsAuthenticated, Is.False);
            Assert.That(store.Current, Is.Null);
            Assert.That(store.HasLocalOrLanSession, Is.True);
            Assert.That(store.ActiveDisplayName, Is.EqualTo(guest.DisplayName));
            Assert.That(guest.DisplayName, Does.Match("^Guest-[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}$"));
            Assert.That(guest.GuestId, Has.Length.EqualTo(43));

            // Guest must never be able to allocate an Online room or emit HTTP auth traffic.
            try { await new AuthenticatedRoomRequests(auth, http).AllocateRoomAsync(); Assert.Fail("Guest must not allocate Online rooms."); }
            catch (ClientServiceException error) { Assert.That(error.Status, Is.EqualTo(401)); }
            Assert.That(http.Requests, Is.Empty);

            // ExitGuestMode clears RAM state cleanly without touching auth endpoints.
            store.ExitGuestMode();
            Assert.That(store.IsGuest, Is.False);
            Assert.That(store.Guest, Is.Null);
            Assert.That(store.HasLocalOrLanSession, Is.False);
            Assert.That(store.Generation, Is.GreaterThan(epoch));

            // Entering Guest clears any prior authenticated session secrets; signing in clears Guest.
            var authenticated = Session();
            store.SetAuthenticatedSession(authenticated);
            Assert.That(store.IsGuest, Is.False);
            store.EnterGuestMode();
            Assert.That(store.IsGuest, Is.True);
            Assert.That(store.Current, Is.Null);
            Assert.That(authenticated.AccessToken, Is.Null);
            Assert.That(authenticated.RefreshToken, Is.Null);

            store.SetAuthenticatedSession(Session());
            Assert.That(store.IsAuthenticated, Is.True);
            Assert.That(store.IsGuest, Is.False);
            Assert.That(store.Guest, Is.Null);
        }

        [Test]
        public void GuestSession_EphemeralLanIdentity_AvoidsDisplayNameAndUserIdCollisions()
        {
            var host = GuestSession.Create();
            var hostIdentity = GuestSession.CreateEphemeralLanIdentity(preferred: host);
            Assert.That(hostIdentity.DisplayName, Is.EqualTo(host.DisplayName));
            Assert.That(hostIdentity.UserId, Is.EqualTo(host.GuestId));
            Assert.That(hostIdentity.AuthSessionId, Has.Length.EqualTo(43));

            // Passing the already-admitted host as preferred must still produce a unique remote peer identity.
            var peerIdentity = GuestSession.CreateEphemeralLanIdentity(
                new[] { hostIdentity.DisplayName },
                new[] { hostIdentity.UserId },
                preferred: host);
            Assert.That(peerIdentity.DisplayName, Is.Not.EqualTo(hostIdentity.DisplayName));
            Assert.That(peerIdentity.UserId, Is.Not.EqualTo(hostIdentity.UserId));
            Assert.That(peerIdentity.DisplayName, Does.Match("^Guest-[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}$"));
        }
    }
}
