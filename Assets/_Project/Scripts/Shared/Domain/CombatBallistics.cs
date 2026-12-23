using System;
using System.Collections.Generic;

namespace SmallArena.Domain
{
    public enum WeaponMode : byte { Melee, Ranged }
    public enum WeaponKind : byte { Unarmed = 0, Slipper = 1, FishGun = 2, Broom = 3 }
    public enum CombatPickupKind : byte { DamageBuff = 0, RangedWeapon = 1, Ammo = 2, Broom = 3 }
    public enum HitOutcome : byte { Missed, Normal, Buffed, Elimination, BlockedByObstacle }
    public enum HitZone : byte { Body = 0, Face = 1, Head = 2, Butt = 3 }
    public enum SlapComboStep : byte { None = 0, LeftSlap = 1, RightSlap = 2, DoubleClap = 3 }

    /// <summary>Shared pure-C# rules for Unarmed giant-hand slapping on Stage 0 (Đảo Tát) and Stage 4 (Đảo Tổng Lực).</summary>
    public static class SlapComboRules
    {
        public const double MinClickIntervalSeconds = 0.20;
        public const double MaxChainGapSeconds = 0.45;
        public const double MaxComboSpanSeconds = 1.00;
        public const double FinisherRecoveryCooldownSeconds = 1.80;
        public const double SingleSlapStaminaCost = 5;
        public const double DoubleClapStaminaCost = 10;
        public const double DoubleClapWindupSeconds = 0.10;
        public const double SingleSlapPoseSeconds = 0.36;
        public const double DoubleClapPoseSeconds = 0.55;
        public const double LightKnockbackSpeed = 5.5;
        public const double LightKnockbackDuration = 0.20;
        public const double StrongKnockbackSpeed = 16.0;
        public const double StrongKnockbackDuration = 0.38;
        public const double SingleSlapReach = 1.80;
        public const double DoubleClapReach = 2.05;

        public static bool IsEnabled(int stageIndex, WeaponKind kind)
            => kind == WeaponKind.Unarmed && (stageIndex == 0 || stageIndex == 4);

        public static int BaseDamage(SlapComboStep step)
            => step == SlapComboStep.DoubleClap ? 2 : 1;

        public static double CooldownAfter(SlapComboStep step)
            => step == SlapComboStep.DoubleClap ? FinisherRecoveryCooldownSeconds : MinClickIntervalSeconds;

        public static double StaminaCost(SlapComboStep step)
            => step == SlapComboStep.DoubleClap ? DoubleClapStaminaCost
                : step == SlapComboStep.LeftSlap || step == SlapComboStep.RightSlap ? SingleSlapStaminaCost : 0;

        public static double WindupSeconds(SlapComboStep step)
            => step == SlapComboStep.DoubleClap ? DoubleClapWindupSeconds : 0.0;

        public static double PoseSeconds(SlapComboStep step)
            => step == SlapComboStep.DoubleClap ? DoubleClapPoseSeconds : SingleSlapPoseSeconds;

        public static double ReachFor(SlapComboStep step, double fallbackRange)
            => step == SlapComboStep.DoubleClap ? Math.Max(fallbackRange, DoubleClapReach) : fallbackRange;

        public static void KnockbackFor(SlapComboStep step, out double speed, out double duration)
        {
            if (step == SlapComboStep.DoubleClap) { speed = StrongKnockbackSpeed; duration = StrongKnockbackDuration; }
            else if (step == SlapComboStep.LeftSlap || step == SlapComboStep.RightSlap) { speed = LightKnockbackSpeed; duration = LightKnockbackDuration; }
            else { speed = 0; duration = 0; }
        }
    }

    /// <summary>Authoritative rhythmic RMB 3-hit slap state machine; LMB alternates Left/Right and resets any RMB chain.</summary>
    public sealed class SlapComboState
    {
        private int chainCount;
        private double chainStart;
        private double lastAt = double.NegativeInfinity;
        private bool nextRight;

