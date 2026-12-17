#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Domain;
using SmallArena.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M5_4E_SecurityAcceptanceTests : LobbyTestFixture
    {
        [Test]
        public void HttpAdapters_RejectInsecureUrlsBeforeAnyRequest()
        {
            var requests = 0;
            DirectoryExchange exchange = (method,path,body,done) => { requests++; return () => { }; };
            foreach (var url in new[] { "http://203.0.113.10:18080", "http://api.smallarena.example.com", "https://user:pass@host" })
            {
                Assert.Throws<ArgumentException>(() => new AuthDirectoryClient(url,new ClientAuthSessionStore()));
                Assert.Throws<ArgumentException>(() => new HttpRoomDirectoryService(url,exchange:exchange));
                Assert.Throws<ArgumentException>(() => manager.ConfigureOnlineDirectory(url,exchange));
            }
            Assert.That(requests, Is.Zero); Assert.That(NetworkServer.active, Is.False);
        }
        [UnityTest]
        public IEnumerator DedicatedAdmission_RejectsMissingReplayAndExpiredProof_AndOnlyBindsVerifiedClaims()
        {
            var consumed = new HashSet<string>(); var calls = 0;
            manager.ConfigureOnlineDirectory("https://api.smallarena.example.com",(method,path,body,done) =>
            {
                if (path == "/v1/internal/tickets/consume")
                {
                    calls++; var request = JsonUtility.FromJson<TicketConsumptionRequest>(body);
                    var valid = request.ticket == new string('t',43) && request.roomId == manager.RoomInstanceId
                        && request.allocationGeneration == 7 && consumed.Add(request.ticket);
                    done(valid ? 200 : 401, valid ? JsonUtility.ToJson(new TicketConsumptionResponse { userId=new string('u',43), username="verified_user", displayName="Backend Verified", authSessionId=new string('s',43) }) : "{}");
                }
                else done(200,path.EndsWith("/heartbeat",StringComparison.Ordinal) ? "{\"allocated\":false,\"allocationGeneration\":7}" : "{}");
                return () => { };
            });
            manager.FixtureAdmission = null;
            manager.StartDedicatedServer(DedicatedServerOptions.Read(new[] { "--dedicated-server", "--directory-url", "https://api.smallarena.example.com", "--directory-token", "fixture-management-only" }));
            yield return Until(() => SceneManager.GetActiveScene().name == "MainMenu" && !NetworkServer.isLoadingScene && manager.ServerAllocationGeneration == 7);
            Assert.That(manager.FixtureAdmission, Is.Null);
            for (var i=0;i<4;i++)
            {
                var id=20+i; transport.ConnectResumeVirtual(id); yield return Until(() => NetworkServer.connections.ContainsKey(id));
                transport.SendFromVirtual(id,new LobbyAdmissionRequest { Version=LobbyAdmissionRequest.CurrentVersion,
                    RoomCode=manager.CurrentRoomCode, RoomInstanceId=manager.RoomInstanceId,
                    AdmissionTicket=i==0 ? null : i==3 ? new string('e',43) : new string('t',43), AllocationGeneration=7 });
                yield return Until(() => transport.RejectionTo(id)!=null || server.Room.Members.Any(m=>m.ConnectionId==id));
                Assert.That(server.Room.Count, Is.EqualTo(i==0 ? 0 : 1));
            }
            var member=server.Room.Members.Single();
            Assert.That(member.DisplayName, Is.EqualTo("Backend Verified")); Assert.That(member.UserId, Is.EqualTo(new string('u',43)));
            Assert.That(calls, Is.EqualTo(3)); Assert.That(transport.RejectionTo(22), Is.Not.Null); Assert.That(transport.RejectionTo(23), Is.Not.Null);
            Assert.That(NetworkServer.active && !NetworkClient.active, Is.True);
        }
    }
}
#endif
