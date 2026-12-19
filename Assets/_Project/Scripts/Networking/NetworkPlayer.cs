using System;
using System.Collections.Generic;
using Mirror;
using UnityEngine;

namespace SmallArena.Networking
{
    /// <summary>Network identity and local-player lifecycle only; gameplay lives in its own components.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkIdentity))]
    public sealed class NetworkPlayer : NetworkBehaviour
    {
        public int ConnectionId { get; [Server] private set; } = -1;
        public bool IsLocalControllable => isLocalPlayer;

        public static event Action<NetworkPlayer> OnLocalPlayerSpawned;
        public static event Action<NetworkPlayer> OnLocalPlayerDespawned;
        private static readonly List<NetworkPlayer> serverPlayers = new List<NetworkPlayer>(4);
        internal static IReadOnlyList<NetworkPlayer> ServerPlayers => serverPlayers;
        internal NetworkHealth CachedHealth { get; private set; }
        internal NetworkCombat CachedCombat { get; private set; }
        private bool localLifecycleStarted;

        private void Awake()
        {
            CachedHealth = GetComponent<NetworkHealth>();
            CachedCombat = GetComponent<NetworkCombat>();
        }

        public void RequestAttack(Vector3 aimDirection)
        {
            if (!isLocalPlayer || !isClient || !NetworkClient.ready) return;
            var health = GetComponent<NetworkHealth>();
            if (health != null && health.BindingGeneration != 0) CmdPerformAttackBound(aimDirection, health.LifeId, health.BindingGeneration);
            else CmdPerformAttack(aimDirection, health?.LifeId ?? 0);
        }
        [Command(requiresAuthority = true)]
        private void CmdPerformAttackBound(Vector3 direction, long life, uint generation)
        {
            var health = GetComponent<NetworkHealth>();
            if (health == null || health.LifeId != life || !health.AcceptsBinding(generation)) return;
            GetComponent<NetworkCombat>()?.PerformAttack(direction);
        }

        [Command(requiresAuthority = true)]
        private void CmdPerformAttack(Vector3 aimDirection, long lifeId)
        {
            var health = GetComponent<NetworkHealth>();
            if (health != null && health.BindingGeneration != 0) return; // Legacy wire is only for unmanaged Bootstrap fixtures.
            if (health != null && health.IsLifecycleBound && health.LifeId != lifeId) return;
            if (TryGetComponent<NetworkCombat>(out var combat)) combat.PerformAttack(aimDirection);
        }

        public void RequestWeaponSwitch()
        {
            if (!isLocalPlayer || !isClient || !NetworkClient.ready) return;
            var health = GetComponent<NetworkHealth>(); CmdSwitchWeapon(health.LifeId, health.BindingGeneration);
        }
        [Command(channel = Channels.Reliable, requiresAuthority = true)]
        private void CmdSwitchWeapon(long life, uint generation)
        {
            var health = GetComponent<NetworkHealth>();
            if (health != null && health.LifeId == life && health.AcceptsBinding(generation)) health.ToggleCombatWeapon();
        }
        public void RequestPickup(uint itemNetId)
        {
            if (!isLocalPlayer || !isClient || !NetworkClient.ready) return;
            var health = GetComponent<NetworkHealth>();
            if (health != null && health.BindingGeneration != 0) CmdRequestPickupBound(itemNetId, health.LifeId, health.BindingGeneration);
            else CmdRequestPickup(itemNetId, health?.LifeId ?? 0);
        }
        [Command(requiresAuthority = true)]
        private void CmdRequestPickupBound(uint item, long life, uint generation)
        {
            var health = GetComponent<NetworkHealth>();
            if (health == null || health.LifeId != life || !health.AcceptsBinding(generation)) return;
            if (NetworkServer.spawned.TryGetValue(item, out var identity) && identity != null
                && identity.TryGetComponent<NetworkLootItem>(out var loot)) loot.TryCollectServer(this);
        }
        [Command(requiresAuthority = true)]
        private void CmdRequestPickup(uint itemNetId, long lifeId)
        {
            var health = GetComponent<NetworkHealth>();
            if (health != null && health.BindingGeneration != 0) return;
            if (health != null && health.IsLifecycleBound && health.LifeId != lifeId) return;
            if (NetworkServer.spawned.TryGetValue(itemNetId, out var item)
                && item != null && item.TryGetComponent<NetworkLootItem>(out var loot)) loot.TryCollectServer(this);
        }

        public override void OnStartServer()
        {
            if (!serverPlayers.Contains(this)) serverPlayers.Add(this);
        }

        public override void OnStopServer() => serverPlayers.Remove(this);

        private void OnDisable() => serverPlayers.Remove(this);

        public override void OnStartLocalPlayer()
        {
            if (localLifecycleStarted) return;
            localLifecycleStarted = true;
            OnLocalPlayerSpawned?.Invoke(this);
        }

        public override void OnStopLocalPlayer()
        {
            if (!localLifecycleStarted) return;
            localLifecycleStarted = false;
            OnLocalPlayerDespawned?.Invoke(this);
        }

        public override void OnStopClient() => OnStopLocalPlayer();

        [Server]
        public void SetConnectionId(int connId) => ConnectionId = connId;
    }
}
