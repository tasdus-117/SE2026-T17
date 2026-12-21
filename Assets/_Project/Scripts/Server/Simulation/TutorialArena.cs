using System;
using System.Collections.Generic;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Pickups;
using SmallArena.Player;
using SmallArena.Protocol;
using SmallArena.Server.Combat;
using UnityEngine;

namespace SmallArena.Server.Simulation
{
    public sealed class TutorialArena : MonoBehaviour, ITutorialArena
    {
        private CombatController combat;
        private Health playerHealth;
        private Health dummy;
        private CharacterController body;
        private IOfflineMovement movement;
        private WeaponPickup template;
        private GameObject objects;
        private Collider floor;
        private readonly Dictionary<CombatPickupKind, WeaponPickup> pickups = new Dictionary<CombatPickupKind, WeaponPickup>();
        private int stage;
        private Vector3 center;
        public Transform Player => combat.transform;
        public Vector3 Spawn { get; private set; }
        public Vector3 Target => dummy.transform.position;
        public Vector3 PickupPoint => Spawn + Vector3.forward * 1.8f;
        public WeaponKind Equipped => combat.EquippedKind;
        public bool IsAttackBusy => combat.AttackPoseActive || combat.CooldownRemaining > 0 || combat.HasPendingContact;
        public event Action<AttackExecutedEvent> Attack;
        public event Action<AttackExecutedEvent> Contact;

        internal void Initialize(GameObject player, GameObject target, WeaponPickup pickup)
        {
            combat = player.GetComponent<CombatController>();
            playerHealth = player.GetComponent<Health>();
            body = player.GetComponent<CharacterController>();
            movement = player.GetComponent<IOfflineMovement>();
            dummy = target.GetComponent<Health>();
            dummy.DamageAuthority = RejectPracticeDamage;
            template = pickup;
            template.gameObject.SetActive(false);
            target.SetActive(false);
            combat.TargetLayerMaskValue = (1 << 7) | (1 << 8);
            combat.TrainingTarget = dummy;
            combat.AttackExecuted += OnAttack;
            combat.ImpactConfirmed += OnImpact;
        }

        private static bool RejectPracticeDamage(Health attacker, Health victim, int amount) => false;

        private bool IsCurrent(AttackExecutedEvent action) => objects != null && action.StageIndex == stage
            && action.LifeId == combat.TrainingAttempt;

        private void OnAttack(AttackExecutedEvent action) { if (IsCurrent(action)) Attack?.Invoke(action); }
        private void OnImpact(AttackExecutedEvent hit) { if (IsCurrent(hit)) Contact?.Invoke(hit); }

        public void Prepare(int island)
        {
            Clear();
            stage = island;
            combat.TrainingAttempt++;
            combat.TrainingStage = stage;
            objects = new GameObject("Training island " + (island + 1));
            objects.transform.SetParent(transform, false);
            combat.ConfigurePickupTemplate(template, objects.transform);
            var obstacles = FindAnyObjectByType<ArenaObstacles>();
            floor = obstacles.FloorCollider;
            var shape = ArenaTerrain.Islands[MatchStageRules.ForStage(island).IslandIndex];
            center = new Vector3((float)shape.CenterX, 0, (float)shape.CenterZ);
            // Clear generated cover in this scene's compact lane. Keep the island mesh intact.
            foreach (var collider in Physics.OverlapBox(Ground(center), new Vector3(3.4f, 5, 4.6f),
                Quaternion.identity, 1 << 6, QueryTriggerInteraction.Ignore))
                if (collider != floor && !floor.transform.IsChildOf(collider.transform))
                    collider.gameObject.SetActive(false);
            Spawn = Ground(center - Vector3.forward * 2) + Vector3.up * (body.height * .5f - body.center.y + .05f);
            var targetBody = dummy.GetComponent<CharacterController>();
            dummy.transform.position = Ground(center + Vector3.forward * 1.5f)
                + Vector3.up * (targetBody.height * .5f - targetBody.center.y + .04f);
            dummy.gameObject.SetActive(true);
            dummy.ResetForStage();
            Teleport();
            foreach (var entry in MatchStageRules.AllWeaponsSpawnWeights)
                if (MatchStageRules.AllowsPickup(stage, entry.Kind)) AddPickup(entry.Kind);
            Physics.SyncTransforms();
        }

