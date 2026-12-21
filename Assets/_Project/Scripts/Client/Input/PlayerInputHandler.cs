using System;
using Mirror;
using SmallArena.Networking;
using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;
using System.Collections.Generic;
using SmallArena.Client;

namespace SmallArena.Input
{
    /// <summary>Keyboard actions to intent only. Consumers own match, movement and combat rules.</summary>
    [DisallowMultipleComponent]
    public sealed class PlayerInputHandler : MonoBehaviour, IWeaponInputSource, ISlipperInputSource, IAimTargetSource, IMatchEndParticipant, IMatchGameplayParticipant
    {
        [SerializeField] private InputActionAsset inputActions;

        private InputActionAsset ownedActions;
        private InputActionMap gameplay;
        private InputAction move;
        private InputAction jump;
        private InputAction punch;
        private InputAction interact;
        private InputAction throwWeapon;
        private InputAction sprint;
        private InputAction chargeThrow;
        private bool throwPressed;
        private bool jumpPressed;
        private bool punchPressed;
        private bool mousePunchPressed;
        private bool secondaryPressed;
        private Mouse punchMouse;
        private readonly List<RaycastResult> uiHits = new List<RaycastResult>();
        private EventSystem pointerEventSystem;
        private PointerEventData pointerEventData;
        private Camera aimCamera;
        private bool interactPressed;
        private NetworkIdentity netIdentity;
        [Flags]
        internal enum LessonInput
        {
            Look = 1, Move = 2, Jump = 4, Pickup = 8, Attack = 16, Secondary = 32, Sprint = 64, Throw = 128,
            All = Look | Move | Jump | Pickup | Attack | Secondary | Sprint | Throw
        }
        internal Func<bool> LessonOpen { get; set; }
        private LessonInput lesson = LessonInput.All;
        private bool Allows(LessonInput action) => (lesson & action) != 0;
        internal void SetLessonInput(LessonInput next)
        {
            lesson = next;
            InvalidateContext();
        }
        private bool menuInputBlocked;
        private bool focused = true;
        private bool paused;
        private bool requireNeutral;
        // A scene coordinator can gate startup without making standalone adapters depend on that coordinator.
        private bool gameplayAllowed = true;
        private ArenaNetworkManager sessionManager;
        public event Action GameplayInvalidated;
        public event Action AvailabilityChanged;
        public bool IsMenuInputBlocked => menuInputBlocked;
        internal bool AwaitingNeutralInput => requireNeutral;

        private Vector2 moveInput;
        private NetworkHealth lifecycle;
        private bool GameplayContextAllowsInput => gameplayAllowed && (sessionManager == null || sessionManager.ClientBaselineReady)
            && (lifecycle == null || !lifecycle.IsLifecycleBound || lifecycle.CanAct);
        private bool LifecycleAllowsInput => !requireNeutral && GameplayContextAllowsInput && (LessonOpen == null || LessonOpen());
        public Vector2 MoveInput { get => LifecycleAllowsInput && Allows(LessonInput.Move) ? moveInput : Vector2.zero; private set => moveInput = value; }
        public Vector2 WorldMoveInput => CameraAim.Move(MoveInput, AimCamera);
        public bool SprintHeld => Allows(LessonInput.Sprint) && CanCollectGameplayInput && sprint != null && sprint.IsPressed();
        public bool CanLookCamera => Allows(LessonInput.Look) && (lesson == LessonInput.All || LifecycleAllowsInput) && isActiveAndEnabled && CanReadInput && focused && !paused && !menuInputBlocked && !PointerOverUI();
        public Vector2 LookInput => CanLookCamera && Mouse.current != null
            ? Mouse.current.delta.ReadValue() : Vector2.zero;
        private Camera AimCamera { get { if (aimCamera == null) aimCamera = Camera.main; return aimCamera; } }
        public bool TryReadAim(out float x, out float z)
        {
            x = z = 0;
            if (!CanCollectGameplayInput || !CameraAim.TryDirection(AimCamera, out var direction)) return false;
            x = direction.x; z = direction.z; return true;
        }
        public bool TryReadAim3D(out Vector3 direction)
            => TryReadAim3D(out direction, out _);
        public bool TryReadAim3D(out Vector3 direction, out float distance)
        {
            direction = Vector3.zero;
            distance = 0;
            return CanCollectGameplayInput && CameraAim.TryAim(AimCamera, transform.position + NetworkCombat.ShotMuzzleOffset,
                transform, out direction, out distance);
        }
        public bool TryReadAimTarget(out Vector3 target)
        {
            target = transform.position + NetworkCombat.ShotMuzzleOffset;
            return CanCollectGameplayInput && CameraAim.TryTarget(AimCamera, target, transform, out target);
        }
        public bool TryReadAim3D(out float x, out float y, out float z)
        {
            x = y = z = 0f;
            if (!TryReadAim3D(out var direction)) return false;
            x = direction.x; y = direction.y; z = direction.z;
            return true;
        }
        public bool IsInputReady => isActiveAndEnabled && CanReadInput && ownedActions != null;
        public bool CanCaptureCursor => lesson != 0 && IsInputReady && focused && !paused && !menuInputBlocked
            && gameplay != null && gameplay.enabled;
        public bool CanCollectGameplayInput => CanCaptureCursor && LifecycleAllowsInput;
        private bool CanReadInput => netIdentity == null || netIdentity.isLocalPlayer;
        private bool CanEnableGameplay => CanReadInput && focused && !paused;

