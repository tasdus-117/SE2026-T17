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
        [SerializeField] private bool partyTheme;
        private bool hovered, focused;
        private void Awake()
        {
            surface = GetComponent<Image>(); surface.raycastTarget = true;
            outline = GetComponent<Outline>() ?? gameObject.AddComponent<Outline>();
            outline.effectColor = new Color32(56, 189, 248, 255); outline.effectDistance = new Vector2(2, -2);
            Paint(false);
        }
        private void Paint(bool selected)
        {
            surface.color = partyTheme ? Color.white : selected ? new Color32(40, 49, 71, 255) : new Color32(30, 37, 54, 255);
            if (partyTheme)
            {
                outline.effectColor = selected ? PartyUiTheme.DeepOcean : PartyUiTheme.OceanMuted;
                outline.effectDistance = selected ? new Vector2(2, -2) : new Vector2(1, -1);
            }
            outline.enabled = partyTheme || selected;
        }
        public void UsePartyTheme()
        {
            partyTheme = true;
            surface = GetComponent<Image>(); outline = GetComponent<Outline>() ?? gameObject.AddComponent<Outline>();
            outline.effectDistance = new Vector2(2, -2); Paint(hovered || focused);
        }
        public void OnPointerEnter(PointerEventData data) { hovered = true; Paint(true); }
        public void OnPointerExit(PointerEventData data) { hovered = false; Paint(focused); }
        public void OnSelect(BaseEventData data) { focused = true; Paint(true); }
        public void OnDeselect(BaseEventData data) { focused = false; Paint(hovered); }
        private void OnDisable() { hovered = focused = false; if (surface != null) Paint(false); }
    }
}
