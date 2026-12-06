using System;

namespace SmallArena.Domain
{
    public enum WeaponMode : byte { Melee, Ranged }
    public enum WeaponKind : byte { Unarmed = 0, Slipper = 1, FishGun = 2, Broom = 3 }
    public enum CombatPickupKind : byte { DamageBuff = 0, RangedWeapon = 1, Ammo = 2, Broom = 3 }
    public enum HitOutcome : byte { Missed, Normal, Buffed, Elimination, BlockedByObstacle }

    public sealed class WeaponProfile
    {
        public static readonly WeaponProfile Melee = new WeaponProfile(WeaponMode.Melee, 1, 1, 1.8, 0);
        public static readonly WeaponProfile Ranged = new WeaponProfile(WeaponMode.Ranged, 1, 1, 30, 12);
        public static readonly WeaponProfile Slipper = new WeaponProfile(WeaponMode.Melee, 2, .45, 1.35, 0);
        public static readonly WeaponProfile Broom = new WeaponProfile(WeaponMode.Melee, 2, .95, 2.4, 0);
        public static WeaponProfile For(WeaponKind kind) => kind == WeaponKind.Slipper ? Slipper
            : kind == WeaponKind.Broom ? Broom : kind == WeaponKind.FishGun ? Ranged : Melee;
        public static double Windup(WeaponKind kind) => kind == WeaponKind.Slipper ? .08 : kind == WeaponKind.Broom ? .20 : 0;
        public static double PoseSeconds(WeaponKind kind) => kind == WeaponKind.FishGun ? .26 : kind == WeaponKind.Unarmed ? .4 : For(kind).Cooldown;
        public static bool IsMeleePickup(CombatPickupKind kind) => kind == CombatPickupKind.DamageBuff || kind == CombatPickupKind.Broom;
        public static WeaponKind KindOf(CombatPickupKind kind) => kind == CombatPickupKind.DamageBuff ? WeaponKind.Slipper
            : kind == CombatPickupKind.Broom ? WeaponKind.Broom : kind == CombatPickupKind.RangedWeapon ? WeaponKind.FishGun : WeaponKind.Unarmed;
        public static CombatPickupKind PickupOf(WeaponKind kind) => kind == WeaponKind.Broom ? CombatPickupKind.Broom
            : kind == WeaponKind.FishGun ? CombatPickupKind.RangedWeapon : CombatPickupKind.DamageBuff;
        public WeaponProfile(WeaponMode mode, int damage, double cooldown, double range, int magazine)
        {
            if (!Enum.IsDefined(typeof(WeaponMode), mode) || damage <= 0 || !Ballistics.Finite(cooldown) || cooldown <= 0
                || !Ballistics.Finite(range) || range <= 0 || magazine < 0 || mode == WeaponMode.Ranged && magazine == 0)
                throw new ArgumentOutOfRangeException(nameof(mode));
            Mode = mode; Damage = damage; Cooldown = cooldown; Range = range; Magazine = magazine;
        }
        public WeaponMode Mode { get; }
        public int Damage { get; }
        public double Cooldown { get; }
        public double Range { get; }
        public int Magazine { get; }
        public double ProjectileSpeed => Mode == WeaponMode.Ranged ? 24 : 0;
    }

