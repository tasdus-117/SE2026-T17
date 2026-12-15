using Mirror;
using SmallArena.Domain;
using SmallArena.Input;
using SmallArena.Networking;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Client
{
    [DisallowMultipleComponent]
    public sealed class NetworkCombatInput : MonoBehaviour, ISlipperChargePresentationSource
    {
        private NetworkPlayer player;
        private NetworkHealth health;
        private PlayerInputHandler input;
        private NetworkShotIntentAdapter shots;
        private NetworkCombat combat;
        private double nextAttackRequestTime;
        private bool chargingSlipper;
        private double chargeStartedAt;
        public bool IsChargingSlipper => chargingSlipper && health != null && health.CanAct && health.WeaponKind == WeaponKind.Slipper;
        public float ChargeProgress => IsChargingSlipper
            ? (float)SlipperChargeRules.ChargeFraction(Time.unscaledTimeAsDouble - chargeStartedAt) : 0f;
        private void Awake()
        {
            player = GetComponent<NetworkPlayer>();
            health = GetComponent<NetworkHealth>();
            input = GetComponent<PlayerInputHandler>();
            shots = GetComponent<NetworkShotIntentAdapter>();
            combat = GetComponent<NetworkCombat>();
        }
        private void OnEnable() { if (input != null) input.GameplayInvalidated += InvalidateInput; }
        private void OnDisable() { if (input != null) input.GameplayInvalidated -= InvalidateInput; InvalidateInput(); }
        private void InvalidateInput() { ResetRequest(); combat?.RequestResetSlapCombo(); }
        private void CancelCharge()
        {
            if (chargingSlipper && combat != null) combat.RequestCancelThrowCharge();
            chargingSlipper = false; chargeStartedAt = 0;
        }
        private void ResetRequest() { CancelCharge(); nextAttackRequestTime = 0; }
        private void Update()
        {
            if (player == null || !player.isLocalPlayer || !NetworkClient.ready || input == null) { ResetRequest(); return; }
            var holdingSlipper = health != null && health.IsLifecycleBound && health.WeaponKind == WeaponKind.Slipper;
            var throwPressed = input.ConsumeThrowPressed();
            var mouseThrowPressed = holdingSlipper && input.ConsumeMousePunchPressed();
            var secondaryPressed = input.ConsumeSecondaryPressed();
            var attackPressed = input.ConsumePunchPressed(health != null && !health.IsLifecycleBound);
            var interactPressed = input.ConsumeInteractPressed();
            if (health == null || !health.CanAct || !input.CanCollectGameplayInput)
            {
                ResetRequest();
                return;
            }
            var aim = transform.forward;
            var aimY = 0f;
            if (input.TryReadAim(out var x, out var z)) aim = new Vector3(x, 0, z);
            combat?.RequestFacing(aim, true);
            var canReadSecondary = input.TryReadSecondaryHeld(out var rmbHeld);
            var shotAim = aim;
            var distance = 0f;
            if ((throwPressed || mouseThrowPressed || chargingSlipper && !rmbHeld || attackPressed && health.WeaponMode == WeaponMode.Ranged)
                && input.TryReadAim3D(out var aim3D, out distance)) { shotAim = new Vector3(aim3D.x, 0, aim3D.z); aimY = aim3D.y; }
            var throwAim = new Vector3(shotAim.x, aimY, shotAim.z);
            // G then E: an unarmed same-frame press keeps the pickup, matching the offline loop.
            if (throwPressed && combat != null)
            {
                chargingSlipper = false; chargeStartedAt = 0;
                combat.RequestThrow(throwAim, distance);
            }
            // Both reliable Commands preserve E-before-attack ordering, matching the offline loop.
            if (interactPressed) RequestNearbyLoot();
            if (holdingSlipper && combat != null)
            {
                if (!canReadSecondary) { CancelCharge(); return; }
                if (rmbHeld && !chargingSlipper)
                {
                    chargingSlipper = true;
                    chargeStartedAt = Time.unscaledTimeAsDouble;
                    combat.RequestBeginThrowCharge();
                }
                else if (!rmbHeld && chargingSlipper)
                {
                    chargingSlipper = false; chargeStartedAt = 0;
                    combat.RequestThrow(throwAim, distance);
                }
                else if (mouseThrowPressed && !chargingSlipper && Time.unscaledTimeAsDouble >= nextAttackRequestTime)
                {
                    nextAttackRequestTime = Time.unscaledTimeAsDouble + health.AttackCooldownSeconds;
                    combat.RequestThrow(throwAim, distance);
                }
                else if (attackPressed && !chargingSlipper && Time.unscaledTimeAsDouble >= nextAttackRequestTime)
                {
                    nextAttackRequestTime = Time.unscaledTimeAsDouble + health.AttackCooldownSeconds;
                    shots?.SubmitAim(aim.x, aim.z);
                }
                return;
            }
            CancelCharge();
            if (secondaryPressed && health.IsLifecycleBound && health.WeaponKind == WeaponKind.Unarmed
                && SlapComboRules.IsEnabled(health.StageIndex, health.WeaponKind))
            {
                shots?.SubmitSecondarySlap(aim.x, aimY, aim.z);
                return;
            }
            // Consume early clicks without queuing them. This is traffic control, never hit authority.
            if (attackPressed && Time.unscaledTimeAsDouble >= nextAttackRequestTime)
            {
                nextAttackRequestTime = Time.unscaledTimeAsDouble + health.AttackCooldownSeconds;
                if (health.IsLifecycleBound && health.WeaponMode == WeaponMode.Ranged) shots?.SubmitAim3D(shotAim.x, aimY, shotAim.z, distance);
                else if (health.IsLifecycleBound) shots?.SubmitAim(aim.x, aim.z);
                else player.RequestAttack(aim);
            }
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
