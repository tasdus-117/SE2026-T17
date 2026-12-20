using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Client
{
    public sealed partial class ClientSettingsService
    {
        private const int ScalarMask = (1 << 10) - 1;

        [Serializable] private sealed class Device
        {
            public int schemaVersion, width;
            public bool fullscreen, vsync;
            public bool hasMusic;
            public float music;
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
            public string conflict = "";
        }
        private readonly Dictionary<string, Profile> unsavedProfiles = new Dictionary<string, Profile>();
        private FileStream cacheLock;
        private string root, profilePath;
        private bool hasDevice, deviceDirty, applying, writing, needsRead, localDirty;
        private Device deviceBaseline;
        private Profile profile;
        private ClientKeybindService keys;
        private AuthSessionCoordinator auth;
        private long generation;
        private CancellationTokenSource lifetime, debounce;
        private int recoveryDelayMs = 2000;
        public string SyncStatus { get; private set; } = "Sign in to sync";
        public string SyncDetail { get; private set; } = "";
        public bool HasKeybindConflict => SyncStatus == "Keybind conflict";
        public bool HasCacheOwnership => cacheLock != null;
        public event Action SyncChanged;
        public event Action ProfileLoaded;

        private void Status(string value, string detail = "")
        {
            if (SyncStatus == value && SyncDetail == detail) return;
            SyncStatus = value;
            SyncDetail = detail ?? "";
            SyncChanged?.Invoke();
        }

        private bool AcquireCacheOwnership()
        {
            if (cacheLock != null) return true;
            if (string.IsNullOrEmpty(profilePath)) return false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(profilePath));
                // Different accounts have independent journals. Only one writer may own a user's profile.
                cacheLock = new FileStream(profilePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Status("Cache locked", "Another Small Arena instance owns this account's settings. Close it or set SMALLARENA_SETTINGS_DIR.");
                return false;
            }
        }

        private void ReleaseCacheOwnership()
        {
            if (cacheLock == null) return;
            try { cacheLock.Dispose(); } catch (IOException) { }
            cacheLock = null;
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
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var bytes = System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(value));
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
                else File.Move(temp, path);
            }
            catch
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { }
                throw;
            }
        }

        private void LoadDevice()
        {
            Device device = null;
            FileStream deviceLock = null;
            bool read = false;
            try
            {
                deviceLock = LockDevice();
                device = ReadDevice();
                read = true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Status("Sync failed", "Unable to read local display settings."); }
            hasDevice = device != null || PlayerPrefs.HasKey(prefix + "Width");
            var width = device?.width ?? PlayerPrefs.GetInt(prefix + "Width", 1280);
            Resolution = width == 1920 ? new Vector2Int(1920,1080) : width == 1600 ? new Vector2Int(1600,900) : new Vector2Int(1280,720);
            VSync = device?.vsync ?? Flag("VSync", true);
            Fullscreen = device?.fullscreen ?? Flag("Fullscreen", Screen.fullScreen);
            MusicVolume = device != null && device.hasMusic ? Clamp(device.music, 0f, 1f, DefaultMusicVolume) : Read("Music", DefaultMusicVolume, 0f, 1f);
            deviceBaseline = DeviceSnapshot();
            try
            {
                if (read && device == null)
                    Save(Path.Combine(root, "device.json"), deviceBaseline);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                deviceDirty = true;
                Status("Sync failed", "Unable to write local display settings.");
            }
            finally { deviceLock?.Dispose(); }
        }

        private FileStream LockDevice()
        {
            Directory.CreateDirectory(root);
            return new FileStream(Path.Combine(root, ".cache.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        private Device DeviceSnapshot() => new Device { schemaVersion = 1, width = Resolution.x, fullscreen = Fullscreen,
            vsync = VSync, hasMusic = true, music = MusicVolume };

        private Device ReadDevice() => Load<Device>(Path.Combine(root, "device.json"),
            x => x.schemaVersion == 1 && (x.width == 1280 || x.width == 1600 || x.width == 1920)
                && (!x.hasMusic || (!float.IsNaN(x.music) && !float.IsInfinity(x.music) && x.music >= 0f && x.music <= 1f)));

        private void SaveDevice()
        {
            using (LockDevice())
            {
                var current = DeviceSnapshot();
                var persisted = ReadDevice();
                // Merge only this client's changed device fields under the short write lease.
                var merged = DeviceSnapshot();
                if (persisted != null && deviceBaseline != null)
                {
                    if (current.width == deviceBaseline.width) merged.width = persisted.width;
                    if (current.fullscreen == deviceBaseline.fullscreen) merged.fullscreen = persisted.fullscreen;
                    if (current.vsync == deviceBaseline.vsync) merged.vsync = persisted.vsync;
                    if (current.music == deviceBaseline.music && persisted.hasMusic) merged.music = persisted.music;
                }
                Save(Path.Combine(root, "device.json"), merged);
                deviceBaseline = current;
            }
        }

        private bool SaveLocal()
        {
            try
            {
                if (profile != null && localDirty)
                {
                    if (cacheLock == null) return false;
                    Save(profilePath, profile);
                    localDirty = false;
                    unsavedProfiles.Remove(profile.owner);
                }
                if (deviceDirty)
                {
                    SaveDevice();
                    deviceDirty = false;
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Status("Sync failed", "Unable to write local settings cache. Pending changes stay in memory while this session stays open.");
                return false;
            }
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
        private void KeysChanged()
        {
            if (applying) return;
            if (profile != null && !string.IsNullOrEmpty(profile.conflict))
            {
                profile.conflict = "";
                localDirty = true;
            }
            RecordEdits();
            SaveLocal();
            Schedule();
        }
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
        private async void Schedule(int delayMs = 500)
        {
            debounce?.Cancel();
            using (var timer = debounce = new CancellationTokenSource())
            {
                try { await Task.Delay(delayMs, timer.Token); }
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
            var saved = SaveLocal();
            var retainedUnsaved = false;
            if (profile != null && (!saved || localDirty))
            {
                // Keep dirty edits in memory keyed by immutable UserId; not crash-durable if process exits before disk recovers.
                unsavedProfiles[profile.owner] = profile;
                retainedUnsaved = true;
            }
            ReleaseCacheOwnership();
            profilePath = null;
            auth = null; profile = null; writing = needsRead = localDirty = false; recoveryDelayMs = 2000;
            if (!retainedUnsaved && saved) Status("Sign in to sync");
        }
        // Unity serializes a null inline Document as a zero-version object. Treat only that marker as unconfirmed.
        private static bool Unconfirmed(Document value) => value == null || value.schemaVersion == 0 && value.revision == 0;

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
            if (!AcquireCacheOwnership())
            {
                ApplyAccount(new AccountValues());
                return;
            }
            if (unsavedProfiles.TryGetValue(id, out var buffered))
            {
                profile = buffered;
                localDirty = true;
            }
            else
            {
                try
                {
                    profile = Load<Profile>(profilePath, x => x.schemaVersion == 1 && x.owner == id && x.current?.Valid == true
                        && x.pending >= 0 && x.pending < (1 << 20) && (Unconfirmed(x.confirmed) ? x.pending != 0 :
                            x.confirmed.Valid && (x.current.Differences(x.confirmed.settings) & ~x.pending) == 0));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                { ReleaseCacheOwnership(); ApplyAccount(new AccountValues()); Status("Sync failed", "Unable to read local settings cache."); return; }
            }
            profile = profile ?? new Profile { owner = id };
            if (Unconfirmed(profile.confirmed)) profile.confirmed = null;
            needsRead = profile.confirmed?.revision != session.SettingsRevision || profile.pending != 0;
            ApplyAccount(profile.current);
            if (localDirty) SaveLocal();
            if (needsRead) Retry();
            else if (!string.IsNullOrEmpty(profile.conflict)) Status("Keybind conflict", profile.conflict);
            else Status("Synced");
        }

        public void Retry()
        {
            if (profile == null && auth != null) { Activate(auth); return; }
            if (profile == null || writing) return;
            if (!string.IsNullOrEmpty(profile.conflict) && profile.pending == 0)
            {
                profile.conflict = "";
                localDirty = true;
            }
            if (!SaveLocal()) return;
            if (profile.pending == 0) needsRead = true;
            _ = Sync(profile, lifetime.Token);
        }

        private static string DescribeKeybindConflict(string[] serverKeys, string[] localKeys, int pendingMask)
        {
            var conflicts = new List<string>();
            for (int i = 0; i < ClientKeybindService.Entries.Length; i++)
            {
                if ((pendingMask & (1 << (10 + i))) == 0) continue;
                var localKey = localKeys[i];
                for (int j = 0; j < ClientKeybindService.Entries.Length; j++)
                {
                    if (j == i) continue;
                    var effectiveOther = (pendingMask & (1 << (10 + j))) != 0 ? localKeys[j] : serverKeys[j];
                    if (string.Equals(localKey, effectiveOther, StringComparison.OrdinalIgnoreCase))
                    {
                        conflicts.Add(ClientKeybindService.Entries[i].Label + " vs " + ClientKeybindService.Entries[j].Label + " (" + localKey + ")");
                        break;
                    }
                }
            }
            return conflicts.Count > 0
                ? "Keybind conflict: " + string.Join(", ", conflicts) + ". Server keybinds kept; rebind or retry."
                : "Keybind conflict detected. Server keybinds kept; rebind or retry.";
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
                    if (fetch && owner.confirmed != null && doc.revision < owner.confirmed.revision)
                    {
                        // A replaced/restored database must not silently overwrite a newer valid local snapshot.
                        Status("Sync failed", "Server settings revision is older than the confirmed local revision. Local settings retained; verify the server database path and retry.");
                        return;
                    }
                    var pending = fetch ? owner.pending : owner.pending & owner.current.Differences(sent);
                    var merged = doc.settings.Merge(owner.current, pending);
                    if (!merged.Valid)
                    {
                        // Preserve unrelated valid scalar edits and keep server's coherent keybind group.
                        owner.conflict = DescribeKeybindConflict(doc.settings.keys, owner.current.keys, pending);
                        pending &= ScalarMask;
                        merged = doc.settings.Merge(owner.current, pending);
                    }
                    var changed = owner.current.Differences(merged) != 0;
                    owner.pending = pending; owner.current = merged; owner.confirmed = doc;
                    needsRead = false; localDirty = true; recoveryDelayMs = 2000;
                    if (changed) ApplyAccount(merged);
                    if (!SaveLocal()) return;
                    if (pending == 0)
                    {
                        if (!string.IsNullOrEmpty(owner.conflict)) Status("Keybind conflict", owner.conflict);
                        else Status("Synced");
                        return;
                    }
                    if (debounce != null) { Status("Pending"); return; }
                }
                Status("Sync failed", "Unable to reconcile settings after multiple attempts. Press Retry.");
            }
            catch (Exception ex) when (ex is ClientServiceException || ex is System.Net.Http.HttpRequestException ||
                ex is OperationCanceledException || ex is ArgumentException || ex is InvalidDataException)
            {
                if (!token.IsCancellationRequested && profile == owner)
                {
                    Status("Sync failed", "Settings service unreachable or rejected the update.");
                    var transient = ex is System.Net.Http.HttpRequestException || ex is OperationCanceledException
                        || ex is ClientServiceException failure && (failure.Status == 408 || failure.Status == 429 || failure.Status >= 500);
                    if (transient && debounce == null && (needsRead || owner.pending != 0))
                    {
                        // A service restart need not change the OS reachability status. Retry only unresolved work.
                        Schedule(recoveryDelayMs);
                        recoveryDelayMs = Math.Min(recoveryDelayMs * 2, 30000);
                    }
                }
            }
            finally { if (profile == owner) writing = false; }
        }
    }
}
