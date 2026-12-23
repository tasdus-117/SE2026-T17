#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class ClientAudioSystemTests
    {
        [Test]
        public void MusicVolume_ClampsRejectsNonFinitePersistsLocallyWithoutDirtyingAccountSync()
        {
            var shortId = Guid.NewGuid().ToString("N").Substring(0, 8);
            var prefix = "Au." + shortId + ".";
            var root = Path.Combine(Application.temporaryCachePath, "au-" + shortId);
            var http = new M6AccountSettingsTests.DirectoryStub();
            var store = new ClientAuthSessionStore();
            var auth = new AuthSessionCoordinator(store, http);
            var keys = new ClientKeybindService(prefix);
            var settings = new ClientSettingsService(prefix, false, root, keys);
            try
            {
                Assert.That(settings.MusicVolume, Is.EqualTo(ClientSettingsService.DefaultMusicVolume).Within(0.001f));

                var now = DateTimeOffset.UtcNow;
                store.SetAuthenticatedSession(new AuthenticatedUserSession(new string('m', 43), "melody", "Melody",
                    new string('a', 43), new string('r', 43), now.AddMinutes(15), now.AddHours(1), now.AddHours(8), 0));
                settings.Activate(auth);
                Assert.That(settings.SyncStatus, Is.EqualTo("Synced"), settings.SyncDetail);
                Assert.That(http.Writes, Is.Zero);

                var changeEvents = 0;
                Action onChanged = () => changeEvents++;
                settings.Changed += onChanged;
                try
                {
                    foreach (var bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                        settings.SetFloat(ClientSetting.MusicVolume, bad);
                    Assert.That(changeEvents, Is.Zero);
                    Assert.That(settings.MusicVolume, Is.EqualTo(ClientSettingsService.DefaultMusicVolume).Within(0.001f));

                    settings.SetFloat(ClientSetting.MusicVolume, -2f);
                    Assert.That(settings.MusicVolume, Is.EqualTo(0f).Within(0.001f));
                    settings.SetFloat(ClientSetting.MusicVolume, 4f);
                    Assert.That(settings.MusicVolume, Is.EqualTo(1f).Within(0.001f));
                    settings.SetFloat(ClientSetting.MusicVolume, 0.35f);
                    Assert.That(settings.MusicVolume, Is.EqualTo(0.35f).Within(0.001f));
                }
                finally { settings.Changed -= onChanged; }

                settings.Flush();
                Assert.That(http.Writes, Is.Zero, "MusicVolume must stay device-local and never trigger account PUT.");
                Assert.That(settings.SyncStatus, Is.EqualTo("Synced"), settings.SyncDetail);

                // Account sync payload must never include music volume.
                settings.SetFloat(ClientSetting.FieldOfView, 72f);
                settings.Flush();
                Assert.That(http.Writes, Is.EqualTo(1));
                Assert.That(http.LastPut, Does.Not.Contain("music").And.Not.Contain("hasMusic"));

                // Account reset preserves local MusicVolume; Device reset restores default without syncing account.
                settings.ResetScope(false);
                Assert.That(settings.MusicVolume, Is.EqualTo(0.35f).Within(0.001f));
                settings.Dispose();

                // Reloading from device.json restores 0.35f.
                settings = new ClientSettingsService(prefix, false, root, keys);
                Assert.That(settings.MusicVolume, Is.EqualTo(0.35f).Within(0.001f));

                settings.ResetScope(true);
                Assert.That(settings.MusicVolume, Is.EqualTo(ClientSettingsService.DefaultMusicVolume).Within(0.001f));
                settings.Dispose();

                // Backward-compatible load of legacy device.json without music fields must default to 0.7f, not 0f.
                File.WriteAllText(Path.Combine(root, "device.json"),
                    "{\"schemaVersion\":1,\"width\":1600,\"fullscreen\":false,\"vsync\":true}");
                settings = new ClientSettingsService(prefix, false, root, keys);
                Assert.That(settings.Resolution.x, Is.EqualTo(1600));
                Assert.That(settings.MusicVolume, Is.EqualTo(ClientSettingsService.DefaultMusicVolume).Within(0.001f));
            }
            finally
            {
                settings.Dispose();
                keys.Dispose();
                store.Clear();
                foreach (var key in new[] { "Fov", "Sensitivity", "Master", "Sfx", "Ui", "Music", "SprintFx", "Nameplates", "InvertY", "VSync", "ShowFps", "ShowPing", "Fullscreen", "Width", "Keybinds" })
                    PlayerPrefs.DeleteKey(prefix + key);
                PlayerPrefs.Save();
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }

            // PlayerPrefs-only fallback path.
            var prefsPrefix = "AudioTests.Prefs." + Guid.NewGuid().ToString("N") + ".";
            var prefKeys = new[] { "Fov", "Sensitivity", "Master", "Sfx", "Ui", "Music", "SprintFx", "Nameplates", "InvertY", "VSync", "ShowFps", "ShowPing", "Fullscreen", "Width" };
            try
            {
                using (var prefs = new ClientSettingsService(prefsPrefix))
                {
                    Assert.That(prefs.MusicVolume, Is.EqualTo(ClientSettingsService.DefaultMusicVolume).Within(0.001f));
                    prefs.SetFloat(ClientSetting.MusicVolume, float.NaN);
                    prefs.SetFloat(ClientSetting.MusicVolume, 0.42f);
                    prefs.Flush();
                }
                using (var reloaded = new ClientSettingsService(prefsPrefix))
                {
                    Assert.That(reloaded.MusicVolume, Is.EqualTo(0.42f).Within(0.001f));
                    reloaded.ResetDefaults();
                    Assert.That(reloaded.MusicVolume, Is.EqualTo(ClientSettingsService.DefaultMusicVolume).Within(0.001f));
                }
            }
            finally
            {
                foreach (var key in prefKeys) PlayerPrefs.DeleteKey(prefsPrefix + key);
                PlayerPrefs.Save();
            }
        }

        [Test]
        public void ClientAudioChannel_ScalesMusicSfxUiChannelsAndSupportsDynamicAuthoredVolume()
        {
            var prefix = "AudioTests.Channel." + Guid.NewGuid().ToString("N") + ".";
            var owner = new GameObject("AudioChannelTestSource");
            owner.SetActive(false);
            var source = owner.AddComponent<AudioSource>();
            source.volume = 0.8f;
            var channel = owner.AddComponent<ClientAudioChannel>();
            using (var settings = new ClientSettingsService(prefix))
            {
                try
                {
                    channel.Bind(settings, AudioChannelKind.Music);
                    owner.SetActive(true);
                    Assert.That(channel.Channel, Is.EqualTo(AudioChannelKind.Music));
                    settings.SetFloat(ClientSetting.MusicVolume, 0.5f);
                    Assert.That(source.volume, Is.EqualTo(0.4f).Within(0.001f));

                    // Dynamic crossfade/ducking authored volume updates live and rejects non-finite values.
                    channel.SetAuthoredVolume(0.5f);
                    Assert.That(source.volume, Is.EqualTo(0.25f).Within(0.001f));
                    channel.SetAuthoredVolume(float.NaN);
                    Assert.That(source.volume, Is.EqualTo(0.25f).Within(0.001f));
                    settings.SetFloat(ClientSetting.MusicVolume, 0.8f);
                    Assert.That(source.volume, Is.EqualTo(0.4f).Within(0.001f));

                    // Backward-compatible bool overload switches between SFX and UI channels.
                    channel.SetAuthoredVolume(1f);
                    channel.Bind(settings, false);
                    settings.SetFloat(ClientSetting.SfxVolume, 0.6f);
                    Assert.That(source.volume, Is.EqualTo(0.6f).Within(0.001f));

                    channel.Bind(settings, true);
                    settings.SetFloat(ClientSetting.UiVolume, 0.3f);
                    Assert.That(source.volume, Is.EqualTo(0.3f).Within(0.001f));

                    owner.SetActive(false);
                    Assert.That(source.volume, Is.EqualTo(1f).Within(0.001f));
                    settings.SetFloat(ClientSetting.UiVolume, 0.1f);
                    Assert.That(source.volume, Is.EqualTo(1f).Within(0.001f));
                }
                finally
                {
                    Object.DestroyImmediate(owner);
                    foreach (var key in new[] { "Fov", "Sensitivity", "Master", "Sfx", "Ui", "Music", "SprintFx", "Nameplates", "InvertY", "VSync", "ShowFps", "ShowPing", "Fullscreen", "Width" })
                        PlayerPrefs.DeleteKey(prefix + key);
                    PlayerPrefs.Save();
                }
            }
        }

        [Test]
        public void ClientAudioController_ResolvesBgmTracksDuckingTensionAndAttackCues()
        {
            Assert.That(ClientAudioController.ResolveBgmTrack("AuthMenu", false, false, 0, 5), Is.EqualTo(BgmTrack.Menu));
            Assert.That(ClientAudioController.ResolveBgmTrack("MainMenu", false, false, 0, 5), Is.EqualTo(BgmTrack.Menu));
            Assert.That(ClientAudioController.ResolveBgmTrack("MainMenu", true, false, 0, 5), Is.EqualTo(BgmTrack.Lobby));
            Assert.That(ClientAudioController.ResolveBgmTrack("Arena_MVP", false, false, 0, 5), Is.EqualTo(BgmTrack.ArenaMain));
            for (var stage = 0; stage < 4; stage++)
                Assert.That(ClientAudioController.ResolveBgmTrack("Arena_MVP", false, true, stage, 5), Is.EqualTo(BgmTrack.ArenaMain));
            Assert.That(ClientAudioController.ResolveBgmTrack("Arena_MVP", false, true, 4, 5), Is.EqualTo(BgmTrack.ArenaFinale));
            Assert.That(ClientAudioController.ResolveBgmTrack("Bootstrap", false, false, 0, 5), Is.EqualTo(BgmTrack.None));

            Assert.That(ClientAudioController.ResolveDuckMultiplier(false, false), Is.EqualTo(1f).Within(0.001f));
            Assert.That(ClientAudioController.ResolveDuckMultiplier(true, false), Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(ClientAudioController.ResolveDuckMultiplier(false, true), Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(ClientAudioController.ResolveDuckMultiplier(true, true), Is.EqualTo(0.5f).Within(0.001f));

            Assert.That(ClientAudioController.ResolveTensionPitch(MatchLifecyclePhase.InProgress, 10.0), Is.EqualTo(1.06f).Within(0.001f));
            Assert.That(ClientAudioController.ResolveTensionPitch(MatchLifecyclePhase.InProgress, 3.2), Is.EqualTo(1.06f).Within(0.001f));
            Assert.That(ClientAudioController.ResolveTensionPitch(MatchLifecyclePhase.InProgress, 10.1), Is.EqualTo(1f).Within(0.001f));
            Assert.That(ClientAudioController.ResolveTensionPitch(MatchLifecyclePhase.InProgress, 0.0), Is.EqualTo(1f).Within(0.001f));
            Assert.That(ClientAudioController.ResolveTensionPitch(MatchLifecyclePhase.Countdown, 3.0), Is.EqualTo(1f).Within(0.001f));
            Assert.That(ClientAudioController.ResolveTensionPitch(MatchLifecyclePhase.Ended, 5.0), Is.EqualTo(1f).Within(0.001f));

            Assert.That(ClientAudioController.ResolveAttackCue(new AttackExecutedEvent { Kind = WeaponKind.Unarmed }), Is.EqualTo(AudioCue.Slap));
            Assert.That(ClientAudioController.ResolveAttackCue(new AttackExecutedEvent { Kind = WeaponKind.Slipper, IsThrow = true }), Is.EqualTo(AudioCue.SlipperThrow));
            Assert.That(ClientAudioController.ResolveAttackCue(new AttackExecutedEvent { Kind = WeaponKind.Broom }), Is.EqualTo(AudioCue.BroomSwing));
            Assert.That(ClientAudioController.ResolveAttackCue(new AttackExecutedEvent { Kind = WeaponKind.FishGun, Weapon = WeaponMode.Ranged }), Is.EqualTo(AudioCue.FishGunShot));

            Assert.That(ClientAudioController.BgmMaxGain, Is.EqualTo(0.65f));
            Assert.That(ClientAudioController.ResolveImpactCue(new AttackExecutedEvent { Kind = WeaponKind.Unarmed }), Is.EqualTo(AudioCue.SlapHit));
            Assert.That(ClientAudioController.ResolveImpactCue(new AttackExecutedEvent { Kind = WeaponKind.Slipper }), Is.EqualTo(AudioCue.SlipperHit));
            Assert.That(ClientAudioController.ResolveImpactCue(new AttackExecutedEvent { Kind = WeaponKind.Broom, HitZone = HitZone.Butt, IsThrow = true }), Is.EqualTo(AudioCue.SlipperHit));
            Assert.That(ClientAudioController.ResolveImpactCue(new AttackExecutedEvent { Kind = WeaponKind.Broom, HitZone = HitZone.Butt }), Is.EqualTo(AudioCue.BroomButtHit));
            Assert.That(ClientAudioController.ResolveImpactCue(new AttackExecutedEvent { Kind = WeaponKind.Broom, HitZone = HitZone.Body }), Is.EqualTo(AudioCue.Hit));
            Assert.That(ClientAudioController.ResolveImpactCue(new AttackExecutedEvent { Kind = WeaponKind.FishGun }), Is.EqualTo(AudioCue.Hit));

#if !UNITY_SERVER
            VerifyCappedVoidFallFeedCursor();
            VerifyOfflineCombatDedupReset();
            VerifyFallbackAudioListenerToggle();
            VerifyOfflineBotCombatAudioAndCleanup();
            VerifyDynamicUiClickAudioRegistration();
#endif
        }

        private sealed class FakeMatchHudState : IMatchHudState
        {
            public string SessionId { get; set; } = "session-1";
            public MatchLifecyclePhase Phase { get; set; } = MatchLifecyclePhase.InProgress;
            public ulong StateRevision => 1;
            public int StageIndex { get; set; }
            public int StageCount => MatchStageRules.TotalStages;
            public MatchStageDefinition CurrentStage => MatchStageRules.ForStage(StageIndex);
            public string StageName => CurrentStage.Name;
            public string StageSubtitle => CurrentStage.Subtitle;
            public int ActiveIslandIndex => StageIndex;
            public double DisplayClock { get; set; } = 30.0;
            public double CountdownRemaining => 0.0;
            public double PrepElapsedSeconds => 0.0;
            public double PostMatchRemaining => 0.0;
            public string WinnerParticipantId => "";
            public IReadOnlyList<MatchScoreEntry> Scores { get; } = Array.Empty<MatchScoreEntry>();
            public List<MatchKillFeedEntry> FeedEntries { get; } = new List<MatchKillFeedEntry>(5);
            public IReadOnlyList<MatchKillFeedEntry> Feed => FeedEntries;
            public double FeedClockNow { get; set; } = 10.0;
            public bool IsOfflineMatch => true;
            public bool IsLocalBound => true;
            public string LocalParticipantId => "local";
            public ParticipantLifeState LocalLifeState => ParticipantLifeState.Alive;
            public double LocalRespawnRemainingSeconds => 0.0;
            public string DisplayNameFor(int slotIndex) => "P" + slotIndex;
            public void RequestReplay() { }

            public void PublishCapped(MatchKillFeedEntry entry)
            {
                if (FeedEntries.Count == 5) FeedEntries.RemoveAt(0);
                FeedEntries.Add(entry);
            }
        }

        private sealed class FakeCombatSource : ICombatPresentationSource
        {
            public bool CanPresentCombat => true;
            public WeaponMode EquippedWeapon => WeaponMode.Melee;
            public WeaponKind EquippedKind => WeaponKind.Unarmed;
            public bool HasEquippedWeapon => false;
            public int RemainingUses => 0;
            public int MaximumUses => 0;
            public double CooldownRemaining => 0.0;
            public int StageIndex => 0;
            public bool AttackPoseActive => false;
            public event Action<AttackExecutedEvent> AttackExecuted;
            public event Action<AttackExecutedEvent> ImpactConfirmed;

            public void EmitAttack(AttackExecutedEvent attack) => AttackExecuted?.Invoke(attack);
            public void EmitImpact(AttackExecutedEvent impact) => ImpactConfirmed?.Invoke(impact);
        }

        private sealed class FakeBotCombatBehaviour : MonoBehaviour, ICombatPresentationSource
        {
            public bool CanPresentCombat => true;
            public WeaponMode EquippedWeapon { get; set; } = WeaponMode.Melee;
            public WeaponKind EquippedKind { get; set; } = WeaponKind.Unarmed;
            public bool HasEquippedWeapon { get; set; }
            public int RemainingUses => HasEquippedWeapon ? 12 : 0;
            public int MaximumUses => HasEquippedWeapon ? 12 : 0;
            public double CooldownRemaining => 0.0;
            public int StageIndex => 0;
            public bool AttackPoseActive => false;
            public event Action<AttackExecutedEvent> AttackExecuted;
            public event Action<AttackExecutedEvent> ImpactConfirmed;

            public int AttackSubscriberCount => AttackExecuted != null ? AttackExecuted.GetInvocationList().Length : 0;
            public int ImpactSubscriberCount => ImpactConfirmed != null ? ImpactConfirmed.GetInvocationList().Length : 0;
            public void EmitAttack(AttackExecutedEvent attack) => AttackExecuted?.Invoke(attack);
            public void EmitImpact(AttackExecutedEvent impact) => ImpactConfirmed?.Invoke(impact);
        }

#if !UNITY_SERVER
        private static void VerifyDynamicUiClickAudioRegistration()
        {
            // Safe no-op when no controller instance exists.
            Assert.DoesNotThrow(() => ClientAudioController.RegisterButton(null));
            Assert.DoesNotThrow(() => ClientAudioController.RegisterDocument(null));

            var host = new GameObject("ClientAudioDynamicUiTest");
            GameObject extraButtonHost = null;
            var docHost = new GameObject("LazyUiDocHost");
            var panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            var played = new List<AudioCue>();
            try
            {
                ConfirmDialogView.DismissActive();
                var controller = host.AddComponent<ClientAudioController>();
                controller.CuePlayed += played.Add;
                // Complete initial deferred HookUiClicks before any dynamic UI is created.
                controller.SendMessage("Update");
                var baseButtons = controller.HookedButtonCount;
                var baseDocs = controller.HookedDocumentCount;

                // Open ConfirmDialogView AFTER initial HookUiClicks: both Confirm & Cancel must register automatically.
                var dialog = ConfirmDialogView.Show("LEAVE MATCH", "Confirm leave?", "LEAVE", "CANCEL", () => { });
                Assert.That(dialog, Is.Not.Null);
                var dialog1Obj = dialog.gameObject;
                Assert.That(controller.HookedButtonCount, Is.EqualTo(baseButtons + 2));

                // Re-registering the same button must be idempotent and never double-subscribe.
                ClientAudioController.RegisterButton(dialog.ConfirmButton);
                Assert.That(controller.HookedButtonCount, Is.EqualTo(baseButtons + 2));

                dialog.ConfirmButton.onClick.Invoke();
                Assert.That(played.FindAll(c => c == AudioCue.UiClick).Count, Is.EqualTo(1));

                // Verify CancelButton on a fresh dialog also fires AudioCue.UiClick cleanly.
                ConfirmDialogView.DismissActive();
                if (dialog1Obj != null) Object.DestroyImmediate(dialog1Obj);
                controller.SendMessage("ClearRecentEvents");
                var dialog2 = ConfirmDialogView.Show("LOG OUT", "Confirm logout?", "LOG OUT", "CANCEL", () => { });
                Assert.That(dialog2, Is.Not.Null);
                var dialog2Obj = dialog2.gameObject;
                dialog2.CancelButton.onClick.Invoke();
                Assert.That(played.FindAll(c => c == AudioCue.UiClick).Count, Is.EqualTo(2));

                // Destroy dialog immediately, then register a new dynamic button to verify destroyed entries are pruned.
                ConfirmDialogView.DismissActive();
                if (dialog2Obj != null) Object.DestroyImmediate(dialog2Obj);
                extraButtonHost = new GameObject("DynamicTempButton", typeof(RectTransform), typeof(UnityEngine.UI.Button));
                var extraButton = extraButtonHost.GetComponent<UnityEngine.UI.Button>();
                ClientAudioController.RegisterButton(extraButton);
                ClientAudioController.RegisterButton(extraButton);
                Assert.That(controller.HookedButtonCount, Is.EqualTo(baseButtons + 1));

                // Lazily created UIDocument registers idempotently and unregisters without leaks.
                var doc = docHost.AddComponent<UIDocument>();
                doc.panelSettings = panelSettings;
                ClientAudioController.RegisterDocument(doc);
                Assert.That(controller.HookedDocumentCount, Is.EqualTo(baseDocs + 1));
                ClientAudioController.RegisterDocument(doc);
                Assert.That(controller.HookedDocumentCount, Is.EqualTo(baseDocs + 1));
                ClientAudioController.UnregisterDocument(doc);
                Assert.That(controller.HookedDocumentCount, Is.EqualTo(baseDocs));

                // Disabling controller clears all tracked UI hooks cleanly.
                controller.enabled = false;
                Assert.That(controller.HookedButtonCount, Is.Zero);
                Assert.That(controller.HookedDocumentCount, Is.Zero);
            }
            finally
            {
                ConfirmDialogView.DismissActive();
                Object.DestroyImmediate(host);
                if (extraButtonHost != null) Object.DestroyImmediate(extraButtonHost);
                Object.DestroyImmediate(docHost);
                Object.DestroyImmediate(panelSettings);
            }
        }

        private static void VerifyFallbackAudioListenerToggle()
        {
            // Temporarily disable any pre-existing test-scene listeners to isolate the AuthMenu case.
            var existingListeners = Object.FindObjectsByType<AudioListener>();
            var disabledExisting = new List<AudioListener>();
            var host = new GameObject("ClientAudioListenerTest");
            var sceneListenerHost = new GameObject("SceneCameraListener");
            try
            {
                for (var i = 0; i < existingListeners.Length; i++)
                {
                    if (existingListeners[i] != null && existingListeners[i].enabled)
                    {
                        existingListeners[i].enabled = false;
                        disabledExisting.Add(existingListeners[i]);
                    }
                }

                var controller = host.AddComponent<ClientAudioController>();
                controller.SyncFallbackAudioListener();
                Assert.That(controller.FallbackAudioListenerEnabled, Is.True, "Fallback AudioListener must enable when scene has none (AuthMenu).");
                Assert.That(CountActiveListeners(), Is.EqualTo(1));

                // Adding an active scene AudioListener (MainMenu / Arena_MVP) must disable fallback so count stays 1.
                var sceneListener = sceneListenerHost.AddComponent<AudioListener>();
                controller.SyncFallbackAudioListener();
                Assert.That(controller.FallbackAudioListenerEnabled, Is.False, "Fallback AudioListener must disable when scene provides one.");
                Assert.That(CountActiveListeners(), Is.EqualTo(1));

                // Removing scene listener (returning to AuthMenu) re-enables fallback cleanly.
                sceneListener.enabled = false;
                controller.SyncFallbackAudioListener();
                Assert.That(controller.FallbackAudioListenerEnabled, Is.True);
                Assert.That(CountActiveListeners(), Is.EqualTo(1));

                // Disabling controller disables fallback listener cleanly.
                controller.enabled = false;
                Assert.That(controller.FallbackAudioListenerEnabled, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(sceneListenerHost);
                for (var i = 0; i < disabledExisting.Count; i++)
                    if (disabledExisting[i] != null) disabledExisting[i].enabled = true;
            }
        }

        private static int CountActiveListeners()
        {
            var all = Object.FindObjectsByType<AudioListener>();
            var active = 0;
            for (var i = 0; i < all.Length; i++)
                if (all[i] != null && all[i].isActiveAndEnabled) active++;
            return active;
        }

        private static void VerifyOfflineBotCombatAudioAndCleanup()
        {
            var host = new GameObject("ClientAudioOfflineBotsTest");
            var bot1Host = new GameObject("OfflineBot1");
            var bot2Host = new GameObject("OfflineBot2");
            var hud = new FakeMatchHudState { SessionId = "bots-s1", FeedClockNow = 10.0 };
            var played = new List<AudioCue>();
            try
            {
                var controller = host.AddComponent<ClientAudioController>();
                controller.CuePlayed += played.Add;

                var playerCombat = new FakeCombatSource();
                var bot1 = bot1Host.AddComponent<FakeBotCombatBehaviour>();
                controller.BindCombatSource(playerCombat);
                MatchHudRegistry.RegisterOffline(hud);

                // Late-cloned bot (slots 2-3) added right before/around OfflineChanged refresh.
                var bot2 = bot2Host.AddComponent<FakeBotCombatBehaviour>();
                MatchHudRegistry.RegisterOffline(hud);

                Assert.That(bot1.AttackSubscriberCount, Is.EqualTo(1), "Bot 1 must be subscribed exactly once.");
                Assert.That(bot2.AttackSubscriberCount, Is.EqualTo(1), "Late-added Bot 2 must be subscribed exactly once.");

                // All three emit ShooterNetId == 0, Sequence == 1: none may suppress another.
                var slap = new AttackExecutedEvent { ShooterNetId = 0, Sequence = 1, Kind = WeaponKind.Unarmed };
                var broom = new AttackExecutedEvent { ShooterNetId = 0, Sequence = 1, Kind = WeaponKind.Broom };
                var shot = new AttackExecutedEvent { ShooterNetId = 0, Sequence = 1, Kind = WeaponKind.FishGun, Weapon = WeaponMode.Ranged };
                var hit = new AttackExecutedEvent { ShooterNetId = 0, Sequence = 1, Kind = WeaponKind.Unarmed, Outcome = HitOutcome.Normal };

                playerCombat.EmitAttack(slap);
                bot1.EmitAttack(broom);
                bot2.EmitAttack(shot);
                bot1.EmitAttack(broom); // duplicate from same bot must still deduplicate

                Assert.That(played.FindAll(c => c == AudioCue.Slap).Count, Is.EqualTo(1));
                Assert.That(played.FindAll(c => c == AudioCue.BroomSwing).Count, Is.EqualTo(1));
                Assert.That(played.FindAll(c => c == AudioCue.FishGunShot).Count, Is.EqualTo(1));

                played.Clear();
                broom.Outcome = HitOutcome.Buffed;
                broom.HitZone = HitZone.Butt;
                shot.Outcome = HitOutcome.Elimination;
                playerCombat.EmitImpact(hit);
                bot1.EmitImpact(broom);
                bot2.EmitImpact(shot);
                bot2.EmitImpact(shot);
                CollectionAssert.AreEqual(new[] { AudioCue.SlapHit, AudioCue.Hurt, AudioCue.BroomButtHit, AudioCue.Hit }, played);

                // Keep the frame clock fixed and check both sides of the global hurt cooldown.
                var lastHurt = typeof(ClientAudioController).GetField("lastHurtAt",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                played.Clear();
                lastHurt.SetValue(controller, Time.unscaledTimeAsDouble - 0.119);
                hit.IsThrow = true;
                hit.ShooterNetId = 42;
                controller.SendMessage("OnNetworkImpactObserved", hit);
                CollectionAssert.AreEqual(new[] { AudioCue.SlipperHit }, played);

                lastHurt.SetValue(controller, Time.unscaledTimeAsDouble - 0.121);
                hit.Sequence++;
                hit.Outcome = HitOutcome.BlockedByObstacle;
                playerCombat.EmitImpact(hit);
                hit.Outcome = HitOutcome.Normal;
                playerCombat.EmitImpact(hit);
                CollectionAssert.AreEqual(new[] { AudioCue.SlipperHit, AudioCue.SlipperHit, AudioCue.Hurt }, played);

                // Bot equipping a weapon must NEVER trigger local Pickup SFX.
                bot1.HasEquippedWeapon = true;
                bot1.EquippedKind = WeaponKind.Broom;
                controller.SendMessage("Update");
                Assert.That(played.FindAll(c => c == AudioCue.Pickup).Count, Is.EqualTo(0));

                // Teardown unsubscribes all bot delegates cleanly.
                controller.enabled = false;
                Assert.That(bot1.AttackSubscriberCount, Is.EqualTo(0));
                Assert.That(bot1.ImpactSubscriberCount, Is.EqualTo(0));
                Assert.That(bot2.AttackSubscriberCount, Is.EqualTo(0));
                Assert.That(bot2.ImpactSubscriberCount, Is.EqualTo(0));
            }
            finally
            {
                MatchHudRegistry.UnregisterOffline(hud);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(bot1Host);
                Object.DestroyImmediate(bot2Host);
            }
        }

        private static void VerifyCappedVoidFallFeedCursor()
        {
            var host = new GameObject("ClientAudioFallFeedTest");
            var hud = new FakeMatchHudState { SessionId = "fall-s1", FeedClockNow = 10.0 };
            var played = new List<AudioCue>();
            try
            {
                var controller = host.AddComponent<ClientAudioController>();
                controller.CuePlayed += played.Add;
                MatchHudRegistry.RegisterOffline(hud);

                // Mid-match join with existing entries seeds cursor without replaying historical falls.
                hud.PublishCapped(new MatchKillFeedEntry { AttackerId = "", VictimId = "v0", ServerTime = 9.5 });
                hud.PublishCapped(new MatchKillFeedEntry { AttackerId = "a1", VictimId = "v1", ServerTime = 9.7 });
                controller.SendMessage("Update");
                Assert.That(played.FindAll(c => c == AudioCue.FallKo).Count, Is.EqualTo(0));

                // Fill capped feed to 5 with regular kills.
                hud.PublishCapped(new MatchKillFeedEntry { AttackerId = "a1", VictimId = "v2", ServerTime = 9.8 });
                hud.PublishCapped(new MatchKillFeedEntry { AttackerId = "a1", VictimId = "v3", ServerTime = 9.9 });
                hud.PublishCapped(new MatchKillFeedEntry { AttackerId = "a1", VictimId = "v4", ServerTime = 9.95 });
                controller.SendMessage("Update");
                Assert.That(played.FindAll(c => c == AudioCue.FallKo).Count, Is.EqualTo(0));

                // 6th elimination rolls the 5-entry cap; a fresh void fall MUST still fire FallKo.
                hud.PublishCapped(new MatchKillFeedEntry { AttackerId = "", VictimId = "v5", ServerTime = 10.0 });
                Assert.That(hud.Feed.Count, Is.EqualTo(5));
                controller.SendMessage("Update");
                Assert.That(played.FindAll(c => c == AudioCue.FallKo).Count, Is.EqualTo(1));

                // Unchanged 5-entry feed must not re-trigger.
                controller.SendMessage("Update");
                Assert.That(played.FindAll(c => c == AudioCue.FallKo).Count, Is.EqualTo(1));

                // Same-tick fall on a subsequent update with a distinct VictimId still triggers.
                hud.PublishCapped(new MatchKillFeedEntry { AttackerId = "", VictimId = "v6", ServerTime = 10.0 });
                controller.SendMessage("Update");
                Assert.That(played.FindAll(c => c == AudioCue.FallKo).Count, Is.EqualTo(2));

                // Multiple same-tick falls in one update trigger once cleanly and advance cursor to last entry.
                hud.PublishCapped(new MatchKillFeedEntry { AttackerId = "", VictimId = "v7", ServerTime = 10.0 });
                hud.PublishCapped(new MatchKillFeedEntry { AttackerId = "", VictimId = "v8", ServerTime = 10.0 });
                controller.SendMessage("Update");
                Assert.That(played.FindAll(c => c == AudioCue.FallKo).Count, Is.EqualTo(3));
                controller.SendMessage("Update");
                Assert.That(played.FindAll(c => c == AudioCue.FallKo).Count, Is.EqualTo(3));

                // Full 5-entry burst rotation pushing the prior cursor completely off the feed.
                hud.FeedClockNow = 12.0;
                for (var i = 0; i < 4; i++)
                    hud.PublishCapped(new MatchKillFeedEntry { AttackerId = "a2", VictimId = "burst" + i, ServerTime = 11.8 });
                hud.PublishCapped(new MatchKillFeedEntry { AttackerId = "", VictimId = "burstFall", ServerTime = 11.9 });
                controller.SendMessage("Update");
                Assert.That(played.FindAll(c => c == AudioCue.FallKo).Count, Is.EqualTo(4));

                // New session starting empty, followed by its first void fall.
                hud.SessionId = "fall-s2";
                hud.FeedEntries.Clear();
                hud.FeedClockNow = 20.0;
                controller.SendMessage("Update");
                hud.PublishCapped(new MatchKillFeedEntry { AttackerId = "", VictimId = "vNew", ServerTime = 20.0 });
                controller.SendMessage("Update");
                Assert.That(played.FindAll(c => c == AudioCue.FallKo).Count, Is.EqualTo(5));
            }
            finally
            {
                MatchHudRegistry.UnregisterOffline(hud);
                Object.DestroyImmediate(host);
            }
        }

        private static void VerifyOfflineCombatDedupReset()
        {
            var host = new GameObject("ClientAudioDedupResetTest");
            var hud = new FakeMatchHudState { SessionId = "dedup-s1", FeedClockNow = 10.0 };
            var played = new List<AudioCue>();
            try
            {
                var controller = host.AddComponent<ClientAudioController>();
                controller.CuePlayed += played.Add;
                MatchHudRegistry.RegisterOffline(hud);
                controller.SendMessage("Update");

                var combat1 = new FakeCombatSource();
                var combat2 = new FakeCombatSource();
                var offlineAttack = new AttackExecutedEvent { ShooterNetId = 0, Sequence = 1, Kind = WeaponKind.Unarmed };
                var offlineImpact = new AttackExecutedEvent { ShooterNetId = 0, Sequence = 1, Kind = WeaponKind.Unarmed, Outcome = HitOutcome.Normal };

                controller.BindCombatSource(combat1);
                combat1.EmitAttack(offlineAttack);
                combat1.EmitAttack(offlineAttack);
                combat1.EmitImpact(offlineImpact);
                combat1.EmitImpact(offlineImpact);
                Assert.That(played.FindAll(c => c == AudioCue.Slap).Count, Is.EqualTo(1));
                Assert.That(played.FindAll(c => c == AudioCue.SlapHit).Count, Is.EqualTo(1));
                Assert.That(played.FindAll(c => c == AudioCue.Hurt).Count, Is.EqualTo(1));

                // Rebinding a new offline combat source must clear dedup cache so Sequence 1 plays again.
                controller.BindCombatSource(combat2);
                combat2.EmitAttack(offlineAttack);
                combat2.EmitImpact(offlineImpact);
                Assert.That(played.FindAll(c => c == AudioCue.Slap).Count, Is.EqualTo(2));
                Assert.That(played.FindAll(c => c == AudioCue.SlapHit).Count, Is.EqualTo(2));
                Assert.That(played.FindAll(c => c == AudioCue.Hurt).Count, Is.EqualTo(2));

                // Session change during match polling resets dedup cache even with the same combat source.
                hud.SessionId = "dedup-s2";
                controller.SendMessage("Update");
                combat2.EmitAttack(offlineAttack);
                combat2.EmitImpact(offlineImpact);
                Assert.That(played.FindAll(c => c == AudioCue.Slap).Count, Is.EqualTo(3));
                Assert.That(played.FindAll(c => c == AudioCue.SlapHit).Count, Is.EqualTo(3));
                Assert.That(played.FindAll(c => c == AudioCue.Hurt).Count, Is.EqualTo(3));

                // Scene rebind clears dedup cache.
                controller.SendMessage("BindScene", SceneManager.GetActiveScene());
                controller.BindCombatSource(combat2);
                combat2.EmitAttack(offlineAttack);
                combat2.EmitImpact(offlineImpact);
                Assert.That(played.FindAll(c => c == AudioCue.Slap).Count, Is.EqualTo(4));
                Assert.That(played.FindAll(c => c == AudioCue.SlapHit).Count, Is.EqualTo(4));
                Assert.That(played.FindAll(c => c == AudioCue.Hurt).Count, Is.EqualTo(4));

                // Disable/enable cycle clears dedup cache.
                controller.enabled = false;
                controller.enabled = true;
                controller.BindCombatSource(combat2);
                combat2.EmitAttack(offlineAttack);
                combat2.EmitImpact(offlineImpact);
                Assert.That(played.FindAll(c => c == AudioCue.Slap).Count, Is.EqualTo(5));
                Assert.That(played.FindAll(c => c == AudioCue.SlapHit).Count, Is.EqualTo(5));
                Assert.That(played.FindAll(c => c == AudioCue.Hurt).Count, Is.EqualTo(5));
            }
            finally
            {
                MatchHudRegistry.UnregisterOffline(hud);
                Object.DestroyImmediate(host);
            }
        }
#endif

        [Test]
        public void ClientAudioController_HeadlessAndDedicatedGuard_IsNoOp()
        {
            Assert.That(ClientAudioController.CanRunRuntimeAudio(true, GraphicsDeviceType.Direct3D11, false), Is.False);
            Assert.That(ClientAudioController.CanRunRuntimeAudio(false, GraphicsDeviceType.Null, false), Is.False);
            Assert.That(ClientAudioController.CanRunRuntimeAudio(false, GraphicsDeviceType.Direct3D11, true), Is.False);
#if UNITY_SERVER
            Assert.That(ClientAudioController.CanRunRuntimeAudio(false, GraphicsDeviceType.Direct3D11, false), Is.False);
#else
            Assert.That(ClientAudioController.CanRunRuntimeAudio(false, GraphicsDeviceType.Direct3D11, false), Is.True);
#endif
            if (!ClientAccountRuntime.CanCreateAccountView)
                Assert.That(ClientAudioController.Instance, Is.Null, "Audio controller must never instantiate in headless/batchmode.");

            Assert.DoesNotThrow(() => ClientAudioController.PlayUiClick());
            Assert.DoesNotThrow(() => ClientAudioController.PlayCue(AudioCue.Victory));
        }

        [Test]
        public void AudioResources_AllRequiredBgmStingersAndSfxClipsLoadCleanly()
        {
            foreach (var track in new[] { BgmTrack.Menu, BgmTrack.Lobby, BgmTrack.ArenaMain, BgmTrack.ArenaFinale })
            {
                var path = ClientAudioController.ResourcePathFor(track);
                var clip = Resources.Load<AudioClip>(path);
                Assert.That(clip, Is.Not.Null, "Missing BGM AudioClip at Resources/" + path);
                Assert.That(clip.length, Is.GreaterThan(0.5f), "Unexpectedly short BGM clip: " + path);
            }
            foreach (AudioCue cue in Enum.GetValues(typeof(AudioCue)))
            {
                var path = ClientAudioController.ResourcePathFor(cue);
                var clip = Resources.Load<AudioClip>(path);
                Assert.That(clip, Is.Not.Null, "Missing SFX/Stinger AudioClip at Resources/" + path);
                Assert.That(clip.length, Is.GreaterThan(0.05f), "Unexpectedly empty SFX clip: " + path);
            }
        }

        [UnityTearDown]
        public IEnumerator CleanupScene()
        {
            if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            if (Mirror.NetworkManager.singleton != null) Object.Destroy(Mirror.NetworkManager.singleton.gameObject);
            yield return null;
            Mirror.NetworkManager.ResetStatics();
            Mirror.Transport.active = null;
            var scene = SceneManager.GetActiveScene();
            if (scene.name == "MainMenu")
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("ClientAudioSystemTests Cleanup"));
                yield return SceneManager.UnloadSceneAsync(scene);
            }
        }

        [UnityTest]
        public IEnumerator SettingsOverlay_AudioTab_IncludesLocalMusicSlider()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu");
            yield return null;
            var menu = Object.FindAnyObjectByType<MainMenuController>();
            Assert.That(menu, Is.Not.Null);
            var overlay = menu.GetComponent<SettingsOverlayView>() ?? menu.gameObject.AddComponent<SettingsOverlayView>();
            var previousMusic = ClientSettingsService.Shared.MusicVolume;
            try
            {
                if (!ClientAccountRuntime.CanCreateAccountView)
                {
                    Assert.That(overlay.Show(), Is.False);
                }
                else
                {
                    Assert.That(overlay.Show(), Is.True);
                    overlay.SelectTab("Audio");
                    yield return null;
                    var musicSlider = overlay.Root.Q<UnityEngine.UIElements.Slider>("Music");
                    var musicField = overlay.Root.Q<TextField>("Music_Value");
                    Assert.That(musicSlider, Is.Not.Null);
                    Assert.That(musicField, Is.Not.Null);
                    musicSlider.value = 45f;
                    Assert.That(ClientSettingsService.Shared.MusicVolume, Is.EqualTo(0.45f).Within(0.001f));
                    overlay.Close();
                }
            }
            finally
            {
                ClientSettingsService.Shared.SetFloat(ClientSetting.MusicVolume, previousMusic);
                ClientSettingsService.Shared.Flush();
            }
        }
    }
}
#endif
