#if UNITY_EDITOR
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace SmallArena.Tests.PlayMode
{
    public abstract class UiInputTestFixture : InputTestFixture
    {
        private InputDevice[] devices, enabledDevices;
        private InputSettings savedSettings, testSettings;
        private HideFlags savedSettingsFlags;
        private GameObject selection;
        private bool graphical;

        public override void Setup()
        {
            graphical = !Application.isBatchMode && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            if (!graphical) { base.Setup(); return; }
            // Keep InputForUI and serialized UI actions on their real manager; isolate devices and settings.
            devices = InputSystem.devices.ToArray();
            enabledDevices = devices.Where(device => device.enabled).ToArray();
            savedSettings = InputSystem.settings;
            savedSettingsFlags = savedSettings.hideFlags;
            // InputManager destroys replaced HideAndDontSave settings; retain the borrowed instance for restoration.
            savedSettings.hideFlags = HideFlags.DontUnloadUnusedAsset;
            testSettings = Object.Instantiate(savedSettings);
            testSettings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            // Retain InputTestFixture's checks instead of masking cached-control failures.
            testSettings.SetInternalFeatureFlag("USE_OPTIMIZED_CONTROLS", true);
            testSettings.SetInternalFeatureFlag("USE_READ_VALUE_CACHING", true);
            testSettings.SetInternalFeatureFlag("PARANOID_READ_VALUE_CACHING_CHECKS", true);
            InputSystem.settings = testSettings;
            selection = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            foreach (var device in enabledDevices) InputSystem.DisableDevice(device);
        }

        public override void TearDown()
        {
            if (!graphical) { base.TearDown(); return; }
            foreach (var device in InputSystem.devices.ToArray())
                if (!devices.Contains(device)) InputSystem.RemoveDevice(device);
            foreach (var device in enabledDevices)
                if (device.added) InputSystem.EnableDevice(device);
            InputSystem.settings = savedSettings;
            savedSettings.hideFlags = savedSettingsFlags;
            Object.DestroyImmediate(testSettings);
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(selection != null && selection.activeInHierarchy ? selection : null);
        }
    }
}
#endif
