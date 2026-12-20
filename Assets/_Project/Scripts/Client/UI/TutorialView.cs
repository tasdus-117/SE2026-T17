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
        private enum Step { Ready, Look, Move, Jump, Pickup, Approach, Hit, Transition, Timeout, Complete }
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
        private TMP_Text prompt, retryLabel, exitLabel;
        private Step step;
        private int island, shownSeconds = -1;
        private WeaponKind weapon;
        private double deadline, pausedAt;
        private bool startingClock;
        private float previousScale;
        private bool paused;
        private string instruction;
        private ClientAccountRuntime firstRunAccount;
        private long accountGeneration;
        private bool savingCompletion;
        private double retrySaveAt = double.PositiveInfinity;
        private string completionMessage;
        private bool Playing => step >= Step.Look && step <= Step.Hit;
        private bool Accepting => Playing && !paused && (startingClock || Time.realtimeSinceStartupAsDouble < deadline);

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
                break;
            }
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
            arena.Hit += OnHit;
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
            if (paused) return;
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
                deadline = Time.realtimeSinceStartupAsDouble + 30;
            }
            if (!Accepting) { EndAttempt(Step.Timeout); return; }
            RenderPrompt();
        }

        private void LateUpdate()
        {
            if (!Accepting) return;
            arena.Recover(weapon);
            if (!input.CanCollectGameplayInput) return;
            if (step == Step.Look && input.LookInput.sqrMagnitude > 0) looked = true;
            switch (step)
            {
                case Step.Look when looked && Quaternion.Angle(initialLook, view.rotation) > .2f:
                    SetStep(Step.Move); break;
                case Step.Move when input.WorldMoveInput.sqrMagnitude > 0 && Near(goal, .55f):
                    SetStep(Step.Jump); break;
                case Step.Pickup when arena.Equipped != WeaponKind.Unarmed:
                    weapon = arena.Equipped;
                    SetStep(weapon == WeaponKind.Broom ? Step.Approach : Step.Hit); break;
                case Step.Approach when Near(arena.Target, 1.6f):
                    SetStep(Step.Hit); break;
            }
        }

        private bool Near(Vector3 point, float range) => Vector3.ProjectOnPlane(arena.Player.position - point, Vector3.up).sqrMagnitude <= range * range;
        private void OnJump()
        {
            if (Accepting && step == Step.Jump && input.CanCollectGameplayInput) SetStep(Step.Hit);
        }

        private void OnHit(AttackExecutedEvent hit)
        {
            if (!Accepting || step != Step.Hit || hit.Kind != weapon || hit.StageIndex != island) return;
            if (weapon == WeaponKind.Slipper ? !hit.IsThrow || island == 1 && SlipperChargeRules.BaseThrowDamage(hit.ChargeFraction) < 2 : hit.IsThrow) return;
            // Close synchronously. Release flight objects after the physics callback unwinds.
            SetStep(Step.Transition);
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
            Refresh();
            var point = next == Step.Move || next == Step.Jump ? goal : next == Step.Pickup ? arena.PickupPoint : arena.Target;
            marker.enabled = Playing;
            if (Playing)
            {
                marker.positionCount = 32;
                for (int i = 0; i < 32; i++)
                {
                    float angle = i * Mathf.PI / 16;
                    marker.SetPosition(i, OnFloor(point + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * .55f));
                }
            }
            var controls = Playing ? LessonInput.Look : 0;
            if (Playing && next != Step.Look) controls |= LessonInput.Move;
            if (next == Step.Jump) controls |= LessonInput.Jump;
            if (next == Step.Hit) controls |= weapon == WeaponKind.Slipper ? LessonInput.Charge : LessonInput.Attack;
            input.SetLessonInput(controls);
            input.SetGameplayAllowed(Playing);
            player.SetGameplayAllowed(Playing);
            if (next != Step.Transition) arena.SetActive(Playing);
        }

        private void OnPause()
        {
            bool next = menu.IsPaused;
            if (next == paused) return;
            paused = next;
            if (paused)
            {
                pausedAt = Time.realtimeSinceStartupAsDouble;
                previousScale = Time.timeScale;
                Time.timeScale = 0;
            }
            else
            {
                if (Playing && !startingClock) deadline += Time.realtimeSinceStartupAsDouble - pausedAt;
                Time.timeScale = previousScale;
            }
            card.SetActive(!paused);
            choices.SetActive(!paused && (step == Step.Complete || step == Step.Timeout));
        }

        private void Refresh()
        {
            instruction = step switch
            {
                Step.Look => "Move the mouse to look around.",
                Step.Move => $"Walk to the yellow ring ({Key("move_up")} / {Key("move_left")} / {Key("move_down")} / {Key("move_right")}).",
                Step.Jump => $"Press {Key("jump")} to jump.",
                Step.Pickup => "Walk over to pick up " + (island == 4 ? "a weapon of your choice." : "the " + (island == 1 ? "Slipper." : island == 2 ? "Broom." : "FishGun.")),
                Step.Approach => "Walk up to the practice target.",
                Step.Hit when weapon == WeaponKind.Slipper => $"Aim at the target. Hold {Key("charge")} for a second, then release.",
                Step.Hit => $"Aim at the target and press {Key("attack")} to " + (weapon == WeaponKind.FishGun ? "shoot." : "hit it."),
                Step.Timeout => "Time is up",
                Step.Complete => completionMessage ?? "Tutorial Complete",
                Step.Transition => "Island complete",
                _ => "Get ready"
            };
            shownSeconds = -1;
            RenderPrompt();
        }

        private void RenderPrompt()
        {
            int seconds = startingClock ? 30 : Playing ? Mathf.Clamp(Mathf.CeilToInt((float)(deadline - Time.realtimeSinceStartupAsDouble)), 0, 30) : 0;
            if (seconds == shownSeconds) return;
            shownSeconds = seconds;
            prompt.text = Playing ? $"Island {island + 1}/5   {seconds}s\n{instruction}" : instruction;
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
            prompt.alignment = TextAlignmentOptions.Center;
            prompt.textWrappingMode = TextWrappingModes.Normal;
            prompt.enableAutoSizing = true;
            prompt.fontSizeMin = 20;
            prompt.fontSizeMax = 28;
            prompt.richText = false;
            prompt.raycastTarget = false;
            choices = new GameObject("Tutorial actions", typeof(RectTransform));
            var group = (RectTransform)choices.transform;
            group.SetParent(canvas.transform, false);
            group.anchorMin = group.anchorMax = new Vector2(.5f, .5f);
            retryLabel = AddButton(group, -140, Retry);
            exitLabel = AddButton(group, 140, SceneNavigation.LoadMainMenu);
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
            if (input != null) input.LessonOpen = null;
            if (player != null) player.OfflineJumped -= OnJump;
            if (arena != null) arena.Hit -= OnHit;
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
