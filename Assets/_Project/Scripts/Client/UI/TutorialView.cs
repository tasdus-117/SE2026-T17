using System;
using System.Linq;
using SmallArena.Domain;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    [DisallowMultipleComponent]
    public sealed class TutorialView : MonoBehaviour
    {
        private enum Topic { Controls, FiveIslands, SinglePlayer, Lan, Online, DirectConnect }

        private static readonly string[] Topics =
        {
            "Controls", "Five Islands", "Single Player", "Multiplayer: LAN", "Multiplayer: Online", "Direct Connect"
        };

        private Image overlay;
        private TMP_Text heading;
        private TMP_Text body;
        private readonly Button[] topicButtons = new Button[Topics.Length];
        public bool IsOpen => overlay != null && overlay.gameObject.activeInHierarchy;

        public void Show(TMP_FontAsset font)
        {
            if (IsOpen) return;
            if (overlay == null) Build(font);
            Select(Topic.Controls);
            overlay.transform.SetAsLastSibling();
            overlay.gameObject.SetActive(true);
        }

        private void Close()
        {
            if (overlay != null) overlay.gameObject.SetActive(false);
        }

        private void Update()
        {
            if (IsOpen && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                Close();
        }

        private void OnDisable() => Close();

        private void Build(TMP_FontAsset font)
        {
            overlay = Add<Image>(transform, "TutorialOverlay", 0f, 0f, 1f, 1f);
            overlay.gameObject.SetActive(false);
            overlay.color = new Color(0.05f, 0.08f, 0.13f, 0.78f);

            var card = Add<Image>(overlay.transform, "TutorialCard", 0.08f, 0.09f, 0.92f, 0.91f);
            PartyUiTheme.StyleCard(card, PartyUiTheme.WarmCream);
            Label(card.transform, font, "TutorialTitle", "HOW TO PLAY", 42f, 0.04f, 0.04f, 0.72f, 0.14f, bold: true);

            for (var i = 0; i < Topics.Length; i++)
            {
                var topic = (Topic)i;
                var top = 0.18f + i * 0.115f;
                topicButtons[i] = MakeButton(card.transform, font, "TutorialTopic_" + topic, Topics[i],
                    0.04f, top, 0.30f, top + 0.093f, () => Select(topic));
            }
            var page = Add<Image>(card.transform, "TutorialPage", 0.33f, 0.18f, 0.96f, 0.85f);
            PartyUiTheme.StyleCard(page, PartyUiTheme.SurfaceHighlight);
            heading = Label(page.transform, font, "TutorialHeading", "", 38f, 0.045f, 0.04f, 0.955f, 0.19f, bold: true);
            body = Label(page.transform, font, "TutorialBody", "", 29f, 0.045f, 0.23f, 0.955f, 0.95f, bold: false);
            body.alignment = TextAlignmentOptions.TopLeft;
            body.textWrappingMode = TextWrappingModes.Normal;
            body.paragraphSpacing = 9f;

            var close = MakeButton(card.transform, font, "TutorialClose", "Close  /  Esc", 0.76f, 0.875f, 0.96f, 0.965f, Close);
            PartyUiTheme.StyleNeutralButton(close, "Close  /  Esc", 24f);
            close.GetComponent<SaRoomCard>().UsePartyTheme();
            overlay.gameObject.AddComponent<ModalFocus>();
        }

        private void Select(Topic topic)
        {
            heading.text = Topics[(int)topic];
            body.text = Instructions(topic);
            for (var i = 0; i < topicButtons.Length; i++)
            {
                var button = topicButtons[i];
                if (i == (int)topic) PartyUiTheme.StylePrimaryButton(button, Topics[i], 25f);
                else PartyUiTheme.StyleNeutralButton(button, Topics[i], 25f);
                button.GetComponent<SaRoomCard>().UsePartyTheme();
            }
        }

        private static string Binding(string id)
        {
            var entry = ClientKeybindService.Entries.First(item => item.Id == id);
            var path = ClientKeybindService.Shared.GetEffectivePath(entry);
            if (path == "<Mouse>/leftButton") return "Left mouse";
            if (path == "<Mouse>/rightButton") return "Right mouse";
            return ClientKeybindService.Shared.GetDisplayString(entry);
        }

        private static string Instructions(Topic topic)
        {
            switch (topic)
            {
                case Topic.Controls:
                    return $"Move: {Binding("move_up")} / {Binding("move_left")} / {Binding("move_down")} / {Binding("move_right")} (forward / left / back / right). Move the mouse to orbit the camera and aim.\n\n"
                        + $"Jump: {Binding("jump")}. Hold {Binding("sprint")} while moving to sprint and jump farther. Watch the gaps between islands.\n\n"
                        + $"Attack or shoot: {Binding("attack")}. Pick up a nearby weapon: {Binding("pickup")}. Throw the weapon you are holding: {Binding("throw")}. Carry one weapon at a time.\n\n"
                        + "Hold Tab for scores. Esc opens the match menu. F11 toggles fullscreen. Change bindings under Settings > Keybind.";
                case Topic.FiveIslands:
                    return $"1. Slap Island: Fight barehanded. Tap {Binding("charge")} three times in rhythm for a double clap. Face hits deal bonus damage.\n\n"
                        + $"2. Slipper Island: Pick up a slipper and throw it. Hold {Binding("charge")} to charge and release to throw. Aim for the head.\n\n"
                        + "3. Broom Island: Swing at close range. Get behind opponents for bonus damage.\n\n"
                        + "4. Fish Gun Island: Aim and shoot. Headshots hit hardest. Throw an empty gun to free your weapon slot.\n\n"
                        + $"5. Final Island: All weapons are in play. Stages 1-4 last {MatchStageRules.ForStage(0).DurationSeconds / 60:0} min each and the final lasts {MatchStageRules.ForStage(4).DurationSeconds / 60:0} min. Each starts with {MatchStageRules.PrepDurationSeconds:0} seconds of prep.";
                case Topic.SinglePlayer:
                    return "Choose Single Player from the main menu to fight three bots locally. You can play as a Guest.\n\n"
                        + "Play through all five islands. If you run out of HP or fall, you respawn without your weapon. Look for that island's weapon once preparation ends.\n\n"
                        + "Your score is kills minus deaths. Ties favor more kills, then more damage dealt, then the earlier player slot.\n\n"
                        + "At the end, choose Play Again to retry, or Leave Match to return to the main menu.";
                case Topic.Lan:
                    return "Choose Multiplayer > LAN on the same local network. Guest works here.\n\n"
                        + "Host: choose Create Room, enter a room name and confirm. Tell friends which room to select.\n\n"
                        + "Join: select the host's room from LAN Rooms. If it does not appear, use Direct Connect with the host's IP and port.\n\n"
                        + "Start with 2 to 4 players. Everyone presses Ready, then the Host presses Start Match.";
                case Topic.Online:
                    return "Sign in, then choose Multiplayer > Online. The Online room service must be available.\n\n"
                        + "Create a Public room to list it in the browser, or create a Private room and share its six-character room code with friends.\n\n"
                        + "Join a Public room from the list or enter a room code with Join by Code.\n\n"
                        + "Start with 2 to 4 players. Everyone presses Ready, then the Leader presses Start Match. Return to the lobby after the results.";
                case Topic.DirectConnect:
                    return "Choose Multiplayer > LAN > Direct Connect. Enter the host's IP address or hostname and the game's port, then press Connect.\n\n"
                        + "Ask the host for the port they are using. Leaving the port blank uses 7777. Use this when a LAN room does not appear in the browser.\n\n"
                        + "In the lobby, press Ready. The Host starts when at least two players are present and everyone is Ready.";
                default:
                    throw new ArgumentOutOfRangeException(nameof(topic));
            }
        }

        private static Button MakeButton(Transform parent, TMP_FontAsset font, string name, string text,
            float left, float top, float right, float bottom, Action clicked)
        {
            var image = Add<Image>(parent, name, left, top, right, bottom);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.gameObject.AddComponent<SaRoomCard>();
            Label(button.transform, font, name + "Label", text, 25f, 0f, 0f, 1f, 1f, bold: true);
            button.onClick.AddListener(() => clicked());
            return button;
        }

        private static TMP_Text Label(Transform parent, TMP_FontAsset font, string name, string text,
            float size, float left, float top, float right, float bottom, bool bold)
        {
            var label = Add<TextMeshProUGUI>(parent, name, left, top, right, bottom);
            if (font != null) label.font = font;
            label.text = text;
            label.fontSize = size;
            label.enableAutoSizing = true;
            label.fontSizeMin = 18f;
            label.fontSizeMax = size;
            label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            label.color = PartyUiTheme.DeepOcean;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.richText = false;
            label.raycastTarget = false;
            return label;
        }

        private static T Add<T>(Transform parent, string name, float left, float top, float right, float bottom) where T : Component
        {
            var child = new GameObject(name, typeof(RectTransform), typeof(T));
            child.layer = parent.gameObject.layer;
            child.transform.SetParent(parent, false);
            SaMenuLayout.Anchor(child.transform, left, top, right, bottom);
            return child.GetComponent<T>();
        }
    }
}
