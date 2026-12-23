using Mirror;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Validation;
using UnityEngine;

namespace SmallArena.Server.Simulation
{
    /// <summary>Authoritative fixed-step character simulation. Commands never execute physics.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterController), typeof(NetworkMovement))]
    public sealed class ServerPlayerMovement : NetworkBehaviour
    {
        public const float MoveSpeed = 5f;
        public const float JumpHeight = 1.2f;
        public const float Gravity = -20f;
        public const float GroundedVelocity = -2f;
        public const double InputTimeout = 0.25d;

        private CharacterController character;
        private NetworkMovement bridge;
        private NetworkHealth health;
        private NetworkCombat combat;
        private Vector2 move;
        private float verticalVelocity;
        private bool pendingJump;
        private bool sprintIntent;
        private readonly SmallArena.Domain.SprintStamina stamina = new SmallArena.Domain.SprintStamina();
        private long staminaLife;
        private bool hasInput;
        private bool hasSequence;
        private uint lastSequence;
        private uint lastJumpSequence;
        private double lastInputTime;
        private readonly SmallArena.Domain.CombatImpulse impulse = new SmallArena.Domain.CombatImpulse();
        private void AcceptImpulse(float x, float z, bool recoil, float speed, float duration)
        {
            if (!recoil && speed > 0f && duration > 0f) impulse.Push(x, z, NetworkTime.localTime, speed, duration);
            else impulse.Push(x, z, NetworkTime.localTime, recoil);
        }

        public uint SimulationTick { get; private set; }
        public uint LastAcceptedSequence => lastSequence;
        public Vector2 AcceptedMove => move;
        public float VerticalVelocity => verticalVelocity;
        public bool IsSprinting { get; private set; }

        private void Awake()
        {
            character = GetComponent<CharacterController>();
            bridge = GetComponent<NetworkMovement>();
            health = GetComponent<NetworkHealth>();
            combat = GetComponent<NetworkCombat>();
        }

        public override void OnStartServer()
        {
            move = Vector2.zero;
            verticalVelocity = 0f;
            ClearIntent();
            hasSequence = false;
            lastSequence = lastJumpSequence = SimulationTick = 0;
            character.enabled = true;
            bridge.ServerInputReceived += ReceiveInput;
            health.ImpulseAccepted += AcceptImpulse;
            health.OnLifecycleChanged += LifecycleChanged;
            staminaLife = health.LifeId;
            stamina.Reset();
            bridge.PublishSprint(stamina, false);
        }

        public override void OnStartClient()
        {
            // Replica transforms (including the owner) are written only by NetworkTransform.
            if (!isServer) character.enabled = false;
        }

        public override void OnStopServer()
        {
            bridge.ServerInputReceived -= ReceiveInput;
            health.ImpulseAccepted -= AcceptImpulse;
            health.OnLifecycleChanged -= LifecycleChanged;
            ClearIntent();
        }

        private void LifecycleChanged()
        {
            impulse.Clear();
            // Respawn and stage transitions advance LifeId. Binding changes retain the budget.
            if (staminaLife != health.LifeId)
            {
                staminaLife = health.LifeId;
                stamina.Reset();
                ClearIntent();
            }
            if (!health.CanAct) IsSprinting = false;
            bridge.PublishSprint(stamina, IsSprinting);
        }

        private void OnDisable() => ClearIntent();

        private void ClearIntent()
        {
            move = Vector2.zero;
            verticalVelocity = 0f;
            pendingJump = sprintIntent = hasInput = false;
            IsSprinting = false;
            lastInputTime = 0d;
            impulse.Clear();
            // Temporary revocation must not reopen either replay watermark.
        }
        public void ClearRuntimeInput()
        {
            if (!isServer) return;
            ClearIntent();
            bridge.PublishSprint(stamina, false);
        }
        public void ResetForBinding()
        {
            if (!isServer) return;
            var gravityVelocity = verticalVelocity;
            ClearRuntimeInput(); verticalVelocity = gravityVelocity;
            hasSequence = false; lastSequence = lastJumpSequence = 0;
        }

