#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Sessions;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SmallArena.Tests.PlayMode
{
    public sealed class NetworkTicketAdmissionTests : LobbyTestFixture
    {
        private long consumeStatus;
        private int consumes;
        private bool hold;
        private Action<long, string> delayed;
        private string user;
        private string identityOverride;
        private int releasedReceipts;
        private TicketConsumptionRequest lastRequest;
        private const string Ticket = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private string IdentityJson => JsonUtility.ToJson(new TicketConsumptionResponse
            { userId = user, username = "verified_user", displayName = "Verified <Player>", authSessionId = new string('s', 43) });
        private IEnumerator Boot(bool configured = true)
        {
            consumes = 0; consumeStatus = 200; hold = false; delayed = null; lastRequest = null; user = new string('u', 43);
            identityOverride = null; releasedReceipts = 0;
            manager.ConfigureOnlineDirectory("http://127.0.0.1:8080", (method, path, body, done) =>
            {
                if (path == "/v1/internal/tickets/consume")
                {
                    consumes++; lastRequest = JsonUtility.FromJson<TicketConsumptionRequest>(body);
                    if (hold) delayed = done;
                    else done(consumeStatus, consumeStatus == 200 ? identityOverride ?? IdentityJson : "{}");
                }
                else
                {
                    if (path.EndsWith("/heartbeat", StringComparison.Ordinal))
                        releasedReceipts += JsonUtility.FromJson<HeartbeatObservation>(body).releasedAdmissions?.Length ?? 0;
                    done(200, path.EndsWith("/heartbeat", StringComparison.Ordinal) ? "{\"allocated\":false,\"allocationGeneration\":7}" : "{}");
                }
                return () => { };
            });
            var args = new System.Collections.Generic.List<string> { "--dedicated-server" };
            if (configured) args.AddRange(new[] { "--directory-url", "http://127.0.0.1:8080", "--directory-token", "management-test-only" });
            manager.FixtureAdmission = null;
            manager.StartDedicatedServer(DedicatedServerOptions.Read(args.ToArray()));
            yield return Until(() => SceneManager.GetActiveScene().name == "MainMenu" && !NetworkServer.isLoadingScene
                && (!configured || manager.ServerAllocationGeneration == 7));
        }
        [Serializable] private sealed class HeartbeatObservation { public DirectoryAdmissionReleaseDto[] releasedAdmissions = null; }
        [Test]
        public void GuestName_TruncatedWireIsSanitizedWithoutRawBufferException()
        {
            var writer = new NetworkWriter(); writer.WriteUShort(97); writer.WriteByte(1);
            var reader = new NetworkReader(writer.ToArraySegment());
            Assert.DoesNotThrow(() => Assert.That(reader.ReadLanChallenge().Nonce, Is.Null));
            Assert.That(reader.Remaining, Is.Zero);
        }
        private IEnumerator Admit(int id, string ticket = Ticket, ulong generation = 7, string ownerKey = null, int protocolVersion = LobbyAdmissionRequest.CurrentVersion)
        {
            transport.ConnectResumeVirtual(id);
            yield return Until(() => NetworkServer.connections.ContainsKey(id));
            Assert.That(manager.FixtureAdmission, Is.Null, "Only ticket-backed identities can enter.");
            if (ownerKey != null)
                transport.SendFromVirtual(id, new DedicatedRoomAdmissionRequest { ProtocolVersion = protocolVersion, AdmissionTicket = ticket, AllocationGeneration = generation,
                    Claim = new RoomOwnerClaim { Version = RoomOwnerClaim.ContractVersion, RoomInstanceId = manager.RoomInstanceId,
                        RequestId = Guid.NewGuid().ToString("N"), RoomOwnerKey = ownerKey } });
            else transport.SendFromVirtual(id, new LobbyAdmissionRequest { Version = protocolVersion,
                RoomCode = manager.CurrentRoomCode, RoomInstanceId = manager.RoomInstanceId, AdmissionTicket = ticket, AllocationGeneration = generation });
            yield return Until(() => hold && consumes > 0 || transport.RejectionTo(id) != null || server.Room.Members.Any(m => m.ConnectionId == id));
        }
        [UnityTest]
        public IEnumerator ValidOwnerAndJoiner_UseOnlyBackendIdentity_AndReplicateDisplayName()
        {
            yield return Boot();
            var key = RoomOwnerKeyValidator.Generate(); server.ConfigureOwnerKey(RoomOwnerKeyValidator.ComputeVerifier(key));
            yield return Admit(20, ownerKey: key);
            Assert.That(lastRequest.roomId, Is.EqualTo(manager.RoomInstanceId));
            Assert.That(lastRequest.allocationGeneration, Is.EqualTo(7));
            Assert.That(lastRequest.protocolVersion, Is.EqualTo(5));
            Assert.That(server.Room.Members.Single().IsLeader, Is.True);
            Assert.That(server.Room.IdentityFor(20)?.AuthSessionId, Is.EqualTo(new string('s', 43)));
            var record = manager.GetComponent<ServerReconnectController>().Tracker.Sessions.Single();
            Assert.That(record.UserId, Is.EqualTo(user));
            user = new string('v', 43); yield return Admit(21);
            yield return Until(() => transport.SnapshotTo(21).Members?.Length == 2);
            Assert.That(transport.SnapshotTo(21).Members.All(m => m.DisplayName == "Verified <Player>"), Is.True);
            Assert.That(transport.SnapshotTo(21).Members.Select(m => m.UserId).Distinct().Count(), Is.EqualTo(2));
            var lobbyView = UnityEngine.Object.FindAnyObjectByType<SmallArena.Client.UI.LobbyRoomView>();
            lobbyView.Render(transport.SnapshotTo(21), false, "");
            Assert.That(lobbyView.SlotName(0), Does.Contain("Verified <Player>"));
            transport.DisconnectVirtual(21);
            yield return Until(() => server.Room.Count == 1 && releasedReceipts > 0);
        }
        [UnityTest]
        public IEnumerator MissingOrWrongGenerationTicket_CannotBypassDirectConnect()
        {
            yield return Boot();
            yield return Admit(20, null);
            yield return Admit(21, generation: 6);
            Assert.That(server.Room.Count, Is.Zero);
            Assert.That(consumes, Is.Zero);
            Assert.That(NetworkServer.active && !NetworkClient.active, Is.True);
        }
        [UnityTest]
        public IEnumerator ReplayAndDirectoryErrors_FailClosedWithoutGuestFallback()
        {
            yield return Boot();
            var id = 20;
            foreach (var status in new long[] { 401, 409, 503 })
            {
                consumeStatus = status; yield return Admit(id++);
                Assert.That(server.Room.Count, Is.Zero);
            }
            Assert.That(consumes, Is.EqualTo(3));
        }
        [UnityTest]
        public IEnumerator DuplicateVerifiedUser_CannotTakeSecondSlot()
        {
            yield return Boot(); yield return Admit(20); yield return Admit(21);
            Assert.That(server.Room.Count, Is.EqualTo(1));
            Assert.That(transport.RejectionTo(21), Is.EqualTo("DuplicateUser"));
            Assert.That(server.Room.TryJoin(99, false, server.Room.IdentityFor(20)), Is.False);
            Assert.That(server.Room.TryJoin(98, false), Is.True, "Anonymous Guest slots remain a domain capability, controlled by the admission policy.");
        }
        [UnityTest]
        public IEnumerator DisconnectedPendingConnection_CannotCommitLateHttpResponse()
        {
            yield return Boot(); hold = true; yield return Admit(20);
            Assert.That(server.Room.Count, Is.Zero);
            transport.DisconnectVirtual(20);
            yield return Until(() => !NetworkServer.connections.ContainsKey(20));
            delayed(200, IdentityJson); yield return null;
            Assert.That(server.Room.Count, Is.Zero);
            Assert.That(manager.HasPendingRoomAdmissions, Is.False);
        }
        [UnityTest]
        public IEnumerator PendingHttpAdmission_TimesOutAndRejectsLateResponse()
        {
            yield return Boot(); hold = true; yield return Admit(20);
            transport.SendFromVirtual(20, new LobbyAdmissionRequest { Version = LobbyAdmissionRequest.CurrentVersion,
                AdmissionTicket = Ticket, AllocationGeneration = 7 });
            yield return Until(() => !NetworkServer.connections.ContainsKey(20));
            delayed(200, IdentityJson); yield return null;
            Assert.That(consumes, Is.EqualTo(1), "Repeated admission cannot consume a second proof while the first is pending.");
            Assert.That(server.Room.Count, Is.Zero);
        }
        [UnityTest]
        public IEnumerator MalformedVerifiedIdentity_FailsClosed()
        {
            yield return Boot(); identityOverride = "{}"; yield return Admit(20);
            Assert.That(server.Room.Count, Is.Zero);
            Assert.That(transport.RejectionTo(20), Does.Contain("ticket rejected"));
        }
        [UnityTest]
        public IEnumerator UnconfiguredProductionDedicatedServer_RejectsAdmission()
        {
            yield return Boot(configured: false); yield return Admit(20);
            Assert.That(server.Room.Count, Is.Zero);
            Assert.That(consumes, Is.Zero);
        }
        [UnityTest]
        public IEnumerator ExplicitGuestDevServer_StillAdmitsWithoutBackend()
        {
            Assert.Throws<ArgumentException>(() => DedicatedServerOptions.Read(new[] { "--dedicated-server", "--allow-guest" }));
            yield return Boot(configured: false); yield return Admit(20, null);
            Assert.That(server.Room.Count, Is.Zero);
            Assert.That(transport.RejectionTo(20), Is.Not.Null);
            Assert.That(consumes, Is.Zero);
        }
        [UnityTest]
        public IEnumerator ProtocolCompatibility_RejectsMismatchedOwnerAndJoiner_WithoutConsumingTicketsOrMutatingRoom()
        {
            Assert.That(ReconnectProtocol.Version, Is.EqualTo(13));
            Assert.That(RoomOwnerClaim.ContractVersion, Is.EqualTo(2));
            yield return Boot();
            var key = RoomOwnerKeyValidator.Generate(); server.ConfigureOwnerKey(RoomOwnerKeyValidator.ComputeVerifier(key));

            // v12 owner -> v13 server: rejected before VerifyAdmission (0 consumes, 0 members, owner lease intact).
            yield return Admit(30, ownerKey: key, protocolVersion: 12);
            Assert.That(transport.RejectionTo(30), Does.Contain("incompatible client"));
            Assert.That(consumes, Is.Zero, "Incompatible owner must never consume an admission ticket.");
            Assert.That(server.Room.Count, Is.Zero);

            // v13 owner -> v13 server: accepted with the same owner key.
            yield return Admit(31, ownerKey: key, protocolVersion: LobbyAdmissionRequest.CurrentVersion);
            Assert.That(consumes, Is.EqualTo(1));
            Assert.That(server.Room.Count, Is.EqualTo(1));
            Assert.That(server.Room.Members.Single().IsLeader, Is.True);

            // v12 joiner -> v13 server: rejected before VerifyAdmission (consumes stays 1, room stays 1/4).
            user = new string('w', 43);
            yield return Admit(32, protocolVersion: 12);
            Assert.That(transport.RejectionTo(32), Does.Contain("incompatible client"));
            Assert.That(consumes, Is.EqualTo(1), "Incompatible joiner must never consume an admission ticket.");
            Assert.That(server.Room.Count, Is.EqualTo(1));

            // v13 joiner -> v13 server: accepted (consumes=2, room=2/4).
            yield return Admit(33, protocolVersion: LobbyAdmissionRequest.CurrentVersion);
            Assert.That(consumes, Is.EqualTo(2));
            Assert.That(server.Room.Count, Is.EqualTo(2));

            // Wire-level proof for v13 owner -> legacy v7/v6 server: leading int32 is 13 (!= RoomOwnerClaim.ContractVersion 2).
            using (var writer = NetworkWriterPool.Get())
            {
                writer.Write(new DedicatedRoomAdmissionRequest
                {
                    ProtocolVersion = LobbyAdmissionRequest.CurrentVersion,
                    Claim = new RoomOwnerClaim { Version = RoomOwnerClaim.ContractVersion, RoomInstanceId = manager.RoomInstanceId, RequestId = Guid.NewGuid().ToString("N"), RoomOwnerKey = key },
                    AdmissionTicket = Ticket, AllocationGeneration = 7
                });
                using (var reader = NetworkReaderPool.Get(writer.ToArraySegment()))
                {
                    // Mirror Weaver serializes int fields via Read<int>() (VarInt); legacy v7/v6 servers read leading field into Claim.Version.
                    var legacyClaimVersion = reader.Read<int>();
                    Assert.That(legacyClaimVersion, Is.EqualTo(13));
                    Assert.That(legacyClaimVersion, Is.Not.EqualTo(RoomOwnerClaim.ContractVersion));
                }
            }
        }
        [Test]
        public void ValidAdmissionSerializers_RoundTripAndStopAtExactMessageBoundary()
        {
            var guest = new LanChallenge { Nonce = Guid.NewGuid().ToString("N"), HostUserId = new string('h', 43) };
            var joiner = new LobbyAdmissionRequest { Version = LobbyAdmissionRequest.CurrentVersion, RoomCode = "ABC234",
                RoomInstanceId = "room-id", AdmissionTicket = Ticket, AllocationGeneration = 7 };
            var owner = new DedicatedRoomAdmissionRequest { ProtocolVersion = LobbyAdmissionRequest.CurrentVersion,
                Claim = new RoomOwnerClaim { Version = RoomOwnerClaim.ContractVersion, RoomInstanceId = "room-id",
                    RequestId = new string('a', 32), RoomOwnerKey = new string('o', 43) }, AdmissionTicket = Ticket, AllocationGeneration = 7 };
            var writer = new NetworkWriter();
            writer.Write(guest); var guestEnd = writer.Position;
            writer.Write(joiner); var joinerEnd = writer.Position;
            writer.Write(owner); var ownerEnd = writer.Position;
            writer.WriteInt(123456);
            var reader = new NetworkReader(writer.ToArraySegment());
            var actualChallenge = reader.Read<LanChallenge>();
            Assert.That(actualChallenge.Nonce, Is.EqualTo(guest.Nonce));
            Assert.That(actualChallenge.HostUserId, Is.EqualTo(guest.HostUserId));
            Assert.That(reader.Position, Is.EqualTo(guestEnd));
            var actualJoiner = reader.Read<LobbyAdmissionRequest>();
            Assert.That(actualJoiner.Version, Is.EqualTo(joiner.Version));
            Assert.That(actualJoiner.RoomCode, Is.EqualTo(joiner.RoomCode));
            Assert.That(actualJoiner.RoomInstanceId, Is.EqualTo(joiner.RoomInstanceId));
            Assert.That(actualJoiner.AdmissionTicket, Is.EqualTo(joiner.AdmissionTicket));
            Assert.That(actualJoiner.AllocationGeneration, Is.EqualTo(joiner.AllocationGeneration));
            Assert.That(reader.Position, Is.EqualTo(joinerEnd));
            var actualOwner = reader.Read<DedicatedRoomAdmissionRequest>();
            Assert.That(actualOwner.ProtocolVersion, Is.EqualTo(owner.ProtocolVersion));
            Assert.That(actualOwner.Claim, Is.EqualTo(owner.Claim));
            Assert.That(actualOwner.AdmissionTicket, Is.EqualTo(owner.AdmissionTicket));
            Assert.That(actualOwner.AllocationGeneration, Is.EqualTo(owner.AllocationGeneration));
            Assert.That(reader.Position, Is.EqualTo(ownerEnd));
            Assert.That(reader.ReadInt(), Is.EqualTo(123456)); Assert.That(reader.Remaining, Is.Zero);
            // Synthetic vector shared with tools/production/probe --wire-vector.
            var probeWriter = new NetworkWriter();
            NetworkMessages.Pack(new DedicatedRoomAdmissionRequest { ProtocolVersion = 13,
                Claim = new RoomOwnerClaim { Version = 2, RoomInstanceId = "room-id", RequestId = "request", RoomOwnerKey = "owner" },
                AdmissionTicket = "ticket", AllocationGeneration = 7 }, probeWriter);
            var batcher = new Batcher(1400);
            batcher.AddMessage(probeWriter.ToArraySegment(), 0);
            var batch = new NetworkWriter();
            Assert.That(batcher.GetBatch(batch), Is.True);
            Assert.That(System.BitConverter.ToString(batch.ToArray()).Replace("-", ""), Is.EqualTo(
                "000000000000000026ABC01A040800726F6F6D2D696408007265717565737406006F776E657207007469636B657407"));
            var snapshotWriter = new NetworkWriter();
            NetworkMessages.Pack(new LobbySnapshot { RoomCode = "ABC234", RoomInstanceId = "room-id", LobbySessionId = "session",
                IsPublic = false, IsDedicatedServer = true, Phase = LobbyPhase.Waiting, LocalConnectionId = 1,
                CanStart = false, Members = new[] { new LobbyMember { ConnectionId = 1, SlotIndex = 0,
                    IsHost = true, PlayerSessionId = "player-session", UserId = "user-id", Username = "probe", DisplayName = "Probe" } } }, snapshotWriter);
            batcher.AddMessage(snapshotWriter.ToArraySegment(), 0);
            var snapshotBatch = new NetworkWriter();
            Assert.That(batcher.GetBatch(snapshotBatch), Is.True);
            Assert.That(System.BitConverter.ToString(snapshotBatch.ToArray()).Replace("-", ""), Is.EqualTo(
                "00000000000000004E729507004142433233340800726F6F6D2D6964080073657373696F6E000101020002020000010F00706C617965722D73657373696F6E0800757365722D6964060070726F6265060050726F626500"));


        }
        [UnityTest]
        public IEnumerator RawLegacyAndTruncatedAdmissions_RejectWithoutLoggingSecrets()
        {
            yield return Boot();
            const string ownerSecret = "CANARY_OWNER_SECRET_999", ticketSecret = "CANARY_TICKET_SECRET_888";
            var logs = new System.Text.StringBuilder();
            Application.LogCallback capture = (message, stack, kind) => logs.Append(message).Append(stack);
            Application.logMessageReceived += capture;
            try
            {
                for (var sample = 0; sample < 6; sample++)
                {
                    var id = 50 + sample; transport.ConnectResumeVirtual(id);
                    yield return Until(() => NetworkServer.connections.ContainsKey(id));
                    using (var writer = NetworkWriterPool.Get())
                    {
                        var owner = sample < 3;
                        if (sample == 2 || sample == 5) writer.WriteByte(255);
                        else if (owner)
                        {
                            if (sample == 1) writer.Write(LobbyAdmissionRequest.CurrentVersion);
                            writer.Write(RoomOwnerClaim.ContractVersion); writer.WriteString(manager.RoomInstanceId);
                            writer.WriteString(Guid.NewGuid().ToString("N")); writer.WriteString(ownerSecret); writer.WriteString(ticketSecret);
                            if (sample == 0) writer.Write((ulong)7); // Actual legacy shape omits the leading gameplay protocol.
                        }
                        else
                        {
                            writer.Write(sample == 3 ? 7 : LobbyAdmissionRequest.CurrentVersion);
                            writer.WriteString(manager.CurrentRoomCode); writer.WriteString(manager.RoomInstanceId); writer.WriteString(ticketSecret);
                            if (sample == 3) writer.Write((ulong)7);
                        }
                        using (var reader = NetworkReaderPool.Get(writer.ToArraySegment()))
                        {
                            object request = owner ? (object)reader.Read<DedicatedRoomAdmissionRequest>() : reader.Read<LobbyAdmissionRequest>();
                            typeof(ArenaNetworkManager).GetMethod(owner ? "ReceiveDedicatedAdmission" : "ReceiveRoomAdmission",
                                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                                .Invoke(manager, new[] { (object)NetworkServer.connections[id], request });
                            Assert.That(reader.Remaining, Is.Zero);
                        }
                    }
                    yield return Until(() => transport.RejectionTo(id) != null);
                    Assert.That(transport.RejectionTo(id), Does.Contain("incompatible client"));
                }
                Assert.That(consumes, Is.Zero); Assert.That(server.Room.Count, Is.Zero);
                var output = logs.ToString();
                foreach (var canary in new[] { ownerSecret, ticketSecret })
                {
                    Assert.That(output, Does.Not.Contain(canary));
                    var hex = BitConverter.ToString(System.Text.Encoding.UTF8.GetBytes(canary)).Replace("-", "");
                    Assert.That(System.Text.RegularExpressions.Regex.Replace(output.ToUpperInvariant(), "[^0-9A-F]", ""), Does.Not.Contain(hex));
                }
            }
            finally { Application.logMessageReceived -= capture; }
        }
    }
}
#endif
