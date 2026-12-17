using System;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class TicketAdmissionDomainTests
    {
        [Test]
        public void DedicatedGuestPolicy_IsDeniedByDefault_AndExplicitlyConfigured()
        {
            Assert.That(DedicatedServerOptions.Read(new[] { "--dedicated-server" }).Enabled, Is.True);
            Assert.Throws<System.ArgumentException>(() => DedicatedServerOptions.Read(new[] { "--dedicated-server", "--allow-guest" }));
            Assert.That(DedicatedServerOptions.Read(new[] { "--dedicated-server" }, name => name == "SMALLARENA_ALLOW_GUEST" ? "1" : null).Enabled, Is.True);
            Assert.Throws<System.ArgumentException>(() => DedicatedServerOptions.Read(new[] { "--dedicated-server", "--allow-guest", "false" }, name => name == "SMALLARENA_ALLOW_GUEST" ? "true" : null));
            Assert.Throws<ArgumentException>(() => DedicatedServerOptions.Read(new[] { "--dedicated-server", "--allow-guest", "invalid" }));
        }
        [Test]
        public void DuplicateUserPolicy_AllowsDistinctUsersAndAnonymousGuestSlots()
        {
            var users = new[] { "user-a", null, null };
            Assert.That(TicketAdmissionPolicy.IsDuplicateUser("user-a", users), Is.True);
            Assert.That(TicketAdmissionPolicy.IsDuplicateUser("user-b", users), Is.False);
            Assert.That(TicketAdmissionPolicy.IsDuplicateUser(null, users), Is.False);
        }
        [Test]
        public void VerifiedIdentity_RejectsMalformedBackendClaims()
        {
            var identity = new VerifiedPlayerIdentity(new string('a', 43), "player_1", "Verified Player", new string('b', 43));
            Assert.That(identity.DisplayName, Is.EqualTo("Verified Player"));
            Assert.Throws<ArgumentException>(() => new VerifiedPlayerIdentity("", "player_1", "Verified Player", new string('b', 43)));
            Assert.Throws<ArgumentException>(() => new VerifiedPlayerIdentity(new string('a', 43), "player_1", "Bad\nName", new string('b', 43)));
        }
        [Test]
        public void Reconnect_RequiresOriginalVerifiedUser_AndStillRequiresProofAndBaselineAck()
        {
            var tracker = new RetainedSessionTracker(15);
            var room = Guid.NewGuid().ToString("N");
            var record = tracker.Register("ABC234", room, 1, out var token, "user-a");
            Assert.That(tracker.Disconnect(record, 1, 1, true, false), Is.True);
            var generation = record.BindingGeneration;
            Assert.That(tracker.BeginResume("ABC234", room, record.PlayerSessionId, token, Guid.NewGuid().ToString("N"), 2, 2, out _, "user-b"), Is.EqualTo(ReconnectRejectedReason.InvalidToken));
            Assert.That(record.BindingGeneration, Is.EqualTo(generation));
            Assert.That(tracker.BeginResume("ABC234", room, record.PlayerSessionId, ReconnectTokenGenerator.Generate(), Guid.NewGuid().ToString("N"), 2, 2, out _, "user-a"), Is.EqualTo(ReconnectRejectedReason.InvalidToken));
            Assert.That(tracker.BeginResume("ABC234", room, record.PlayerSessionId, token, Guid.NewGuid().ToString("N"), 2, 2, out _, "user-a"), Is.EqualTo(ReconnectRejectedReason.None));
            Assert.That(record.BindingGeneration, Is.EqualTo(generation + 1));
            Assert.That(record.CanAcceptInput(2, record.BindingGeneration), Is.False);
            var snapshot = Guid.NewGuid().ToString("N");
            Assert.That(tracker.PrepareSnapshot(record, 2, snapshot, "match", 1, 2), Is.True);
            Assert.That(tracker.Acknowledge(record, 2, record.BindingGeneration, snapshot, "match", 1, 2), Is.True);
            Assert.That(record.CanAcceptInput(2, record.BindingGeneration), Is.True);
            Assert.That(record.CanAcceptInput(1, generation), Is.False);
        }
    }
}
