#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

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
            Assert.That(ClientAccountRuntime.Instance.GateVisible, Is.True);
            var doc = manager.GetComponent<UIDocument>();
            Assert.That(doc.panelSettings.themeStyleSheet, Is.Not.Null);
            Assert.That(doc.rootVisualElement.Query<TextField>().ToList().Exists(field => field.isPasswordField), Is.True);
            screen.HostButton.onClick.Invoke(); screen.JoinCodeButton.onClick.Invoke();
            Assert.That(paths.Contains("/v1/rooms/allocate"), Is.False);
            manager.GetComponent<ClientAccountView>().Close(); hub.SelectLan();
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
    }
}
#endif
