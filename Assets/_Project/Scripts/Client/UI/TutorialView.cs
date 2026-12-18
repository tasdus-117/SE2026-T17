using System.Linq;
using SmallArena.Domain;
using SmallArena.Input;
using SmallArena.Protocol;
using SmallArena.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Non-interactive coaching for the local player in a Tutorial-launched offline match.</summary>
    [DisallowMultipleComponent]
    public sealed class TutorialView : MonoBehaviour
    {
        private enum Step { Move, Jump, Attack, Complete }

        private IMatchHudState match;
        private PlayerController player;
        private PlayerInputHandler input;
        private CharacterController motor;
        private ICombatPresentationSource combat;
        private InGameMenuController menu;
        private GameObject card;
        private TMP_Text prompt;
        private ClientKeybindService bindings;
        private Step step;
        private double completionUntil;
        private bool showingPreparation;
        private bool showingRespawn;
        private bool showingSlipper;

        private void OnEnable()
        {
            MatchHudRegistry.OfflineChanged += BindMatch;
            BindMatch();
        }

        private void BindMatch()
        {
            UnbindMatch();
            var state = MatchHudRegistry.OfflineState;
            if (state == null || !state.IsLocalBound) return;

            // PlayerController is on the local offline actor; the bots use their own movement driver.
            player = FindAnyObjectByType<PlayerController>();
            if (player == null || player.gameObject.scene != gameObject.scene) return;
            motor = player.GetComponent<CharacterController>();
            combat = player.GetComponent<ICombatPresentationSource>();
            input = player.GetComponent<PlayerInputHandler>();
            if (motor == null || combat == null || input == null) return;

            match = state;
            menu = FindAnyObjectByType<InGameMenuController>();
            if (card == null) BuildHud();
            bindings = ClientKeybindService.Shared;
            bindings.Changed += RefreshPrompt;
            player.OfflineJumped += OnJumped;
            combat.AttackExecuted += OnAttack;
            showingPreparation = match.Phase == MatchLifecyclePhase.Countdown;
            RefreshPrompt();
        }

        private void LateUpdate()
        {
            if (card == null || match == null) return;
            var visible = match.Phase != MatchLifecyclePhase.Ended && (menu == null || !menu.IsPaused)
                && (step != Step.Complete || Time.unscaledTimeAsDouble < completionUntil);
            if (card.activeSelf != visible) card.SetActive(visible);
            if (!visible) return;

            var preparing = match.Phase == MatchLifecyclePhase.Countdown;
            var respawning = match.LocalLifeState == ParticipantLifeState.Respawning;
            var slipperEquipped = combat.EquippedKind == WeaponKind.Slipper;
            if (preparing != showingPreparation || respawning != showingRespawn || slipperEquipped != showingSlipper)
            {
                showingPreparation = preparing;
                showingRespawn = respawning;
                showingSlipper = slipperEquipped;
                RefreshPrompt();
            }

            if (step != Step.Move || !CanProgress) return;
            var worldMove = input.WorldMoveInput;
            var direction = new Vector3(worldMove.x, 0f, worldMove.y);
            if (Vector3.Dot(motor.velocity, direction) > 0.1f)
                Advance(Step.Jump);
        }

        private bool CanProgress => match != null && match.Phase == MatchLifecyclePhase.InProgress
            && match.LocalLifeState == ParticipantLifeState.Alive && input.CanCollectGameplayInput;

        private void OnJumped()
        {
            if (step == Step.Jump && CanProgress) Advance(Step.Attack);
        }

        private void OnAttack(AttackExecutedEvent _)
        {
            if (step == Step.Attack && CanProgress)
                Advance(Step.Complete);
        }

        private void Advance(Step next)
        {
            step = next;
            if (step == Step.Complete) completionUntil = Time.unscaledTimeAsDouble + 6.0;
            RefreshPrompt();
        }

        private void RefreshPrompt()
        {
            if (step == Step.Complete)
            {
                prompt.text = "Tutorial complete! Keep playing, or press Esc and choose Leave Match.";
                return;
            }
            if (showingPreparation || showingRespawn)
            {
                prompt.text = showingPreparation ? "Get ready. You can try the controls when the round begins."
                    : "Wait to respawn, then try this step again.";
                return;
            }
            prompt.text = step switch
            {
                Step.Move => $"1/3  Move with {Key("move_up")} / {Key("move_left")} / {Key("move_down")} / {Key("move_right")}. Hold {Key("sprint")} while moving to sprint.",
                Step.Jump => $"2/3  Press {Key("jump")} to jump. Try it from solid ground.",
                _ when showingSlipper => $"3/3  Move the mouse to aim. Hold and release {Key("charge")} to throw your slipper.",
                _ => $"3/3  Move the mouse to aim, then press {Key("attack")} or J to attack."
            };
        }

        private string Key(string id)
        {
            var entry = ClientKeybindService.Entries.First(item => item.Id == id);
            return bindings.GetDisplayString(entry);
        }

        private void BuildHud()
        {
            var canvasObject = new GameObject("Tutorial HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvasObject.transform.SetParent(transform, false);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 21;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = .5f; // Keep the same scale as the local HUD above.

            card = new GameObject("Tutorial card", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)card.transform;
            rect.SetParent(canvas.transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(32, -196);
            rect.sizeDelta = new Vector2(470, 104);
            var image = card.GetComponent<Image>();
            PartyUiTheme.StyleCard(image);
            image.raycastTarget = false;

            var text = new GameObject("Tutorial prompt", typeof(RectTransform), typeof(TextMeshProUGUI));
            var textRect = (RectTransform)text.transform;
            textRect.SetParent(rect, false);
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(20, 12);
            textRect.offsetMax = new Vector2(-20, -12);
            prompt = text.GetComponent<TextMeshProUGUI>();
            prompt.color = PartyUiTheme.DeepOcean;
            prompt.alignment = TextAlignmentOptions.Left;
            prompt.textWrappingMode = TextWrappingModes.Normal;
            prompt.enableAutoSizing = true;
            prompt.fontSizeMin = 20;
            prompt.fontSizeMax = 28;
            prompt.richText = false;
            prompt.raycastTarget = false;
        }

        private void OnDisable()
        {
            MatchHudRegistry.OfflineChanged -= BindMatch;
            UnbindMatch();
        }

        private void UnbindMatch()
        {
            if (bindings != null) bindings.Changed -= RefreshPrompt;
            if (player != null) player.OfflineJumped -= OnJumped;
            if (combat != null) combat.AttackExecuted -= OnAttack;
            match = null;
            player = null;
            combat = null;
            bindings = null;
            if (card != null) card.SetActive(false);
        }
    }
}
