using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Locks sibling UI groups without overwriting their individual server-driven button states.</summary>
    public sealed class ModalFocus : MonoBehaviour
    {
        private sealed class LockState { public int Count; public bool WasInteractable; }
        private static readonly Dictionary<CanvasGroup, LockState> Locks = new Dictionary<CanvasGroup, LockState>();
        private static readonly List<ModalFocus> Active = new List<ModalFocus>();
        private readonly List<CanvasGroup> blocked = new List<CanvasGroup>();
        private GameObject previous;
        private Selectable[] controls;
        private int priority;
        private static ModalFocus Top()
        {
            ModalFocus top = null;
            foreach (var modal in Active)
                if (modal != null && (top == null || modal.priority >= top.priority)) top = modal;
            return top;
        }
        private void OnEnable()
        {
            var ownCanvas = GetComponentInParent<Canvas>();
            priority = ownCanvas != null ? ownCanvas.rootCanvas.sortingOrder : 0;
            Active.Add(this);
            previous = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            controls = GetComponentsInChildren<Selectable>(true);
            if (transform.parent != null)
                foreach (Transform sibling in transform.parent)
                    if (sibling != transform && !transform.IsChildOf(sibling)) Block(sibling.gameObject);
            foreach (var canvas in FindObjectsByType<Canvas>())
                if (canvas.isRootCanvas && canvas != ownCanvas && !transform.IsChildOf(canvas.transform)) Block(canvas.gameObject);
            if (Top() == this)
            {
                if (controls.Length == 0 && EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
                FocusFirst();
            }
        }
        private void Block(GameObject root)
        {
            if (root.GetComponent<RectTransform>() == null) return;
            var canvas = root.GetComponent<Canvas>();
            if (canvas != null && canvas.isRootCanvas && canvas.sortingOrder > priority) return;
            var group = root.GetComponent<CanvasGroup>();
            if (group == null) group = root.AddComponent<CanvasGroup>();
            if (!Locks.TryGetValue(group, out var state))
            { state = new LockState { WasInteractable = group.interactable }; Locks.Add(group, state); }
            state.Count++; group.interactable = false; blocked.Add(group);
        }
        private void FocusFirst()
        {
            if (EventSystem.current == null || Top() != this) return;
            foreach (var control in controls)
                if (control != null && control.IsActive() && control.IsInteractable())
                { EventSystem.current.SetSelectedGameObject(control.gameObject); return; }
        }
        private void Update()
        {
            if (EventSystem.current == null || Top() != this) return;
            var selected = EventSystem.current.currentSelectedGameObject;
            if (selected == null || !selected.transform.IsChildOf(transform)) FocusFirst();
            if (Keyboard.current == null || !Keyboard.current.tabKey.wasPressedThisFrame) return;
            var index = System.Array.FindIndex(controls, item => item != null && item.gameObject == EventSystem.current.currentSelectedGameObject);
            var step = Keyboard.current.shiftKey.isPressed ? -1 : 1;
            for (var i = 0; i < controls.Length; i++)
            {
                index = (index + step + controls.Length) % controls.Length;
                if (controls[index] != null && controls[index].IsActive() && controls[index].IsInteractable())
                { EventSystem.current.SetSelectedGameObject(controls[index].gameObject); break; }
            }
        }
        private void OnDisable()
        {
            Active.Remove(this);
            foreach (var group in blocked)
                if (Locks.TryGetValue(group, out var state) && --state.Count == 0)
                {
                    if (group != null) group.interactable = state.WasInteractable;
                    Locks.Remove(group);
                }
            blocked.Clear();
            var top = Top();
            if (top != null) top.FocusFirst();
            else if (EventSystem.current != null)
            {
                var selectable = previous != null && previous.activeInHierarchy ? previous.GetComponent<Selectable>() : null;
                if (selectable != null && selectable.IsInteractable()) EventSystem.current.SetSelectedGameObject(previous);
                else EventSystem.current.SetSelectedGameObject(null);
            }
            previous = null;
        }
    }
}