        public void EndMatch() => enabled = false;
        public void SetGameplayAllowed(bool allowed)
        {
            if (gameplayAllowed == allowed) return;
            gameplayAllowed = allowed;
            InvalidateContext();
        }

        public void SetMenuInputBlocked(bool blocked)
        {
            if (menuInputBlocked == blocked) return;
            menuInputBlocked = blocked;
            if (blocked) DisableGameplay();
            else if (isActiveAndEnabled && CanEnableGameplay) EnableGameplay();
        }

        public bool TryReadHeldFire(out bool held)
        {
            held = false;
            if (!CanCollectGameplayInput || PointerOverUI()) return false;
            held = Allows(LessonInput.Attack) && punch != null && punch.IsPressed();
            return true;
        }

        public bool TryReadSecondaryHeld(out bool held)
        {
            held = false;
            if (!CanCollectGameplayInput || PointerOverUI()) return false;
            held = Allows(LessonInput.Secondary) && chargeThrow != null && chargeThrow.IsPressed();
            return true;
        }

        private void OnApplicationFocus(bool value)
        {
            focused = value;
            RefreshAvailability();
        }
        private void OnApplicationPause(bool value)
        {
            paused = value;
            RefreshAvailability();
        }
        private void RefreshAvailability()
        {
            DisableGameplay();
            if (isActiveAndEnabled && CanEnableGameplay && !menuInputBlocked) EnableGameplay();
        }

        public bool ConsumeJumpPressed() => Consume(ref jumpPressed) && Allows(LessonInput.Jump) && LifecycleAllowsInput;
        public bool ConsumePunchPressed() => ConsumePunchPressed(true);
        public bool ConsumeKeyboardAttackPressed() => ConsumePunchPressed(false);
        public bool ConsumeMousePunchPressed() => Consume(ref mousePunchPressed) && Allows(LessonInput.Attack) && LifecycleAllowsInput && !PointerOverUI();
        public bool ConsumeSecondaryPressed() => Consume(ref secondaryPressed) && Allows(LessonInput.Secondary) && LifecycleAllowsInput && !PointerOverUI();
        public bool ConsumePunchPressed(bool includeMouse)
        {
            var keyboard = Consume(ref punchPressed);
            var mouse = Consume(ref mousePunchPressed);
            return Allows(LessonInput.Attack) && LifecycleAllowsInput && (keyboard || includeMouse && mouse && !PointerOverUI());
        }
        private bool PointerOverUI()
        {
            var system = EventSystem.current;
            if (system == null) return false;
            // Run after input callbacks; querying UI there uses stale state and emits Input System warnings.
            if (system.IsPointerOverGameObject()) return true;
            var pointer = punchMouse ?? Mouse.current;
            if (pointer == null) return false;
            uiHits.Clear();
            if (pointerEventSystem != system)
            {
                pointerEventSystem = system;
                pointerEventData = new PointerEventData(system);
            }
            pointerEventData.Reset();
            pointerEventData.position = pointer.position.ReadValue();
            system.RaycastAll(pointerEventData, uiHits);
            return uiHits.Count != 0;
        }
        public bool ConsumeInteractPressed() => Consume(ref interactPressed) && Allows(LessonInput.Pickup) && LifecycleAllowsInput;
        public bool ConsumeThrowPressed() => Consume(ref throwPressed) && Allows(LessonInput.Throw) && CanCollectGameplayInput;

