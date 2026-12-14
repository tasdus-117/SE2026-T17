using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Server.Combat
{
    /// <summary>Collision-aware displacement for the stationary offline target; no AI or input.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(CharacterController), typeof(Health))]
    public sealed class OfflineHitMovement : MonoBehaviour, IMatchGameplayParticipant
    {
        private CharacterController body;
        private Health health;
        private readonly CombatImpulse impulse = new CombatImpulse();
        private bool moving;
        private bool gameplayAllowed;
        public void SetGameplayAllowed(bool allowed) { gameplayAllowed = allowed; if (!allowed) Clear(); }
        private float verticalVelocity;
        private double lastImpulseAt;
        private void Awake() { body = GetComponent<CharacterController>(); health = GetComponent<Health>(); }
        private void OnEnable() { health.ImpulseAccepted += Push; health.OnDeath += Clear; }
        private void OnDisable() { health.ImpulseAccepted -= Push; health.OnDeath -= Clear; Clear(); }
        private void Clear() { impulse.Clear(); verticalVelocity = 0; moving = false; }
        private void Push(float x, float z, bool recoil, float speed, float duration)
        {
            if (!gameplayAllowed) return;
            lastImpulseAt = Time.timeAsDouble;
            if (!recoil && speed > 0f && duration > 0f) impulse.Push(x, z, Time.timeAsDouble, speed, duration);
            else impulse.Push(x, z, Time.timeAsDouble, recoil);
            moving = true;
        }
        private void FixedUpdate()
        {
            if (!gameplayAllowed || !moving || health.IsDead || !body.enabled) return;
            if (body.isGrounded && verticalVelocity < 0) verticalVelocity = -2;
            verticalVelocity += -20 * Time.fixedDeltaTime;
            var push = impulse.Step(Time.timeAsDouble, Time.fixedDeltaTime);
            var collisions = body.Move(new Vector3((float)push.X, verticalVelocity * Time.fixedDeltaTime, (float)push.Z));
            if ((collisions & CollisionFlags.Above) != 0 && verticalVelocity > 0) verticalVelocity = 0;
            // A delayed contact can arrive earlier in this same physics tick, before integration advances.
            if (push.X == 0 && push.Z == 0 && body.isGrounded && Time.timeAsDouble > lastImpulseAt) Clear();
        }
    }
}
