#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M6AccountSettingsTests
    {
        internal sealed class DirectoryStub : IClientAuthHttp
        {
            public int Reads, Writes;
            public string LastPut;
            public bool Offline, Conflict;
            public TaskCompletionSource<ClientHttpResponse> Held;
            public T Read<T>(string json) where T : class => JsonUtility.FromJson<T>(json);
            public static ClientHttpResponse Snapshot(int revision, int fov = 60, bool ping = false)
                => new ClientHttpResponse { Status = 200, Body = "{\"schemaVersion\":1,\"revision\":" + revision +
                    ",\"settings\":{\"fov\":" + fov + ",\"sensitivity\":1,\"master\":1,\"sfx\":1,\"ui\":1," +
                    "\"sprintFx\":true,\"nameplates\":true,\"invertY\":false,\"showFps\":false,\"showPing\":" +
                    (ping ? "true" : "false") + ",\"keys\":[\"" + string.Join("\",\"", Array.ConvertAll(ClientKeybindService.Entries, e => e.DefaultPath)) + "\"]}}" };

            public Task<ClientHttpResponse> SendAsync(string method, string path, object body, IReadOnlyDictionary<string,string> headers, CancellationToken ct)
            {
                Assert.That(path, Is.EqualTo("/me/settings"));
                Assert.That(headers.ContainsKey("Authorization"), Is.True);
                if (method == "GET") Reads++;
                else { Writes++; LastPut = JsonUtility.ToJson(body); }
                if (Offline) return Task.FromResult(new ClientHttpResponse { Status = 503, Body = "{}" });
                if (Held != null) return Held.Task;
                if (method == "GET") return Task.FromResult(Conflict ? Snapshot(1, 90, true) : Snapshot(0));
                if (Conflict && Writes == 1) return Task.FromResult(new ClientHttpResponse { Status = 409, Body = "{}" });
                var rev = LastPut.Contains("\"revision\":0") ? 0 : 1;
                return Task.FromResult(new ClientHttpResponse { Status = 200, Body = LastPut.Replace("\"revision\":" + rev, "\"revision\":" + (rev + 1)) });
            }
        }

        private string root, prefix;
        private ClientSettingsService settings;
        private ClientKeybindService keys;
        private ClientAuthSessionStore store;
        private AuthSessionCoordinator auth;
        private DirectoryStub http;

        [SetUp] public void Setup()
        {
            prefix = "UI09." + Guid.NewGuid().ToString("N") + ".";
            root = Path.Combine(Application.temporaryCachePath, prefix + "Settings");
            PlayerPrefs.SetInt(prefix + "Width", 1600);
            PlayerPrefs.SetFloat(prefix + "Fov", 99);
            http = new DirectoryStub();
            store = new ClientAuthSessionStore();
            auth = new AuthSessionCoordinator(store, http);
            keys = new ClientKeybindService(prefix);
            settings = new ClientSettingsService(prefix, false, root, keys);
        }
        [TearDown] public void Cleanup()
        {
            settings.Dispose(); keys.Dispose(); store.Clear();
            foreach (var key in new[] { "Width", "Fov", "Keybinds" }) PlayerPrefs.DeleteKey(prefix + key);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
        private void Login(char id, long revision = 0)
        {
            var now = DateTimeOffset.UtcNow;
            store.SetAuthenticatedSession(new AuthenticatedUserSession(new string(id,43),"alice","Alice",
                new string('a',43),new string('r',43),now.AddMinutes(15),now.AddHours(1),now.AddHours(8),revision));
            settings.Activate(auth);
        }

        [Test] public void CacheHitRenameAccountSwitchAndDeviceMigration()
        {
            Login('a');
            Assert.That(settings.FieldOfView, Is.EqualTo(60));
            Assert.That(settings.Resolution.x, Is.EqualTo(1600));
            settings.SetDisplay(false,new Vector2Int(1920,1080));
            settings.SetFloat(ClientSetting.FieldOfView,75);
            Assert.That(keys.TrySetBinding(ClientKeybindService.Entries[4],"<Keyboard>/k",out var error),Is.True,error);
            settings.Flush();
            Assert.That(http.LastPut,Does.Not.Contain("width").And.Not.Contain("fullscreen").And.Not.Contain("vsync").And.Not.Contain("owner"));
            Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
            Assert.That(store.TryUpdateProfile(store.Generation,store.Current.UserId,"alice","New Name"), Is.True);
            settings.Activate(auth);
            Assert.That(http.Reads, Is.EqualTo(1));
            Login('b');
            Assert.That(settings.FieldOfView,Is.EqualTo(60));
            Assert.That(keys.GetEffectivePath(ClientKeybindService.Entries[4]),Is.EqualTo("<Keyboard>/space"));
            settings.Dispose();
            PlayerPrefs.SetInt(prefix + "Width",1280);
            settings = new ClientSettingsService(prefix,false,root,keys);
            Login('a',1);
            Assert.That(http.Reads,Is.EqualTo(2),"Matching A revision requires no further GET.");
            Assert.That(settings.FieldOfView,Is.EqualTo(75));
            Assert.That(settings.Resolution.x,Is.EqualTo(1920));
            Assert.That(keys.GetEffectivePath(ClientKeybindService.Entries[4]),Is.EqualTo("<Keyboard>/k"));
            settings.ResetScope(true);
            Assert.That(settings.FieldOfView,Is.EqualTo(75));
            Assert.That(http.Writes,Is.EqualTo(1));
        }
        [UnityTest] public IEnumerator DebounceConflictAndOfflineRecovery()
        {
            Login('a'); http.Conflict = true;
            for (int i=61; i<=80; i++) settings.SetFloat(ClientSetting.FieldOfView,i);
            Assert.That(http.Writes,Is.Zero);
            var deadline = Time.realtimeSinceStartup + 5;
            while (settings.SyncStatus != "Synced" && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(http.Writes,Is.EqualTo(2));
            Assert.That(settings.ShowPing,Is.True);
            Assert.That(settings.FieldOfView,Is.EqualTo(80));
            http.Offline = true;
            settings.SetFloat(ClientSetting.LookSensitivity,2); settings.Flush();
            Assert.That(settings.SyncStatus, Is.EqualTo("Sync failed"));
            settings.Activate(null); http.Offline = false;
            Login('a',1);
            Assert.That(settings.LookSensitivity,Is.EqualTo(2));
            Assert.That(settings.SyncStatus,Is.EqualTo("Synced"));
            Assert.That(http.LastPut,Does.Contain("\"sensitivity\":2"));
        }
        [UnityTest] public IEnumerator InflightEditsAndLateAccountReplyAreFenced()
        {
            Login('a');
            var hold = http.Held = new TaskCompletionSource<ClientHttpResponse>();
            settings.SetFloat(ClientSetting.FieldOfView,71); settings.Flush();
            settings.SetFloat(ClientSetting.FieldOfView,76);
            http.Held = null; hold.SetResult(DirectoryStub.Snapshot(1,71));
            yield return null;
            Assert.That(settings.FieldOfView,Is.EqualTo(76));
            settings.Flush();
            Assert.That(http.LastPut,Does.Contain("\"fov\":76"));
            hold = http.Held = new TaskCompletionSource<ClientHttpResponse>();
            settings.Retry(); http.Held = null;
            Login('b');
            var files = Directory.GetFiles(Path.Combine(root,"users"),"*.json");
            var snapshots = Array.ConvertAll(files, File.ReadAllText);
            hold.SetResult(DirectoryStub.Snapshot(3,88,true)); yield return null;
            Assert.That(settings.FieldOfView,Is.EqualTo(60)); Assert.That(settings.ShowPing,Is.False);
            Assert.That(Array.ConvertAll(files,File.ReadAllText),Is.EqualTo(snapshots));
        }
        [Test] public void CorruptedSnapshotRecoversWithoutReadingLegacyAccountPrefs()
        {
            Login('a'); settings.Activate(null);
            var file = Directory.GetFiles(Path.Combine(root,"users"),"*.json")[0];
            File.WriteAllText(file,"{");
            Login('a');
            Assert.That(http.Reads,Is.EqualTo(2));
            Assert.That(settings.FieldOfView,Is.EqualTo(60));
            Assert.That(File.ReadAllText(file), Does.Not.Contain("Token"));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(file),"*.invalid-*").Length,Is.EqualTo(1));
        }
    }
}
#endif
