#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using SmallArena.Domain;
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
            var prefix = "AudioTests." + Guid.NewGuid().ToString("N") + ".";
            var root = Path.Combine(Application.temporaryCachePath, prefix + "Settings");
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
                Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));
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
                Assert.That(settings.SyncStatus, Is.EqualTo("Synced"));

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
        }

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
                Assert.That(clip.length, Is.GreaterThan(0.01f), "Unexpectedly empty SFX clip: " + path);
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
