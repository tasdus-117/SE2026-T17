using SmallArena.Domain;

namespace SmallArena.Protocol
{
    public static class ReconnectProtocol { public const int Version = 10; public const int MaximumSnapshotBytes = 256 * 1024; }
    public struct SessionCredentialAssignedMessage
    {
        public string RoomCode, RoomInstanceId, PlayerSessionId, ReconnectToken, Host, UserId;
        public ushort Port;
        public double GraceSeconds;
    }
    public struct ReconnectAttemptRequest
    {
        public int Version;
        public string RoomCode, RoomInstanceId, PlayerSessionId, ReconnectToken, RequestId, UserId;
    }
    public struct MatchBaselineAckMessage
    {
        public string PlayerSessionId, SnapshotId, MatchSessionId;
        public uint BindingGeneration;
        public ulong StateRevision;
    }
    public struct BaselineParticipant
    {
        public string PlayerSessionId, ParticipantId, DisplayName;
        public int Slot, ConnectionId, CurrentHp, MaxHp, Kills, Deaths, Rank, RemainingLives, Damage;
        public long LifeId, DamageDealt;
        public bool IsAlive, IsDisconnectedGrace, OwnsRangedWeapon;
        public WeaponMode Weapon;
        public WeaponKind WeaponKind;
        public AttackExecutedEvent PendingAttack;
        public int Ammunition, DamageBonus, Durability;
        public uint NetId;
        public float X, Y, Z, RotationY;
        public float FacingX, FacingZ;
        public double NextShotAt, ProtectionUntil, RespawnAt;
        public ParticipantLifeState LifeState;
        public SessionConnectionState ConnectionState;
    }
    public struct BaselineObstacle { public int Shape; public float X, Y, Z, SizeX, SizeY, SizeZ; }
    public struct BaselineLoot
    {
        public uint NetId, ActorNetId;
        public ulong Sequence;
        public float X, Y, Z, VelocityX, VelocityY, VelocityZ;
        public bool IsCollected, IsFlying, IsBullet, IsDroppedWeapon;
        public CombatPickupKind Kind;
        public int Ammunition, Durability;
        public double NextAttackAt, StartedAt;
    }
    public struct BaselineRoomMember { public string PlayerSessionId; public int ConnectionId, Slot; public bool IsHost, IsReady, IsDisconnectedGrace; }
    public sealed class MatchBaselineSnapshot
    {
        public int Version;
        public string RoomInstanceId, RoomCode, MatchSessionId, PlayerSessionId, ParticipantId, SnapshotId, ConfigurationRevision, WinnerId;
        public uint BindingGeneration, LocalNetId, MatchNetId, ObstaclesNetId;
        public ulong StateRevision;
        public double ServerSampleTime, RemainingSeconds, PhaseDeadline, PrepDurationSeconds, PostMatchDeadline, GraceDeadline;
        public MatchLifecyclePhase MatchPhase;
        public bool IsLobby, HasObstacleSeed;
        public int ObstacleSeed, StageIndex, StageCount;
        public string ObstacleHash, LootCarrierId;
        public int LootState;
        public double LootRemaining;
        public BaselineParticipant[] Participants;
        public BaselineObstacle[] Obstacles;
        public BaselineLoot[] Loot;
        public BaselineRoomMember[] Room;
    }
}
