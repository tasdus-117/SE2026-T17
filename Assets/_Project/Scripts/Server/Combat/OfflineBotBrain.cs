using System;
using SmallArena.Domain;
using SmallArena.Pickups;
using SmallArena.Player;
using SmallArena.Protocol;
using SmallArena.Server.Simulation;
using UnityEngine;

namespace SmallArena.Server.Combat
{
    /// <summary>Fair-physics AI bot brain sharing identical speed, sprint, jump, cooldown, charge and hit-zone rules.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(CharacterController), typeof(Health))]
    public sealed class OfflineBotBrain : MonoBehaviour, IOfflineSlotSource, ISprintStateSource, IMatchGameplayParticipant, IOfflineMovement
    {
        private const float MoveSpeed = ServerPlayerMovement.MoveSpeed;
        private const float JumpHeight = ServerPlayerMovement.JumpHeight;
        private const float Gravity = ServerPlayerMovement.Gravity;
        private const float GroundedVelocity = ServerPlayerMovement.GroundedVelocity;
        private const double EdgeSafeMargin = 1.65;
        private const float ObstacleProbeDistance = 1.4f;

        private OfflineMatchCoordinator coordinator;
        private CharacterController character;
        private Health health;
        private CombatController combat;
        private readonly CombatImpulse impulse = new CombatImpulse();
        private System.Random rng;

        private int slotIndex = 1;
        private bool runtimeSpawned;
        private bool gameplayAllowed;
        private float verticalVelocity;
        private float strafeSign = 1f;
        private double nextStrafeFlipAt;
        private double chargeReleaseAt;
        private double nextActionThinkAt;
        private int slapComboRemaining;
        private Vector3 patrolTarget;
        private double nextPatrolAt;

        public int OfflineSlot => slotIndex;
        public bool IsRuntimeSpawned => runtimeSpawned;
        private readonly SprintStamina stamina = new SprintStamina();
        public float Stamina => (float)stamina.Current;
        public bool IsSprinting { get; private set; }

        public bool TrySpendStamina(double cost)
        {
            if (!stamina.TrySpend(cost)) return false;
            if (stamina.Exhausted) IsSprinting = false;
            return true;
        }

        public void Configure(OfflineMatchCoordinator owner, int slot, bool isRuntimeSpawned, Health botHealth, CombatController botCombat)
        {
            coordinator = owner;
            slotIndex = Mathf.Clamp(slot, 1, 3);
            runtimeSpawned = isRuntimeSpawned;
            health = botHealth;
            combat = botCombat;
            character = GetComponent<CharacterController>();
            rng = new System.Random(unchecked(Environment.TickCount * 397 ^ (slotIndex * 7919)));
            strafeSign = (slotIndex & 1) == 0 ? 1f : -1f;
        }

        public void SetGameplayAllowed(bool allowed)
        {
            gameplayAllowed = allowed;
            if (!allowed) ClearMotion();
        }

        public void ResetMotionForTeleport()
        {
            ClearMotion();
            stamina.Reset();
        }

        private void Awake()
        {
            character = GetComponent<CharacterController>();
            health = GetComponent<Health>();
            combat = GetComponent<CombatController>();
        }

        private void OnEnable()
        {
            if (health != null)
            {
                health.ImpulseAccepted += AcceptImpulse;
                health.OnDeath += ClearMotion;
            }
        }

        private void OnDisable()
        {
            if (health != null)
            {
                health.ImpulseAccepted -= AcceptImpulse;
                health.OnDeath -= ClearMotion;
            }
            ClearMotion();
        }

        private void AcceptImpulse(float x, float z, bool recoil, float speed, float duration)
        {
            if (!gameplayAllowed) return;
            if (!recoil && speed > 0f && duration > 0f) impulse.Push(x, z, Time.timeAsDouble, speed, duration);
            else impulse.Push(x, z, Time.timeAsDouble, recoil);
        }

        private void ClearMotion()
        {
            IsSprinting = false;
            verticalVelocity = 0f;
            chargeReleaseAt = 0;
            slapComboRemaining = 0;
            impulse.Clear();
            combat?.CancelSlipperCharge();
        }

