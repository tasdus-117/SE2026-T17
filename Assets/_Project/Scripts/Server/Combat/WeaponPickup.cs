using System;
using System.Collections.Generic;
using SmallArena.Domain;
using SmallArena.Player;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Pickups
{
    [DisallowMultipleComponent]
    public sealed class WeaponPickup : MonoBehaviour, ICombatLootPresentationSource
    {
        [SerializeField] private float interactionRadius = 1.5f;
        [SerializeField] private Collider pickupCollider;
#if !UNITY_SERVER
        [SerializeField] private Renderer pickupRenderer;
#endif
        [SerializeField] private CombatPickupKind kind = CombatPickupKind.DamageBuff;
        private bool isCollected;
        private CombatWeaponDrop? drop;
        private Vector3 velocity;
        private CombatController thrower;
        private double throwerGraceUntil;
        private readonly PickupContentionTracker contention = new PickupContentionTracker();
        private static readonly List<WeaponPickup> activePickups = new List<WeaponPickup>();
        public static IReadOnlyList<WeaponPickup> ActivePickups => activePickups;
        public bool IsCollected => isCollected;
        public bool IsRuntimeSpawned { get; private set; }
        public float InteractionRadius => interactionRadius;
        public CombatPickupKind Kind => kind;
        public int StoredDurability => drop.HasValue ? drop.Value.Durability
            : kind == CombatPickupKind.DamageBuff ? CombatLoadout.SlipperDurability
            : kind == CombatPickupKind.Broom ? CombatLoadout.ClubDurability : 0;
        public bool IsBullet { get; private set; }
        public bool IsFlying { get; private set; }
        public float VelocityX => velocity.x;
        public float VelocityY => velocity.y;
        public float VelocityZ => velocity.z;
        public double FlightStarted { get; private set; }
        public event Action<WeaponPickup> OnCollected;
        private void Reset() => BindComponents();
        private void Awake() => BindComponents();
        private void OnEnable() { contention.Reset(); activePickups.Add(this); }
        private void OnDisable() { contention.Reset(); activePickups.Remove(this); }
        private void BindComponents()
        {
            if (pickupCollider == null) pickupCollider = GetComponent<Collider>();
#if !UNITY_SERVER
            if (pickupRenderer == null) pickupRenderer = GetComponent<Renderer>();
#endif
        }
        public void ConfigureKind(CombatPickupKind value)
        {
            kind = value; drop = null; isCollected = false; IsBullet = IsFlying = false; velocity = Vector3.zero;
            thrower = null; throwerGraceUntil = 0; contention.Reset();
            BindComponents();
            if (pickupCollider != null) pickupCollider.enabled = true;
#if !UNITY_SERVER
            if (pickupRenderer != null) pickupRenderer.enabled = true;
#endif
        }
        public void ConfigureThrower(CombatController owner) { thrower = owner; throwerGraceUntil = 0; }
        internal void SetPracticeInteractionRadius(float radius) => interactionRadius = radius;
        public bool IsBlockedFor(CombatController candidate)
            => thrower != null && candidate == thrower
                && PickupContentionTracker.IsThrowerGraceActive(Time.timeAsDouble, throwerGraceUntil);
        public void ConfigureDropped(CombatWeaponDrop value) { ConfigureKind(value.Kind); drop = value; }
        public void SetStoredDurability(int durability)
        {
            var clamped = Math.Max(0, durability);
            if (drop.HasValue)
                drop = new CombatWeaponDrop(drop.Value.Kind, drop.Value.Ammo, clamped, drop.Value.NextAttackAt);
            else
                drop = new CombatWeaponDrop(kind, 0, clamped, 0);
        }
        public void ConfigureFlight(bool bullet, Vector3 initialVelocity)
        {
            IsBullet = bullet; IsFlying = true; velocity = initialVelocity; FlightStarted = Time.timeAsDouble;
            if (pickupCollider != null) pickupCollider.enabled = false;
        }
        public void PublishFlight(Vector3 position, Vector3 nextVelocity, bool flying)
        {
            if (IsFlying && !flying && thrower != null)
                throwerGraceUntil = Time.timeAsDouble + PickupContentionTracker.ThrowerRePickupGraceSeconds;
            else if (flying)
                throwerGraceUntil = 0;
            transform.position = position; velocity = nextVelocity; IsFlying = flying;
            if (pickupCollider != null) pickupCollider.enabled = !flying && !IsBullet && !isCollected;
        }
        private void FixedUpdate()
        {
            if (isCollected || IsBullet || IsFlying || gameObject.layer != 9) return;
            if (pickupCollider != null && !pickupCollider.enabled) return;
            var controllers = CombatController.ActiveControllers;
            var pos = transform.position;
            contention.BeginStep();
            for (var i = 0; i < controllers.Count; i++)
            {
                var c = controllers[i];
                if (c == null || c.gameObject.scene != gameObject.scene || !c.isActiveAndEnabled || c.IsDead) continue;
                if (IsBlockedFor(c) || c.HasEquippedWeapon) continue;
                var delta = c.transform.position - pos;
                if (Vector3.Distance(pos, c.transform.position) > interactionRadius) continue;
                if (!c.CanAcceptPickupKind(kind)) continue;
                contention.Consider(c.ContentionId, delta.sqrMagnitude, c.CanInteract);
            }
            if (!contention.EndStep(out var winnerKey)) return;
            for (var i = 0; i < controllers.Count; i++)
            {
                var c = controllers[i];
                if (c != null && c.ContentionId == winnerKey)
                {
                    TryCollect(c, c.transform.position);
                    return;
                }
            }
        }
        public bool CanCollect(Vector3 playerPosition) => !isCollected && !IsBullet && !IsFlying
            && Vector3.Distance(transform.position, playerPosition) <= interactionRadius;
        public bool TryCollect(CombatController combatController, Vector3 playerPosition)
        {
            if (!CanCollect(playerPosition) || combatController == null || !combatController.CanInteract
                || IsBlockedFor(combatController)) return false;
            // Reserve before invoking damage-change observers, which may reenter collection.
            isCollected = true;
            var accepted = drop.HasValue ? combatController.TryRecoverWeapon(drop.Value) : combatController.TryApplyPickup(kind);
            if (!accepted) { isCollected = false; return false; }
            if (pickupCollider != null) pickupCollider.enabled = false;
#if !UNITY_SERVER
            if (pickupRenderer != null) pickupRenderer.enabled = false;
#endif
            OnCollected?.Invoke(this); return true;
        }
        public static WeaponPickup Create(WeaponPickup template, Vector3 position, CombatPickupKind kind, Transform parent = null)
        {
            WeaponPickup result;
            if (template != null)
            {
                result = Instantiate(template, parent, true);
                result.gameObject.SetActive(true);
                result.transform.SetPositionAndRotation(position, Quaternion.identity);
            }
            else
            {
#if UNITY_SERVER
                var item = new GameObject();
                item.AddComponent<BoxCollider>();
#else
                var item = GameObject.CreatePrimitive(PrimitiveType.Cube);
#endif
                item.name = "Offline weapon"; item.layer = 9;
                item.transform.position = position; item.transform.localScale = Vector3.one * .6f;
                item.GetComponent<Collider>().isTrigger = true;
                result = item.AddComponent<WeaponPickup>();
                if (parent != null) item.transform.SetParent(parent, true);
            }
            result.IsRuntimeSpawned = true; result.ConfigureKind(kind); return result;
        }
    }
}