        /// <summary>Optional composition seam; call while inactive, before the first enable.</summary>
        public void Configure(InputActionAsset actions)
        {
            if (actions == null) throw new ArgumentNullException(nameof(actions));
            if (isActiveAndEnabled || ownedActions != null)
                throw new InvalidOperationException("Configure input before the component's first enable.");
            inputActions = actions;
        }

        private void Awake() { netIdentity = GetComponent<NetworkIdentity>(); lifecycle = GetComponent<NetworkHealth>(); }

        private void OnEnable()
        {
            ClearInput();
            sessionManager = NetworkManager.singleton as ArenaNetworkManager;
            if (sessionManager != null) sessionManager.ClientReconnectChanged += ReconnectChanged;
            if (lifecycle != null) lifecycle.OnLifecycleChanged += LifecycleChanged;
            NetworkPlayer.OnLocalPlayerSpawned += HandleLocalPlayerSpawned;
            NetworkPlayer.OnLocalPlayerDespawned += HandleLocalPlayerDespawned;
            ClientKeybindService.Shared.Changed += ReapplyKeybinds;
            if (CanEnableGameplay && !menuInputBlocked) EnableGameplay();
        }
        private void ReapplyKeybinds()
        {
            InvalidateContext();
            if (ownedActions != null) ClientKeybindService.Shared.ApplyTo(ownedActions);
        }

        private void HandleLocalPlayerSpawned(NetworkPlayer player)
        {
            if (player.gameObject == gameObject && CanEnableGameplay && !menuInputBlocked) EnableGameplay();
        }

        private void HandleLocalPlayerDespawned(NetworkPlayer player)
        {
            if (player.gameObject == gameObject) DisableGameplay();
        }

        private void EnableGameplay()
        {
            if (gameplay != null && gameplay.enabled) return;
            if (!EnsureActions())
            {
                enabled = false;
                return;
            }

            move.performed += OnMove;
            move.canceled += OnMove;
            jump.performed += OnJump;
            punch.performed += OnPunch;
            interact.performed += OnInteract;
            if (throwWeapon != null) throwWeapon.performed += OnThrow;
            if (chargeThrow != null) chargeThrow.performed += OnSecondary;
            gameplay.Enable();
            AvailabilityChanged?.Invoke();
        }

        private void OnDisable()
        {
            if (sessionManager != null) sessionManager.ClientReconnectChanged -= ReconnectChanged;
            if (lifecycle != null) lifecycle.OnLifecycleChanged -= LifecycleChanged;
            NetworkPlayer.OnLocalPlayerSpawned -= HandleLocalPlayerSpawned;
            NetworkPlayer.OnLocalPlayerDespawned -= HandleLocalPlayerDespawned;
            ClientKeybindService.Shared.Changed -= ReapplyKeybinds;
            DisableGameplay();
        }

        private void DisableGameplay()
        {
            requireNeutral = true;
            GameplayInvalidated?.Invoke();
            if (move != null) { move.performed -= OnMove; move.canceled -= OnMove; }
            if (jump != null) jump.performed -= OnJump;
            if (punch != null) punch.performed -= OnPunch;
            if (interact != null) interact.performed -= OnInteract;
            if (throwWeapon != null) throwWeapon.performed -= OnThrow;
            if (chargeThrow != null) chargeThrow.performed -= OnSecondary;
            gameplay?.Disable();
            ClearInput();
            AvailabilityChanged?.Invoke();
        }

        private void OnDestroy()
        {
            if (ownedActions != null)
            {
                ownedActions.Disable();
                Destroy(ownedActions);
            }
        }

