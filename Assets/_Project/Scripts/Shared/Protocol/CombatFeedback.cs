using SmallArena.Domain;

namespace SmallArena.Protocol
{
    public struct AttackExecutedEvent
    {
        public string SessionId;
        public uint ShooterNetId, BindingGeneration, TargetNetId;
        public long LifeId, TargetLifeId;
        public ulong Sequence;
        public WeaponMode Weapon;
        public WeaponKind Kind;
        public SlapComboStep ComboStep;
        public double ContactAt;
        public HitOutcome Outcome;
        public HitZone HitZone;
        public int Damage, StageIndex;
        public bool IsThrow;
        public float ChargeFraction;
        public double ServerTime;
        public float OriginX, OriginY, OriginZ, ImpactX, ImpactY, ImpactZ;
    }
    public struct HitConfirmedMessage { public AttackExecutedEvent Attack; }
    public struct BallisticTraceResult
    {
        public uint TargetNetId;
        public long TargetLifeId;
        public bool Contact;
        public float NormalX, NormalY, NormalZ;
        public bool Blocked;
        public float X, Y, Z;
    }
}
