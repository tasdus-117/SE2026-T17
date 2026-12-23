#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Input;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Sessions;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class NetworkShotAndPresentationIntegrationTests : NetworkGameplayFixture
    {
        private ServerMatchLifecycleController lifecycle;
        private NetworkShotIntentAdapter sink;
        private NetworkPlayerPresentationAdapter source;
        private IEnumerator Begin(int target = 0, double cooldown = .1, bool waitForLive = true, GameplayConfiguration rules = null, int stages = 1)
        {
            yield return StartWorld();
            var floor = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); floor.layer = 6;
            floor.transform.position = new Vector3(1000, -.5f, 1000); floor.transform.localScale = new Vector3(20, 1, 20);
            var markers = NetworkManager.startPositions.Where(t => t.name == "Combat start").ToArray();
            markers[0].position = new Vector3(997, 1, 997); markers[1].position = new Vector3(1003, 1, 1003);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"); NetworkClient.RegisterPrefab(prefab);
            lifecycle = manager.gameObject.AddComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(rules ?? new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: cooldown,
                shotRangeMetres: 3, countdownDurationSeconds: waitForLive ? .2 : 3, matchDurationSeconds: 30, respawnDelaySeconds: .3,
                minimumSafeSpawnDistanceMetres: .5, spawnProtectionSeconds: .01, targetKills: target, stageCount: stages), prefab, floor.GetComponent<BoxCollider>());
            lifecycle.BeginSession("adapter-session", new[] { new LobbyMember { ConnectionId = 1, SlotIndex = 0 }, new LobbyMember { ConnectionId = 2, SlotIndex = 1 } });
            sink = NetworkClient.localPlayer.GetComponent<NetworkShotIntentAdapter>();
            source = NetworkClient.localPlayer.GetComponent<NetworkPlayerPresentationAdapter>();
            yield return Until(() => owner.IsLifecycleBound && source.Current != null);
            if (waitForLive) yield return Until(() => sink.CanSubmit && other.CanAct && other.LifeId == 1);
            SideTarget();
        }
        private void SideTarget()
        {
            ownerServer.GetComponent<NetworkTransformReliable>().ServerTeleport(new Vector3(1000, 1, 1000), Quaternion.identity);
            otherServer.GetComponent<NetworkTransformReliable>().ServerTeleport(new Vector3(1001.2f, 1, 1000), Quaternion.identity);
            Physics.SyncTransforms();
        }
        private ShotRejection ServerShot(float x, float z, out ShotOutcome outcome)
        {
            var arguments = new object[] { x, z, ShotOutcome.None };
            var result = (ShotRejection)typeof(NetworkCombat).GetMethod("PerformShot", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(ownerServer.GetComponent<NetworkCombat>(), arguments);
            outcome = (ShotOutcome)arguments[2]; return result;
        }
        private void SetServerTime(double now) => typeof(ServerMatchLifecycleController)
            .GetField("lastServerTime", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(lifecycle, now);
        private double ReplicatedDeadline => (double)typeof(NetworkCombat)
            .GetField("nextAttackTime", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ownerServer.GetComponent<NetworkCombat>());

        [UnityTest] public IEnumerator GunRules_RealCommandRejectsThenHitsOnce_ReplicatesDamageAndDeadline()
        {
            yield return Begin(rules: new GameplayConfiguration(maxHealth: 100, shotDamage: 25, shotCooldownSeconds: .5, shotRangeMetres: 30, countdownDurationSeconds: 0, spawnProtectionSeconds: .01, stageCount: 1));
            yield return Capture();
            Assert.That(ReplicatedDeadline, Is.Zero);
            Raw(Intent(2)); yield return Until(() => other.CurrentHealth == 75 && source.Current.DamageDealt == 25);
            var deadline = lifecycle.Session.ByConnection(1).Character.NextShotAtSeconds;
            Assert.That(ReplicatedDeadline, Is.EqualTo(deadline));
            Assert.That(source.Current.WeaponDamage, Is.EqualTo(25)); Assert.That(other.MaxHealth, Is.EqualTo(100));
            var future = Intent(3); future.Timestamp += 1000; Raw(future);
            yield return Until(() => sink.Rejection == ShotRejection.Cooldown);
            Assert.That(other.CurrentHealth, Is.EqualTo(75)); Assert.That(ReplicatedDeadline, Is.EqualTo(deadline));
            Raw(Intent(3)); yield return Until(() => sink.Rejection == ShotRejection.StaleSequence);
            Assert.That(hud.Presentation.DamageDealt, Is.EqualTo(25));
            yield return Until(() => NetworkTime.localTime >= deadline);
            Raw(Intent(4)); yield return Until(() => other.CurrentHealth == 50 && source.Current.DamageDealt == 50);
        }
        [UnityTest] public IEnumerator GunRules_DeterministicRuntimeBoundaryAndOutcomeCooldown()
        {
            yield return Begin(rules: new GameplayConfiguration(maxHealth: 100, shotDamage: 25, shotCooldownSeconds: .5, shotRangeMetres: 30, countdownDurationSeconds: 0, spawnProtectionSeconds: .01, stageCount: 1));
            var start = NetworkTime.localTime + 5;
            // Each boundary starts from a distinct accepted miss, never the preceding boundary case.
            foreach (var offset in new[] { .499999, .5, .500001 })
            {
                SetServerTime(start);
                Assert.That(ServerShot(0, -1, out var miss), Is.EqualTo(ShotRejection.None));
                Assert.That(miss, Is.EqualTo(ShotOutcome.Missed)); Assert.That(ReplicatedDeadline, Is.EqualTo(start + .5));
                SetServerTime(start + offset);
                Assert.That(ServerShot(1, 0, out _), Is.EqualTo(offset < .5 ? ShotRejection.Cooldown : ShotRejection.None));
                Assert.That(ReplicatedDeadline, Is.EqualTo(offset < .5 ? start + .5 : start + offset + .5));
                start += 2;
            }
            SetServerTime(start);
            Assert.That(ServerShot(0, 0, out _), Is.EqualTo(ShotRejection.InvalidAim));
            var wall = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); wall.layer = 6;
            wall.transform.position = ownerServer.transform.position + Vector3.right * .6f;
            Physics.SyncTransforms();
            Assert.That(ServerShot(1, 0, out var blocked), Is.EqualTo(ShotRejection.None));
            Assert.That(blocked, Is.EqualTo(ShotOutcome.Blocked)); Assert.That(ReplicatedDeadline, Is.EqualTo(start + .5));
            Assert.That(ServerShot(1, 0, out _), Is.EqualTo(ShotRejection.Cooldown));
            Assert.That(lifecycle.Session.ByConnection(2).Character.Health, Is.EqualTo(50));
        }
        [UnityTest] public IEnumerator GunRules_ServerMuzzleColliderRangeAndCustomDamage()
        {
            yield return Begin(rules: new GameplayConfiguration(maxHealth: 100, shotDamage: 17, shotCooldownSeconds: .75, shotRangeMetres: 30,
                countdownDurationSeconds: 0, spawnProtectionSeconds: .01, stageCount: 1));
            otherServer.GetComponent<CharacterController>().enabled = false;
            var box = otherServer.gameObject.AddComponent<BoxCollider>(); box.center = new Vector3(0, .25f, 0); box.size = Vector3.one;
            var now = NetworkTime.localTime + 5;
            foreach (var distance in new[] { 29.875f, 30f, 30.125f })
            {
                otherServer.transform.position = ownerServer.transform.position + Vector3.right * (distance + .5f);
                Physics.SyncTransforms(); SetServerTime(now);
                var before = lifecycle.Session.ByConnection(2).Character.Health;
                Assert.That(ServerShot(1, 0, out var outcome), Is.EqualTo(ShotRejection.None));
                Assert.That(outcome, Is.EqualTo(distance <= 30 ? ShotOutcome.Hit : ShotOutcome.Missed));
                Assert.That(lifecycle.Session.ByConnection(2).Character.Health, Is.EqualTo(before - (distance <= 30 ? 17 : 0)));
                Assert.That(ReplicatedDeadline, Is.EqualTo(now + .75)); now += 2;
            }
        }
        [UnityTest] public IEnumerator GunRules_ProtectedTargetTakesZero_AndLegacyAttackSharesRuntimeDeadline()
        {
            yield return Begin(rules: new GameplayConfiguration(maxHealth: 100, shotDamage: 25, shotCooldownSeconds: .5, shotRangeMetres: 30, countdownDurationSeconds: 0,
                respawnDelaySeconds: .1, spawnProtectionSeconds: .5, minimumSafeSpawnDistanceMetres: .5, stageCount: 1));
            yield return new WaitForSeconds(.55f);
            Assert.That(otherServer.GetComponent<NetworkHealth>().TakeDamage(100), Is.True);
            yield return Until(() => otherServer.GetComponent<NetworkHealth>().LifeId == 2);
            SideTarget();
            Assert.That(ServerShot(1, 0, out _), Is.EqualTo(ShotRejection.None));
            Assert.That(lifecycle.Session.ByConnection(2).Character.Health, Is.EqualTo(100));
            var deadline = ReplicatedDeadline;
            typeof(NetworkCombat).GetMethod("PerformAttack", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(ownerServer.GetComponent<NetworkCombat>(), new object[] { Vector3.forward });
            Assert.That(ReplicatedDeadline, Is.EqualTo(deadline));
            Assert.That(lifecycle.Session.ByConnection(1).Character.NextShotAtSeconds, Is.EqualTo(deadline));
            Assert.That(lifecycle.Session.ByConnection(1).DamageDealt, Is.Zero);
        }
        private ShotIntent Intent(ulong sequence) => new ShotIntent { AimX = 1, AimZ = 0, LifeId = owner.LifeId,
            Sequence = sequence, Timestamp = NetworkTime.localTime };
        private void Raw(ShotIntent intent, bool foreign = false)
        {
            using (var writer = NetworkWriterPool.Get())
            {
                writer.Write(intent); var command = transport.ShotTemplate.Value; command.payload = writer.ToArraySegment();
                if (foreign) transport.SendFromVirtual(2, command);
                else NetworkClient.Send(command);
            }
        }
        private IEnumerator Capture()
        {
            sink.SubmitAim(0, 0); yield return null;
            Assert.That(transport.ShotTemplate.HasValue, Is.False, "The public sink must reject malformed client aim before sending.");
            var invalid = Intent(1); invalid.AimX = invalid.AimZ = 0;
            typeof(NetworkShotIntentAdapter).GetMethod("CmdSubmitShot", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(sink, new object[] { invalid, null });
            yield return Until(() => transport.ShotTemplate.HasValue && sink.Rejection == ShotRejection.InvalidAim);
        }
        [UnityTest] public IEnumerator ReliableShot_RejectsInvalidAimExpiredWrongLifeAndReplay_WithoutSpendingCooldown()
        {
            yield return Begin(cooldown: 1); yield return Capture();
            var expired = Intent(2); expired.Timestamp -= 1; Raw(expired);
            yield return Until(() => sink.Rejection == ShotRejection.Expired);
            var old = Intent(3); old.LifeId += 100; Raw(old); yield return null; yield return null;
            Assert.That(other.CurrentHealth, Is.EqualTo(10));
            Raw(Intent(3)); yield return Until(() => other.CurrentHealth == 9 && source.Current.DamageDealt == 1);
            Raw(Intent(3)); yield return Until(() => sink.Rejection == ShotRejection.StaleSequence);
            Assert.That(other.CurrentHealth, Is.EqualTo(9)); Assert.That(source.Current.CooldownRemainingSeconds, Is.GreaterThan(0));
            Raw(Intent(4)); yield return Until(() => sink.Rejection == ShotRejection.Cooldown);
            yield return Until(() => hud.Presentation?.Rejection == "Cooldown");
            Assert.That(hud.PresentationText, Does.Contain("Cooldown"));
        }
        [UnityTest] public IEnumerator ForeignConnectionAndRemoteReplicaCannotSubmitForOwner()
        {
            yield return Begin(); yield return Capture();
            Assert.That(other.GetComponent<NetworkShotIntentAdapter>().CanSubmit, Is.False);
            other.GetComponent<NetworkShotIntentAdapter>().SubmitAim(1, 0);
            LogAssert.Expect(LogType.Warning, new Regex("Command .*CmdSubmitShot.*without authority"));
            Raw(Intent(2), foreign: true); yield return null; yield return null;
            Assert.That(other.CurrentHealth, Is.EqualTo(10));
            Raw(Intent(2)); yield return Until(() => other.CurrentHealth == 9);
        }
        [UnityTest] public IEnumerator HeldLmbUsesFreshHorizontalAim_WithoutLegacyMeleeOrRetryCollector()
        {
            yield return Begin(cooldown: .15);
            Assert.That(Cursor.visible, Is.False);
            menu.Resume();
            Assert.That(Cursor.visible, Is.False);
            if (!Application.isBatchMode) Assert.That(Cursor.lockState, Is.EqualTo(CursorLockMode.Locked));
            var camera = Track(new GameObject("Shot aim camera")).AddComponent<Camera>();
            camera.pixelRect = new Rect(0, 0, Screen.width, Screen.height);
            camera.transform.position = new Vector3(998, 10, 996);
            camera.transform.rotation = Quaternion.Euler(35, 90, 0);
            var muzzle = NetworkClient.localPlayer.transform.Find("ShotMuzzle");
            // First bring the native replica onto the server's pose; the target is sideways from fixed +Z melee.
            yield return Until(() => Vector3.Distance(owner.transform.position, ownerServer.transform.position) < .05);
            var held = NetworkClient.localPlayer.GetComponent<HeldFireInput>();
            held.Configure(NetworkClient.localPlayer.GetComponent<PlayerInputHandler>(), camera, muzzle, sink);
            NetworkClient.localPlayer.GetComponent<NetworkCombatInput>().enabled = true;
            // Cursor position and pitch must not steer the horizontal camera-center shot.
            InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(Screen.width * .1f, Screen.height * .9f) });
            InputSystem.Update(); yield return null; yield return null;
            Press(mouse.leftButton); InputSystem.Update();
            yield return Until(() => other.CurrentHealth <= 8 && source.Current.DamageDealt >= 2);
            Assert.That(transport.ShotTemplate.HasValue, Is.True); Assert.That(source.Current.WeaponDamage, Is.EqualTo(1));
            camera.transform.rotation = Quaternion.Euler(-45, -90, 0);
            var combat = ownerServer.GetComponent<NetworkCombat>();
            yield return Until(() => combat.LastExecution.ImpactX < combat.LastExecution.OriginX);
            Assert.That(combat.LastExecution.ImpactY, Is.EqualTo(combat.LastExecution.OriginY).Within(.001f));
            camera.transform.rotation = Quaternion.Euler(35, 90, 0);
            Release(mouse.leftButton); InputSystem.Update(); yield return null; yield return null; var hp = other.CurrentHealth;
            yield return new WaitForSeconds(.2f); Assert.That(other.CurrentHealth, Is.EqualTo(hp));
        }
        [UnityTest] public IEnumerator LegacyMeleeHitConfirmationCrossesTransportToNativeOwner()
        {
            yield return Begin();
            otherServer.GetComponent<NetworkTransformReliable>().ServerTeleport(ownerServer.transform.position + Vector3.forward, Quaternion.identity);
            otherServer.gameObject.AddComponent<BoxCollider>(); Physics.SyncTransforms();
            var feedback = Track(new GameObject("Native melee feedback")).AddComponent<CombatFeedbackPresenter>();
            AttackOwner(Vector3.forward);
            yield return Until(() => other.CurrentHealth == 9 && feedback.LastHit.HasValue);
            Assert.That(feedback.LastHit, Is.EqualTo(HitOutcome.Normal));
            yield return Until(() => feedback.MarkerVisible);
            Assert.That(source.Current.DamageDealt, Is.EqualTo(1));
            Assert.That(ownerServer.GetComponent<NetworkCombat>().LastExecution.TargetNetId, Is.EqualTo(otherServer.netId));
            Assert.That(ownerServer.GetComponent<NetworkCombat>().LastExecution.TargetLifeId, Is.EqualTo(other.LifeId));
        }
        [UnityTest] public IEnumerator NearestWallAndRangeBlockShots_WithServerDerivedOrigin()
        {
            yield return Begin();
            var wall = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); wall.layer = 6;
            wall.transform.position = new Vector3(1000.6f, 1, 1000); wall.transform.localScale = new Vector3(.1f, 3, 3);
            Physics.SyncTransforms(); sink.SubmitAim(1, 0); yield return new WaitForSeconds(.12f);
            Assert.That(other.CurrentHealth, Is.EqualTo(10));
            Object.Destroy(wall); yield return null;
            otherServer.GetComponent<NetworkTransformReliable>().ServerTeleport(new Vector3(1004, 1, 1000), Quaternion.identity);
            Physics.SyncTransforms(); sink.SubmitAim(1, 0); yield return new WaitForSeconds(.12f);
            Assert.That(other.CurrentHealth, Is.EqualTo(10));
        }
        [UnityTest] public IEnumerator LiveSnapshotsReplicateBuffHpClockScoresAndVictoryDefeat()
        {
            yield return Begin(target: 1, stages: 5);
            while (lifecycle.Session.StageIndex < 4)
            {
                typeof(MatchSessionRuntime).GetMethod("AdvanceOrEndStage", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(lifecycle.Session, new object[] { NetworkTime.localTime });
                yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress && sink.CanSubmit && other.CanAct
                    && owner.LifeId == lifecycle.Session.ByConnection(1).LifeId);
            }
            yield return Until(() => source.Current.RemainingSeconds > 30);
            SideTarget();
            var context = source.Current.Context;
            Assert.That(source.Current.Health, Is.EqualTo(10)); Assert.That(source.Current.MaxHealth, Is.EqualTo(10));
            var before = source.Current.RemainingSeconds; yield return new WaitForSeconds(.1f);
            Assert.That(source.Current.RemainingSeconds, Is.LessThan(before));
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/NetworkLootItem.prefab"); NetworkClient.RegisterPrefab(prefab);
            var item = Track(Object.Instantiate(prefab, ownerServer.transform.position, Quaternion.identity));
            item.GetComponent<NetworkLootItem>().ConfigureKind(CombatPickupKind.Broom); NetworkServer.Spawn(item);
            NetworkClient.localPlayer.GetComponent<NetworkPlayer>().RequestPickup(item.GetComponent<NetworkIdentity>().netId);
            yield return Until(() => source.Current.IsWeaponBuffed && source.Current.WeaponDamage == 2);
            for (var n = 0; n < 6 && other.CurrentHealth > 0; n++)
            {
                yield return Until(() => ownerServer.GetComponent<NetworkCombat>().CooldownRemaining <= 0);
                otherServer.GetComponent<NetworkTransformReliable>().ServerTeleport(ownerServer.transform.position + Vector3.right * 1.1f, Quaternion.identity);
                Physics.SyncTransforms();
                var hp = other.CurrentHealth; sink.SubmitAim(1, 0);
                yield return Until(() => other.CurrentHealth < hp); if (other.CurrentHealth > 0) yield return new WaitForSeconds(.12f);
            }
            var remote = other.GetComponent<NetworkPlayerPresentationAdapter>();
            yield return Until(() => source.Current != null && source.Current.Result == "Victory" && remote.Current?.Result == "Defeat");
            Assert.That(source.Current.Kills, Is.EqualTo(1)); Assert.That(source.Current.DamageDealt, Is.EqualTo(10));
            Assert.That(source.Current.Rank, Is.EqualTo(1)); Assert.That(remote.Current.Deaths, Is.EqualTo(1));
            Assert.That(remote.Current.Health, Is.Zero); Assert.That(source.Current.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(source.Current.ShotOutcome, Is.EqualTo(ShotOutcome.None)); Assert.That(source.Current.Rejection, Is.Empty);
            Assert.That(sink.CanSubmit, Is.False); Assert.That(hud.Presentation.Kills, Is.EqualTo(1));
        }
        [UnityTest] public IEnumerator RespawnClearsFeedbackAndContext_RejectsOldLifeAndRestartsSequence()
        {
            yield return Begin(); yield return Capture(); var oldContext = source.Current.Context; var oldLife = owner.LifeId;
            var cleared = false; source.Changed += value => { if (value == null) cleared = true; };
            Assert.That(ownerServer.GetComponent<NetworkHealth>().TakeDamage(10), Is.True);
            yield return Until(() => source.Current?.LifeState == ParticipantLifeState.Respawning);
            Assert.That(source.Current.Rejection, Is.Empty); Assert.That(source.Current.IsAlive, Is.False);
            yield return Until(() => owner.LifeId == oldLife + 1 && sink.CanSubmit);
            Assert.That(cleared, Is.True); Assert.That(source.Current.Context, Is.Not.SameAs(oldContext));
            Assert.That(source.Current.Health, Is.EqualTo(10)); Assert.That(source.Current.CooldownRemainingSeconds, Is.Zero);
            var stale = Intent(900); stale.LifeId = oldLife; Raw(stale); yield return null; yield return null;
            Assert.That(source.Current.Rejection, Is.Empty);
            SideTarget(); sink.SubmitAim(1, 0); yield return Until(() => other.CurrentHealth == 9);
        }
        [UnityTest] public IEnumerator CountdownRejectsRawShot_AndFreshSequenceWorksAfterBarrier()
        {
            yield return Begin(waitForLive: false);
            // The fixture must leave time for real client binding before the countdown barrier.
            Assert.That(lifecycle.Session.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
            Assert.That(sink.CanSubmit, Is.False);
            // Invoke the woven client proxy to model a peer bypassing its local permission check.
            typeof(NetworkShotIntentAdapter).GetMethod("CmdSubmitShot", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(sink, new object[] { Intent(1), null });
            yield return Until(() => transport.ShotTemplate.HasValue && sink.Rejection == ShotRejection.NotPlaying);
            Assert.That(other.CurrentHealth, Is.EqualTo(10)); Assert.That(source.Current.DamageDealt, Is.Zero);
            yield return Until(() => sink.CanSubmit);
            Raw(Intent(1)); yield return Until(() => other.CurrentHealth == 9);
        }
        [UnityTest] public IEnumerator SessionReplacementOnSameAvatar_ClearsContextFeedbackAndSequenceAtRepeatedLifeOne()
        {
            yield return Begin(); yield return Capture();
            var context = source.Current.Context; var identity = NetworkClient.localPlayer;
            lifecycle.ResetForLobby();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab");
            lifecycle.Configure(new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotRangeMetres: 3,
                shotCooldownSeconds: .1, countdownDurationSeconds: 0, spawnProtectionSeconds: .01), prefab, lifecycle.ArenaFloor);
            lifecycle.BeginSession("replacement-session", new[] { new LobbyMember { ConnectionId = 1, SlotIndex = 0 }, new LobbyMember { ConnectionId = 2, SlotIndex = 1 } });
            yield return Until(() => source.SessionId == "replacement-session" && sink.CanSubmit);
            Assert.That(NetworkClient.localPlayer, Is.SameAs(identity)); Assert.That(owner.LifeId, Is.EqualTo(1));
            Assert.That(source.Current.Context, Is.Not.SameAs(context)); Assert.That(source.Current.Rejection, Is.Empty);
            Assert.That(source.Current.DamageDealt, Is.Zero);
            yield return new WaitForSeconds(.03f); sink.SubmitAim(1, 0);
            yield return Until(() => other.CurrentHealth == 9);
        }
    }

    public sealed class NetworkPresentationLobbyResetTests : LobbyTestFixture
    {
        [UnityTest] public IEnumerator ReturnToLobbyClearsCapturedProviderAndHud_SecondRoundUsesNewContext()
        {
            yield return Host();
            var lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(maxHealth: 10, shotDamage: 1, countdownDurationSeconds: .1,
                matchDurationSeconds: .5, postMatchDurationSeconds: .2),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            Connect(2); yield return Until(() => server.Room.Count == 2);
            ReadyRemote(2, true); view.ReadyButton.onClick.Invoke(); yield return Until(() => view.StartButton.interactable);
            manager.RequestRoomStart(); yield return Until(() => NetworkClient.localPlayer != null);
            transport.SendFromVirtual(2, new ReadyMessage()); transport.SendFromVirtual(2, new AddPlayerMessage());
            var provider = NetworkClient.localPlayer.GetComponent<NetworkPlayerPresentationAdapter>();
            yield return Until(() => provider.Current?.Phase == MatchLifecyclePhase.InProgress);
            var context = provider.Current.Context; var sawClear = false;
            provider.Changed += value => { if (value == null) sawClear = true; };
            yield return Until(() => SceneManager.GetActiveScene().name == "MainMenu" && server.Room.Phase == LobbyPhase.Waiting);
            Assert.That(provider.Current, Is.Null); Assert.That(sawClear, Is.True);
            Assert.That(NetworkClient.localPlayer == null, Is.True);
            view = Object.FindAnyObjectByType<LobbyRoomView>(); ReadyRemote(2, true); view.ReadyButton.onClick.Invoke();
            yield return Until(() => view.StartButton.interactable); manager.RequestRoomStart(); yield return Until(() => NetworkClient.localPlayer != null);
            transport.SendFromVirtual(2, new ReadyMessage()); transport.SendFromVirtual(2, new AddPlayerMessage());
            var next = NetworkClient.localPlayer.GetComponent<NetworkPlayerPresentationAdapter>();
            yield return Until(() => next.Current?.Phase == MatchLifecyclePhase.InProgress);
            Assert.That(next.Current.Context, Is.Not.SameAs(context)); Assert.That(next.Current.Rejection, Is.Empty);
            Assert.That(next.Current.Kills, Is.Zero); Assert.That(next.Current.WeaponDamage, Is.EqualTo(1));
        }
    }
}
#endif
