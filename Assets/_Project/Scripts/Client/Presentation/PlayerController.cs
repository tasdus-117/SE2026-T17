using Mirror;
using SmallArena.Networking;
using SmallArena.Input;
using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Client
{
    /// <summary>Local character locomotion from input intent; no combat or match rules.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterController), typeof(PlayerInputHandler))]
    public sealed class PlayerController : MonoBehaviour, IMovementReadiness, IMatchEndParticipant, IMatchGameplayParticipant, ISprintStateSource, IOfflineMovement
    {
        [SerializeField] private CharacterController characterController;
        [SerializeField] private PlayerInputHandler inputHandler;
        [SerializeField] private float moveSpeed = 5.0f;
        [SerializeField] private float jumpHeight = 1.2f;
        [SerializeField] private float gravity = -20.0f;
        [SerializeField] private float groundedGravity = -2.0f;

        private float verticalVelocity;
        private bool gameplayAllowed;
        private NetworkIdentity netIdentity;
        private NetworkMovement networkMovement;
        private ICombatPresentationSource combatPresentation;
        private ICombatMotionSource motionSource;
        private readonly CombatImpulse impulse = new CombatImpulse();
        private void AcceptImpulse(float x, float z, bool recoil, float speed, float duration)
        {
            if (netIdentity != null) return;
            if (!recoil && speed > 0f && duration > 0f) impulse.Push(x, z, Time.timeAsDouble, speed, duration);
            else impulse.Push(x, z, Time.timeAsDouble, recoil);
        }

        public bool IsMovementReady => isActiveAndEnabled && characterController != null
            && characterController.enabled && inputHandler != null && inputHandler.IsInputReady;
        private readonly SprintStamina stamina = new SprintStamina();
        public bool IsSprinting { get; private set; }
        internal float OfflineSprintDistance { get; private set; }
        public float Stamina => netIdentity != null ? (networkMovement != null ? networkMovement.Stamina : 0f) : (float)stamina.Current;
        public bool IsExhausted => netIdentity != null ? (networkMovement != null && networkMovement.IsExhausted) : stamina.Exhausted;
        public bool StaminaVisible => isActiveAndEnabled && (netIdentity != null
            ? networkMovement != null && networkMovement.CanAct : gameplayAllowed);
        internal event System.Action OfflineJumped;

        public bool TrySpendStamina(double cost)
        {
            if (!stamina.TrySpend(cost)) return false;
            if (stamina.Exhausted) IsSprinting = false;
            return true;
        }

        public void EndMatch() { IsSprinting = false; enabled = false; }
        public void SetGameplayAllowed(bool allowed)
        {
            gameplayAllowed = allowed;
            if (!allowed) { IsSprinting = false; verticalVelocity = 0; impulse.Clear(); }
        }

        public void ResetMotionForTeleport()
        {
            stamina.Reset();
            IsSprinting = false;
            OfflineSprintDistance = 0f;
            verticalVelocity = 0;
            impulse.Clear();
        }

        private void Reset() => BindComponents();

        private void Awake() => BindComponents();

        private void OnEnable() { IsSprinting = false; verticalVelocity = 0f; impulse.Clear(); if (motionSource != null) motionSource.ImpulseAccepted += AcceptImpulse; }
        private void OnDisable() { IsSprinting = false; if (motionSource != null) motionSource.ImpulseAccepted -= AcceptImpulse; impulse.Clear(); }

        private void BindComponents()
        {
            netIdentity = GetComponent<NetworkIdentity>();
            networkMovement = GetComponent<NetworkMovement>();
            combatPresentation = GetComponent<ICombatPresentationSource>();
            motionSource = GetComponent<ICombatMotionSource>();
            if (characterController == null) characterController = GetComponent<CharacterController>();
            if (inputHandler == null) inputHandler = GetComponent<PlayerInputHandler>();
        }

        private void Update()
        {
            OfflineSprintDistance = 0f;
            if (netIdentity != null)
            {
                IsSprinting = netIdentity.isLocalPlayer && networkMovement != null && networkMovement.IsSprinting;
                if (netIdentity.isLocalPlayer && networkMovement != null)
                    networkMovement.SubmitInput(inputHandler.WorldMoveInput, inputHandler.ConsumeJumpPressed(), inputHandler.SprintHeld);
                return;
            }
            // Keep input/readiness initialized, but discard jump intent while startup is blocked.
            if (!gameplayAllowed || !characterController.enabled) { IsSprinting = false; inputHandler.ConsumeJumpPressed(); return; }
            var moveInput = inputHandler.WorldMoveInput;
            var sprinting = stamina.Step(inputHandler.SprintHeld, moveInput.x, moveInput.y, Time.deltaTime);
            IsSprinting = sprinting;
            var speed = sprinting ? moveSpeed * (float)SprintRules.SpeedMultiplier : moveSpeed;
            var moveDir = new Vector3(moveInput.x, 0f, moveInput.y) * speed;
            if (moveDir.sqrMagnitude > .000001f && (combatPresentation == null || !combatPresentation.AttackPoseActive))
                transform.rotation = Quaternion.LookRotation(moveDir);

            // Consume even in the air: an ignored press must not jump on landing.
            var jumpPressed = inputHandler.ConsumeJumpPressed();

            var grounded = characterController.isGrounded;
            if (grounded && verticalVelocity < 0f) verticalVelocity = groundedGravity;
            var effectiveJumpHeight = sprinting ? jumpHeight * (float)SprintRules.JumpHeightMultiplier : jumpHeight;
            var jumped = grounded && jumpPressed;
            if (jumped) verticalVelocity = Mathf.Sqrt(2f * effectiveJumpHeight * Mathf.Abs(gravity));

            verticalVelocity += gravity * Time.deltaTime;
            var motion = (moveDir + Vector3.up * verticalVelocity) * Time.deltaTime;
            var push = impulse.Step(Time.timeAsDouble, Time.deltaTime);
            motion += new Vector3((float)push.X, 0, (float)push.Z);
            var before = transform.position;
            var collisions = characterController.Move(motion);
            if (sprinting) OfflineSprintDistance = Mathf.Max(0f, Vector3.Dot(transform.position - before, moveDir.normalized));
            if (jumped) OfflineJumped?.Invoke();
            if ((collisions & CollisionFlags.Above) != 0 && verticalVelocity > 0f)
                verticalVelocity = 0f;
        }
    }
}