        private void FixedUpdate()
        {
            if (coordinator == null || character == null || !character.enabled || health == null || health.IsDead)
            {
                IsSprinting = false;
                return;
            }

            var dt = Time.fixedDeltaTime;
            var now = Time.timeAsDouble;
            var grounded = character.isGrounded;
            if (grounded && verticalVelocity < 0f) verticalVelocity = GroundedVelocity;

            var moveDir = Vector3.zero;
            var wantsSprint = false;
            var wantsJump = false;

            if (gameplayAllowed && combat != null && combat.CanInteract)
            {
                DecideBehavior(now, out moveDir, out wantsSprint, out wantsJump);
                moveDir = ApplyIslandAndObstacleSteering(moveDir, now, out var jumpObstacle);
                if (jumpObstacle) wantsJump = true;
            }

            var sprinting = gameplayAllowed && stamina.Step(wantsSprint, moveDir.x, moveDir.z, dt);
            IsSprinting = sprinting;
            var speed = sprinting ? MoveSpeed * (float)SprintRules.SpeedMultiplier : MoveSpeed;

            if (grounded && wantsJump && gameplayAllowed)
            {
                var h = sprinting ? JumpHeight * (float)SprintRules.JumpHeightMultiplier : JumpHeight;
                verticalVelocity = Mathf.Sqrt(2f * h * Mathf.Abs(Gravity));
            }

            verticalVelocity += Gravity * dt;

            if (moveDir.sqrMagnitude > 0.0001f && (combat == null || !combat.AttackPoseActive))
                transform.rotation = Quaternion.LookRotation(new Vector3(moveDir.x, 0f, moveDir.z));

            var push = impulse.Step(now, dt);
            var step = new Vector3(moveDir.x * speed * dt + (float)push.X, verticalVelocity * dt, moveDir.z * speed * dt + (float)push.Z);
            var flags = character.Move(step);
            if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;
        }

        private void DecideBehavior(double now, out Vector3 moveDir, out bool wantsSprint, out bool wantsJump)
        {
            moveDir = Vector3.zero;
            wantsSprint = false;
            wantsJump = false;

            if (now >= nextStrafeFlipAt)
            {
                strafeSign = -strafeSign;
                nextStrafeFlipAt = now + 1.1 + rng.NextDouble() * 1.2;
            }

            var stage = coordinator.CurrentStage;
            var island = GetActiveIsland();
            var target = FindNearestTarget(island);

            // Empty gun -> throw it away immediately so the bot can pick up a fresh weapon.
            if (combat.EquippedKind == WeaponKind.FishGun && combat.RemainingUses <= 0)
            {
                var throwDir = target != null ? HorizontalDir(transform.position, target.transform.position) : transform.forward;
                combat.TryThrow(throwDir.x, 0f, throwDir.z);
            }

            // Stage-aware pickup priority when unarmed (Stages 2..5).
            if (!combat.HasEquippedWeapon && stage.WeaponPolicy != StageWeaponPolicy.None)
            {
                var pickup = FindNearestPickup(island, stage.WeaponPolicy);
                if (pickup != null)
                {
                    var toPickup = HorizontalDelta(transform.position, pickup.transform.position);
                    var dist = toPickup.magnitude;
                    moveDir = dist > 0.001f ? toPickup / dist : Vector3.zero;
                    wantsSprint = dist > 2.2f;
                    return;
                }
            }

            if (target == null)
            {
                PatrolIsland(island, now, out moveDir);
                return;
            }

            var toTarget = HorizontalDelta(transform.position, target.transform.position);
            var distance = toTarget.magnitude;
            var dirToTarget = distance > 0.001f ? toTarget / distance : transform.forward;
            var strafe = new Vector3(-dirToTarget.z * strafeSign, 0f, dirToTarget.x * strafeSign);

            var equipped = combat.EquippedKind;
            if (equipped == WeaponKind.Slipper)
            {
                RunSlipperTactic(now, target, dirToTarget, strafe, distance, out moveDir, out wantsSprint);
                return;
            }
            if (equipped == WeaponKind.Broom)
            {
                RunBroomTactic(now, target, dirToTarget, strafe, distance, out moveDir, out wantsSprint);
                return;
            }
            if (equipped == WeaponKind.FishGun)
            {
                RunFishGunTactic(now, target, dirToTarget, strafe, distance, out moveDir, out wantsSprint);
                return;
            }

            if (!MatchStageRules.AllowsAttack(coordinator.StageIndex, WeaponKind.Unarmed, false))
            {
                PatrolIsland(island, now, out moveDir);
                return;
            }

            // Unarmed (Stage 1 "Đảo Tát" or fallback when no weapon is on the floor): chase, strafe, slap face!
            if (distance > 1.55f)
            {
                moveDir = (dirToTarget + strafe * (distance < 3.5f ? 0.35f : 0.12f)).normalized;
                wantsSprint = distance > 2.5f;
            }
            else
            {
                moveDir = strafe * 0.6f;
            }

            if (distance <= 1.80f && combat.CanPunch && now >= nextActionThinkAt)
            {
                var aim = ApplySpread(dirToTarget, 3.5f);
                // Aim slightly upward toward upper capsule / face when confronting opponent.
                var aimY = rng.NextDouble() < 0.65 ? 0.14f : 0f;
                if (SlapComboRules.IsEnabled(coordinator.StageIndex, WeaponKind.Unarmed))
                {
                    if (slapComboRemaining <= 0) slapComboRemaining = rng.NextDouble() < 0.80 ? 3 : 1;
                    if (slapComboRemaining > 1)
                    {
                        combat.SubmitSecondarySlap(aim.x, aimY, aim.z);
                        slapComboRemaining--;
                        // Stay inside [0.20s, 0.45s] click window so bots execute authentic rhythmic 3-hit combos.
                        nextActionThinkAt = now + 0.24 + rng.NextDouble() * 0.06;
                    }
                    else
                    {
                        combat.SubmitSecondarySlap(aim.x, aimY, aim.z);
                        slapComboRemaining = 0;
                        nextActionThinkAt = now + 0.28 + rng.NextDouble() * 0.16;
                    }
                }
                else
                {
                    combat.SubmitAim3D(aim.x, aimY, aim.z);
                    nextActionThinkAt = now + 0.18 + rng.NextDouble() * 0.18;
                }
            }
        }