        private void AddPickup(CombatPickupKind kind)
        {
            var offset = stage == 4 ? (kind == CombatPickupKind.Broom ? -2.05f : kind == CombatPickupKind.RangedWeapon ? 2.05f : 0f) : 0f;
            var point = Ground(PickupPoint + Vector3.right * offset) + Vector3.up * .65f;
            var pickup = WeaponPickup.Create(template, point, kind, objects.transform);
            // Each final-island choice has its own collection zone.
            if (stage == 4) pickup.SetPracticeInteractionRadius(1f);
            pickups[kind] = pickup;
        }

        private Vector3 Ground(Vector3 point)
        {
            var ray = new Ray(new Vector3(point.x, floor.bounds.max.y + 2, point.z), Vector3.down);
            return floor.Raycast(ray, out var hit, floor.bounds.size.y + 4) ? hit.point
                : new Vector3(point.x, (float)ArenaTerrain.Height(point.x, point.z), point.z);
        }

        private void Teleport()
        {
            body.enabled = false;
            movement?.ResetMotionForTeleport();
            Player.SetPositionAndRotation(Spawn, Quaternion.identity);
            body.enabled = true;
            playerHealth.ResetForStage();
        }

        public void SetActive(bool active) => combat.SetGameplayAllowed(active);

        public void InvalidateInput()
        {
            // Ignore contacts already in flight. Leave their presentation and the current pose intact.
            combat.TrainingAttempt++;
            combat.CancelSlipperCharge();
        }

        public void LockWeaponChoice()
        {
            foreach (var pickup in pickups.Values)
                if (pickup != null) pickup.gameObject.SetActive(false);
            pickups.Clear();
        }

        public bool Recover(WeaponKind required)
        {
            var pos = Player.position;
            if (playerHealth.IsDead || pos.y < Spawn.y - 3 || Mathf.Abs(pos.x - center.x) > 2.8f
                || Mathf.Abs(pos.z - center.z) > 3.8f)
            {
                InvalidateInput();
                combat.ClearFlights();
                Teleport();
                return true;
            }
            if (required != WeaponKind.Unarmed && !IsAttackBusy
                && (Equipped != required || combat.RemainingUses <= 0))
            {
                combat.ClearFlights();
                combat.ResetForLife();
                combat.TryApplyPickup(WeaponProfile.PickupOf(required));
            }
            if (required != WeaponKind.Unarmed || Equipped != WeaponKind.Unarmed) return false;
            foreach (var entry in MatchStageRules.AllWeaponsSpawnWeights)
            {
                if (!pickups.TryGetValue(entry.Kind, out var item)) continue;
                if (item != null && item.gameObject.activeSelf && !item.IsCollected
                    && (item.transform.position - PickupPoint).sqrMagnitude <= 9) continue;
                if (item != null)
                {
                    item.gameObject.SetActive(false);
                    Destroy(item.gameObject);
                }
                AddPickup(entry.Kind);
            }
            return false;
        }

        public void Clear()
        {
            if (combat != null)
            {
                combat.SetGameplayAllowed(false);
                combat.ResetForLife();
            }
            pickups.Clear();
            if (dummy != null) dummy.gameObject.SetActive(false);
            if (objects != null)
            {
                objects.SetActive(false);
                Destroy(objects);
                objects = null;
            }
        }

        private void OnDestroy()
        {
            if (dummy != null) dummy.DamageAuthority = null;
            if (combat != null)
            {
                combat.AttackExecuted -= OnAttack;
                combat.ImpactConfirmed -= OnImpact;
                combat.TrainingTarget = null;
            }
        }
    }
}