        public void Reset() { chainCount = 0; chainStart = 0; lastAt = double.NegativeInfinity; nextRight = false; }

        public bool TryAdvance(double now, bool isSecondarySlap, out SlapComboStep step, Func<double, bool> trySpendStamina = null)
        {
            step = SlapComboStep.None;
            if (!Ballistics.Finite(now) || now < 0) return false;
            if (!isSecondarySlap)
            {
                chainCount = 0; chainStart = 0;
                step = nextRight ? SlapComboStep.RightSlap : SlapComboStep.LeftSlap;
                nextRight = !nextRight;
                lastAt = now;
                return true;
            }
            if (now - lastAt < SlapComboRules.MinClickIntervalSeconds - 1e-9) return false;
            var continuing = chainCount > 0 && now - lastAt <= SlapComboRules.MaxChainGapSeconds + 1e-9
                && now - chainStart <= SlapComboRules.MaxComboSpanSeconds + 1e-9;
            var finishing = continuing && chainCount != 1;
            var candidate = finishing
                ? SlapComboStep.DoubleClap
                : (nextRight ? SlapComboStep.RightSlap : SlapComboStep.LeftSlap);
            if (trySpendStamina != null && !trySpendStamina(SlapComboRules.StaminaCost(candidate))) return false;
            if (finishing)
            {
                chainCount = 0; chainStart = 0; lastAt = now; nextRight = false;
            }
            else if (continuing)
            {
                chainCount = 2; lastAt = now; nextRight = !nextRight;
            }
            else
            {
                chainCount = 1; chainStart = now; lastAt = now; nextRight = !nextRight;
            }
            step = candidate;
            return true;
        }
    }

    /// <summary>Deterministic server-side hit-zone rules derived from victim capsule height and facing alignment.</summary>
    public static class HitZoneResolver
    {
        public static HitZone Evaluate(WeaponKind kind, bool isThrow, double hitY, double victimFeetY, double victimHeight,
            double hitDirX, double hitDirZ, double victimForwardX, double victimForwardZ)
        {
            if (!Ballistics.Finite(hitY) || !Ballistics.Finite(victimFeetY) || !Ballistics.Finite(victimHeight) || victimHeight <= 0.01)
                return HitZone.Body;
            var h = (hitY - victimFeetY) / victimHeight;
            if (h < 0) h = 0; else if (h > 1) h = 1;
            var dot = HorizontalDot(hitDirX, hitDirZ, victimForwardX, victimForwardZ);
            if (!isThrow && kind == WeaponKind.Unarmed)
                return h >= 0.55 && dot <= -0.25 ? HitZone.Face : HitZone.Body;
            if (isThrow && kind == WeaponKind.Slipper)
                return h >= 0.72 ? HitZone.Head : HitZone.Body;
            if (!isThrow && kind == WeaponKind.Broom)
                return h <= 0.75 && dot >= 0.25 ? HitZone.Butt : HitZone.Body;
            if (!isThrow && kind == WeaponKind.FishGun)
                return h >= 0.72 ? HitZone.Head : HitZone.Body;
            return HitZone.Body;
        }

        public static int BonusDamage(WeaponKind kind, bool isThrow, HitZone zone)
        {
            switch (zone)
            {
                case HitZone.Face: return !isThrow && kind == WeaponKind.Unarmed ? 1 : 0;
                case HitZone.Head: return !isThrow && kind == WeaponKind.FishGun ? 4 : isThrow && kind == WeaponKind.Slipper ? 1 : 0;
                case HitZone.Butt: return !isThrow && kind == WeaponKind.Broom ? 2 : 0;
                default: return 0;
            }
        }

        private static double HorizontalDot(double ax, double az, double bx, double bz)
        {
            if (!Ballistics.Finite(ax) || !Ballistics.Finite(az) || !Ballistics.Finite(bx) || !Ballistics.Finite(bz)) return 0;
            var aLen = Math.Sqrt(ax * ax + az * az);
            var bLen = Math.Sqrt(bx * bx + bz * bz);
            if (aLen <= 1e-6 || bLen <= 1e-6) return 0;
            return (ax * bx + az * bz) / (aLen * bLen);
        }
    }

