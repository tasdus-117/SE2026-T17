using System;
using System.Linq;
using System.Net.Http;
using SmallArena.Domain;
using SmallArena.Input;
using SmallArena.Client.Presentation;
using SmallArena.Networking;
using SmallArena.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using LessonInput = SmallArena.Input.PlayerInputHandler.LessonInput;

namespace SmallArena.Client.UI
{
    [DisallowMultipleComponent]
    public sealed class TutorialView : MonoBehaviour
    {
        private enum Step
        {
            Ready, Look, Move, Sprint, RecoverStamina, Jump, PrimarySlap, SlapCombo, Pickup, QuickThrow,
            RearmSlipper, ChargedThrow, Approach, BroomHit, ReadyThrow, Throw, FishGunHit, Transition, Timeout, Complete
        }
        private const int IslandSeconds = 30;
        private const float SprintDistance = 1.25f;
        private ITutorialArena arena;
        private PlayerController player;
        private BeanVisual playerVisual;
        private PlayerInputHandler input;
        private InGameMenuController menu;
        private Transform view;
        private Quaternion initialLook;
        private bool looked;
        private Vector3 goal;
        private LineRenderer marker, boundary;
        private Material ink;
        private GameObject card, choices;
        private TMP_Text prompt, explanation, status, retryLabel, exitLabel;
        private Step step;
        private int island, shownSeconds = -1;
        private bool shownNeutralHint;
        private WeaponKind weapon;
        private double deadline, suspendedAt;
        private bool startingClock;
        private float previousScale;
        private bool paused, unfocused, applicationPaused;
        private float sprintDistance, lastStamina;
        private ClientAccountRuntime firstRunAccount;
        private long accountGeneration;
        private bool savingCompletion;
        private double retrySaveAt = double.PositiveInfinity;
        private string completionMessage;
        private bool Playing => step >= Step.Look && step < Step.Transition;
        private bool Suspended => paused || unfocused || applicationPaused;
        private bool Accepting => Playing && !Suspended && (startingClock || Time.realtimeSinceStartupAsDouble < deadline);

        internal void TrackFirstRun(ClientAccountRuntime account, long generation)
        {
            firstRunAccount = account;
            accountGeneration = generation;
        }

        private void Awake()
        {
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                var entry = root.GetComponentInChildren<ITutorialEntry>();
                if (entry == null) continue;
                arena = entry.BeginTraining();
                if (arena != null) break;
            }
            if (arena == null) enabled = false;
        }

        private void Start()
        {
            player = arena.Player.GetComponent<PlayerController>();
            playerVisual = player.GetComponentInChildren<BeanVisual>();
            playerVisual.UseStandaloneLifecycle();
            input = arena.Player.GetComponent<PlayerInputHandler>();
            menu = FindAnyObjectByType<InGameMenuController>();
            view = Camera.main.transform;
            input.LessonOpen = () => Accepting;
            BuildHud();
            ink = new Material(Shader.Find("Sprites/Default"));
            boundary = MakeLine("Practice boundary", new Color(.15f, .85f, .9f));
            marker = MakeLine("Objective marker", Color.yellow);
            player.OfflineJumped += OnJump;
            arena.Attack += OnAttack;
            arena.Contact += OnContact;
            input.GameplayInvalidated += OnInputInvalidated;
            menu.PauseChanged += OnPause;
            ClientKeybindService.Shared.Changed += Refresh;
            BeginIsland();
        }

        private void BeginIsland()
        {
            arena.Prepare(island);
            weapon = WeaponKind.Unarmed;
            goal = arena.Spawn + Vector3.forward * 1.5f;
            initialLook = view.rotation;
            looked = false;
            var center = arena.Spawn + Vector3.forward * 2;
            boundary.positionCount = 64;
            for (int i = 0; i < 64; i++)
            {
                Vector3 corner = Corner(i / 16), next = Corner((i / 16 + 1) % 4);
                boundary.SetPosition(i, OnFloor(center + Vector3.Lerp(corner, next, i % 16 / 16f)));
            }
            boundary.enabled = true;
            choices.SetActive(false);
            SetStep(Step.Ready);
        }

        private static Vector3 Corner(int i) => new Vector3(i < 2 ? -2.8f : 2.8f, 0, i == 0 || i == 3 ? -3.8f : 3.8f);
        private static Vector3 OnFloor(Vector3 p) => new Vector3(p.x, (float)ArenaTerrain.Height(p.x, p.z) + .12f, p.z);

