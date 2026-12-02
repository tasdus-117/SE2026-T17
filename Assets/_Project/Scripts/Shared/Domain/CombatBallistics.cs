using System;

namespace SmallArena.Domain
{
    public enum WeaponMode : byte { Melee, Ranged }
    public enum CombatPickupKind : byte { DamageBuff, RangedWeapon, Ammo }
    public enum HitOutcome : byte { Missed, Normal, Buffed, Elimination, BlockedByObstacle }

    public sealed class WeaponProfile
    {
        public static readonly WeaponProfile Melee = new WeaponProfile(WeaponMode.Melee, 1, 1, 1.8, 0);
        public static readonly WeaponProfile Ranged = new WeaponProfile(WeaponMode.Ranged, 1, 1, 30, 12);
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
        private CombatLoadout(WeaponMode mode, bool ownsRanged, int ammo, int durability)
        { Mode = mode; OwnsRanged = ownsRanged; Ammo = ammo; Durability = durability; }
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
        public CombatLoadout Consume() => OwnsRanged && Ammo > 0 ? new CombatLoadout(Mode, true, Ammo - 1, 0)
            : Durability > 1 ? new CombatLoadout(WeaponMode.Melee, false, 0, Durability - 1) : Durability == 1 ? Empty : this;
        // Legacy requests remain rejected at the domain boundary; there is no reserve slot.
        public CombatLoadout Toggle() => this;
        public CombatLoadout DropEquipped() => HasWeapon ? Empty : this;
        public CombatLoadout Recover(CombatWeaponDrop drop, bool rangedEnabled)
        {
            if (HasWeapon || !Ballistics.Finite(drop.NextAttackAt) || drop.NextAttackAt < 0) return this;
            if (drop.Kind == CombatPickupKind.DamageBuff && drop.Durability > 0 && drop.Durability <= ClubDurability && drop.Ammo == 0)
                return new CombatLoadout(WeaponMode.Melee, false, 0, drop.Durability);
            return rangedEnabled && drop.Kind == CombatPickupKind.RangedWeapon && drop.Durability == 0
                && drop.Ammo >= 0 && drop.Ammo <= WeaponProfile.Ranged.Magazine
                ? new CombatLoadout(WeaponMode.Ranged, true, drop.Ammo, 0) : this;
        }
        public CombatLoadout Pickup(CombatPickupKind kind, bool rangedEnabled)
        {
            if (HasWeapon) return this;
            switch (kind)
            {
                case CombatPickupKind.DamageBuff: return new CombatLoadout(WeaponMode.Melee, false, 0, ClubDurability);
                case CombatPickupKind.RangedWeapon: return rangedEnabled ? new CombatLoadout(WeaponMode.Ranged, true, WeaponProfile.Ranged.Magazine, 0) : this;
                default: return this;
            }
        }
    }

    public readonly struct CombatWeaponDrop
    {
        public CombatWeaponDrop(CombatPickupKind kind, int ammo, double nextAttackAt)
            : this(kind, ammo, kind == CombatPickupKind.DamageBuff ? CombatLoadout.ClubDurability : 0, nextAttackAt) { }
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