    public sealed class CombatLoadout
    {
        public const int ClubDurability = 12;
        public static readonly CombatLoadout Empty = new CombatLoadout(WeaponMode.Melee, false, 0, 0);
        private CombatLoadout(WeaponMode mode, bool ownsRanged, int ammo, int durability, WeaponKind kind = WeaponKind.Unarmed)
        { Mode = mode; OwnsRanged = ownsRanged; Ammo = ammo; Durability = durability; Kind = kind; }
        public WeaponKind Kind { get; }
        public WeaponProfile Profile => WeaponProfile.For(Kind);
        public WeaponMode Mode { get; }
        public bool OwnsRanged { get; }
        public int Ammo { get; }
        public int Durability { get; }
        public bool HasWeapon => OwnsRanged || Durability > 0;
        public int RemainingUses => OwnsRanged ? Ammo : Durability;
        public int MaximumUses => OwnsRanged ? WeaponProfile.Ranged.Magazine : HasWeapon ? ClubDurability : 0;
        public int DamageBonus => Durability > 0 ? 1 : 0;
        public bool HasAmmunition => Mode == WeaponMode.Melee || OwnsRanged && Ammo > 0;
        public CombatLoadout WithoutBuff() => Durability > 0 ? Empty : this;
        public CombatLoadout Consume() => OwnsRanged && Ammo > 0 ? new CombatLoadout(Mode, true, Ammo - 1, 0, Kind)
            : Durability > 1 ? new CombatLoadout(WeaponMode.Melee, false, 0, Durability - 1, Kind) : Durability == 1 ? Empty : this;
        // Legacy requests remain rejected at the domain boundary; there is no reserve slot.
        public CombatLoadout Toggle() => this;
        public CombatLoadout DropEquipped() => HasWeapon ? Empty : this;
        public CombatLoadout Recover(CombatWeaponDrop drop, bool rangedEnabled)
        {
            if (HasWeapon || !Ballistics.Finite(drop.NextAttackAt) || drop.NextAttackAt < 0) return this;
            if (WeaponProfile.IsMeleePickup(drop.Kind) && drop.Durability > 0 && drop.Durability <= ClubDurability && drop.Ammo == 0)
                return new CombatLoadout(WeaponMode.Melee, false, 0, drop.Durability, WeaponProfile.KindOf(drop.Kind));
            return rangedEnabled && drop.Kind == CombatPickupKind.RangedWeapon && drop.Durability == 0
                && drop.Ammo >= 0 && drop.Ammo <= WeaponProfile.Ranged.Magazine
                ? new CombatLoadout(WeaponMode.Ranged, true, drop.Ammo, 0, WeaponKind.FishGun) : this;
        }
        public CombatLoadout Pickup(CombatPickupKind kind, bool rangedEnabled)
        {
            if (HasWeapon) return this;
            switch (kind)
            {
                case CombatPickupKind.DamageBuff:
                case CombatPickupKind.Broom: return new CombatLoadout(WeaponMode.Melee, false, 0, ClubDurability, WeaponProfile.KindOf(kind));
                case CombatPickupKind.RangedWeapon: return rangedEnabled ? new CombatLoadout(WeaponMode.Ranged, true, WeaponProfile.Ranged.Magazine, 0, WeaponKind.FishGun) : this;
                default: return this;
            }
        }
    }

    /// <summary>Two bounded horizontal impulses. Analytic integration is independent of render rate.</summary>
    public sealed class CombatImpulse
    {
        private double hurtX, hurtZ, hurtAt, recoilX, recoilZ, recoilAt;
        private double hurtThrough, recoilThrough;
        public void Clear() { hurtX = hurtZ = recoilX = recoilZ = hurtAt = recoilAt = hurtThrough = recoilThrough = 0; }
        public void Push(double x, double z, double now, bool recoil)
        {
            if (!Ballistics.Finite(x) || !Ballistics.Finite(z) || !Ballistics.Finite(now)) return;
            var scale = Math.Max(Math.Abs(x), Math.Abs(z)); if (scale < 1e-8) return;
            x /= scale; z /= scale; var length = Math.Sqrt(x * x + z * z);
            var speed = recoil ? .75 : 4; x = x / length * speed; z = z / length * speed;
            if (recoil) { recoilX = x; recoilZ = z; recoilAt = recoilThrough = now; }
            else { hurtX = x; hurtZ = z; hurtAt = hurtThrough = now; recoilX = recoilZ = 0; }
        }
        private static double Area(double now, double dt, double started, ref double through, double duration)
        {
            if (now <= started || now <= through) return 0;
            var a = Math.Max(started, Math.Max(through, now - dt));
            var b = Math.Min(now, started + duration);
            through = now;
            return b <= a ? 0 : (b - a) * (1 - (a + b - 2 * started) / (2 * duration));
        }
        public BallisticPoint Step(double now, double dt)
        {
            if (!Ballistics.Finite(now) || !Ballistics.Finite(dt) || dt <= 0) return default;
            var h = Area(now, dt, hurtAt, ref hurtThrough, .18); var r = Area(now, dt, recoilAt, ref recoilThrough, .10);
            var x = hurtX * h + recoilX * r; var z = hurtZ * h + recoilZ * r;
            var length = Math.Sqrt(x * x + z * z); var cap = 4 * dt;
            if (length > cap) { x *= cap / length; z *= cap / length; }
            return new BallisticPoint(x, 0, z);
        }
    }

