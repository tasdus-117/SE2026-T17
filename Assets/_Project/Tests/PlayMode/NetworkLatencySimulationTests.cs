#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Input;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Sessions;
using SmallArena.Server.Simulation;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    /// <summary>
    /// PlayMode latency simulation tests exercising Mirror.LatencySimulation wrapping real Mirror
    /// server + native client sessions across the RTT/jitter/loss matrix from docs/testing/test-plan.md.
    /// Convention: symmetric RTT = 2 * OneWayLatencyMs (client->server + server->client).
    /// </summary>
    public sealed class NetworkLatencySimulationTests : InputTestFixture
    {
        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<GameObject> suspended = new List<GameObject>();
        private ArenaNetworkManager manager;
        private M1LoopbackTransport loopback;
        private ServerMatchLifecycleController lifecycle;
        private NetworkIdentity ownerServer;
        private NetworkIdentity otherServer;
        private NetworkHealth ownerClient;
        private NetworkHealth otherClient;
        private NetworkShotIntentAdapter shotSink;
        private NetworkPlayerPresentationAdapter presentation;

        private GameObject Track(GameObject root) { created.Add(root); return root; }

        private static IEnumerator Until(Func<bool> predicate, double timeoutSeconds = 12d, string diagnostic = "Timed out waiting for impaired network delivery.")
        {
            var deadline = Time.realtimeSinceStartupAsDouble + timeoutSeconds;
            while (!predicate() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            Assert.That(predicate(), Is.True, diagnostic);
        }

        [UnityTearDown]
        public IEnumerator CleanupWorld()
        {
            if (manager != null)
            {
                manager.offlineScene = manager.onlineScene = "";
                if (NetworkClient.active) manager.StopClient();
                loopback?.Pump();
                if (NetworkServer.active) manager.StopServer();
                manager.ClearNetworkImpairment();
            }
            NetworkClient.Shutdown();
            foreach (var root in created) if (root != null) Object.Destroy(root);
            created.Clear();
            yield return null;
            NetworkManager.ResetStatics();
            Transport.active = null;
            foreach (var root in suspended) if (root != null) root.SetActive(true);
            suspended.Clear();
            manager = null;
            loopback = null;
            lifecycle = null;
            ownerServer = otherServer = null;
            ownerClient = otherClient = null;
            shotSink = null;
            presentation = null;
        }

        private IEnumerator StartImpairedArena(
            NetworkImpairmentOptions impairment,
            bool enableServerMovement,
            GameplayConfiguration rules = null)
        {
            foreach (var sceneRoot in SceneManager.GetActiveScene().GetRootGameObjects())
                if (sceneRoot.activeSelf && (sceneRoot.name == "Player" || sceneRoot.name == "_GameManager"
                    || sceneRoot.GetComponent<Canvas>() != null || sceneRoot.GetComponent<EventSystem>() != null))
                { suspended.Add(sceneRoot); sceneRoot.SetActive(false); }

            var floor = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            floor.layer = 6;
            floor.transform.position = new Vector3(1000f, -0.5f, 1000f);
            floor.transform.localScale = new Vector3(60f, 1f, 60f);

            var startA = Track(new GameObject("Latency start A"));
            startA.transform.position = new Vector3(997f, 1f, 997f);
            startA.AddComponent<NetworkStartPosition>();

            var startB = Track(new GameObject("Latency start B"));
            startB.transform.position = new Vector3(1003f, 1f, 1003f);
            startB.AddComponent<NetworkStartPosition>();

            var root = Track(new GameObject("Latency test manager"));
            root.SetActive(false);
            loopback = root.AddComponent<M1LoopbackTransport>();
            manager = root.AddComponent<ArenaNetworkManager>();
            manager.transport = loopback;
            manager.playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Characters/Player.prefab");
            manager.offlineScene = manager.onlineScene = "";
            manager.playerSpawnMethod = PlayerSpawnMethod.RoundRobin;
            manager.headlessStartMode = HeadlessStartOptions.DoNothing;
            root.SetActive(true);

            manager.ConfigureNetworkImpairment(impairment);
            if (impairment.IsEnabled)
            {
                Assert.That(manager.transport, Is.Not.SameAs(loopback));
                Assert.That(manager.transport, Is.InstanceOf<PortTransport>());
                Assert.That(manager.UnderlyingTransport, Is.SameAs(loopback));
            }
            else
            {
                Assert.That(manager.transport, Is.SameAs(loopback));
            }

            Physics.SyncTransforms();
            manager.StartServer();
            manager.StartClient();
            yield return Until(() => NetworkClient.localPlayer != null, 12d, "Local player did not spawn under latency simulation.");

            loopback.ConnectVirtual(2);
            loopback.SendFromVirtual(2, new ReadyMessage());
            loopback.SendFromVirtual(2, new AddPlayerMessage());
            yield return Until(() => NetworkClient.spawned.Count == 2 && NetworkServer.connections.ContainsKey(2) && NetworkServer.connections[2].identity != null,
                12d, "Remote peer did not spawn under latency simulation.");

            ownerServer = NetworkServer.connections[1].identity;
            otherServer = NetworkServer.connections[2].identity;
            foreach (var identity in NetworkServer.spawned.Values)
            {
                Track(identity.gameObject);
                identity.GetComponent<ServerPlayerMovement>().enabled = enableServerMovement && identity == ownerServer;
            }
            foreach (var identity in NetworkClient.spawned.Values) Track(identity.gameObject);

            ownerClient = NetworkClient.localPlayer.GetComponent<NetworkHealth>();
            otherClient = NetworkClient.spawned[otherServer.netId].GetComponent<NetworkHealth>();
            NetworkClient.localPlayer.GetComponent<PlayerController>().enabled = false;
            NetworkClient.localPlayer.GetComponent<NetworkCombatInput>().enabled = false;

            var matchPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab");
            NetworkClient.RegisterPrefab(matchPrefab);
            lifecycle = manager.gameObject.AddComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(
                rules ?? new GameplayConfiguration(
                    maxHealth: 10,
                    shotDamage: 1,
                    shotCooldownSeconds: 0.4,
                    shotRangeMetres: 4,
                    countdownDurationSeconds: 0.1,
                    matchDurationSeconds: 60,
                    respawnDelaySeconds: 0.3,
                    minimumSafeSpawnDistanceMetres: 0.5,
                    spawnProtectionSeconds: 0.01,
                    targetKills: 0,
                    stageCount: 1),
                matchPrefab,
                floor.GetComponent<BoxCollider>());
            lifecycle.BeginSession(
                "latency-session",
                new[] { new LobbyMember { ConnectionId = 1, SlotIndex = 0 }, new LobbyMember { ConnectionId = 2, SlotIndex = 1 } });

            shotSink = NetworkClient.localPlayer.GetComponent<NetworkShotIntentAdapter>();
            presentation = NetworkClient.localPlayer.GetComponent<NetworkPlayerPresentationAdapter>();
            yield return Until(() => ownerClient.IsLifecycleBound && presentation.Current != null && shotSink.CanSubmit && otherClient.CanAct && otherClient.LifeId == 1,
                12d, "Match lifecycle did not become playable under latency simulation.");
            Assert.That(NetworkClient.activeHost, Is.False);
            Assert.That(ownerClient, Is.Not.SameAs(ownerServer.GetComponent<NetworkHealth>()));
        }

        private void PlaceSideBySide(float distanceMetres = 1.2f)
        {
            ownerServer.GetComponent<NetworkTransformReliable>().ServerTeleport(new Vector3(1000f, 1f, 1000f), Quaternion.identity);
            otherServer.GetComponent<NetworkTransformReliable>().ServerTeleport(new Vector3(1000f + distanceMetres, 1f, 1000f), Quaternion.identity);
            Physics.SyncTransforms();
        }

        [UnityTest]
        public IEnumerator Wiring_DefaultDisabledLeavesTransportUntouched_AndEnabledWrapsPreservesPortAndCleansUp()
        {
            var root = Track(new GameObject("Wiring test manager"));
            root.SetActive(false);
            loopback = root.AddComponent<M1LoopbackTransport>();
            loopback.Port = 7788;
            manager = root.AddComponent<ArenaNetworkManager>();
            manager.transport = loopback;
            manager.offlineScene = manager.onlineScene = "";
            manager.headlessStartMode = HeadlessStartOptions.DoNothing;
            root.SetActive(true);

            // Default disabled must attach nothing.
            manager.ConfigureNetworkImpairment(NetworkImpairmentOptions.Disabled);
            Assert.That(manager.transport, Is.SameAs(loopback));
            Assert.That(manager.ActiveNetworkImpairment.IsEnabled, Is.False);
            Assert.That(root.transform.Find("NetworkImpairmentProxy"), Is.Null);

            // Launch option parsing composes cleanly with existing roles and dedicated server flags.
            var parsed = ArenaLaunchOptions.Read(new[]
            {
                "--arena-client", "--arena-port", "7799",
                "--arena-sim-latency-ms", "50",
                "--arena-sim-jitter-ms", "20",
                "--arena-sim-loss-pct", "1",
                "--arena-sim-scramble-pct", "3"
            });
            Assert.That(parsed.Role, Is.EqualTo(ArenaNetworkRole.Client));
            Assert.That(parsed.Port, Is.EqualTo(7799));
            Assert.That(parsed.NetworkImpairment.OneWayLatencyMs, Is.EqualTo(50d));
            Assert.That(parsed.NetworkImpairment.SymmetricRttMs, Is.EqualTo(100d));
            Assert.That(parsed.NetworkImpairment.JitterSeconds, Is.EqualTo(0.02d).Within(1e-9));
            Assert.That(parsed.NetworkImpairment.LossPercent, Is.EqualTo(1d));
            Assert.That(parsed.NetworkImpairment.ScramblePercent, Is.EqualTo(3d));

            // Attaching wraps without LatencySimulation.Awake() exception and preserves PortTransport forwarding.
            manager.ConfigureNetworkImpairment(parsed.NetworkImpairment);
            Assert.That(manager.transport, Is.Not.SameAs(loopback));
            Assert.That(Transport.active, Is.SameAs(manager.transport));
            Assert.That(manager.transport, Is.InstanceOf<PortTransport>());
            var portTransport = (PortTransport)manager.transport;
            Assert.That(portTransport.Port, Is.EqualTo(7788));
            portTransport.Port = 7791;
            Assert.That(loopback.Port, Is.EqualTo(7791));

            // Verify underlying LatencySimulation fields match exact unit conversions (ms latency, seconds jitter).
            var wrapperType = manager.transport.GetType();
            Assert.That(wrapperType.FullName, Is.EqualTo("Mirror.LatencySimulation"));
            Assert.That((float)wrapperType.GetField("latency").GetValue(manager.transport), Is.EqualTo(50f).Within(0.001f));
            Assert.That((float)wrapperType.GetField("jitter").GetValue(manager.transport), Is.EqualTo(0.02f).Within(0.0001f));
            Assert.That((float)wrapperType.GetField("unreliableLoss").GetValue(manager.transport), Is.EqualTo(1f).Within(0.001f));
            Assert.That((float)wrapperType.GetField("unreliableScramble").GetValue(manager.transport), Is.EqualTo(3f).Within(0.001f));

            // Symmetric teardown restores underlying transport and keeps it enabled despite LatencySimulation.OnDisable().
            manager.ClearNetworkImpairment();
            yield return null;
            Assert.That(manager.transport, Is.SameAs(loopback));
            Assert.That(Transport.active, Is.SameAs(loopback));
            Assert.That(loopback.enabled, Is.True);
            Assert.That(manager.ActiveNetworkImpairment.IsEnabled, Is.False);
            Assert.That(root.transform.Find("NetworkImpairmentProxy"), Is.Null);
        }

        [UnityTest] public IEnumerator Movement_Rtt0_Jitter0_Loss0_BoundedAndConverges() => MovementProfile(0, 0, 0);
        [UnityTest] public IEnumerator Movement_Rtt50_Jitter0_Loss0_BoundedAndConverges() => MovementProfile(50, 0, 0);
        [UnityTest] public IEnumerator Movement_Rtt100_Jitter20_Loss1_BoundedAndConverges() => MovementProfile(100, 20, 1);
        [UnityTest] public IEnumerator Movement_Rtt200_Jitter20_Loss5_BoundedAndConverges() => MovementProfile(200, 20, 5);

        private IEnumerator MovementProfile(double symmetricRttMs, double jitterMs, double lossPct)
        {
            var options = NetworkImpairmentOptions.FromSymmetricRtt(symmetricRttMs, jitterMs, lossPct, scramblePercent: lossPct > 0 ? 2 : 0);
            yield return StartImpairedArena(options, enableServerMovement: true);
            PlaceSideBySide(4f);
            yield return Until(() => Vector3.Distance(ownerClient.transform.position, ownerServer.transform.position) < 0.1f,
                8d, "Initial teleport did not converge to client replica.");

            var simulation = ownerServer.GetComponent<ServerPlayerMovement>();
            var movement = NetworkClient.localPlayer.GetComponent<NetworkMovement>();
            var startPos = ownerServer.transform.position;
            var startTick = simulation.SimulationTick;

            // Submit movement inputs (including oversized magnitude to prove server speed clamp holds under loss/jitter).
            var driveUntil = Time.realtimeSinceStartupAsDouble + 0.55d;
            while (Time.realtimeSinceStartupAsDouble < driveUntil)
            {
                movement.SubmitInput(new Vector2(0f, 10f), jumpPressed: false, sprint: false);
                yield return null;
            }

            // Wait for at least one packet to arrive and advance server position under latency.
            yield return Until(() => ownerServer.transform.position.z > startPos.z + 0.15f,
                8d, $"Server did not advance movement under {options}.");

            // Send explicit stop inputs and allow InputTimeout to guarantee stop even if an unreliable stop packet drops.
            for (var i = 0; i < 4; i++)
            {
                movement.SubmitInput(Vector2.zero, jumpPressed: false, sprint: false);
                yield return null;
            }

            yield return Until(() => simulation.AcceptedMove == Vector2.zero || ownerServer.transform.position.z > startPos.z + 0.15f, 4d);
            // Wait past one-way delay + InputTimeout so no in-flight forward command remains.
            yield return new WaitForSecondsRealtime((float)(options.OneWayLatencySeconds + options.JitterSeconds + ServerPlayerMovement.InputTimeout + 0.15d));

            var settledServerPos = ownerServer.transform.position;
            var elapsedTicks = simulation.SimulationTick - startTick;
            var horizontalDisplacement = new Vector2(settledServerPos.x - startPos.x, settledServerPos.z - startPos.z).magnitude;
            var maxBudget = ServerPlayerMovement.MoveSpeed * Time.fixedDeltaTime * elapsedTicks + 0.05f;
            Assert.That(horizontalDisplacement, Is.GreaterThan(0.15f), $"Expected forward movement under {options}.");
            Assert.That(horizontalDisplacement, Is.LessThanOrEqualTo(maxBudget), $"Speed budget exceeded under {options}: disp={horizontalDisplacement}, budget={maxBudget}.");

            // Verify client replica converges to authoritative server pose once NetworkTransformReliable drains.
            yield return Until(() => Vector3.Distance(ownerClient.transform.position, ownerServer.transform.position) < 0.08f,
                8d, $"Client replica failed to converge under {options}. client={ownerClient.transform.position}, server={ownerServer.transform.position}");
        }

        [UnityTest] public IEnumerator AuthoritativeHit_Rtt0_Jitter0_Loss0_ValidatesOcclusionCooldownAndSingleLethal() => HitValidationProfile(0, 0, 0);
        [UnityTest] public IEnumerator AuthoritativeHit_Rtt100_Jitter20_Loss1_ValidatesOcclusionCooldownAndSingleLethal() => HitValidationProfile(100, 20, 1);
        [UnityTest] public IEnumerator AuthoritativeHit_Rtt200_Jitter20_Loss5_ValidatesOcclusionCooldownAndSingleLethal() => HitValidationProfile(200, 20, 5);

        private IEnumerator HitValidationProfile(double symmetricRttMs, double jitterMs, double lossPct)
        {
            var options = NetworkImpairmentOptions.FromSymmetricRtt(symmetricRttMs, jitterMs, lossPct);
            var rules = new GameplayConfiguration(
                maxHealth: 20,
                shotDamage: 10,
                shotCooldownSeconds: 0.45,
                shotRangeMetres: 5,
                countdownDurationSeconds: 0.1,
                matchDurationSeconds: 60,
                respawnDelaySeconds: 0.5,
                minimumSafeSpawnDistanceMetres: 0.5,
                spawnProtectionSeconds: 0.01,
                targetKills: 0,
                stageCount: 1);

            yield return StartImpairedArena(options, enableServerMovement: false, rules: rules);
            PlaceSideBySide(1.2f);
            yield return Until(() => Vector3.Distance(ownerClient.transform.position, ownerServer.transform.position) < 0.05f, 8d);

            // 1. Valid aimed hit lands across LatencySimulation and replicates exact damage.
            shotSink.SubmitAim(1f, 0f);
            yield return Until(() => otherClient.CurrentHealth == 10 && presentation.Current.DamageDealt == 10,
                10d, $"First authoritative hit failed under {options}.");

            // 2. Rapid follow-up shot during cooldown is rejected authoritatively without extra damage.
            shotSink.SubmitAim(1f, 0f);
            yield return Until(() => shotSink.Rejection == ShotRejection.Cooldown,
                10d, $"Cooldown rejection did not replicate under {options}.");
            Assert.That(otherServer.GetComponent<NetworkHealth>().CurrentHealth, Is.EqualTo(10));

            // 3. Wall occlusion blocks shot after cooldown expires (0 damage dealt).
            yield return Until(() => ownerServer.GetComponent<NetworkCombat>().CooldownRemaining <= 0d, 6d);
            var wall = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            wall.layer = 6;
            wall.transform.position = ownerServer.transform.position + Vector3.right * 0.6f;
            wall.transform.localScale = new Vector3(0.2f, 3f, 3f);
            Physics.SyncTransforms();

            shotSink.SubmitAim(1f, 0f);
            yield return Until(() => ownerServer.GetComponent<NetworkCombat>().CooldownRemaining > 0d,
                10d, $"Occluded shot did not reach server under {options}.");
            Assert.That(otherServer.GetComponent<NetworkHealth>().CurrentHealth, Is.EqualTo(10));
            Assert.That(presentation.Current.DamageDealt, Is.EqualTo(10));

            // 4. Lethal hit credits exactly one kill and one death (no double-lethal bug on rapid retry).
            Object.Destroy(wall);
            yield return null;
            Physics.SyncTransforms();
            yield return Until(() => ownerServer.GetComponent<NetworkCombat>().CooldownRemaining <= 0d, 6d);

            shotSink.SubmitAim(1f, 0f);
            yield return Until(() => otherClient.CurrentHealth == 0 && presentation.Current.Kills == 1,
                10d, $"Lethal shot did not replicate under {options}.");
            shotSink.SubmitAim(1f, 0f);
            yield return new WaitForSecondsRealtime((float)(options.SymmetricRttMs / 1000d + 0.15d));

            var attackerRecord = lifecycle.Session.ByConnection(1);
            var victimRecord = lifecycle.Session.ByConnection(2);
            Assert.That(attackerRecord.Kills, Is.EqualTo(1));
            Assert.That(attackerRecord.DamageDealt, Is.EqualTo(20));
            Assert.That(victimRecord.Deaths, Is.EqualTo(1));

            // 5. After victim respawns cleanly, a stale timestamp shot is rejected by ShotRequestGate without dealing damage.
            yield return Until(() => otherClient.LifeId == 2 && otherClient.CanAct && otherClient.CurrentHealth == 20,
                10d, $"Victim did not respawn cleanly under {options}.");
            PlaceSideBySide(1.2f);
            yield return Until(() => ownerServer.GetComponent<NetworkCombat>().CooldownRemaining <= 0d, 6d);

            var staleIntent = new ShotIntent
            {
                AimX = 1f,
                AimZ = 0f,
                LifeId = ownerClient.LifeId,
                BindingGeneration = ownerClient.BindingGeneration,
                Sequence = 9000,
                Timestamp = Math.Max(0d, NetworkTime.localTime - 1.0d)
            };
            typeof(NetworkShotIntentAdapter).GetMethod("CmdSubmitShot", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(shotSink, new object[] { staleIntent, null });
            yield return Until(() => shotSink.Rejection == ShotRejection.Expired,
                10d, $"Expired shot was not rejected under {options}.");
            Assert.That(otherServer.GetComponent<NetworkHealth>().CurrentHealth, Is.EqualTo(20));
        }
    }

    /// <summary>
    /// Retained reconnect tests under active Mirror.LatencySimulation across representative
    /// RTT/jitter/loss profiles, verifying baseline gating, input lock, resumption, and grace expiry.
    /// </summary>
    public sealed class NetworkLatencyReconnectTests : LobbyTestFixture
    {
        private ServerMatchLifecycleController lifecycle;
        private ServerReconnectController reconnect;
        private readonly Dictionary<int, SessionCredentialAssignedMessage> credentials = new Dictionary<int, SessionCredentialAssignedMessage>();
        private readonly Dictionary<int, ReconnectRejectedReason> rejected = new Dictionary<int, ReconnectRejectedReason>();

        private void Observe(int connection, ushort type, NetworkReader reader)
        {
            if (type == NetworkMessages.GetId<SessionCredentialMessage>())
                credentials[connection] = reader.Read<SessionCredentialMessage>().Value;
            if (type == NetworkMessages.GetId<ReconnectRejectedMessage>())
                rejected[connection] = reader.Read<ReconnectRejectedMessage>().Reason;
        }

        [UnityTearDown]
        public IEnumerator DetachLatencyReconnectObserver()
        {
            if (transport != null) transport.MessageToVirtual -= Observe;
            if (manager != null) manager.ClearNetworkImpairment();
            yield break;
        }

        [UnityTest] public IEnumerator RetainedReconnect_Rtt100_Jitter20_Loss1_LocksInputUntilAckCommitAndResumes() => NativeReconnectProfile(100, 20, 1);
        [UnityTest] public IEnumerator RetainedReconnect_Rtt200_Jitter20_Loss5_LocksInputUntilAckCommitAndResumes() => NativeReconnectProfile(200, 20, 5);

        private IEnumerator NativeReconnectProfile(double symmetricRttMs, double jitterMs, double lossPct)
        {
            credentials.Clear();
            rejected.Clear();
            transport.MessageToVirtual += Observe;

            var options = NetworkImpairmentOptions.FromSymmetricRtt(symmetricRttMs, jitterMs, lossPct);
            manager.ConfigureNetworkImpairment(options);
            Assert.That(manager.transport, Is.Not.SameAs(transport));
            Assert.That(manager.transport, Is.InstanceOf<PortTransport>());

            manager.onlineScene = "";
            manager.autoCreatePlayer = false;
            Object.DontDestroyOnLoad(manager.gameObject);
            manager.StartServer();
            Connect(2);
            yield return Until(() => credentials.ContainsKey(2));

            server.Room.Remove(2);
            Assert.That(server.Room.TryJoin(2, true), Is.True);
            server.Room.AssignSession(2, credentials[2].PlayerSessionId);

            manager.StartClient();
            yield return Until(() => manager.CurrentRoom.Members?.Length == 2);

            lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            reconnect = manager.GetComponent<ServerReconnectController>();
            lifecycle.Configure(
                new GameplayConfiguration(
                    maxHealth: 10,
                    shotDamage: 1,
                    shotCooldownSeconds: 0.4,
                    shotRangeMetres: 2.5,
                    countdownDurationSeconds: 0.1,
                    matchDurationSeconds: 60,
                    respawnDelaySeconds: 0.2,
                    spawnProtectionSeconds: 0.01,
                    reconnectGraceSeconds: 15,
                    postMatchDurationSeconds: 0.2,
                    targetKills: 5,
                    enableRangedWeapons: false,
                    stageCount: 1),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));

            NetworkClient.Send(new LobbyReadyRequest { IsReady = true });
            ReadyRemote(2, true);
            yield return Until(() => server.Room.CanStart);

            var clientSceneMessageArrived = false;
            Action markSceneArrived = () => clientSceneMessageArrived = true;
            manager.ClientArenaLoadStarted += markSceneArrived;
            try
            {
                transport.SendFromVirtual(2, new LobbyStartRequest());
                // Wait for both the shared Arena_MVP load AND the delayed NotReadyMessage + SceneMessage
                // to arrive across LatencySimulation so NotReadyMessage cannot clear NetworkClient.ready later.
                yield return Until(() => clientSceneMessageArrived
                    && SceneManager.GetActiveScene().name == "Arena_MVP"
                    && !NetworkServer.isLoadingScene);
            }
            finally
            {
                manager.ClientArenaLoadStarted -= markSceneArrived;
            }

            NetworkServer.SpawnObjects();
            foreach (var sceneIdentity in NetworkServer.spawned.Values.Where(i => i.sceneId != 0).ToArray())
            {
                var proxy = new GameObject("Latency reconnect scene replica");
                proxy.SetActive(false);
                proxy.transform.SetPositionAndRotation(sceneIdentity.transform.position, sceneIdentity.transform.rotation);
                proxy.AddComponent<NetworkIdentity>().sceneId = sceneIdentity.sceneId;
                foreach (var behaviour in sceneIdentity.NetworkBehaviours)
                    EditorUtility.CopySerialized(behaviour, proxy.AddComponent(behaviour.GetType()));
                proxy.SetActive(true);
            }

            NetworkClient.PrepareToSpawnSceneObjects();
            manager.OnServerSceneChanged("Arena_MVP");
            if (!NetworkClient.ready) NetworkClient.Ready();
            // Let any AddPlayer queued during FinishLoadSceneClientOnly finish arriving before falling back.
            yield return new WaitForSecondsRealtime((float)(options.OneWayLatencySeconds + options.JitterSeconds + 0.1d));
            if (NetworkServer.connections[1].identity == null && NetworkClient.localPlayer == null)
                NetworkClient.AddPlayer();
            transport.SendFromVirtual(2, new ReadyMessage());
            transport.SendFromVirtual(2, new AddPlayerMessage());

            yield return Until(() => NetworkClient.localPlayer != null
                && NetworkClient.localPlayer.GetComponent<NetworkHealth>().CanAct
                && NetworkClient.localPlayer.GetComponent<NetworkShotIntentAdapter>().CanSubmit);
            yield return Until(() => manager.HasReconnectCredentials);

            var original = NetworkServer.connections[1].identity;
            var serverHealth = original.GetComponent<NetworkHealth>();
            var originalLife = serverHealth.LifeId;
            Assert.That(serverHealth.TakeDamage(1), Is.True);
            yield return Until(() => NetworkClient.localPlayer.GetComponent<NetworkHealth>().CurrentHealth == 9);

            var keyboard = InputSystem.AddDevice<Keyboard>();
            Press(keyboard.wKey);
            var input = NetworkClient.localPlayer.GetComponent<PlayerInputHandler>();
            yield return Until(() => input.MoveInput != Vector2.zero);

            // Drop client connection under latency simulation and verify input/shot lock while reconnecting.
            NetworkClient.Disconnect();
            yield return Until(() => manager.IsReconnecting);
            Assert.That(manager.ClientBaselineReady, Is.False);
            Assert.That(serverHealth.CanAct, Is.False);
            Assert.That(serverHealth.IsBindingReady, Is.False);
            if (NetworkClient.localPlayer != null)
                Assert.That(NetworkClient.localPlayer.GetComponent<NetworkShotIntentAdapter>().CanSubmit, Is.False);

            // Wait for automatic reconnect, MatchBaselineSnapshot, MatchBaselineAckMessage, and ReconnectCommitMessage.
            var deadline = Time.realtimeSinceStartupAsDouble + 15d;
            while ((manager.IsReconnecting && !manager.ReconnectFailed) && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;

            Assert.That(manager.IsReconnecting, Is.False, $"Reconnect did not finish under {options}: {manager.ReconnectStatus}");
            Assert.That(manager.ReconnectFailed, Is.False, $"Reconnect failed under {options}: {manager.ReconnectStatus}");
            Assert.That(manager.ClientBaselineReady, Is.True);
            Assert.That(NetworkServer.connections[1].identity, Is.SameAs(original));
            Assert.That(serverHealth.LifeId, Is.EqualTo(originalLife));
            Assert.That(serverHealth.CurrentHealth, Is.EqualTo(9));
            Assert.That(serverHealth.BindingGeneration, Is.EqualTo(2));
            Assert.That(serverHealth.CanAct, Is.True);

            // Pre-disconnect held W key must remain locked until released and pressed again.
            input = NetworkClient.localPlayer.GetComponent<PlayerInputHandler>();
            Assert.That(input.MoveInput, Is.EqualTo(Vector2.zero));
            Release(keyboard.wKey);
            yield return null;
            yield return null;
            Press(keyboard.wKey);
            yield return Until(() => input.MoveInput == Vector2.up);
            Release(keyboard.wKey);

            // Shot gate reopens cleanly after commit and authoritative damage continues replicating.
            var sink = NetworkClient.localPlayer.GetComponent<NetworkShotIntentAdapter>();
            yield return Until(() => sink.CanSubmit);
            Assert.That(serverHealth.TakeDamage(1), Is.True);
            yield return Until(() => NetworkClient.localPlayer.GetComponent<NetworkHealth>().CurrentHealth == 8);
        }

        [UnityTest]
        public IEnumerator GraceExpiry_UnderHighLatency_DestroysBodyAndRejectsLateResume()
        {
            credentials.Clear();
            rejected.Clear();
            transport.MessageToVirtual += Observe;

            var options = NetworkImpairmentOptions.FromSymmetricRtt(200, 20, 5);
            manager.ConfigureNetworkImpairment(options);

            yield return Host();
            lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            reconnect = manager.GetComponent<ServerReconnectController>();
            lifecycle.Configure(
                new GameplayConfiguration(
                    maxHealth: 10,
                    shotDamage: 1,
                    shotCooldownSeconds: 1,
                    shotRangeMetres: 1.8,
                    countdownDurationSeconds: 0.1,
                    matchDurationSeconds: 60,
                    respawnDelaySeconds: 0.2,
                    spawnProtectionSeconds: 0.01,
                    reconnectGraceSeconds: 1.5,
                    postMatchDurationSeconds: 0.2,
                    enableRangedWeapons: false,
                    stageCount: 1),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));

            Connect(2);
            yield return Until(() => server.Room.Count == 2 && credentials.ContainsKey(2));
            ReadyRemote(2, true);
            view.ReadyButton.onClick.Invoke();
            yield return Until(() => view.StartButton.interactable);
            manager.RequestRoomStart();
            yield return Until(() => NetworkClient.localPlayer != null);
            transport.SendFromVirtual(2, new ReadyMessage());
            transport.SendFromVirtual(2, new AddPlayerMessage());
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);

            var actor = NetworkServer.connections[2].identity;
            var netId = actor.netId;
            var participant = lifecycle.Session.ByConnection(2);
            var proof = credentials[2];

            transport.DisconnectVirtual(2);
            yield return Until(() => !NetworkServer.connections.ContainsKey(2));
            Assert.That(participant.ConnectionState, Is.EqualTo(SessionConnectionState.DisconnectedGrace));

            // Allow grace window to expire completely.
            yield return Until(() => !NetworkServer.spawned.ContainsKey(netId));
            Assert.That(participant.ConnectionState, Is.EqualTo(SessionConnectionState.Expired));
            Assert.That(server.Room.Count, Is.EqualTo(1));
            Assert.That(reconnect.Tracker.ReservedCount, Is.EqualTo(1));

            // Late resume attempt after expiry must be rejected cleanly with GraceExpired.
            transport.ConnectResumeVirtual(5);
            yield return Until(() => NetworkServer.connections.ContainsKey(5));
            transport.SendFromVirtual(5, new ReconnectAttemptMessage
            {
                Value = new ReconnectAttemptRequest
                {
                    Version = ReconnectProtocol.Version,
                    RoomCode = proof.RoomCode,
                    RoomInstanceId = proof.RoomInstanceId,
                    PlayerSessionId = proof.PlayerSessionId,
                    UserId = proof.UserId,
                    ReconnectToken = proof.ReconnectToken,
                    RequestId = Guid.NewGuid().ToString("N")
                }
            });
            yield return Until(() => rejected.ContainsKey(5));
            Assert.That(rejected[5], Is.EqualTo(ReconnectRejectedReason.GraceExpired));
        }
    }
}
#endif
