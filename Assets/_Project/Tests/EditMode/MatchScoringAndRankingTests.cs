using System;
using System.Linq;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class MatchScoringAndRankingTests
    {
        private static MatchSessionRuntime Create(int count = 2, int target = 0, int lives = 0, double duration = 100, bool lastPlayerVictory = false)
        {
            var s = new MatchSessionRuntime("scores", new GameplayConfiguration(maxHealth: 10, shotDamage: 1,
                countdownDurationSeconds: 0, respawnDelaySeconds: .1, spawnProtectionSeconds: .01,
                targetKills: target, maximumLives: lives, matchDurationSeconds: duration, stageCount: 1), lastPlayerVictory);
            for (var slot = 0; slot < count; slot++) s.AddParticipant("P" + slot, slot, slot, 0);
            s.LockRoster(0); for (var slot = 0; slot < count; slot++) s.BindSpawn(slot, 0);
            s.Tick(0); return s;
        }
        [Test] public void LastPlayerVictory_OverridesDepartedScoreAndCountsRespawningHumans()
        {
            var s = Create(count: 4, lastPlayerVictory: true);
            Assert.That(s.RecordDamage("P0", "P3", 10, 1), Is.True);
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            s.Disconnect(1, 1); s.Tick(1); Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            s.Disconnect(2, 1); s.Tick(1); Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            s.Disconnect(0, 1); s.Tick(1);
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(s.WinnerParticipantId, Is.EqualTo("P3"));
            Assert.That(s.ComputeFinalStandings()[0].ParticipantId, Is.EqualTo("P3"));
            Assert.That(s.ByParticipant("P0").Kills, Is.EqualTo(1));
            Assert.That(s.ByParticipant("P0").DamageDealt, Is.EqualTo(10));
            Assert.That(s.ByParticipant("P3").Deaths, Is.EqualTo(1));
            Assert.That(s.ByParticipant("P3").Kills, Is.Zero);
            Assert.That(s.Disconnect(0, 1), Is.False);
            s.Disconnect(3, 1); s.Tick(100);
            Assert.That(s.WinnerParticipantId, Is.EqualTo("P3"));
        }
        [Test] public void LastPlayerVictory_GraceAndBaselineAckPreserveEligibilityUntilPermanentExpiry()
        {
            var s = Create(lastPlayerVictory: true);
            Assert.That(s.Configuration.ReconnectGraceSeconds, Is.EqualTo(15));
            Assert.That(s.RetainConnection(1, 1), Is.True);
            s.Tick(15.99); Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            Assert.That(s.RebindConnection("P1", 4, 1, 15.99), Is.True);
            Assert.That(s.CommitBinding("P1", 1, 15.99), Is.True);
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            Assert.That(s.RetainConnection(4, 16), Is.True);
            s.Tick(30.99); Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            Assert.That(s.ExpireRetainedParticipant("P1", 31), Is.True);
            s.Tick(31);
            Assert.That(s.WinnerParticipantId, Is.EqualTo("P0"));
            Assert.That(s.ExpireRetainedParticipant("P1", 31), Is.False);
        }
        [Test] public void LastPlayerVictory_ZeroRemainingAndTimerRaceHaveOneTerminalOutcome()
        {
            var empty = Create(lastPlayerVictory: true);
            empty.RetainConnection(0, 1); empty.RetainConnection(1, 1);
            empty.ExpireRetainedParticipant("P0", 16); empty.Tick(16);
            Assert.That(empty.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            empty.ExpireRetainedParticipant("P1", 16); empty.Tick(16);
            Assert.That(empty.Match.State, Is.EqualTo(OnlineMatchState.Aborted));
            Assert.That(empty.WinnerParticipantId, Is.Empty);
            var sameTick = Create(lastPlayerVictory: true);
            sameTick.Disconnect(0, 1); sameTick.Disconnect(1, 1); sameTick.Tick(1);
            Assert.That(sameTick.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(sameTick.Match.State, Is.EqualTo(OnlineMatchState.Aborted));
            Assert.That(sameTick.WinnerParticipantId, Is.Empty);
            var multiLeave = Create(count: 4, lastPlayerVictory: true);
            multiLeave.Disconnect(0, 1); multiLeave.Disconnect(1, 1); multiLeave.Disconnect(2, 1); multiLeave.Tick(1);
            Assert.That(multiLeave.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(multiLeave.WinnerParticipantId, Is.EqualTo("P3"));
            var timer = Create(duration: 2, lastPlayerVictory: true);
            Assert.That(timer.Match.TryFinish(2), Is.True);
            timer.Disconnect(0, 2); timer.Tick(2);
            Assert.That(timer.WinnerParticipantId, Is.EqualTo("P0"));
            var leave = Create(duration: 2, lastPlayerVictory: true);
            leave.Disconnect(0, 2); leave.Tick(2);
            Assert.That(leave.WinnerParticipantId, Is.EqualTo("P1"));
            var offline = Create();
            offline.Disconnect(0, 1); offline.Tick(1);
            Assert.That(offline.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            var waiting = Create(count: 1, lastPlayerVictory: true);
            Assert.That(waiting.WinnerParticipantId, Is.Empty);
        }
        [Test] public void LastPlayerVictory_StagePreparationAndLastRetainedRebind()
        {
            var prep = new MatchSessionRuntime("prep", new GameplayConfiguration(countdownDurationSeconds: 10), true);
            for (var i = 0; i < 2; i++) prep.AddParticipant("P" + i, i, i, 0);
            prep.LockRoster(0); prep.BindSpawn(0, 0); prep.BindSpawn(1, 0); prep.Tick(0);
            Assert.That(prep.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
            prep.Disconnect(1, 1); prep.Tick(1);
            Assert.That(prep.WinnerParticipantId, Is.EqualTo("P0"));
            Assert.That(prep.Match.State, Is.EqualTo(OnlineMatchState.Finished));
            var tempGrace = new MatchSessionRuntime("grace-cd", new GameplayConfiguration(countdownDurationSeconds: 5, reconnectGraceSeconds: 15), true);
            for (var i = 0; i < 2; i++) tempGrace.AddParticipant("P" + i, i, i, 0);
            tempGrace.LockRoster(0); tempGrace.BindSpawn(0, 0); tempGrace.BindSpawn(1, 0); tempGrace.Tick(0);
            Assert.That(tempGrace.RetainConnection(1, 1), Is.True);
            tempGrace.Tick(2);
            Assert.That(tempGrace.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
            Assert.That(tempGrace.WinnerParticipantId, Is.Empty);
            Assert.That(tempGrace.RetainConnection(0, 3), Is.True);
            tempGrace.Tick(6);
            Assert.That(tempGrace.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown), "Countdown must not start gameplay with zero connected players.");
            tempGrace.Tick(20);
            Assert.That(tempGrace.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(tempGrace.WinnerParticipantId, Is.Empty);
            var nonRoom = new MatchSessionRuntime("non-room", new GameplayConfiguration(countdownDurationSeconds: 10), false);
            for (var i = 0; i < 2; i++) nonRoom.AddParticipant("P" + i, i, i, 0);
            nonRoom.LockRoster(0); nonRoom.BindSpawn(0, 0); nonRoom.BindSpawn(1, 0); nonRoom.Tick(0);
            nonRoom.Disconnect(1, 1); nonRoom.Tick(1);
            Assert.That(nonRoom.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(nonRoom.WinnerParticipantId, Is.Empty);
            var retained = Create(lastPlayerVictory: true);
            retained.RetainConnection(0, 1); retained.Disconnect(1, 2); retained.Tick(2);
            Assert.That(retained.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            retained.RebindConnection("P0", 5, 1, 3); retained.Tick(3);
            Assert.That(retained.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            retained.CommitBinding("P0", 1, 3); retained.Tick(3);
            Assert.That(retained.WinnerParticipantId, Is.EqualTo("P0"));
        }
        [Test] public void ClockNeverExceedsConfiguredDurationAtFractionalStartTimes()
        {
            for (var n = 1; n <= 100; n++)
            {
                var now = n * .137;
                var s = new MatchSessionRuntime("clock", new GameplayConfiguration(countdownDurationSeconds: 0));
                s.AddParticipant("P", 0, 0, now); s.AddParticipant("Q", 1, 1, now);
                s.LockRoster(now); s.BindSpawn(0, now); s.BindSpawn(1, now); s.Tick(now);
                Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
                Assert.That(s.ClockRemaining(now), Is.InRange(0d, s.Configuration.MatchDurationSeconds));
            }
        }
        [Test] public void ActualDamageAndLethalHitCreditOneKillAndDeath()
        {
            var s = Create(); Assert.That(s.RecordDamage("P0", "P1", 7, 1), Is.True);
            Assert.That(s.RecordDamage("P0", "P1", 50, 1), Is.True);
            Assert.That(s.ByParticipant("P0").DamageDealt, Is.EqualTo(10)); Assert.That(s.ByParticipant("P0").Kills, Is.EqualTo(1));
            Assert.That(s.ByParticipant("P1").Deaths, Is.EqualTo(1)); Assert.That(s.ByParticipant("P1").Character.Health, Is.Zero);
            Assert.That(s.RecordDamage("P0", "P1", 1, 1), Is.False);
        }
        [Test] public void OverkillNeverCreditsMoreThanRemainingHealth()
        { var s = Create(); s.RecordDamage("P0", "P1", int.MaxValue, 1); Assert.That(s.ByParticipant("P0").DamageDealt, Is.EqualTo(10)); }
        [Test] public void SelfDeathHasNoKillOrDamageCredit()
        {
            var s = Create(); MatchElimination notice = default; s.Eliminated += value => notice = value;
            s.RecordDamage("P0", "P0", 10, 1);
            var p = s.ByParticipant("P0"); Assert.That(p.Deaths, Is.EqualTo(1)); Assert.That(p.Kills, Is.Zero); Assert.That(p.DamageDealt, Is.Zero);
            Assert.That(notice.AttackerId, Is.Null);
        }
        [Test] public void EnvironmentDeathDoesNotCreditPreviousAttacker()
        {
            var s = Create(); s.RecordDamage("P0", "P1", 7, 1); s.RecordDamage(null, "P1", 10, 1);
            Assert.That(s.ByParticipant("P0").DamageDealt, Is.EqualTo(7)); Assert.That(s.ByParticipant("P0").Kills, Is.Zero);
            Assert.That(s.ByParticipant("P1").Deaths, Is.EqualTo(1));
        }
        [Test] public void DuplicateEliminationCannotAwardStatsOrFeedAgain()
        {
            var s = Create(); var events = 0; s.Eliminated += _ => events++;
            s.RecordDamage("P0", "P1", 10, 1);
            Assert.That(s.RecordElimination("P0", "P1"), Is.False); Assert.That(events, Is.EqualTo(1)); Assert.That(s.ByParticipant("P0").Kills, Is.EqualTo(1));
        }
        [Test] public void AliveVictimCannotBeDeclaredEliminated() => Assert.That(Create().RecordElimination("P0", "P1"), Is.False);
        [Test] public void FR205_TwoAttackersAndReentrantEliminationCreditOnlyFirstLethalHit()
        {
            var s = Create(3); var notices = 0;
            s.Eliminated += _ =>
            {
                notices++;
                Assert.That(s.TryDamage("P2", 1, 10, 1, "P1", 1), Is.False);
                Assert.That(s.RecordElimination("P1", "P2"), Is.False);
            };
            Assert.That(s.TryDamage("P2", 1, 10, 1, "P0", 1), Is.True);
            Assert.That(s.TryDamage("P2", 1, int.MaxValue, 1, "P1", 1), Is.False);
            Assert.That(s.ByParticipant("P2").Character.Health, Is.Zero);
            Assert.That(s.ByParticipant("P2").Deaths, Is.EqualTo(1));
            Assert.That(s.ByParticipant("P0").Kills, Is.EqualTo(1));
            Assert.That(s.ByParticipant("P0").DamageDealt, Is.EqualTo(10));
            Assert.That(s.ByParticipant("P1").Kills, Is.Zero);
            Assert.That(s.ByParticipant("P1").DamageDealt, Is.Zero);
            Assert.That(notices, Is.EqualTo(1));
        }
        [Test] public void RespawnRetainsLedgerAndAllowsOnlyOneDeathForNewLife()
        {
            var s = Create(); s.RecordDamage("P0", "P1", 10, 1); s.TryRespawn("P1", 1, 2, true);
            Assert.That(s.TryDamage("P1", 1, 10, 3, "P0", 1), Is.False);
            Assert.That(s.RecordDamage("P0", "P1", 10, 3), Is.True);
            Assert.That(s.ByParticipant("P0").Kills, Is.EqualTo(2)); Assert.That(s.ByParticipant("P1").Deaths, Is.EqualTo(2));
            Assert.That(s.ByParticipant("P0").DamageDealt, Is.EqualTo(20));
        }
        [Test] public void NetScoreKillsMinusDeathsIsFirstRankingCriterion()
        {
            var s = Create(3);
            // P0: 2 kills, 2 deaths => Score 0. P2: 1 kill, 0 deaths => Score +1. P1: 0 kills, 1 death => Score -1.
            s.RecordDamage("P0", "P1", 10, 1); s.TryRespawn("P1", 1, 2, true);
            s.RecordDamage("P2", "P0", 10, 3); s.TryRespawn("P0", 1, 4, true);
            s.RecordDamage(null, "P0", 10, 5); s.TryRespawn("P0", 2, 6, true);
            s.RecordDamage("P0", "P1", 10, 7);
            var standings = s.ComputeFinalStandings();
            Assert.That(standings.Select(p => p.ParticipantId), Is.EqualTo(new[] { "P2", "P0", "P1" }));
            Assert.That(standings.Select(p => p.Score), Is.EqualTo(new[] { 1, 0, -2 }));
        }
        [Test] public void EqualNetScorePrefersHigherKillsThenHigherDamage()
        {
            var s = Create(3);
            // P0: 1 kill, 1 death => Score 0 (1 kill). P2: 0 kills, 0 deaths => Score 0 (0 kills).
            s.RecordDamage("P0", "P1", 10, 1); s.TryRespawn("P1", 1, 2, true);
            s.RecordDamage(null, "P0", 10, 3);
            var standings = s.ComputeFinalStandings();
            Assert.That(standings[0].ParticipantId, Is.EqualTo("P0"));
            Assert.That(standings[1].ParticipantId, Is.EqualTo("P2"));
            Assert.That(standings[2].ParticipantId, Is.EqualTo("P1"));
        }
        [Test] public void EqualKillsAndDeathsPreferHigherActualDamage()
        {
            var s = Create(3); s.RecordDamage("P0", "P2", 1, 1); s.RecordDamage("P1", "P2", 2, 1);
            Assert.That(s.ComputeFinalStandings()[0].ParticipantId, Is.EqualTo("P1"));
        }
        [Test] public void FullTiesUseSlotIndexAndRanksAreContiguous()
        {
            var s = Create(4); var rows = s.ComputeFinalStandings();
            Assert.That(rows.Select(p => p.SlotIndex), Is.EqualTo(new[] { 0, 1, 2, 3 })); Assert.That(rows.Select(p => p.Rank), Is.EqualTo(new[] { 1, 2, 3, 4 }));
        }
        [Test] public void TargetKillsEndsImmediatelyAndFreezesWinner()
        {
            var s = Create(target: 2); s.RecordDamage("P0", "P1", 10, 1);
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress)); s.TryRespawn("P1", 1, 2, true);
            s.RecordDamage("P0", "P1", 10, 3);
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Ended)); Assert.That(s.WinnerParticipantId, Is.EqualTo("P0"));
            Assert.That(s.ByParticipant("P0").IsWinner, Is.True); Assert.That(s.RecordDamage("P0", "P1", 10, 4), Is.False);
            s.Disconnect(0, 4); Assert.That(s.WinnerParticipantId, Is.EqualTo("P0"));
        }
        [Test] public void TimeoutRanksDamageAndFreezesAtInclusiveDeadline()
        {
            var s = Create(duration: 10); s.RecordDamage("P1", "P0", 2, 1);
            Assert.That(s.RecordDamage("P0", "P1", 10, 10), Is.False); s.Tick(10);
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Ended)); Assert.That(s.WinnerParticipantId, Is.EqualTo("P1"));
        }
        [Test] public void TimeoutWithNoScoreUsesLowestSlot() { var s = Create(duration: 1); s.Tick(1); Assert.That(s.WinnerParticipantId, Is.EqualTo("P0")); }
        [Test] public void FiniteLivesTriggerEndsAndKeepsAllRows()
        { var s = Create(lives: 1); s.RecordDamage("P0", "P1", 10, 1); Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.Ended)); Assert.That(s.ComputeFinalStandings().Count, Is.EqualTo(2)); }
        [TestCase(0)] [TestCase(-1)] public void InvalidDamageLeavesLedgerUntouched(int amount)
        { var s = Create(); Assert.That(s.RecordDamage("P0", "P1", amount, 1), Is.False); Assert.That(s.ByParticipant("P0").DamageDealt, Is.Zero); }
        [Test] public void InvalidOrDisconnectedAttackerCannotRecordDamage()
        {
            var s = Create(); Assert.That(s.RecordDamage("missing", "P1", 1, 1), Is.False); s.Disconnect(0, 1);
            Assert.That(s.RecordDamage("P0", "P1", 1, 1), Is.False); Assert.That(s.ByParticipant("P1").Character.Health, Is.EqualTo(10));
        }
        [Test] public void SpawnProtectionRejectsAllCredit()
        { var s = Create(); Assert.That(s.RecordDamage("P0", "P1", 10, 0), Is.False); Assert.That(s.ByParticipant("P0").DamageDealt, Is.Zero); }
        [Test] public void DisabledKillTargetContinuesAfterSeveralKills()
        {
            var s = Create(); s.RecordDamage("P0", "P1", 10, 1); s.TryRespawn("P1", 1, 2, true); s.RecordDamage("P0", "P1", 10, 3);
            Assert.That(s.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
        }
        [Test] public void TeardownIsNotACompetitiveWin()
        { var s = Create(); s.Teardown(1); Assert.That(s.WinnerParticipantId, Is.Empty); Assert.That(s.ByParticipant("P0").IsWinner, Is.False); }
        [Test] public void NewSessionHasZeroStatsAndNoWinner()
        {
            var s = Create(target: 1); s.RecordDamage("P0", "P1", 10, 1); var next = Create();
            Assert.That(next.Participants.All(p => p.Kills == 0 && p.Deaths == 0 && p.DamageDealt == 0), Is.True); Assert.That(next.WinnerParticipantId, Is.Empty);
        }
        [Test] public void InvalidCompetitiveConfigRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new GameplayConfiguration(targetKills: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new GameplayConfiguration(postMatchDurationSeconds: double.NaN));
        }
    }
}