        private void Update()
        {
            if (Time.realtimeSinceStartupAsDouble >= retrySaveAt) SaveCompletion();
            if (Suspended) return;
            if (step == Step.Transition)
            {
                // Keep gameplay locked while the winning swing finishes on the current island.
                if (playerVisual.CombatPoseActive) return;
                if (++island == MatchStageRules.TotalStages) EndAttempt(Step.Complete);
                else BeginIsland();
                return;
            }
            if (step == Step.Ready)
            {
                startingClock = true;
                SetStep(island == 0 ? Step.Look : Step.Pickup);
                return;
            }
            if (!Playing) return;
            if (startingClock && input.CanCollectGameplayInput)
            {
                startingClock = false;
                deadline = Time.realtimeSinceStartupAsDouble + IslandSeconds;
            }
            if (!Accepting) { EndAttempt(Step.Timeout); return; }
            RenderPrompt();
        }

        private void LateUpdate()
        {
            if (!Accepting) return;
            if (arena.Recover(weapon))
            {
                input.SetLessonInput(ControlsFor(step));
                if (step == Step.RecoverStamina) SetStep(Step.Sprint);
                return;
            }
            if (!input.CanCollectGameplayInput) return;
            if (step == Step.Look && input.LookInput.sqrMagnitude > 0) looked = true;
            switch (step)
            {
                case Step.Look when looked && Quaternion.Angle(initialLook, view.rotation) > .2f:
                    SetStep(Step.Move); break;
                case Step.Move when input.WorldMoveInput.sqrMagnitude > 0 && Near(goal, .55f):
                    SetStep(Step.Sprint); break;
                case Step.Sprint:
                    sprintDistance += player.OfflineSprintDistance;
                    if (sprintDistance >= SprintDistance) SetStep(Step.RecoverStamina);
                    break;
                case Step.RecoverStamina:
                    if (player.Stamina > lastStamina) SetStep(Step.Jump);
                    lastStamina = player.Stamina;
                    break;
                case Step.Pickup when arena.Equipped != WeaponKind.Unarmed:
                    weapon = arena.Equipped;
                    arena.LockWeaponChoice();
                    SetStep(weapon switch
                    {
                        WeaponKind.Broom => Step.Approach,
                        WeaponKind.FishGun => Step.FishGunHit,
                        _ => island == 1 ? Step.QuickThrow : Step.ChargedThrow
                    });
                    break;
                case Step.RearmSlipper when arena.Equipped == weapon && !arena.IsAttackBusy && !playerVisual.CombatPoseActive:
                    SetStep(Step.ChargedThrow); break;
                case Step.Approach when Near(arena.Target, 1.6f):
                    SetStep(Step.BroomHit); break;
                case Step.ReadyThrow when arena.Equipped == weapon && !arena.IsAttackBusy && !playerVisual.CombatPoseActive:
                    SetStep(Step.Throw); break;
            }
        }

        private bool Near(Vector3 point, float range) => Vector3.ProjectOnPlane(arena.Player.position - point, Vector3.up).sqrMagnitude <= range * range;
        private void OnJump()
        {
            if (Accepting && step == Step.Jump && input.CanCollectGameplayInput) SetStep(Step.PrimarySlap);
        }

        private void OnInputInvalidated()
        {
            arena.InvalidateInput();
            sprintDistance = 0f;
        }

        private void OnAttack(AttackExecutedEvent action)
        {
            if (!Accepting || !input.CanCollectGameplayInput || !action.IsThrow || action.Kind != weapon
                || arena.Equipped != WeaponKind.Unarmed) return;
            if (step == Step.QuickThrow && action.ChargeFraction == 0f) SetStep(Step.RearmSlipper);
            else if (step == Step.Throw) SetStep(Step.Transition);
        }

        private void OnContact(AttackExecutedEvent hit)
        {
            if (!Accepting || !input.CanCollectGameplayInput || hit.Kind != weapon || hit.StageIndex != island) return;
            bool landed = hit.Damage > 0 && (hit.Outcome == HitOutcome.Normal || hit.Outcome == HitOutcome.Buffed);
            switch (step)
            {
                case Step.PrimarySlap when !hit.IsThrow && landed && hit.ComboStep != SlapComboStep.DoubleClap:
                    SetStep(Step.SlapCombo); break;
                case Step.SlapCombo when !hit.IsThrow && hit.ComboStep == SlapComboStep.DoubleClap:
                    if (landed) SetStep(Step.Transition);
                    else explanation.text = "Double clap missed. Face the target and try three even taps again.";
                    break;
                case Step.ChargedThrow when hit.IsThrow:
                    if (landed && SlipperChargeRules.BaseThrowDamage(hit.ChargeFraction) >= 2) SetStep(Step.Transition);
                    else explanation.text = landed ? "Hold longer. Let the charge meter fill, then release."
                        : "Aim at the target, fill the charge meter, then release. A Slipper returns for each try.";
                    break;
                case Step.BroomHit when !hit.IsThrow && landed:
                    SetStep(island == 2 ? Step.ReadyThrow : Step.Transition); break;
                case Step.FishGunHit when !hit.IsThrow && landed:
                    SetStep(Step.Transition); break;
            }
        }