    public readonly struct CombatWeaponDrop
    {
        public CombatWeaponDrop(CombatPickupKind kind, int ammo, double nextAttackAt)
            : this(kind, ammo, WeaponProfile.IsMeleePickup(kind) ? CombatLoadout.ClubDurability : 0, nextAttackAt) { }
        public CombatWeaponDrop(CombatPickupKind kind, int ammo, int durability, double nextAttackAt)
        { Kind = kind; Ammo = ammo; Durability = durability; NextAttackAt = nextAttackAt; }
        public CombatPickupKind Kind { get; }
        public int Ammo { get; }
        public int Durability { get; }
        public double NextAttackAt { get; }
    }

    public readonly struct BallisticPoint
    {
        public BallisticPoint(double x, double y, double z) { X = x; Y = y; Z = z; }
        public double X { get; }
        public double Y { get; }
        public double Z { get; }
    }
    public static class Ballistics
    {
        public const int MaximumRoundObjects = 64;
        public static bool Finite(double n) => !double.IsNaN(n) && !double.IsInfinity(n);
        private static bool Valid(BallisticPoint p) => Finite(p.X) && Finite(p.Y) && Finite(p.Z);
        private static bool Slab(double origin, double direction, double min, double max, ref double near, ref double far)
        {
            if (min > max) return false;
            if (Math.Abs(direction) < 1e-12) return origin >= min && origin <= max;
            var a = (min - origin) / direction; var b = (max - origin) / direction;
            near = Math.Max(near, Math.Min(a, b)); far = Math.Min(far, Math.Max(a, b)); return near <= far;
        }
        public static bool SegmentAabb(BallisticPoint start, BallisticPoint end, BallisticPoint min, BallisticPoint max, out double fraction)
        {
            fraction = 0;
            if (!Valid(start) || !Valid(end) || !Valid(min) || !Valid(max)) return false;
            if (!Finite(end.X - start.X) || !Finite(end.Y - start.Y) || !Finite(end.Z - start.Z)) return false;
            var far = 1d;
            return Slab(start.X, end.X - start.X, min.X, max.X, ref fraction, ref far)
                && Slab(start.Y, end.Y - start.Y, min.Y, max.Y, ref fraction, ref far)
                && Slab(start.Z, end.Z - start.Z, min.Z, max.Z, ref fraction, ref far);
        }
        public static bool SegmentSphere(BallisticPoint start, BallisticPoint end, BallisticPoint center, double radius, out double fraction)
        {
            fraction = 0;
            if (!Valid(start) || !Valid(end) || !Valid(center) || !Finite(radius) || radius <= 0) return false;
            var x = end.X - start.X; var y = end.Y - start.Y; var z = end.Z - start.Z;
            var ox = start.X - center.X; var oy = start.Y - center.Y; var oz = start.Z - center.Z;
            var c = ox * ox + oy * oy + oz * oz - radius * radius;
            if (c <= 0) return true;
            var a = x * x + y * y + z * z; if (a <= 1e-24 || !Finite(a)) return false;
            var b = ox * x + oy * y + oz * z; var discriminant = b * b - a * c;
            if (discriminant < 0 || !Finite(discriminant)) return false;
            fraction = (-b - Math.Sqrt(discriminant)) / a; return fraction >= 0 && fraction <= 1;
        }
    }
}
