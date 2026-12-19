using Mirror;
using UnityEngine;

namespace SmallArena.Networking
{
    public sealed partial class NetworkLootItem
    {
        [SyncVar] private bool bullet, droppedWeapon, flying;
        [SyncVar] private Vector3 flightPosition, flightVelocity;
        [SyncVar] private double flightSampleTime;
        [SyncVar] private string flightSession = "";
        [SyncVar] private uint flightActor;
        [SyncVar] private ulong flightSequence;
        [SyncVar] private double flightStarted;
        public bool IsBullet => bullet;
        public bool IsDroppedWeapon => droppedWeapon;
        public bool IsFlying => flying;
        public string FlightSession => flightSession;
        public uint FlightActor => flightActor;
        public ulong FlightSequence => flightSequence;
        public double FlightStarted => flightStarted;
        public Vector3 FlightVelocity => flightVelocity;
        public float VelocityX => flightVelocity.x;
        public float VelocityY => flightVelocity.y;
        public float VelocityZ => flightVelocity.z;
        [SyncVar] private int storedAmmo;
        [SyncVar] private int storedDurability;
        [SyncVar] private double storedDeadline;
        private double throwerGraceUntil;
        public int StoredAmmo => storedAmmo;
        public int StoredDurability => storedDurability;
        public double StoredDeadline => storedDeadline;
        internal bool IsBlockedByThrowerGrace(uint actorNetId)
            => droppedWeapon && flightActor != 0 && actorNetId == flightActor
                && SmallArena.Domain.PickupContentionTracker.IsThrowerGraceActive(NetworkTime.localTime, throwerGraceUntil);
        public void ConfigureFlight(bool isBullet, string session, uint actor, ulong sequence, int ammo, double deadline, Vector3 velocity)
            => ConfigureFlight(isBullet, session, actor, sequence, ammo, kind == SmallArena.Domain.CombatPickupKind.DamageBuff ? SmallArena.Domain.CombatLoadout.SlipperDurability : 0, deadline, velocity);
        public void ConfigureFlight(bool isBullet, string session, uint actor, ulong sequence, int ammo, int durability, double deadline, Vector3 velocity)
        {
            if (!NetworkServer.active || netId != 0) throw new System.InvalidOperationException("Configure server flight before spawn.");
            bullet = isBullet; droppedWeapon = !isBullet; flying = true;
            flightSession = session; flightActor = actor; flightSequence = sequence;
            storedAmmo = ammo; storedDurability = durability; storedDeadline = deadline; flightStarted = NetworkTime.time;
            flightPosition = transform.position; flightVelocity = velocity; flightSampleTime = NetworkTime.time;
        }
        [Server] public void SetStoredDurability(int value) { if (isServer) storedDurability = value < 0 ? 0 : value; }
        [Server] public void PublishFlight(Vector3 position, Vector3 velocity, bool active)
        {
            if (droppedWeapon && flying && !active)
                throwerGraceUntil = NetworkTime.localTime + SmallArena.Domain.PickupContentionTracker.ThrowerRePickupGraceSeconds;
            else if (active)
                throwerGraceUntil = 0;
            flightPosition = position; flightVelocity = velocity; flying = active; flightSampleTime = NetworkTime.time;
            transform.position = position;
        }
        private void LateUpdate()
        {
            if (!isClient || isServer || (!bullet && !droppedWeapon)) return;
            // Extrapolate at most two physics ticks. Server samples and impacts remain authoritative.
            var dt = flying ? Mathf.Clamp((float)(NetworkTime.time - flightSampleTime), 0, .04f) : 0;
            transform.position = flightPosition + flightVelocity * dt + (bullet ? Vector3.zero : Vector3.down * (9 * dt * dt));
        }
    }
}
