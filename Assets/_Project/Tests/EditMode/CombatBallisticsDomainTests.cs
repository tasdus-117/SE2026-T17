using System;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class CombatBallisticsDomainTests
    {
        [Test] public void IrregularElapsedFramesNeverCountRecoilTwice()
        {
            var impulse=new CombatImpulse(); impulse.Push(1,0,.1,true);
            double displacement=0;
            displacement+=impulse.Step(.1,.1).X;
            displacement+=impulse.Step(.116,.016).X;
            displacement+=impulse.Step(.196,.08).X;
            displacement+=impulse.Step(.216,.02).X;
            Assert.That(displacement,Is.EqualTo(.0375).Within(1e-10));
            Assert.That(impulse.Step(.216,.02).X,Is.Zero,"A repeated sample cannot integrate an interval twice.");
        }
        [Test] public void RespawnProtectionExpiresAtExactBoundaryAndReconnectNeverExtendsIt()
        {
            var match = new MatchSessionRuntime("protection", new GameplayConfiguration(maxHealth:10,countdownDurationSeconds:0,spawnProtectionSeconds:1,respawnDelaySeconds:.1));
            match.AddParticipant("A",1,0,0); match.AddParticipant("B",2,1,0); match.LockRoster(0);
            match.BindSpawn(1,0); match.BindSpawn(2,0); match.Tick(0);
            var b=match.ByParticipant("B");
            Assert.That(match.TryDamage("B",b.LifeId,10,.999999),Is.False);
            Assert.That(match.TryDamage("B",b.LifeId,10,1),Is.True);
            Assert.That(match.TryRespawn("B",b.LifeId,1.1,true),Is.True);
            var deadline=b.Character.ProtectionUntilSeconds;
            Assert.That(deadline,Is.EqualTo(2.1).Within(1e-10));
            match.AssignPlayerSession(2,"B-session",1); match.RetainConnection(2,1.2); match.RebindConnection("B",3,2,1.2); match.CommitBinding("B",2,1.2);
            Assert.That(b.Character.ProtectionUntilSeconds,Is.EqualTo(deadline));
            Assert.That(match.TryDamage("B",b.LifeId,1,deadline-.000001),Is.False);
            Assert.That(match.TryDamage("B",b.LifeId,1,deadline),Is.True);
            Assert.That(match.TryDamage("B",b.LifeId,1,deadline+.000001),Is.True);
            Assert.That(b.Character.Health,Is.EqualTo(8));
        }
        [TestCase(30)] [TestCase(60)] [TestCase(240)]
        public void ImpulseIntegrationIsBoundedAndIndependentOfRate(int rate)
        {
            var impulse = new CombatImpulse(); impulse.Push(3, 4, 0, false);
            double x = 0, z = 0;
            for (var i = 0; i < rate; i++) { var p = impulse.Step((double)(i+1) / rate, 1d / rate); x += p.X; z += p.Z; }
            Assert.That(x, Is.EqualTo(.216).Within(1e-9)); Assert.That(z, Is.EqualTo(.288).Within(1e-9));
            impulse.Push(0, -1, 1, true);
            Assert.That(impulse.Step(1.1, .1).Z, Is.EqualTo(-.0375).Within(1e-9));
            impulse.Clear(); Assert.That(impulse.Step(1, .1).Z, Is.Zero);
        }
        [Test] public void InvalidImpulseAndZeroDirectionCannotCreateDisplacement()
        {
            var impulse = new CombatImpulse(); impulse.Push(double.NaN, 1, 0, false); impulse.Push(0, 0, 0, false);
            Assert.That(impulse.Step(0, 1).X, Is.Zero); Assert.That(impulse.Step(0, 1).Z, Is.Zero);
            impulse.Push(0, 1, 0, false); impulse.Push(-1, 0, .01, false);
            var p = impulse.Step(.19, .18); Assert.That(p.X, Is.EqualTo(-.36).Within(1e-9)); Assert.That(p.Z, Is.Zero);
        }
        private const double Stage5 = 240;
        [Test] public void SlipperRejectsMeleeAndThrowPreservesDurabilityOnLaunch()
        {
            var match = Match(); var p = match.ByParticipant("A");
            Assert.That(match.TryCombatPickup("A", CombatPickupKind.DamageBuff, Stage5 + 1), Is.True);
            Assert.That(match.TryAttack("A", p.LifeId, Stage5 + 1), Is.False);
            Assert.That(p.Character.NextShotAtSeconds, Is.Zero);
            Assert.That(match.TryThrowWeapon("A", p.LifeId, Stage5 + 1, out var drop), Is.True);
            Assert.That(drop.Durability, Is.EqualTo(4));
            Assert.That(p.Character.NextShotAtSeconds, Is.EqualTo(Stage5 + 2));
        }
        [Test] public void BroomIsObtainableMeleeAndTransfersFiniteResourcesAndDeadline()
        {
            var match = Match(false); var a = match.ByParticipant("A");
            var broom = (CombatPickupKind)3;
            Assert.That(match.TryCombatPickup("A", broom, Stage5 + 1), Is.True);
            Assert.That(a.Character.Loadout.Mode, Is.EqualTo(WeaponMode.Melee));
            Assert.That(match.TryAttack("A", a.LifeId, Stage5 + 1), Is.True);
            Assert.That(a.Character.NextShotAtSeconds, Is.EqualTo(Stage5 + 1.95).Within(1e-10));
            Assert.That(match.TryThrowWeapon("A", a.LifeId, Stage5 + 2, out var drop), Is.True);
            Assert.That(drop.Kind, Is.EqualTo(broom)); Assert.That(drop.Durability, Is.EqualTo(11));
            Assert.That(match.TryRecoverWeapon("B", drop, Stage5 + 2), Is.True);
            var b = match.ByParticipant("B");
            Assert.That(b.Character.Loadout.Durability, Is.EqualTo(11));
            Assert.That(match.TryAttack("B", b.LifeId, Stage5 + 2.99999), Is.False);
            Assert.That(match.TryAttack("B", b.LifeId, Stage5 + 3), Is.True);
        }
        [TestCase(CombatPickupKind.DamageBuff, CombatPickupKind.RangedWeapon)]
        [TestCase(CombatPickupKind.RangedWeapon, CombatPickupKind.DamageBuff)]
        [TestCase(CombatPickupKind.RangedWeapon, CombatPickupKind.RangedWeapon)]
        public void HoldingAnyWeaponRejectsAnotherWithoutChangingLoadout(CombatPickupKind first, CombatPickupKind second)
        {
            var match = Match(); var p = match.ByParticipant("A");
            Assert.That(match.TryCombatPickup("A", first, Stage5 + 1), Is.True);
            var held = p.Character.Loadout;
            Assert.That(match.TryCombatPickup("A", second, Stage5 + 1), Is.False);
            Assert.That(p.Character.Loadout, Is.SameAs(held));
            Assert.That(match.ToggleWeapon("A", Stage5 + 1), Is.False);
        }
        [Test] public void ClubSpendsAcceptedMissesAndBreaksOnTwelfthAttack()
        {
            var match = Match(); var p = match.ByParticipant("A");
            match.TryCombatPickup("A", CombatPickupKind.Broom, Stage5 + 1);
            for (var i = 1; i <= 12; i++)
            {
                Assert.That(p.Character.Loadout.DamageBonus, Is.EqualTo(1));
                Assert.That(match.TryAttack("A", p.LifeId, Stage5 + i), Is.True);
                Assert.That(match.TryAttack("A", p.LifeId, Stage5 + i + .94999), Is.False);
            }
            Assert.That(p.Character.Loadout, Is.SameAs(CombatLoadout.Empty));
            Assert.That(match.TryThrowWeapon("A", p.LifeId, Stage5 + 13, out _), Is.False);
        }
        [Test] public void SlipperHasDurabilityFourAndChargeScaling()
        {
            var match = Match(); var p = match.ByParticipant("A");
            Assert.That(match.TryCombatPickup("A", CombatPickupKind.DamageBuff, Stage5 + 1), Is.True);
            Assert.That(p.Character.Loadout.Durability, Is.EqualTo(CombatLoadout.SlipperDurability));
            Assert.That(p.Character.Loadout.Durability, Is.EqualTo(4));
            Assert.That(p.Character.Loadout.MaximumUses, Is.EqualTo(4));
            Assert.That(SlipperChargeRules.ChargeFraction(0), Is.Zero);
            Assert.That(SlipperChargeRules.ChargeFraction(SlipperChargeRules.MaxChargeSeconds * 0.5), Is.EqualTo(0.5).Within(1e-9));
            Assert.That(SlipperChargeRules.ChargeFraction(SlipperChargeRules.MaxChargeSeconds * 2), Is.EqualTo(1.0).Within(1e-9));
            Assert.That(SlipperChargeRules.ThrowSpeed(1.0, false), Is.GreaterThan(SlipperChargeRules.ThrowSpeed(0.0, false)));
            Assert.That(SlipperChargeRules.UpwardSpeed(1.0), Is.GreaterThan(SlipperChargeRules.UpwardSpeed(0.0)));
            Assert.That(SlipperChargeRules.FlightLifetimeSeconds(1.0), Is.GreaterThan(SlipperChargeRules.FlightLifetimeSeconds(0.0)));
            Assert.That(SlipperChargeRules.BaseThrowDamage(0.0), Is.EqualTo(1));
            Assert.That(SlipperChargeRules.BaseThrowDamage(0.5), Is.EqualTo(2));
            Assert.That(SlipperChargeRules.BaseThrowDamage(1.0), Is.EqualTo(3));
        }
        [Test] public void HitZoneResolver_AwardsDistinctBonusesPerWeaponAndGeometry()
        {
            // Unarmed slap: upper-front => Face (+1); side/rear/low => Body (0).
            Assert.That(HitZoneResolver.Evaluate(WeaponKind.Unarmed, false, 1.35, 0, 2.0, 0, 1, 0, -1), Is.EqualTo(HitZone.Face));
            Assert.That(HitZoneResolver.BonusDamage(WeaponKind.Unarmed, false, HitZone.Face), Is.EqualTo(1));
            Assert.That(HitZoneResolver.Evaluate(WeaponKind.Unarmed, false, 1.35, 0, 2.0, 0, 1, 0, 1), Is.EqualTo(HitZone.Body));
            Assert.That(HitZoneResolver.Evaluate(WeaponKind.Unarmed, false, 0.5, 0, 2.0, 0, 1, 0, -1), Is.EqualTo(HitZone.Body));

            // Slipper throw: top capsule => Head (+1); torso => Body (0).
            Assert.That(HitZoneResolver.Evaluate(WeaponKind.Slipper, true, 1.65, 0, 2.0, 0, 1, 0, 1), Is.EqualTo(HitZone.Head));
            Assert.That(HitZoneResolver.BonusDamage(WeaponKind.Slipper, true, HitZone.Head), Is.EqualTo(1));
            Assert.That(HitZoneResolver.Evaluate(WeaponKind.Slipper, true, 1.0, 0, 2.0, 0, 1, 0, 1), Is.EqualTo(HitZone.Body));

            // Broom melee: lower-rear => Butt (+2); front/high => Body (0).
            Assert.That(HitZoneResolver.Evaluate(WeaponKind.Broom, false, 1.0, 0, 2.0, 0, 1, 0, 1), Is.EqualTo(HitZone.Butt));
            Assert.That(HitZoneResolver.BonusDamage(WeaponKind.Broom, false, HitZone.Butt), Is.EqualTo(2));
            Assert.That(HitZoneResolver.Evaluate(WeaponKind.Broom, false, 1.0, 0, 2.0, 0, 1, 0, -1), Is.EqualTo(HitZone.Body));
            Assert.That(HitZoneResolver.Evaluate(WeaponKind.Broom, false, 1.75, 0, 2.0, 0, 1, 0, 1), Is.EqualTo(HitZone.Body));

            // FishGun ranged: top capsule => Head (+4, highest bonus!); torso => Body (0).
            Assert.That(HitZoneResolver.Evaluate(WeaponKind.FishGun, false, 1.70, 0, 2.0, 0, 1, 0, -1), Is.EqualTo(HitZone.Head));
            Assert.That(HitZoneResolver.BonusDamage(WeaponKind.FishGun, false, HitZone.Head), Is.EqualTo(4));
            Assert.That(HitZoneResolver.BonusDamage(WeaponKind.FishGun, false, HitZone.Head),
                Is.GreaterThan(HitZoneResolver.BonusDamage(WeaponKind.Broom, false, HitZone.Butt)));
            Assert.That(HitZoneResolver.Evaluate(WeaponKind.FishGun, false, 1.25, 0, 2.0, 0, 1, 0, -1), Is.EqualTo(HitZone.Body));
        }
        [Test] public void EmptyGunStaysEquippedAndCannotBeRefilledByAnyPickup()
        {
            var match = Match(); var p = match.ByParticipant("A");
            match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, Stage5 + 1);
            for (var i = 1; i <= 12; i++) match.TryAttack("A", p.LifeId, Stage5 + i);
            Assert.That(p.Character.Loadout.OwnsRanged, Is.True);
            var empty = p.Character.Loadout;
            foreach (CombatPickupKind kind in Enum.GetValues(typeof(CombatPickupKind)))
                Assert.That(match.TryCombatPickup("A", kind, Stage5 + 13), Is.False);
            Assert.That(p.Character.Loadout, Is.SameAs(empty));
            Assert.That(match.TryAttack("A", p.LifeId, Stage5 + 13), Is.False);
            Assert.That(p.Character.NextShotAtSeconds, Is.EqualTo(Stage5 + 13));
        }
        [TestCase(-2, 2, true, .25)] [TestCase(0, 2, true, 0)]
        [TestCase(2, 3, false, 0)] [TestCase(2, -2, true, .25)]
        public void SegmentAabbClipsBothDirectionsAndInsideOrigins(double a, double b, bool hit, double expected)
        {
            var result = Ballistics.SegmentAabb(new BallisticPoint(a, 0, 0), new BallisticPoint(b, 0, 0),
                new BallisticPoint(-1, -1, -1), new BallisticPoint(1, 1, 1), out var fraction);
            Assert.That(result, Is.EqualTo(hit)); if (hit) Assert.That(fraction, Is.EqualTo(expected).Within(1e-9));
        }
        [TestCase(0, true)] [TestCase(1, true)] [TestCase(1.01, false)]
        public void PlayerCircleIncludesTangentAndRejectsOutside(double y, bool expected)
            => Assert.That(Ballistics.SegmentSphere(new BallisticPoint(-2, y, 0), new BallisticPoint(2, y, 0),
                new BallisticPoint(0, 0, 0), 1, out _), Is.EqualTo(expected));
        [Test] public void InvalidAndOverflowGeometryFailsClosed()
        {
            Assert.That(Ballistics.SegmentAabb(new BallisticPoint(double.NaN, 0, 0), default, default, new BallisticPoint(1, 1, 1), out _), Is.False);
            Assert.That(Ballistics.SegmentAabb(new BallisticPoint(-double.MaxValue, 0, 0), new BallisticPoint(double.MaxValue, 0, 0), default, new BallisticPoint(1, 1, 1), out _), Is.False);
            Assert.That(Ballistics.SegmentSphere(default, default, new BallisticPoint(2, 0, 0), 1, out _), Is.False);
            Assert.That(Ballistics.SegmentSphere(default, default, default, double.NaN, out _), Is.False);
        }
        [Test] public void MeleeAndRangedProfilesDoNotChangeM3Defaults()
        {
            var melee = WeaponProfile.Melee;
            Assert.That(melee.Damage, Is.EqualTo(1)); Assert.That(melee.Cooldown, Is.EqualTo(1)); Assert.That(melee.Range, Is.EqualTo(1.8));
            var match = Match(false); Assert.That(match.Configuration.MaxHealth, Is.EqualTo(10));
            Assert.That(match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, Stage5 + 1), Is.False);
            Assert.That(match.TryCombatPickup("A", CombatPickupKind.DamageBuff, Stage5 + 1), Is.True);
            Assert.That(match.ByParticipant("A").Character.Loadout.DamageBonus + melee.Damage, Is.EqualTo(2));
            Assert.That(WeaponProfile.Ranged.Range, Is.EqualTo(30)); Assert.That(WeaponProfile.Ranged.ProjectileSpeed, Is.EqualTo(24));
            Assert.That(WeaponProfile.Slipper.Range, Is.EqualTo(1.35));
            Assert.That(WeaponProfile.Broom.Range, Is.EqualTo(2.4));
            Assert.That(CombatLoadout.Empty.Pickup(CombatPickupKind.Broom, false).Kind, Is.EqualTo(WeaponKind.Broom));
        }
        [Test] public void AtomicAmmoCooldownAndRejectedSwitchPreserveOneDeadline()
        {
            var match = Match(); var player = match.ByParticipant("A");
            Assert.That(match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, Stage5 + 1), Is.True);
            Assert.That(match.TryAttack("A", player.LifeId, Stage5 + 1), Is.True);
            Assert.That(player.Character.Loadout.Ammo, Is.EqualTo(11)); Assert.That(player.Character.NextShotAtSeconds, Is.EqualTo(Stage5 + 2));
            Assert.That(match.TryAttack("A", player.LifeId, Stage5 + 1.99), Is.False);
            Assert.That(match.ToggleWeapon("A", Stage5 + 1.99), Is.False); Assert.That(match.TryAttack("A", player.LifeId, Stage5 + 1.99), Is.False);
            Assert.That(player.Character.Loadout.Ammo, Is.EqualTo(11));
            Assert.That(match.TryAttack("A", player.LifeId, Stage5 + 2), Is.True); Assert.That(player.Character.Loadout.Ammo, Is.EqualTo(10));
        }
        [Test] public void EmptyMagazineRejectsWithoutCooldownAndAmmoPickupIsDisabled()
        {
            var match = Match(); var player = match.ByParticipant("A"); match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, Stage5 + 1);
            for (var i = 1; i <= 12; i++) Assert.That(match.TryAttack("A", player.LifeId, Stage5 + i), Is.True);
            Assert.That(player.Character.Loadout.Ammo, Is.Zero); Assert.That(match.TryAttack("A", player.LifeId, Stage5 + 13), Is.False);
            Assert.That(player.Character.NextShotAtSeconds, Is.EqualTo(Stage5 + 13));
            Assert.That(match.TryCombatPickup("A", CombatPickupKind.Ammo, Stage5 + 13), Is.False);
            Assert.That(player.Character.Loadout.Ammo, Is.Zero);
            Assert.That(CombatLoadout.Empty.Pickup(CombatPickupKind.Ammo, true), Is.SameAs(CombatLoadout.Empty));
        }
        [Test] public void WrongLifeGraceAndUnackedBindingsCannotSpendAmmunition()
        {
            var match = Match(); var p = match.ByParticipant("A"); match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, Stage5 + 1);
            Assert.That(match.TryAttack("A", p.LifeId + 1, Stage5 + 1), Is.False);
            match.AssignPlayerSession(1, "player-A", 1); match.RetainConnection(1, Stage5 + 1);
            Assert.That(match.TryAttack("A", p.LifeId, Stage5 + 1), Is.False); match.RebindConnection("A", 3, 2, Stage5 + 1);
            Assert.That(match.TryAttack("A", p.LifeId, Stage5 + 1), Is.False);
            Assert.That(p.Character.Loadout.Ammo, Is.EqualTo(12)); match.CommitBinding("A", 2, Stage5 + 1);
            var gate = new ShotRequestGate();
            Assert.That(gate.Process(1, 1, 999, 1, 1, 2, 1, true), Is.EqualTo(ShotRejection.WrongBinding));
            Assert.That(gate.Process(1, 1, 999, 1, 1, 2, 2, false), Is.EqualTo(ShotRejection.WrongBinding));
            Assert.That(gate.Process(1, 1, 1, 1, 1, 2, 2, true), Is.EqualTo(ShotRejection.None));
            Assert.That(match.TryAttack("A", p.LifeId, Stage5 + 1), Is.True);
        }
        [Test] public void DeathClearsWeaponAmmoBuffAndRespawnDoesNotRestoreThem()
        {
            var match = Match(); var p = match.ByParticipant("A"); match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, Stage5 + 1);
            match.TryCombatPickup("A", CombatPickupKind.DamageBuff, Stage5 + 1); match.TryDamage("A", p.LifeId, 10, Stage5 + 1);
            Assert.That(p.Character.Loadout, Is.SameAs(CombatLoadout.Empty));
            Assert.That(match.TryRespawn("A", p.LifeId, Stage5 + 5, true), Is.True);
            Assert.That(p.Character.Loadout.Mode, Is.EqualTo(WeaponMode.Melee)); Assert.That(p.Character.Loadout.Ammo, Is.Zero);
        }
        [Test] public void ReconnectRetainsWeaponAmmoAndDeadlineWhileBuffLossIsIndependent()
        {
            var match = Match(); var p = match.ByParticipant("A"); match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, Stage5 + 1);
            match.TryCombatPickup("A", CombatPickupKind.DamageBuff, Stage5 + 1); match.TryAttack("A", p.LifeId, Stage5 + 1);
            match.AssignPlayerSession(1, "A-session", 1); match.RetainConnection(1, Stage5 + 1); match.RemoveCombatBuff("A");
            match.RebindConnection("A", 3, 2, Stage5 + 1.1); match.CommitBinding("A", 2, Stage5 + 1.1);
            Assert.That(p.Character.Loadout.Mode, Is.EqualTo(WeaponMode.Ranged)); Assert.That(p.Character.Loadout.Ammo, Is.EqualTo(11));
            Assert.That(p.Character.Loadout.DamageBonus, Is.Zero); Assert.That(p.Character.NextShotAtSeconds, Is.EqualTo(Stage5 + 2));
        }
        [Test] public void ThrowAndReclaimPreserveAmmoAndSharedDeadline()
        {
            var match = Match(); var p = match.ByParticipant("A");
            Assert.That(match.TryThrowWeapon("A", p.LifeId, Stage5 + 1, out _), Is.False);
            match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, Stage5 + 1);
            match.TryAttack("A", p.LifeId, Stage5 + 1);
            Assert.That(match.TryThrowWeapon("A", p.LifeId, Stage5 + 1.5, out _), Is.False);
            Assert.That(match.TryThrowWeapon("A", p.LifeId, Stage5 + 2, out var drop), Is.True);
            Assert.That(drop.Ammo, Is.EqualTo(11)); Assert.That(drop.NextAttackAt, Is.EqualTo(Stage5 + 3));
            Assert.That(p.Character.Loadout.OwnsRanged, Is.False);
            Assert.That(match.TryThrowWeapon("A", p.LifeId, Stage5 + 2, out _), Is.False);
            Assert.That(match.TryRecoverWeapon("B", drop, Stage5 + 2), Is.True);
            var b = match.ByParticipant("B"); Assert.That(b.Character.Loadout.Ammo, Is.EqualTo(11));
            Assert.That(match.TryAttack("B", b.LifeId, Stage5 + 2.9), Is.False);
            Assert.That(match.TryAttack("B", b.LifeId, Stage5 + 3), Is.True);
        }
        [Test] public void EmptyGunCanBeThrownButWrongLifeAndUnackedCannotThrow()
        {
            var match = Match(); var p = match.ByParticipant("A"); match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, Stage5 + 1);
            for (var i = 1; i <= 12; i++) match.TryAttack("A", p.LifeId, Stage5 + i);
            Assert.That(match.TryThrowWeapon("A", p.LifeId + 1, Stage5 + 13, out _), Is.False);
            match.AssignPlayerSession(1, "A", 1); match.RetainConnection(1, Stage5 + 13); match.RebindConnection("A", 3, 2, Stage5 + 13);
            Assert.That(match.TryThrowWeapon("A", p.LifeId, Stage5 + 13, out _), Is.False);
            match.CommitBinding("A", 2, Stage5 + 13);
            Assert.That(match.TryThrowWeapon("A", p.LifeId, Stage5 + 13, out var drop), Is.True);
            Assert.That(drop.Ammo, Is.Zero); Assert.That(match.TryRecoverWeapon("A", drop, Stage5 + 13), Is.True);
            Assert.That(p.Character.Loadout.Ammo, Is.Zero); Assert.That(match.TryAttack("A", p.LifeId, Stage5 + 14), Is.False);
        }
        [Test] public void ThrownClubTransfersRemainingDurabilityWithoutReserveSlot()
        {
            var match = Match(); var p = match.ByParticipant("A");
            match.TryCombatPickup("A", CombatPickupKind.Broom, Stage5 + 1); match.TryAttack("A", p.LifeId, Stage5 + 1);
            Assert.That(match.TryThrowWeapon("A", p.LifeId, Stage5 + 2, out var drop), Is.True);
            Assert.That(drop.Kind, Is.EqualTo(CombatPickupKind.Broom));
            Assert.That(drop.Durability, Is.EqualTo(11)); Assert.That(drop.Ammo, Is.Zero);
            Assert.That(p.Character.Loadout, Is.SameAs(CombatLoadout.Empty));
            Assert.That(match.TryRecoverWeapon("B", drop, Stage5 + 2), Is.True);
            var b = match.ByParticipant("B");
            Assert.That(b.Character.Loadout.Durability, Is.EqualTo(11));
            Assert.That(match.TryAttack("B", b.LifeId, Stage5 + 2.9), Is.False);
            Assert.That(b.Character.Loadout.Durability, Is.EqualTo(11));
            Assert.That(match.TryAttack("B", b.LifeId, Stage5 + 3), Is.True);
            Assert.That(b.Character.Loadout.Durability, Is.EqualTo(10));
            var tracker = new LootRespawnTracker(); tracker.TryPickUp("A");
            Assert.That(tracker.DropOnMap("A"), Is.True); Assert.That(tracker.DropOnMap("A"), Is.False);
            Assert.That(tracker.TryPickUp("B"), Is.True);
            tracker.DropOnMap("B"); Assert.That(tracker.MapItemLost(), Is.True);
            Assert.That(tracker.MapItemLost(), Is.False); Assert.That(tracker.RemainingSeconds, Is.EqualTo(30));
        }
        [TestCase(20)]
        [TestCase(50)]
        [TestCase(60)]
        [TestCase(144)]
        public void SprintBudgetIsPerPlayerAndRequiresRecovery(int hz)
        {
            var stamina = new SprintStamina();
            var other = new SprintStamina();
            for (int i = 0; i < hz * 5 / 2; i++)
            {
                stamina.Step(true, 1, 0, hz == 50 ? .0199999921f : 1f / hz);
                other.Step(true, 0, 0, 1f / hz);
            }
            Assert.That(other.Current, Is.EqualTo(50));
            Assert.That(stamina.Current, Is.Zero);
            Assert.That(stamina.Exhausted, Is.True);
            Assert.That(stamina.Step(true, 1, 0, 1), Is.False);
            Assert.That(stamina.Current, Is.Zero);
            Assert.That(stamina.Step(true, 1, 0, .70), Is.False);
            Assert.That(stamina.Current, Is.EqualTo(14).Within(1e-5));
            Assert.That(stamina.Step(false, 1, 0, .025), Is.False);
            Assert.That(stamina.Exhausted, Is.True);
            Assert.That(stamina.Step(true, 1, 0, .025), Is.True);
            Assert.That(stamina.Current, Is.EqualTo(15).Within(1e-5));
            Assert.That(stamina.Step(true, 1, 0, .5), Is.True);
            Assert.That(stamina.Current, Is.EqualTo(5).Within(1e-5));
            stamina.Step(false, 1, 0, 1.25);
            Assert.That(stamina.Current, Is.EqualTo(10).Within(1e-5));
            stamina.Step(false, 1, 0, 10);
            Assert.That(stamina.Current, Is.EqualTo(50));
            stamina.Step(true, 1, 0, 2.5);
            stamina.Reset();
            Assert.That(stamina.Current, Is.EqualTo(50));
            Assert.That(stamina.Exhausted, Is.False);
        }

        [Test]
        public void SprintStaminaTrySpendDeductsResetsDelayExhaustsAndRejectsWithoutMutation()
        {
            Assert.That(SprintStamina.Maximum, Is.EqualTo(50));
            Assert.That(SprintStamina.RecoveryThreshold, Is.EqualTo(15));
            var stamina = new SprintStamina();
            Assert.That(stamina.TrySpend(double.NaN), Is.False);
            Assert.That(stamina.TrySpend(double.PositiveInfinity), Is.False);
            Assert.That(stamina.TrySpend(double.NegativeInfinity), Is.False);
            Assert.That(stamina.TrySpend(-1), Is.False);
            Assert.That(stamina.Current, Is.EqualTo(50));
            Assert.That(stamina.Exhausted, Is.False);

            Assert.That(stamina.TrySpend(5), Is.True);
            Assert.That(stamina.Current, Is.EqualTo(45).Within(1e-9));
            Assert.That(stamina.TrySpend(5), Is.True);
            Assert.That(stamina.Current, Is.EqualTo(40).Within(1e-9));
            Assert.That(stamina.TrySpend(10), Is.True);
            Assert.That(stamina.Current, Is.EqualTo(30).Within(1e-9));

            // Spending resets the 1s regen delay.
            stamina.Step(false, 0, 0, 0.9);
            Assert.That(stamina.Current, Is.EqualTo(30).Within(1e-9));
            stamina.Step(false, 0, 0, 0.2);
            Assert.That(stamina.Current, Is.EqualTo(32).Within(1e-5));
            Assert.That(stamina.TrySpend(2), Is.True);
            stamina.Step(false, 0, 0, 0.9);
            Assert.That(stamina.Current, Is.EqualTo(30).Within(1e-5));

            // Insufficient balance rejects without mutating stamina or exhaustion.
            Assert.That(stamina.TrySpend(35), Is.False);
            Assert.That(stamina.Current, Is.EqualTo(30).Within(1e-5));
            Assert.That(stamina.Exhausted, Is.False);

            // Spending to zero exhausts and blocks further TrySpend until RecoveryThreshold (15).
            Assert.That(stamina.TrySpend(30), Is.True);
            Assert.That(stamina.Current, Is.Zero);
            Assert.That(stamina.Exhausted, Is.True);
            Assert.That(stamina.TrySpend(0), Is.False);
            Assert.That(stamina.TrySpend(5), Is.False);
            stamina.Step(false, 0, 0, 1.70);
            Assert.That(stamina.Current, Is.EqualTo(14).Within(1e-5));
            Assert.That(stamina.Exhausted, Is.True);
            Assert.That(stamina.TrySpend(5), Is.False);
            Assert.That(stamina.Current, Is.EqualTo(14).Within(1e-5));
            Assert.That(stamina.Exhausted, Is.True);
        }

        [Test] public void SprintRulesRequireMovementAndScaleSpeedJumpAndThrow()
        {
            Assert.That(SprintRules.IsActive(false, 1, 0), Is.False);
            Assert.That(SprintRules.IsActive(true, 0, 0), Is.False);
            Assert.That(SprintRules.IsActive(true, 1e-4, 0), Is.False);
            Assert.That(SprintRules.IsActive(true, 0.002, 0), Is.False);
            Assert.That(SprintRules.IsActive(true, 0.49, 0), Is.False);
            Assert.That(SprintRules.IsActive(true, 0.5, 0), Is.True);
            Assert.That(SprintRules.IsActive(true, double.NaN, 1), Is.False);
            Assert.That(SprintRules.IsActive(true, 1, 0), Is.True);
            Assert.That(SprintRules.IsActive(true, 0, -0.5), Is.True);
            Assert.That(SprintRules.SpeedMultiplier, Is.GreaterThan(1));
            Assert.That(SprintRules.JumpHeightMultiplier, Is.GreaterThan(1));
            Assert.That(SprintRules.ThrowSpeedMultiplier, Is.GreaterThan(1));
            Assert.That(SprintRules.ThrowSpeed(false), Is.EqualTo(SprintRules.BaseThrowSpeed));
            Assert.That(SprintRules.ThrowSpeed(true), Is.EqualTo(SprintRules.BaseThrowSpeed * SprintRules.ThrowSpeedMultiplier).Within(1e-9));
        }
        [Test] public void ArenaTerrainHeightIsDeterministicZeroAtSpawnsAndGentleSlope()
        {
            var spawns = new[] { (0d, -4d), (0d, 4d), (-3d, 0d), (-6d, -6d), (6d, -6d), (-6d, 6d), (6d, 6d) };
            var center = ArenaTerrain.Islands[0];
            foreach (var (sx, sz) in spawns)
            {
                Assert.That(center.Contains(sx, sz, 1.5), Is.True, $"Spawn ({sx}, {sz}) must sit safely inside center island.");
                Assert.That(ArenaTerrain.Height(sx, sz), Is.EqualTo(0d).Within(1e-6), $"Spawn ({sx}, {sz}) must sit at y=0.");
            }

            var islandPeaks = new double[ArenaTerrain.Islands.Count];
            var islandValleys = new double[ArenaTerrain.Islands.Count];
            var islandRanges = new double[ArenaTerrain.Islands.Count];
            var maxSlope = 0d;
            const double step = 0.35;

            for (var i = 0; i < ArenaTerrain.Islands.Count; i++)
            {
                var island = ArenaTerrain.Islands[i];
                var min = double.PositiveInfinity;
                var max = double.NegativeInfinity;
                var gentleCount = 0;
                var insideCount = 0;
                for (var x = island.MinX; x <= island.MaxX; x += step)
                    for (var z = island.MinZ; z <= island.MaxZ; z += step)
                    {
                        if (!island.Contains(x, z)) continue;
                        insideCount++;
                        var h = ArenaTerrain.Height(x, z);
                        Assert.That(h, Is.EqualTo(island.HeightAt(x, z)).Within(1e-9));
                        if (h < min) min = h;
                        if (h > max) max = h;
                        if (island.Contains(x + step, z) && island.Contains(x, z + step))
                        {
                            var dx = (ArenaTerrain.Height(x + step, z) - h) / step;
                            var dz = (ArenaTerrain.Height(x, z + step) - h) / step;
                            var slope = Math.Sqrt(dx * dx + dz * dz);
                            if (slope > maxSlope) maxSlope = slope;
                            if (slope < 0.42) gentleCount++;
                        }
                    }
                Assert.That(insideCount, Is.GreaterThan(200), $"Island {i} must have expanded playable area.");
                Assert.That(gentleCount, Is.GreaterThan(insideCount / 2), $"Island {i} must retain ample gentle ground for loot normal.y >= 0.9.");
                islandPeaks[i] = max;
                islandValleys[i] = min;
                islandRanges[i] = max - min;
                Assert.That(islandRanges[i], Is.GreaterThanOrEqualTo(0.45), $"Island {i} must have noticeable relief.");
            }

            Assert.That(maxSlope, Is.LessThan(0.45), "Terrain slope across all islands must stay well below CharacterController slopeLimit.");
            // Verify distinct relief kinds and noticeably different vertical profiles across islands.
            var distinctKinds = new System.Collections.Generic.HashSet<IslandReliefKind>();
            foreach (var island in ArenaTerrain.Islands) distinctKinds.Add(island.Relief);
            Assert.That(distinctKinds.Count, Is.EqualTo(ArenaTerrain.Islands.Count));
            Assert.That(islandPeaks[1], Is.GreaterThan(islandPeaks[0] + 0.35), "North twin hills must rise higher than the center meadow.");
            Assert.That(islandValleys[2], Is.LessThan(islandValleys[0] - 0.15), "South crater bowl must dip lower than the center meadow.");
            Assert.That(islandPeaks[4], Is.GreaterThan(islandPeaks[0] + 0.35), "West stepped plateau must rise above the center meadow.");

            var boxMin = ArenaTerrain.MinHeight(-1.5, 0.5, 1.5, 3.5);
            Assert.That(boxMin, Is.LessThanOrEqualTo(ArenaTerrain.Height(0, 2) + 1e-6));
            Assert.That(boxMin, Is.LessThanOrEqualTo(ArenaTerrain.Height(-1.5, 0.5) + 1e-6));
        }
        [Test] public void FiveOrganicIslandsAreNonRectangularExpandedAndHaveNonJumpableGaps()
        {
            Assert.That(ArenaTerrain.Islands.Count, Is.EqualTo(5));
            Assert.That(ArenaTerrain.TotalHalfExtent, Is.GreaterThan(40.0), "Expanded 5-island layout must widen outer islands and gaps.");

            // Each island must be non-rectangular and generously sized (~330+ m^2 each).
            var totalArea = 0d;
            for (var i = 0; i < ArenaTerrain.Islands.Count; i++)
            {
                var island = ArenaTerrain.Islands[i];
                Assert.That(ArenaTerrain.ContainsHorizontal(island.CenterX, island.CenterZ), Is.True);
                var minR = double.PositiveInfinity;
                var maxR = double.NegativeInfinity;
                var areaSum = 0d;
                const int samples = 180;
                for (var s = 0; s < samples; s++)
                {
                    var theta = s * 2.0 * Math.PI / samples;
                    var r = island.RadiusAt(theta);
                    if (r < minR) minR = r;
                    if (r > maxR) maxR = r;
                    areaSum += 0.5 * r * r * (2.0 * Math.PI / samples);
                }
                totalArea += areaSum;
                Assert.That(areaSum, Is.GreaterThan(280.0), $"Island {i} must be generously sized for combat.");
                Assert.That(maxR - minR, Is.GreaterThan(1.5), $"Island {i} must have organic non-circular/non-square radius variation.");
                var cornersOutside = 0;
                if (!island.Contains(island.MinX + 0.1, island.MinZ + 0.1)) cornersOutside++;
                if (!island.Contains(island.MaxX - 0.1, island.MinZ + 0.1)) cornersOutside++;
                if (!island.Contains(island.MinX + 0.1, island.MaxZ - 0.1)) cornersOutside++;
                if (!island.Contains(island.MaxX - 0.1, island.MaxZ - 0.1)) cornersOutside++;
                Assert.That(cornersOutside, Is.GreaterThanOrEqualTo(3), $"Island {i} must not be a rectangle.");
            }
            Assert.That(totalArea, Is.GreaterThan(1600.0), "Total playable area across all 5 expanded islands must exceed 1600 m^2.");

            // Verify that the measured gaps still block sprint-jumps.
            var center = ArenaTerrain.Islands[0];
            for (var i = 1; i < ArenaTerrain.Islands.Count; i++)
            {
                var sat = ArenaTerrain.Islands[i];
                var minGap = ArenaTerrain.MinimumBoundaryDistance(center, sat);
                Assert.That(minGap, Is.GreaterThan(SprintRules.JumpDistance(8, 1.62, -20) + 1.5), $"Gap between center and island {i} must block cross-island jumps.");
                for (var j = i + 1; j < ArenaTerrain.Islands.Count; j++)
                    Assert.That(ArenaTerrain.MinimumBoundaryDistance(sat, ArenaTerrain.Islands[j]), Is.GreaterThanOrEqualTo(9.5), $"Satellite islands {i} and {j} must remain unjumpable.");
            }

            Assert.That(ArenaTerrain.GapMidpoints.Count, Is.EqualTo(4));
            foreach (var gap in ArenaTerrain.GapMidpoints)
                Assert.That(ArenaTerrain.ContainsHorizontal(gap.X, gap.Z), Is.False, $"Gap ({gap.X}, {gap.Z}) must be open void.");

            var walkJump = SprintRules.JumpDistance(5.0, 1.2, -20.0);
            var sprintJump = SprintRules.JumpDistance(5.0 * SprintRules.SpeedMultiplier, 1.2 * SprintRules.JumpHeightMultiplier, -20.0);
            Assert.That(ArenaTerrain.JumpGap, Is.GreaterThanOrEqualTo(9.5d));
            Assert.That(ArenaTerrain.JumpGap, Is.GreaterThan(sprintJump + 2.5d), "Island gap must exceed max sprint-jump distance with margin.");
            Assert.That(ArenaTerrain.JumpGap, Is.GreaterThan(walkJump * 2.5d));
            Assert.That(ArenaTerrain.IslandBottomY, Is.GreaterThan(-5.0d));
        }
        private static MatchSessionRuntime Match(bool ranged = true)
        {
            var match = new MatchSessionRuntime("ballistics", new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1,
                shotRangeMetres: 1.8, countdownDurationSeconds: 0, spawnProtectionSeconds: .01, enableRangedWeapons: ranged));
            match.AddParticipant("A", 1, 0, 0); match.AddParticipant("B", 2, 1, 0); match.LockRoster(0);
            match.BindSpawn(1, 0); match.BindSpawn(2, 0); match.Tick(0);
            for (var stage = 0; stage < 4; stage++) match.Tick(match.Match.DeadlineSeconds.Value);
            Assert.That(match.StageIndex, Is.EqualTo(4));
            Assert.That(match.Match.DeadlineSeconds, Is.EqualTo(Stage5 + 90));
            return match;
        }
    }

    public sealed class SlapComboDomainTests
    {
        private static MatchSessionRuntime StartStage(int targetStage)
        {
            var match = new MatchSessionRuntime("slap-combo", new GameplayConfiguration(
                maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1, shotRangeMetres: 1.8,
                countdownDurationSeconds: 0, spawnProtectionSeconds: .01, respawnDelaySeconds: .2,
                enableRangedWeapons: true, stageCount: MatchStageRules.TotalStages));
            match.AddParticipant("A", 1, 0, 0);
            match.AddParticipant("B", 2, 1, 0);
            match.LockRoster(0);
            match.BindSpawn(1, 0);
            match.BindSpawn(2, 0);
            match.Tick(0);
            for (var s = 0; s < targetStage; s++) match.Tick(match.Match.DeadlineSeconds.Value);
            Assert.That(match.StageIndex, Is.EqualTo(targetStage));
            return match;
        }

        [TestCase(0, WeaponKind.Unarmed, true)]
        [TestCase(4, WeaponKind.Unarmed, true)]
        [TestCase(1, WeaponKind.Unarmed, false)]
        [TestCase(2, WeaponKind.Unarmed, false)]
        [TestCase(3, WeaponKind.Unarmed, false)]
        [TestCase(0, WeaponKind.Slipper, false)]
        [TestCase(4, WeaponKind.Slipper, false)]
        [TestCase(4, WeaponKind.Broom, false)]
        [TestCase(4, WeaponKind.FishGun, false)]
        public void StageAndWeaponGateActivatesStrictlyOnStagesZeroAndFourUnarmed(int stage, WeaponKind kind, bool expected)
            => Assert.That(SlapComboRules.IsEnabled(stage, kind), Is.EqualTo(expected));

        [TestCase(0)]
        [TestCase(4)]
        public void ThreeValidRmbClicksWithinOneSecondTriggerLeftRightAndDoubleClapWithRecovery(int stage)
        {
            var match = StartStage(stage);
            var a = match.ByParticipant("A");
            var t0 = (match.Match.StartedAtSeconds ?? 0) + 1.0;

            Assert.That(match.TryAttack("A", a.LifeId, t0, true, out var step1), Is.True);
            Assert.That(step1, Is.EqualTo(SlapComboStep.LeftSlap));
            Assert.That(SlapComboRules.BaseDamage(step1), Is.EqualTo(1));

            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.25, true, out var step2), Is.True);
            Assert.That(step2, Is.EqualTo(SlapComboStep.RightSlap));
            Assert.That(SlapComboRules.BaseDamage(step2), Is.EqualTo(1));

            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.55, true, out var step3), Is.True);
            Assert.That(step3, Is.EqualTo(SlapComboStep.DoubleClap));
            Assert.That(SlapComboRules.BaseDamage(step3), Is.EqualTo(2));
            Assert.That(a.Character.NextShotAtSeconds, Is.EqualTo(t0 + 0.55 + SlapComboRules.FinisherRecoveryCooldownSeconds).Within(1e-9));

            // Blocked during recovery cooldown.
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.55 + 0.40, true, out var blocked), Is.False);
            Assert.That(blocked, Is.EqualTo(SlapComboStep.None));

            // Fresh chain resumes cleanly after recovery.
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.55 + SlapComboRules.FinisherRecoveryCooldownSeconds, true, out var next), Is.True);
            Assert.That(next, Is.EqualTo(SlapComboStep.LeftSlap));
        }

        [Test]
        public void SlowRmbClicksResetChainAndOnlyAlternateLeftRightNeverDoubleClap()
        {
            var match = StartStage(0);
            var a = match.ByParticipant("A");
            var t0 = 1.0;

            Assert.That(match.TryAttack("A", a.LifeId, t0, true, out var s1), Is.True);
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.55, true, out var s2), Is.True);
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 1.10, true, out var s3), Is.True);
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 1.65, true, out var s4), Is.True);

            Assert.That(new[] { s1, s2, s3, s4 }, Is.EqualTo(new[]
            {
                SlapComboStep.LeftSlap, SlapComboStep.RightSlap, SlapComboStep.LeftSlap, SlapComboStep.RightSlap
            }));
        }

        [Test]
        public void SpamClicksBelowMinimumIntervalAreRejectedWithoutBreakingActiveChain()
        {
            var match = StartStage(0);
            var a = match.ByParticipant("A");
            var t0 = 1.0;

            Assert.That(match.TryAttack("A", a.LifeId, t0, true, out var s1), Is.True);
            Assert.That(s1, Is.EqualTo(SlapComboStep.LeftSlap));

            // Instant spam (< 0.20s) rejected.
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.05, true, out var spam1), Is.False);
            Assert.That(spam1, Is.EqualTo(SlapComboStep.None));
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.19, true, out var spam2), Is.False);
            Assert.That(spam2, Is.EqualTo(SlapComboStep.None));

            // Valid rhythmic clicks still complete the 3-hit combo.
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.22, true, out var s2), Is.True);
            Assert.That(s2, Is.EqualTo(SlapComboStep.RightSlap));
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.50, true, out var s3), Is.True);
            Assert.That(s3, Is.EqualTo(SlapComboStep.DoubleClap));
        }

        [Test]
        public void TotalSpanExceedingOneSecondResetsChainEvenIfWithinIndividualGapCheck()
        {
            var state = new SlapComboState();
            Assert.That(state.TryAdvance(0.0, true, out var s1), Is.True);
            Assert.That(s1, Is.EqualTo(SlapComboStep.LeftSlap));
            Assert.That(state.TryAdvance(0.45, true, out var s2), Is.True);
            Assert.That(s2, Is.EqualTo(SlapComboStep.RightSlap));
            // 1.01s exceeds 1.0s total span -> resets to single slap, never DoubleClap.
            Assert.That(state.TryAdvance(1.01, true, out var s3), Is.True);
            Assert.That(s3, Is.EqualTo(SlapComboStep.LeftSlap));
        }

        [Test]
        public void LmbNeverUnlocksHitThreeAndResetsInProgressRmbChain()
        {
            var match = StartStage(0);
            var a = match.ByParticipant("A");
            var t0 = 1.0;

            // Start RMB chain (Hit 1 -> Hit 2).
            Assert.That(match.TryAttack("A", a.LifeId, t0, true, out var r1), Is.True);
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.25, true, out var r2), Is.True);
            Assert.That(r1, Is.EqualTo(SlapComboStep.LeftSlap));
            Assert.That(r2, Is.EqualTo(SlapComboStep.RightSlap));

            // LMB interrupts chain -> cannot trigger DoubleClap and commits full 1.0s M3 cooldown.
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.50, false, out var lmb1), Is.True);
            Assert.That(lmb1, Is.Not.EqualTo(SlapComboStep.DoubleClap));
            Assert.That(a.Character.NextShotAtSeconds, Is.EqualTo(t0 + 1.50).Within(1e-9));

            // Repeated LMB attacks only alternate Left/Right and never reach DoubleClap.
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 1.50, false, out var lmb2), Is.True);
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 2.50, false, out var lmb3), Is.True);
            Assert.That(lmb2, Is.Not.EqualTo(SlapComboStep.DoubleClap));
            Assert.That(lmb3, Is.Not.EqualTo(SlapComboStep.DoubleClap));
            Assert.That(lmb2, Is.Not.EqualTo(lmb1));
            Assert.That(lmb3, Is.Not.EqualTo(lmb2));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void StagesOneThroughThreeRejectSecondarySlapCombo(int stage)
        {
            var match = StartStage(stage);
            var a = match.ByParticipant("A");
            var t = (match.Match.StartedAtSeconds ?? 0) + 1.0;
            Assert.That(match.TryAttack("A", a.LifeId, t, true, out var step), Is.False);
            Assert.That(step, Is.EqualTo(SlapComboStep.None));
        }

        [Test]
        public void ComboStateResetsOnPickupDeathRespawnReconnectAndStageSwitch()
        {
            // 1) Pickup reset on Stage 4.
            var stage4 = StartStage(4);
            var a4 = stage4.ByParticipant("A");
            var t4 = (stage4.Match.StartedAtSeconds ?? 0) + 1.0;
            Assert.That(stage4.TryAttack("A", a4.LifeId, t4, true, out _), Is.True);
            Assert.That(stage4.TryAttack("A", a4.LifeId, t4 + 0.25, true, out _), Is.True);
            Assert.That(stage4.TryCombatPickup("A", CombatPickupKind.DamageBuff, t4 + 0.30), Is.True);
            // Secondary slap rejected while armed with Slipper.
            Assert.That(stage4.TryAttack("A", a4.LifeId, t4 + 0.50, true, out var armedStep), Is.False);
            Assert.That(armedStep, Is.EqualTo(SlapComboStep.None));
            // Drop weapon -> fresh chain starts at Hit 1, never Hit 3.
            Assert.That(stage4.TryThrowWeapon("A", a4.LifeId, t4 + 0.50, out _), Is.True);
            Assert.That(stage4.TryAttack("A", a4.LifeId, t4 + 1.55, true, out var afterDrop), Is.True);
            Assert.That(afterDrop, Is.EqualTo(SlapComboStep.LeftSlap));

            // 2) Death + Respawn reset on Stage 0.
            var stage0 = StartStage(0);
            var a0 = stage0.ByParticipant("A");
            Assert.That(stage0.TryAttack("A", a0.LifeId, 1.0, true, out _), Is.True);
            Assert.That(stage0.TryAttack("A", a0.LifeId, 1.25, true, out _), Is.True);
            Assert.That(stage0.TryDamage("A", a0.LifeId, 10, 1.30), Is.True);
            Assert.That(stage0.TryRespawn("A", a0.LifeId, 1.55, true), Is.True);
            Assert.That(stage0.TryAttack("A", a0.LifeId, 1.60, true, out var postRespawn), Is.True);
            Assert.That(postRespawn, Is.EqualTo(SlapComboStep.LeftSlap));

            // 3) Reconnect reset.
            stage0.AssignPlayerSession(1, "sess-a", 1);
            Assert.That(stage0.TryAttack("A", a0.LifeId, 1.85, true, out var mid2), Is.True);
            Assert.That(mid2, Is.EqualTo(SlapComboStep.RightSlap));
            Assert.That(stage0.RetainConnection(1, 1.90), Is.True);
            Assert.That(stage0.RebindConnection("A", 9, 2, 1.92), Is.True);
            Assert.That(stage0.CommitBinding("A", 2, 1.95), Is.True);
            Assert.That(stage0.TryAttack("A", a0.LifeId, 2.10, true, out var postReconnect), Is.True);
            Assert.That(postReconnect, Is.EqualTo(SlapComboStep.LeftSlap));
        }

        [Test]
        public void ComboResetRequiresCurrentLifeAndBindingAndPreservesRecoveryDeadline()
        {
            var match = StartStage(0);
            match.AssignPlayerSession(1, "slap-reset-session", 1);
            var a = match.ByParticipant("A");
            Assert.That(match.TryAttack("A", a.LifeId, 1, true, out _), Is.True);
            Assert.That(match.TryAttack("A", a.LifeId, 1.25, true, out _), Is.True);
            Assert.That(match.ResetSlapCombo("A", a.LifeId + 1, 1), Is.False);
            Assert.That(match.ResetSlapCombo("A", a.LifeId, 2), Is.False);
            Assert.That(match.TryAttack("A", a.LifeId, 1.5, true, out var clap), Is.True);
            Assert.That(clap, Is.EqualTo(SlapComboStep.DoubleClap), "Stale resets must not alter the current chain.");
            var deadline = a.Character.NextShotAtSeconds;
            Assert.That(match.ResetSlapCombo("A", a.LifeId, 1), Is.True);
            Assert.That(a.Character.NextShotAtSeconds, Is.EqualTo(deadline));
            Assert.That(match.TryAttack("A", a.LifeId, 1.75, true, out _), Is.False,
                "Resetting input must not bypass the finisher recovery.");
            Assert.That(match.TryAttack("A", a.LifeId, deadline, true, out var fresh), Is.True);
            Assert.That(fresh, Is.EqualTo(SlapComboStep.LeftSlap));
        }

        [Test]
        public void RmbSlapComboSpendsFiveFiveTenStaminaEnforcesFinisherCooldownAndLmbIsFree()
        {
            Assert.That(SlapComboRules.FinisherRecoveryCooldownSeconds, Is.EqualTo(1.80));
            Assert.That(SlapComboRules.SingleSlapStaminaCost, Is.EqualTo(5));
            Assert.That(SlapComboRules.DoubleClapStaminaCost, Is.EqualTo(10));
            Assert.That(SlapComboRules.StaminaCost(SlapComboStep.None), Is.Zero);
            Assert.That(SlapComboRules.StaminaCost(SlapComboStep.LeftSlap), Is.EqualTo(5));
            Assert.That(SlapComboRules.StaminaCost(SlapComboStep.RightSlap), Is.EqualTo(5));
            Assert.That(SlapComboRules.StaminaCost(SlapComboStep.DoubleClap), Is.EqualTo(10));

            var match = StartStage(0);
            var a = match.ByParticipant("A");
            var stamina = new SprintStamina();
            var t0 = 1.0;

            Assert.That(match.TryAttack("A", a.LifeId, t0, true, out var s1, stamina.TrySpend), Is.True);
            Assert.That(s1, Is.EqualTo(SlapComboStep.LeftSlap));
            Assert.That(stamina.Current, Is.EqualTo(45).Within(1e-9));

            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.25, true, out var s2, stamina.TrySpend), Is.True);
            Assert.That(s2, Is.EqualTo(SlapComboStep.RightSlap));
            Assert.That(stamina.Current, Is.EqualTo(40).Within(1e-9));

            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.55, true, out var s3, stamina.TrySpend), Is.True);
            Assert.That(s3, Is.EqualTo(SlapComboStep.DoubleClap));
            Assert.That(stamina.Current, Is.EqualTo(30).Within(1e-9));
            Assert.That(a.Character.NextShotAtSeconds, Is.EqualTo(t0 + 0.55 + 1.80).Within(1e-9));

            // Blocked during 1.80s finisher recovery without spending stamina.
            Assert.That(match.TryAttack("A", a.LifeId, t0 + 0.55 + 1.79, true, out var early, stamina.TrySpend), Is.False);
            Assert.That(early, Is.EqualTo(SlapComboStep.None));
            Assert.That(stamina.Current, Is.EqualTo(30).Within(1e-9));

            // Insufficient stamina on hit 3 (< 10) rejects without advancing chain or cooldown.
            Assert.That(stamina.TrySpend(11), Is.True); // 30 -> 19
            var t1 = t0 + 0.55 + 1.80;
            Assert.That(match.TryAttack("A", a.LifeId, t1, true, out var c1, stamina.TrySpend), Is.True);
            Assert.That(c1, Is.EqualTo(SlapComboStep.LeftSlap));
            Assert.That(stamina.Current, Is.EqualTo(14).Within(1e-9));

            Assert.That(match.TryAttack("A", a.LifeId, t1 + 0.25, true, out var c2, stamina.TrySpend), Is.True);
            Assert.That(c2, Is.EqualTo(SlapComboStep.RightSlap));
            Assert.That(stamina.Current, Is.EqualTo(9).Within(1e-9));
            var cooldownAfterHit2 = a.Character.NextShotAtSeconds;

            Assert.That(match.TryAttack("A", a.LifeId, t1 + 0.50, true, out var rejectedHit3, stamina.TrySpend), Is.False);
            Assert.That(rejectedHit3, Is.EqualTo(SlapComboStep.None));
            Assert.That(stamina.Current, Is.EqualTo(9).Within(1e-9));
            Assert.That(a.Character.NextShotAtSeconds, Is.EqualTo(cooldownAfterHit2).Within(1e-9));

            // Because hit 3 rejection did not mutate combo state, sufficient stamina in-window still finishes DoubleClap.
            stamina.Reset();
            Assert.That(match.TryAttack("A", a.LifeId, t1 + 0.60, true, out var finishedHit3, stamina.TrySpend), Is.True);
            Assert.That(finishedHit3, Is.EqualTo(SlapComboStep.DoubleClap));
            Assert.That(stamina.Current, Is.EqualTo(40).Within(1e-9));

            // Exhausted player cannot RMB, but LMB still succeeds with 0 stamina cost.
            Assert.That(stamina.TrySpend(40), Is.True);
            Assert.That(stamina.Exhausted, Is.True);
            var t2 = t1 + 0.60 + 1.80;
            Assert.That(match.TryAttack("A", a.LifeId, t2, true, out var exhaustedRmb, stamina.TrySpend), Is.False);
            Assert.That(exhaustedRmb, Is.EqualTo(SlapComboStep.None));
            Assert.That(match.TryAttack("A", a.LifeId, t2, false, out var freeLmb, stamina.TrySpend), Is.True);
            Assert.That(freeLmb, Is.EqualTo(SlapComboStep.LeftSlap));
            Assert.That(stamina.Current, Is.Zero);
            Assert.That(stamina.Exhausted, Is.True);
        }

        [Test]
        public void DamageWithFaceBonusMatchesOneOneTwoBaseline()
        {
            var faceBonus = HitZoneResolver.BonusDamage(WeaponKind.Unarmed, false, HitZone.Face);
            Assert.That(faceBonus, Is.EqualTo(1));
            Assert.That(SlapComboRules.BaseDamage(SlapComboStep.LeftSlap) + faceBonus, Is.EqualTo(2));
            Assert.That(SlapComboRules.BaseDamage(SlapComboStep.RightSlap) + faceBonus, Is.EqualTo(2));
            Assert.That(SlapComboRules.BaseDamage(SlapComboStep.DoubleClap) + faceBonus, Is.EqualTo(3));
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        public void CombatImpulseScalesLightAndStrongSlapKnockbackDeterministically(int rate)
        {
            SlapComboRules.KnockbackFor(SlapComboStep.LeftSlap, out var lightSpeed, out var lightDuration);
            SlapComboRules.KnockbackFor(SlapComboStep.DoubleClap, out var strongSpeed, out var strongDuration);
            Assert.That(strongSpeed, Is.GreaterThan(lightSpeed * 2.0));

            double Integrate(double speed, double duration)
            {
                var imp = new CombatImpulse();
                imp.Push(1, 0, 0, speed, duration);
                double total = 0;
                for (var i = 0; i < rate; i++)
                    total += imp.Step((double)(i + 1) / rate, 1.0 / rate).X;
                return total;
            }

            var lightDist = Integrate(lightSpeed, lightDuration);
            var strongDist = Integrate(strongSpeed, strongDuration);
            Assert.That(lightDist, Is.EqualTo(0.5 * lightSpeed * lightDuration).Within(1e-6));
            Assert.That(strongDist, Is.EqualTo(0.5 * strongSpeed * strongDuration).Within(1e-6));
            Assert.That(strongDist, Is.GreaterThan(2.5), "Strong clap knockback must easily push targets off island edges.");
            Assert.That(lightDist, Is.InRange(0.4, 0.8), "Light slap knockback must stay crisp and modest.");
        }

        [Test]
        public void PickupContention_PrioritizesEarliestArrivalThenClosestThenLowestId_AndResetsOnExit()
        {
            var tracker = new PickupContentionTracker();

            // Tick 1: player 20 arrives while not yet able to claim (e.g. countdown).
            tracker.BeginStep();
            tracker.Consider(20, 1.2, canClaim: false);
            Assert.That(tracker.EndStep(out _), Is.False);

            // Tick 2: player 10 arrives closer, both can claim -> player 20 (earlier arrival) MUST win.
            tracker.BeginStep();
            tracker.Consider(10, 0.1, canClaim: true);
            tracker.Consider(20, 1.2, canClaim: true);
            Assert.That(tracker.EndStep(out var winner), Is.True);
            Assert.That(winner, Is.EqualTo(20UL));

            // Tick 3: player 20 leaves radius while player 10 stays.
            tracker.BeginStep();
            tracker.Consider(10, 0.8, canClaim: false);
            Assert.That(tracker.EndStep(out _), Is.False);

            // Tick 4: player 20 re-enters closer -> arrival reset, so player 10 (still inside since tick 2) wins.
            tracker.BeginStep();
            tracker.Consider(20, 0.05, canClaim: true);
            tracker.Consider(10, 0.8, canClaim: true);
            Assert.That(tracker.EndStep(out winner), Is.True);
            Assert.That(winner, Is.EqualTo(10UL));

            // Fresh tracker: same-tick arrivals -> closest distance wins.
            tracker.Reset();
            tracker.BeginStep();
            tracker.Consider(1, 0.9, canClaim: true);
            tracker.Consider(2, 0.25, canClaim: true);
            Assert.That(tracker.EndStep(out winner), Is.True);
            Assert.That(winner, Is.EqualTo(2UL));

            // Same-tick + equal distance -> deterministic smallest ID wins regardless of consideration order.
            tracker.Reset();
            tracker.BeginStep();
            tracker.Consider(9, 0.5, canClaim: true);
            tracker.Consider(4, 0.5, canClaim: true);
            Assert.That(tracker.EndStep(out winner), Is.True);
            Assert.That(winner, Is.EqualTo(4UL));

            // Thrower grace boundary checks.
            Assert.That(PickupContentionTracker.ThrowerRePickupGraceSeconds, Is.GreaterThan(0));
            Assert.That(PickupContentionTracker.IsThrowerGraceActive(10.0, 10.6), Is.True);
            Assert.That(PickupContentionTracker.IsThrowerGraceActive(10.6, 10.6), Is.False);
            Assert.That(PickupContentionTracker.IsThrowerGraceActive(10.7, 10.6), Is.False);
            Assert.That(PickupContentionTracker.IsThrowerGraceActive(double.NaN, 10.6), Is.False);
        }
    }
}
