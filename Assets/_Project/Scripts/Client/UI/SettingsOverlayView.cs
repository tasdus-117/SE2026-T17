using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace SmallArena.Client.UI
{
    /// <summary>Scene-owned presentation & keybind settings. Never creates a panel on headless clients.</summary>
    [DisallowMultipleComponent]
    public sealed class SettingsOverlayView : MonoBehaviour
    {
        private AccountPanelResources resources;
        private UIDocument document;
        private ClientSettingsService settings;
        private ClientKeybindService keybinds;
        private VisualElement list;
        private Button sync, resetScope;
        private Label infoTitle, infoDescription, keybindStatus;
        private DropdownField displayMode, resolutionChoice;
        private Toggle showFpsToggle, showPingToggle;
        private CanvasGroup menu;
        private bool previousInteractable, previousBlocksRaycasts;
        private GameObject previousSelection;
        private string listeningId;

        public bool IsVisible { get; private set; }
        public bool IsRebinding => keybinds != null && keybinds.IsRebinding;
        public string ActiveTab { get; private set; } = "Gameplay";
        public VisualElement Root => document != null ? document.rootVisualElement : null;

        public bool Show()
        {
            if (!ClientAccountRuntime.CanCreateAccountView) return false;
            if (IsVisible) return true;
            settings = ClientSettingsService.Shared;
            keybinds = ClientKeybindService.Shared;
            resources = new AccountPanelResources(950);
            var host = new GameObject("SettingsDocument");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(host, gameObject.scene);
            document = host.AddComponent<UIDocument>(); document.panelSettings = resources.Settings;
            var root = document.rootVisualElement; root.name = "SettingsOverlay"; root.AddToClassList("sa-modal-root"); root.AddToClassList("party-settings");
            root.style.unityFontDefinition = FontDefinition.FromSDFFont(resources.Font);
            root.RegisterCallback<ClickEvent>(OnOverlayClick, TrickleDown.TrickleDown);
            var sheet = new VisualElement { name = "SettingsSheet" }; sheet.AddToClassList("sa-tabbed-sheet"); sheet.AddToClassList("sa-panel"); root.Add(sheet);
            var heading = new Label("SETTINGS"); heading.AddToClassList("sa-sheet-title"); sheet.Add(heading);
            var tabs = new VisualElement(); tabs.AddToClassList("sa-tab-bar"); sheet.Add(tabs);
            foreach (var tab in new[] { "Gameplay", "Controls", "Keybind", "Video", "Audio" })
            {
                var label = tab == "Keybind" ? "KEYBIND" : tab;
                var button = new Button(() => SelectTab(tab)) { text = label, name = "SettingsTab_" + tab };
                button.AddToClassList("sa-btn-secondary"); tabs.Add(button);
            }
            var body = new VisualElement { name = "SettingsBody" }; body.AddToClassList("sa-sheet-body"); sheet.Add(body);
            var scroll = new ScrollView(ScrollViewMode.Vertical) { name = "SettingsList" };
            scroll.AddToClassList("sa-settings-list"); scroll.AddToClassList("sa-scroll-dark"); body.Add(scroll); list = scroll.contentContainer;
            var aside = new VisualElement { name = "SettingsInfo" }; aside.AddToClassList("sa-info-card"); aside.AddToClassList("sa-card"); body.Add(aside);
            infoTitle = new Label(); infoTitle.AddToClassList("sa-info-title"); aside.Add(infoTitle);
            infoDescription = new Label(); infoDescription.AddToClassList("sa-info-text"); aside.Add(infoDescription);
            var footer = new VisualElement(); footer.AddToClassList("sa-sheet-footer"); sheet.Add(footer);
            resetScope = new Button(() =>
            {
                bool device = ActiveTab == "Video";
                settings.ResetScope(device);
                SelectTab(ActiveTab);
                NotificationBannerView.Show(NotificationSeverity.Info, device ? "Display settings reset." : "Account settings and keybinds reset.");
            }) { text = "Reset Defaults", name = "SettingsReset" };
            resetScope.AddToClassList("sa-btn-cancel"); footer.Add(resetScope);
            sync = new Button(settings.Retry) { name = "SettingsSync" };
            sync.AddToClassList("sa-btn-secondary"); footer.Add(sync);
            settings.SyncChanged += RefreshSync;
            settings.ProfileLoaded += ReloadProfile;
            RefreshSync();
            var close = new Button(Close) { text = "Close  /  Esc", name = "SettingsClose" }; close.AddToClassList("sa-btn-primary"); footer.Add(close);
            menu = GetComponent<CanvasGroup>(); if (menu == null) menu = gameObject.AddComponent<CanvasGroup>();
            previousInteractable = menu.interactable; previousBlocksRaycasts = menu.blocksRaycasts;
            menu.interactable = false; menu.blocksRaycasts = false;
            if (UnityEngine.EventSystems.EventSystem.current != null)
            {
                previousSelection = UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject;
                UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(null);
            }
            IsVisible = true; settings.Changed -= RefreshDisplay; settings.Changed += RefreshDisplay; SelectTab(ActiveTab); close.Focus(); return true;
        }

        private static bool WasEscapePressedThisFrame()
        {
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) return true;
            var devices = InputSystem.devices;
            for (var i = 0; i < devices.Count; i++)
                if (devices[i] is Keyboard kb && kb.escapeKey.wasPressedThisFrame) return true;
            return false;
        }

        private void Update()
        {
            if (!IsVisible || !WasEscapePressedThisFrame()) return;
            if (IsRebinding) { keybinds.CancelRebind(); return; }
            if (keybinds.WasRebindCancelledThisFrame) return;
            Close();
        }

        public void SelectTab(string tab)
        {
            if (!IsVisible || (tab != "Gameplay" && tab != "Controls" && tab != "Keybind" && tab != "Video" && tab != "Audio")) return;
            if (IsRebinding) keybinds.CancelRebind();
            listeningId = null;
            ActiveTab = tab; list.Clear(); displayMode = resolutionChoice = null; showFpsToggle = showPingToggle = null; keybindStatus = null;
            foreach (var button in Root.Query<Button>().ToList())
                if (button.name.StartsWith("SettingsTab_", System.StringComparison.Ordinal))
                    button.EnableInClassList("sa-card--selected", button.name == "SettingsTab_" + tab);
            resetScope.text = tab == "Video" ? "Reset Device" : "Reset Account";
            Describe(tab == "Keybind" ? "KEYBIND" : tab,
                tab == "Keybind"
                    ? "Select EDIT on any action and press a keyboard key or mouse button. Press Esc to cancel rebinding. Escape, Tab, and F11 are reserved."
                    : tab == "Audio"
                        ? "Master, SFX, and UI volumes follow your account. Music volume stays on this device (reset via Video -> Reset Device)."
                        : "Controls, audio and gameplay follow your account. Display mode, resolution and VSync stay on this device.");
            switch (tab)
            {
                case "Gameplay":
                    Slider("Camera FOV", "Fov", settings.FieldOfView, 60, 100, v => settings.SetFloat(ClientSetting.FieldOfView, v), "Baseline 60 degrees. Wider views show more of the arena; this never changes gameplay reach.");
                    Toggle("Sprint Screen FX", "SprintFx", settings.SprintFx, v => settings.SetToggle(ClientToggle.SprintFx, v), "Local speed lines and sprint FOV boost. Movement speed is unchanged.");
                    Toggle("Player Nameplates", "Nameplates", settings.Nameplates, v => settings.SetToggle(ClientToggle.Nameplates, v), "Show names above other players. Health bars remain visible.");
                    break;
                case "Controls":
                    Slider("Look Sensitivity", "Sensitivity", settings.LookSensitivity, .2f, 3, v => settings.SetFloat(ClientSetting.LookSensitivity, v), "Multiplier for mouse look. Default 1.0 preserves the current camera sensitivity.");
                    Toggle("Invert Y-Axis", "InvertY", settings.InvertY, v => settings.SetToggle(ClientToggle.InvertY, v), "Reverse vertical mouse look only.");
                    var keys = new Label("Customize movement, jump, sprint, attack, pickup, and throw bindings in the KEYBIND tab.\nF11  Toggle Fullscreen   ·   Esc  Match Menu");
                    keys.name = "SettingsKeybinds"; keys.AddToClassList("sa-keybinds"); list.Add(keys);
                    break;
                case "Keybind":
                    BuildKeybindRows();
                    break;
                case "Video":
                    Choice("Display Mode", "Display", new[] { "Fullscreen", "Windowed" }, settings.Fullscreen ? "Fullscreen" : "Windowed", v => settings.SetDisplay(v == "Fullscreen", settings.Resolution), "Borderless fullscreen or a centered window. F11 remains available.");
                    Choice("Resolution", "Resolution", new[] { "1280x720", "1600x900", "1920x1080" }, settings.Resolution.x + "x" + settings.Resolution.y, v => settings.SetDisplay(settings.Fullscreen, v == "1920x1080" ? new Vector2Int(1920, 1080) : v == "1600x900" ? new Vector2Int(1600, 900) : new Vector2Int(1280, 720)), "Requested output resolution, clamped to the current display.");
                    Toggle("VSync", "VSync", settings.VSync, v => settings.SetToggle(ClientToggle.VSync, v), "Synchronize rendered frames to the display refresh rate.");
                    showFpsToggle = Toggle("Display FPS (account)", "ShowFps", settings.ShowFps, v => settings.SetToggle(ClientToggle.ShowFps, v), "Show smoothed frames per second in the upper-right HUD.");
                    showPingToggle = Toggle("Display Ping (account)", "ShowPing", settings.ShowPing, v => settings.SetToggle(ClientToggle.ShowPing, v), "Show network round-trip latency (ms) in multiplayer matches.");
                    break;
                case "Audio":
                    Slider("Master Volume %", "Master", settings.MasterVolume * 100, 0, 100, v => settings.SetFloat(ClientSetting.MasterVolume, v / 100), "Overall listening volume, including music, UI, and sound effects.");
                    Slider("Music Volume % (this device)", "Music", settings.MusicVolume * 100, 0, 100, v => settings.SetFloat(ClientSetting.MusicVolume, v / 100), "Background music volume. Stays on this device and is not synced to your account; reset via Video -> Reset Device.");
                    Slider("SFX Volume %", "Sfx", settings.SfxVolume * 100, 0, 100, v => settings.SetFloat(ClientSetting.SfxVolume, v / 100), "Gain for combat and world sound effects through ClientAudioChannel.");
                    Slider("UI Volume %", "Ui", settings.UiVolume * 100, 0, 100, v => settings.SetFloat(ClientSetting.UiVolume, v / 100), "Gain for UI click and match stinger AudioSources through ClientAudioChannel.");
                    break;
            }
        }

        private void BuildKeybindRows()
        {
            keybindStatus = new Label(settings.HasKeybindConflict ? settings.SyncDetail : "") { name = "KeybindStatus" };
            keybindStatus.AddToClassList("sa-keybind-status");
            list.Add(keybindStatus);
            foreach (var entry in ClientKeybindService.Entries)
            {
                var captured = entry;
                var row = new VisualElement { name = "KeybindRow_" + captured.Id };
                row.AddToClassList("sa-setting-row");
                var label = new Label(captured.Label); label.AddToClassList("sa-setting-label"); row.Add(label);

                var controls = new VisualElement();
                controls.style.flexDirection = FlexDirection.Row;
                controls.style.alignItems = Align.Center;
                var bindingLabel = new Label(keybinds.GetDisplayString(captured)) { name = "KeybindValue_" + captured.Id };
                bindingLabel.AddToClassList("sa-keybind-binding");
                controls.Add(bindingLabel);

                var editBtn = new Button(() => BeginRebind(captured, bindingLabel)) { text = "EDIT", name = "KeybindEdit_" + captured.Id };
                editBtn.AddToClassList("sa-btn-secondary");
                editBtn.AddToClassList("sa-keybind-edit");
                controls.Add(editBtn);

                row.Add(controls);
                list.Add(row);
                row.RegisterCallback<PointerEnterEvent>(_ => Describe(captured.Label, $"Current binding: {keybinds.GetDisplayString(captured)}. Click EDIT and press a new key."));
                row.RegisterCallback<FocusInEvent>(_ => Describe(captured.Label, $"Current binding: {keybinds.GetDisplayString(captured)}. Click EDIT and press a new key."));
            }
        }

        private void BeginRebind(KeybindEntry entry, Label bindingLabel)
        {
            if (keybinds == null) return;
            listeningId = entry.Id;
            bindingLabel.text = "Press a key...";
            bindingLabel.AddToClassList("sa-keybind-listening");
            SetKeybindStatus($"Listening for {entry.Label}... Press a key or Esc to cancel.", false);
            keybinds.StartInteractiveRebind(entry, (ok, message) =>
            {
                if (!IsVisible || Root == null) return;
                listeningId = null;
                bindingLabel.RemoveFromClassList("sa-keybind-listening");
                bindingLabel.text = keybinds.GetDisplayString(entry);
                if (ok) SetKeybindStatus($"{entry.Label} bound to {bindingLabel.text}.", false);
                else SetKeybindStatus(message, !string.Equals(message, "Rebind canceled.", System.StringComparison.Ordinal));
            });
        }

        private void SetKeybindStatus(string text, bool isError)
        {
            if (keybindStatus == null) return;
            keybindStatus.text = text ?? "";
            keybindStatus.EnableInClassList("sa-keybind-error", isError);
        }

        private void Describe(string title, string description) { infoTitle.text = title; infoDescription.text = description; }
        private void Row(string title, VisualElement control, string description)
        {
            var row = new VisualElement { name = "SettingRow_" + control.name }; row.AddToClassList("sa-setting-row");
            var label = new Label(title); label.AddToClassList("sa-setting-label"); row.Add(label);
            control.AddToClassList("sa-setting-control"); row.Add(control); list.Add(row);
            row.RegisterCallback<PointerEnterEvent>(_ => Describe(title, description));
            row.RegisterCallback<FocusInEvent>(_ => Describe(title, description));
        }
        private void Slider(string title, string name, float value, float min, float max, System.Action<float> changed, string description)
        {
            var group = new VisualElement { name = name + "_Group" };
            group.style.flexDirection = FlexDirection.Row;
            group.style.alignItems = Align.Center;
            var control = new Slider(min, max) { name = name, value = value };
            control.style.flexGrow = 1;
            control.style.marginRight = 8;
            var numeric = new TextField { name = name + "_Value", isDelayed = true };
            numeric.AddToClassList("sa-setting-number");
            numeric.style.width = 58;
            numeric.style.minWidth = 58;
            numeric.style.flexShrink = 0;
            var format = max <= 5f ? "0.0" : "0";
            var formatted = value.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
            numeric.SetValueWithoutNotify(formatted);
            numeric.RegisterCallback<AttachToPanelEvent>(_ => numeric.SetValueWithoutNotify(formatted));
            control.RegisterValueChangedCallback(e =>
            {
                numeric.SetValueWithoutNotify(e.newValue.ToString(format, System.Globalization.CultureInfo.InvariantCulture));
                numeric.RemoveFromClassList("sa-setting-number--invalid");
                changed(e.newValue);
            });
            numeric.RegisterValueChangedCallback(e =>
            {
                if (!float.TryParse(e.newValue, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                    || float.IsNaN(parsed) || float.IsInfinity(parsed))
                {
                    numeric.AddToClassList("sa-setting-number--invalid");
                    return;
                }
                numeric.RemoveFromClassList("sa-setting-number--invalid");
                var normalized = Mathf.Clamp(parsed, min, max);
                numeric.SetValueWithoutNotify(normalized.ToString(format, System.Globalization.CultureInfo.InvariantCulture));
                if (Mathf.Approximately(control.value, normalized)) return;
                control.SetValueWithoutNotify(normalized);
                changed(normalized);
            });
            numeric.RegisterCallback<FocusOutEvent>(_ => numeric.schedule.Execute(() =>
            {
                if (numeric.ClassListContains("sa-setting-number--invalid"))
                    numeric.SetValueWithoutNotify(control.value.ToString(format, System.Globalization.CultureInfo.InvariantCulture));
                numeric.RemoveFromClassList("sa-setting-number--invalid");
            }).ExecuteLater(0));
            group.Add(control);
            group.Add(numeric);
            Row(title, group, description);
        }
        private Toggle Toggle(string title, string name, bool value, System.Action<bool> changed, string description)
        {
            var control = new Toggle { name = name, value = value };
            control.RegisterValueChangedCallback(e => changed(e.newValue)); Row(title, control, description);
            return control;
        }
        private void Choice(string title, string name, string[] choices, string value, System.Action<string> changed, string description)
        {
            var control = new DropdownField(new System.Collections.Generic.List<string>(choices), value) { name = name };
            if (name == "Display") displayMode = control; else if (name == "Resolution") resolutionChoice = control;
            control.RegisterValueChangedCallback(e => changed(e.newValue)); Row(title, control, description);
        }
        private void ReloadProfile() => SelectTab(ActiveTab);
        private void RefreshSync()
        {
            bool actionable = settings.SyncStatus == "Sync failed" || settings.SyncStatus == "Keybind conflict" || settings.SyncStatus == "Cache locked";
            sync.text = settings.SyncStatus == "Sync failed" ? "Sync failed · Retry"
                : settings.SyncStatus == "Keybind conflict" ? "Keybind conflict · Retry"
                : settings.SyncStatus == "Cache locked" ? "Cache locked · Retry"
                : settings.SyncStatus;
            sync.SetEnabled(actionable);
            if (!string.IsNullOrEmpty(settings.SyncDetail))
            {
                if (keybindStatus != null && settings.HasKeybindConflict) keybindStatus.text = settings.SyncDetail;
                if (IsVisible && actionable) NotificationBannerView.Show(NotificationSeverity.Warning, settings.SyncDetail);
            }
        }

        private void RefreshDisplay()
        {
            displayMode?.SetValueWithoutNotify(settings.Fullscreen ? "Fullscreen" : "Windowed");
            resolutionChoice?.SetValueWithoutNotify(settings.Resolution.x + "x" + settings.Resolution.y);
            showFpsToggle?.SetValueWithoutNotify(settings.ShowFps);
            showPingToggle?.SetValueWithoutNotify(settings.ShowPing);
        }

        public void Close()
        {
            if (!IsVisible) return;
            keybinds?.CancelRebind();
            listeningId = null;
            IsVisible = false; settings.SyncChanged -= RefreshSync; settings.ProfileLoaded -= ReloadProfile; settings.Changed -= RefreshDisplay; settings.Flush();
            if (menu != null) { menu.interactable = previousInteractable; menu.blocksRaycasts = previousBlocksRaycasts; }
            if (UnityEngine.EventSystems.EventSystem.current != null)
            {
                var restored = false;
                if (previousSelection != null && previousSelection.activeInHierarchy)
                {
                    var sel = previousSelection.GetComponent<UnityEngine.UI.Selectable>();
                    if (sel != null && sel.IsInteractable())
                    {
                        UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(previousSelection);
                        restored = true;
                    }
                }
                if (!restored) UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(null);
            }
            previousSelection = null;
            if (document != null)
            {
                document.rootVisualElement?.UnregisterCallback<ClickEvent>(OnOverlayClick, TrickleDown.TrickleDown);
                document.rootVisualElement.Clear(); document.enabled = false; Destroy(document.gameObject); document = null;
            }
            resources?.Dispose(); resources = null; list = null; keybindStatus = null;
        }
        private static void OnOverlayClick(ClickEvent evt)
        {
            for (var element = evt.target as VisualElement; element != null; element = element.parent)
            {
                if (element is Button || element is Toggle || element is DropdownField)
                {
                    ClientAudioController.PlayUiClick();
                    return;
                }
            }
        }
        private void OnDisable() => Close();
        private void OnDestroy() => Close();
    }
}