        private void RunSlipperTactic(double now, Health target, Vector3 dirToTarget, Vector3 strafe, float distance,
            out Vector3 moveDir, out bool wantsSprint)
        {
            wantsSprint = false;
            if (distance > 9.5f)
            {
                moveDir = (dirToTarget + strafe * 0.25f).normalized;
                wantsSprint = true;
            }
            else if (distance < 3.5f)
            {
                moveDir = (-dirToTarget * 0.55f + strafe * 0.85f).normalized;
            }
            else
            {
                moveDir = (strafe * 0.85f + dirToTarget * 0.2f).normalized;
            }

            var origin = transform.position + new Vector3(0f, 0.35f, 0f);
            var targetPos = target.transform.position + new Vector3(0f, 0.35f, 0f);
            var hasLos = !Physics.Linecast(origin, targetPos, 1 << 6, QueryTriggerInteraction.Ignore);

            if (combat.IsChargingSlipper)
            {
                transform.rotation = Quaternion.LookRotation(dirToTarget);
                if (now >= chargeReleaseAt || distance < 3.0f)
                {
                    var aim = ApplySpread(dirToTarget, 4.0f);
                    var aimY = rng.NextDouble() < 0.45 ? 0.16f : 0.04f;
                    combat.TryThrow(aim.x, aimY, aim.z);
                    chargeReleaseAt = 0;
                    nextActionThinkAt = now + 0.25;
                }
                return;
            }

            if (!hasLos) { moveDir = (strafe * .85f + dirToTarget * .45f).normalized; return; }
            if (now < nextActionThinkAt) return;

            if (distance <= 4.8f)
            {
                var aim = ApplySpread(dirToTarget, 4.0f);
                var aimY = rng.NextDouble() < 0.45 ? 0.14f : 0.02f;
                combat.TryThrow(aim.x, aimY, aim.z);
                nextActionThinkAt = now + 0.25;
            }
            else if (distance <= 11.2f && combat.BeginSlipperCharge())
            {
                var chargeDuration = 0.55 + Math.Min(0.65, (distance - 4.5) * 0.09) + rng.NextDouble() * 0.12;
                chargeReleaseAt = now + chargeDuration;
            }
        }

        private void RunBroomTactic(double now, Health target, Vector3 dirToTarget, Vector3 strafe, float distance,
            out Vector3 moveDir, out bool wantsSprint)
        {
            // Flank behind the opponent's back to score rear/butt bonus hits.
            var behindPoint = target.transform.position - target.transform.forward * 1.25f;
            var toBehind = HorizontalDelta(transform.position, behindPoint);
            if (distance > 1.9f && toBehind.sqrMagnitude > 0.25f)
            {
                moveDir = toBehind.normalized;
                wantsSprint = distance > 2.2f;
            }
            else
            {
                moveDir = (strafe * 0.7f + dirToTarget * 0.3f).normalized;
                wantsSprint = false;
            }

            if (distance <= 2.3f && combat.CanPunch && now >= nextActionThinkAt)
            {
                var aim = ApplySpread(dirToTarget, 4.0f);
                combat.SubmitAim(aim.x, aim.z);
                nextActionThinkAt = now + 0.22 + rng.NextDouble() * 0.18;
            }
        }

