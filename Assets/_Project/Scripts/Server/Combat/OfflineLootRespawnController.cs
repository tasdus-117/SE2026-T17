using System;
using System.Collections.Generic;
using SmallArena.Domain;
using SmallArena.Pickups;
using SmallArena.Player;
using UnityEngine;

namespace SmallArena.Server.Combat
{
    /// <summary>Offline round-owned fresh loot. Drops keep their own retained-use lifecycle.</summary>
    [DisallowMultipleComponent]
    public sealed class OfflineLootRespawnController : MonoBehaviour, IMatchGameplayParticipant, IMatchEndParticipant
    {
        [SerializeField] private Collider arenaFloor;
        [SerializeField] private WeaponPickup initialPickup;
        private CombatController combat;
        private bool allowed, ended, initialGunPlaced;
        private bool initialBroomPlaced;
        private bool stageDriven;
        private Func<MatchLifecyclePhase> stagePhaseProvider;
        private Func<MatchStageDefinition> stageDefinitionProvider;
        private double nextPlacement, nextRenewal;
        private Func<double> stageStartProvider, stageClockProvider;
        private Func<int> stagePlayerCountProvider;
        private readonly StageWeaponSpawnSchedule stageSpawns = new StageWeaponSpawnSchedule();
        private int scheduledStage = -1;
        private double scheduledStart;
        private readonly List<WeaponPickup> spawned = new List<WeaponPickup>(4);
        private readonly List<Vector3> players = new List<Vector3>(4);
        private readonly List<Vector3> pickups = new List<Vector3>(4);
        private readonly System.Random random = new System.Random();
        public int ActivePickupCount
        {
            get
            {
                var count = 0;
                foreach (var item in WeaponPickup.ActivePickups)
                    if (item != null && item.gameObject.scene == gameObject.scene && !item.IsCollected && !item.IsBullet) count++;
                return count;
            }
        }
        public WeaponPickup InitialPickupTemplate => initialPickup;
        public Collider ArenaFloor => arenaFloor;
        public void Configure(Collider floor, WeaponPickup initial)
        {
            arenaFloor = floor; initialPickup = initial; BindTemplate();
        }
        public void ConfigureStageMode(Func<MatchLifecyclePhase> phaseProvider, Func<MatchStageDefinition> stageProvider,
            Func<double> startProvider, Func<double> clockProvider, Func<int> playerCountProvider)
        {
            stagePlayerCountProvider = playerCountProvider;
            stageStartProvider = startProvider; stageClockProvider = clockProvider;
            stagePhaseProvider = phaseProvider;
            stageDefinitionProvider = stageProvider;
            stageDriven = phaseProvider != null && stageProvider != null && playerCountProvider != null;
            nextPlacement = 0;
            nextRenewal = 0;
            scheduledStage = -1;
            scheduledStart = 0;
        }
        public void ClearForStageTransition()
        {
            Clear();
            var toDestroy = new List<WeaponPickup>();
            foreach (var item in WeaponPickup.ActivePickups)
                if (item != null && item.gameObject.scene == gameObject.scene && item != initialPickup && item.IsRuntimeSpawned)
                    toDestroy.Add(item);
            for (var i = 0; i < toDestroy.Count; i++)
            {
                if (toDestroy[i] == null) continue;
                toDestroy[i].gameObject.SetActive(false);
                Destroy(toDestroy[i].gameObject);
            }
            if (initialPickup != null) initialPickup.gameObject.SetActive(false);
            nextPlacement = 0;
            nextRenewal = 0;
            scheduledStage = -1;
            scheduledStart = 0;
        }
        private void Awake() => BindTemplate();
        private void BindTemplate()
        {
            combat = GetComponent<CombatController>();
            if (combat != null) combat.ConfigurePickupTemplate(initialPickup, arenaFloor != null ? arenaFloor.transform : null);
        }
        public void SetGameplayAllowed(bool value)
        {
            if (value && !allowed)
            {
                nextRenewal = stageDriven ? 0 : Time.timeAsDouble + 30;
                nextPlacement = 0;
            }
            allowed = value && !ended;
            if (!allowed) Clear();
        }
        public void EndMatch()
        {
            ended = true; allowed = false; Clear();
            if (initialPickup != null) initialPickup.gameObject.SetActive(false);
        }
        private void Update()
        {
            if (!allowed || ended || arenaFloor == null || initialPickup == null || combat == null) return;
            for (var i = spawned.Count - 1; i >= 0; i--)
                if (spawned[i] == null || spawned[i].IsCollected)
                {
                    if (spawned[i] != null) Destroy(spawned[i].gameObject);
                    spawned.RemoveAt(i);
                }
            var now = Time.timeAsDouble;
            if (stageDriven)
            {
                UpdateStageLoot(stageClockProvider());
                return;
            }
            if (now < nextPlacement || initialGunPlaced && initialBroomPlaced && now < nextRenewal) return;
            nextPlacement = now + .5;
            if (ActivePickupCount >= MatchStageRules.MaxWeaponsPerIsland) return;
            CollectOccupancy();
            if (!LootSpawnPlacement.TrySelect(arenaFloor, players, pickups, random.Next(), out var position, out _)) return;
            var kind = !initialGunPlaced ? CombatPickupKind.RangedWeapon : !initialBroomPlaced ? CombatPickupKind.Broom
                : MatchStageRules.SelectWeightedPickup(random);
            var created = WeaponPickup.Create(initialPickup, position, kind, arenaFloor.transform);
            spawned.Add(created);
            if (!initialGunPlaced) initialGunPlaced = true;
            else { initialBroomPlaced = true; nextRenewal = now + 30; }
        }
        private void UpdateStageLoot(double now)
        {
            if (stagePhaseProvider == null || stageDefinitionProvider == null) return;
            var phase = stagePhaseProvider();
            if (phase != MatchLifecyclePhase.InProgress) return;
            var stage = stageDefinitionProvider();
            var start = stageStartProvider();
            if (scheduledStage != stage.StageIndex || scheduledStart != start)
            {
                scheduledStage = stage.StageIndex; scheduledStart = start;
                stageSpawns.Reset(scheduledStage, start);
            }
            if (now < nextPlacement) return;
            nextPlacement = now + .25;
            var activeCount = ActivePickupCount;
            if (!stageSpawns.TrySelect(stage.StageIndex, phase, now, activeCount, out var kind)) return;
            var batchCount = MatchStageRules.ComputeBatchSpawnCount(stage.StageIndex, activeCount, stagePlayerCountProvider());
            if (batchCount <= 0) return;
            CollectOccupancy();
            if (!LootSpawnPlacement.TrySelectBatch(arenaFloor, players, pickups, random.Next(), batchCount,
                out var positions, out _, stage.IslandIndex)) return;
            for (var i = 0; i < positions.Length; i++)
            {
                var itemKind = i == 0 ? kind : stageSpawns.SelectPickupKind(stage.StageIndex);
                spawned.Add(WeaponPickup.Create(initialPickup, positions[i], itemKind, arenaFloor.transform));
            }
            stageSpawns.ConfirmSpawn(kind, now);
        }
        private void CollectOccupancy()
        {
            players.Clear(); pickups.Clear();
            foreach (var root in gameObject.scene.GetRootGameObjects())
                foreach (var health in root.GetComponentsInChildren<Health>())
                    if (!health.IsDead && (health.gameObject.layer == 7 || health.gameObject.layer == 8)) players.Add(health.transform.position);
            foreach (var item in WeaponPickup.ActivePickups)
                if (item != null && item.gameObject.scene == gameObject.scene && !item.IsCollected && !item.IsBullet)
                    pickups.Add(item.transform.position);
        }
        private void Clear()
        {
            foreach (var item in spawned)
                if (item != null) { item.gameObject.SetActive(false); Destroy(item.gameObject); }
            spawned.Clear(); initialGunPlaced = initialBroomPlaced = false;
        }
        private void OnDisable() { allowed = false; Clear(); }
    }
}
