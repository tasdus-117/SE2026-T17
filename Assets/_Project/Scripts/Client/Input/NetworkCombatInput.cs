using Mirror;
using SmallArena.Input;
using SmallArena.Networking;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SmallArena.Client
{
    [DisallowMultipleComponent]
    public sealed class NetworkCombatInput : MonoBehaviour
    {
        private NetworkPlayer player;
        private NetworkHealth health;
        private PlayerInputHandler input;
        private NetworkShotIntentAdapter shots;
        private NetworkCombat combat;
        private Camera aimCamera;
        private double nextFacing;
        private Vector3 previousFacing;
        private double nextAttackRequestTime;
        private void Awake()
        {
            player = GetComponent<NetworkPlayer>();
            health = GetComponent<NetworkHealth>();
            input = GetComponent<PlayerInputHandler>();
            shots = GetComponent<NetworkShotIntentAdapter>();
            combat = GetComponent<NetworkCombat>();
        }
        private void OnEnable() { if (input != null) input.GameplayInvalidated += ResetRequest; }
        private void OnDisable() { if (input != null) input.GameplayInvalidated -= ResetRequest; ResetRequest(); }
        private void ResetRequest() { nextAttackRequestTime = nextFacing = 0; previousFacing = Vector3.zero; }
        private void Update()
        {
            if (player == null || !player.isLocalPlayer || !NetworkClient.ready || input == null) return;
            UpdateFacing();
            if (input.CanCollectGameplayInput && health != null && health.CanAct && Keyboard.current != null && Keyboard.current.qKey.wasPressedThisFrame) player.RequestWeaponSwitch();
            if (input.ConsumeThrowPressed() && health != null && health.CanAct) combat.RequestThrow();
            // Both reliable Commands preserve E-before-attack ordering, matching the offline loop.
            if (input.ConsumeInteractPressed() && health != null && health.CanAct) RequestNearbyLoot();
            // Consume early clicks without queuing them. This is traffic control, never hit authority.
            if (input.ConsumePunchPressed(shots == null || !shots.isActiveAndEnabled || !health.IsLifecycleBound)
                && health != null && health.CanAct && Time.unscaledTimeAsDouble >= nextAttackRequestTime)
            {
                nextAttackRequestTime = Time.unscaledTimeAsDouble + health.AttackCooldownSeconds;
                player.RequestAttack(Vector3.forward);
            }
        }
        private void UpdateFacing()
        {
            if (combat == null || !input.TryReadHeldFire(out _) || Time.unscaledTimeAsDouble < nextFacing) return;
            if (aimCamera == null) aimCamera = Camera.main;
            if (aimCamera == null || Mouse.current == null || !MouseAim.TryDirection(aimCamera.ScreenPointToRay(Mouse.current.position.ReadValue()),
                transform.position + NetworkCombat.ShotMuzzleOffset, out var direction)) return;
            nextFacing = Time.unscaledTimeAsDouble + 1d / 30;
            // Legacy melee temporarily faces +Z; reconcile even when the cursor has not moved.
            if (previousFacing != Vector3.zero && Vector3.Angle(previousFacing, direction) < .5f
                && Vector3.Angle(combat.FacingDirection, direction) < .5f) return;
            previousFacing = direction; combat.RequestFacing(direction);
        }
        private void RequestNearbyLoot()
        {
            NetworkLootItem closest = null;
            var best = NetworkLootItem.InteractionRadius * NetworkLootItem.InteractionRadius;
            foreach (var collider in Physics.OverlapSphere(transform.position, NetworkLootItem.InteractionRadius, 1 << 9, QueryTriggerInteraction.Collide))
            {
                var item = collider.GetComponentInParent<NetworkLootItem>();
                if (item == null || !item.isClient || item.IsCollected || item.IsFlying || item.IsBullet) continue;
                var distance = (item.transform.position - transform.position).sqrMagnitude;
                if (distance <= best && (closest == null || distance < best || item.netId < closest.netId))
                { closest = item; best = distance; }
            }
            // Only request: replicas remain visible until the server's destroy message.
            if (closest != null) player.RequestPickup(closest.netId);
        }
    }
}
