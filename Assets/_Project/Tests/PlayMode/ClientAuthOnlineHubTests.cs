#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using UnityEngine.TextCore.Text;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class ClientAuthOnlineHubTests : LobbyTestFixture
    {
        [UnityTearDown]
        public IEnumerator ClearAccountFixture()
        {
            if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            yield return null;
        }
        [UnityTest]
        public IEnumerator GuestOnlineGate_MasksPasswordAndNeverAllocates_WhileLanRemainsAvailable()
        {
            var paths = new List<string>();
            manager.ConfigureOnlineDirectory("http://127.0.0.1:8080", (method, path, body, reply) =>
            { paths.Add(path); reply(200, "{\"rooms\":[]}"); return () => { }; });
            yield return null;
            OpenPanel(); var hub = Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
            var screen = hub.GetComponent<MultiplayerHubView>();
            Assert.That(screen.HostButton.interactable || screen.JoinCodeButton.interactable, Is.False);
            Assert.That(screen.StatusText, Does.Contain("Sign in"));
            if (ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(ClientAccountRuntime.Instance.GateVisible, Is.True);
                var doc = manager.GetComponent<UIDocument>();
                Assert.That(doc.panelSettings.themeStyleSheet, Is.Not.Null);
                Assert.That(doc.rootVisualElement.Query<TextField>().ToList().Exists(field => field.isPasswordField), Is.True);
            }
            else AssertNoAccountVisuals();
            screen.HostButton.onClick.Invoke(); screen.JoinCodeButton.onClick.Invoke();
            Assert.That(paths.Contains("/v1/rooms/allocate"), Is.False);
            manager.GetComponent<ClientAccountView>()?.Close(); hub.SelectLan();
            Assert.That(screen.HostButton.interactable && screen.JoinCodeButton.interactable, Is.True);
            Assert.That(screen.DirectConnect, Is.Not.Null);
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
        }
        [UnityTest]
        public IEnumerator GuestCannotBypassHubGateByCallingManagerOnlineCreateDirectly()
        {
            var posts = 0;
            manager.ConfigureOnlineDirectory("http://127.0.0.1:8080", (method, path, body, reply) =>
            { if (method == "POST") posts++; reply(200, "{\"rooms\":[]}"); return () => { }; });
            yield return null;
            Assert.That(manager.SelectDirectoryMode(RoomSessionMode.Online), Is.True);
            manager.StartHostedRoom();
            Assert.That(posts, Is.Zero); Assert.That(manager.DirectoryBusy, Is.False);
            Assert.That(manager.ConnectionStatus, Does.Contain("Sign in"));
            Assert.That(NetworkServer.active || NetworkClient.active, Is.False);
        }
        [UnityTest]
        public IEnumerator HttpSessionExpiry_DoesNotReopenHiddenHubOverLobbyOrGameplay()
        {
            manager.ConfigureOnlineDirectory("http://127.0.0.1:8080", (method, path, body, reply) =>
            { reply(200, "{\"rooms\":[]}"); return () => { }; });
            yield return null;
            var store = ClientAccountRuntime.Instance.Store; var now = System.DateTimeOffset.UtcNow;
            store.SetAuthenticatedSession(new AuthenticatedUserSession(new string('u', 43), "player", "Player", new string('a', 43),
                new string('r', 43), now.AddMinutes(15), now.AddHours(1), now.AddHours(8)));
            OpenPanel(); var hub = Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
            hub.Hide(); store.Clear();
            Assert.That(hub.GetComponent<MultiplayerHubView>().Visible, Is.False);
        }
        private void AssertNoAccountVisuals()
        {
            Assert.That(manager.GetComponent<ClientAccountView>(), Is.Null);
            Assert.That(manager.GetComponent<UIDocument>(), Is.Null);
            Assert.That(ClientAccountRuntime.Instance.GateVisible, Is.False);
        }
        [Serializable] private sealed class FontBinding { public FontAsset m_DefaultFontAsset = null; }
        [Test]
        public void TextSettings_BindSerializedDefaultBeforeAnyTextJob_WithoutDocument()
        {
            var font = ScriptableObject.CreateInstance<FontAsset>();
            PanelTextSettings settings = null;
            try
            {
                var create = typeof(ClientAccountView).GetMethod("CreateTextSettings", BindingFlags.Static | BindingFlags.NonPublic);
                settings = (PanelTextSettings)create.Invoke(null, new object[] { font });
                Assert.That(JsonUtility.FromJson<FontBinding>(JsonUtility.ToJson(settings)).m_DefaultFontAsset, Is.SameAs(font));
                Assert.That(manager.GetComponent<UIDocument>() == null || ClientAccountRuntime.CanCreateAccountView, Is.True);
            }
            finally { if (settings != null) Object.DestroyImmediate(settings); Object.DestroyImmediate(font); }
        }
        [UnityTest]
        public IEnumerator AccountViewLifecycle_QueuesBackgroundEvents_AndReleasesOwnedVisuals()
        {
            var runtime = ClientAccountRuntime.Ensure(manager);
            Assert.That(ClientAccountRuntime.Ensure(manager), Is.SameAs(runtime));
            Assert.That(Object.FindObjectsByType<ClientAccountRuntime>().Length, Is.EqualTo(1));
            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                AssertNoAccountVisuals();
                var isolated = manager.gameObject.AddComponent<ClientAccountView>(); isolated.Bind(runtime);
                Assert.That(manager.GetComponent<UIDocument>(), Is.Null, "Even explicit Bind must not build visuals without graphics capability.");
                Object.Destroy(isolated); yield return null;
                AssertNoAccountVisuals();
            }
            else
            {
                var first = manager.GetComponent<ClientAccountView>(); var settings = manager.GetComponent<UIDocument>().panelSettings;
                first.enabled = false; yield return null; first.enabled = true; yield return null;
                Assert.That(manager.GetComponent<UIDocument>().rootVisualElement.Query<VisualElement>("AccountStatusBar").ToList().Count, Is.EqualTo(1));
                Object.Destroy(first); yield return Until(() => manager.GetComponent<UIDocument>() == null && settings == null);
                Assert.That(manager.GetComponent<UIDocument>(), Is.Null);
                Assert.That(settings == null, Is.True, "Owned panel assets must be released with the view.");
                var second = manager.gameObject.AddComponent<ClientAccountView>(); second.Bind(runtime);
                Assert.That(manager.GetComponent<UIDocument>().panelSettings, Is.Not.Null);
            }
            var change = Task.Run(() => runtime.Store.EnterGuestMode());
            yield return Until(() => change.IsCompleted); change.GetAwaiter().GetResult(); yield return null;
            Assert.That(runtime.OnlineAuthorized, Is.False);
            Assert.That(runtime.Store.IsGuestMode, Is.True);
            if (!ClientAccountRuntime.CanCreateAccountView) AssertNoAccountVisuals();
        }
        [UnityTest]
        public IEnumerator AuthRuntime_LoginRefreshAllocationAndTicket_WorkWithoutAccountView()
        {
            using (var backend = new LoopbackAuthBackend())
            {
                manager.ConfigureOnlineDirectory(backend.Url);
                var runtime = ClientAccountRuntime.Ensure(manager);
                Assert.That(runtime.Auth, Is.Not.Null);
                if (!ClientAccountRuntime.CanCreateAccountView) AssertNoAccountVisuals();
                var login = runtime.Auth.LoginAsync("player", "a long test passphrase");
                yield return Until(() => login.IsCompleted); login.GetAwaiter().GetResult();
                var refresh = runtime.Auth.RefreshAsync();
                yield return Until(() => refresh.IsCompleted); refresh.GetAwaiter().GetResult();
                Assert.That(runtime.OnlineAuthorized, Is.True);
                var allocated = false;
                manager.ClientAllocateRoom((room, failure) =>
                {
                    Assert.That(failure, Is.EqualTo(RoomJoinFailureReason.None));
                    Assert.That(room.admissionTicket, Has.Length.EqualTo(43));
                    Assert.That(room.allocationGeneration, Is.EqualTo(7)); allocated = true;
                });
                yield return Until(() => allocated);
                var ticketed = false;
                manager.ClientJoinTicket(backend.RoomId, (room, failure) =>
                {
                    Assert.That(failure, Is.EqualTo(RoomJoinFailureReason.None));
                    Assert.That(room.admissionTicket, Has.Length.EqualTo(43)); ticketed = true;
                });
                yield return Until(() => ticketed);
                Assert.That(backend.AuthenticatedActions, Is.EqualTo(2));
                Assert.That(backend.ValidIdempotencyKey, Is.True);
                if (!ClientAccountRuntime.CanCreateAccountView) AssertNoAccountVisuals();
            }
        }
        private sealed class LoopbackAuthBackend : IDisposable
        {
            private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly CancellationTokenSource stop = new CancellationTokenSource();
            private readonly Task pump;
            private int authenticatedActions, validIdempotencyKey;
            public int AuthenticatedActions => Volatile.Read(ref authenticatedActions);
            public bool ValidIdempotencyKey => Volatile.Read(ref validIdempotencyKey) == 1;
            public string Url { get; }
            public string RoomId { get; } = Guid.NewGuid().ToString("N");
            private static readonly string Profile = "{\"id\":\"" + new string('u', 43) + "\",\"username\":\"player\",\"displayName\":\"Player\"}";
            public LoopbackAuthBackend()
            {
                listener.Start(); Url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
                pump = Task.Run(Serve);
            }
            private async Task Serve()
            {
                try
                {
                    while (!stop.IsCancellationRequested)
                    {
                        using (var peer = await listener.AcceptTcpClientAsync())
                        using (var stream = peer.GetStream())
                        using (var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, true))
                        {
                            var first = await reader.ReadLineAsync();
                            var path = first.Split(' ')[1]; var length = 0; var bearer = ""; var key = "";
                            for (var line = await reader.ReadLineAsync(); !string.IsNullOrEmpty(line); line = await reader.ReadLineAsync())
                            {
                                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line.Substring(15).Trim());
                                if (line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase)) bearer = line.Substring(14).Trim();
                                if (line.StartsWith("Idempotency-Key:", StringComparison.OrdinalIgnoreCase)) key = line.Substring(16).Trim();
                            }
                            if (length < 0 || length > 8192) throw new InvalidDataException("Oversized fixture request.");
                            var body = new char[length]; var read = 0;
                            while (read < length) { var count = await reader.ReadAsync(body, read, length - read); if (count == 0) throw new EndOfStreamException(); read += count; }
                            var room = "{\"roomId\":\"" + RoomId + "\",\"roomCode\":\"ABC234\",\"roomName\":\"Test\",\"host\":\"127.0.0.1\",\"port\":7778,\"maxPlayers\":4,\"currentPlayers\":1,\"state\":\"WaitingForPlayers\",\"protocolVersion\":5";
                            var status = 200; string json;
                            if (path == "/v1/auth/login" || path == "/v1/auth/refresh")
                                json = "{\"accessToken\":\"" + new string(path.EndsWith("login") ? 'a' : 'b', 43) + "\",\"refreshToken\":\"" + new string(path.EndsWith("login") ? 'r' : 's', 43) + "\",\"expiresInSeconds\":900,\"user\":" + Profile + "}";
                            else if (path == "/v1/rooms/allocate" || path.EndsWith("/tickets"))
                            {
                                if (bearer != "Bearer " + new string('b', 43)) { status = 401; json = "{\"code\":\"unauthorized\"}"; }
                                else
                                {
                                    Interlocked.Increment(ref authenticatedActions);
                                    if (path.EndsWith("allocate"))
                                    {
                                        if (Guid.TryParseExact(key, "N", out _)) Interlocked.Exchange(ref validIdempotencyKey, 1);
                                        json = room + ",\"ownerKey\":\"" + new string('o', 43) + "\",\"admissionTicket\":\"" + new string('t', 43) + "\",\"allocationGeneration\":7,\"expiresInSeconds\":30}";
                                    }
                                    else { status = 201; json = "{\"ticket\":\"" + new string('t', 43) + "\",\"allocationGeneration\":7,\"expiresInSeconds\":30,\"room\":" + room + "}}"; }
                                }
                            }
                            else json = "{\"rooms\":[]}";
                            var payload = Encoding.UTF8.GetBytes(json);
                            var header = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " OK\r\nContent-Type: application/json\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: " + payload.Length + "\r\n\r\n");
                            await stream.WriteAsync(header, 0, header.Length); await stream.WriteAsync(payload, 0, payload.Length);
                        }
                    }
                }
                catch (Exception error) when (stop.IsCancellationRequested && (error is SocketException || error is ObjectDisposedException || error is IOException || error is InvalidOperationException)) { }
            }
            public void Dispose()
            { stop.Cancel(); listener.Stop(); pump.GetAwaiter().GetResult(); stop.Dispose(); }
        }
    }
}
#endif