        private void EndAttempt(Step result)
        {
            arena.Clear();
            boundary.enabled = false;
            SetStep(result);
            retryLabel.text = result == Step.Timeout ? "Retry Island" : "Replay Tutorial";
            exitLabel.text = result == Step.Timeout ? "Leave Tutorial" : "Return to Main Menu";
            choices.SetActive(true);
            SceneNavigation.ShowMenuCursor();
            if (result == Step.Complete && firstRunAccount != null) SaveCompletion();
        }

        private async void SaveCompletion()
        {
            if (savingCompletion) return;
            retrySaveAt = double.PositiveInfinity;
            var account = firstRunAccount;
            if (account == null || !account.OnlineAuthorized || account.Auth == null
                || account.Store.CurrentAtGeneration(accountGeneration) == null)
            {
                SetCompletionMessage("Could not save progress. Sign in again to retry the Tutorial.");
                return;
            }

            savingCompletion = true;
            SetCompletionMessage("Tutorial Complete\nSaving progress...");
            try
            {
                await account.Auth.CompleteFirstRunTutorialAsync(accountGeneration);
                if (this == null) return;
                firstRunAccount = null;
                SetCompletionMessage("Tutorial Complete\nProgress saved.");
            }
            catch (Exception failure) when (failure is ClientServiceException || failure is HttpRequestException
                || failure is OperationCanceledException || failure is ObjectDisposedException)
            {
                var current = account != null && account.Store.CurrentAtGeneration(accountGeneration) != null;
                if (this == null)
                {
                    if (current) NotificationBannerView.Show(NotificationSeverity.Warning,
                        "Could not save Tutorial progress. Sign in again to retry the Tutorial.");
                    return;
                }
                var status = (failure as ClientServiceException)?.Status;
                if (current && (status == null || status == 429 || status >= 500))
                {
                    retrySaveAt = Time.realtimeSinceStartupAsDouble + Math.Max(5, (failure as ClientServiceException)?.RetryAfterSeconds ?? 0);
                    SetCompletionMessage("Could not save progress. Retrying while you stay here.");
                }
                else SetCompletionMessage("Could not save progress. Sign in again to retry the Tutorial.");
            }
            finally { savingCompletion = false; }
        }

        private void SetCompletionMessage(string value)
        {
            completionMessage = value;
            if (step == Step.Complete) Refresh();
        }

        private void Retry()
        {
            if (paused || step != Step.Complete && step != Step.Timeout) return;
            if (step == Step.Complete) island = 0;
            BeginIsland();
        }

        private void SetStep(Step next)
        {
            step = next;
            lastStamina = player.Stamina;
            Refresh();
            var point = next switch
            {
                Step.Move => goal,
                Step.Sprint => goal + Vector3.forward * SprintDistance,
                Step.Pickup => arena.PickupPoint,
                _ => arena.Target
            };
            marker.enabled = Playing && next != Step.Look && next != Step.RecoverStamina && next != Step.Jump;
            if (marker.enabled)
            {
                marker.positionCount = 32;
                for (int i = 0; i < 32; i++)
                {
                    float angle = i * Mathf.PI / 16;
                    marker.SetPosition(i, OnFloor(point + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * .55f));
                }
            }
            input.SetLessonInput(ControlsFor(next));
            input.SetGameplayAllowed(Playing);
            player.SetGameplayAllowed(Playing);
            if (next != Step.Transition) arena.SetActive(Playing);
        }

        private LessonInput ControlsFor(Step current)
        {
            if (!Playing) return 0;
            if (current == Step.Look) return LessonInput.Look;
            return LessonInput.Look | LessonInput.Move | (current switch
            {
                Step.Sprint => LessonInput.Sprint,
                Step.Jump => LessonInput.Jump,
                Step.PrimarySlap or Step.QuickThrow or Step.BroomHit or Step.FishGunHit => LessonInput.Attack,
                Step.SlapCombo or Step.ChargedThrow => LessonInput.Secondary,
                Step.Throw => LessonInput.Throw,
                _ => 0
            });
        }

