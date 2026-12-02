using Mirror;
using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Networking
{
    /// <summary>Single server commit before buff/hooks/destroy. Mirror Commands execute serially on Unity's main thread.</summary>
    [DisallowMultipleComponent]
    public sealed partial class NetworkLootItem : NetworkBehaviour, ICombatLootPresentationSource
    {
        public const float InteractionRadius = 1.5f;
        [SyncVar] private CombatPickupKind kind;
        public CombatPickupKind Kind => kind;
        public void ConfigureKind(CombatPickupKind value)
        {
            if (!NetworkServer.active || netId != 0 || !System.Enum.IsDefined(typeof(CombatPickupKind), value)) throw new System.InvalidOperationException("Configure server pickup before spawn.");
            kind = value;
        }
        public override void OnStartClient()
        {
            if (kind == CombatPickupKind.DamageBuff) return;
            var color = kind == CombatPickupKind.RangedWeapon ? Color.cyan : Color.green;
            var properties = new MaterialPropertyBlock(); properties.SetColor("_BaseColor", color); properties.SetColor("_Color", color);
            foreach (var renderer in GetComponentsInChildren<Renderer>()) renderer.SetPropertyBlock(properties);
        }
        [SyncVar] private bool isCollected;
        public bool IsCollected => isCollected;
        private System.Func<NetworkPlayer, bool> serverClaim;
        [Server] public void SetServerClaim(System.Func<NetworkPlayer, bool> claim) { if (isServer) serverClaim = claim; }

        [Server]
        public bool TryCollectServer(NetworkPlayer player)
        {
            if (!isServer || isCollected || IsFlying || IsBullet || player == null || !player.isServer
                || !NetworkServer.spawned.TryGetValue(netId, out var registered) || registered != netIdentity
                || !NetworkServer.spawned.TryGetValue(player.netId, out var owner) || owner != player.netIdentity
                || !player.TryGetComponent<NetworkCombat>(out var combat) || !combat.CanReceivePickup(kind)
                || (player.transform.position - transform.position).sqrMagnitude > InteractionRadius * InteractionRadius) return false;
            // Never invoke user code or publish the buff before claiming the item.
            isCollected = true;
            if (serverClaim != null && !serverClaim(player)) { isCollected = false; return false; }
            foreach (var collider in GetComponents<Collider>()) collider.enabled = false;
            var applied = IsDroppedWeapon ? player.GetComponent<NetworkHealth>().RecoverCombatWeapon(new CombatWeaponDrop(kind, StoredAmmo, StoredDurability, StoredDeadline)) : combat.ApplyPickup(kind);
            if (!applied) { isCollected = false; foreach (var collider in GetComponents<Collider>()) collider.enabled = true; return false; }
            NetworkServer.Destroy(gameObject);
            return true;
        }
    }
}
