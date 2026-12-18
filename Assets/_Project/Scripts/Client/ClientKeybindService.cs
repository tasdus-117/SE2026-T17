using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SmallArena.Client
{
    public readonly struct KeybindEntry
    {
        public readonly string Id;
        public readonly string Label;
        public readonly string ActionName;
        public readonly string PartName;
        public readonly int BindingIndex;
        public readonly string DefaultPath;

        public KeybindEntry(string id, string label, string actionName, string partName, int bindingIndex, string defaultPath)
        {
            Id = id; Label = label; ActionName = actionName; PartName = partName;
            BindingIndex = bindingIndex; DefaultPath = defaultPath;
        }
    }

    /// <summary>Local keybind override storage and interactive rebinding for Gameplay actions. Never touches auth/network.</summary>
    public sealed class ClientKeybindService : IDisposable
    {
        private static ClientKeybindService shared;
        public static ClientKeybindService Shared => shared ?? (shared = new ClientKeybindService("SmallArena.UI."));

        public static readonly KeybindEntry[] Entries =
        {
            new KeybindEntry("move_up", "Move Forward", "Move", "up", 1, "<Keyboard>/w"),
            new KeybindEntry("move_down", "Move Backward", "Move", "down", 2, "<Keyboard>/s"),
            new KeybindEntry("move_left", "Move Left", "Move", "left", 3, "<Keyboard>/a"),
            new KeybindEntry("move_right", "Move Right", "Move", "right", 4, "<Keyboard>/d"),
            new KeybindEntry("jump", "Jump", "Jump", "", 0, "<Keyboard>/space"),
            new KeybindEntry("attack", "Attack / Shoot", "Punch", "", 0, "<Mouse>/leftButton"),
            new KeybindEntry("pickup", "Pick Up", "Interact", "", 0, "<Keyboard>/e"),
            new KeybindEntry("throw", "Throw", "Throw", "", 0, "<Keyboard>/g"),
            new KeybindEntry("sprint", "Sprint", "Sprint", "", 0, "<Keyboard>/leftShift"),
            new KeybindEntry("charge", "Charge Throw", "ChargeThrow", "", 0, "<Mouse>/rightButton"),
        };

        private static readonly HashSet<string> ReservedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "<Keyboard>/escape", "<Keyboard>/f11", "<Keyboard>/tab"
        };

        private readonly string prefKey;
        private InputActionAsset workingAsset;
        private InputActionRebindingExtensions.RebindingOperation activeRebind;

        public event Action Changed;
        public bool IsRebinding => activeRebind != null;
        private int cancelledFrame = -1;
        public bool WasRebindCancelledThisFrame => cancelledFrame == Time.frameCount;

        public ClientKeybindService(string preferencePrefix, InputActionAsset template = null)
        {
            if (string.IsNullOrEmpty(preferencePrefix)) throw new ArgumentException(nameof(preferencePrefix));
            prefKey = preferencePrefix == "SmallArena.UI." ? null : preferencePrefix + "Keybinds";
            workingAsset = template != null ? UnityEngine.Object.Instantiate(template) : BuildDefaultAsset();
            LoadSavedOverrides();
        }

        private static InputActionAsset BuildDefaultAsset()
        {
            var asset = ScriptableObject.CreateInstance<InputActionAsset>();
            asset.name = "SmallArenaKeybinds";
            var map = asset.AddActionMap("Gameplay");
            var move = map.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
            move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w")
                .With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a")
                .With("Right", "<Keyboard>/d");
            map.AddAction("Jump", InputActionType.Button, "<Keyboard>/space");
            var punch = map.AddAction("Punch", InputActionType.Button, "<Mouse>/leftButton");
            punch.AddBinding("<Keyboard>/j");
            map.AddAction("Interact", InputActionType.Button, "<Keyboard>/e");
            map.AddAction("Throw", InputActionType.Button, "<Keyboard>/g");
            var sprint = map.AddAction("Sprint", InputActionType.Button, "<Keyboard>/leftShift");
            sprint.AddBinding("<Keyboard>/rightShift");
            map.AddAction("ChargeThrow", InputActionType.Button, "<Mouse>/rightButton");
            return asset;
        }

        private InputAction FindAction(string name) => workingAsset?.FindActionMap("Gameplay")?.FindAction(name);

        private int ResolveBindingIndex(InputAction action, KeybindEntry entry)
        {
            if (action == null) return -1;
            if (!string.IsNullOrEmpty(entry.PartName))
            {
                for (var i = 0; i < action.bindings.Count; i++)
                    if (action.bindings[i].isPartOfComposite && string.Equals(action.bindings[i].name, entry.PartName, StringComparison.OrdinalIgnoreCase))
                        return i;
            }
            return entry.BindingIndex >= 0 && entry.BindingIndex < action.bindings.Count ? entry.BindingIndex : -1;
        }

        public string GetEffectivePath(KeybindEntry entry)
        {
            var action = FindAction(entry.ActionName);
            var idx = ResolveBindingIndex(action, entry);
            return idx >= 0 ? action.bindings[idx].effectivePath : entry.DefaultPath;
        }

        public string GetDisplayString(KeybindEntry entry)
        {
            var action = FindAction(entry.ActionName);
            var idx = ResolveBindingIndex(action, entry);
            if (idx < 0) return entry.DefaultPath;
            var text = action.GetBindingDisplayString(idx, InputBinding.DisplayStringOptions.DontIncludeInteractions);
            return string.IsNullOrEmpty(text) ? entry.DefaultPath : text.ToUpperInvariant();
        }

        public bool TrySetBinding(KeybindEntry entry, string newPath, out string error)
        {
            error = "";
            if (string.IsNullOrWhiteSpace(newPath)) { error = "Invalid key binding."; return false; }
            var normalized = NormalizePath(newPath);
            if (ReservedPaths.Contains(normalized) || !Supported.IsMatch(normalized))
            {
                error = "That key is reserved for menu or display navigation.";
                return false;
            }
            var action = FindAction(entry.ActionName);
            var idx = ResolveBindingIndex(action, entry);
            if (action == null || idx < 0) { error = "Action not found."; return false; }
            foreach (var other in workingAsset.FindActionMap("Gameplay").actions)
            {
                for (var i = 0; i < other.bindings.Count; i++)
                {
                    if (other == action && i == idx || other.bindings[i].isComposite) continue;
                    if (string.Equals(NormalizePath(other.bindings[i].effectivePath), normalized, StringComparison.OrdinalIgnoreCase))
                    { error = $"Already bound to {other.name}. Choose another key or cancel."; return false; }
                }
            }
            action.ApplyBindingOverride(idx, normalized);
            SaveOverrides();
            Changed?.Invoke();
            return true;
        }

        public void StartInteractiveRebind(KeybindEntry entry, Action<bool, string> completed)
        {
            CancelRebind();
            var action = FindAction(entry.ActionName);
            var idx = ResolveBindingIndex(action, entry);
            if (action == null || idx < 0) { completed?.Invoke(false, "Action unavailable."); return; }

            var previousOverride = action.bindings[idx].overridePath;
            action.Disable();
            activeRebind = action.PerformInteractiveRebinding(idx)
                .WithControlsExcluding("<Mouse>/position")
                .WithControlsExcluding("<Mouse>/delta")
                .WithControlsExcluding("<Mouse>/scroll")
                .WithControlsExcluding("<Pointer>/position")
                .WithControlsExcluding("<Pointer>/delta")
                .WithControlsExcluding("<Pointer>/scroll")
                .WithControlsExcluding("<Touchscreen>")
                .WithCancelingThrough("<Keyboard>/escape")
                .OnCancel(op =>
                {
                    cancelledFrame = Time.frameCount;
                    FinishRebind(op, action, idx, previousOverride, revert: true);
                    completed?.Invoke(false, "Rebind canceled.");
                })
                .OnComplete(op =>
                {
                    var chosen = action.bindings[idx].effectivePath;
                    // Temporarily revert so conflict check compares against clean state before applying.
                    RevertBinding(action, idx, previousOverride);
                    var ok = TrySetBinding(entry, chosen, out var err);
                    op.Dispose();
                    if (ReferenceEquals(activeRebind, op)) activeRebind = null;
                    completed?.Invoke(ok, ok ? "" : err);
                });
            activeRebind.Start();
        }

        public void CancelRebind()
        {
            if (activeRebind == null) return;
            var op = activeRebind;
            activeRebind = null;
            op.Cancel();
            op.Dispose();
        }

        private void FinishRebind(InputActionRebindingExtensions.RebindingOperation op, InputAction action, int idx, string previousOverride, bool revert)
        {
            if (revert) RevertBinding(action, idx, previousOverride);
            if (ReferenceEquals(activeRebind, op)) activeRebind = null;
            op.Dispose();
        }

        private static void RevertBinding(InputAction action, int idx, string previousOverride)
        {
            if (string.IsNullOrEmpty(previousOverride)) action.RemoveBindingOverride(idx);
            else action.ApplyBindingOverride(idx, previousOverride);
        }

        public void ResetDefaults()
        {
            CancelRebind();
            workingAsset?.RemoveAllBindingOverrides();
            if (prefKey != null) { PlayerPrefs.DeleteKey(prefKey); PlayerPrefs.Save(); }
            Changed?.Invoke();
        }

        public void ApplyTo(InputActionAsset target)
        {
            if (target == null || workingAsset == null) return;
            var targetMap = target.FindActionMap("Gameplay");
            if (targetMap == null) return;
            targetMap.RemoveAllBindingOverrides();
            foreach (var entry in Entries)
            {
                var srcPath = GetEffectivePath(entry);
                if (string.Equals(NormalizePath(srcPath), NormalizePath(entry.DefaultPath), StringComparison.OrdinalIgnoreCase)) continue;
                var action = targetMap.FindAction(entry.ActionName);
                var idx = ResolveBindingIndex(action, entry);
                if (action != null && idx >= 0) action.ApplyBindingOverride(idx, srcPath);
            }
        }

        [Serializable] private sealed class SavedBinding { public string id; public string path; }
        [Serializable] private sealed class SavedBindingList { public SavedBinding[] items; }

        public string ExportJson()
        {
            var list = new List<SavedBinding>();
            foreach (var entry in Entries)
            {
                var p = GetEffectivePath(entry);
                if (!string.Equals(NormalizePath(p), NormalizePath(entry.DefaultPath), StringComparison.OrdinalIgnoreCase))
                    list.Add(new SavedBinding { id = entry.Id, path = NormalizePath(p) });
            }
            return JsonUtility.ToJson(new SavedBindingList { items = list.ToArray() });
        }

        private void SaveOverrides()
        {
            if (prefKey == null || workingAsset == null) return;
            PlayerPrefs.SetString(prefKey, ExportJson());
            PlayerPrefs.Save();
        }

        private void LoadSavedOverrides()
        {
            if (prefKey == null || workingAsset == null || !PlayerPrefs.HasKey(prefKey)) return;
            var json = PlayerPrefs.GetString(prefKey, "");
            if (string.IsNullOrWhiteSpace(json)) return;
            try
            {
                var data = JsonUtility.FromJson<SavedBindingList>(json);
                if (data?.items == null) return;
                foreach (var item in data.items)
                {
                    if (item == null || string.IsNullOrEmpty(item.id) || string.IsNullOrEmpty(item.path)) continue;
                    foreach (var entry in Entries)
                    {
                        if (entry.Id != item.id) continue;
                        var action = FindAction(entry.ActionName);
                        var idx = ResolveBindingIndex(action, entry);
                        if (action != null && idx >= 0) action.ApplyBindingOverride(idx, NormalizePath(item.path));
                        break;
                    }
                }
            }
            catch (Exception) { workingAsset.RemoveAllBindingOverrides(); }
        }

        private static readonly System.Text.RegularExpressions.Regex Supported = new System.Text.RegularExpressions.Regex(
            @"^(<mouse>/(left|middle|right|forward|back)button|<keyboard>/([a-z]|[0-9]|space|enter|backspace|backquote|quote|semicolon|comma|period|slash|backslash|leftbracket|rightbracket|minus|equals|(left|right)(shift|alt|ctrl|meta)|capslock|numlock|printscreen|scrolllock|pause|insert|home|end|pageup|pagedown|delete|(up|down|left|right)arrow|numpad([0-9]|enter|divide|multiply|plus|minus|period|equals)|f([1-9]|1[0-2])))$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        internal static bool ValidPaths(string[] paths)
        {
            if (paths == null || paths.Length != Entries.Length) return false;
            var used = new HashSet<string>(ReservedPaths, StringComparer.OrdinalIgnoreCase) { "<Keyboard>/j", "<Keyboard>/rightShift" };
            foreach (var path in paths)
                if (string.IsNullOrEmpty(path) || path.Length > 40 || !Supported.IsMatch(path) || !used.Add(path)) return false;
            return true;
        }

        internal void LoadProfile(string[] paths)
        {
            CancelRebind();
            workingAsset.RemoveAllBindingOverrides();
            for (int i = 0; i < Entries.Length; ++i)
            {
                var entry = Entries[i];
                if (entry.DefaultPath == paths[i]) continue;
                var action = FindAction(entry.ActionName);
                action.ApplyBindingOverride(ResolveBindingIndex(action, entry), paths[i]);
            }
            Changed?.Invoke();
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            var trimmed = path.Trim();
            if (trimmed.StartsWith("/Keyboard/", StringComparison.OrdinalIgnoreCase))
                return "<Keyboard>/" + trimmed.Substring("/Keyboard/".Length);
            if (trimmed.StartsWith("/Mouse/", StringComparison.OrdinalIgnoreCase))
                return "<Mouse>/" + trimmed.Substring("/Mouse/".Length);
            return trimmed;
        }

        public void Dispose()
        {
            CancelRebind();
            if (workingAsset != null) { UnityEngine.Object.Destroy(workingAsset); workingAsset = null; }
            if (ReferenceEquals(shared, this)) shared = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatic() { shared?.Dispose(); shared = null; }
    }
}