        private bool EnsureActions()
        {
            if (ownedActions != null) return true;
            if (inputActions == null)
            {
                Debug.LogError("PlayerInputHandler requires an InputActionAsset before enabling.", this);
                return false;
            }

            // Each adapter owns its action state; shared project assets stay untouched.
            ownedActions = Instantiate(inputActions);
            gameplay = ownedActions.FindActionMap("Gameplay");
            move = gameplay?.FindAction("Move");
            jump = gameplay?.FindAction("Jump");
            punch = gameplay?.FindAction("Punch");
            interact = gameplay?.FindAction("Interact");
            throwWeapon = gameplay?.FindAction("Throw");
            sprint = gameplay?.FindAction("Sprint");
            chargeThrow = gameplay?.FindAction("ChargeThrow");
            if (move == null || move.type != InputActionType.Value || move.expectedControlType != "Vector2"
                || jump == null || jump.type != InputActionType.Button
                || punch == null || punch.type != InputActionType.Button
                || interact == null || interact.type != InputActionType.Button)
            {
                Debug.LogError("PlayerInputHandler requires Gameplay/Move (Vector2 Value), Jump, Punch and Interact (Button).", this);
                Destroy(ownedActions);
                ownedActions = null;
                return false;
            }

            // Initial movement performs its Value-action check; invalidated input waits for release.
            jump.wantsInitialStateCheck = false;
            punch.wantsInitialStateCheck = false;
            interact.wantsInitialStateCheck = false;
            if (throwWeapon != null) throwWeapon.wantsInitialStateCheck = false;
            if (sprint != null) sprint.wantsInitialStateCheck = false;
            if (chargeThrow != null) chargeThrow.wantsInitialStateCheck = false;
            ClientKeybindService.Shared.ApplyTo(ownedActions);
            return true;
        }

        private void OnMove(InputAction.CallbackContext context)
        {
            MoveInput = Vector2.ClampMagnitude(context.ReadValue<Vector2>(), 1f);
        }

        private void OnJump(InputAction.CallbackContext context)
        {
            if (context.ReadValueAsButton()) jumpPressed = true;
        }

        private void OnPunch(InputAction.CallbackContext context)
        {
            if (!context.ReadValueAsButton()) return;
            if (context.control.device is Mouse pointer) { mousePunchPressed = true; punchMouse = pointer; }
            else punchPressed = true;
        }

        private void OnInteract(InputAction.CallbackContext context)
        {
            if (context.ReadValueAsButton()) interactPressed = true;
        }
        private void OnThrow(InputAction.CallbackContext context) { if (context.ReadValueAsButton()) throwPressed = true; }
        private void OnSecondary(InputAction.CallbackContext context) { if (context.ReadValueAsButton()) secondaryPressed = true; }

        private void ReconnectChanged() => InvalidateContext();
        private void Update()
        {
            if (!requireNeutral || gameplay == null || !gameplay.enabled) return;
            if (HasHeldControl(move) || HasHeldControl(jump) || HasHeldControl(punch) || HasHeldControl(interact)
                || Mouse.current != null && (Mouse.current.leftButton.isPressed || Mouse.current.rightButton.isPressed)) return;
            if (HasHeldControl(throwWeapon) || HasHeldControl(sprint) || HasHeldControl(chargeThrow)) return;
            requireNeutral = false; ClearInput();
        }
        private static bool HasHeldControl(InputAction action)
        {
            if (action == null) return false;
            // Read bound devices directly: opposing keys cancel an action value, and enable checks run later.
            foreach (var control in action.controls)
                if (control.IsPressed()) return true;
            return false;
        }
        private void LifecycleChanged() => InvalidateContext();
        private void InvalidateContext()
        {
            requireNeutral = true;
            ClearInput();
            GameplayInvalidated?.Invoke();
            AvailabilityChanged?.Invoke();
        }

        private void ClearInput()
        {
            MoveInput = Vector2.zero;
            jumpPressed = false;
            punchPressed = false;
            mousePunchPressed = false;
            secondaryPressed = false;
            punchMouse = null;
            interactPressed = false;
            throwPressed = false;
        }

        private static bool Consume(ref bool pressed)
        {
            var result = pressed;
            pressed = false;
            return result;
        }
    }
}
