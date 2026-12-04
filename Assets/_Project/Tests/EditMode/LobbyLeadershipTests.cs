using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class LobbyLeadershipTests
    {
        [Test]
        public void OwnerKeys_AreUniqueOpaqueTokens_AndVerifierIsSha256()
        {
            var keys = new HashSet<string>();
            for (var i = 0; i < 64; i++)
            {
                var key = RoomOwnerKeyValidator.Generate();
                Assert.That(key.Length, Is.EqualTo(43));
                Assert.That(keys.Add(key), Is.True);
                Assert.That(RoomOwnerKeyValidator.ComputeVerifier(key).Length, Is.EqualTo(32));
                using (var sha = SHA256.Create())
                    CollectionAssert.AreEqual(sha.ComputeHash(Encoding.UTF8.GetBytes(key)), RoomOwnerKeyValidator.ComputeVerifier(key));
            }
        }
        [Test]
        public void ConcurrentOwnerClaims_GrantExactlyOneSession()
        {
            var room = Guid.NewGuid().ToString("N"); var key = RoomOwnerKeyValidator.Generate();
            var validator = new RoomOwnerKeyValidator(room, RoomOwnerKeyValidator.ComputeVerifier(key), 0);
            var accepted = 0;
            Parallel.For(0, 40, _ =>
            {
                if (validator.TryClaim(room, key, Guid.NewGuid().ToString("N"), 1)) Interlocked.Increment(ref accepted);
            });
            Assert.That(accepted, Is.EqualTo(1));
        }
        [Test]
        public void InvalidOwnerLeaseOrKey_IsRejectedBeforeAdmission()
        {
            var room = Guid.NewGuid().ToString("N"); var verifier = RoomOwnerKeyValidator.ComputeVerifier(RoomOwnerKeyValidator.Generate());
            Assert.Throws<ArgumentException>(() => new RoomOwnerKeyValidator(room, verifier, 0, 61));
            Assert.Throws<ArgumentException>(() => new RoomOwnerKeyValidator(room, new byte[31], 0));
            Assert.Throws<ArgumentException>(() => RoomOwnerKeyValidator.ComputeVerifier("not-a-key"));
        }
        [Test]
        public void OwnerProof_IsRoomScoped_ExpiresAtDeadline_AndClaimsOnlyOnce()
        {
            var key = RoomOwnerKeyValidator.Generate(); var room = Guid.NewGuid().ToString("N");
            var verifier = RoomOwnerKeyValidator.ComputeVerifier(key);
            var validator = new RoomOwnerKeyValidator(room, verifier, 10);
            verifier[0] ^= 1; // The installed verifier must not alias mutable allocator memory.
            Assert.That(validator.Verify(room, RoomOwnerKeyValidator.Generate(), 11), Is.False);
            Assert.That(validator.Verify(Guid.NewGuid().ToString("N"), key, 11), Is.False);
            Assert.That(validator.Verify(room, null, 11), Is.False);
            Assert.That(validator.Verify(room, key, 69.999), Is.True);
            Assert.That(validator.Verify(room, key, 70), Is.False);
            validator = new RoomOwnerKeyValidator(room, RoomOwnerKeyValidator.ComputeVerifier(key), 10);
            var session = Guid.NewGuid().ToString("N");
            Assert.That(validator.TryClaim(room, key, session, 69.999), Is.True);
            Assert.That(validator.TryClaim(room, key, Guid.NewGuid().ToString("N"), 69.999), Is.False);
            Assert.That(validator.ClaimedPlayerSessionId, Is.EqualTo(session));
        }
        [Test]
        public void LeaderRemoval_UsesJoinOrder_NotReusedOrLowerConnectionId()
        {
            var room = new RoomLeadershipState(); room.Add(20); room.Add(10); room.Add(1);
            Assert.That(room.LeaderConnectionId, Is.EqualTo(20));
            room.Remove(20); Assert.That(room.LeaderConnectionId, Is.EqualTo(10));
            room.Remove(10); room.Add(0); Assert.That(room.LeaderConnectionId, Is.EqualTo(1));
        }
        [Test]
        public void GraceAndBaselineAck_TransferLeadership_WithoutReconnectPreemption()
        {
            var room = new RoomLeadershipState(); room.Add(1); room.Add(2); room.Add(3);
            room.SetEligible(1, false);
            Assert.That(room.LeaderConnectionId, Is.EqualTo(2));
            var revision = room.Revision;
            Assert.That(room.Rebind(1, 9), Is.True);
            room.SetEligible(9, true);
            Assert.That(room.LeaderConnectionId, Is.EqualTo(2));
            Assert.That(room.Revision, Is.EqualTo(revision));
            room.Remove(2); Assert.That(room.LeaderConnectionId, Is.EqualTo(9), "Original join ordinal survives rebind.");
            room.SetEligible(9, false); room.SetEligible(3, false);
            Assert.That(room.LeaderConnectionId, Is.Null);
            room.Remove(9); // Expiring grace cannot accidentally grant a disconnected peer leadership.
            room.SetEligible(3, true); Assert.That(room.LeaderConnectionId, Is.EqualTo(3));
        }
        [TestCase(0, 0, false, true)]
        [TestCase(1, 0, false, false)]
        [TestCase(0, 1, false, false)]
        [TestCase(1, 1, false, false)]
        [TestCase(0, 0, true, false)]
        public void EmptyReset_RequiresNoMembersSessionsOrPendingAllocation(int active, int retained, bool lease, bool expected)
            => Assert.That(RoomLeadershipState.CanReset(active, retained, lease), Is.EqualTo(expected));
    }
}