        private void RunFishGunTactic(double now, Health target, Vector3 dirToTarget, Vector3 strafe, float distance,
            out Vector3 moveDir, out bool wantsSprint)
        {
            wantsSprint = false;
            if (distance > 13.0f)
            {
                moveDir = (dirToTarget + strafe * 0.3f).normalized;
                wantsSprint = true;
            }
            else if (distance < 4.8f)
            {
                moveDir = (-dirToTarget * 0.65f + strafe * 0.75f).normalized;
            }
            else
            {
                moveDir = (strafe * 0.9f + dirToTarget * 0.15f).normalized;
            }

            var origin = transform.position + new Vector3(0f, 0.25f, 0f);
            var targetChest = target.transform.position + new Vector3(0f, 0.25f, 0f);
            var hasLos = !Physics.Linecast(origin, targetChest, 1 << 6, QueryTriggerInteraction.Ignore);
            if (!hasLos)
            {
                // Peek sideways around rock cover to regain line of sight.
                moveDir = (strafe * 0.85f + dirToTarget * 0.45f).normalized;
                return;
            }

            if (distance <= 24f && combat.CanPunch && now >= nextActionThinkAt)
            {
                var aim = ApplySpread(dirToTarget, 3.5f);
                var tryHeadshot = rng.NextDouble() < 0.35;
                var aimY = tryHeadshot ? Mathf.Clamp(0.48f / Mathf.Max(2.5f, distance), 0.06f, 0.24f) : 0f;
                combat.SubmitAim3D(aim.x, aimY, aim.z, tryHeadshot ? distance : 0f);
                nextActionThinkAt = now + 0.18 + rng.NextDouble() * 0.22;
            }
        }

        private void PatrolIsland(ArenaTerrain.IslandShape island, double now, out Vector3 moveDir)
        {
            var toPatrol = HorizontalDelta(transform.position, patrolTarget);
            if (now >= nextPatrolAt || toPatrol.sqrMagnitude < 2.0f)
            {
                var angle = rng.NextDouble() * Math.PI * 2.0;
                var r = 2.0 + rng.NextDouble() * 3.5;
                patrolTarget = new Vector3((float)(island.CenterX + Math.Cos(angle) * r), transform.position.y,
                    (float)(island.CenterZ + Math.Sin(angle) * r));
                nextPatrolAt = now + 2.5;
                toPatrol = HorizontalDelta(transform.position, patrolTarget);
            }
            moveDir = toPatrol.sqrMagnitude > 0.01f ? toPatrol.normalized : Vector3.zero;
        }