        private void OnPause()
        {
            bool next = menu.IsPaused;
            if (next == paused) return;
            bool wasSuspended = Suspended;
            paused = next;
            if (paused)
            {
                previousScale = Time.timeScale;
                Time.timeScale = 0;
            }
            else Time.timeScale = previousScale;
            UpdateClockSuspension(wasSuspended);
            card.SetActive(!paused);
            choices.SetActive(!paused && (step == Step.Complete || step == Step.Timeout));
        }

        private void OnApplicationFocus(bool focused)
        {
            bool wasSuspended = Suspended;
            unfocused = !focused;
            UpdateClockSuspension(wasSuspended);
        }

        private void OnApplicationPause(bool value)
        {
            bool wasSuspended = Suspended;
            applicationPaused = value;
            UpdateClockSuspension(wasSuspended);
        }

        private void UpdateClockSuspension(bool wasSuspended)
        {
            if (Suspended == wasSuspended) return;
            var now = Time.realtimeSinceStartupAsDouble;
            if (Suspended) suspendedAt = now;
            else if (Playing && !startingClock) deadline += now - suspendedAt;
        }

        private void Refresh()
        {
            (string action, string detail) = step switch
            {
                Step.Look => ("Move the mouse to look around", "The camera turns around you. The crosshair shows where you aim."),
                Step.Move => ($"Walk to the yellow ring [{Key("move_up")} / {Key("move_left")} / {Key("move_down")} / {Key("move_right")}]",
                    "Movement follows the camera. Esc opens Match Menu and Settings → Keybind."),
                Step.Sprint => ($"Hold [{Key("sprint")}] while moving to sprint", "Sprint moves you faster and drains the stamina bar at the top left."),
                Step.RecoverStamina => ($"Release [{Key("sprint")}] and watch the stamina bar", "Stamina starts refilling after a short pause. An empty bar locks sprint until it recovers enough."),
                Step.Jump => ($"Press [{Key("jump")}] to jump", "Jump from the ground to clear obstacles."),
                Step.PrimarySlap => ($"Get close and press [{Key("attack")}] to slap", "Face the target and land a primary slap within reach."),
                Step.SlapCombo => ($"Tap [{Key("charge")}] three times in rhythm", "Face the target and leave about a third of a second between taps. The third is a stronger double clap."),
                Step.Pickup => (island == 4 ? "Walk up to a Slipper, Broom or FishGun" : $"Walk up to the {(island == 1 ? "Slipper" : island == 2 ? "Broom" : "FishGun")}",
                    "You pick up nearby equipment automatically with an empty hand. Check the weapon slot at bottom left."),
                Step.QuickThrow => ($"Press [{Key("attack")}] to quick-throw the Slipper", "Primary launches it immediately. A practice Slipper returns for the charged throw."),
                Step.RearmSlipper => ("Wait for the Slipper to return", "The weapon slot shows when it is ready for your next throw."),
                Step.ChargedThrow => ($"Hold [{Key("charge")}] to charge. Release to throw", "Aim at the target and fill the charge meter for a faster, harder throw."),
                Step.Approach => ("Walk up to the practice target", "Get within Broom reach before swinging."),
                Step.BroomHit => ($"Press [{Key("attack")}] to swing the Broom", "Face the target at close range. The weapon slot shows uses left and cooldown."),
                Step.ReadyThrow => ("Wait for the Broom to be ready", "Watch the weapon slot for the swing cooldown."),
                Step.Throw => ($"Press [{Key("throw")}] to throw the Broom", "Throw launches the held weapon forward and leaves your hand empty."),
                Step.FishGunHit => ($"Aim the crosshair and hold [{Key("attack")}] to fire", "FishGun fires as cooldown allows. Each shot spends ammo, even on a miss."),
                Step.Timeout => ("Time is up", "Retry this island or return to the Main Menu."),
                Step.Complete => (completionMessage ?? "Tutorial Complete", "Esc opens Match Menu · F11 toggles fullscreen · Hold Tab for the scoreboard during matches"),
                Step.Transition => ("Island complete", ""),
                _ => ("Get ready", "")
            };
            prompt.text = action;
            explanation.text = detail;
            shownSeconds = -1;
            RenderPrompt();
        }

