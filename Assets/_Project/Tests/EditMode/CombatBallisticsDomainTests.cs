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
        [Test] public void SlipperUsesApprovedFastCooldown()
        {
            var match = Match(); var p = match.ByParticipant("A");
            Assert.That(match.TryCombatPickup("A", CombatPickupKind.DamageBuff, 1), Is.True);
            Assert.That(match.TryAttack("A", p.LifeId, 1), Is.True);
            Assert.That(p.Character.NextShotAtSeconds, Is.EqualTo(1.45).Within(1e-10));
            Assert.That(match.TryAttack("A", p.LifeId, 1.44999), Is.False);
            Assert.That(match.TryAttack("A", p.LifeId, 1.45), Is.True);
        }
        [Test] public void BroomIsObtainableMeleeAndTransfersFiniteResourcesAndDeadline()
        {
            var match = Match(false); var a = match.ByParticipant("A");
            var broom = (CombatPickupKind)3;
            Assert.That(match.TryCombatPickup("A", broom, 1), Is.True);
            Assert.That(a.Character.Loadout.Mode, Is.EqualTo(WeaponMode.Melee));
            Assert.That(match.TryAttack("A", a.LifeId, 1), Is.True);
            Assert.That(a.Character.NextShotAtSeconds, Is.EqualTo(1.95).Within(1e-10));
            Assert.That(match.TryThrowWeapon("A", a.LifeId, 2, out var drop), Is.True);
            Assert.That(drop.Kind, Is.EqualTo(broom)); Assert.That(drop.Durability, Is.EqualTo(11));
            Assert.That(match.TryRecoverWeapon("B", drop, 2), Is.True);
            var b = match.ByParticipant("B");
            Assert.That(b.Character.Loadout.Durability, Is.EqualTo(11));
            Assert.That(match.TryAttack("B", b.LifeId, 2.99999), Is.False);
            Assert.That(match.TryAttack("B", b.LifeId, 3), Is.True);
        }
        [TestCase(CombatPickupKind.DamageBuff, CombatPickupKind.RangedWeapon)]
        [TestCase(CombatPickupKind.RangedWeapon, CombatPickupKind.DamageBuff)]
        [TestCase(CombatPickupKind.RangedWeapon, CombatPickupKind.RangedWeapon)]
        public void HoldingAnyWeaponRejectsAnotherWithoutChangingLoadout(CombatPickupKind first, CombatPickupKind second)
        {
            var match = Match(); var p = match.ByParticipant("A");
            Assert.That(match.TryCombatPickup("A", first, 1), Is.True);
            var held = p.Character.Loadout;
            Assert.That(match.TryCombatPickup("A", second, 1), Is.False);
            Assert.That(p.Character.Loadout, Is.SameAs(held));
            Assert.That(match.ToggleWeapon("A", 1), Is.False);
        }
        [Test] public void ClubSpendsAcceptedMissesAndBreaksOnTwelfthAttack()
        {
            var match = Match(); var p = match.ByParticipant("A");
            match.TryCombatPickup("A", CombatPickupKind.DamageBuff, 1);
            for (var i = 1; i <= 12; i++)
            {
                Assert.That(p.Character.Loadout.DamageBonus, Is.EqualTo(1));
                Assert.That(match.TryAttack("A", p.LifeId, i), Is.True);
                Assert.That(match.TryAttack("A", p.LifeId, i + .44999), Is.False);
            }
            Assert.That(p.Character.Loadout, Is.SameAs(CombatLoadout.Empty));
            Assert.That(match.TryThrowWeapon("A", p.LifeId, 13, out _), Is.False);
        }
        [Test] public void EmptyGunStaysEquippedAndCannotBeRefilledByAnyPickup()
        {
            var match = Match(); var p = match.ByParticipant("A");
            match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, 1);
            for (var i = 1; i <= 12; i++) match.TryAttack("A", p.LifeId, i);
            Assert.That(p.Character.Loadout.OwnsRanged, Is.True);
            var empty = p.Character.Loadout;
            foreach (CombatPickupKind kind in Enum.GetValues(typeof(CombatPickupKind)))
                Assert.That(match.TryCombatPickup("A", kind, 13), Is.False);
            Assert.That(p.Character.Loadout, Is.SameAs(empty));
            Assert.That(match.TryAttack("A", p.LifeId, 13), Is.False);
            Assert.That(p.Character.NextShotAtSeconds, Is.EqualTo(13));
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
            Assert.That(match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, 1), Is.False);
            Assert.That(match.TryCombatPickup("A", CombatPickupKind.DamageBuff, 1), Is.True);
            Assert.That(match.ByParticipant("A").Character.Loadout.DamageBonus + melee.Damage, Is.EqualTo(2));
            Assert.That(WeaponProfile.Ranged.Range, Is.EqualTo(30)); Assert.That(WeaponProfile.Ranged.ProjectileSpeed, Is.EqualTo(24));
            Assert.That(WeaponProfile.Slipper.Range, Is.EqualTo(1.35));
            Assert.That(WeaponProfile.Broom.Range, Is.EqualTo(2.4));
            Assert.That(CombatLoadout.Empty.Pickup(CombatPickupKind.Broom, false).Kind, Is.EqualTo(WeaponKind.Broom));
        }
        [Test] public void AtomicAmmoCooldownAndRejectedSwitchPreserveOneDeadline()
        {
            var match = Match(); var player = match.ByParticipant("A");
            Assert.That(match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, 1), Is.True);
            Assert.That(match.TryAttack("A", player.LifeId, 1), Is.True);
            Assert.That(player.Character.Loadout.Ammo, Is.EqualTo(11)); Assert.That(player.Character.NextShotAtSeconds, Is.EqualTo(2));
            Assert.That(match.TryAttack("A", player.LifeId, 1.99), Is.False);
            Assert.That(match.ToggleWeapon("A", 1.99), Is.False); Assert.That(match.TryAttack("A", player.LifeId, 1.99), Is.False);
            Assert.That(player.Character.Loadout.Ammo, Is.EqualTo(11));
            Assert.That(match.TryAttack("A", player.LifeId, 2), Is.True); Assert.That(player.Character.Loadout.Ammo, Is.EqualTo(10));
        }
        [Test] public void EmptyMagazineRejectsWithoutCooldownAndAmmoPickupIsDisabled()
        {
            var match = Match(); var player = match.ByParticipant("A"); match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, 1);
            for (var i = 1; i <= 12; i++) Assert.That(match.TryAttack("A", player.LifeId, i), Is.True);
            Assert.That(player.Character.Loadout.Ammo, Is.Zero); Assert.That(match.TryAttack("A", player.LifeId, 13), Is.False);
            Assert.That(player.Character.NextShotAtSeconds, Is.EqualTo(13));
            Assert.That(match.TryCombatPickup("A", CombatPickupKind.Ammo, 13), Is.False);
            Assert.That(player.Character.Loadout.Ammo, Is.Zero);
            Assert.That(CombatLoadout.Empty.Pickup(CombatPickupKind.Ammo, true), Is.SameAs(CombatLoadout.Empty));
        }
        [Test] public void WrongLifeGraceAndUnackedBindingsCannotSpendAmmunition()
        {
            var match = Match(); var p = match.ByParticipant("A"); match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, 1);
            Assert.That(match.TryAttack("A", p.LifeId + 1, 1), Is.False);
            match.AssignPlayerSession(1, "player-A", 1); match.RetainConnection(1, 1);
            Assert.That(match.TryAttack("A", p.LifeId, 1), Is.False); match.RebindConnection("A", 3, 2, 1);
            Assert.That(match.TryAttack("A", p.LifeId, 1), Is.False);
            Assert.That(p.Character.Loadout.Ammo, Is.EqualTo(12)); match.CommitBinding("A", 2, 1);
            var gate = new ShotRequestGate();
            Assert.That(gate.Process(1, 1, 999, 1, 1, 2, 1, true), Is.EqualTo(ShotRejection.WrongBinding));
            Assert.That(gate.Process(1, 1, 999, 1, 1, 2, 2, false), Is.EqualTo(ShotRejection.WrongBinding));
            Assert.That(gate.Process(1, 1, 1, 1, 1, 2, 2, true), Is.EqualTo(ShotRejection.None));
            Assert.That(match.TryAttack("A", p.LifeId, 1), Is.True);
        }
        [Test] public void DeathClearsWeaponAmmoBuffAndRespawnDoesNotRestoreThem()
        {
            var match = Match(); var p = match.ByParticipant("A"); match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, 1);
            match.TryCombatPickup("A", CombatPickupKind.DamageBuff, 1); match.TryDamage("A", p.LifeId, 10, 1);
            Assert.That(p.Character.Loadout, Is.SameAs(CombatLoadout.Empty));
            Assert.That(match.TryRespawn("A", p.LifeId, 4, true), Is.True);
            Assert.That(p.Character.Loadout.Mode, Is.EqualTo(WeaponMode.Melee)); Assert.That(p.Character.Loadout.Ammo, Is.Zero);
        }
        [Test] public void ReconnectRetainsWeaponAmmoAndDeadlineWhileBuffLossIsIndependent()
        {
            var match = Match(); var p = match.ByParticipant("A"); match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, 1);
            match.TryCombatPickup("A", CombatPickupKind.DamageBuff, 1); match.TryAttack("A", p.LifeId, 1);
            match.AssignPlayerSession(1, "A-session", 1); match.RetainConnection(1, 1); match.RemoveCombatBuff("A");
            match.RebindConnection("A", 3, 2, 1.1); match.CommitBinding("A", 2, 1.1);
            Assert.That(p.Character.Loadout.Mode, Is.EqualTo(WeaponMode.Ranged)); Assert.That(p.Character.Loadout.Ammo, Is.EqualTo(11));
            Assert.That(p.Character.Loadout.DamageBonus, Is.Zero); Assert.That(p.Character.NextShotAtSeconds, Is.EqualTo(2));
        }
        [Test] public void ThrowAndReclaimPreserveAmmoAndSharedDeadline()
        {
            var match = Match(); var p = match.ByParticipant("A");
            Assert.That(match.TryThrowWeapon("A", p.LifeId, 1, out _), Is.False);
            match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, 1);
            match.TryAttack("A", p.LifeId, 1);
            Assert.That(match.TryThrowWeapon("A", p.LifeId, 1.5, out _), Is.False);
            Assert.That(match.TryThrowWeapon("A", p.LifeId, 2, out var drop), Is.True);
            Assert.That(drop.Ammo, Is.EqualTo(11)); Assert.That(drop.NextAttackAt, Is.EqualTo(3));
            Assert.That(p.Character.Loadout.OwnsRanged, Is.False);
            Assert.That(match.TryThrowWeapon("A", p.LifeId, 2, out _), Is.False);
            Assert.That(match.TryRecoverWeapon("B", drop, 2), Is.True);
            var b = match.ByParticipant("B"); Assert.That(b.Character.Loadout.Ammo, Is.EqualTo(11));
            Assert.That(match.TryAttack("B", b.LifeId, 2.9), Is.False);
            Assert.That(match.TryAttack("B", b.LifeId, 3), Is.True);
        }
        [Test] public void EmptyGunCanBeThrownButWrongLifeAndUnackedCannotThrow()
        {
            var match = Match(); var p = match.ByParticipant("A"); match.TryCombatPickup("A", CombatPickupKind.RangedWeapon, 1);
            for (var i = 1; i <= 12; i++) match.TryAttack("A", p.LifeId, i);
            Assert.That(match.TryThrowWeapon("A", p.LifeId + 1, 13, out _), Is.False);
            match.AssignPlayerSession(1, "A", 1); match.RetainConnection(1, 13); match.RebindConnection("A", 3, 2, 13);
            Assert.That(match.TryThrowWeapon("A", p.LifeId, 13, out _), Is.False);
            match.CommitBinding("A", 2, 13);
            Assert.That(match.TryThrowWeapon("A", p.LifeId, 13, out var drop), Is.True);
            Assert.That(drop.Ammo, Is.Zero); Assert.That(match.TryRecoverWeapon("A", drop, 13), Is.True);
            Assert.That(p.Character.Loadout.Ammo, Is.Zero); Assert.That(match.TryAttack("A", p.LifeId, 14), Is.False);
        }
        [Test] public void ThrownClubTransfersRemainingDurabilityWithoutReserveSlot()
        {
            var match = Match(); var p = match.ByParticipant("A");
            match.TryCombatPickup("A", CombatPickupKind.DamageBuff, 1); match.TryAttack("A", p.LifeId, 1);
            Assert.That(match.TryThrowWeapon("A", p.LifeId, 2, out var drop), Is.True);
            Assert.That(drop.Kind, Is.EqualTo(CombatPickupKind.DamageBuff));
            Assert.That(drop.Durability, Is.EqualTo(11)); Assert.That(drop.Ammo, Is.Zero);
            Assert.That(p.Character.Loadout, Is.SameAs(CombatLoadout.Empty));
            Assert.That(match.TryRecoverWeapon("B", drop, 2), Is.True);
            var b = match.ByParticipant("B");
            Assert.That(b.Character.Loadout.Durability, Is.EqualTo(11));
            Assert.That(match.TryAttack("B", b.LifeId, 2.9), Is.False);
            Assert.That(b.Character.Loadout.Durability, Is.EqualTo(11));
            Assert.That(match.TryAttack("B", b.LifeId, 3), Is.True);
            Assert.That(b.Character.Loadout.Durability, Is.EqualTo(10));
            var tracker = new LootRespawnTracker(); tracker.TryPickUp("A");
            Assert.That(tracker.DropOnMap("A"), Is.True); Assert.That(tracker.DropOnMap("A"), Is.False);
            Assert.That(tracker.TryPickUp("B"), Is.True);
            tracker.DropOnMap("B"); Assert.That(tracker.MapItemLost(), Is.True);
            Assert.That(tracker.MapItemLost(), Is.False); Assert.That(tracker.RemainingSeconds, Is.EqualTo(30));
        }
        [Test] public void SprintRulesRequireMovementAndScaleSpeedJumpAndThrow()
        {
            Assert.That(SprintRules.IsActive(false, 1, 0), Is.False);
            Assert.That(SprintRules.IsActive(true, 0, 0), Is.False);
            Assert.That(SprintRules.IsActive(true, 1e-4, 0), Is.False);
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
            foreach (var (sx, sz) in spawns)
                Assert.That(ArenaTerrain.Height(sx, sz), Is.EqualTo(0d).Within(1e-6), $"Spawn ({sx}, {sz}) must sit at y=0.");

            var min = double.PositiveInfinity;
            var max = double.NegativeInfinity;
            var maxSlope = 0d;
            const double step = 0.25;
            for (var x = -ArenaTerrain.HalfExtent; x <= ArenaTerrain.HalfExtent; x += step)
                for (var z = -ArenaTerrain.HalfExtent; z <= ArenaTerrain.HalfExtent; z += step)
                {
                    var h = ArenaTerrain.Height(x, z);
                    Assert.That(h, Is.EqualTo(ArenaTerrain.Height(x, z)));
                    Assert.That(Math.Abs(h), Is.LessThanOrEqualTo(ArenaTerrain.Amplitude + 1e-9));
                    if (h < min) min = h;
                    if (h > max) max = h;
                    if (x + step <= ArenaTerrain.HalfExtent && z + step <= ArenaTerrain.HalfExtent)
                    {
                        var dx = (ArenaTerrain.Height(x + step, z) - h) / step;
                        var dz = (ArenaTerrain.Height(x, z + step) - h) / step;
                        var slope = Math.Sqrt(dx * dx + dz * dz);
                        if (slope > maxSlope) maxSlope = slope;
                    }
                }
            Assert.That(max - min, Is.GreaterThanOrEqualTo(0.45));
            Assert.That(maxSlope, Is.LessThan(0.45), "Terrain slope must stay well below CharacterController slopeLimit and loot normal threshold.");
            var boxMin = ArenaTerrain.MinHeight(-1.5, 0.5, 1.5, 3.5);
            Assert.That(boxMin, Is.LessThanOrEqualTo(ArenaTerrain.Height(0, 2) + 1e-6));
            Assert.That(boxMin, Is.LessThanOrEqualTo(ArenaTerrain.Height(-1.5, 0.5) + 1e-6));
        }
        [Test] public void FiveIslandsAreDisjointWithPhysicsClearableJumpGaps()
        {
            Assert.That(ArenaTerrain.Islands.Count, Is.EqualTo(5));
            var center = ArenaTerrain.Islands[0];
            Assert.That(center.MinX, Is.EqualTo(-8d).Within(1e-9));
            Assert.That(center.MaxX, Is.EqualTo(8d).Within(1e-9));
            Assert.That(center.MinZ, Is.EqualTo(-8d).Within(1e-9));
            Assert.That(center.MaxZ, Is.EqualTo(8d).Within(1e-9));

            for (var i = 0; i < ArenaTerrain.Islands.Count; i++)
            {
                var island = ArenaTerrain.Islands[i];
                Assert.That(ArenaTerrain.ContainsHorizontal(island.CenterX, island.CenterZ), Is.True);
                for (var j = i + 1; j < ArenaTerrain.Islands.Count; j++)
                {
                    var other = ArenaTerrain.Islands[j];
                    var separated = island.MaxX < other.MinX || other.MaxX < island.MinX
                        || island.MaxZ < other.MinZ || other.MaxZ < island.MinZ;
                    Assert.That(separated, Is.True, $"Islands {i} and {j} must not overlap.");
                }
            }

            var gapMidpoints = new[] { (0d, 9.2d), (0d, -9.2d), (9.2d, 0d), (-9.2d, 0d) };
            foreach (var (gx, gz) in gapMidpoints)
                Assert.That(ArenaTerrain.ContainsHorizontal(gx, gz), Is.False, $"Gap ({gx}, {gz}) must be open void.");

            var walkJump = SprintRules.JumpDistance(5.0, 1.2, -20.0);
            var sprintJump = SprintRules.JumpDistance(5.0 * SprintRules.SpeedMultiplier, 1.2 * SprintRules.JumpHeightMultiplier, -20.0);
            Assert.That(ArenaTerrain.JumpGap, Is.InRange(2.2d, 2.6d));
            Assert.That(walkJump, Is.GreaterThan(ArenaTerrain.JumpGap + 0.5d));
            Assert.That(sprintJump, Is.GreaterThan(ArenaTerrain.JumpGap * 2.0d));
            Assert.That(ArenaTerrain.IslandBottomY, Is.GreaterThan(-5.0d));
        }
        private static MatchSessionRuntime Match(bool ranged = true)
        {
            var match = new MatchSessionRuntime("ballistics", new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1,
                shotRangeMetres: 1.8, countdownDurationSeconds: 0, spawnProtectionSeconds: .01, enableRangedWeapons: ranged));
            match.AddParticipant("A", 1, 0, 0); match.AddParticipant("B", 2, 1, 0); match.LockRoster(0);
            match.BindSpawn(1, 0); match.BindSpawn(2, 0); match.Tick(0); return match;
        }
    }
}
