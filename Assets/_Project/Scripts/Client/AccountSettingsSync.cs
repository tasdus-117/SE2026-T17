using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Client
{
    public sealed partial class ClientSettingsService
    {
        [Serializable] private sealed class Device
        {
            public int schemaVersion, width;
            public bool fullscreen, vsync;
        }
        [Serializable] private sealed class AccountValues
        {
            public float fov = 60, sensitivity = 1, master = 1, sfx = 1, ui = 1;
            public bool sprintFx = true, nameplates = true, invertY, showFps, showPing;
            public string[] keys = Array.ConvertAll(ClientKeybindService.Entries, e => e.DefaultPath);
            public bool Valid => fov >= 60 && fov <= 100 && sensitivity >= .2f && sensitivity <= 3
                && master >= 0 && master <= 1 && sfx >= 0 && sfx <= 1 && ui >= 0 && ui <= 1
                && ClientKeybindService.ValidPaths(keys);

            // Schema 1 bits 0..9 are scalar settings, bits 10..19 follow KeybindEntry order.
            public int Differences(AccountValues other)
            {
                int changes = (fov != other.fov ? 1 : 0) | (sensitivity != other.sensitivity ? 2 : 0)
                    | (master != other.master ? 4 : 0) | (sfx != other.sfx ? 8 : 0) | (ui != other.ui ? 16 : 0)
                    | (sprintFx != other.sprintFx ? 32 : 0) | (nameplates != other.nameplates ? 64 : 0)
                    | (invertY != other.invertY ? 128 : 0) | (showFps != other.showFps ? 256 : 0)
                    | (showPing != other.showPing ? 512 : 0);
                for (int i = 0; i < keys.Length; i++)
                    if (keys[i] != other.keys[i]) changes |= 1 << (10 + i);
                return changes;
            }
            public AccountValues Merge(AccountValues local, int mask)
            {
                var result = (AccountValues)MemberwiseClone();
                result.keys = (string[])keys.Clone();
                if ((mask & 1) != 0) result.fov = local.fov;
                if ((mask & 2) != 0) result.sensitivity = local.sensitivity;
                if ((mask & 4) != 0) result.master = local.master;
                if ((mask & 8) != 0) result.sfx = local.sfx;
                if ((mask & 16) != 0) result.ui = local.ui;
                if ((mask & 32) != 0) result.sprintFx = local.sprintFx;
                if ((mask & 64) != 0) result.nameplates = local.nameplates;
                if ((mask & 128) != 0) result.invertY = local.invertY;
                if ((mask & 256) != 0) result.showFps = local.showFps;
                if ((mask & 512) != 0) result.showPing = local.showPing;
                for (int i = 0; i < keys.Length; i++)
                    if ((mask & (1 << (10 + i))) != 0) result.keys[i] = local.keys[i];
                return result;
            }
        }
        [Serializable] private sealed class Document
        {
            public int schemaVersion;
            public long revision;
            public AccountValues settings;
            public bool Valid => schemaVersion == 1 && revision >= 0 && settings?.Valid == true;
        }
        [Serializable] private sealed class Profile
        {
            public int schemaVersion = 1;
            public string owner;
            public Document confirmed;
            public AccountValues current = new AccountValues();
            public int pending;
        }
        private string root, profilePath;
        private bool hasDevice, deviceDirty, applying, writing, needsRead, localDirty;
        private Profile profile;
        private ClientKeybindService keys;
        private AuthSessionCoordinator auth;
        private long generation;
        private CancellationTokenSource lifetime, debounce;
        public string SyncStatus { get; private set; } = "Sign in to sync";
        public event Action SyncChanged;
        public event Action ProfileLoaded;

        private void Status(string value)
        {
            if (SyncStatus == value) return;
            SyncStatus = value;
            SyncChanged?.Invoke();
        }

        private static T Load<T>(string path, Func<T,bool> valid) where T : class
        {
            foreach (var file in new[] { path, path + ".bak" })
            {
                if (!File.Exists(file)) continue;
                try
                {
                    if (new FileInfo(file).Length <= 32768)
                    {
                        var data = JsonUtility.FromJson<T>(File.ReadAllText(file));
                        if (data != null && valid(data)) return data;
                    }
                }
                catch (ArgumentException) { }
                // Retain unsupported documents for recovery rather than overwriting unsynced edits.
                File.Move(file, file + ".invalid-" + Guid.NewGuid().ToString("N"));
            }
            return null;
        }
        private static void Save(string path, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(value));
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
            else File.Move(temp, path);
        }

        private void LoadDevice()
        {
            Device device = null;
            try { device = Load<Device>(Path.Combine(root, "device.json"), x => x.schemaVersion == 1 && (x.width == 1280 || x.width == 1600 || x.width == 1920)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Status("Sync failed"); }
            hasDevice = device != null || PlayerPrefs.HasKey(prefix + "Width");
            var width = device?.width ?? PlayerPrefs.GetInt(prefix + "Width", 1280);
            Resolution = width == 1920 ? new Vector2Int(1920,1080) : width == 1600 ? new Vector2Int(1600,900) : new Vector2Int(1280,720);
            VSync = device?.vsync ?? Flag("VSync", true);
            Fullscreen = device?.fullscreen ?? Flag("Fullscreen", Screen.fullScreen);
            if (device == null) { deviceDirty = true; SaveLocal(); }
        }

        private bool SaveLocal()
        {
            try
            {
                if (deviceDirty)
                {
                    Save(Path.Combine(root, "device.json"), new Device { schemaVersion = 1, width = Resolution.x, fullscreen = Fullscreen, vsync = VSync });
                    deviceDirty = false;
                }
                if (profile != null && localDirty) { Save(profilePath, profile); localDirty = false; }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            { Status("Sync failed"); return false; }
        }
        private void ApplyAccount(AccountValues value)
        {
            FieldOfView = value.fov; LookSensitivity = value.sensitivity;
            MasterVolume = value.master; SfxVolume = value.sfx; UiVolume = value.ui;
            SprintFx = value.sprintFx; Nameplates = value.nameplates; InvertY = value.invertY;
            ShowFps = value.showFps; ShowPing = value.showPing;
            applying = true;
            try { keys.LoadProfile(value.keys); }
            finally { applying = false; }
            if (applyRuntime) ApplyAudioVideo();
            Changed?.Invoke();
            ProfileLoaded?.Invoke();
        }
        private void KeysChanged() { if (!applying) { RecordEdits(); Schedule(); } }
        private void RecordEdits()
        {
            if (profile == null) return;
            var value = new AccountValues {
                fov = FieldOfView, sensitivity = LookSensitivity, master = MasterVolume, sfx = SfxVolume, ui = UiVolume,
                sprintFx = SprintFx, nameplates = Nameplates, invertY = InvertY, showFps = ShowFps, showPing = ShowPing,
                keys = Array.ConvertAll(ClientKeybindService.Entries, keys.GetEffectivePath)
            };
            var changes = value.Differences(profile.current);
            if (changes == 0) return;
            profile.pending |= changes;
            profile.current = value;
            localDirty = true;
            Status("Pending");
        }
        private async void Schedule()
        {
            debounce?.Cancel();
            using (var timer = debounce = new CancellationTokenSource())
            {
                try { await Task.Delay(500, timer.Token); }
                catch (OperationCanceledException) { return; }
                if (debounce != timer) return;
                debounce = null;
                Flush();
            }
        }
        internal void Detach()
        {
            debounce?.Cancel(); debounce = null;
            lifetime?.Cancel(); lifetime?.Dispose(); lifetime = null;
            SaveLocal();
            auth = null; profile = null; writing = needsRead = localDirty = false;
            Status("Sign in to sync");
        }
        public void Activate(AuthSessionCoordinator service)
        {
            var session = service?.Store.Current;
            if (session == null && auth == null) return;
            if (profile != null && auth == service && generation == service?.Store.Generation && session?.UserId == profile.owner) return;
            Detach();
            if (session == null) { ApplyAccount(new AccountValues()); return; }
            auth = service; generation = service.Store.Generation;
            lifetime = new CancellationTokenSource();
            var id = session.UserId;
            var safe = BitConverter.ToString(System.Text.Encoding.UTF8.GetBytes(id)).Replace("-", "");
            profilePath = Path.Combine(root, "users", safe + ".json");
            try
            {
                profile = Load<Profile>(profilePath, x => x.schemaVersion == 1 && x.owner == id && x.current?.Valid == true
                    && x.pending >= 0 && x.pending < (1 << 20) && (x.confirmed == null ? x.pending != 0 :
                        x.confirmed.Valid && (x.current.Differences(x.confirmed.settings) & ~x.pending) == 0));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            { ApplyAccount(new AccountValues()); Status("Sync failed"); return; }
            profile = profile ?? new Profile { owner = id };
            needsRead = profile.confirmed?.revision != session.SettingsRevision || profile.pending != 0;
            ApplyAccount(profile.current);
            if (needsRead) Retry(); else Status("Synced");
        }

        public void Retry()
        {
            if (profile == null && auth != null) { Activate(auth); return; }
            if (!SaveLocal() || writing || profile == null) return;
            if (profile.pending == 0) needsRead = true;
            _ = Sync(profile, lifetime.Token);
        }
        private async Task Sync(Profile owner, CancellationToken token)
        {
            writing = true; Status("Saving");
            try
            {
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    token.ThrowIfCancellationRequested();
                    if (auth.Store.Generation != generation || auth.Store.Current?.UserId != owner.owner) return;
                    bool fetch = needsRead;
                    var sent = owner.current;
                    var payload = fetch ? null : new Document { schemaVersion = 1, settings = sent, revision = owner.confirmed.revision };
                    ClientHttpResponse response;
                    try
                    {
                        response = await auth.SendAuthenticatedAsync(fetch ? "GET" : "PUT", "/me/settings", payload, cancellation: token);
                    }
                    catch (ClientServiceException ex) when (!fetch && ex.Status == 409 && !token.IsCancellationRequested)
                    {
                        needsRead = true;
                        await Task.Delay(150 * (attempt + 1), token);
                        continue;
                    }
                    token.ThrowIfCancellationRequested();
                    if (profile != owner || auth.Store.Generation != generation) return;
                    var doc = JsonUtility.FromJson<Document>(response.Body);
                    if (doc?.Valid != true || !fetch && (doc.revision != payload.revision + 1 || doc.settings.Differences(sent) != 0))
                        throw new InvalidDataException();
                    var pending = fetch ? owner.pending : owner.pending & owner.current.Differences(sent);
                    var merged = doc.settings.Merge(owner.current, pending);
                    if (!merged.Valid) { needsRead = true; Status("Sync failed"); return; }
                    var changed = owner.current.Differences(merged) != 0;
                    owner.pending = pending; owner.current = merged; owner.confirmed = doc;
                    needsRead = false; localDirty = true;
                    if (changed) ApplyAccount(merged);
                    if (!SaveLocal()) return;
                    if (pending == 0) { Status("Synced"); return; }
                    if (debounce != null) { Status("Pending"); return; }
                }
                Status("Sync failed");
            }
            catch (Exception ex) when (ex is ClientServiceException || ex is System.Net.Http.HttpRequestException ||
                ex is OperationCanceledException || ex is ArgumentException || ex is InvalidDataException)
            {
                if (!token.IsCancellationRequested && profile == owner) Status("Sync failed");
            }
            finally { if (profile == owner) writing = false; }
        }
    }
}