    /// <summary>Server-authoritative Slipper RMB hold-to-charge throw scaling.</summary>
    public static class SlipperChargeRules
    {
        public const double MaxChargeSeconds = 1.2;
        public const double MaxBonusHorizontalSpeed = 8.0;
        public const double MaxBonusUpwardSpeed = 0.3;
        public const double BaseFlightLifetimeSeconds = 4.0;
        public const double MaxBonusFlightLifetimeSeconds = 1.5;

        public static double ChargeFraction(double elapsedSeconds)
            => !Ballistics.Finite(elapsedSeconds) || elapsedSeconds <= 0 ? 0
                : elapsedSeconds >= MaxChargeSeconds ? 1 : elapsedSeconds / MaxChargeSeconds;

        public static double ThrowSpeed(double chargeFraction, bool sprinting)
        {
            var c = Clamp01(chargeFraction);
            var baseSpeed = SprintRules.BaseThrowSpeed + MaxBonusHorizontalSpeed * c;
            return sprinting ? baseSpeed * SprintRules.ThrowSpeedMultiplier : baseSpeed;
        }

        public static double UpwardSpeed(double chargeFraction)
            => SprintRules.ThrowUpwardSpeed + MaxBonusUpwardSpeed * Clamp01(chargeFraction);

        public static double FlightLifetimeSeconds(double chargeFraction)
            => BaseFlightLifetimeSeconds + MaxBonusFlightLifetimeSeconds * Clamp01(chargeFraction);

        public static int BaseThrowDamage(double chargeFraction)
        {
            var c = Clamp01(chargeFraction);
            return c >= 0.85 ? 3 : c >= 0.45 ? 2 : 1;
        }

