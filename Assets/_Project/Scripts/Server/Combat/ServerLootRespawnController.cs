using System;
using System.Collections.Generic;
using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Server.Sessions;
using UnityEngine;

namespace SmallArena.Server.Combat
{
    /// <summary>One authoritative weapon lease, retained after the map identity is consumed.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(ArenaLootSpawner), typeof(ServerMatchLifecycleController))]
    public sealed class ServerLootRespawnController : MonoBehaviour
    {
        public const float Clearance = .9f;
        public const float WallMargin = 1f;
        public const float MinimumPlayerDistance = 2.5f;
        private ArenaNetworkManager manager;
        private ArenaLootSpawner spawner;
        private ServerMatchLifecycleController lifecycle;
        private NetworkLootItem mapItem;
        private NetworkHealth carrier;
        private NetworkConnectionToClient carrierConnection;
        private MatchSessionRuntime session;
        private LootRespawnTracker tracker;
        private readonly System.Random random = new System.Random();
        private bool requested;
        private bool nextMeleeBroom;
        private readonly List<NetworkLootItem> combatItems = new List<NetworkLootItem>(4);
        private int combatItemsSpawned;
        private int trackedStageIndex = -1;
        private double nextCombatPlacement;
        private double nextCombatRenewal;
        private double lastTick, nextPlacement, respawnNotBefore;
        public LootLifecycleState State => tracker?.State ?? LootLifecycleState.Cancelled;
        public double RemainingSeconds => tracker?.RemainingSeconds ?? 0;
        public string CarrierId => tracker?.CarrierId;
        public NetworkLootItem MapItem => mapItem;
        public IReadOnlyList<Vector3> LastCandidates { get; private set; } = Array.Empty<Vector3>();
        public IReadOnlyList<Vector3> LastPlayers { get; private set; } = Array.Empty<Vector3>();

        private void OnEnable()
        {
            manager = GetComponent<ArenaNetworkManager>(); spawner = GetComponent<ArenaLootSpawner>();
            lifecycle = GetComponent<ServerMatchLifecycleController>();
            spawner.ServerSpawnOverride = Request;
            manager.ServerDisconnected += Disconnected; manager.ServerStopped += Close;
            manager.ServerConnectionRetained += Disconnected;
        }
        private bool Request()
        {
            if (lifecycle.Session == null) return false; // Legacy direct Bootstrap keeps its original map loot.
            requested = true; return true;
        }
        private void Update()
        {
            if (!NetworkServer.active || !requested) return;
            var current = lifecycle.Session;
            if (current == null || current.Phase == MatchLifecyclePhase.Ended) { Cancel(); return; }
            var now = NetworkTime.localTime;
            if (current.Phase == MatchLifecyclePhase.InProgress && !current.Match.IsGameplayActive(now)) { Cancel(); return; }
            if (session != current)
            {
                Close(); requested = true; session = current; trackedStageIndex = current.StageIndex;
                tracker = new LootRespawnTracker(current.Configuration.WeaponRespawnDelaySeconds); lastTick = now;
            }
            if (trackedStageIndex != current.StageIndex)
            {
                ClearForStageTransition();
                trackedStageIndex = current.StageIndex;
            }
            if (current.Configuration.StageCount > 1)
            {
                UpdateStageLoot(current, now);
                return;
            }
            if (current.Configuration.EnableRangedWeapons)
            {
                UpdateCombatLoot(current, now);
                return;
            }
            // A finite club can leave its carrier alive and unarmed without a death or throw.
            if (State == LootLifecycleState.CarriedByPlayer && carrier != null && !carrier.HasEquippedWeapon) LoseCarrier();
            tracker.Tick(Math.Max(0, now - lastTick)); lastTick = now;
            if (State == LootLifecycleState.CarriedByPlayer) return;
            if (current.Phase != MatchLifecyclePhase.InProgress && current.Phase != MatchLifecyclePhase.Countdown) return;
            if (State == LootLifecycleState.RespawningAfterDeath && (!tracker.IsReady || now < respawnNotBefore || current.Phase != MatchLifecyclePhase.InProgress)) return;
            if (State == LootLifecycleState.Cancelled || mapItem != null || now < nextPlacement) return;
            nextPlacement = now + .5;
            if (!TrySelectPosition(random.Next(), out var position)) return;
            var item = Instantiate(spawner.LootPrefab, position, Quaternion.identity);
            item.GetComponent<NetworkLootItem>().ConfigureKind(nextMeleeBroom ? CombatPickupKind.Broom : CombatPickupKind.DamageBuff);
            nextMeleeBroom = !nextMeleeBroom;
            NetworkServer.Spawn(item); mapItem = item.GetComponent<NetworkLootItem>();
            mapItem.SetServerClaim(Claim);
            if (tracker.IsReady) tracker.ConfirmSpawn();
        }
        [Server] public void ClearForStageTransition()
        {
            if (!NetworkServer.active) return;
            combatItems.Clear();
            mapItem = null;
            combatItemsSpawned = 0;
            nextCombatPlacement = 0;
            nextCombatRenewal = 0;
            ReleaseCarrier();
            var toDestroy = new List<GameObject>();
            foreach (var identity in NetworkServer.spawned.Values)
                if (identity != null && identity.GetComponent<NetworkLootItem>() != null)
                    toDestroy.Add(identity.gameObject);
            for (var i = 0; i < toDestroy.Count; i++)
                NetworkServer.Destroy(toDestroy[i]);
        }