        public bool TrySpendStamina(double cost)
        {
            if (!isServer || !stamina.TrySpend(cost)) return false;
            if (stamina.Exhausted) IsSprinting = false;
            bridge.PublishSprint(stamina, IsSprinting);
            return true;
        }

        private void ReceiveInput(MovementInput input)
        {
            if (!isServer || !isActiveAndEnabled) return;
            if (health != null && !health.AcceptsBinding(input.BindingGeneration)) { ClearIntent(); return; }
            if (!character.enabled || health != null && !health.CanAct) { ClearIntent(); return; }
            if (hasSequence && !MovementInputValidator.IsNewer(input.Sequence, lastSequence)) return;
            if (health != null && health.IsLifecycleBound && input.LifeId != health.LifeId) return;
            if (!MovementInputValidator.TryClamp(input.MoveX, input.MoveZ, out var accepted)) return;
            move = accepted;
            sprintIntent = input.Sprint;
            lastSequence = input.Sequence;
            lastInputTime = NetworkTime.localTime;
            hasInput = true;
            hasSequence = true;
            if (MovementInputValidator.IsNewer(input.JumpSequence, lastJumpSequence))
            {
                lastJumpSequence = input.JumpSequence;
                // Consume airborne edges now, never defer them until landing.
                if (character.enabled && character.isGrounded) pendingJump = true;
            }
        }

        private void FixedUpdate()
        {
            Simulate(NetworkTime.localTime);
        }

        private void Simulate(double serverTime)
        {
            if (!isServer || !NetworkServer.active || !isActiveAndEnabled) return;
            if (!character.enabled) { ClearIntent(); return; }
            var retainedBody = health != null && health.IsRetainedBody && health.MatchPhase == SmallArena.Domain.MatchLifecyclePhase.InProgress
                && health.LifeState == SmallArena.Domain.ParticipantLifeState.Alive;
            if (health != null && health.IsLifecycleBound && !health.CanAct && !retainedBody) { ClearRuntimeInput(); return; }
            if (health != null && !health.CanAct)
            {
                if (retainedBody) { move = Vector2.zero; pendingJump = sprintIntent = hasInput = false; IsSprinting = false; lastInputTime = 0; }
                else ClearIntent();
            }
            var fresh = hasInput && serverTime - lastInputTime <= (health?.InputTimeoutSeconds ?? InputTimeout);
            var direction = fresh ? move : Vector2.zero;
            var sprinting = health.CanAct && stamina.Step(fresh && sprintIntent, direction.x, direction.y, Time.fixedDeltaTime);
            bridge.PublishSprint(stamina, sprinting);
            IsSprinting = sprinting;
            var jump = fresh && pendingJump;
            pendingJump = false;
            var grounded = character.isGrounded;
            if (grounded && verticalVelocity < 0f) verticalVelocity = GroundedVelocity;
            var jumpHeight = sprinting ? JumpHeight * (float)SmallArena.Domain.SprintRules.JumpHeightMultiplier : JumpHeight;
            if (grounded && jump) verticalVelocity = Mathf.Sqrt(2f * jumpHeight * Mathf.Abs(Gravity));
            // Only the trusted server fixed delta advances position, once per physics tick.
            verticalVelocity += Gravity * Time.fixedDeltaTime;
            if (direction.sqrMagnitude > .000001f)
            {
                var heading = new Vector3(direction.x, 0, direction.y);
                if (combat != null) combat.PublishMovementFacing(heading);
                else transform.rotation = Quaternion.LookRotation(heading);
            }
            var baseSpeed = (float)(health?.MovementSpeed ?? MoveSpeed);
            var speed = sprinting ? baseSpeed * (float)SmallArena.Domain.SprintRules.SpeedMultiplier : baseSpeed;
            var velocity = new Vector3(direction.x * speed, verticalVelocity, direction.y * speed);
            var push = impulse.Step(serverTime, Time.fixedDeltaTime);
            var collisions = character.Move(velocity * Time.fixedDeltaTime + new Vector3((float)push.X, 0, (float)push.Z));
            if ((collisions & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;
            SimulationTick = unchecked(SimulationTick + 1);
        }
    }
}
