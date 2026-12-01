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
        private double nextAttackRequestTime;
        private void Awake()
        {
            player = GetComponent<NetworkPlayer>();
            health = GetComponent<NetworkHealth>();
            input = GetComponent<PlayerInputHandler>();
            shots = GetComponent<NetworkShotIntentAdapter>();
        }
        private void OnEnable() { if (input != null) input.GameplayInvalidated += ResetRequest; }
        private void OnDisable() { if (input != null) input.GameplayInvalidated -= ResetRequest; ResetRequest(); }
        private void ResetRequest() => nextAttackRequestTime = 0;
        private void Update()
        {
            if (player == null || !player.isLocalPlayer || !NetworkClient.ready || input == null) return;
            if (input.CanCollectGameplayInput && health != null && health.CanAct && Keyboard.current != null && Keyboard.current.qKey.wasPressedThisFrame) player.RequestWeaponSwitch();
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
        private void RequestNearbyLoot()
        {
            NetworkLootItem closest = null;
            var best = NetworkLootItem.InteractionRadius * NetworkLootItem.InteractionRadius;
            foreach (var collider in Physics.OverlapSphere(transform.position, NetworkLootItem.InteractionRadius, 1 << 9, QueryTriggerInteraction.Collide))
            {
                var item = collider.GetComponentInParent<NetworkLootItem>();
                if (item == null || !item.isClient || item.IsCollected) continue;
                var distance = (item.transform.position - transform.position).sqrMagnitude;
                if (distance <= best && (closest == null || distance < best || item.netId < closest.netId))
                { closest = item; best = distance; }
            }
            // Only request: replicas remain visible until the server's destroy message.
            if (closest != null) player.RequestPickup(closest.netId);
        }
    }
}
