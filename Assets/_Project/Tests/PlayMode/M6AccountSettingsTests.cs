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
            public Func<string, ClientHttpResponse> CustomGet;
            public TaskCompletionSource<ClientHttpResponse> Held;
            public T Read<T>(string json) where T : class => JsonUtility.FromJson<T>(json);
            public static ClientHttpResponse Snapshot(int revision, int fov = 60, bool ping = false, string[] keys = null)
                => new ClientHttpResponse { Status = 200, Body = "{\"schemaVersion\":1,\"revision\":" + revision +
                    ",\"settings\":{\"fov\":" + fov + ",\"sensitivity\":1,\"master\":1,\"sfx\":1,\"ui\":1," +
                    "\"sprintFx\":true,\"nameplates\":true,\"invertY\":false,\"showFps\":false,\"showPing\":" +
                    (ping ? "true" : "false") + ",\"keys\":[\"" + string.Join("\",\"", keys ?? Array.ConvertAll(ClientKeybindService.Entries, e => e.DefaultPath)) + "\"]}}" };

            public Task<ClientHttpResponse> SendAsync(string method, string path, object body, IReadOnlyDictionary<string,string> headers, CancellationToken ct)
            {
                Assert.That(path, Is.EqualTo("/me/settings"));
                Assert.That(headers.ContainsKey("Authorization"), Is.True);
                if (method == "GET") Reads++;
                else { Writes++; LastPut = JsonUtility.ToJson(body); }
                if (Offline) return Task.FromResult(new ClientHttpResponse { Status = 503, Body = "{}" });
                if (Held != null) return Held.Task;
                if (method == "GET") return Task.FromResult(CustomGet != null ? CustomGet(path) : (Conflict ? Snapshot(1, 90, true) : Snapshot(0)));
                if (Conflict && Writes == 1) return Task.FromResult(new ClientHttpResponse { Status = 409, Body = "{}" });
                var rev = LastPut.Contains("\"revision\":0") ? 0 : LastPut.Contains("\"revision\":1") ? 1 : 2;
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
            prefix = "U9." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".";
            root = Path.Combine(Application.temporaryCachePath, prefix + "S");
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
            Assert.That(File.ReadAllText(Directory.GetFiles(Path.Combine(root,"users"),"*.json")[0]), Does.Contain("\"fov\":75"), "A local edit must survive termination before the debounce fires.");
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

            // A separate device reads the authenticated server snapshot but keeps its own device settings.
            var otherRoot = root + "-other";
            try
            {
                var paths = Array.ConvertAll(ClientKeybindService.Entries, e => e.DefaultPath);
                paths[4] = "<Keyboard>/k";
                http.CustomGet = _ => DirectoryStub.Snapshot(1,75,false,paths);
                using (var otherKeys = new ClientKeybindService(prefix + "Other."))
                using (var other = new ClientSettingsService(prefix + "Other.", false, otherRoot, otherKeys))
                {
                    other.Activate(auth);
                    Assert.That(other.FieldOfView, Is.EqualTo(75));
                    Assert.That(otherKeys.GetEffectivePath(ClientKeybindService.Entries[4]), Is.EqualTo("<Keyboard>/k"));
                    other.SetDisplay(false,new Vector2Int(1600,900));
                    other.SetFloat(ClientSetting.MusicVolume,.25f);
                    Assert.That(settings.Resolution.x, Is.EqualTo(1280));
                    Assert.That(settings.MusicVolume, Is.EqualTo(ClientSettingsService.DefaultMusicVolume));
                    other.ResetScope(false);
                    Assert.That(other.SyncStatus, Is.EqualTo("Synced"));
                    Assert.That(other.FieldOfView, Is.EqualTo(60));
                    Assert.That(other.Resolution.x, Is.EqualTo(1600));
                    Assert.That(other.MusicVolume, Is.EqualTo(.25f));
                    Assert.That(http.LastPut, Does.Not.Contain("music").And.Not.Contain("width"));
                }
                http.CustomGet = _ => DirectoryStub.Snapshot(2);
                settings.Activate(null); Login('a',2);
                Assert.That(settings.FieldOfView, Is.EqualTo(60), "The account reset must sync to another device.");
                Assert.That(settings.Resolution.x, Is.EqualTo(1280));
            }
            finally { if (Directory.Exists(otherRoot)) Directory.Delete(otherRoot,true); }

            // Loading an older or replacement database must retain a confirmed local snapshot.
            settings.SetFloat(ClientSetting.FieldOfView,77); settings.Flush();
            Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
            var writes = http.Writes;
            http.CustomGet = _ => DirectoryStub.Snapshot(0);
            settings.Activate(null); Login('a',0);
            Assert.That(settings.FieldOfView, Is.EqualTo(77));
            Assert.That(settings.SyncStatus, Is.EqualTo("Sync failed"));
            Assert.That(settings.SyncDetail, Does.Contain("older"));
            Assert.That(http.Writes, Is.EqualTo(writes), "No blind write against a regressed revision.");
            http.CustomGet = _ => DirectoryStub.Snapshot(3,77);
            settings.Retry();
            Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
            settings.Dispose();
            settings = new ClientSettingsService(prefix,false,root,keys);
            Login('a',3);
            Assert.That(settings.FieldOfView, Is.EqualTo(77));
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
            var generation = store.Generation;
            settings.SetFloat(ClientSetting.LookSensitivity,2);
            deadline = Time.realtimeSinceStartup + 5;
            while (settings.SyncStatus != "Sync failed" && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(settings.SyncStatus, Is.EqualTo("Sync failed"));
            Assert.That(store.IsAuthenticated, Is.True);
            Assert.That(store.Generation, Is.EqualTo(generation));
            Assert.That(settings.FieldOfView, Is.EqualTo(80));
            Assert.That(settings.LookSensitivity, Is.EqualTo(2));
            http.Offline = false;
            deadline = Time.realtimeSinceStartup + 8;
            while (settings.SyncStatus != "Synced" && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(settings.SyncStatus, Is.EqualTo("Synced"), "Service restart with unchanged reachability must recover pending settings.");
            settings.Activate(null);
            Login('a',3);
            Assert.That(settings.LookSensitivity,Is.EqualTo(2));
            Assert.That(settings.SyncStatus,Is.EqualTo("Synced"));
            Assert.That(http.LastPut,Does.Contain("\"sensitivity\":2"));

            // An authenticated account can have pending edits even if its initial GET never succeeded.
            http.Offline = true; http.Conflict = false;
            Login('c');
            settings.SetFloat(ClientSetting.FieldOfView,86);
            settings.SetFloat(ClientSetting.MusicVolume,.4f);
            var pendingFile = Path.Combine(root,"users",BitConverter.ToString(System.Text.Encoding.UTF8.GetBytes(store.Current.UserId)).Replace("-","")+".json");
            var pendingJson = File.ReadAllText(pendingFile);
            Assert.That(pendingJson, Does.Contain("\"fov\":86").And.Contain("\"pending\":1"));
            Debug.Log("Pending first-sync cache saved for isolated account C; server snapshot not yet confirmed.");
            settings.Dispose();
            settings = new ClientSettingsService(prefix,false,root,keys);
            Login('c');
            Assert.That(settings.FieldOfView, Is.EqualTo(86), "Pending first-sync profile must survive a client restart.");
            Assert.That(settings.MusicVolume, Is.EqualTo(.4f));
            http.Offline = false;
            settings.Retry();
            deadline = Time.realtimeSinceStartup + 8;
            while (settings.SyncStatus != "Synced" && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
            Assert.That(http.LastPut, Does.Contain("\"fov\":86"));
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

        [UnityTest] public IEnumerator R01_01_DetachWriteFailureRetainsInMemoryRecoveryWithoutCrossAccountLeak()
        {
            Login('a');
            var userFile = Directory.GetFiles(Path.Combine(root, "users"), "*.json")[0];
            http.Offline = true;
            // Lock Account A's cache file to simulate disk-write failure during logout/detach.
            using (var blocker = new FileStream(userFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                settings.SetFloat(ClientSetting.FieldOfView, 83);
                Assert.That(settings.SyncStatus, Is.EqualTo("Sync failed"), "The edit must report the failed durable write immediately.");
                Assert.That(settings.FieldOfView, Is.EqualTo(83));
                settings.Activate(null); // Detach must not lose pending FOV=83 and must report Sync failed.
                Assert.That(settings.SyncStatus, Is.EqualTo("Sync failed"));
                Assert.That(settings.FieldOfView, Is.EqualTo(60));
                // Account B logs in while A's unsaved edits are in memory: zero leakage.
                http.Offline = false;
                Login('b');
                Assert.That(settings.FieldOfView, Is.EqualTo(60));
                Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
                // Delayed response for A after B login cannot mutate B.
                var hold = http.Held = new TaskCompletionSource<ClientHttpResponse>();
                settings.Retry(); http.Held = null;
                settings.Activate(null);
                hold.SetResult(DirectoryStub.Snapshot(5, 99, true));
                yield return null;
                Assert.That(settings.FieldOfView, Is.EqualTo(60));
            }
            // Disk is writable again: Account A logs back in, recovers pending FOV=83, persists and syncs.
            Login('a');
            Assert.That(settings.FieldOfView, Is.EqualTo(83));
            Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
            Assert.That(http.LastPut, Does.Contain("\"fov\":83"));
            // Disposal on write failure must not throw or hang, and must report Sync failed.
            using (var blocker = new FileStream(userFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                settings.SetFloat(ClientSetting.FieldOfView, 88);
                Assert.DoesNotThrow(() => settings.Dispose());
                Assert.That(settings.SyncStatus, Is.EqualTo("Sync failed"));
            }
        }

        [UnityTest] public IEnumerator R01_02_ConcurrentKeybindConflictPreservesScalarsSurfacesConflictAndStopsRetryLoop()
        {
            // Reserved keys rejected on client.
            Assert.That(keys.TrySetBinding(ClientKeybindService.Entries[4], "<Keyboard>/tab", out _), Is.False);
            Assert.That(keys.TrySetBinding(ClientKeybindService.Entries[4], "<Keyboard>/f11", out _), Is.False);
            Assert.That(keys.TrySetBinding(ClientKeybindService.Entries[4], "<Keyboard>/escape", out _), Is.False);

            // 1. Non-conflicting concurrent keybind edits merge cleanly.
            var serverJumpK = Array.ConvertAll(ClientKeybindService.Entries, e => e.DefaultPath);
            serverJumpK[4] = "<Keyboard>/k"; // Jump = K on server
            Login('a');
            http.Conflict = true;
            http.CustomGet = _ => DirectoryStub.Snapshot(1, 60, false, serverJumpK);
            Assert.That(keys.TrySetBinding(ClientKeybindService.Entries[7], "<Keyboard>/v", out _), Is.True); // Throw = V locally
            settings.Flush();
            var deadline = Time.realtimeSinceStartup + 5;
            while (settings.SyncStatus != "Synced" && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
            Assert.That(keys.GetEffectivePath(ClientKeybindService.Entries[4]), Is.EqualTo("<Keyboard>/k"));
            Assert.That(keys.GetEffectivePath(ClientKeybindService.Entries[7]), Is.EqualTo("<Keyboard>/v"));

            // 2. Same-action-different-key conflict resolves deterministically (local Jump=L over server Jump=K).
            http.Writes = 0; http.Conflict = true;
            http.CustomGet = _ => DirectoryStub.Snapshot(2, 60, false, serverJumpK);
            Assert.That(keys.TrySetBinding(ClientKeybindService.Entries[4], "<Keyboard>/l", out _), Is.True);
            settings.Flush();
            deadline = Time.realtimeSinceStartup + 5;
            while (settings.SyncStatus != "Synced" && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
            Assert.That(keys.GetEffectivePath(ClientKeybindService.Entries[4]), Is.EqualTo("<Keyboard>/l"));

            // 3. Same-key-different-action conflict + unrelated scalar edits:
            //    Server has Jump=K; local edits Throw=K + FOV=82 + ShowFps=true.
            settings.Dispose();
            Directory.Delete(Path.Combine(root, "users"), true);
            settings = new ClientSettingsService(prefix, false, root, keys);
            http.Writes = 0; http.Reads = 0; http.Conflict = false; http.CustomGet = null;
            Login('a');
            http.Writes = 0; http.Conflict = true;
            http.CustomGet = _ => DirectoryStub.Snapshot(1, 60, false, serverJumpK);
            settings.SetFloat(ClientSetting.FieldOfView, 82);
            settings.SetToggle(ClientToggle.ShowFps, true);
            Assert.That(keys.TrySetBinding(ClientKeybindService.Entries[7], "<Keyboard>/k", out _), Is.True); // Collides with server Jump=K
            settings.Flush();
            deadline = Time.realtimeSinceStartup + 5;
            while (settings.SyncStatus != "Keybind conflict" && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(settings.HasKeybindConflict, Is.True);
            Assert.That(settings.SyncDetail, Does.Contain("Throw").And.Contain("Jump"));
            // Valid scalar edits were preserved and synced; duplicate key was never applied or uploaded.
            Assert.That(settings.FieldOfView, Is.EqualTo(82));
            Assert.That(settings.ShowFps, Is.True);
            Assert.That(http.LastPut, Does.Contain("\"fov\":82").And.Contain("\"showFps\":true"));
            Assert.That(keys.GetEffectivePath(ClientKeybindService.Entries[4]), Is.EqualTo("<Keyboard>/k"));
            Assert.That(keys.GetEffectivePath(ClientKeybindService.Entries[7]), Is.EqualTo("<Keyboard>/g"));
            // No infinite retry loop.
            var writesAfterConflict = http.Writes; var readsAfterConflict = http.Reads;
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(http.Writes, Is.EqualTo(writesAfterConflict));
            Assert.That(http.Reads, Is.EqualTo(readsAfterConflict));

            // 4. Account switch with unresolved conflict isolates Account B.
            http.Conflict = false; http.CustomGet = null;
            Login('b');
            Assert.That(settings.HasKeybindConflict, Is.False);
            Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
            Assert.That(settings.SyncDetail, Is.Empty);

            // 5. Restart with persisted conflict surfaces conflict for Account A until resolved.
            settings.Dispose();
            settings = new ClientSettingsService(prefix, false, root, keys);
            Login('a', 2);
            Assert.That(settings.HasKeybindConflict, Is.True);
            Assert.That(settings.SyncDetail, Does.Contain("Throw").And.Contain("Jump"));

            // 6. Resolving conflict by rebinding clears conflict and syncs cleanly.
            Assert.That(keys.TrySetBinding(ClientKeybindService.Entries[7], "<Keyboard>/v", out _), Is.True);
            settings.Flush();
            deadline = Time.realtimeSinceStartup + 5;
            while (settings.SyncStatus != "Synced" && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(settings.HasKeybindConflict, Is.False);
            Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
        }

        [Test] public void R01_03_CrossProcessCacheOwnershipPreventsConcurrentOverwriteAndRecoversOnExit()
        {
            Login('a');
            settings.SetDisplay(false, new Vector2Int(1920, 1080));
            settings.SetFloat(ClientSetting.FieldOfView, 77);
            var pendingPath = Directory.GetFiles(Path.Combine(root, "users"), "*.json")[0];
            Assert.That(File.ReadAllText(pendingPath), Does.Contain("\"fov\":77"));
            Assert.That(File.ReadAllText(pendingPath + ".bak"), Does.Contain("\"fov\":60"), "The immediate atomic write must preserve the previous valid snapshot.");
            settings.Flush();
            http.CustomGet = _ => DirectoryStub.Snapshot(1, 77);
            Assert.That(settings.HasCacheOwnership, Is.True);
            var deviceFile = Path.Combine(root, "device.json");
            var userFile = Directory.GetFiles(Path.Combine(root, "users"), "*.json")[0];
            var deviceBefore = File.ReadAllText(deviceFile);
            var userBefore = File.ReadAllText(userFile);

            // A second writer for the SAME account cannot acquire or overwrite that account's journal.
            using (var keys2 = new ClientKeybindService(prefix + "2."))
            using (var writer2 = new ClientSettingsService(prefix + "2.", false, root, keys2))
            {
                writer2.Activate(auth);
                Assert.That(writer2.HasCacheOwnership, Is.False);
                Assert.That(writer2.SyncStatus, Is.EqualTo("Cache locked"));
                Assert.That(File.ReadAllText(deviceFile), Is.EqualTo(deviceBefore));
                Assert.That(File.ReadAllText(userFile), Is.EqualTo(userBefore));
                // Device settings have an independent, short write lease.
                writer2.SetDisplay(true, new Vector2Int(1280, 720));
                Assert.That(File.ReadAllText(deviceFile), Does.Contain("\"width\":1280"));
                Assert.That(File.ReadAllText(deviceFile + ".bak"), Is.EqualTo(deviceBefore));
                Assert.That(File.ReadAllText(userFile), Is.EqualTo(userBefore));

                // Releasing Writer 1 (simulating process exit) lets Writer 2 acquire ownership cleanly.
                settings.Dispose();
                writer2.Activate(auth);
                Assert.That(writer2.HasCacheOwnership, Is.True);
                Assert.That(writer2.FieldOfView, Is.EqualTo(77));
                Assert.That(writer2.SyncStatus, Is.EqualTo("Synced"));
            }

            // Interrupted write / backup recovery: corrupt primary, valid .bak recovers cleanly.
            File.Copy(userFile, userFile + ".bak", true);
            File.WriteAllText(userFile, "{corrupt");
            settings = new ClientSettingsService(prefix, false, root, keys);
            Login('a', 1);
            Assert.That(settings.FieldOfView, Is.EqualTo(77));

            // Separate cache roots work concurrently with zero contention.
            var root2 = Path.Combine(Application.temporaryCachePath, prefix + "Settings2");
            try
            {
                using (var keys2 = new ClientKeybindService(prefix + "3."))
                using (var separate = new ClientSettingsService(prefix + "3.", false, root2, keys2))
                {
                    separate.Activate(auth);
                    Assert.That(settings.HasCacheOwnership, Is.True);
                    Assert.That(separate.HasCacheOwnership, Is.True);
                }
            }
            finally { if (Directory.Exists(root2)) Directory.Delete(root2, true); }
        }

        [Test] public void SharedCacheRoot_DifferentAccountsKeepEditsAcrossFocusAndRetry()
        {
            Login('a');
            settings.SetFloat(ClientSetting.FieldOfView, 77);
            settings.Flush();
            var secondStore = new ClientAuthSessionStore();
            var secondHttp = new DirectoryStub();
            var secondAuth = new AuthSessionCoordinator(secondStore, secondHttp);
            var now = DateTimeOffset.UtcNow;
            secondStore.SetAuthenticatedSession(new AuthenticatedUserSession(new string('b',43), "bob", "Bob",
                new string('b',43), new string('r',43), now.AddMinutes(15), now.AddHours(1), now.AddHours(8)));
            using (var secondKeys = new ClientKeybindService(prefix + "Second."))
            using (var second = new ClientSettingsService(prefix + "Second.", false, root, secondKeys))
            {
                second.Activate(secondAuth);
                second.SetFloat(ClientSetting.FieldOfView, 89);
                Debug.Log($"Shared-root B before focus: FOV={second.FieldOfView} status={second.SyncStatus} ownsCache={second.HasCacheOwnership}");
                second.Retry(); // ClientAccountRuntime.OnApplicationFocus uses the same retry path.
                Debug.Log($"Shared-root B after focus: FOV={second.FieldOfView} status={second.SyncStatus} ownsCache={second.HasCacheOwnership}");
                Assert.That(second.FieldOfView, Is.EqualTo(89));
                Assert.That(second.SyncStatus, Is.EqualTo("Synced"));
                Assert.That(settings.FieldOfView, Is.EqualTo(77));
                var files = Directory.GetFiles(Path.Combine(root, "users"), "*.json");
                Assert.That(files.Length, Is.EqualTo(2));
                Assert.That(Array.Exists(files, path => File.ReadAllText(path).Contains(new string('b',43)) &&
                    File.ReadAllText(path).Contains("\"fov\":89")), Is.True);
                Assert.That(settings.HasCacheOwnership && second.HasCacheOwnership, Is.True);
                // Unrelated device edits from stale runtime views must coexist on this installation.
                settings.SetDisplay(false, new Vector2Int(1920,1080));
                second.SetFloat(ClientSetting.MusicVolume, .25f);
                var device = File.ReadAllText(Path.Combine(root, "device.json"));
                Assert.That(device, Does.Contain("\"width\":1920").And.Contain("\"music\":0.25"));
            }
            secondStore.Clear();
        }

        [UnityTest] public IEnumerator R02_01_SameUserCacheContentionPreservesStateAndReacquiresCleanly()
        {
            Login('a');
            settings.SetFloat(ClientSetting.FieldOfView, 77);
            settings.Flush();
            http.CustomGet = _ => DirectoryStub.Snapshot(1, 77);
            Assert.That(settings.HasCacheOwnership, Is.True);

            var secondStore = new ClientAuthSessionStore();
            var secondAuth = new AuthSessionCoordinator(secondStore, http);
            var now = DateTimeOffset.UtcNow;
            secondStore.SetAuthenticatedSession(new AuthenticatedUserSession(new string('a', 43), "alice", "Alice",
                new string('a', 43), new string('r', 43), now.AddMinutes(15), now.AddHours(1), now.AddHours(8), 1));
            using (var secondKeys = new ClientKeybindService(prefix + "C2."))
            using (var second = new ClientSettingsService(prefix + "C2.", false, root, secondKeys))
            {
                second.Activate(secondAuth);
                Assert.That(second.HasCacheOwnership, Is.False);
                Assert.That(second.IsAccountCacheLocked, Is.True);
                Assert.That(second.SyncStatus, Is.EqualTo("Cache locked"));
                // Edits while cache-locked must not be silently accepted into unretainable state.
                second.SetFloat(ClientSetting.FieldOfView, 91);
                Assert.That(second.FieldOfView, Is.EqualTo(60));
                // Repeated Retry/focus keeps Cache locked cleanly without corrupting Client 1.
                second.Retry();
                Assert.That(second.SyncStatus, Is.EqualTo("Cache locked"));
                Assert.That(settings.FieldOfView, Is.EqualTo(77));
                // Switching to Account B clears same-user lock state and loads B cleanly.
                secondStore.SetAuthenticatedSession(new AuthenticatedUserSession(new string('b', 43), "bob", "Bob",
                    new string('b', 43), new string('r', 43), now.AddMinutes(15), now.AddHours(1), now.AddHours(8), 0));
                http.CustomGet = _ => DirectoryStub.Snapshot(0);
                second.Activate(secondAuth);
                Assert.That(second.HasCacheOwnership, Is.True);
                Assert.That(second.IsAccountCacheLocked, Is.False);
                Assert.That(second.SyncStatus, Is.EqualTo("Synced"));
                // Switch back to locked Account A, then release Client 1 and verify clean reacquisition.
                secondStore.SetAuthenticatedSession(new AuthenticatedUserSession(new string('a', 43), "alice", "Alice",
                    new string('a', 43), new string('r', 43), now.AddMinutes(15), now.AddHours(1), now.AddHours(8), 1));
                http.CustomGet = _ => DirectoryStub.Snapshot(1, 77);
                second.Activate(secondAuth);
                Assert.That(second.IsAccountCacheLocked, Is.True);
                settings.Dispose();
                second.Retry();
                Assert.That(second.HasCacheOwnership, Is.True);
                Assert.That(second.IsAccountCacheLocked, Is.False);
                Assert.That(second.FieldOfView, Is.EqualTo(77));
                Assert.That(second.SyncStatus, Is.EqualTo("Synced"));
            }
            yield return null;
            secondStore.Clear();
        }

        [UnityTest] public IEnumerator R02_02_DeviceLockContentionAutoRecoversAndMergesDistinctFields()
        {
            // Seed disk with 1920x1080 windowed and default music.
            settings.SetDisplay(false, new Vector2Int(1920, 1080));
            var lockPath = Path.Combine(root, ".cache.lock");
            using (var keys2 = new ClientKeybindService(prefix + "D2."))
            {
                ClientSettingsService contender = null;
                try
                {
                    using (var blocker = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    {
                        contender = new ClientSettingsService(prefix + "D2.", false, root, keys2);
                        // Edit a distinct device field (MusicVolume) while .cache.lock is held past 500ms debounce.
                        contender.SetFloat(ClientSetting.MusicVolume, 0.25f);
                        yield return new WaitForSecondsRealtime(0.65f);
                    }
                    // Lock released without any user interaction: auto-recovery must load 1920x1080 AND persist MusicVolume=0.25.
                    var deadline = Time.realtimeSinceStartup + 5f;
                    var deviceFile = Path.Combine(root, "device.json");
                    while (Time.realtimeSinceStartup < deadline)
                    {
                        var text = File.ReadAllText(deviceFile);
                        if (text.Contains("\"width\":1920") && text.Contains("\"music\":0.25")) break;
                        yield return null;
                    }
                    var finalJson = File.ReadAllText(deviceFile);
                    Assert.That(finalJson, Does.Contain("\"width\":1920").And.Contain("\"fullscreen\":false").And.Contain("\"music\":0.25"));
                    Assert.That(contender.Resolution.x, Is.EqualTo(1920));
                    Assert.That(contender.MusicVolume, Is.EqualTo(0.25f).Within(0.001f));
                }
                finally { contender?.Dispose(); }
            }
            using (var verifyKeys = new ClientKeybindService(prefix + "D3."))
            using (var reloaded = new ClientSettingsService(prefix + "D3.", false, root, verifyKeys))
            {
                Assert.That(reloaded.Resolution.x, Is.EqualTo(1920));
                Assert.That(reloaded.Fullscreen, Is.False);
                Assert.That(reloaded.MusicVolume, Is.EqualTo(0.25f).Within(0.001f));
            }
        }

        [UnityTest] public IEnumerator R02_03_TransientLocalIoFailureAutoRecoversIncludingAfterCloudAck()
        {
            Login('a');
            var userFile = Directory.GetFiles(Path.Combine(root, "users"), "*.json")[0];

            // 1. Transient local write failure during edit auto-recovers without extra user interaction.
            using (var blocker = new FileStream(userFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                settings.SetFloat(ClientSetting.FieldOfView, 84);
                Assert.That(settings.SyncStatus, Is.EqualTo("Sync failed"));
            }
            var deadline = Time.realtimeSinceStartup + 5f;
            while (settings.SyncStatus != "Synced" && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
            Assert.That(File.ReadAllText(userFile), Does.Contain("\"fov\":84"));

            // 2. Local write failure AFTER cloud PUT ACK must NOT mark Synced, and must auto-recover when unlocked.
            var hold = http.Held = new TaskCompletionSource<ClientHttpResponse>();
            settings.SetFloat(ClientSetting.FieldOfView, 87);
            settings.Flush();
            http.Held = null;
            using (var blocker = new FileStream(userFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                hold.SetResult(DirectoryStub.Snapshot(2, 87));
                yield return null;
                Assert.That(settings.SyncStatus, Is.EqualTo("Sync failed"), "Must never report Synced before confirmed local write succeeds.");
            }
            deadline = Time.realtimeSinceStartup + 5f;
            while (settings.SyncStatus != "Synced" && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
            Assert.That(File.ReadAllText(userFile), Does.Contain("\"fov\":87").And.Contain("\"revision\":2"));

            // 3. Account switch during scheduled local recovery cancels A's chain with zero leakage to B.
            using (var blocker = new FileStream(userFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                settings.SetFloat(ClientSetting.FieldOfView, 92);
                Assert.That(settings.SyncStatus, Is.EqualTo("Sync failed"));
                Login('b');
                Assert.That(settings.FieldOfView, Is.EqualTo(60));
                Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
            }
            yield return new WaitForSecondsRealtime(0.7f);
            Assert.That(settings.FieldOfView, Is.EqualTo(60));
            Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
        }
    }
}
#endif
