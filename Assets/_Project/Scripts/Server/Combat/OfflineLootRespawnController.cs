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
        private double nextPlacement, nextRenewal;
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
        public void Configure(Collider floor, WeaponPickup initial)
        {
            arenaFloor = floor; initialPickup = initial; BindTemplate();
        }
        private void Awake() => BindTemplate();
        private void BindTemplate()
        {
            combat = GetComponent<CombatController>();
            if (combat != null) combat.ConfigurePickupTemplate(initialPickup, arenaFloor != null ? arenaFloor.transform : null);
        }
        public void SetGameplayAllowed(bool value)
        {
            if (value && !allowed) { nextRenewal = Time.timeAsDouble + 30; nextPlacement = 0; }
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
            if (now < nextPlacement || initialGunPlaced && initialBroomPlaced && now < nextRenewal) return;
            nextPlacement = now + .5;
            if (ActivePickupCount >= 4) return;
            players.Clear(); pickups.Clear();
            foreach (var root in gameObject.scene.GetRootGameObjects())
                foreach (var health in root.GetComponentsInChildren<Health>())
                    if (!health.IsDead && (health.gameObject.layer == 7 || health.gameObject.layer == 8)) players.Add(health.transform.position);
            foreach (var item in WeaponPickup.ActivePickups)
                if (item != null && item.gameObject.scene == gameObject.scene && !item.IsCollected && !item.IsBullet)
                    pickups.Add(item.transform.position);
            if (!LootSpawnPlacement.TrySelect(arenaFloor, players, pickups, random.Next(), out var position, out _)) return;
            var kind = !initialGunPlaced ? CombatPickupKind.RangedWeapon : !initialBroomPlaced ? CombatPickupKind.Broom
                : new[] { CombatPickupKind.DamageBuff, CombatPickupKind.Broom, CombatPickupKind.RangedWeapon }[random.Next(3)];
            var created = WeaponPickup.Create(initialPickup, position, kind, arenaFloor.transform);
            spawned.Add(created);
            if (!initialGunPlaced) initialGunPlaced = true;
            else { initialBroomPlaced = true; nextRenewal = now + 30; }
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