        private void UpdateStageLoot(MatchSessionRuntime current, double now)
        {
            var stage = current.CurrentStage;
            if (stage.WeaponPolicy == StageWeaponPolicy.None || stage.MaxActiveWeapons <= 0) return;
            if (current.Phase != MatchLifecyclePhase.InProgress) return;
            if (now < nextCombatPlacement || now < nextCombatRenewal) return;
            nextCombatPlacement = now + .25;
            combatItems.RemoveAll(item => item == null);
            var count = 0;
            foreach (var identity in NetworkServer.spawned.Values)
                if (identity.TryGetComponent<NetworkLootItem>(out var item) && !item.IsBullet && !item.IsCollected) count++;
            if (count >= stage.MaxActiveWeapons || !TrySelectPosition(random.Next(), out var spot, stage.IslandIndex)) return;
            var pickupKind = PickStageWeapon(stage.WeaponPolicy);
            var spawned = Instantiate(spawner.LootPrefab, spot, Quaternion.identity).GetComponent<NetworkLootItem>();
            spawned.ConfigureKind(pickupKind);
            NetworkServer.Spawn(spawned.gameObject);
            combatItems.Add(spawned);
            combatItemsSpawned++;
            nextCombatRenewal = now + stage.WeaponSpawnIntervalSeconds;
        }

        private CombatPickupKind PickStageWeapon(StageWeaponPolicy policy)
        {
            switch (policy)
            {
                case StageWeaponPolicy.SlipperOnly: return CombatPickupKind.DamageBuff;
                case StageWeaponPolicy.BroomOnly: return CombatPickupKind.Broom;
                case StageWeaponPolicy.FishGunOnly: return CombatPickupKind.RangedWeapon;
                default:
                    var roll = random.Next(3);
                    return roll == 0 ? CombatPickupKind.DamageBuff : roll == 1 ? CombatPickupKind.Broom : CombatPickupKind.RangedWeapon;
            }
        }

