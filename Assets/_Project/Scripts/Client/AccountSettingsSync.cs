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
        private const int DeviceWidthBit = 1;
        private const int DeviceFullscreenBit = 2;
        private const int DeviceVSyncBit = 4;
        private const int DeviceMusicBit = 8;
        private const int DeviceAllBits = 15;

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
        private string root, profilePath, lockedOwner;
        private bool hasDevice, deviceDirty, deviceNeedsRead, applying, writing, needsRead, localDirty, disposed;
        private int deviceDirtyMask;
        private Device deviceBaseline;
        private Profile profile;
        private ClientKeybindService keys;
        private AuthSessionCoordinator auth;
        private long generation;
        private CancellationTokenSource lifetime, debounce, deviceRetry;
        private int recoveryDelayMs = 500;
        private int deviceRecoveryDelayMs = 250;
        public string SyncStatus { get; private set; } = "Sign in to sync";
        public string SyncDetail { get; private set; } = "";
        public bool HasKeybindConflict => SyncStatus == "Keybind conflict";
        public bool HasCacheOwnership => cacheLock != null;
        public bool IsAccountCacheLocked => !string.IsNullOrEmpty(lockedOwner) && cacheLock == null;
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
                File.Move(file, file + ".invalid-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            }
            return null;
        }
        private static void Save(string path, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            // Keep temp filenames short so Windows MAX_PATH (260 chars) is never exceeded on deep runner temp roots.
            var temp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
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
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                deviceNeedsRead = true;
                Status("Sync failed", "Unable to read local display settings. Retrying automatically.");
            }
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
                if (read) { deviceNeedsRead = false; deviceRecoveryDelayMs = 250; }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                deviceDirty = true;
                deviceDirtyMask |= DeviceAllBits;
                Status("Sync failed", "Unable to write local display settings. Retrying automatically.");
            }
            finally { deviceLock?.Dispose(); }
            if (deviceNeedsRead || deviceDirty) ScheduleDeviceRecovery();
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

        private void ApplyDeviceFromDisk(Device persisted)
        {
            var changed = false;
            if ((deviceDirtyMask & DeviceWidthBit) == 0)
            {
                var res = persisted.width == 1920 ? new Vector2Int(1920, 1080) : persisted.width == 1600 ? new Vector2Int(1600, 900) : new Vector2Int(1280, 720);
                if (Resolution != res) { Resolution = res; changed = true; }
            }
            if ((deviceDirtyMask & DeviceFullscreenBit) == 0 && Fullscreen != persisted.fullscreen) { Fullscreen = persisted.fullscreen; changed = true; }
            if ((deviceDirtyMask & DeviceVSyncBit) == 0 && VSync != persisted.vsync) { VSync = persisted.vsync; changed = true; }
            if ((deviceDirtyMask & DeviceMusicBit) == 0 && persisted.hasMusic)
            {
                var music = Clamp(persisted.music, 0f, 1f, DefaultMusicVolume);
                if (!Mathf.Approximately(MusicVolume, music)) { MusicVolume = music; changed = true; }
            }
            if (changed)
            {
                if (applyRuntime) ApplyAudioVideo();
                Changed?.Invoke();
            }
        }

        private bool SaveDevice()
        {
            try
            {
                using (LockDevice())
                {
                    var persisted = ReadDevice();
                    if (deviceNeedsRead)
                    {
                        if (persisted != null) ApplyDeviceFromDisk(persisted);
                        deviceNeedsRead = false;
                    }
                    if (deviceDirty || persisted == null)
                    {
                        var current = DeviceSnapshot();
                        // Merge only explicitly modified device fields under the short write lease.
                        var merged = persisted != null ? new Device
                        {
                            schemaVersion = 1,
                            width = (deviceDirtyMask & DeviceWidthBit) != 0 ? current.width : persisted.width,
                            fullscreen = (deviceDirtyMask & DeviceFullscreenBit) != 0 ? current.fullscreen : persisted.fullscreen,
                            vsync = (deviceDirtyMask & DeviceVSyncBit) != 0 ? current.vsync : persisted.vsync,
                            hasMusic = true,
                            music = (deviceDirtyMask & DeviceMusicBit) != 0 || !persisted.hasMusic ? current.music : persisted.music
                        } : current;
                        Save(Path.Combine(root, "device.json"), merged);
                        deviceBaseline = merged;
                        deviceDirty = false;
                        deviceDirtyMask = 0;
                    }
                    else
                    {
                        deviceBaseline = persisted;
                    }
                    deviceRecoveryDelayMs = 250;
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Status("Sync failed", "Unable to access local display settings. Retrying automatically.");
                ScheduleDeviceRecovery();
                return false;
            }
        }

        private async void ScheduleDeviceRecovery()
        {
            if (disposed || deviceRetry != null || (!deviceDirty && !deviceNeedsRead)) return;
            var delay = deviceRecoveryDelayMs;
            deviceRecoveryDelayMs = Math.Min(deviceRecoveryDelayMs * 2, 10000);
            using (var timer = deviceRetry = new CancellationTokenSource())
            {
                try { await Task.Delay(delay, timer.Token); }
                catch (OperationCanceledException) { return; }
                if (deviceRetry != timer) return;
                deviceRetry = null;
                if (disposed || (!deviceDirty && !deviceNeedsRead)) return;
                if (SaveDevice() && profile != null && !localDirty && profile.pending == 0 && !needsRead && SyncStatus == "Sync failed")
                    Status(string.IsNullOrEmpty(profile.conflict) ? "Synced" : "Keybind conflict", profile.conflict);
            }
        }

        private bool SaveAccountLocal()
        {
            if (profile == null || !localDirty) return true;
            if (cacheLock == null) return false;
            try
            {
                Save(profilePath, profile);
                localDirty = false;
                unsavedProfiles.Remove(profile.owner);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Status("Sync failed", "Unable to write local settings cache. Pending changes stay in memory while this session stays open.");
                return false;
            }
        }

        private bool SaveLocal()
        {
            var accountOk = SaveAccountLocal();
            var deviceOk = !deviceDirty && !deviceNeedsRead || SaveDevice();
            return accountOk && deviceOk;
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
            if (applying || IsAccountCacheLocked) return;
            if (profile != null && !string.IsNullOrEmpty(profile.conflict))
            {
                profile.conflict = "";
                localDirty = true;
            }
            RecordEdits();
            if (!SaveAccountLocal()) ScheduleAccountRecovery();
            else Schedule();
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
        private void ScheduleAccountRecovery()
        {
            if (disposed || debounce != null || (profile == null && !IsAccountCacheLocked)) return;
            var delay = recoveryDelayMs;
            recoveryDelayMs = Math.Min(recoveryDelayMs * 2, 30000);
            Schedule(delay);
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
                if (!disposed) Flush();
            }
        }
        internal void Detach()
        {
            debounce?.Cancel(); debounce = null;
            lifetime?.Cancel(); lifetime?.Dispose(); lifetime = null;
            var saved = SaveAccountLocal();
            var retainedUnsaved = false;
            if (profile != null && (!saved || localDirty))
            {
                // Keep dirty edits in memory keyed by immutable UserId; not crash-durable if process exits before disk recovers.
                unsavedProfiles[profile.owner] = profile;
                retainedUnsaved = true;
            }
            ReleaseCacheOwnership();
            profilePath = null; lockedOwner = null;
            auth = null; profile = null; writing = needsRead = localDirty = false; recoveryDelayMs = 500;
            if (!retainedUnsaved && saved) Status("Sign in to sync");
        }
        // Unity serializes a null inline Document as a zero-version object. Treat only that marker as unconfirmed.
        private static bool Unconfirmed(Document value) => value == null || value.schemaVersion == 0 && value.revision == 0;

        internal void ResetLocalSessionValues()
        {
            if (root == null || auth != null || profile != null || IsAccountCacheLocked) return;
            ApplyAccount(new AccountValues());
        }

        public void Activate(AuthSessionCoordinator service)
        {
            var session = service?.Store.Current;
            if (session == null && auth == null) return;
            if (profile != null && auth == service && generation == service?.Store.Generation && session?.UserId == profile.owner) return;
            var id = session?.UserId;
            // Same-user cache contention: attempt reacquisition without detaching or resetting runtime values.
            if (session != null && IsAccountCacheLocked && lockedOwner == id && auth == service && generation == service.Store.Generation)
            {
                if (!AcquireCacheOwnership()) { ScheduleAccountRecovery(); return; }
                lockedOwner = null;
                LoadOwnedProfile(id, session.SettingsRevision);
                return;
            }
            var hadDifferentOwner = (profile != null && profile.owner != id) || (lockedOwner != null && lockedOwner != id);
            Detach();
            if (session == null) { ApplyAccount(new AccountValues()); return; }
            auth = service; generation = service.Store.Generation;
            lifetime = new CancellationTokenSource();
            var safe = BitConverter.ToString(System.Text.Encoding.UTF8.GetBytes(id)).Replace("-", "");
            profilePath = Path.Combine(root, "users", safe + ".json");
            if (!AcquireCacheOwnership())
            {
                lockedOwner = id;
                if (unsavedProfiles.TryGetValue(id, out var kept)) ApplyAccount(kept.current);
                else if (hadDifferentOwner) ApplyAccount(new AccountValues());
                ScheduleAccountRecovery();
                return;
            }
            LoadOwnedProfile(id, session.SettingsRevision);
        }

        private void LoadOwnedProfile(string id, long settingsRevision)
        {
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
                { ReleaseCacheOwnership(); lockedOwner = id; Status("Sync failed", "Unable to read local settings cache. Retrying automatically."); ScheduleAccountRecovery(); return; }
            }
            profile = profile ?? new Profile { owner = id };
            if (Unconfirmed(profile.confirmed)) profile.confirmed = null;
            needsRead = profile.confirmed?.revision != settingsRevision || profile.pending != 0;
            recoveryDelayMs = 500;
            ApplyAccount(profile.current);
            if (localDirty && !SaveAccountLocal()) { ScheduleAccountRecovery(); return; }
            if (needsRead) Retry();
            else if (!string.IsNullOrEmpty(profile.conflict)) Status("Keybind conflict", profile.conflict);
            else Status("Synced");
        }

        public void Retry()
        {
            if (deviceDirty || deviceNeedsRead) SaveDevice();
            if (profile == null && auth != null) { Activate(auth); return; }
            if (profile == null || writing) return;
            if (!string.IsNullOrEmpty(profile.conflict) && profile.pending == 0)
            {
                profile.conflict = "";
                localDirty = true;
            }
            if (!SaveAccountLocal()) { ScheduleAccountRecovery(); return; }
            if (profile.pending == 0 && !needsRead && SyncStatus == "Sync failed" && !string.IsNullOrEmpty(profile.confirmed?.settings?.keys?[0]))
            {
                // Transient local write error recovered after cloud ACK already succeeded.
                recoveryDelayMs = 500;
                if (!string.IsNullOrEmpty(profile.conflict)) Status("Keybind conflict", profile.conflict);
                else Status("Synced");
                return;
            }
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
                    needsRead = false; localDirty = true; recoveryDelayMs = 500;
                    if (changed) ApplyAccount(merged);
                    if (!SaveAccountLocal()) { ScheduleAccountRecovery(); return; }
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
                        ScheduleAccountRecovery();
                }
            }
            finally { if (profile == owner) writing = false; }
        }
    }
}
