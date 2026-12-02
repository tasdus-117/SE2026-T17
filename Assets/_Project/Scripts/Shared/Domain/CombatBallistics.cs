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
        public static readonly CombatLoadout Empty = new CombatLoadout(WeaponMode.Melee, false, 0, 0);
        private CombatLoadout(WeaponMode mode, bool ownsRanged, int ammo, int bonus)
        { Mode = mode; OwnsRanged = ownsRanged; Ammo = ammo; DamageBonus = bonus; }
        public WeaponMode Mode { get; }
        public bool OwnsRanged { get; }
        public int Ammo { get; }
        public int DamageBonus { get; }
        public bool HasAmmunition => Mode == WeaponMode.Melee || OwnsRanged && Ammo > 0;
        public CombatLoadout WithoutBuff() => DamageBonus == 0 ? this : new CombatLoadout(Mode, OwnsRanged, Ammo, 0);
        public CombatLoadout Consume() => Mode == WeaponMode.Ranged && Ammo > 0 ? new CombatLoadout(Mode, OwnsRanged, Ammo - 1, DamageBonus) : this;
        public CombatLoadout Toggle() => OwnsRanged ? new CombatLoadout(Mode == WeaponMode.Melee ? WeaponMode.Ranged : WeaponMode.Melee, true, Ammo, DamageBonus) : this;
        public CombatLoadout DropEquipped() => Mode == WeaponMode.Ranged && OwnsRanged
            ? new CombatLoadout(WeaponMode.Melee, false, 0, DamageBonus)
            : Mode == WeaponMode.Melee && DamageBonus > 0 ? WithoutBuff() : this;
        public CombatLoadout Recover(CombatWeaponDrop drop, bool rangedEnabled)
        {
            if (drop.Kind == CombatPickupKind.DamageBuff) return Pickup(drop.Kind, rangedEnabled);
            return rangedEnabled && drop.Kind == CombatPickupKind.RangedWeapon && !OwnsRanged
                && drop.Ammo >= 0 && drop.Ammo <= WeaponProfile.Ranged.Magazine * 2
                ? new CombatLoadout(WeaponMode.Ranged, true, drop.Ammo, DamageBonus) : this;
        }
        public CombatLoadout Pickup(CombatPickupKind kind, bool rangedEnabled)
        {
            switch (kind)
            {
                case CombatPickupKind.DamageBuff: return DamageBonus == 0 ? new CombatLoadout(Mode, OwnsRanged, Ammo, 1) : this;
                case CombatPickupKind.RangedWeapon: return rangedEnabled && !OwnsRanged ? new CombatLoadout(WeaponMode.Ranged, true, WeaponProfile.Ranged.Magazine, DamageBonus) : this;
                case CombatPickupKind.Ammo: return rangedEnabled && OwnsRanged && Ammo < WeaponProfile.Ranged.Magazine * 2
                    ? new CombatLoadout(Mode, true, Math.Min(WeaponProfile.Ranged.Magazine * 2, Ammo + WeaponProfile.Ranged.Magazine), DamageBonus) : this;
                default: return this;
            }
        }
    }

    public readonly struct CombatWeaponDrop
    {
        public CombatWeaponDrop(CombatPickupKind kind, int ammo, double nextAttackAt)
        { Kind = kind; Ammo = ammo; NextAttackAt = nextAttackAt; }
        public CombatPickupKind Kind { get; }
        public int Ammo { get; }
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
