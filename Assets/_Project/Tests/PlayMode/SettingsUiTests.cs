#if UNITY_EDITOR
using System;
using System.Collections;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class SettingsUiTests
    {
        [UnityTearDown]
        public IEnumerator CleanupSceneServices()
        {
            if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            if (Mirror.NetworkManager.singleton != null) Object.Destroy(Mirror.NetworkManager.singleton.gameObject);
            yield return null;
            Mirror.NetworkManager.ResetStatics(); Mirror.Transport.active = null;
            var scene = SceneManager.GetActiveScene();
            if (scene.name == "MainMenu")
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("SettingsUiTests Cleanup"));
                yield return SceneManager.UnloadSceneAsync(scene);
            }
        }
        [Test]
        public void Preferences_PersistClampAndReset_WithoutTouchingAuth()
        {
            var prefix = "SettingsUiTests." + Guid.NewGuid().ToString("N") + ".";
            var keys = new[] { "Fov", "Sensitivity", "Master", "Sfx", "Ui", "SprintFx", "Nameplates", "InvertY", "VSync", "Fullscreen", "Width" };
            try
            {
                using (var settings = new ClientSettingsService(prefix))
                {
                    Assert.That(settings.FieldOfView, Is.EqualTo(60));
                    settings.SetFloat(ClientSetting.FieldOfView, 120); settings.SetFloat(ClientSetting.LookSensitivity, .1f);
                    settings.SetFloat(ClientSetting.MasterVolume, .4f); settings.SetToggle(ClientToggle.InvertY, true);
                    settings.SetToggle(ClientToggle.Nameplates, false); settings.SetDisplay(false, new Vector2Int(1600, 900)); settings.Flush();
                }
                using (var loaded = new ClientSettingsService(prefix))
                {
                    Assert.That(loaded.FieldOfView, Is.EqualTo(100)); Assert.That(loaded.LookSensitivity, Is.EqualTo(.2f));
                    Assert.That(loaded.MasterVolume, Is.EqualTo(.4f)); Assert.That(loaded.InvertY, Is.True);
                    Assert.That(loaded.Nameplates, Is.False); Assert.That(loaded.Resolution, Is.EqualTo(new Vector2Int(1600, 900)));
                    loaded.ResetDefaults(); Assert.That(loaded.FieldOfView, Is.EqualTo(60)); Assert.That(loaded.Nameplates, Is.True);
                    Assert.That(loaded.InvertY, Is.False); Assert.That(loaded.MasterVolume, Is.EqualTo(1));
                }
            }
            finally { foreach (var key in keys) PlayerPrefs.DeleteKey(prefix + key); PlayerPrefs.Save(); }
        }
        [Test]
        public void Theme_LoadsAllSharedStylesAndRequiredClasses()
        {
            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>("Assets/_Project/UI/Styles/SmallArenaTheme.tss");
            Assert.That(theme, Is.Not.Null);
            foreach (var name in new[] { "SaDesignTokens", "SaComponents", "SaLayouts" })
                Assert.That(AssetDatabase.LoadAssetAtPath<StyleSheet>("Assets/_Project/UI/Styles/" + name + ".uss"), Is.Not.Null);
            var tokens = System.IO.File.ReadAllText("Assets/_Project/UI/Styles/SaDesignTokens.uss");
            Assert.That(tokens, Does.Contain("#0C101A").And.Contain("#38BDF8").And.Contain("#7FD1AE").And.Contain("#FB7185").And.Contain("#FBBF24"));
        }
        [Test]
        public void AudioChannels_KeepAuthoredGain_AndUnsubscribeOnDisable()
        {
            var prefix = "SettingsUiTests.Audio.";
            var owner = new GameObject("Settings audio source"); owner.SetActive(false);
            var source = owner.AddComponent<AudioSource>(); source.volume = .8f;
            var channel = owner.AddComponent<ClientAudioChannel>();
            using (var settings = new ClientSettingsService(prefix))
            {
                try
                {
                    channel.Bind(settings, false); owner.SetActive(true);
                    settings.SetFloat(ClientSetting.SfxVolume, .5f); Assert.That(source.volume, Is.EqualTo(.4f).Within(.001f));
                    channel.Bind(settings, true); settings.SetFloat(ClientSetting.UiVolume, .25f);
                    Assert.That(source.volume, Is.EqualTo(.2f).Within(.001f));
                    owner.SetActive(false); Assert.That(source.volume, Is.EqualTo(.8f).Within(.001f));
                    settings.SetFloat(ClientSetting.UiVolume, .1f); Assert.That(source.volume, Is.EqualTo(.8f).Within(.001f));
                }
                finally
                {
                    Object.DestroyImmediate(owner);
                    foreach (var key in new[] { "Fov", "Sensitivity", "Master", "Sfx", "Ui", "SprintFx", "Nameplates", "InvertY", "VSync", "Fullscreen", "Width" }) PlayerPrefs.DeleteKey(prefix + key);
                }
            }
        }
        [UnityTest]
        public IEnumerator Settings_TabsAndResponsiveSheet_RestoreMenuOnClose()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu"); yield return null;
            var menu = Object.FindAnyObjectByType<MainMenuController>();
            var view = menu.gameObject.AddComponent<SettingsOverlayView>();
            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(view.Show(), Is.False); Assert.That(view.Root, Is.Null);
                Assert.That(menu.GetComponents<UIDocument>(), Is.Empty);
            }
            else
            {
                var group = menu.GetComponent<CanvasGroup>(); if (group == null) group = menu.gameObject.AddComponent<CanvasGroup>();
                group.interactable = true; group.blocksRaycasts = true;
                Assert.That(view.Show(), Is.True); yield return null; yield return null;
                Assert.That(group.interactable, Is.False);
                foreach (var size in new[] { new Vector2(1280, 720), new Vector2(1920, 1080) })
                {
                    view.Root.style.width = size.x; view.Root.style.height = size.y;
                    foreach (var tab in new[] { "Gameplay", "Controls", "Video", "Audio" })
                    {
                        view.SelectTab(tab); yield return null; yield return null;
                        Assert.That(view.ActiveTab, Is.EqualTo(tab));
                        var sheet = view.Root.Q("SettingsSheet").worldBound;
                        Assert.That(sheet.width, Is.LessThanOrEqualTo(1021)); Assert.That(sheet.height, Is.LessThanOrEqualTo(641));
                        Assert.That(sheet.xMin, Is.GreaterThanOrEqualTo(0)); Assert.That(sheet.yMin, Is.GreaterThanOrEqualTo(0));
                        Assert.That(sheet.xMax, Is.LessThanOrEqualTo(size.x + 1)); Assert.That(sheet.yMax, Is.LessThanOrEqualTo(size.y + 1));
                        var list = view.Root.Q("SettingsList").worldBound; var info = view.Root.Q("SettingsInfo").worldBound;
                        Assert.That(list.xMax, Is.LessThanOrEqualTo(info.xMin + 1));
                        var rows = view.Root.Query(className: "sa-setting-row").ToList();
                        for (var i = 1; i < rows.Count; i++) Assert.That(rows[i].worldBound.yMin, Is.GreaterThanOrEqualTo(rows[i - 1].worldBound.yMax));
                        Assert.That(view.Root.Q("SettingsClose").worldBound.yMin, Is.GreaterThanOrEqualTo(view.Root.Q("SettingsBody").worldBound.yMax));
                    }
                }
                view.SelectTab("Video");
                var preferences = ClientSettingsService.Shared;
                var fullscreen = preferences.Fullscreen; var resolution = preferences.Resolution;
                try
                {
                    preferences.SetDisplay(!fullscreen, resolution);
                    Assert.That(view.Root.Q<DropdownField>("Display").value, Is.EqualTo(!fullscreen ? "Fullscreen" : "Windowed"));
                }
                finally { preferences.SetDisplay(fullscreen, resolution); }
                view.SelectTab("Gameplay");
                var fov = view.Root.Q<Slider>("Fov"); fov.value = 75;
                Assert.That(ClientSettingsService.Shared.FieldOfView, Is.EqualTo(75));
                view.Close(); Assert.That(group.interactable, Is.True); Assert.That(group.blocksRaycasts, Is.True);
                Assert.That(view.Show(), Is.True); view.SelectTab("Gameplay");
                Assert.That(view.Root.Q<Slider>("Fov").value, Is.EqualTo(75)); view.Close();
                ClientSettingsService.Shared.SetFloat(ClientSetting.FieldOfView, 60);
            }
            var scene = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("SettingsUiTests Cleanup")); yield return SceneManager.UnloadSceneAsync(scene);
        }
        [Test]
        public void LiveSettings_UpdateCameraAndNames_WithoutHidingHealth()
        {
            var settings = ClientSettingsService.Shared; var fov = settings.FieldOfView; var names = settings.Nameplates;
            var cameraObject = new GameObject("Settings camera", typeof(Camera));
            var owner = new GameObject("Remote player", typeof(Mirror.NetworkIdentity), typeof(SmallArena.Networking.NetworkHealth));
            var text = new GameObject("HealthText", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI)).GetComponent<TMPro.TMP_Text>();
            text.transform.SetParent(owner.transform); text.text = "HP: 10/10";
            try
            {
                cameraObject.AddComponent<SmallArena.Client.Presentation.ThirdPersonCameraController>();
                settings.SetFloat(ClientSetting.FieldOfView, 85); Assert.That(cameraObject.GetComponent<Camera>().fieldOfView, Is.EqualTo(85));
                var plate = owner.AddComponent<PlayerNameplateView>(); plate.Bind(owner.GetComponent<SmallArena.Networking.NetworkHealth>(), text);
                settings.SetToggle(ClientToggle.Nameplates, false);
                Assert.That(owner.transform.Find("PlayerNameplate").gameObject.activeSelf, Is.False);
                Assert.That(text.gameObject.activeSelf, Is.True); Assert.That(text.text, Is.EqualTo("HP: 10/10"));
                settings.SetToggle(ClientToggle.Nameplates, true);
                Assert.That(owner.transform.Find("PlayerNameplate").gameObject.activeSelf, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(cameraObject); Object.DestroyImmediate(owner);
                settings.SetFloat(ClientSetting.FieldOfView, fov); settings.SetToggle(ClientToggle.Nameplates, names);
            }
        }
        [Test]
        public void Keybinds_RebindCompositeDetectConflictsPersistAndReset()
        {
            var prefix = "SettingsUiTests.Keybinds." + Guid.NewGuid().ToString("N") + ".";
            try
            {
                using (var kb = new ClientKeybindService(prefix))
                {
                    var up = ClientKeybindService.Entries[0];
                    var down = ClientKeybindService.Entries[1];
                    var jump = ClientKeybindService.Entries[4];
                    Assert.That(kb.GetEffectivePath(up), Is.EqualTo("<Keyboard>/w"));
                    Assert.That(kb.TrySetBinding(jump, "<Keyboard>/escape", out var reservedErr), Is.False);
                    Assert.That(reservedErr, Does.Contain("reserved"));
                    Assert.That(kb.TrySetBinding(up, "<Keyboard>/space", out var conflictErr), Is.False);
                    Assert.That(conflictErr, Does.Contain("Jump"));
                    Assert.That(kb.TrySetBinding(jump, "<Keyboard>/rightShift", out var aliasError), Is.False);
                    Assert.That(aliasError, Does.Contain("Sprint"));
                    Assert.That(kb.GetEffectivePath(up), Is.EqualTo("<Keyboard>/w"));
                    Assert.That(kb.TrySetBinding(up, "<Keyboard>/i", out var okErr), Is.True, okErr);
                    Assert.That(kb.GetEffectivePath(up), Is.EqualTo("<Keyboard>/i"));
                    Assert.That(kb.GetEffectivePath(down), Is.EqualTo("<Keyboard>/s"));
                }
                using (var reloaded = new ClientKeybindService(prefix))
                {
                    Assert.That(reloaded.GetEffectivePath(ClientKeybindService.Entries[0]), Is.EqualTo("<Keyboard>/i"));
                    Assert.That(reloaded.GetEffectivePath(ClientKeybindService.Entries[1]), Is.EqualTo("<Keyboard>/s"));
                    reloaded.ResetDefaults();
                    Assert.That(reloaded.GetEffectivePath(ClientKeybindService.Entries[0]), Is.EqualTo("<Keyboard>/w"));
                }
            }
            finally { PlayerPrefs.DeleteKey(prefix + "Keybinds"); PlayerPrefs.Save(); }
        }
        [Test]
        public void ChargeKeybind_PersistsAlongsideExistingOverridesAndValidatesConflicts()
        {
            var prefix = "SettingsUiTests.Charge." + Guid.NewGuid().ToString("N") + ".";
            var charge = Array.Find(ClientKeybindService.Entries, e => e.Id == "charge");
            Assert.That(charge.Id, Is.EqualTo("charge"));
            try
            {
                using (var keys = new ClientKeybindService(prefix))
                {
                    Assert.That(keys.GetEffectivePath(charge), Is.EqualTo("<Mouse>/rightButton"));
                    Assert.That(keys.TrySetBinding(charge, "<Keyboard>/escape", out _), Is.False);
                    Assert.That(keys.TrySetBinding(charge, "<Keyboard>/g", out var conflict), Is.False);
                    Assert.That(conflict, Does.Contain("Throw"));
                    Assert.That(keys.TrySetBinding(ClientKeybindService.Entries[0], "<Keyboard>/i", out _), Is.True);
                    Assert.That(keys.TrySetBinding(charge, "<Keyboard>/k", out var error), Is.True, error);
                }
                using (var loaded = new ClientKeybindService(prefix))
                {
                    Assert.That(loaded.GetEffectivePath(charge), Is.EqualTo("<Keyboard>/k"));
                    Assert.That(loaded.GetEffectivePath(ClientKeybindService.Entries[0]), Is.EqualTo("<Keyboard>/i"));
                    loaded.ResetDefaults();
                    Assert.That(loaded.GetEffectivePath(charge), Is.EqualTo("<Mouse>/rightButton"));
                    Assert.That(loaded.GetEffectivePath(ClientKeybindService.Entries[0]), Is.EqualTo("<Keyboard>/w"));
                }
            }
            finally { PlayerPrefs.DeleteKey(prefix + "Keybinds"); PlayerPrefs.Save(); }
        }
        [Test]
        public void WeaponIconCatalog_MapsUnarmedAndEverySupportedWeapon()
        {
            Assert.That(WeaponIconCatalog.KeyFor(false, SmallArena.Domain.WeaponMode.Melee, SmallArena.Domain.WeaponKind.Slipper), Is.EqualTo(WeaponIconCatalog.FistKey));
            Assert.That(WeaponIconCatalog.KeyFor(true, SmallArena.Domain.WeaponMode.Melee, SmallArena.Domain.WeaponKind.Slipper), Is.EqualTo(WeaponIconCatalog.SlipperKey));
            Assert.That(WeaponIconCatalog.KeyFor(true, SmallArena.Domain.WeaponMode.Melee, SmallArena.Domain.WeaponKind.Broom), Is.EqualTo(WeaponIconCatalog.BroomKey));
            Assert.That(WeaponIconCatalog.KeyFor(true, SmallArena.Domain.WeaponMode.Ranged, SmallArena.Domain.WeaponKind.FishGun), Is.EqualTo(WeaponIconCatalog.FishGunKey));
        }
        [UnityTest]
        public IEnumerator InteractiveAttackRebind_CapturesAndPersistsRightMouseButton()
        {
            var prefix = "SettingsUiTests.Mouse." + Guid.NewGuid().ToString("N") + ".";
            var mouse = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
            var attack = Array.Find(ClientKeybindService.Entries, e => e.Id == "attack");
            try
            {
                using (var keys = new ClientKeybindService(prefix))
                {
                    var charge = Array.Find(ClientKeybindService.Entries, e => e.Id == "charge");
                    Assert.That(keys.TrySetBinding(attack, "<Mouse>/rightButton", out var conflict), Is.False);
                    Assert.That(conflict, Does.Contain("ChargeThrow"));
                    Assert.That(keys.TrySetBinding(charge, "<Keyboard>/k", out var error), Is.True, error);
                    var complete = false;
                    keys.StartInteractiveRebind(attack, (ok, rebindError) => { Assert.That(ok, Is.True, rebindError); complete = true; });
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState().WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Right));
                    UnityEngine.InputSystem.InputSystem.Update();
                    var deadline = Time.realtimeSinceStartup + 5;
                    while (!complete && Time.realtimeSinceStartup < deadline) yield return null;
                    Assert.That(complete, Is.True); Assert.That(keys.GetEffectivePath(attack), Is.EqualTo("<Mouse>/rightButton"));
                }
                using (var saved = new ClientKeybindService(prefix)) Assert.That(saved.GetEffectivePath(attack), Is.EqualTo("<Mouse>/rightButton"));
            }
            finally { UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse); PlayerPrefs.DeleteKey(prefix + "Keybinds"); PlayerPrefs.Save(); }
        }
        [UnityTest]
        public IEnumerator Escape_CancelsRebindWithoutClosingSettings_UntilNextPress()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu"); yield return null;
            var menu = Object.FindAnyObjectByType<MainMenuController>();
            var overlay = menu.gameObject.AddComponent<SettingsOverlayView>();
            var graphical = ClientAccountRuntime.CanCreateAccountView;
            if (graphical) { Assert.That(overlay.Show(), Is.True); overlay.SelectTab("Keybind"); }
            var keyboard = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
            var keys = ClientKeybindService.Shared;
            try
            {
                keys.StartInteractiveRebind(Array.Find(ClientKeybindService.Entries, e => e.Id == "jump"), (ok, error) => Assert.That(ok, Is.False));
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Escape));
                UnityEngine.InputSystem.InputSystem.Update();
                Assert.That(keys.IsRebinding, Is.False); Assert.That(keys.WasRebindCancelledThisFrame, Is.True);
                overlay.SendMessage("Update"); if (graphical) Assert.That(overlay.IsVisible, Is.True);
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState());
                UnityEngine.InputSystem.InputSystem.Update(); yield return null;
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Escape));
                UnityEngine.InputSystem.InputSystem.Update(); overlay.SendMessage("Update");
                Assert.That(overlay.IsVisible, Is.False);
            }
            finally { keys.CancelRebind(); overlay.Close(); UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard); }
        }
    }
}
#endif
