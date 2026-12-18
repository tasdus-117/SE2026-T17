using System;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class MatchLifecycleDomainTests
    {
        private static MatchSessionRuntime StageSession(int stage, out double now)
        {
            var s = Create(countdown: 0, stageCount: 5);
            now = 1;
            for (var i = 0; i < stage; i++) { now = s.Match.DeadlineSeconds.Value; s.Tick(now); }
            now += stage > 0 ? 1 : 0;
            return s;
        }

        [Test] public void EveryStageHasAnExplicitAttackMatrixAndFailsClosed()
        {
            for (var stage = -1; stage <= 5; stage++)
                for (var kind = -1; kind <= 4; kind++)
                    foreach (var thrown in new[] { false, true })
                    {
                        var valid = kind >= 0 && kind <= 3 && stage >= 0 && stage < 5;
                        var form = !(kind == 0 && thrown) && !(kind == 1 && !thrown);
                        var allowed = stage == 4 || stage == 0 && kind == 0 || stage == 1 && kind == 1
                            || stage == 2 && kind == 3 || stage == 3 && kind == 2;
                        Assert.That(MatchStageRules.AllowsAttack(stage, (WeaponKind)kind, thrown), Is.EqualTo(valid && form && allowed));
                    }
        }

        [Test] public void SharedSpawnScheduleUsesIntervalsWithoutGroundCapOrCatchupBurst()
        {
            var schedule = new StageWeaponSpawnSchedule(seed: 42);
            schedule.Reset(4, 10);
            Assert.That(schedule.TrySelect(4, MatchLifecyclePhase.Countdown, 14, 0, out _), Is.False);
            Assert.That(schedule.TrySelect(4, MatchLifecyclePhase.InProgress, 13.999, 0, out _), Is.False);
            Assert.That(schedule.TrySelect(4, MatchLifecyclePhase.InProgress, 14, 10, out _), Is.False,
                "Active ground weapons at or above MaxActiveWeapons must suppress spawning.");
            Assert.That(schedule.TrySelect(4, MatchLifecyclePhase.InProgress, 14, 9, out var first), Is.True);
            Assert.That(MatchStageRules.AllowsPickup(4, first), Is.True);
            schedule.ConfirmSpawn(first, 14);
            Assert.That(schedule.TrySelect(4, MatchLifecyclePhase.InProgress, 17.999, 0, out _), Is.False,
                "Confirmed spawn must wait the full stage interval with no catch-up burst.");
            Assert.That(schedule.TrySelect(4, MatchLifecyclePhase.InProgress, 18, 0, out var second), Is.True);
            Assert.That(MatchStageRules.AllowsPickup(4, second), Is.True);
            Assert.That(schedule.TrySelect(4, MatchLifecyclePhase.InProgress, 18.25, 0, out var retryStage5), Is.True);
            Assert.That(retryStage5, Is.EqualTo(second), "A failed placement on Stage 5 must keep its rolled kind without consuming the due spawn.");
            schedule.ConfirmSpawn(second, 18.25);

            schedule.Reset(2, 30);
            Assert.That(schedule.TrySelect(2, MatchLifecyclePhase.InProgress, 37.999, 0, out _), Is.False);
            Assert.That(schedule.TrySelect(2, MatchLifecyclePhase.InProgress, 38, 6, out _), Is.False);
            Assert.That(schedule.TrySelect(2, MatchLifecyclePhase.InProgress, 38, 0, out var broom), Is.True);
            Assert.That(broom, Is.EqualTo(CombatPickupKind.Broom));
            Assert.That(schedule.TrySelect(2, MatchLifecyclePhase.InProgress, 38, 0, out var retry), Is.True);
            Assert.That(retry, Is.EqualTo(broom), "A failed placement does not consume its due spawn.");
        }

        [Test] public void Stage5AllWeapons_DeterministicWeightedDistribution_Matches40_30_30()
        {
            const int sampleCount = 1000;
            const int seed = 20261216;
            var scheduleA = new StageWeaponSpawnSchedule(seed);
            var scheduleB = new StageWeaponSpawnSchedule(seed);
            scheduleA.Reset(4, 0);
            scheduleB.Reset(4, 0);

            var slippers = 0;
            var brooms = 0;
            var fishGuns = 0;
            var now = 4.0;
            for (var i = 0; i < sampleCount; i++)
            {
                Assert.That(scheduleA.TrySelect(4, MatchLifecyclePhase.InProgress, now, 0, out var kindA), Is.True);
                Assert.That(scheduleB.TrySelect(4, MatchLifecyclePhase.InProgress, now, 0, out var kindB), Is.True);
                Assert.That(kindA, Is.EqualTo(kindB), "Identical seed must produce identical Stage 5 spawn sequences.");
                scheduleA.ConfirmSpawn(kindA, now);
                scheduleB.ConfirmSpawn(kindB, now);
                now += 4.0;

                if (kindA == CombatPickupKind.DamageBuff) slippers++;
                else if (kindA == CombatPickupKind.Broom) brooms++;
                else if (kindA == CombatPickupKind.RangedWeapon) fishGuns++;
                else Assert.Fail($"Unexpected pickup kind {kindA} on Stage 5.");
            }

            Assert.That(slippers + brooms + fishGuns, Is.EqualTo(sampleCount));
            Assert.That((double)slippers / sampleCount, Is.InRange(0.35, 0.45), $"Slipper ratio {slippers}/{sampleCount} must stay within 40% ± 5%.");
            Assert.That((double)brooms / sampleCount, Is.InRange(0.25, 0.35), $"Broom ratio {brooms}/{sampleCount} must stay within 30% ± 5%.");
            Assert.That((double)fishGuns / sampleCount, Is.InRange(0.25, 0.35), $"FishGun ratio {fishGuns}/{sampleCount} must stay within 30% ± 5%.");
        }

        [Test] public void StageSpawnSchedule_EnforcesPerStagePoliciesIntervalsAndActiveCaps()
        {
            var schedule = new StageWeaponSpawnSchedule(seed: 7);

            // Stage 0 (Đảo Tát): never spawns weapons.
            schedule.Reset(0, 0);
            Assert.That(schedule.TrySelect(0, MatchLifecyclePhase.InProgress, 100, 0, out _), Is.False);
            Assert.That(MatchStageRules.ComputeBatchSpawnCount(0, 0, 4), Is.Zero);
            Assert.That(MatchStageRules.SpawnIntervalSeconds(0, CombatPickupKind.DamageBuff), Is.Zero);

            // Stages 1..3: single weapon policy, exact interval and active cap.
            var singleStages = new[]
            {
                (Stage: 1, Kind: CombatPickupKind.DamageBuff, Interval: 3.0, Cap: 8),
                (Stage: 2, Kind: CombatPickupKind.Broom, Interval: 8.0, Cap: 6),
                (Stage: 3, Kind: CombatPickupKind.RangedWeapon, Interval: 8.0, Cap: 6)
            };
            foreach (var entry in singleStages)
            {
                schedule.Reset(entry.Stage, 10);
                Assert.That(MatchStageRules.SpawnIntervalSeconds(entry.Stage, entry.Kind), Is.EqualTo(entry.Interval));
                Assert.That(schedule.TrySelect(entry.Stage, MatchLifecyclePhase.InProgress, 10 + entry.Interval - 0.001, 0, out _), Is.False);
                Assert.That(schedule.TrySelect(entry.Stage, MatchLifecyclePhase.InProgress, 10 + entry.Interval, entry.Cap, out _), Is.False);
                Assert.That(schedule.TrySelect(entry.Stage, MatchLifecyclePhase.InProgress, 10 + entry.Interval, entry.Cap - 1, out var selected), Is.True);
                Assert.That(selected, Is.EqualTo(entry.Kind));
                Assert.That(MatchStageRules.ComputeBatchSpawnCount(entry.Stage, entry.Cap - 2, 4), Is.EqualTo(2));
                Assert.That(MatchStageRules.ComputeBatchSpawnCount(entry.Stage, entry.Cap, 4), Is.Zero);
                schedule.ConfirmSpawn(selected, 10 + entry.Interval);
                Assert.That(schedule.TrySelect(entry.Stage, MatchLifecyclePhase.InProgress, 10 + entry.Interval + 0.1, 0, out _), Is.False);
            }

            // Stage 4 (Đảo Tổng Lực): 4.0s interval, cap 10, batch clamped to remaining capacity.
            schedule.Reset(4, 10);
            Assert.That(MatchStageRules.ComputeBatchSpawnCount(4, 0, 4), Is.EqualTo(4));
            Assert.That(MatchStageRules.ComputeBatchSpawnCount(4, 8, 4), Is.EqualTo(2));
            Assert.That(MatchStageRules.ComputeBatchSpawnCount(4, 10, 4), Is.Zero);
            Assert.That(schedule.TrySelect(4, MatchLifecyclePhase.InProgress, 14, 10, out _), Is.False);
            Assert.That(schedule.TrySelect(4, MatchLifecyclePhase.InProgress, 14, 9, out var stage5Kind), Is.True);
            Assert.That(MatchStageRules.AllowsPickup(4, stage5Kind), Is.True);
        }

        [Test] public void WeaponWaveCountsSpawnedPlayersDuringRespawnAndGraceButExcludesDepartedPlayers()
        {
            var s = new MatchSessionRuntime("wave-roster", new GameplayConfiguration(countdownDurationSeconds: 0, spawnProtectionSeconds: .01));
            for (var i = 0; i < 4; i++) s.AddParticipant("P" + i, i + 1, i, 0);
            s.LockRoster(0);
            for (var i = 0; i < 4; i++) s.BindSpawn(i + 1, 0);
            s.Tick(0);
            Assert.That(s.WeaponSpawnPlayerCount, Is.EqualTo(4));
            var first = s.ByParticipant("P0");
            Assert.That(s.TryDamage("P0", first.LifeId, 10, 1), Is.True);
            Assert.That(s.WeaponSpawnPlayerCount, Is.EqualTo(4), "Respawning players still need their share.");
            Assert.That(s.RetainConnection(2, 1), Is.True);
            Assert.That(s.WeaponSpawnPlayerCount, Is.EqualTo(4), "Reconnect grace must preserve the player's share.");
            Assert.That(s.ExpireRetainedParticipant("P1", 2), Is.True);
            Assert.That(s.WeaponSpawnPlayerCount, Is.EqualTo(3));
            Assert.That(s.Disconnect(3, 2), Is.True);
            Assert.That(s.WeaponSpawnPlayerCount, Is.EqualTo(2));
        }

        [TestCase(0, true)] [TestCase(3.999, true)] [TestCase(4, false)] [TestCase(9.999, false)]
        public void BannerOnlyShowsFirstFourSecondsOfPreparation(double elapsed, bool visible)
        {
            Assert.That(MatchStageRules.ShowsBanner(MatchLifecyclePhase.Countdown, elapsed), Is.EqualTo(visible));
            Assert.That(MatchStageRules.ShowsBanner(MatchLifecyclePhase.InProgress, elapsed), Is.False);
            Assert.That(MatchStageRules.ShowsBanner(MatchLifecyclePhase.Countdown, double.NaN), Is.False);
        }

        [Test] public void CombatImpactRejectsOldStageButEnvironmentCanKillOnWeaponIsland()
        {
            var s = StageSession(1, out var now); var b = s.ByParticipant("B");
            Assert.That(s.TryCombatDamage("B", b.LifeId, 3, now, "A", s.ByParticipant("A").LifeId, 0, WeaponKind.Unarmed, false), Is.False);
            Assert.That(s.TryCombatDamage("B", b.LifeId, 3, now, "A", s.ByParticipant("A").LifeId, 1, WeaponKind.Unarmed, false), Is.False);
            Assert.That(b.Character.Health, Is.EqualTo(10));
            Assert.That(s.TryDamage("B", b.LifeId, 10, now), Is.True);
            Assert.That(b.Deaths, Is.EqualTo(1));
        }

        [Test] public void RetainedDisconnectPreservesFiniteWeaponLifeHealthAndScore()
        {
            var s = StageSession(4, out var now); var a = s.ByParticipant("A");
            Assert.That(s.TryCombatPickup("A", CombatPickupKind.Broom, now), Is.True);
            var life = a.LifeId; var loadout = a.Character.Loadout;
            Assert.That(s.RetainConnection(1, now), Is.True);
            Assert.That(a.Character.Loadout, Is.SameAs(loadout));
            Assert.That(a.LifeId, Is.EqualTo(life)); Assert.That(a.Character.Health, Is.EqualTo(10));
            Assert.That(a.Score, Is.Zero);
        }

        [TestCase(1)] [TestCase(2)] [TestCase(3)]
        public void WeaponIslandRejectsUnarmedWithoutSpendingCooldown(int stage)
        {
            var s = StageSession(stage, out var now);
            var before = s.ByParticipant("A").Character;
            Assert.That(s.TryAttack("A", before.LifeId, now), Is.False);
            Assert.That(s.ByParticipant("A").Character, Is.SameAs(before));
        }

        [TestCase(CombatPickupKind.DamageBuff)] [TestCase(CombatPickupKind.Broom)] [TestCase(CombatPickupKind.RangedWeapon)]
        public void SlapIslandRejectsWeaponPickup(CombatPickupKind kind)
        {
            var s = StageSession(0, out var now);
            Assert.That(s.TryCombatPickup("A", kind, now), Is.False);
            Assert.That(s.ByParticipant("A").Character.Loadout.HasWeapon, Is.False);
        }

        private static MatchSessionRuntime Create(int lives = 0, double countdown = 3, int stageCount = 1)
        {
            var s = new MatchSessionRuntime("session", new GameplayConfiguration(maxHealth: 10, shotDamage: 1,
                shotCooldownSeconds: 1, matchDurationSeconds: 10, respawnDelaySeconds: 2,
                countdownDurationSeconds: countdown, maximumLives: lives, spawnGraceSeconds: 5, stageCount: stageCount));
            s.AddParticipant("A", 1, 0, 0); s.AddParticipant("B", 2, 1, 0); s.LockRoster(0);
            s.BindSpawn(1, 0); s.BindSpawn(2, 0); s.Tick(0); return s;
        }
        [Test] public void OrderedLifecycle_StartsClockAfterCountdown_AndNeverRestarts()
        {
            var s = Create(); Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
            Assert.That(s.ClockRemaining(2), Is.EqualTo(10)); s.Tick(3);
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            Assert.That(s.ClockRemaining(7), Is.EqualTo(6)); s.Tick(13);
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Ended)); s.Tick(20);
            Assert.That(s.BindSpawn(1, 20), Is.False); Assert.That(s.Match.State, Is.EqualTo(OnlineMatchState.Finished));
        }
        [Test] public void CountdownRejectsAllActions()
        {
            var s = Create(); Assert.That(s.CanAct(s.ByConnection(1), 2), Is.False);
            Assert.That(s.TryAttack("A", 1, 2), Is.False); Assert.That(s.TryDamage("B", 1, 1, 2), Is.False);
        }
        [Test] public void BindingsAreStableAndDisconnectRemovesOnlyActiveConnection()
        {
            var s = Create(); var a = s.ByConnection(1); Assert.That(s.ByParticipant("A"), Is.SameAs(a));
            s.Disconnect(1, 1); Assert.That(s.ByConnection(1), Is.Null); Assert.That(s.ByParticipant("A"), Is.SameAs(a));
            Assert.That(a.LifeState, Is.EqualTo(ParticipantLifeState.Disconnected)); Assert.That(s.Disconnect(1, 1), Is.False);
            Assert.That(s.ByConnection(2).ParticipantId, Is.EqualTo("B"));
        }
        [Test] public void DeathRespawnUsesConfiguredDelayAndNewLifeToken()
        {
            var s = Create(); s.Tick(3); var b = s.ByParticipant("B");
            Assert.That(s.TryDamage("B", 1, 10, 3), Is.True);
            Assert.That(b.LifeState, Is.EqualTo(ParticipantLifeState.Respawning)); Assert.That(b.RemainingLives, Is.EqualTo(-1));
            Assert.That(s.TryRespawn("B", 1, 4.99, true), Is.False);
            Assert.That(s.TryRespawn("B", 1, 5, true), Is.True);
            Assert.That(b.LifeId, Is.EqualTo(2)); Assert.That(b.Character.Health, Is.EqualTo(10));
            Assert.That(b.LifeState, Is.EqualTo(ParticipantLifeState.Alive));
            Assert.That(s.TryDamage("B", 1, 1, 6), Is.False); Assert.That(s.TryAttack("B", 1, 6), Is.False);
        }
        [Test] public void UnsafeSpawnRemainsPendingAndCanRetry()
        {
            var s = Create(); s.Tick(3); s.TryDamage("B", 1, 10, 3);
            Assert.That(s.TryRespawn("B", 1, 5, false), Is.False);
            Assert.That(s.ByParticipant("B").Character.Health, Is.Zero);
            Assert.That(s.TryRespawn("B", 1, 5.5, true), Is.True);
        }
        [Test] public void TV2008_PreviousLifeCallbackCannotReviveSecondDeath_CurrentLifeCan()
        {
            var s = Create(countdown: 0); var b = s.ByParticipant("B");
            Assert.That(s.TryDamage("B", 1, 10, 1), Is.True);
            Assert.That(s.TryRespawn("B", 1, 3, true), Is.True);
            Assert.That(s.TryRespawn("B", 1, 3, true), Is.False);
            Assert.That(s.TryDamage("B", 2, 10, 4), Is.True);
            Assert.That(s.TryRespawn("B", 1, 6, true), Is.False);
            Assert.That(b.LifeId, Is.EqualTo(2)); Assert.That(b.Character.Health, Is.Zero);
            Assert.That(b.Deaths, Is.EqualTo(2));
            Assert.That(s.TryRespawn("B", 2, 6, true), Is.True);
            Assert.That(b.LifeId, Is.EqualTo(3)); Assert.That(b.Character.Health, Is.EqualTo(10));
        }

        [Test] public void TV2008_RetainedDeadLifeWaitsForCurrentBindingAck()
        {
            var s = Create(countdown: 0); var b = s.ByParticipant("B");
            s.AssignPlayerSession(2, "retained", 1);
            Assert.That(s.TryDamage("B", 1, 10, 1), Is.True);
            Assert.That(s.RetainConnection(2, 1), Is.True);
            Assert.That(s.TryRespawn("B", 1, 3, true), Is.False);
            Assert.That(s.RebindConnection("B", 3, 2, 3), Is.True);
            Assert.That(s.CommitBinding("B", 1, 3), Is.False);
            Assert.That(s.TryRespawn("B", 1, 3, true), Is.False);
            Assert.That(b.LifeId, Is.EqualTo(1));
            Assert.That(b.Character.RespawnAtSeconds, Is.EqualTo(3));
            Assert.That(s.CommitBinding("B", 2, 3), Is.True);
            Assert.That(s.TryRespawn("B", 1, 3, true), Is.True);
            Assert.That(b.LifeId, Is.EqualTo(2)); Assert.That(b.Deaths, Is.EqualTo(1));
        }

        [Test] public void TV2008_ExactMatchDeadlineAndTeardownCancelRespawn()
        {
            var s = Create(countdown: 0);
            Assert.That(s.TryDamage("B", 1, 10, 8), Is.True);
            s.Tick(10);
            Assert.That(s.TryRespawn("B", 1, 10, true), Is.False);
            Assert.That(s.ByParticipant("B").LifeId, Is.EqualTo(1));
            s.Teardown(10);
            Assert.That(s.TryRespawn("B", 1, 10, true), Is.False);
            var next = Create(countdown: 0);
            Assert.That(next.TryRespawn("B", 1, 3, true), Is.False, "Same local ID in a new runtime is not pending.");
            Assert.That(next.ByParticipant("B").LifeId, Is.EqualTo(1));
        }

        [Test] public void FiniteStockExhaustionEndsMatchWithoutRespawn()
        {
            var s = Create(1); s.Tick(3); s.TryDamage("B", 1, 10, 3);
            Assert.That(s.ByParticipant("B").RemainingLives, Is.Zero);
            Assert.That(s.ByParticipant("B").LifeState, Is.EqualTo(ParticipantLifeState.Eliminated));
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Ended)); Assert.That(s.TryRespawn("B", 1, 5, true), Is.False);
        }
        [Test] public void FiniteStockCanRespawnBeforeExhaustion()
        {
            var s = Create(2); s.Tick(3); s.TryDamage("B", 1, 10, 3);
            Assert.That(s.ByParticipant("B").RemainingLives, Is.EqualTo(1)); Assert.That(s.TryRespawn("B", 1, 5, true), Is.True);
        }
        [Test] public void MatchDeadlinePrecedesRespawn()
        {
            var s = Create(); s.Tick(3); s.TryDamage("B", 1, 10, 12); s.Tick(13);
            Assert.That(s.TryRespawn("B", 1, 14, true), Is.False); Assert.That(s.TryAttack("A", 1, 14), Is.False);
        }
        [Test] public void UnlimitedDisconnectDoesNotEndRemainingPlayersClock()
        {
            var s = Create(); s.Tick(3); s.Disconnect(2, 4); s.Tick(5);
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress)); Assert.That(s.ClockRemaining(5), Is.EqualTo(8));
        }
        [Test] public void MissingSpawnExpiresAtGraceDeadline()
        {
            var s = new MatchSessionRuntime("s", new GameplayConfiguration(spawnGraceSeconds: 2));
            s.AddParticipant("A", 1, 0, 0); s.AddParticipant("B", 2, 1, 0); s.LockRoster(0); s.BindSpawn(1, 0);
            s.Tick(1.99); Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.WaitingForPlayers)); s.Tick(2);
            Assert.That(s.ByConnection(2), Is.Null); Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(s.Match.State, Is.EqualTo(OnlineMatchState.Aborted)); Assert.That(s.WinnerParticipantId, Is.Empty);
        }
        [TestCase(1.999, true)] [TestCase(2d, false)] [TestCase(2.001, false)]
        public void F2_SpawnAdmissionEnforcesDeadlineEvenBeforeNextTick(double now, bool accepted)
        {
            var s = new MatchSessionRuntime("deadline", new GameplayConfiguration(spawnGraceSeconds: 2));
            s.AddParticipant("A", 1, 0, 0); s.AddParticipant("B", 2, 1, 0); s.LockRoster(0); s.BindSpawn(1, 0);
            Assert.That(s.BindSpawn(2, now), Is.EqualTo(accepted));
            s.Tick(now);
            Assert.That(s.Phase, Is.EqualTo(accepted ? MatchLifecyclePhase.Countdown : MatchLifecyclePhase.Ended));
        }
        [Test] public void F2_TwoSpawnedParticipantsProceedAfterThirdTimesOutWithoutScoring()
        {
            var s = new MatchSessionRuntime("deadline", new GameplayConfiguration(spawnGraceSeconds: 2));
            for (var i = 0; i < 3; i++) s.AddParticipant("P" + i, i, i, 0);
            s.LockRoster(0); s.BindSpawn(0, 0); s.BindSpawn(1, 0); s.Tick(2);
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown)); Assert.That(s.ByConnection(2), Is.Null);
            Assert.That(s.ByParticipant("P2").Deaths, Is.Zero); Assert.That(s.ByParticipant("P2").Kills, Is.Zero);
        }
        [Test] public void F2_DisconnectDuringCountdownAbortsBeforeSinglePlayerGameplay()
        {
            var s = Create(); s.Disconnect(2, 1); s.Tick(3);
            Assert.That(s.Match.State, Is.EqualTo(OnlineMatchState.Aborted)); Assert.That(s.WinnerParticipantId, Is.Empty);
        }
        [Test] public void EmptySpawnedRosterAbortsAtDeadline()
        {
            var s = new MatchSessionRuntime("s", new GameplayConfiguration(spawnGraceSeconds: 1));
            s.AddParticipant("A", 1, 0, 0); s.LockRoster(0); s.Tick(1);
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Ended)); Assert.That(s.ActiveBindingCount, Is.Zero);
        }
        [Test] public void ZeroCountdownStartsImmediately() => Assert.That(Create(countdown: 0).Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
        [Test] public void CooldownIsServerClockBased()
        {
            var s = Create(); s.Tick(3); Assert.That(s.TryAttack("A", 1, 3), Is.True);
            Assert.That(s.TryAttack("A", 1, 3.999), Is.False); Assert.That(s.TryAttack("A", 1, 4), Is.True);
        }
        [TestCase(0)] [TestCase(-1)] public void InvalidDamageDoesNotChangeLife(int amount)
        { var s = Create(); s.Tick(3); Assert.That(s.TryDamage("A", 1, amount, 3), Is.False); Assert.That(s.ByParticipant("A").Character.Health, Is.EqualTo(10)); }
        [Test] public void DuplicateIdentifiersSlotsAndConnectionsAreRejected()
        {
            var s = new MatchSessionRuntime("s", new GameplayConfiguration()); s.AddParticipant("A", 1, 0, 0);
            Assert.That(s.AddParticipant("A", 2, 1, 0), Is.False); Assert.That(s.AddParticipant("B", 1, 1, 0), Is.False);
            Assert.That(s.AddParticipant("B", 2, 0, 0), Is.False); s.LockRoster(0); Assert.That(s.AddParticipant("B", 2, 1, 0), Is.False);
        }
        [Test] public void BackwardsMutationTimeRejected() { var s = Create(); s.Tick(3); Assert.Throws<ArgumentOutOfRangeException>(() => s.Tick(2)); }
        [TestCase(double.NaN)] [TestCase(double.PositiveInfinity)] [TestCase(-1d)]
        public void InvalidCountdownRejected(double countdown) => Assert.Throws<ArgumentOutOfRangeException>(() => new GameplayConfiguration(countdownDurationSeconds: countdown));
        [Test] public void NegativeLivesRejected() => Assert.Throws<ArgumentOutOfRangeException>(() => new GameplayConfiguration(maximumLives: -1));
        [Test] public void TeardownClearsReferencesAndFreezesSession()
        { var s = Create(); s.Teardown(1); Assert.That(s.ActiveBindingCount, Is.Zero); Assert.That(s.ByParticipant("A").IsConnected, Is.False); Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Ended)); }

        [Test] public void FiveStageSequentialMatch_RunsTenSecondPrepAndOfficialDurationsAndAccumulatesScores()
        {
            var s = new MatchSessionRuntime("five-stage", new GameplayConfiguration());
            var transitions = new System.Collections.Generic.List<int>();
            s.StageTransitioned += transitions.Add;
            s.AddParticipant("A", 1, 0, 0); s.AddParticipant("B", 2, 1, 0); s.LockRoster(0);
            s.BindSpawn(1, 0); s.BindSpawn(2, 0);
            s.Tick(0);
            Assert.That(s.StageCount, Is.EqualTo(5));
            Assert.That(s.StageIndex, Is.EqualTo(0));
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
            Assert.That(s.PhaseDeadline, Is.EqualTo(10).Within(1e-9));
            Assert.That(s.CurrentStage.Name, Does.Contain("Đảo Tát"));
            Assert.That(s.CurrentStage.WeaponPolicy, Is.EqualTo(StageWeaponPolicy.None));

            var expectedDurations = new[] { 60d, 60d, 60d, 60d, 90d };
            var expectedPolicies = new[]
            {
                StageWeaponPolicy.None, StageWeaponPolicy.SlipperOnly, StageWeaponPolicy.BroomOnly,
                StageWeaponPolicy.FishGunOnly, StageWeaponPolicy.AllWeapons
            };
            var expectedIntervals = new[] { 0d, 3d, 8d, 8d, 4d };
            var expectedCaps = new[] { 0, 8, 6, 6, 10 };
            var now = 0d;
            for (var stage = 0; stage < 5; stage++)
            {
                Assert.That(s.StageIndex, Is.EqualTo(stage));
                Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
                Assert.That(s.CurrentStage.IslandIndex, Is.EqualTo(stage));
                Assert.That(s.CurrentStage.DurationSeconds, Is.EqualTo(expectedDurations[stage]));
                Assert.That(s.PhaseDeadline, Is.EqualTo(now + 10));
                Assert.That(s.CurrentStage.WeaponPolicy, Is.EqualTo(expectedPolicies[stage]));
                Assert.That(s.CurrentStage.WeaponSpawnIntervalSeconds, Is.EqualTo(expectedIntervals[stage]));
                Assert.That(s.CurrentStage.MaxActiveWeapons, Is.EqualTo(expectedCaps[stage]));
                Assert.That(s.TryAttack("A", s.ByParticipant("A").LifeId, now + 5), Is.False, "Combat must stay locked during 10s prep.");
                now += 10d;
                s.Tick(now);
                Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
                Assert.That(s.ClockRemaining(now), Is.EqualTo(expectedDurations[stage]).Within(1e-9));

                // Score one kill on Stage 1 and test 4s respawn delay on Stage 2.
                if (stage == 0)
                {
                    Assert.That(s.RecordDamage("A", "B", 10, now + 2), Is.True);
                    Assert.That(s.ByParticipant("B").LifeState, Is.EqualTo(ParticipantLifeState.Respawning));
                    Assert.That(s.TryRespawn("B", s.ByParticipant("B").LifeId, now + 5.99, true), Is.False);
                    Assert.That(s.TryRespawn("B", s.ByParticipant("B").LifeId, now + 6.0, true), Is.True);
                }
                else if (stage == 1)
                {
                    Assert.That(s.TryCombatPickup("A", CombatPickupKind.DamageBuff, now + 2), Is.True);
                    Assert.That(s.ByParticipant("A").Character.Loadout.Durability, Is.EqualTo(4));
                    Assert.That(s.RecordDamage("A", "B", 10, now + 2), Is.True);
                }

                now += expectedDurations[stage];
                s.Tick(now - .001);
                Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
                s.Tick(now);
                if (stage < 4)
                {
                    Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
                    Assert.That(s.ByParticipant("A").Character.Loadout, Is.SameAs(CombatLoadout.Empty), "Loadout must reset on island switch.");
                    Assert.That(s.ByParticipant("B").LifeState, Is.EqualTo(ParticipantLifeState.Alive), "Respawning player must be revived for next island.");
                    Assert.That(s.ByParticipant("B").Character.Health, Is.EqualTo(10));
                }
            }
            Assert.That(s.Match.DeadlineSeconds, Is.EqualTo(380), "330s of gameplay plus five 10s preparations.");
            Assert.That(transitions, Is.EqualTo(new[] { 0, 1, 2, 3, 4 }));
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(s.WinnerParticipantId, Is.EqualTo("A"));
            Assert.That(s.ByParticipant("A").Kills, Is.EqualTo(2));
            Assert.That(s.ByParticipant("A").Score, Is.EqualTo(2));
            Assert.That(s.ByParticipant("B").Score, Is.EqualTo(-2));
        }
    }
}