        private Vector3 ApplyIslandAndObstacleSteering(Vector3 desired, double now, out bool shouldJump)
        {
            shouldJump = false;
            var island = GetActiveIsland();
            var pos = transform.position;

            // Keep inside the active island's cliff edge (still fall off normally when knocked back!).
            if (!island.Contains(pos.x, pos.z, EdgeSafeMargin))
            {
                var inward = new Vector3((float)island.CenterX - pos.x, 0f, (float)island.CenterZ - pos.z);
                if (inward.sqrMagnitude > 0.001f) return inward.normalized;
            }

            if (desired.sqrMagnitude < 0.0001f) return Vector3.zero;

            // Check the maximum next physics step; a long lookahead strands pickups near safe edges.
            var nextStep = MoveSpeed * (float)SprintRules.SpeedMultiplier * Time.fixedDeltaTime;
            var probeX = pos.x + desired.x * nextStep;
            var probeZ = pos.z + desired.z * nextStep;
            if (!island.Contains(probeX, probeZ, EdgeSafeMargin))
            {
                var inward = new Vector3((float)island.CenterX - pos.x, 0f, (float)island.CenterZ - pos.z).normalized;
                desired = (desired * 0.35f + inward * 0.95f).normalized;
                if (!island.Contains(pos.x + desired.x * nextStep, pos.z + desired.z * nextStep, EdgeSafeMargin))
                    desired = inward;
            }

            // Probe the actor's width so a clear center ray cannot steer its capsule into a rock.
            var waist = pos + new Vector3(0f, 0.25f, 0f);
            var probeRadius = character.radius + character.skinWidth;
            if (Physics.SphereCast(waist, probeRadius, desired, out _, ObstacleProbeDistance, 1 << 6, QueryTriggerInteraction.Ignore))
            {
                var right = new Vector3(desired.z, 0f, -desired.x);
                var left = -right;
                var rightClear = !Physics.SphereCast(waist, probeRadius, right, out _, ObstacleProbeDistance, 1 << 6, QueryTriggerInteraction.Ignore)
                    && island.Contains(pos.x + right.x * nextStep, pos.z + right.z * nextStep, EdgeSafeMargin);
                var leftClear = !Physics.SphereCast(waist, probeRadius, left, out _, ObstacleProbeDistance, 1 << 6, QueryTriggerInteraction.Ignore)
                    && island.Contains(pos.x + left.x * nextStep, pos.z + left.z * nextStep, EdgeSafeMargin);

                if (strafeSign > 0f && rightClear) desired = (right * 0.85f + desired * 0.25f).normalized;
                else if (leftClear) desired = (left * 0.85f + desired * 0.25f).normalized;
                else if (rightClear) desired = (right * 0.85f + desired * 0.25f).normalized;
                else shouldJump = true;
            }

            return desired;
        }

        private ArenaTerrain.IslandShape GetActiveIsland()
        {
            var index = coordinator.ActiveIslandIndex;
            if (index < 0 || index >= ArenaTerrain.Islands.Count) index = 0;
            return ArenaTerrain.Islands[index];
        }

        private Health FindNearestTarget(ArenaTerrain.IslandShape island)
        {
            Health best = null;
            var bestSqr = float.PositiveInfinity;
            var combatants = coordinator.Combatants;
            for (var i = 0; i < combatants.Count; i++)
            {
                var other = combatants[i].Health;
                if (other == null || other == health || other.IsDead) continue;
                var pos = other.transform.position;
                if (!island.Contains(pos.x, pos.z, -1.5)) continue;
                var d = HorizontalDelta(transform.position, pos).sqrMagnitude;
                if (d < bestSqr) { bestSqr = d; best = other; }
            }
            return best;
        }

        private WeaponPickup FindNearestPickup(ArenaTerrain.IslandShape island, StageWeaponPolicy policy)
        {
            WeaponPickup best = null;
            var bestSqr = float.PositiveInfinity;
            var pickups = WeaponPickup.ActivePickups;
            for (var i = 0; i < pickups.Count; i++)
            {
                var item = pickups[i];
                if (item == null || item.gameObject.scene != gameObject.scene || !item.isActiveAndEnabled
                    || item.IsCollected || item.IsBullet || item.IsFlying || item.IsBlockedFor(combat)) continue;
                if (!MatchesPolicy(item.Kind, policy)) continue;
                var pos = item.transform.position;
                if (!island.Contains(pos.x, pos.z, 0.2)) continue;
                var d = HorizontalDelta(transform.position, pos).sqrMagnitude;
                if (d < bestSqr) { bestSqr = d; best = item; }
            }
            return best;
        }

        private static bool MatchesPolicy(CombatPickupKind kind, StageWeaponPolicy policy)
        {
            switch (policy)
            {
                case StageWeaponPolicy.SlipperOnly: return kind == CombatPickupKind.DamageBuff;
                case StageWeaponPolicy.BroomOnly: return kind == CombatPickupKind.Broom;
                case StageWeaponPolicy.FishGunOnly: return kind == CombatPickupKind.RangedWeapon;
                case StageWeaponPolicy.AllWeapons: return true;
                default: return false;
            }
        }

        private Vector3 ApplySpread(Vector3 dir, float maxDegrees)
        {
            var angle = (float)((rng.NextDouble() * 2.0 - 1.0) * maxDegrees);
            return Quaternion.Euler(0f, angle, 0f) * dir;
        }

        private static Vector3 HorizontalDelta(Vector3 a, Vector3 b) => new Vector3(b.x - a.x, 0f, b.z - a.z);
        private static Vector3 HorizontalDir(Vector3 a, Vector3 b)
        {
            var d = HorizontalDelta(a, b);
            return d.sqrMagnitude > 0.0001f ? d.normalized : Vector3.forward;
        }
    }
}
