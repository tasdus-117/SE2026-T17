using System.Threading;
using Mirror;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Menu-scoped account summary; the full account form lives only in AuthMenu.</summary>
    public sealed class ClientAccountStatusBar : MonoBehaviour
    {
        private ClientAccountRuntime runtime;
        private GameObject canvasRoot;
        private Text badge;
        private Button signIn, logout, switchAccount;
        private int refreshPending;
        private void Changed() => Interlocked.Exchange(ref refreshPending, 1);
        private void OnEnable()
        {
            runtime = ClientAccountRuntime.EnsureForMenu();
            if (runtime == null || !ClientAccountRuntime.CanCreateAccountView) return;
            runtime.Store.Changed += Changed;
            canvasRoot = new GameObject("AccountStatusBar", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasRoot.transform.SetParent(transform, false);
            var canvas = canvasRoot.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 900;
            var scaler = canvasRoot.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1920, 1080);
            var panel = new GameObject("Account", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup)); panel.transform.SetParent(canvasRoot.transform, false);
            var rect = panel.GetComponent<RectTransform>(); rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one; rect.anchoredPosition = new Vector2(-24, -16); rect.sizeDelta = new Vector2(440, 128);
            panel.GetComponent<Image>().color = new Color(.067f, .094f, .153f, .98f);
            var layout = panel.GetComponent<VerticalLayoutGroup>(); layout.padding = new RectOffset(16, 16, 8, 8); layout.spacing = 4;
            badge = Text(panel.transform, "Account", ""); badge.supportRichText = false;
            var actions = new GameObject("Actions", typeof(RectTransform), typeof(HorizontalLayoutGroup)); actions.transform.SetParent(panel.transform, false);
            signIn = Action(actions.transform, "Sign In / Register"); logout = Action(actions.transform, "Logout"); switchAccount = Action(actions.transform, "Switch Account");
            Refresh();
        }
        private static Text Text(Transform parent, string name, string value)
        {
            var child = new GameObject(name, typeof(RectTransform), typeof(Text)); child.transform.SetParent(parent, false);
            var label = child.GetComponent<Text>(); label.text = value; label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); label.fontSize = 18; label.color = Color.white; label.alignment = TextAnchor.MiddleCenter;
            return label;
        }
        private Button Action(Transform parent, string title)
        {
            var child = new GameObject(title, typeof(RectTransform), typeof(Image), typeof(Button)); child.transform.SetParent(parent, false);
            child.GetComponent<Image>().color = new Color(.145f, .388f, .922f);
            var label = Text(child.transform, "Label", title); var rect = label.rectTransform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
            var button = child.GetComponent<Button>(); button.onClick.AddListener(runtime.SignOutToAuth); return button;
        }
        private void Refresh()
        {
            var session = runtime.Store.Current; badge.text = session != null ? "Signed in as " + session.DisplayName
                : runtime.Store.IsGuestMode ? "Guest Mode (Offline / LAN)" : "Signed out (Offline / LAN available)";
            signIn.gameObject.SetActive(session == null); logout.gameObject.SetActive(session != null); switchAccount.gameObject.SetActive(session != null);
        }
        private void Update()
        {
            if (Interlocked.Exchange(ref refreshPending, 0) != 0 && badge != null) Refresh();
            if (canvasRoot != null) canvasRoot.SetActive(!NetworkClient.active && !NetworkServer.active);
        }
        private void OnDisable()
        {
            if (!ReferenceEquals(runtime, null)) runtime.Store.Changed -= Changed;
            if (canvasRoot != null) Destroy(canvasRoot);
        }
    }
}