        private void RenderPrompt()
        {
            var now = Suspended ? suspendedAt : Time.realtimeSinceStartupAsDouble;
            int seconds = startingClock ? IslandSeconds : Mathf.Clamp(Mathf.CeilToInt((float)(deadline - now)), 0, IslandSeconds);
            var showNeutralHint = Playing && input.AwaitingNeutralInput;
            if (seconds == shownSeconds && showNeutralHint == shownNeutralHint) return;
            shownSeconds = seconds;
            shownNeutralHint = showNeutralHint;
            var neutralHint = showNeutralHint ? "   ·   Release held controls" : "";
            status.text = Playing ? $"Island {island + 1}/{MatchStageRules.TotalStages}   ·   {seconds}s{neutralHint}" : "";
            status.color = seconds <= 10 ? PartyUiTheme.SoftCoralText : PartyUiTheme.DeepOcean;
        }

        private static string Key(string id) => ClientKeybindService.Shared.GetDisplayString(ClientKeybindService.Entries.First(entry => entry.Id == id));

        private LineRenderer MakeLine(string title, Color color)
        {
            var obj = new GameObject(title);
            obj.transform.SetParent(transform);
            var line = obj.AddComponent<LineRenderer>();
            line.sharedMaterial = ink;
            line.startColor = line.endColor = color;
            line.startWidth = line.endWidth = .08f;
            line.loop = true;
            return line;
        }
        private void BuildHud()
        {
            var canvasObject = new GameObject("Tutorial HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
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
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 0);
            rect.anchoredPosition = new Vector2(0, 124);
            rect.sizeDelta = new Vector2(760, 152);
            var image = card.GetComponent<Image>();
            PartyUiTheme.StyleCard(image);
            image.raycastTarget = false;

            status = AddHudLabel(rect, "Tutorial status", .76f, .94f, 18, 22);
            prompt = AddHudLabel(rect, "Tutorial prompt", .41f, .76f, 22, 32);
            explanation = AddHudLabel(rect, "Tutorial explanation", .07f, .41f, 18, 23);
            choices = new GameObject("Tutorial actions", typeof(RectTransform));
            var group = (RectTransform)choices.transform;
            group.SetParent(canvas.transform, false);
            group.anchorMin = group.anchorMax = new Vector2(.5f, .5f);
            retryLabel = AddButton(group, -140, Retry);
            exitLabel = AddButton(group, 140, SceneNavigation.LoadMainMenu);
        }

        private static TMP_Text AddHudLabel(RectTransform parent, string name, float bottom, float top, int minSize, int maxSize)
        {
            var label = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            var rect = label.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0, bottom);
            rect.anchorMax = new Vector2(1, top);
            rect.offsetMin = new Vector2(20, 0);
            rect.offsetMax = new Vector2(-20, 0);
            label.color = PartyUiTheme.DeepOcean;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.enableAutoSizing = true;
            label.fontSizeMin = minSize;
            label.fontSizeMax = maxSize;
            label.richText = false;
            label.raycastTarget = false;
            return label;
        }

        private static TMP_Text AddButton(RectTransform parent, float x, UnityEngine.Events.UnityAction click)
        {
            var obj = new GameObject("Action", typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)obj.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(260, 66);
            rect.anchoredPosition = new Vector2(x, 0);
            PartyUiTheme.StyleCard(obj.GetComponent<Image>());
            var button = obj.GetComponent<Button>();
            button.onClick.AddListener(click);
            ClientAudioController.RegisterButton(button);
            var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            label.rectTransform.SetParent(rect, false);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = 28;
            label.color = PartyUiTheme.DeepOcean;
            label.raycastTarget = false;
            return label;
        }

        private void OnDisable()
        {
            if (input != null)
            {
                input.GameplayInvalidated -= OnInputInvalidated;
                input.LessonOpen = null;
                input.SetGameplayAllowed(false);
            }
            if (player != null)
            {
                player.OfflineJumped -= OnJump;
                player.SetGameplayAllowed(false);
            }
            if (arena != null)
            {
                arena.Attack -= OnAttack;
                arena.Contact -= OnContact;
                if (arena is UnityEngine.Object owner && owner != null) arena.Clear();
            }
            if (menu != null) menu.PauseChanged -= OnPause;
            ClientKeybindService.Shared.Changed -= Refresh;
            if (paused) Time.timeScale = previousScale;
        }

        private void OnDestroy()
        {
            if (ink != null) Destroy(ink);
        }
    }
}
