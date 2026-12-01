using System;
using System.Linq;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class RetainedReconnectDomainTests
    {
        private const string Room = "ABC234";
        private readonly string instance = Guid.NewGuid().ToString("N");
        private readonly string request = Guid.NewGuid().ToString("N");
        private RetainedPlayerSession Register(RetainedSessionTracker tracker, out string token)
            => tracker.Register(Room, instance, 1, out token);
        private ReconnectRejectedReason Resume(RetainedSessionTracker tracker, RetainedPlayerSession session, string token, double now = 2, long connection = 2)
            => tracker.BeginResume(Room, instance, session.PlayerSessionId, token, request, connection, now, out _);

        [Test] public void TokensAreOpaqueUnique256BitUrlSafeAndDoNotAcceptEmptyProof()
        {
            var tokens = Enumerable.Range(0, 256).Select(_ => ReconnectTokenGenerator.Generate()).ToArray();
            Assert.That(tokens.Distinct().Count(), Is.EqualTo(tokens.Length));
            foreach (var token in tokens)
            {
                Assert.That(token, Does.Match("^[A-Za-z0-9_-]{43}$"));
                Assert.That(ReconnectTokenGenerator.ConstantTimeEquals(token, token), Is.True);
                Assert.That(ReconnectTokenGenerator.ConstantTimeEquals(token, tokens.First(t => t != token)), Is.False);
            }
            Assert.That(ReconnectTokenGenerator.ConstantTimeEquals(null, null), Is.False);
            Assert.That(ReconnectTokenGenerator.ConstantTimeEquals("", ""), Is.False);
        }
        [TestCase(15.999, ReconnectRejectedReason.None)]
        [TestCase(16, ReconnectRejectedReason.GraceExpired)]
        [TestCase(16.001, ReconnectRejectedReason.GraceExpired)]
        public void GraceHasExactExclusiveDeadline(double now, ReconnectRejectedReason expected)
        {
            var tracker = new RetainedSessionTracker(15); var session = Register(tracker, out var token);
            Assert.That(tracker.Disconnect(session, 1, 1, true, false), Is.True);
            Assert.That(session.GraceDeadline, Is.EqualTo(16));
            Assert.That(Resume(tracker, session, token, now), Is.EqualTo(expected));
        }
        [TestCase(true, false)] [TestCase(false, false)]
        public void VoluntaryLeaveOrNonMatchLossExpiresImmediately(bool voluntary, bool eligible)
        {
            var tracker = new RetainedSessionTracker(15); var session = Register(tracker, out _);
            Assert.That(tracker.Disconnect(session, 1, 1, eligible, voluntary), Is.False);
            Assert.That(session.State, Is.EqualTo(SessionConnectionState.Expired)); Assert.That(tracker.ReservedCount, Is.Zero);
        }
        [Test] public void InvalidTokenRoomAndSessionNeverMutateReservation()
        {
            var tracker = new RetainedSessionTracker(15); var session = Register(tracker, out var token);
            tracker.Disconnect(session, 1, 1, true, false);
            Assert.That(Resume(tracker, session, ReconnectTokenGenerator.Generate()), Is.EqualTo(ReconnectRejectedReason.InvalidToken));
            Assert.That(tracker.BeginResume("ZZZ999", instance, session.PlayerSessionId, token, request, 2, 2, out _), Is.EqualTo(ReconnectRejectedReason.RoomMismatch));
            Assert.That(tracker.BeginResume(Room, instance, "unknown", token, request, 2, 2, out _), Is.EqualTo(ReconnectRejectedReason.SessionNotFound));
            Assert.That(session.State, Is.EqualTo(SessionConnectionState.DisconnectedGrace)); Assert.That(session.BindingGeneration, Is.EqualTo(1));
        }
        [Test] public void SingleClaimDuplicateIsIdempotentAndCompetingClaimCannotHijack()
        {
            var tracker = new RetainedSessionTracker(15); var session = Register(tracker, out var token); tracker.Disconnect(session, 1, 1, true, false);
            Assert.That(Resume(tracker, session, token), Is.EqualTo(ReconnectRejectedReason.None));
            Assert.That(Resume(tracker, session, token), Is.EqualTo(ReconnectRejectedReason.None));
            Assert.That(Resume(tracker, session, token, 2, 3), Is.EqualTo(ReconnectRejectedReason.Busy));
            Assert.That(session.BindingGeneration, Is.EqualTo(2)); Assert.That(session.ConnectionKey, Is.EqualTo(2));
        }
        [Test] public void AckMustMatchConnectionGenerationContextSnapshotAndRevision()
        {
            var tracker = new RetainedSessionTracker(15); var session = Register(tracker, out var token); tracker.Disconnect(session, 1, 1, true, false); Resume(tracker, session, token);
            var snapshot = Guid.NewGuid().ToString("N"); Assert.That(tracker.PrepareSnapshot(session, 2, snapshot, "round", 7, 2), Is.True);
            Assert.That(session.CanAcceptInput(2, 2), Is.False);
            Assert.That(tracker.Acknowledge(session, 1, 2, snapshot, "round", 7, 2), Is.False);
            Assert.That(tracker.Acknowledge(session, 2, 1, snapshot, "round", 7, 2), Is.False);
            Assert.That(tracker.Acknowledge(session, 2, 2, "old", "round", 7, 2), Is.False);
            Assert.That(tracker.Acknowledge(session, 2, 2, snapshot, "old", 7, 2), Is.False);
            Assert.That(tracker.Acknowledge(session, 2, 2, snapshot, "round", 6, 2), Is.False);
            Assert.That(tracker.Acknowledge(session, 2, 2, snapshot, "round", 7, 2), Is.True);
            Assert.That(tracker.Acknowledge(session, 2, 2, snapshot, "round", 7, 2), Is.True);
            Assert.That(session.CanAcceptInput(2, 2), Is.True); Assert.That(session.CanAcceptInput(1, 1), Is.False);
        }
        [Test] public void FailedClaimDoesNotExtendGraceAndOldDisconnectCannotRevokeNewOwner()
        {
            var tracker = new RetainedSessionTracker(15); var session = Register(tracker, out var token); tracker.Disconnect(session, 1, 1, true, false);
            Resume(tracker, session, token, 12); Assert.That(session.ClaimDeadline, Is.EqualTo(16));
            Assert.That(tracker.Disconnect(session, 2, 13, true, false), Is.True); Assert.That(session.GraceDeadline, Is.EqualTo(16));
            Resume(tracker, session, token, 14, 3);
            Assert.That(tracker.Disconnect(session, 2, 14, true, false), Is.False); Assert.That(session.ConnectionKey, Is.EqualTo(3));
            Assert.That(tracker.Due(16).Count, Is.EqualTo(1));
        }
        [Test] public void NewContextInvalidatesOldAckWithoutExtendingClaim()
        {
            var tracker = new RetainedSessionTracker(15); var session = Register(tracker, out var token); tracker.Disconnect(session, 1, 1, true, false); Resume(tracker, session, token);
            var old = Guid.NewGuid().ToString("N"); var lobby = Guid.NewGuid().ToString("N");
            tracker.PrepareSnapshot(session, 2, old, "round", 10, 2); tracker.PrepareSnapshot(session, 2, lobby, "lobby", 0, 3);
            Assert.That(tracker.Acknowledge(session, 2, 2, old, "round", 10, 3), Is.False);
            Assert.That(tracker.Acknowledge(session, 2, 2, lobby, "lobby", 0, 7), Is.False);
        }
        [Test] public void FourReservationsRemainOccupiedUntilExpiryThenSlotCanBeReused()
        {
            var tracker = new RetainedSessionTracker(15); var session = Register(tracker, out _);
            for (var i = 2; i <= 4; i++) tracker.Register(Room, instance, i, out _);
            tracker.Disconnect(session, 1, 1, true, false); Assert.That(tracker.ReservedCount, Is.EqualTo(4));
            Assert.Throws<InvalidOperationException>(() => tracker.Register(Room, instance, 5, out _));
            foreach (var expired in tracker.Due(16)) tracker.Expire(expired);
            Assert.That(tracker.ReservedCount, Is.EqualTo(3)); tracker.Register(Room, instance, 5, out _); Assert.That(tracker.ReservedCount, Is.EqualTo(4));
        }
        [Test] public void RuntimeConfigurationAndClaimTimeoutDoNotRefreshOriginalGrace()
        {
            var tracker = new RetainedSessionTracker(15); var session = Register(tracker, out var token);
            tracker.Disconnect(session, 1, 1, true, false, 12);
            Assert.That(session.GraceDeadline, Is.EqualTo(13)); Resume(tracker, session, token, 2);
            Assert.That(session.ClaimDeadline, Is.EqualTo(7));
            Assert.That(Resume(tracker, session, token, 7), Is.EqualTo(ReconnectRejectedReason.BaselineTimeout));
            tracker.Disconnect(session, 2, 7, true, false);
            Assert.That(session.GraceDeadline, Is.EqualTo(13));
        }
        [Test] public void AckWithoutPreparedSnapshotAndForeignRecordsCannotUnlockInput()
        {
            var tracker = new RetainedSessionTracker(15); var session = Register(tracker, out var token);
            tracker.Disconnect(session, 1, 1, true, false); Resume(tracker, session, token);
            Assert.That(tracker.Acknowledge(session, 2, 2, null, null, 0, 2), Is.False);
            var other = new RetainedSessionTracker(15);
            Assert.That(other.PrepareSnapshot(session, 2, Guid.NewGuid().ToString("N"), "round", 1, 2), Is.False);
            Assert.That(session.CanAcceptInput(2, 2), Is.False);
        }
        [Test] public void CountdownCountsRetainedSpawnUntilItsExclusiveDeadline()
        {
            var session = new MatchSessionRuntime("round", new GameplayConfiguration(countdownDurationSeconds: 3));
            session.AddParticipant("A", 1, 0, 0); session.AddParticipant("B", 2, 1, 0); session.LockRoster(0);
            session.BindSpawn(1, 0); session.BindSpawn(2, 0); session.Tick(0);
            session.RetainConnection(2, 1, 3);
            session.Tick(2.999); Assert.That(session.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
            session.Tick(3); Assert.That(session.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(session.Match.State, Is.EqualTo(OnlineMatchState.Aborted));
        }
        [Test] public void RebindPreservesCooldownAndHpWithoutGivingFreshLifeOrProtection()
        {
            var session = Match(); var participant = session.ByConnection(2);
            session.AssignPlayerSession(2, "session-B", 1);
            session.TryDamage("B", 1, 1, 1); session.TryAttack("B", 1, 1);
            var deadline = participant.Character.NextShotAtSeconds; var protection = participant.Character.ProtectionUntilSeconds;
            session.RetainConnection(2, 1); session.RebindConnection("B", 3, 2, 1.1); session.CommitBinding("B", 2, 1.1);
            Assert.That(participant.Character.Health, Is.EqualTo(9)); Assert.That(participant.LifeId, Is.EqualTo(1));
            Assert.That(participant.Character.NextShotAtSeconds, Is.EqualTo(deadline));
            Assert.That(participant.Character.ProtectionUntilSeconds, Is.EqualTo(protection));
            Assert.That(session.TryAttack("B", 1, 1.1), Is.False);
        }
        [Test] public void WrongBindingAndUnackedShotCannotPoisonSequenceWatermark()
        {
            var gate = new ShotRequestGate();
            Assert.That(gate.Process(1, 1, ulong.MaxValue, 2, 2, 2, 1, true), Is.EqualTo(ShotRejection.WrongBinding));
            Assert.That(gate.Process(1, 1, 99, 2, 2, 2, 2, false), Is.EqualTo(ShotRejection.WrongBinding));
            Assert.That(gate.Process(1, 1, 1, 2, 2, 2, 2, true), Is.EqualTo(ShotRejection.None));
            Assert.That(gate.Process(1, 1, 1, 2, 2, 3, 3, true), Is.EqualTo(ShotRejection.None));
        }
        [Test] public void RetainedBodyKeepsLifeHpScoresAndRemainsDamageableButCannotRespawnUntilAck()
        {
            var session = Match(); var victim = session.ByParticipant("B"); var life = victim.LifeId;
            session.AssignPlayerSession(2, "player-session", 1);
            Assert.That(session.RetainConnection(2, 1), Is.True);
            Assert.That(victim.LifeId, Is.EqualTo(life)); Assert.That(victim.IsSpawned, Is.True);
            Assert.That(session.CanAct(victim, 1), Is.False); Assert.That(session.CanReceiveDamage(victim, 1), Is.True);
            Assert.That(session.TryDamage("B", life, 10, 1, "A", 1), Is.True);
            Assert.That(victim.Deaths, Is.EqualTo(1)); Assert.That(session.ByParticipant("A").Kills, Is.EqualTo(1));
            Assert.That(session.TryRespawn("B", life, 4, true), Is.False);
            Assert.That(session.RebindConnection("B", 3, 2, 4), Is.True);
            Assert.That(session.TryRespawn("B", life, 4, true), Is.False);
            Assert.That(session.CommitBinding("B", 2, 4), Is.True);
            Assert.That(session.TryRespawn("B", life, 4, true), Is.True);
            Assert.That(victim.Character.Health, Is.EqualTo(10)); Assert.That(victim.LifeId, Is.EqualTo(life + 1));
        }
        private static MatchSessionRuntime Match()
        {
            var session = new MatchSessionRuntime("round", new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1,
                countdownDurationSeconds: 0, matchDurationSeconds: 60, respawnDelaySeconds: 2, spawnProtectionSeconds: .01));
            session.AddParticipant("A", 1, 0, 0); session.AddParticipant("B", 2, 1, 0); session.LockRoster(0);
            session.BindSpawn(1, 0); session.BindSpawn(2, 0); session.Tick(0); return session;
        }
    }
}