        private void UpdateCombatLoot(MatchSessionRuntime current, double now)
        {
            if (now < nextCombatPlacement || current.Phase != MatchLifecyclePhase.Countdown && current.Phase != MatchLifecyclePhase.InProgress) return;
            nextCombatPlacement = now + .5;
            combatItems.RemoveAll(item => item == null);
            // Two initial types ensure each match exposes both weapons; renewals are random.
            if (combatItemsSpawned >= 3 && (current.Phase != MatchLifecyclePhase.InProgress || now < nextCombatRenewal)) return;
            var count = 0;
            foreach (var identity in NetworkServer.spawned.Values)
                if (identity.TryGetComponent<NetworkLootItem>(out var item) && !item.IsBullet && !item.IsCollected) count++;
            if (count >= 4 || !TrySelectPosition(random.Next(), out var spot)) return;
            var extra = Instantiate(spawner.LootPrefab, spot, Quaternion.identity).GetComponent<NetworkLootItem>();
            extra.ConfigureKind(combatItemsSpawned == 0 ? CombatPickupKind.DamageBuff : combatItemsSpawned == 1
                ? CombatPickupKind.RangedWeapon : combatItemsSpawned == 2 ? CombatPickupKind.Broom
                : random.Next(3) == 0 ? CombatPickupKind.Broom : random.Next(2) == 0 ? CombatPickupKind.DamageBuff : CombatPickupKind.RangedWeapon);
            NetworkServer.Spawn(extra.gameObject); combatItems.Add(extra); combatItemsSpawned++;
            nextCombatRenewal = now + current.Configuration.WeaponRespawnDelaySeconds;
        }
        private bool Claim(NetworkPlayer player)
        {
            var health = player.GetComponent<NetworkHealth>();
            if (session == null || lifecycle.Session != session || session.Phase != MatchLifecyclePhase.InProgress
                || health == null || !health.CanAct || !health.IsLifecycleBound || health.SessionId != session.SessionId
                || session.ByParticipant(health.ParticipantId)?.LifeState != ParticipantLifeState.Alive
                || !tracker.TryPickUp(health.ParticipantId)) return false;
            carrier = health; carrierConnection = player.connectionToClient;
            carrier.OnDeath += CarrierDied; return true;
        }
        private void CarrierDied() => LoseCarrier();
        public void TransferToThrow(NetworkHealth owner, NetworkLootItem item)
        {
            if (owner != carrier || tracker == null || !tracker.DropOnMap(owner.ParticipantId)) return;
            ReleaseCarrier(); mapItem = item; item.SetServerClaim(Claim);
        }
        public void ThrownItemLost(NetworkLootItem item)
        {
            if (mapItem != item || tracker == null || State != LootLifecycleState.AvailableOnMap) return;
            tracker.MapItemLost(); mapItem = null;
            lastTick = NetworkTime.localTime; respawnNotBefore = lastTick + tracker.DelaySeconds;
        }
        private void Disconnected(NetworkConnectionToClient connection)
        { if (ReferenceEquals(carrierConnection, connection)) LoseCarrier(); }
        private void LoseCarrier()
        {
            if (tracker == null || State != LootLifecycleState.CarriedByPlayer) return;
            if (session == null || session.Phase == MatchLifecyclePhase.Ended) { Cancel(); return; }
            tracker.CarrierLost(tracker.CarrierId);
            // Start at the loss timestamp, not at the previous Update (which could shorten 30 s).
            lastTick = NetworkTime.localTime;
            respawnNotBefore = lastTick + tracker.DelaySeconds;
            ReleaseCarrier();
        }
        private void ReleaseCarrier()
        {
            if (carrier != null)
            {
                carrier.OnDeath -= CarrierDied;
                var combat = carrier.GetComponent<NetworkCombat>(); if (combat != null && combat.isServer) combat.ResetForLife();
            }
            carrier = null; carrierConnection = null;
        }
        private void Cancel()
        {
            tracker?.Cancel(); ReleaseCarrier();
            foreach (var extra in combatItems) if (extra != null && NetworkServer.active) NetworkServer.Destroy(extra.gameObject);
            combatItems.Clear();
            if (mapItem != null && NetworkServer.active) NetworkServer.Destroy(mapItem.gameObject);
            mapItem = null;
        }
        private void Close()
        {
            Cancel(); tracker = null; session = null; requested = false; nextPlacement = respawnNotBefore = 0;
            combatItemsSpawned = 0; trackedStageIndex = -1; nextCombatPlacement = nextCombatRenewal = 0; nextMeleeBroom = false;
            LastCandidates = Array.Empty<Vector3>();
            LastPlayers = Array.Empty<Vector3>();
        }
        [Server] public bool TrySelectPosition(int seed, out Vector3 position)
            => TrySelectPosition(seed, out position, lifecycle != null && lifecycle.Session != null && lifecycle.Session.Configuration.StageCount > 1
                ? lifecycle.Session.CurrentStage.IslandIndex : -1);

        [Server] public bool TrySelectPosition(int seed, out Vector3 position, int activeIslandIndex)
        {
            position = default;
            if (!NetworkServer.active || lifecycle.Session == null) return false;
            Physics.SyncTransforms();
            var players = new List<Vector3>(4);
            var pickups = new List<Vector3>(4);
            foreach (var identity in NetworkServer.spawned.Values)
            {
                if (identity.TryGetComponent<NetworkHealth>(out var health) && health.IsLifecycleBound
                    && health.SessionId == lifecycle.Session.SessionId && health.LifeState == ParticipantLifeState.Alive && !health.IsDead)
                    players.Add(health.transform.position);
                if (identity.TryGetComponent<NetworkLootItem>(out var item) && !item.IsBullet && !item.IsCollected)
                    pickups.Add(item.transform.position);
            }
            LastPlayers = players.ToArray();
            var result = LootSpawnPlacement.TrySelect(lifecycle.ArenaFloor, players, pickups, seed, out position, out var candidates, activeIslandIndex);
            LastCandidates = candidates; return result;
        }
        private void OnDisable()
        {
            if (spawner != null) spawner.ServerSpawnOverride = null;
            if (manager != null) { manager.ServerDisconnected -= Disconnected; manager.ServerStopped -= Close; }
            if (manager != null) manager.ServerConnectionRetained -= Disconnected;
            Close();
        }
        public void ResetForLobby() { if (NetworkServer.active) Close(); }
    }
}
