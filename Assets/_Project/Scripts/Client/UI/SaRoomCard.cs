using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    [RequireComponent(typeof(Image))]
    public sealed class SaRoomCard : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
    {
        private Image surface;
        private Outline outline;
        private void Awake()
        {
            surface = GetComponent<Image>(); surface.raycastTarget = true;
            outline = GetComponent<Outline>() ?? gameObject.AddComponent<Outline>();
            outline.effectColor = new Color32(56, 189, 248, 255); outline.effectDistance = new Vector2(2, -2);
            Paint(false);
        }
        private void Paint(bool selected)
        {
            surface.color = selected ? new Color32(40, 49, 71, 255) : new Color32(30, 37, 54, 255);
            outline.enabled = selected;
        }
        public void OnPointerEnter(PointerEventData data) => Paint(true);
        public void OnPointerExit(PointerEventData data) => Paint(false);
        public void OnSelect(BaseEventData data) => Paint(true);
        public void OnDeselect(BaseEventData data) => Paint(false);
        private void OnDisable() { if (surface != null) Paint(false); }
    }
}