        private static double Clamp01(double value) => !Ballistics.Finite(value) || value <= 0 ? 0 : value >= 1 ? 1 : value;
    }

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
        public const int SlipperDurability = 4;
        public static int DurabilityAfterThrowHit(int remaining, bool dealtDamage)
            => Math.Max(0, remaining - (dealtDamage ? 1 : 0));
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
        public int MaximumUses => OwnsRanged ? WeaponProfile.Ranged.Magazine : Kind == WeaponKind.Slipper ? SlipperDurability : HasWeapon ? ClubDurability : 0;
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
            var maxDurability = drop.Kind == CombatPickupKind.DamageBuff ? SlipperDurability : ClubDurability;
            if (WeaponProfile.IsMeleePickup(drop.Kind) && drop.Durability > 0 && drop.Durability <= maxDurability && drop.Ammo == 0)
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
                case CombatPickupKind.DamageBuff: return new CombatLoadout(WeaponMode.Melee, false, 0, SlipperDurability, WeaponKind.Slipper);
                case CombatPickupKind.Broom: return new CombatLoadout(WeaponMode.Melee, false, 0, ClubDurability, WeaponKind.Broom);
                case CombatPickupKind.RangedWeapon: return rangedEnabled ? new CombatLoadout(WeaponMode.Ranged, true, WeaponProfile.Ranged.Magazine, 0, WeaponKind.FishGun) : this;
                default: return this;
            }
        }
    }

    /// <summary>Two bounded horizontal impulses. Analytic integration is independent of render rate.</summary>
    public sealed class CombatImpulse
    {
        public const double DefaultHurtSpeed = 4.0;
        public const double DefaultHurtDuration = 0.18;
        public const double MaxImpulseSpeed = 20.0;
        private double hurtX, hurtZ, hurtAt, recoilX, recoilZ, recoilAt;
        private double hurtThrough, recoilThrough;
        private double hurtDuration = DefaultHurtDuration, hurtCap = DefaultHurtSpeed;
        public void Clear()
        {
            hurtX = hurtZ = recoilX = recoilZ = hurtAt = recoilAt = hurtThrough = recoilThrough = 0;
            hurtDuration = DefaultHurtDuration; hurtCap = DefaultHurtSpeed;
        }
        public void Push(double x, double z, double now, bool recoil)
        {
            if (recoil) PushRecoil(x, z, now);
            else Push(x, z, now, DefaultHurtSpeed, DefaultHurtDuration);
        }
        public void Push(double x, double z, double now, double speed, double duration)
        {
            if (!Ballistics.Finite(x) || !Ballistics.Finite(z) || !Ballistics.Finite(now)
                || !Ballistics.Finite(speed) || !Ballistics.Finite(duration) || speed <= 0 || duration <= 0) return;
            var scale = Math.Max(Math.Abs(x), Math.Abs(z)); if (scale < 1e-8) return;
            x /= scale; z /= scale; var length = Math.Sqrt(x * x + z * z);
            var clampedSpeed = Math.Min(speed, MaxImpulseSpeed);
            var clampedDuration = Math.Max(0.05, Math.Min(duration, 0.60));
            hurtX = x / length * clampedSpeed; hurtZ = z / length * clampedSpeed;
            hurtAt = hurtThrough = now; hurtDuration = clampedDuration;
            hurtCap = Math.Max(DefaultHurtSpeed, clampedSpeed);
            recoilX = recoilZ = 0;
        }
        private void PushRecoil(double x, double z, double now)
        {
            if (!Ballistics.Finite(x) || !Ballistics.Finite(z) || !Ballistics.Finite(now)) return;
            var scale = Math.Max(Math.Abs(x), Math.Abs(z)); if (scale < 1e-8) return;
            x /= scale; z /= scale; var length = Math.Sqrt(x * x + z * z);
            recoilX = x / length * .75; recoilZ = z / length * .75; recoilAt = recoilThrough = now;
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
            var h = Area(now, dt, hurtAt, ref hurtThrough, hurtDuration); var r = Area(now, dt, recoilAt, ref recoilThrough, .10);
            var x = hurtX * h + recoilX * r; var z = hurtZ * h + recoilZ * r;
            var length = Math.Sqrt(x * x + z * z); var cap = hurtCap * dt;
            if (length > cap) { x *= cap / length; z *= cap / length; }
            return new BallisticPoint(x, 0, z);
        }
    }

    public readonly struct CombatWeaponDrop
    {
        public CombatWeaponDrop(CombatPickupKind kind, int ammo, double nextAttackAt)
            : this(kind, ammo, kind == CombatPickupKind.DamageBuff ? CombatLoadout.SlipperDurability : WeaponProfile.IsMeleePickup(kind) ? CombatLoadout.ClubDurability : 0, nextAttackAt) { }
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
        public const double ThrowGravity = 18.0;
        public const double MinThrowVerticalSpeed = -32.0;
        public const double MaxThrowVerticalSpeed = 32.0;
        public static bool Finite(double n) => !double.IsNaN(n) && !double.IsInfinity(n);
        private static bool Valid(BallisticPoint p) => Finite(p.X) && Finite(p.Y) && Finite(p.Z);

        /// <summary>Solves bounded parabolic launch velocity from actual throw origin to resolved aim point.</summary>
        public static bool SolveThrowVelocity(
            BallisticPoint origin,
            BallisticPoint target,
            double horizontalSpeed,
            double gravity,
            double fallbackDirX,
            double fallbackDirZ,
            double fallbackUpwardSpeed,
            out BallisticPoint velocity)
        {
            velocity = default;
            if (!Valid(origin) || !Valid(target) || !Finite(horizontalSpeed) || horizontalSpeed <= 1e-4
                || !Finite(gravity) || gravity < 0)
                return false;

            var dx = target.X - origin.X;
            var dy = target.Y - origin.Y;
            var dz = target.Z - origin.Z;
            if (!Finite(dx) || !Finite(dy) || !Finite(dz)) return false;

            var horizontal = Math.Sqrt(dx * dx + dz * dz);
            if (!Finite(horizontal) || horizontal < 0.05)
            {
                var fl = Finite(fallbackDirX) && Finite(fallbackDirZ)
                    ? Math.Sqrt(fallbackDirX * fallbackDirX + fallbackDirZ * fallbackDirZ) : 0;
                var fx = fl > 1e-6 ? fallbackDirX / fl : 0;
                var fz = fl > 1e-6 ? fallbackDirZ / fl : 1;
                var up = Finite(fallbackUpwardSpeed) ? fallbackUpwardSpeed : SprintRules.ThrowUpwardSpeed;
                if (up < MinThrowVerticalSpeed) up = MinThrowVerticalSpeed;
                else if (up > MaxThrowVerticalSpeed) up = MaxThrowVerticalSpeed;
                velocity = new BallisticPoint(fx * horizontalSpeed, up, fz * horizontalSpeed);
                return true;
            }

            var time = horizontal / horizontalSpeed;
            var vy = dy / time + 0.5 * gravity * time;
            if (!Finite(vy)) vy = Finite(fallbackUpwardSpeed) ? fallbackUpwardSpeed : SprintRules.ThrowUpwardSpeed;
            if (vy < MinThrowVerticalSpeed) vy = MinThrowVerticalSpeed;
            else if (vy > MaxThrowVerticalSpeed) vy = MaxThrowVerticalSpeed;

            velocity = new BallisticPoint(dx / horizontal * horizontalSpeed, vy, dz / horizontal * horizontalSpeed);
            return true;
        }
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

    /// <summary>Deterministic auto-pickup contention: earliest arrival tick, then closest sqr-distance, then lowest id.</summary>
    public sealed class PickupContentionTracker
    {
        public const double ThrowerRePickupGraceSeconds = 0.6;
        private readonly Dictionary<ulong, ulong> arrivals = new Dictionary<ulong, ulong>(4);
        private readonly HashSet<ulong> seen = new HashSet<ulong>();
        private readonly List<ulong> stale = new List<ulong>(4);
        private ulong tick;
        private bool hasBest;
        private ulong bestId;
        private ulong bestArrival;
        private double bestSqrDistance;

        public static bool IsThrowerGraceActive(double now, double graceUntil)
            => Ballistics.Finite(now) && Ballistics.Finite(graceUntil) && now < graceUntil;

        public void Reset()
        {
            arrivals.Clear();
            seen.Clear();
            stale.Clear();
            tick = 0;
            hasBest = false;
        }

        public void BeginStep()
        {
            tick++;
            seen.Clear();
            hasBest = false;
            bestId = 0;
            bestArrival = ulong.MaxValue;
            bestSqrDistance = double.PositiveInfinity;
        }

        public void Consider(ulong id, double sqrDistance, bool canClaim)
        {
            if (!Ballistics.Finite(sqrDistance) || sqrDistance < 0) return;
            seen.Add(id);
            if (!arrivals.TryGetValue(id, out var arrival))
            {
                arrival = tick;
                arrivals[id] = arrival;
            }
            if (!canClaim) return;
            if (!hasBest
                || arrival < bestArrival
                || arrival == bestArrival && (sqrDistance < bestSqrDistance - 1e-9
                    || Math.Abs(sqrDistance - bestSqrDistance) <= 1e-9 && id < bestId))
            {
                hasBest = true;
                bestId = id;
                bestArrival = arrival;
                bestSqrDistance = sqrDistance;
            }
        }

        public bool EndStep(out ulong winnerId)
        {
            stale.Clear();
            foreach (var key in arrivals.Keys)
                if (!seen.Contains(key)) stale.Add(key);
            for (var i = 0; i < stale.Count; i++)
                arrivals.Remove(stale[i]);
            winnerId = hasBest ? bestId : 0;
            return hasBest;
        }
    }
}
