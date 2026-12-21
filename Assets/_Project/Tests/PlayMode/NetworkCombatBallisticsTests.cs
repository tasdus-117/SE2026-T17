#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mirror;
using Mirror.RemoteCalls;
using NUnit.Framework;
using SmallArena.Client.UI;
using SmallArena.Client;
using SmallArena.Client.Presentation;
using SmallArena.Domain;
using SmallArena.Input;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Combat;
using SmallArena.Server.Sessions;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public struct BallisticsFixtureFence : NetworkMessage { public int Value; }
    public sealed class NetworkCombatBallisticsTests : LobbyTestFixture
    {
        [TestCase(false, 0f, 10f)]
        [TestCase(true, 0f, 15f)]
        [TestCase(false, 1f, 18f)]
        [TestCase(true, 1f, 27f)]
        public void AimedThrow_KeepsSprintAndChargeSpeedAndReachesElevatedTarget(bool sprinting, float charge, float expectedSpeed)
        {
            var action = new AttackExecutedEvent { IsThrow = true, Kind = WeaponKind.Slipper, ChargeFraction = charge,
                OriginX = -.42f, OriginY = .25f, OriginZ = .65f, ImpactX = 2, ImpactY = 3, ImpactZ = 14 };
            var velocity = (Vector3)typeof(ServerCombatFlights).GetMethod("LaunchVelocity", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { action, sprinting, true });
            Assert.That(new Vector2(velocity.x, velocity.z).magnitude, Is.EqualTo(expectedSpeed).Within(.0001f));
            var time = new Vector2(2.42f, 13.35f).magnitude / expectedSpeed;
            var point = new Vector3(-.42f, .25f, .65f) + velocity * time + Vector3.down * (9 * time * time);
            Assert.That(Vector3.Distance(point, new Vector3(2, 3, 14)), Is.LessThan(.0001f));
        }

        [UnityTest] public IEnumerator FR205_AimedMeleeCannotHitReplacementLifeAfterProtection() => DelayedMeleeReplacement(false);
        [UnityTest] public IEnumerator FR205_TwoAcceptedBulletsAgainstOneLifeApplyOnlyOneLethalEffect()
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.RangedWeapon); Arrange();
            Assert.That(target.TakeDamage(9), Is.True);
            var combat = shooter.GetComponent<NetworkCombat>(); var hits = new List<AttackExecutedEvent>();
            var deaths = 0; Action death = () => deaths++;
            Action<HitConfirmedMessage> observe = message => hits.Add(message.Attack);
            target.OnDeath += death; combat.HitConfirmed += observe; var scale = Time.timeScale;
            try
            {
                Time.timeScale = 0;
                shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => shooter.Ammunition == 11 && combat.CooldownRemaining == 0);
                shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => shooter.Ammunition == 10);
                Assert.That(target.CurrentHealth, Is.EqualTo(1));
                Assert.That(hits.Count, Is.Zero, "Two accepted rounds do not imply two committed impacts.");
                var simulation = (ServerCombatFlights)typeof(ServerMatchLifecycleController)
                    .GetField("combatFlights", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(lifecycle);
                for (var step = 0; step < 5; step++) simulation.Tick(.3f);
                yield return Until(() => hits.Count == 2);
                var attacker = lifecycle.Session.ByParticipant(shooter.ParticipantId);
                var victim = lifecycle.Session.ByParticipant(target.ParticipantId);
                Assert.That(target.CurrentHealth, Is.Zero); Assert.That(target.LifeId, Is.EqualTo(5));
                Assert.That(attacker.DamageDealt, Is.EqualTo(1)); Assert.That(attacker.Kills, Is.EqualTo(1));
                Assert.That(victim.Deaths, Is.EqualTo(1)); Assert.That(deaths, Is.EqualTo(1));
                Assert.That(lifecycle.ReplicatedState.Feed.Count, Is.EqualTo(1));
                Assert.That(hits.Sum(hit => hit.Damage), Is.EqualTo(1));
                Assert.That(hits.Count(hit => hit.Outcome == HitOutcome.Elimination), Is.EqualTo(1));
                Assert.That(hits.Select(hit => hit.Sequence).Distinct().Count(), Is.EqualTo(2));
                simulation.Tick(.3f); simulation.Tick(.3f);
                Assert.That(hits.Count, Is.EqualTo(2)); Assert.That(attacker.DamageDealt, Is.EqualTo(1));
                Assert.That(deaths, Is.EqualTo(1)); Assert.That(lifecycle.ReplicatedState.Feed.Count, Is.EqualTo(1));
            }
            finally { Time.timeScale = scale; target.OnDeath -= death; combat.HitConfirmed -= observe; }
        }
        [UnityTest] public IEnumerator FR205_LegacyMeleeCannotHitReplacementLifeAfterProtection() => DelayedMeleeReplacement(true);
        [UnityTest] public IEnumerator FR205_PendingMeleeStillHitsRetainedSameLifeAfterRebind()
        {
            yield return Live(); Arrange(); Place(target, shooter.transform.position + Vector3.forward * 1.2f);
            Assert.That(shooter.ApplyCombatPickup(CombatPickupKind.Broom), Is.True);
            var combat = shooter.GetComponent<NetworkCombat>(); var scale = Time.timeScale;
            var life = target.LifeId; var generation = target.BindingGeneration;
            try
            {
                Time.timeScale = 0;
                shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => combat.PendingAttack.Sequence != 0);
                var action = combat.PendingAttack;
                transport.DisconnectVirtual(2); yield return Until(() => !NetworkServer.connections.ContainsKey(2));
                transport.ConnectResumeVirtual(5); yield return Until(() => NetworkServer.connections.ContainsKey(5));
                transport.SendFromVirtual(5, new ReconnectAttemptMessage { Value = new ReconnectAttemptRequest {
                    Version = ReconnectProtocol.Version, RoomCode = credential.RoomCode, RoomInstanceId = credential.RoomInstanceId,
                    PlayerSessionId = credential.PlayerSessionId, UserId = credential.UserId, ReconnectToken = credential.ReconnectToken, RequestId = Guid.NewGuid().ToString("N") } });
                transport.SendFromVirtual(5, new ReadyMessage()); yield return Until(() => baseline != null);
                transport.SendFromVirtual(5, new ReconnectAckMessage { Value = new MatchBaselineAckMessage {
                    PlayerSessionId = baseline.PlayerSessionId, SnapshotId = baseline.SnapshotId, MatchSessionId = baseline.MatchSessionId,
                    StateRevision = baseline.StateRevision, BindingGeneration = baseline.BindingGeneration } });
                yield return Until(() => target.CanAct && NetworkTime.time >= action.ContactAt);
                Assert.That(target.LifeId, Is.EqualTo(life)); Assert.That(target.BindingGeneration, Is.GreaterThan(generation));
                typeof(NetworkCombat).GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(combat, null);
                Assert.That(target.CurrentHealth, Is.EqualTo(6));
                Assert.That(lifecycle.Session.ByParticipant(shooter.ParticipantId).DamageDealt, Is.EqualTo(4));
                Assert.That(lifecycle.ReplicatedState.Feed.Count, Is.Zero);
            }
            finally { Time.timeScale = scale; }
        }
        [UnityTest] public IEnumerator FR205_BulletFromOldAttackerLifeCannotDamageAfterRespawn()
        {
            yield return Live(.05, protection: .05); yield return Equip(shooter, CombatPickupKind.RangedWeapon); Arrange();
            var scale = Time.timeScale;
            try
            {
                Time.timeScale = 0;
                shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => shooter.Ammunition == 11);
                var life = shooter.LifeId; Assert.That(shooter.TakeDamage(10), Is.True);
                yield return Until(() => shooter.LifeId == life + 1 && shooter.CanBeDamaged); Arrange();
                var simulation = (ServerCombatFlights)typeof(ServerMatchLifecycleController)
                    .GetField("combatFlights", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(lifecycle);
                simulation.Tick(.3f);
                Assert.That(target.CurrentHealth, Is.EqualTo(10));
                var attacker = lifecycle.Session.ByParticipant(shooter.ParticipantId);
                Assert.That(attacker.DamageDealt, Is.Zero); Assert.That(attacker.Kills, Is.Zero);
                yield return Until(() => shooter.GetComponent<NetworkCombat>().CooldownRemaining == 0);
                Assert.That(shooter.ApplyCombatPickup(CombatPickupKind.RangedWeapon), Is.True);
                shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => shooter.Ammunition == 11);
                simulation.Tick(.3f);
                Assert.That(target.CurrentHealth, Is.EqualTo(9)); Assert.That(attacker.DamageDealt, Is.EqualTo(1));
            }
            finally { Time.timeScale = scale; }
        }
        private IEnumerator DelayedMeleeReplacement(bool legacy)
        {
            yield return Live(respawn: .05, protection: .05); Arrange();
            Place(target, shooter.transform.position + Vector3.forward * 1.2f);
            Assert.That(shooter.ApplyCombatPickup(CombatPickupKind.Broom), Is.True);
            var combat = shooter.GetComponent<NetworkCombat>();
            var scale = Time.timeScale;
            try
            {
                // Hold only automatic contact. The owner Command, lifecycle Update and
                // server clock keep running; no damage/identity gate is replaced.
                Time.timeScale = 0;
                if (legacy) shooter.GetComponent<NetworkPlayer>().RequestAttack(Vector3.forward);
                else shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => combat.PendingAttack.Sequence != 0);
                var action = combat.PendingAttack; var oldLife = target.LifeId;
                Assert.That(shooter.Durability, Is.EqualTo(11));
                Assert.That(target.TakeDamage(10), Is.True);
                yield return Until(() => target.LifeId == oldLife + 1 && target.CanBeDamaged);
                Assert.That(target.IsSpawnProtected, Is.False);
                Place(target, shooter.transform.position + Vector3.forward * 1.2f);
                yield return Until(() => NetworkTime.time >= action.ContactAt);
                typeof(NetworkCombat).GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(combat, null);
                Assert.That(combat.PendingAttack.Sequence, Is.Zero);
                Assert.That(target.CurrentHealth, Is.EqualTo(10), "Old accepted contact must not damage a replacement life after protection.");
                Assert.That(target.LifeId, Is.EqualTo(oldLife + 1));
                Assert.That(lifecycle.Session.ByParticipant(shooter.ParticipantId).DamageDealt, Is.Zero);
                Assert.That(lifecycle.Session.ByParticipant(shooter.ParticipantId).Kills, Is.Zero);
                Assert.That(lifecycle.Session.ByParticipant(target.ParticipantId).Deaths, Is.EqualTo(1));
                Assert.That(lifecycle.ReplicatedState.Feed.Count, Is.EqualTo(1));
                yield return Until(() => combat.CooldownRemaining == 0);
                confirmed = null;
                if (legacy) shooter.GetComponent<NetworkPlayer>().RequestAttack(Vector3.forward);
                else shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => combat.PendingAttack.Sequence != 0 && NetworkTime.time >= combat.PendingAttack.ContactAt);
                typeof(NetworkCombat).GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(combat, null);
                Assert.That(target.CurrentHealth, Is.EqualTo(6), "A fresh accepted broom hit from behind deals rear bonus damage.");
                Assert.That(lifecycle.Session.ByParticipant(shooter.ParticipantId).DamageDealt, Is.EqualTo(4));
            }
            finally { Time.timeScale = scale; }
        }

        [UnityTest] public IEnumerator ExpressiveReconnectKeepsActiveProtectionAndPendingBroomWithoutExtendingEither()
        {
            yield return Live(respawn:.05,protection:1);Arrange();
            var life=target.LifeId;Assert.That(target.TakeDamage(10),Is.True);
            yield return Until(()=>target.LifeId>life);Arrange();Place(target,shooter.transform.position+Vector3.forward*1.2f);
            var deadline=target.ProtectionUntil;
            Assert.That(shooter.ApplyCombatPickup(CombatPickupKind.Broom),Is.True);
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0,1);
            var combat=shooter.GetComponent<NetworkCombat>();yield return Until(()=>combat.PendingAttack.Sequence!=0);
            var attack=combat.PendingAttack;var oldScale=Time.timeScale;Time.timeScale=0;
            try
            {
                transport.DisconnectVirtual(2);yield return Until(()=>!NetworkServer.connections.ContainsKey(2));
                transport.ConnectResumeVirtual(5);yield return Until(()=>NetworkServer.connections.ContainsKey(5));
                transport.SendFromVirtual(5,new ReconnectAttemptMessage { Value=new ReconnectAttemptRequest {
                    Version=ReconnectProtocol.Version,RoomCode=credential.RoomCode,RoomInstanceId=credential.RoomInstanceId,
                    PlayerSessionId = credential.PlayerSessionId, UserId = credential.UserId,ReconnectToken=credential.ReconnectToken,RequestId=Guid.NewGuid().ToString("N") }});
                transport.SendFromVirtual(5,new ReadyMessage());yield return Until(()=>baseline!=null);
                var victim=baseline.Participants.Single(p=>p.PlayerSessionId==credential.PlayerSessionId);
                var attacker=baseline.Participants.Single(p=>p.NetId==shooter.netId);
                Assert.That(victim.ProtectionUntil,Is.EqualTo(deadline));Assert.That(deadline,Is.GreaterThan(NetworkTime.time));
                Assert.That(attacker.WeaponKind,Is.EqualTo(WeaponKind.Broom));
                Assert.That(attacker.PendingAttack.Sequence,Is.EqualTo(attack.Sequence));
                Assert.That(attacker.PendingAttack.ContactAt,Is.EqualTo(attack.ContactAt));
                Assert.That(attacker.PendingAttack.Kind,Is.EqualTo(WeaponKind.Broom));
                Assert.That(target.CanAct,Is.False);
                transport.SendFromVirtual(5,new ReconnectAckMessage { Value=new MatchBaselineAckMessage {
                    PlayerSessionId=baseline.PlayerSessionId,SnapshotId=baseline.SnapshotId,MatchSessionId=baseline.MatchSessionId,
                    StateRevision=baseline.StateRevision,BindingGeneration=baseline.BindingGeneration }});
                yield return Until(()=>target.CanAct);Assert.That(target.ProtectionUntil,Is.EqualTo(deadline));
            }
            finally { Time.timeScale=oldScale; }
            yield return Until(()=>combat.PendingAttack.Sequence==0);
            Assert.That(target.CurrentHealth,Is.EqualTo(10));
            yield return Until(()=>!target.IsSpawnProtected);Assert.That(target.ProtectionUntil,Is.EqualTo(deadline));
        }
        [UnityTest] public IEnumerator ExpressiveDisableCancelsPendingContactInsteadOfReplayingOnEnable()
        {
            yield return Live(); Arrange(); Place(target,shooter.transform.position+Vector3.forward);
            Assert.That(shooter.ApplyCombatPickup(CombatPickupKind.Broom),Is.True);
            var combat=shooter.GetComponent<NetworkCombat>();
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0,1);
            yield return Until(()=>shooter.Durability==11);
            combat.enabled=false; yield return new WaitForSeconds(.25f);
            Assert.That(target.CurrentHealth,Is.EqualTo(10));
            yield return new WaitForSeconds(1);
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0,1); yield return null; yield return null;
            Assert.That(shooter.Durability,Is.EqualTo(11),"New requests while disabled cannot spend resources or queue contact.");
            combat.enabled=true; yield return new WaitForSeconds(.25f);
            Assert.That(target.CurrentHealth,Is.EqualTo(10),"Disabled contact must not run late after re-enable.");
        }
        [UnityTest] public IEnumerator ExpressiveAcceptedBroomKeepsCapturedHeadingWhenThrowAimChanges()
        {
            yield return Live(); Arrange(); Place(target,shooter.transform.position+Vector3.forward*1.2f);
            Assert.That(shooter.ApplyCombatPickup(CombatPickupKind.Broom),Is.True);
            yield return null;
            var combat=shooter.GetComponent<NetworkCombat>();
            var visual=shooter.GetComponentInChildren<BeanVisual>();
            var savedCapture=Time.captureDeltaTime;
            try
            {
                // Pin frame dt to 1/60s and check the captured character heading (visual.transform.forward)
                // rather than the swinging WeaponSocket, whose Broom arc intentionally sweeps -65..+95 degrees.
                Time.captureDeltaTime=1f/60f;
                shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0,1);
                yield return Until(()=>shooter.Durability==11);
                combat.RequestFacing(Vector3.right);combat.RequestThrow();yield return null;yield return null;
                Assert.That(visual.CombatPoseActive,Is.True);
                Assert.That(Vector3.Dot(visual.transform.forward,Vector3.forward),Is.GreaterThan(.6f));
            }
            finally { Time.captureDeltaTime=savedCapture; }
            yield return Until(()=>target.CurrentHealth==6);
            Assert.That(shooter.Durability,Is.EqualTo(11));
        }
        [UnityTest] public IEnumerator ExpressiveLastBroomCompletesPoseBeforeShowingRecoveredFish()
        {
            yield return Live(); Arrange();Place(target,shooter.transform.position+Vector3.forward*1.2f);
            Assert.That(shooter.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.Broom,0,1,0)),Is.True);
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0,1);
            yield return Until(()=>!shooter.HasEquippedWeapon);
            Assert.That(shooter.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.RangedWeapon,7,0)),Is.True);
            yield return Until(()=>target.CurrentHealth==6);yield return new WaitForSeconds(.15f);
            var visual=shooter.GetComponentInChildren<BeanVisual>();
            Assert.That(visual.transform.Find("WeaponSocket/Broom").gameObject.activeSelf,Is.True);
            Assert.That(visual.GunVisible,Is.False);
            yield return Until(()=>!visual.CombatPoseActive);yield return null;
            Assert.That(visual.GunVisible,Is.True);Assert.That(shooter.Ammunition,Is.EqualTo(7));
        }
        [UnityTest] public IEnumerator ExpressiveProtectedMeleeCannotDamageOrKnockBack() => ProtectedImpact(0);
        [UnityTest] public IEnumerator ExpressiveProtectedProjectileCannotDamageOrKnockBack() => ProtectedImpact(1);
        [UnityTest] public IEnumerator ExpressiveProtectedThrowCannotDamageOrKnockBack() => ProtectedImpact(2);
        private IEnumerator ProtectedImpact(int type)
        {
            yield return Live(.05,30,1); Arrange();
            var kind=type==1?CombatPickupKind.RangedWeapon:CombatPickupKind.Broom;
            Assert.That(shooter.ApplyCombatPickup(kind),Is.True);
            var life=target.LifeId; Assert.That(target.TakeDamage(10),Is.True);
            yield return Until(()=>target.LifeId>life);
            Arrange(); Place(target,shooter.transform.position+Vector3.forward*1.2f);
            var position=target.transform.position;var deadline=target.ProtectionUntil;
            Assert.That(target.IsSpawnProtected,Is.True);
            if(type==2)shooter.GetComponent<NetworkCombat>().RequestThrow();
            else shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0,1);
            yield return Until(()=>confirmed.HasValue);
            Assert.That(confirmed.Value.Damage,Is.Zero); Assert.That(target.CurrentHealth,Is.EqualTo(10));
            Assert.That(target.transform.position.z,Is.EqualTo(position.z).Within(.005f));
            Assert.That(target.ProtectionUntil,Is.EqualTo(deadline));
            yield return Until(()=>!target.IsSpawnProtected);
            Assert.That(target.CanBeDamaged,Is.True); Assert.That(target.TakeDamageFrom(shooter,1),Is.True);
            Assert.That(target.CurrentHealth,Is.EqualTo(9));
        }
        [UnityTest] public IEnumerator ExpressiveBroomContactWaitsForWindupAndLastUseKeepsProfile()
        {
            yield return Live(); target.GetComponent<NetworkCombat>().PublishMovementFacing(Vector3.right); Arrange(); Place(target, shooter.transform.position + Vector3.forward);
            Assert.That(shooter.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.Broom, 0, 1, 0)), Is.True);
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
            yield return Until(() => shooter.Durability == 0);
            Assert.That(target.CurrentHealth, Is.EqualTo(10), "Acceptance consumes the last use, but contact waits for wind-up.");
            yield return Until(() => confirmed.HasValue);
            Assert.That(target.CurrentHealth, Is.EqualTo(8));
            Assert.That(confirmed.Value.Kind, Is.EqualTo(WeaponKind.Broom));
            Assert.That(shooter.HasEquippedWeapon, Is.False);
        }
        [UnityTest] public IEnumerator ExpressiveBroomHitsBeyondSlipperReachWithCapturedLastUse()
        {
            yield return Live(); Arrange(); Place(target, shooter.transform.position + Vector3.forward * 2.1f);
            Assert.That(shooter.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.Broom, 0, 1, 0)), Is.True);
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
            yield return Until(() => shooter.Durability == 0);
            Assert.That(target.CurrentHealth, Is.EqualTo(10));
            yield return Until(() => confirmed.HasValue);
            Assert.That(target.CurrentHealth, Is.EqualTo(6));
            Assert.That(confirmed.Value.Kind, Is.EqualTo(WeaponKind.Broom));
            Assert.That(confirmed.Value.HitZone, Is.EqualTo(HitZone.Butt));
        }
        [UnityTest] public IEnumerator ExpressiveAcceptedShotPushesBackwardAndRejectedShotAddsNoRecoil()
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.RangedWeapon); Arrange();
            var start = shooter.transform.position;
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, -1);
            yield return Until(() => shooter.Ammunition == 11);
            yield return new WaitForSeconds(.15f);
            Assert.That(shooter.transform.position.z - start.z, Is.InRange(.015f, .06f));
            var after = shooter.transform.position;
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, -1);
            yield return new WaitForSeconds(.15f);
            Assert.That(shooter.Ammunition, Is.EqualTo(11));
            Assert.That(shooter.transform.position.z, Is.EqualTo(after.z).Within(.005f));
        }
        [UnityTest] public IEnumerator SweptOriginInsideWallAndTargetAlwaysStopsAtObstacle()
        {
            var actor = GameObject.CreatePrimitive(PrimitiveType.Capsule); actor.layer = 8;
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube); wall.layer = 6;
            actor.transform.position = wall.transform.position = new Vector3(1000, 1, 1000);
            try
            {
                for (var assignment = 0; assignment < 2; assignment++)
                {
                    actor.layer = assignment == 0 ? 8 : 6; wall.layer = assignment == 0 ? 6 : 8;
                    Physics.SyncTransforms();
                    var hit = CombatPhysicsTrace.Trace(null, actor.transform.position, Vector3.forward, 5);
                    Assert.That(hit.Contact, Is.True);
                    Assert.That(hit.Collider.gameObject.layer, Is.EqualTo(6), "An overlapping actor must not hide the starting wall, regardless of collider allocation order.");
                }
                yield return null;
            }
            finally { Object.Destroy(actor); Object.Destroy(wall); }
        }
        private ServerMatchLifecycleController lifecycle;
        private NetworkHealth shooter, target;
        private AttackExecutedEvent? confirmed;
        private SessionCredentialAssignedMessage credential;
        private MatchBaselineSnapshot baseline;
        private readonly List<Collider> covers = new List<Collider>();
        private void Observe(int id, ushort type, NetworkReader reader)
        {
            if (id == 2 && type == NetworkMessages.GetId<SessionCredentialMessage>()) credential = reader.Read<SessionCredentialMessage>().Value;
            if (id == 5 && type == NetworkMessages.GetId<ReconnectBaselineMessage>()) baseline = reader.Read<ReconnectBaselineMessage>().Value;
        }
        private IEnumerator Live(double respawn = 3, double lootDelay = 30, double protection = .01, int stage = 4)
        {
            confirmed = null; baseline = null; credential = default; covers.Clear(); transport.MessageToVirtual += Observe;
            yield return Host(); lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1, shotRangeMetres: 1.8,
                countdownDurationSeconds: .1, spawnProtectionSeconds: protection, respawnDelaySeconds: respawn, matchDurationSeconds: 60, enableRangedWeapons: true, weaponRespawnDelaySeconds: lootDelay, stageCount: 5),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            Connect(2); yield return Until(() => server.Room.Count == 2 && credential.ReconnectToken != null);
            ReadyRemote(2, true); view.ReadyButton.onClick.Invoke(); yield return Until(() => view.StartButton.interactable);
            manager.RequestRoomStart(); yield return Until(() => NetworkClient.localPlayer != null);
            transport.SendFromVirtual(2, new ReadyMessage()); transport.SendFromVirtual(2, new AddPlayerMessage());
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            shooter = NetworkClient.localPlayer.GetComponent<NetworkHealth>(); target = NetworkServer.connections[2].identity.GetComponent<NetworkHealth>();
            yield return EnterStage(stage);
            yield return Until(() => shooter.CanBeDamaged && target.CanBeDamaged);
            foreach (var arena in Object.FindObjectsByType<ArenaObstacles>())
                foreach (var collider in arena.GetComponentsInChildren<Collider>())
                    if (collider.enabled && collider != arena.FloorCollider && collider.bounds.Intersects(new Bounds(new Vector3(0, 1, 0), new Vector3(3, 3, 10))))
                    { covers.Add(collider); collider.enabled = false; }
            shooter.GetComponent<NetworkCombat>().HitConfirmed += Hit;
        }
        // Force only the existing timer-expiry transition; Mirror's unscaled clock cannot be fast-forwarded.
        // Dedicated stage tests verify real durations. No production stage selector or authorization bypass.
        private IEnumerator EnterStage(int stage)
        {
            var transition = typeof(MatchSessionRuntime).GetMethod("AdvanceOrEndStage", BindingFlags.NonPublic | BindingFlags.Instance);
            while (lifecycle.Session.StageIndex < stage)
            {
                transition.Invoke(lifecycle.Session, new object[] { NetworkTime.localTime });
                yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            }
            Assert.That(lifecycle.Session.StageIndex, Is.EqualTo(stage));
        }

        private void Hit(HitConfirmedMessage message) => confirmed = message.Attack;
        [UnityTest] public IEnumerator BlockedStageSpawnStaysLockedUntilValidPlacementExists()
        {
            yield return Live(stage: 0);
            var island = ArenaTerrain.Islands[1];
            var blocker = GameObject.CreatePrimitive(PrimitiveType.Cube); blocker.layer = 6;
            blocker.transform.position = new Vector3((float)island.CenterX, 1.5f, (float)island.CenterZ);
            blocker.transform.localScale = new Vector3((float)island.SizeX + 4, 3, (float)island.SizeZ + 4);
            Physics.SyncTransforms();
            try
            {
                yield return EnterStage(1); yield return null;
                Assert.That(shooter.CanAct || target.CanAct, Is.False);
                Assert.That(shooter.GetComponent<CharacterController>().enabled, Is.False);
                Assert.That(target.GetComponent<CharacterController>().enabled, Is.False);
                blocker.SetActive(false); Physics.SyncTransforms();
                yield return Until(() => shooter.CanAct && target.CanAct);
                Assert.That(island.Contains(shooter.transform.position.x, shooter.transform.position.z), Is.True);
                Assert.That(island.Contains(target.transform.position.x, target.transform.position.z), Is.True);
            }
            finally { Object.Destroy(blocker); }
        }

        [UnityTest] public IEnumerator StageWeaponGateRejectsUnarmedCommandsAndForgedOldStageImpacts()
        {
            yield return Live(stage: 1);
            for (var stage = 1; stage <= 4; stage++)
            {
                yield return EnterStage(stage);
                yield return Until(() => shooter.CanBeDamaged && target.CanBeDamaged);
                Arrange();
                var combat = shooter.GetComponent<NetworkCombat>();
                var previous = combat.LastExecution.Sequence;
                var hp = target.CurrentHealth;
                var deadline = lifecycle.Session.ByParticipant(shooter.ParticipantId).Character.NextShotAtSeconds;
                if (stage < 4)
                {
                    shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                    yield return null; yield return null;
                    Assert.That(combat.LastExecution.Sequence, Is.LessThanOrEqualTo(previous), "Forbidden unarmed command cannot execute.");
                    Assert.That(target.CurrentHealth, Is.EqualTo(hp));
                    Assert.That(lifecycle.Session.ByParticipant(shooter.ParticipantId).Character.NextShotAtSeconds, Is.EqualTo(deadline));
                    var wrong = stage == 1 ? CombatPickupKind.Broom : CombatPickupKind.DamageBuff;
                    Assert.That(combat.ApplyPickup(wrong), Is.False);
                }
                var allowed = stage == 1 ? CombatPickupKind.DamageBuff : stage == 2 ? CombatPickupKind.Broom : CombatPickupKind.RangedWeapon;
                yield return Equip(shooter, allowed);
                Arrange();
                if (stage == 1) combat.RequestThrow();
                else shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => combat.LastExecution.Sequence > previous);
                Assert.That(combat.LastExecution.Kind, Is.EqualTo(WeaponProfile.KindOf(allowed)));
            }
            var action = new AttackExecutedEvent { SessionId = shooter.SessionId, LifeId = shooter.LifeId,
                BindingGeneration = shooter.BindingGeneration, StageIndex = 3, Kind = WeaponKind.FishGun,
                Damage = 9, Weapon = WeaponMode.Ranged };
            var finalHp = target.CurrentHealth;
            Assert.That(shooter.GetComponent<NetworkCombat>().PublishImpact(action, target.transform.position, target, false), Is.Zero);
            Assert.That(target.CurrentHealth, Is.EqualTo(finalHp));
            action.StageIndex = 4; action.LifeId--;
            Assert.That(shooter.GetComponent<NetworkCombat>().PublishImpact(action, target.transform.position, target, false), Is.Zero);
            Assert.That(target.CurrentHealth, Is.EqualTo(finalHp));
        }

        private static void Place(NetworkHealth health, Vector3 position)
        { health.GetComponent<NetworkTransformReliable>().ServerTeleport(position, Quaternion.identity); Physics.SyncTransforms(); }
        private NetworkLootItem CreatePickup(CombatPickupKind kind, Vector3 position)
        {
            var prefab = manager.GetComponent<ArenaLootSpawner>().LootPrefab;
            var item = Object.Instantiate(prefab, position, Quaternion.identity).GetComponent<NetworkLootItem>();
            item.ConfigureKind(kind); NetworkServer.Spawn(item.gameObject); return item;
        }
        private IEnumerator Equip(NetworkHealth player, CombatPickupKind kind)
        {
            var item = CreatePickup(kind, player.transform.position);
            Place(player, item.transform.position + Vector3.up * .74f);
            if (player.isLocalPlayer) { player.GetComponent<NetworkPlayer>().RequestPickup(item.netId); yield return Until(() => item == null); }
            else Assert.That(item.TryCollectServer(player.GetComponent<NetworkPlayer>()), Is.True);
        }
        private void Arrange()
        { Place(shooter, new Vector3(0, 1.05f, -3)); Place(target, new Vector3(0, 1.05f, 3)); }
        private IEnumerator OrbitShotUsesViewportCentre(float yaw)
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.RangedWeapon); Arrange();
            var mouse = InputSystem.AddDevice<Mouse>(); InputSystem.AddDevice<Keyboard>();
            var camera = new GameObject("Orbit shot camera").AddComponent<Camera>();
            var direction = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            Place(target, shooter.transform.position + direction * 6);
            camera.transform.position = shooter.transform.position + new Vector3(.9f, 2, -3);
            var aimPoint = target.transform.position + NetworkCombat.ShotMuzzleOffset;
            camera.transform.rotation = Quaternion.LookRotation(aimPoint - camera.transform.position);
            typeof(PlayerInputHandler).GetField("aimCamera", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(shooter.GetComponent<PlayerInputHandler>(), camera);
            var lane = new Bounds((shooter.transform.position + target.transform.position) * .5f,
                new Vector3(Mathf.Abs(direction.x * 6) + 2, 3, Mathf.Abs(direction.z * 6) + 2));
            foreach (var arena in Object.FindObjectsByType<ArenaObstacles>())
                foreach (var collider in arena.GetComponentsInChildren<Collider>())
                    if (collider.enabled && collider != arena.FloorCollider && collider.bounds.Intersects(lane))
                    { covers.Add(collider); collider.enabled = false; }
            Physics.SyncTransforms();
            var expectedMuzzle = shooter.transform.position + NetworkCombat.ShotMuzzleOffset
                - Vector3.Cross(Vector3.up, direction) * .42f + direction * .65f;
            Assert.That(Physics.Linecast(expectedMuzzle, expectedMuzzle + direction * 6, 1 << 6, QueryTriggerInteraction.Ignore), Is.False,
                "Camera-aim accuracy fixture must have a clear diagonal lane; obstacle blocking has separate tests.");
            Set(mouse.position, Vector2.zero); InputSystem.Update();
            shooter.GetComponent<HeldFireInput>().Configure(shooter.GetComponent<PlayerInputHandler>(), camera,
                shooter.transform.Find("ShotMuzzle"), shooter.GetComponent<NetworkShotIntentAdapter>());
            yield return null; yield return null;
            Press(mouse.leftButton); InputSystem.Update(); yield return Until(() => shooter.Ammunition == 11);
            Release(mouse.leftButton); InputSystem.Update();
            var launch = shooter.GetComponent<NetworkCombat>().LastExecution;
            var travel = new Vector3(launch.ImpactX-launch.OriginX, launch.ImpactY-launch.OriginY, launch.ImpactZ-launch.OriginZ).normalized;
            var origin = new Vector3(launch.OriginX, launch.OriginY, launch.OriginZ);
            Assert.That(target.GetComponent<CharacterController>().Raycast(camera.ViewportPointToRay(new Vector3(.5f, .5f)), out var aimHit, 40), Is.True);
            Assert.That(Vector3.Angle(travel, aimHit.point - origin), Is.LessThan(.02f));
            yield return Until(() => confirmed.HasValue);
            Assert.That(confirmed.Value.Outcome, Is.EqualTo(HitOutcome.Normal));
            Assert.That(target.CurrentHealth, Is.EqualTo(9)); Object.Destroy(camera.gameObject);
        }
        [UnityTest] public IEnumerator LeftOrbitShotUsesCameraCentreRegardlessOfPointer() => OrbitShotUsesViewportCentre(-20);
        [UnityTest] public IEnumerator RightOrbitShotUsesCameraCentreRegardlessOfPointer() => OrbitShotUsesViewportCentre(20);
        [UnityTest] public IEnumerator ViewportCentre_FishGunAndSlipperHitAtNearMiddleAndFarRanges()
        {
            yield return Live();
            var mouse = InputSystem.AddDevice<Mouse>();
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var camera = new GameObject("TPS convergence camera").AddComponent<Camera>();
            var input = shooter.GetComponent<PlayerInputHandler>();
            var combat = shooter.GetComponent<NetworkCombat>();
            var flights = (ServerCombatFlights)typeof(ServerMatchLifecycleController)
                .GetField("combatFlights", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(lifecycle);
            typeof(PlayerInputHandler).GetField("aimCamera", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(input, camera);
            shooter.GetComponent<HeldFireInput>().Configure(input, camera, shooter.transform.Find("ShotMuzzle"), shooter.GetComponent<NetworkShotIntentAdapter>());
            var scale = Time.timeScale;
            try
            {
                shooter.GetComponent<SmallArena.Server.Simulation.ServerPlayerMovement>().enabled = false;
                target.GetComponent<SmallArena.Server.Simulation.ServerPlayerMovement>().enabled = false;
                foreach (var range in new[] { 3f, 10f, 24f })
                {
                    foreach (var kind in new[] { CombatPickupKind.RangedWeapon, CombatPickupKind.DamageBuff })
                    {
                        Place(shooter, new Vector3(0, 100, 0));
                        Place(target, new Vector3(0, range == 3 ? 105 : 100, range));
                        camera.transform.position = shooter.transform.position + new Vector3(.9f, 2, -3);
                        camera.transform.LookAt(target.transform.position + NetworkCombat.ShotMuzzleOffset);
                        Physics.SyncTransforms();
                        Assert.That(target.GetComponent<CharacterController>().Raycast(camera.ViewportPointToRay(new Vector3(.5f, .5f)), out var hit, 40), Is.True);
                        yield return Until(() => combat.CooldownRemaining == 0);
                        Assert.That(shooter.ApplyCombatPickup(kind), Is.True);
                        var previousSequence = combat.LastExecution.Sequence;
                        var hp = target.CurrentHealth;
                        if (kind == CombatPickupKind.RangedWeapon) Press(mouse.leftButton); else Press(keyboard.gKey);
                        InputSystem.Update();
                        yield return Until(() => combat.LastExecution.Sequence > previousSequence);
                        Release(mouse.leftButton); Release(keyboard.gKey); InputSystem.Update();
                        var action = combat.LastExecution;
                        var item = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>())
                            .Single(i => i != null && i.FlightActor == shooter.netId && i.FlightSequence == action.Sequence);
                        var origin = item.transform.position;
                        var velocity = item.FlightVelocity;
                        var time = new Vector2(hit.point.x - origin.x, hit.point.z - origin.z).magnitude
                            / new Vector2(velocity.x, velocity.z).magnitude;
                        var crossing = origin + velocity * time + (action.IsThrow ? Vector3.down * (9 * time * time) : Vector3.zero);
                        Assert.That(Vector3.Distance(crossing, hit.point), Is.LessThan(.01f), kind + " at " + range);
                        for (var step = 0; step < 350 && target.CurrentHealth == hp; step++) flights.Tick(.01f);
                        Assert.That(target.CurrentHealth, Is.LessThan(hp), kind + " must physically hit the crosshair target.");
                        if (kind == CombatPickupKind.RangedWeapon)
                        {
                            yield return Until(() => combat.CooldownRemaining == 0);
                            combat.RequestThrow();
                            yield return Until(() => !shooter.HasEquippedWeapon);
                        }
                    }
                }
            }
            finally
            {
                Release(mouse.leftButton); Release(keyboard.gKey); Time.timeScale = scale;
                Object.Destroy(camera.gameObject);
            }
        }
        [UnityTest] public IEnumerator IdleLookSetsFacingBeforeAttackAndMovementKeepsCameraHeading()
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.Broom); Arrange();
            InputSystem.AddDevice<Mouse>(); var keyboard = InputSystem.AddDevice<Keyboard>();
            var camera = new GameObject("Idle look camera").AddComponent<Camera>();
            var combat = shooter.GetComponent<NetworkCombat>();
            AttackExecutedEvent? execution = null;
            Action<AttackExecutedEvent> observe = value => execution = value;
            combat.AttackExecuted += observe;
            try
            {
                // Keep the pitched viewport ray on the throw axis so a floor hit cannot add lateral parallax.
                camera.transform.position = shooter.transform.position + new Vector3(6, 4.5f, 0);
                camera.transform.rotation = Quaternion.Euler(30, -90, 0);
                typeof(PlayerInputHandler).GetField("aimCamera", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(shooter.GetComponent<PlayerInputHandler>(), camera);
                combat.PublishMovementFacing(Vector3.back);
                for (var frame = 0; frame < 6; frame++) yield return null;
                Assert.That(combat.FacingDirection.z, Is.LessThan(-.99f), "Idle camera orbit must not override movement facing.");
                Press(keyboard.jKey); InputSystem.Update(); yield return null; Release(keyboard.jKey); InputSystem.Update();
                // LastExecution describes the latest attempt and can be cleared by a rejected request.
                yield return Until(() => execution.HasValue);
                Assert.That(execution.Value.Sequence, Is.GreaterThan(0));
                Assert.That(combat.FacingDirection.x, Is.LessThan(-.99f), "Attack must turn the character toward camera aim.");
                combat.PublishMovementFacing(Vector3.back);
                Assert.That(combat.FacingDirection.x, Is.LessThan(-.99f), "Movement must not override facing while attack pose is active.");
                yield return new WaitForSeconds(1.05f);
                combat.PublishMovementFacing(Vector3.back);
                Assert.That(combat.FacingDirection.z, Is.LessThan(-.99f), "Movement must resume driving facing once attack pose ends.");
                Press(keyboard.gKey); InputSystem.Update(); yield return null; Release(keyboard.gKey); InputSystem.Update();
                yield return Until(() => Dropped() != null);
                Assert.That(combat.FacingDirection.x, Is.LessThan(-.99f), "Throw must turn the character toward camera aim.");
                Assert.That(Dropped().FlightVelocity.x, Is.LessThan(-9));
            }
            finally { combat.AttackExecuted -= observe; Object.Destroy(camera.gameObject); }
        }
        private IEnumerator LegacyMeleeFeedback(bool buffed, bool elimination)
        {
            yield return Live(); target.GetComponent<NetworkCombat>().PublishMovementFacing(Vector3.right);
            if (buffed) yield return Equip(shooter, CombatPickupKind.Broom);
            Arrange(); Place(target, shooter.transform.position + Vector3.forward);
            target.gameObject.AddComponent<BoxCollider>(); Physics.SyncTransforms();
            if (elimination) Assert.That(target.TakeDamage(9), Is.True);
            var targetLife = target.LifeId;
            var expectedDamage = buffed && !elimination ? 2 : 1;
            var expectedOutcome = elimination ? HitOutcome.Elimination : buffed ? HitOutcome.Buffed : HitOutcome.Normal;
            var observed = new List<AttackExecutedEvent>();
            var impacts = new List<AttackExecutedEvent>();
            Action<AttackExecutedEvent> observer = hit => { if (hit.ShooterNetId == shooter.netId) observed.Add(hit); };
            Action<AttackExecutedEvent> impactObserver = hit => { if (hit.ShooterNetId == shooter.netId) impacts.Add(hit); };
            NetworkCombat.AttackObserved += observer;
            NetworkCombat.ImpactObserved += impactObserver;
            try
            {
                shooter.GetComponent<NetworkPlayer>().RequestAttack(Vector3.forward);
                yield return Until(() => confirmed.HasValue && observed.Count > 0);
                Assert.That(confirmed.Value.Outcome, Is.EqualTo(expectedOutcome));
                Assert.That(confirmed.Value.Damage, Is.EqualTo(expectedDamage));
                Assert.That(confirmed.Value.TargetNetId, Is.EqualTo(target.netId));
                Assert.That(confirmed.Value.TargetLifeId, Is.EqualTo(targetLife));
                Assert.That(target.CurrentHealth, Is.EqualTo(elimination ? 0 : 10 - expectedDamage));
                Assert.That(lifecycle.Session.ByParticipant(shooter.ParticipantId).DamageDealt, Is.EqualTo(expectedDamage));
                var feedback = Object.FindAnyObjectByType<CombatFeedbackPresenter>();
                yield return Until(() => feedback.LastHit == expectedOutcome && feedback.MarkerVisible);
                Assert.That(observed.Count, Is.EqualTo(1), "Host must publish only one action despite multiple target colliders.");
                if (buffed) Assert.That(impacts.Count, Is.EqualTo(1), "Delayed contact must publish exactly one impact on a listen host.");
                var resolved = buffed ? impacts[0] : observed[0];
                Assert.That(resolved.TargetNetId, Is.EqualTo(target.netId));
                Assert.That(resolved.Damage, Is.EqualTo(expectedDamage));
                Assert.That(resolved.Outcome, Is.EqualTo(expectedOutcome));
            }
            finally { NetworkCombat.AttackObserved -= observer; NetworkCombat.ImpactObserved -= impactObserver; }
        }
        [UnityTest] public IEnumerator LegacyMeleeHitPublishesTargetDamageAndHostMarker() => LegacyMeleeFeedback(false, false);
        [UnityTest] public IEnumerator LegacyBuffedMeleePublishesActualDamageOncePerTarget() => LegacyMeleeFeedback(true, false);
        [UnityTest] public IEnumerator LegacyMeleeEliminationPublishesClampedDamageAndKillMarker() => LegacyMeleeFeedback(true, true);
        [UnityTearDown] public IEnumerator Detach()
        {
            if (transport != null) transport.MessageToVirtual -= Observe;
            if (shooter != null) shooter.GetComponent<NetworkCombat>().HitConfirmed -= Hit;
            foreach (var cover in covers) if (cover != null) cover.enabled = true;
            yield break;
        }
        [UnityTest] public IEnumerator RangedCommandDealsExactDamageScoresAndConfirmsOnHud()
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.RangedWeapon); Arrange();
            yield return Until(() => shooter.GetComponent<NetworkShotIntentAdapter>().CanSubmit);
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
            yield return Until(() => target.CurrentHealth == 9 && confirmed.HasValue);
            Assert.That(confirmed.Value.Damage, Is.EqualTo(1)); Assert.That(confirmed.Value.Outcome, Is.EqualTo(HitOutcome.Normal));
            Assert.That(shooter.Ammunition, Is.EqualTo(11)); Assert.That(lifecycle.Session.ByParticipant(shooter.ParticipantId).DamageDealt, Is.EqualTo(1));
            var feedback = Object.FindAnyObjectByType<CombatFeedbackPresenter>();
            yield return Until(() => feedback.LastHit == HitOutcome.Normal);
            Assert.That(feedback.WeaponText, Does.Contain("GUN"));
        }
        [UnityTest] public IEnumerator ProjectileSpendsAmmoBeforeImpactAndCannotDamageImmediately()
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.RangedWeapon); Arrange();
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
            yield return Until(() => shooter.Ammunition == 11);
            Assert.That(target.CurrentHealth, Is.EqualTo(10), "A 6m shot must travel before dealing damage.");
            Assert.That(confirmed.HasValue, Is.False, "Acceptance is not hit confirmation.");
            Assert.That(shooter.GetComponent<NetworkShotIntentAdapter>().Outcome, Is.EqualTo(ShotOutcome.None), "An in-flight shot is not a miss.");
            yield return Until(() => target.CurrentHealth == 9 && confirmed.HasValue);
        }
        [UnityTest] public IEnumerator FR204_ChestCoverBlocksLaunchThenClearShotSucceeds() => MuzzleCover(false);
        [UnityTest] public IEnumerator FR204_MuzzleOverlapBlocksLaunchThenClearShotSucceeds() => MuzzleCover(true);
        private IEnumerator MuzzleCover(bool atMuzzle)
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.RangedWeapon);
            yield return Until(() => shooter.GetComponent<NetworkShotIntentAdapter>().CanSubmit);
            var scale = Time.timeScale; GameObject wall = null;
            try
            {
                Time.timeScale = 0;
                Place(shooter, new Vector3(0, 5, -3));
                var combat = shooter.GetComponent<NetworkCombat>(); combat.RequestFacing(Vector3.forward);
                var muzzle = combat.MuzzlePosition;
                Place(target, new Vector3(muzzle.x, 5, muzzle.z + 4));
                wall = GameObject.CreatePrimitive(PrimitiveType.Cube); wall.layer = 6;
                wall.transform.position = atMuzzle ? muzzle : shooter.transform.position + NetworkCombat.ShotMuzzleOffset;
                wall.transform.localScale = Vector3.one * .1f; Physics.SyncTransforms();
                shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => confirmed.HasValue);
                Assert.That(confirmed.Value.Outcome, Is.EqualTo(HitOutcome.BlockedByObstacle));
                Assert.That(target.CurrentHealth, Is.EqualTo(10)); Assert.That(shooter.Ammunition, Is.EqualTo(11));
                var ledger = lifecycle.Session.ByParticipant(shooter.ParticipantId);
                Assert.That(ledger.DamageDealt, Is.Zero); Assert.That(ledger.Kills, Is.Zero);
                Assert.That(combat.CooldownRemaining, Is.GreaterThan(0));
                Object.Destroy(wall); yield return null;
                yield return Until(() => combat.CooldownRemaining == 0);
                confirmed = null;
                shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => shooter.Ammunition == 10);
                Assert.That(target.CurrentHealth, Is.EqualTo(10)); Assert.That(confirmed.HasValue, Is.False);
                var simulation = (ServerCombatFlights)typeof(ServerMatchLifecycleController)
                    .GetField("combatFlights", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(lifecycle);
                simulation.Tick(.2f);
                yield return Until(() => confirmed.HasValue);
                Assert.That(target.CurrentHealth, Is.EqualTo(9)); Assert.That(ledger.DamageDealt, Is.EqualTo(1));
            }
            finally { Time.timeScale = scale; if (wall != null) Object.Destroy(wall); }
        }

        [UnityTest] public IEnumerator FR204_InsideRangeFixedStep() => MeasuredRange(-.01f, .02f);
        [UnityTest] public IEnumerator FR204_ExactRangeFixedStep() => MeasuredRange(0, .02f);
        [UnityTest] public IEnumerator FR204_OutsideRangeFixedStep() => MeasuredRange(.01f, .02f);
        [UnityTest] public IEnumerator FR204_InsideRangeClampedStep() => MeasuredRange(-.01f, .07f);
        [UnityTest] public IEnumerator FR204_ExactRangeClampedStep() => MeasuredRange(0, .07f);
        [UnityTest] public IEnumerator FR204_OutsideRangeClampedStep() => MeasuredRange(.01f, .07f);
        [UnityTest] public IEnumerator FR204_ElapsedClockCannotSkipFinalRangeSweep() => MeasuredRange(-.01f, .07f, true);

        private IEnumerator MeasuredRange(float beyondRange, float dt, bool delayFinalStep = false)
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.RangedWeapon);
            yield return Until(() => shooter.GetComponent<NetworkShotIntentAdapter>().CanSubmit);
            var scale = Time.timeScale;
            var combat = shooter.GetComponent<NetworkCombat>();
            var confirmations = 0; var impacts = 0;
            Action<HitConfirmedMessage> onConfirm = _ => confirmations++;
            Action<AttackExecutedEvent> onImpact = value => { if (value.ShooterNetId == shooter.netId) impacts++; };
            combat.HitConfirmed += onConfirm; NetworkCombat.ImpactObserved += onImpact;
            try
            {
                // Freeze automatic FixedUpdate only. Mirror still handles the ordinary owner command
                // and feedback; advance the actual round-owned simulator with measured intervals.
                Time.timeScale = 0;
                Place(shooter, new Vector3(0, 5, -15));
                combat.RequestFacing(Vector3.forward);
                var origin = combat.MuzzlePosition;
                const float radius = .04f;
                var range = (float)WeaponProfile.Ranged.Range;
                Place(target, new Vector3(origin.x, 5, origin.z + range + radius + .5f + beyondRange));
                foreach (var collider in target.GetComponentsInChildren<Collider>()) collider.enabled = false;
                // Box front is range + radius + offset from muzzle. Two identical colliders
                // must still produce a single authoritative HP/ledger/feedback effect.
                for (var index = 0; index < 2; index++)
                {
                    var box = target.gameObject.AddComponent<BoxCollider>();
                    box.center = new Vector3(0, origin.y - target.transform.position.y, 0);
                    box.size = Vector3.one;
                }
                Physics.SyncTransforms();
                var contactDistance = target.GetComponent<BoxCollider>().bounds.min.z - radius - origin.z;
                Assert.That(contactDistance, Is.EqualTo(range + beyondRange).Within(.00001f));
                Assert.That(Vector3.Distance(origin, target.transform.position), Is.GreaterThan(range),
                    "Target centre is outside range even for the inside-contact case.");
                shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => shooter.Ammunition == 11);
                Assert.That(combat.LastExecution.OriginX, Is.EqualTo(origin.x));
                Assert.That(combat.LastExecution.OriginZ, Is.EqualTo(origin.z));
                Assert.That(target.CurrentHealth, Is.EqualTo(10));
                Assert.That(confirmations, Is.Zero); Assert.That(impacts, Is.Zero);
                var ledger = lifecycle.Session.ByParticipant(shooter.ParticipantId);
                Assert.That(ledger.Character.NextShotAtSeconds, Is.GreaterThan(combat.LastExecution.ServerTime),
                    "Accepted ranged shot must record authoritative server cooldown.");
                Assert.That(ledger.DamageDealt, Is.Zero);
                var simulation = (ServerCombatFlights)typeof(ServerMatchLifecycleController)
                    .GetField("combatFlights", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(lifecycle);
                var steps = Mathf.CeilToInt(range / ((float)WeaponProfile.Ranged.ProjectileSpeed * dt));
                for (var index = 0; index < steps - 1; index++) simulation.Tick(dt);
                Assert.That(target.CurrentHealth, Is.EqualTo(10), "Contact belongs to the final range step.");
                if (delayFinalStep) yield return new WaitForSecondsRealtime(1.3f);
                simulation.Tick(dt);
                yield return Until(() => confirmations == 1 && impacts == 1);
                var hit = beyondRange <= 0;
                Assert.That(target.CurrentHealth, Is.EqualTo(hit ? 9 : 10));
                Assert.That(ledger.DamageDealt, Is.EqualTo(hit ? 1 : 0));
                Assert.That(ledger.Kills, Is.Zero);
                Assert.That(confirmed.Value.Outcome, Is.EqualTo(hit ? HitOutcome.Normal : HitOutcome.Missed));
                Assert.That(confirmed.Value.ImpactZ - origin.z, Is.EqualTo(Mathf.Min(contactDistance, range)).Within(.0001f));
                for (var index = 0; index < 3; index++) { simulation.Tick(dt); yield return null; }
                Assert.That(confirmations, Is.EqualTo(1)); Assert.That(impacts, Is.EqualTo(1));
                Assert.That(shooter.Ammunition, Is.EqualTo(11));
                Assert.That(ledger.DamageDealt, Is.EqualTo(hit ? 1 : 0));
                Assert.That(NetworkServer.spawned.Values.Any(i => i.GetComponent<NetworkLootItem>()?.IsBullet == true), Is.False);
            }
            finally
            {
                Time.timeScale = scale;
                combat.HitConfirmed -= onConfirm; NetworkCombat.ImpactObserved -= onImpact;
            }
        }

        [UnityTest] public IEnumerator ProductionPrefabEnablesRangedWithoutCommandLine()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/ArenaNetworkRoot.prefab");
            var config = new SerializedObject(prefab.GetComponent<ServerMatchLifecycleController>());
            Assert.That(config.FindProperty("enableRangedWeapons").boolValue, Is.True);
            Assert.That(config.FindProperty("countdownSeconds").floatValue, Is.EqualTo(10f));
            Assert.That(config.FindProperty("respawnSeconds").floatValue, Is.EqualTo(4f));
            Assert.That(config.FindProperty("targetKills").intValue, Is.EqualTo(0));
            Assert.That(config.FindProperty("stageCount").intValue, Is.EqualTo(MatchStageRules.TotalStages));
            Assert.That(config.FindProperty("matchDurationSeconds").floatValue, Is.EqualTo(60f));
            yield break;
        }
        private static NetworkLootItem Dropped() => NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>()).FirstOrDefault(i => i != null && i.IsDroppedWeapon);
        [UnityTest] public IEnumerator AutoPickupWithUnarmedThrowKey_KeepsFullSlipperWithoutLaunching()
        {
            yield return Live();
            InputSystem.AddDevice<Mouse>(); var keyboard = InputSystem.AddDevice<Keyboard>();
            var item = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>())
                .FirstOrDefault(i => i != null && i.Kind == CombatPickupKind.DamageBuff && !i.IsFlying)
                ?? CreatePickup(CombatPickupKind.DamageBuff, shooter.transform.position + Vector3.right * 4f);
            Assert.That(shooter.HasEquippedWeapon, Is.False);
            Assert.That(shooter.GetComponent<PlayerInputHandler>().CanCollectGameplayInput, Is.True);
            try
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.G)); InputSystem.Update();
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
                yield return null;
                Place(shooter, item.transform.position + Vector3.up * .74f);
                yield return Until(() => item == null);
                yield return null;
                Assert.That(shooter.HasEquippedWeapon, Is.True, "Auto-pickup equips nearby loot without pressing E.");
                Assert.That(shooter.GetComponent<NetworkCombat>().CurrentDamage, Is.EqualTo(2));
                Assert.That(shooter.Durability, Is.EqualTo(4));
                Assert.That(shooter.GetComponent<NetworkCombat>().CooldownRemaining, Is.Zero);
                Assert.That(shooter.GetComponent<NetworkCombat>().LastExecution.Sequence, Is.Zero);
                Assert.That(Dropped(), Is.Null, "An empty throw must not create a flight.");
            }
            finally { InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update(); }
        }
        [UnityTest] public IEnumerator OnlineAutoPickup_EarliestArrivalDuringCountdownWins_AndThrowerGraceBlocksInstantSelfRePickup()
        {
            // 1) Earliest arrival during Stage 1 (Slipper) Countdown beats a closer late entrant once live.
            confirmed = null; baseline = null; credential = default; covers.Clear(); transport.MessageToVirtual += Observe;
            yield return Host(); lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1, shotRangeMetres: 1.8,
                countdownDurationSeconds: 1.0, matchDurationSeconds: 60, respawnDelaySeconds: 3, spawnProtectionSeconds: .01,
                enableRangedWeapons: true, stageCount: MatchStageRules.TotalStages),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            Connect(2); yield return Until(() => server.Room.Count == 2);
            ReadyRemote(2, true); view.ReadyButton.onClick.Invoke(); yield return Until(() => view.StartButton.interactable);
            manager.RequestRoomStart(); yield return Until(() => NetworkClient.localPlayer != null);
            transport.SendFromVirtual(2, new ReadyMessage()); transport.SendFromVirtual(2, new AddPlayerMessage());
            yield return Until(() => lifecycle.Session != null && lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            shooter = NetworkClient.localPlayer.GetComponent<NetworkHealth>();
            target = NetworkServer.connections[2].identity.GetComponent<NetworkHealth>();
            typeof(MatchSessionRuntime).GetMethod("AdvanceOrEndStage", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(lifecycle.Session, new object[] { NetworkTime.localTime });
            lifecycle.PublishNow();
            yield return Until(() => lifecycle.Session.StageIndex == 1 && lifecycle.Session.Phase == MatchLifecyclePhase.Countdown
                && shooter.MatchPhase == MatchLifecyclePhase.Countdown && target.MatchPhase == MatchLifecyclePhase.Countdown);
            var island = ArenaTerrain.Islands[1];
            var spot = new Vector3((float)island.CenterX, (float)ArenaTerrain.Height(island.CenterX, island.CenterZ) + 1.05f, (float)island.CenterZ);
            var item = CreatePickup(CombatPickupKind.DamageBuff, spot);
            Place(shooter, spot + Vector3.right * 1.1f);
            Place(target, spot + Vector3.right * 5f);
            var contention = typeof(NetworkLootItem).GetField("contention", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(item);
            var arrivals = (System.Collections.Generic.Dictionary<ulong, ulong>)typeof(PickupContentionTracker)
                .GetField("arrivals", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(contention);
            var deadline = Time.realtimeSinceStartup + 2f;
            while (!arrivals.ContainsKey(shooter.netId) && Time.realtimeSinceStartup < deadline)
                yield return new WaitForFixedUpdate();
            Assert.That(arrivals.ContainsKey(shooter.netId), Is.True, "First entrant must be registered in contention before late entrant arrives.");
            Assert.That(arrivals.ContainsKey(target.netId), Is.False);
            Assert.That(lifecycle.Session.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown), "Precondition must complete before countdown ends.");
            Assert.That(item != null && !item.IsCollected, Is.True, "Countdown must not collect loot early.");
            Place(target, spot + Vector3.left * 0.2f);
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress && item == null);
            Assert.That(shooter.HasEquippedWeapon, Is.True, "Earliest arrival in radius must win over closer late entrant.");
            Assert.That(target.HasEquippedWeapon, Is.False);

            // 2) Thrower grace blocks instant self-re-pickup when thrown drop settles, then expires so thrower can recover it.
            Place(target, spot + Vector3.right * 8f);
            var combat = shooter.GetComponent<NetworkCombat>();
            combat.RequestFacing(Vector3.left);
            combat.RequestThrow();
            yield return Until(() => !shooter.HasEquippedWeapon && Dropped() != null);
            var drop = Dropped();
            yield return Until(() => !drop.IsFlying);
            Place(shooter, drop.transform.position + Vector3.up * .5f);
            for (var i = 0; i < 5; i++) yield return new WaitForFixedUpdate();
            Assert.That(drop != null && !drop.IsCollected, Is.True, "Thrower grace must block instant self-re-pickup.");
            Assert.That(shooter.HasEquippedWeapon, Is.False);
            yield return Until(() => drop == null && shooter.HasEquippedWeapon);
            Assert.That(shooter.WeaponKind, Is.EqualTo(WeaponKind.Slipper));
        }
        [UnityTest] public IEnumerator ThrowFollowsStationaryFacingRemovesGunOnceAndRecoversOriginalAmmo()
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.RangedWeapon); Arrange();
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, -1);
            yield return Until(() => shooter.Ammunition == 11); yield return new WaitForSeconds(1.05f);
            var combat = shooter.GetComponent<NetworkCombat>(); combat.RequestFacing(Vector3.left);
            yield return Until(() => combat.FacingDirection.x < -.99f);
            combat.RequestThrow(); combat.RequestThrow();
            yield return Until(() => !shooter.OwnsRangedWeapon && Dropped() != null);
            var drop = Dropped(); Assert.That(drop.FlightVelocity.x, Is.LessThan(-9));
            Assert.That(NetworkServer.spawned.Values.Count(i => i.GetComponent<NetworkLootItem>()?.IsDroppedWeapon == true), Is.EqualTo(1));
            yield return Until(() => !drop.IsFlying);
            Place(shooter, drop.transform.position + Vector3.up * .74f);
            shooter.GetComponent<NetworkPlayer>().RequestPickup(drop.netId);
            yield return Until(() => drop == null && shooter.OwnsRangedWeapon);
            Assert.That(shooter.Ammunition, Is.EqualTo(11)); Assert.That(shooter.WeaponMode, Is.EqualTo(WeaponMode.Ranged));
        }
        [UnityTest] public IEnumerator ThrowHitsOnceThenGroundItemNeverDealsContactDamage()
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.RangedWeapon);
            Assert.That(target.ApplyCombatPickup(CombatPickupKind.Broom), Is.True); Arrange();
            var combat = shooter.GetComponent<NetworkCombat>(); combat.RequestFacing(Vector3.forward); combat.RequestThrow();
            yield return Until(() => Dropped() != null && target.CurrentHealth == 9);
            Assert.That(shooter.OwnsRangedWeapon, Is.False); var drop = Dropped();
            yield return Until(() => !drop.IsFlying); Place(target, drop.transform.position + Vector3.up * .8f);
            yield return new WaitForSeconds(.25f); Assert.That(target.CurrentHealth, Is.EqualTo(9));
            Assert.That(lifecycle.Session.ByParticipant(shooter.ParticipantId).DamageDealt, Is.EqualTo(1));
        }
        [UnityTest] public IEnumerator BareHandsCannotThrowAndDeathCancelsPendingBullet()
        {
            yield return Live(); Arrange(); shooter.GetComponent<NetworkCombat>().RequestThrow(); yield return null; yield return null;
            Assert.That(Dropped(), Is.Null);
            yield return Equip(shooter, CombatPickupKind.RangedWeapon); Arrange();
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1); yield return Until(() => shooter.Ammunition == 11);
            shooter.TakeDamage(10); yield return new WaitForSeconds(.4f);
            Assert.That(target.CurrentHealth, Is.EqualTo(10));
        }
        [UnityTest] public IEnumerator OriginInsideWallOrTargetAndMultiColliderSweepStopAtFirstSolid()
        {
            yield return Live(); Arrange();
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube); wall.layer = 6; wall.transform.position = shooter.transform.position + NetworkCombat.ShotMuzzleOffset;
            Physics.SyncTransforms();
            var trace = ServerBallisticsResolver.Trace(shooter, wall.transform.position, Vector3.forward, 10);
            Assert.That(trace.Contact && trace.Blocked, Is.True); Object.Destroy(wall); yield return null;
            var extra = target.gameObject.AddComponent<BoxCollider>(); Physics.SyncTransforms();
            trace = ServerBallisticsResolver.Trace(shooter, target.transform.position, Vector3.forward, 10);
            Assert.That(trace.Contact, Is.True); Assert.That(trace.TargetNetId, Is.EqualTo(target.netId));
            Object.Destroy(extra);
        }
        [UnityTest] public IEnumerator AcceptedShotShowsGunAndRemoteDrivenPoseAndThrowHidesGun()
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.RangedWeapon); Arrange(); yield return null;
            var visual = shooter.GetComponentInChildren<BeanVisual>();
            Assert.That(visual.GunVisible, Is.True);
            var weaponLabel = GameObject.Find("Weapon").GetComponent<RectTransform>();
            Assert.That(weaponLabel.position.y, Is.LessThan(Screen.height * .25f), "Weapon controls belong near the lower screen edge.");
            var savedCapture = Time.captureDeltaTime;
            try
            {
                // Pin frame dt to 1/60s so a >0.26s GC/frame spike cannot skip the FishGun CombatPoseActive window.
                Time.captureDeltaTime = 1f / 60f;
                shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => visual.CombatPoseActive);
                yield return new WaitForSeconds(1.05f); shooter.GetComponent<NetworkCombat>().RequestThrow();
                yield return Until(() => !shooter.OwnsRangedWeapon); yield return null;
                Assert.That(visual.GunVisible, Is.False); Assert.That(visual.CombatPoseActive, Is.True);
            }
            finally { Time.captureDeltaTime = savedCapture; }
        }
        [UnityTest] public IEnumerator WallBlocksDamageButConsumesExactlyOneRoundAndCooldown()
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.RangedWeapon); Arrange();
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube); wall.layer = 6;
            wall.transform.position = new Vector3(0, 1, 0); wall.transform.localScale = new Vector3(3, 3, .2f); Physics.SyncTransforms();
            yield return Until(() => shooter.GetComponent<NetworkShotIntentAdapter>().CanSubmit);
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1); yield return Until(() => confirmed.HasValue);
            Assert.That(confirmed.Value.Outcome, Is.EqualTo(HitOutcome.BlockedByObstacle)); Assert.That(target.CurrentHealth, Is.EqualTo(10));
            var blockedCombat = shooter.GetComponent<NetworkCombat>();
            Assert.That(shooter.Ammunition, Is.EqualTo(11));
            Assert.That(lifecycle.Session.ByParticipant(shooter.ParticipantId).Character.NextShotAtSeconds, Is.GreaterThan(blockedCombat.LastExecution.ServerTime));
            Assert.That(lifecycle.Session.ByParticipant(shooter.ParticipantId).DamageDealt, Is.Zero); Object.Destroy(wall);
        }
        [UnityTest] public IEnumerator BuffedEliminationAwardsActualDamageAndDistinctKillFeedback()
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.Broom); Arrange(); Place(target, shooter.transform.position + Vector3.forward);
            Assert.That(target.TakeDamage(8), Is.True);
            yield return Until(() => shooter.GetComponent<NetworkShotIntentAdapter>().CanSubmit);
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1); yield return Until(() => confirmed.HasValue);
            Assert.That(confirmed.Value.Outcome, Is.EqualTo(HitOutcome.Elimination)); Assert.That(confirmed.Value.Damage, Is.EqualTo(2));
            var p = lifecycle.Session.ByParticipant(shooter.ParticipantId); Assert.That(p.Kills, Is.EqualTo(1)); Assert.That(p.DamageDealt, Is.EqualTo(2));
            Assert.That(lifecycle.Session.ByParticipant(target.ParticipantId).Deaths, Is.EqualTo(1));
        }
        private void GuestShot(int id, uint generation, ulong sequence, float aimDistance = 0)
        {
            ushort hash = 0; var found = false;
            for (var n = 0; n <= ushort.MaxValue; n++)
                if (RemoteProcedureCalls.GetDelegate((ushort)n)?.Method.Name.Contains("CmdSubmitShot") == true)
                { hash = (ushort)n; found = true; break; }
            Assert.That(found, Is.True);
            using (var writer = NetworkWriterPool.Get())
            {
                writer.Write(new ShotIntent { AimZ = -1, LifeId = target.LifeId, Timestamp = NetworkTime.localTime, Sequence = sequence, BindingGeneration = generation, AimDistance = aimDistance });
                transport.SendFromVirtual(id, new CommandMessage { netId = target.netId, componentIndex = target.GetComponent<NetworkShotIntentAdapter>().ComponentIndex,
                    functionHash = hash, payload = writer.ToArraySegment() });
            }
        }
        [UnityTest] public IEnumerator InvalidCursorDistanceCannotSpendAmmoOrLaunchAndValidDistanceStillHits()
        {
            yield return Live(); yield return Equip(target, CombatPickupKind.RangedWeapon); Arrange();
            var fence = 0; NetworkServer.RegisterHandler<BallisticsFixtureFence>((_, value) => fence = value.Value);
            ulong sequence = 0;
            foreach (var distance in new[] { float.NaN, float.PositiveInfinity, -1f, 31f })
                GuestShot(2, target.BindingGeneration, ++sequence, distance);
            transport.SendFromVirtual(2, new BallisticsFixtureFence { Value = 1 });
            yield return Until(() => fence == 1);
            Assert.That(target.Ammunition, Is.EqualTo(12));
            Assert.That(target.GetComponent<NetworkCombat>().CooldownRemaining, Is.Zero);
            Assert.That(NetworkServer.spawned.Values.Any(i => i.GetComponent<NetworkLootItem>()?.IsBullet == true), Is.False);
            GuestShot(2, target.BindingGeneration, ++sequence, 6);
            yield return Until(() => target.Ammunition == 11 && shooter.CurrentHealth == 9);
        }
        private void GuestCombat(string method, ShotIntent intent, uint? identity = null)
        {
            ushort hash = 0; var found = false;
            for (var n = 0; n <= ushort.MaxValue; n++)
                if (RemoteProcedureCalls.GetDelegate((ushort)n)?.Method.Name.Contains(method) == true) { hash = (ushort)n; found = true; break; }
            Assert.That(found, Is.True);
            using (var writer = NetworkWriterPool.Get())
            {
                writer.Write(intent);
                transport.SendFromVirtual(2, new CommandMessage { netId = identity ?? target.netId,
                    componentIndex = target.GetComponent<NetworkCombat>().ComponentIndex, functionHash = hash, payload = writer.ToArraySegment() });
            }
        }
        private ShotIntent GuestIntent(ulong sequence, float x = 0, float z = -1) => new ShotIntent
        { LifeId = target.LifeId, BindingGeneration = target.BindingGeneration, Sequence = sequence, Timestamp = NetworkTime.localTime, AimX = x, AimZ = z };
        [UnityTest] public IEnumerator GuestThrowRejectsBadBindingLifeReplayAndBroadcastsExactlyOnce()
        {
            yield return Live(); yield return Equip(target, CombatPickupKind.RangedWeapon); Arrange();
            var invalid = GuestIntent(1); invalid.BindingGeneration++; GuestCombat("CmdThrow", invalid);
            invalid = GuestIntent(2); invalid.LifeId++; GuestCombat("CmdThrow", invalid);
            invalid = GuestIntent(3); invalid.Timestamp -= 1; GuestCombat("CmdThrow", invalid);
            yield return null; yield return null; Assert.That(target.OwnsRangedWeapon, Is.True); Assert.That(Dropped(), Is.Null);
            var observed = 0; Action<AttackExecutedEvent> handler = value => { if (value.ShooterNetId == target.netId && value.IsThrow) observed++; };
            NetworkCombat.AttackObserved += handler;
            try
            {
                GuestCombat("CmdFacing", GuestIntent(1, 0, -1));
                GuestCombat("CmdThrow", GuestIntent(4)); GuestCombat("CmdThrow", GuestIntent(4));
                yield return Until(() => !target.OwnsRangedWeapon && observed == 1 && Dropped() != null);
                Assert.That(Dropped().FlightVelocity.z, Is.LessThan(-9));
                yield return Until(() => shooter.CurrentHealth == 9); yield return new WaitForSeconds(.2f);
                Assert.That(observed, Is.EqualTo(1)); Assert.That(shooter.CurrentHealth, Is.EqualTo(9));
            }
            finally { NetworkCombat.AttackObserved -= handler; }
        }
        [UnityTest] public IEnumerator BulletNeverDamagesReplacementLife()
        {
            yield return Live(.05, protection: .05); yield return Equip(shooter, CombatPickupKind.RangedWeapon); Arrange();
            var scale = Time.timeScale;
            try
            {
                Time.timeScale = 0;
                shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => shooter.Ammunition == 11);
                var oldLife = target.LifeId; Assert.That(target.TakeDamage(10), Is.True);
                yield return Until(() => target.LifeId == oldLife + 1 && target.CanBeDamaged);
                Assert.That(target.IsSpawnProtected, Is.False); Arrange();
                var simulation = (ServerCombatFlights)typeof(ServerMatchLifecycleController)
                    .GetField("combatFlights", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(lifecycle);
                simulation.Tick(.3f);
                Assert.That(target.CurrentHealth, Is.EqualTo(10));
                Assert.That(lifecycle.Session.ByParticipant(shooter.ParticipantId).DamageDealt, Is.Zero);
                yield return Until(() => shooter.GetComponent<NetworkCombat>().CooldownRemaining == 0);
                shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
                yield return Until(() => shooter.Ammunition == 10);
                simulation.Tick(.3f);
                Assert.That(target.CurrentHealth, Is.EqualTo(9));
                Assert.That(lifecycle.Session.ByParticipant(shooter.ParticipantId).DamageDealt, Is.EqualTo(1));
                Assert.That(lifecycle.Session.ByParticipant(target.ParticipantId).Deaths, Is.EqualTo(1));
            }
            finally { Time.timeScale = scale; }
        }
        [UnityTest] public IEnumerator VoidDropIsRemovedAndRoundTeardownDestroysFlights()
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.DamageBuff); Arrange();
            shooter.GetComponent<NetworkCombat>().RequestThrow(); yield return Until(() => Dropped() != null);
            var drop = Dropped(); drop.transform.position = new Vector3(0, -11, 0); yield return Until(() => drop == null);
            yield return Equip(shooter, CombatPickupKind.RangedWeapon); Arrange();
            yield return new WaitForSeconds(1.05f); shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, -1);
            yield return Until(() => shooter.Ammunition == 11);
            lifecycle.ResetForLobby(); yield return null;
            Assert.That(NetworkServer.spawned.Values.Any(i => i.GetComponent<NetworkLootItem>() != null), Is.False);
        }
        [UnityTest] public IEnumerator FiniteClubLastHitKeepsTwoDamageAndBreaksWithoutPickup()
        {
            yield return Live(); target.GetComponent<NetworkCombat>().PublishMovementFacing(Vector3.right); Arrange(); Place(target, shooter.transform.position + Vector3.forward);
            Assert.That(shooter.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.Broom, 0, 1, 0)), Is.True);
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
            yield return Until(() => confirmed.HasValue);
            Assert.That(target.CurrentHealth, Is.EqualTo(8)); Assert.That(confirmed.Value.Damage, Is.EqualTo(2));
            Assert.That(shooter.Durability, Is.Zero); Assert.That(shooter.HasEquippedWeapon, Is.False);
            yield return Until(() => !shooter.GetComponentInChildren<BeanVisual>().CombatPoseActive);
            yield return null;
            Assert.That(shooter.GetComponentInChildren<BeanVisual>().WeaponVisible, Is.False);
            shooter.GetComponent<NetworkCombat>().RequestThrow(); yield return null;
            Assert.That(Dropped(), Is.Null);
        }
        [UnityTest] public IEnumerator EmptyGunRejectsSecondPickupAndLegacyToggleWithoutConsumingWorldItem()
        {
            yield return Live(); Arrange();
            Assert.That(shooter.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.RangedWeapon, 0, 0)), Is.True);
            var item = CreatePickup(CombatPickupKind.Broom, shooter.transform.position);
            Place(shooter, item.transform.position + Vector3.up * .74f);
            Assert.That(item.TryCollectServer(shooter.GetComponent<NetworkPlayer>()), Is.False);
            Assert.That(item.IsCollected, Is.False); Assert.That(shooter.OwnsRangedWeapon, Is.True);
            shooter.GetComponent<NetworkPlayer>().RequestWeaponSwitch();
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1); yield return null; yield return null;
            Assert.That(shooter.Ammunition, Is.Zero); Assert.That(shooter.WeaponMode, Is.EqualTo(WeaponMode.Ranged));
            Assert.That(shooter.GetComponent<NetworkCombat>().CooldownRemaining, Is.Zero);
        }
        [UnityTest] public IEnumerator ReplenishmentAccumulatesPlayerSizedWavesWithoutAmmoAndStopsAtEnd()
        {
            yield return Live(3, .2);
            yield return Until(()=>NetworkServer.spawned.Values.Count(i=>i.GetComponent<NetworkLootItem>()!=null)==4);
            var items=NetworkServer.spawned.Values.Select(i=>i.GetComponent<NetworkLootItem>()).Where(i=>i!=null).ToArray();
            Assert.That(items.All(i=>i.Kind!=CombatPickupKind.Ammo),Is.True);
            for(var i=0;i<items.Length;i++) for(var j=i+1;j<items.Length;j++)
                Assert.That(Vector2.Distance(new Vector2(items[i].transform.position.x,items[i].transform.position.z),
                    new Vector2(items[j].transform.position.x,items[j].transform.position.z)),Is.GreaterThanOrEqualTo(2));
            yield return Until(() => NetworkServer.spawned.Values.Count(i=>i.GetComponent<NetworkLootItem>()!=null) > 4);
            Assert.That(NetworkServer.spawned.Values.Count(i=>i.GetComponent<NetworkLootItem>()!=null),Is.EqualTo(6));
            Assert.That(items.All(item => item != null && !item.IsCollected), Is.True, "Later waves must preserve earlier items.");
            lifecycle.ResetForLobby(); yield return new WaitForSeconds(.6f);
            Assert.That(NetworkServer.spawned.Values.Any(i=>i.GetComponent<NetworkLootItem>()!=null),Is.False);
        }
        private IEnumerator ResumeGuestDuringFlight(NetworkLootItem flight)
        {
            var actor = target.netIdentity; var life = target.LifeId; var generation = target.BindingGeneration;
            var position = flight.transform.position; var velocity = flight.FlightVelocity;
            Assert.That(flight.IsFlying, Is.True);
            Assert.That(velocity.sqrMagnitude, Is.GreaterThan(0));
            transport.DisconnectVirtual(2); yield return Until(() => !NetworkServer.connections.ContainsKey(2));
            transport.ConnectResumeVirtual(5); yield return Until(() => NetworkServer.connections.ContainsKey(5));
            transport.SendFromVirtual(5, new ReconnectAttemptMessage { Value = new ReconnectAttemptRequest { Version = ReconnectProtocol.Version,
                RoomCode = credential.RoomCode, RoomInstanceId = credential.RoomInstanceId, PlayerSessionId = credential.PlayerSessionId, UserId = credential.UserId,
                ReconnectToken = credential.ReconnectToken, RequestId = Guid.NewGuid().ToString("N") } });
            transport.SendFromVirtual(5, new ReadyMessage()); yield return Until(() => baseline != null);
            Assert.That(baseline.Version, Is.EqualTo(ReconnectProtocol.Version));
            Assert.That(baseline.BindingGeneration, Is.GreaterThan(generation));
            Assert.That(target.LifeId, Is.EqualTo(life));
            Assert.That(target.CanAct, Is.False, "Rebind must remain input-locked before the exact ACK.");
            var saved = baseline.Loot.Single(item => item.NetId == flight.netId);
            Assert.That(saved.IsFlying && saved.IsDroppedWeapon && !saved.IsBullet, Is.True);
            Assert.That(saved.ActorNetId, Is.EqualTo(flight.FlightActor));
            Assert.That(saved.Sequence, Is.EqualTo(flight.FlightSequence));
            Assert.That(Vector3.Distance(new Vector3(saved.X, saved.Y, saved.Z), position), Is.LessThan(.001f));
            Assert.That(Vector3.Distance(new Vector3(saved.VelocityX, saved.VelocityY, saved.VelocityZ), velocity), Is.LessThan(.001f));
            Assert.That(saved.Kind, Is.EqualTo(flight.Kind));
            Assert.That(saved.Ammunition, Is.EqualTo(flight.StoredAmmo));
            Assert.That(saved.Durability, Is.EqualTo(flight.StoredDurability));
            Assert.That(saved.NextAttackAt, Is.EqualTo(flight.StoredDeadline));
            var row = baseline.Participants.Single(p => p.PlayerSessionId == credential.PlayerSessionId);
            var character = lifecycle.Session.ByParticipant(target.ParticipantId).Character;
            Assert.That(row.LifeId, Is.EqualTo(life));
            Assert.That(row.Weapon, Is.EqualTo(target.WeaponMode));
            Assert.That(row.Ammunition, Is.EqualTo(target.Ammunition));
            Assert.That(row.Durability, Is.EqualTo(target.Durability));
            Assert.That(row.NextShotAt, Is.EqualTo(character.NextShotAtSeconds));
            transport.SendFromVirtual(5, new ReconnectAckMessage { Value = new MatchBaselineAckMessage { PlayerSessionId = baseline.PlayerSessionId,
                SnapshotId = baseline.SnapshotId, MatchSessionId = baseline.MatchSessionId, StateRevision = baseline.StateRevision, BindingGeneration = baseline.BindingGeneration } });
            yield return Until(() => target.CanAct);
            Assert.That(target.BindingGeneration, Is.EqualTo(baseline.BindingGeneration));
            Assert.That(NetworkServer.connections[5].identity, Is.SameAs(actor));
            Assert.That(flight.IsFlying, Is.True, "Network handshake must not advance the paused physics fixture.");
        }

        [UnityTest] public IEnumerator TargetReconnectDuringThrowRestoresFlightAndAttributesOneElimination()
        {
            yield return Live(respawn: 30); Arrange();
            Assert.That(shooter.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.RangedWeapon, 7, 0)), Is.True);
            var deadline = NetworkTime.localTime + 10;
            Assert.That(target.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.DamageBuff, 0, 3, deadline)), Is.True);
            Assert.That(target.TakeDamage(9), Is.True);
            var generation = shooter.BindingGeneration; var victimLife = target.LifeId;
            var hits = 0;
            Action<HitConfirmedMessage> observe = _ => hits++;
            var combat = shooter.GetComponent<NetworkCombat>(); combat.HitConfirmed += observe;
            var previousScale = Time.timeScale;
            try
            {
                combat.RequestFacing(Vector3.forward); combat.RequestThrow();
                yield return Until(() => Dropped() != null);
                var flight = Dropped(); var origin = flight.transform.position;
                yield return Until(() => flight != null && flight.transform.position != origin);
                Assert.That(target.CurrentHealth, Is.EqualTo(1), "The fixture must disconnect before impact.");
                // Pause fixed-step physics only; real Mirror disconnect/rebind/ACK messages keep pumping.
                Time.timeScale = 0;
                Assert.That(flight.StoredAmmo, Is.EqualTo(7));
                yield return ResumeGuestDuringFlight(flight);
                var row = baseline.Participants.Single(p => p.PlayerSessionId == credential.PlayerSessionId);
                Assert.That(row.CurrentHp, Is.EqualTo(1)); Assert.That(row.Durability, Is.EqualTo(3));
                Assert.That(row.WeaponKind, Is.EqualTo(WeaponKind.Slipper));
                Assert.That(row.ProtectionUntil, Is.EqualTo(target.ProtectionUntil));
                Assert.That(row.NextShotAt, Is.EqualTo(deadline));
                Assert.That(shooter.BindingGeneration, Is.EqualTo(generation), "Only the target rebinds; the flight's attacker remains valid.");
                Time.timeScale = previousScale;
                yield return Until(() => target.CurrentHealth == 0 && confirmed.HasValue && !flight.IsFlying);
                var attacker = lifecycle.Session.ByParticipant(shooter.ParticipantId);
                var victim = lifecycle.Session.ByParticipant(target.ParticipantId);
                Assert.That(confirmed.Value.Outcome, Is.EqualTo(HitOutcome.Elimination));
                Assert.That(confirmed.Value.TargetLifeId, Is.EqualTo(victimLife));
                Assert.That(confirmed.Value.Sequence, Is.EqualTo(flight.FlightSequence));
                Assert.That(confirmed.Value.Damage, Is.EqualTo(1));
                Assert.That(attacker.Kills, Is.EqualTo(1)); Assert.That(attacker.DamageDealt, Is.EqualTo(1));
                Assert.That(victim.Deaths, Is.EqualTo(1)); Assert.That(hits, Is.EqualTo(1));
                Assert.That(flight.StoredAmmo, Is.EqualTo(7), "In-flight baseline restoration must not refill the dropped gun.");
                for (var frame = 0; frame < 5; frame++) yield return new WaitForFixedUpdate();
                Assert.That(target.CurrentHealth, Is.Zero); Assert.That(victim.Deaths, Is.EqualTo(1));
                Assert.That(attacker.Kills, Is.EqualTo(1)); Assert.That(attacker.DamageDealt, Is.EqualTo(1));
                Assert.That(hits, Is.EqualTo(1), "A settled throw cannot confirm or score the impact twice.");
            }
            finally { Time.timeScale = previousScale; if (combat != null) combat.HitConfirmed -= observe; }
        }

        [UnityTest] public IEnumerator AttackerReconnectDuringThrowDoesNotReauthorizeOldGenerationImpact()
        {
            yield return Live(); Arrange();
            Assert.That(target.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.RangedWeapon, 7, 0)), Is.True);
            var previousScale = Time.timeScale;
            try
            {
                GuestCombat("CmdFacing", GuestIntent(1)); GuestCombat("CmdThrow", GuestIntent(1));
                yield return Until(() => Dropped() != null);
                var flight = Dropped(); var origin = flight.transform.position;
                yield return Until(() => flight != null && flight.transform.position != origin);
                Assert.That(shooter.CurrentHealth, Is.EqualTo(10), "Disconnect must precede the old-generation impact.");
                Time.timeScale = 0;
                yield return ResumeGuestDuringFlight(flight);
                Assert.That(target.HasEquippedWeapon, Is.False);
                Assert.That(flight.StoredAmmo, Is.EqualTo(7));
                Time.timeScale = previousScale;
                yield return Until(() => !flight.IsFlying);
                Assert.That(shooter.CurrentHealth, Is.EqualTo(10), "Rebinding the attacker must not authorize its old-generation flight.");
                var attacker = lifecycle.Session.ByParticipant(target.ParticipantId);
                Assert.That(attacker.Kills, Is.Zero); Assert.That(attacker.DamageDealt, Is.Zero);
                // The reconnected generation can still fire a fresh intent after the preserved cooldown.
                yield return Until(() => target.GetComponent<NetworkCombat>().CooldownRemaining == 0);
                Assert.That(target.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.RangedWeapon, 7, 0)), Is.True);
                GuestShot(5, baseline.BindingGeneration, 1);
                yield return Until(() => shooter.CurrentHealth == 9);
                Assert.That(target.Ammunition, Is.EqualTo(6));
                Assert.That(attacker.DamageDealt, Is.EqualTo(1)); Assert.That(attacker.Kills, Is.Zero);
                for (var frame = 0; frame < 5; frame++) yield return new WaitForFixedUpdate();
                Assert.That(shooter.CurrentHealth, Is.EqualTo(9)); Assert.That(attacker.DamageDealt, Is.EqualTo(1));
            }
            finally { Time.timeScale = previousScale; }
        }

        [UnityTest] public IEnumerator ReconnectBaselineKeepsWeaponAmmoAndFencesFireUntilExactAck()
        {
            yield return Live(); yield return Equip(target, CombatPickupKind.RangedWeapon); Arrange();
            GuestShot(2, target.BindingGeneration, 1); yield return Until(() => shooter.CurrentHealth == 9);
            Arrange();
            var actor = target.netIdentity; var life = target.LifeId;
            transport.DisconnectVirtual(2); yield return Until(() => !NetworkServer.connections.ContainsKey(2));
            yield return new WaitForSeconds(1.05f);
            transport.ConnectResumeVirtual(5); yield return Until(() => NetworkServer.connections.ContainsKey(5));
            transport.SendFromVirtual(5, new ReconnectAttemptMessage { Value = new ReconnectAttemptRequest { Version = ReconnectProtocol.Version,
                RoomCode = credential.RoomCode, RoomInstanceId = credential.RoomInstanceId, PlayerSessionId = credential.PlayerSessionId, UserId = credential.UserId,
                ReconnectToken = credential.ReconnectToken, RequestId = Guid.NewGuid().ToString("N") } });
            transport.SendFromVirtual(5, new ReadyMessage()); yield return Until(() => baseline != null);
            var row = baseline.Participants.Single(p => p.PlayerSessionId == credential.PlayerSessionId);
            Assert.That(row.Weapon, Is.EqualTo(WeaponMode.Ranged)); Assert.That(row.Ammunition, Is.EqualTo(11)); Assert.That(row.DamageBonus, Is.Zero);
            Assert.That(row.LifeId, Is.EqualTo(life)); Assert.That(target.GetComponent<NetworkCombat>().CurrentDamage, Is.EqualTo(1));
            var fence = 0; NetworkServer.RegisterHandler<BallisticsFixtureFence>((_, value) => fence = value.Value);
            GuestShot(5, baseline.BindingGeneration, 999); transport.SendFromVirtual(5, new BallisticsFixtureFence { Value = 1 });
            yield return Until(() => fence == 1); Assert.That(target.Ammunition, Is.EqualTo(11)); Assert.That(shooter.CurrentHealth, Is.EqualTo(9));
            transport.SendFromVirtual(5, new ReconnectAckMessage { Value = new MatchBaselineAckMessage { PlayerSessionId = baseline.PlayerSessionId,
                SnapshotId = baseline.SnapshotId, MatchSessionId = baseline.MatchSessionId, StateRevision = baseline.StateRevision, BindingGeneration = baseline.BindingGeneration } });
            yield return Until(() => target.CanAct);
            GuestShot(5, baseline.BindingGeneration - 1, 9999); GuestShot(5, baseline.BindingGeneration, 1);
            yield return Until(() => target.Ammunition == 10 && shooter.CurrentHealth == 8);
            Assert.That(NetworkServer.connections[5].identity, Is.SameAs(actor));
        }

        [UnityTest] public IEnumerator OnlineSprintThrow_UsesServerSprintStateToLaunchWeaponFaster()
        {
            yield return Live(); Arrange();
            var controller = shooter.GetComponent<PlayerController>();
            var wasEnabled = controller.enabled;
            controller.enabled = false;
            try
            {
                Assert.That(shooter.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.RangedWeapon, 5, 0)), Is.True);
                var combat = shooter.GetComponent<NetworkCombat>();
                combat.RequestFacing(Vector3.back);
                combat.RequestThrow();
                yield return Until(() => Dropped() != null);
                var normalDrop = Dropped();
                var normalSpeed = new Vector2(normalDrop.VelocityX, normalDrop.VelocityZ).magnitude;
                Assert.That(normalSpeed, Is.EqualTo((float)SprintRules.BaseThrowSpeed).Within(0.1f));
                NetworkServer.Destroy(normalDrop.gameObject);
                yield return Until(() => Dropped() == null);

                yield return new WaitForSeconds(1.05f);
                Assert.That(shooter.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.RangedWeapon, 5, 0)), Is.True);
                var movement = shooter.GetComponent<SmallArena.Server.Simulation.ServerPlayerMovement>();
                var netMove = shooter.GetComponent<NetworkMovement>();
                yield return Until(() => { netMove.SubmitInput(Vector2.down, false, sprint: true); return movement.IsSprinting; });
                combat.RequestFacing(Vector3.back);
                combat.RequestThrow();
                yield return Until(() => Dropped() != null);
                var sprintDrop = Dropped();
                var sprintSpeed = new Vector2(sprintDrop.VelocityX, sprintDrop.VelocityZ).magnitude;
                Assert.That(sprintSpeed, Is.EqualTo((float)SprintRules.ThrowSpeed(true)).Within(0.1f));
                Assert.That(sprintSpeed, Is.GreaterThan(normalSpeed));
            }
            finally { if (controller != null) controller.enabled = wasEnabled; }
        }

        [UnityTest] public IEnumerator FiveStageMatch_TeleportsToActiveIslandShowsPrepBannerAndEnforcesPerStageLoot()
        {
            confirmed = null; baseline = null; credential = default; covers.Clear(); transport.MessageToVirtual += Observe;
            yield return Host(); lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1, shotRangeMetres: 1.8,
                countdownDurationSeconds: .25, matchDurationSeconds: 3.6, respawnDelaySeconds: 4, spawnProtectionSeconds: .01,
                enableRangedWeapons: true, stageCount: 5),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            Connect(2); yield return Until(() => server.Room.Count == 2 && credential.ReconnectToken != null);
            ReadyRemote(2, true); view.ReadyButton.onClick.Invoke(); yield return Until(() => view.StartButton.interactable);
            manager.RequestRoomStart(); yield return Until(() => NetworkClient.localPlayer != null);
            transport.SendFromVirtual(2, new ReadyMessage()); transport.SendFromVirtual(2, new AddPlayerMessage());
            var lifecycleHud = Object.FindAnyObjectByType<MatchLifecycleHudView>();
            yield return Until(() => lifecycle.Session != null && lifecycle.Session.Phase == MatchLifecyclePhase.Countdown && lifecycleHud != null && lifecycleHud.State != null);
            shooter = NetworkClient.localPlayer.GetComponent<NetworkHealth>();
            target = NetworkServer.connections[2].identity.GetComponent<NetworkHealth>();

            // Stage 1 (Đảo Tát): banner shows island name, players on Islands[0], NO weapons spawn during play.
            yield return null;
            Assert.That(lifecycleHud.StageBannerVisible, Is.True);
            Assert.That(lifecycleHud.StageBannerTitle, Does.Contain("Đảo Tát"));
            Assert.That(ArenaTerrain.Islands[0].Contains(shooter.transform.position.x, shooter.transform.position.z), Is.True);
            Assert.That(ArenaTerrain.Islands[0].Contains(target.transform.position.x, target.transform.position.z), Is.True);
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            yield return new WaitForSeconds(.35f);
            Assert.That(NetworkServer.spawned.Values.Any(i => i.GetComponent<NetworkLootItem>() != null), Is.False, "Đảo Tát must not spawn any weapons.");

            // Stage 2 (Đảo Dép): teleports to Islands[1], banner shows Đảo Dép, spawns Slippers on Islands[1].
            yield return Until(() => lifecycle.Session.StageIndex == 1 && lifecycle.Session.Phase == MatchLifecyclePhase.Countdown);
            yield return null;
            Assert.That(lifecycleHud.StageBannerTitle, Does.Contain("Đảo Dép"));
            Assert.That(ArenaTerrain.Islands[1].Contains(shooter.transform.position.x, shooter.transform.position.z), Is.True);
            Assert.That(ArenaTerrain.Islands[1].Contains(target.transform.position.x, target.transform.position.z), Is.True);
            yield return Until(() => lifecycle.Session.StageIndex == 1 && lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            yield return Until(() => NetworkServer.spawned.Values.Any(i => i.GetComponent<NetworkLootItem>()?.Kind == CombatPickupKind.DamageBuff));
            var stage2Loot = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>()).Where(i => i != null).ToArray();
            Assert.That(stage2Loot.All(i => i.Kind == CombatPickupKind.DamageBuff && ArenaTerrain.Islands[1].Contains(i.transform.position.x, i.transform.position.z)), Is.True);

            // Stage 3 (Đảo Chổi): clears old slippers, teleports to Islands[2], spawns only Broom.
            yield return Until(() => lifecycle.Session.StageIndex == 2 && lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            Assert.That(ArenaTerrain.Islands[2].Contains(shooter.transform.position.x, shooter.transform.position.z), Is.True);
            Assert.That(NetworkServer.spawned.Values.Any(i => i.GetComponent<NetworkLootItem>() != null), Is.False,
                "A 3.6s accelerated stage cannot reach the authoritative 8s broom spawn deadline.");

            // Stage 4 (Đảo Súng): teleports to Islands[3], spawns only FishGun.
            yield return Until(() => lifecycle.Session.StageIndex == 3 && lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            Assert.That(ArenaTerrain.Islands[3].Contains(shooter.transform.position.x, shooter.transform.position.z), Is.True);
            Assert.That(NetworkServer.spawned.Values.Any(i => i.GetComponent<NetworkLootItem>() != null), Is.False,
                "A 3.6s accelerated stage cannot reach the authoritative 8s gun spawn deadline.");

            // Stage 5 (Đảo Tổng Lực): teleports to Islands[4] and ends match after Stage 5 finishes.
            yield return Until(() => lifecycle.Session.StageIndex == 4 && lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            Assert.That(ArenaTerrain.Islands[4].Contains(shooter.transform.position.x, shooter.transform.position.z), Is.True);
            Assert.That(lifecycle.Session.CurrentStageDurationSeconds, Is.EqualTo(5.4).Within(1e-9));
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.Ended);
            Assert.That(lifecycle.ReplicatedState.StageIndex, Is.EqualTo(4));
        }

        [UnityTest] public IEnumerator SlipperCharge_MenuInvalidationCancelsServerTimer() => ChargeInvalidation(0);
        [UnityTest] public IEnumerator SlipperCharge_FocusLossCancelsServerTimer() => ChargeInvalidation(1);
        [UnityTest] public IEnumerator SlipperCharge_DisablingInputCancelsServerTimer() => ChargeInvalidation(2);
        [UnityTest] public IEnumerator SlipperCharge_ChangedBindingCancelsServerTimer() => ChargeInvalidation(3);
        private IEnumerator ChargeInvalidation(int cause)
        {
            yield return Live(); Arrange();
            var mouse = InputSystem.AddDevice<Mouse>(); InputSystem.AddDevice<Keyboard>();
            var input = shooter.GetComponent<PlayerInputHandler>();
            var chargeInput = shooter.GetComponent<NetworkCombatInput>();
            var combat = shooter.GetComponent<NetworkCombat>();
            var timer = typeof(NetworkCombat).GetField("chargeLifeId", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(shooter.ApplyCombatPickup(CombatPickupKind.DamageBuff), Is.True);
            yield return Until(() => input.CanCollectGameplayInput);
            Press(mouse.rightButton); InputSystem.Update();
            yield return Until(() => chargeInput.IsChargingSlipper && (long)timer.GetValue(combat) == shooter.LifeId);
            if (cause == 0) input.SetMenuInputBlocked(true);
            else if (cause == 1) input.SendMessage("OnApplicationFocus", false);
            else if (cause == 2) chargeInput.enabled = false;
            else
            {
                var keys = ClientKeybindService.Shared;
                var binding = ClientKeybindService.Entries.Single(e => e.Id == "charge");
                var previous = keys.GetEffectivePath(binding);
                try { Assert.That(keys.TrySetBinding(binding, "<Keyboard>/k", out var error), Is.True, error); }
                finally { keys.TrySetBinding(binding, previous, out _); }
            }
            yield return new WaitForSecondsRealtime(1.3f);
            Assert.That(chargeInput.IsChargingSlipper, Is.False);
            Assert.That((long)timer.GetValue(combat), Is.Zero, "Invalidating local input must also cancel the authoritative charge.");
            Assert.That(shooter.Durability, Is.EqualTo(4)); Assert.That(Dropped(), Is.Null);
            Release(mouse.rightButton); InputSystem.Update();
            if (cause == 0) input.SetMenuInputBlocked(false);
            else if (cause == 1) input.SendMessage("OnApplicationFocus", true);
            else if (cause == 2) chargeInput.enabled = true;
            yield return Until(() => input.CanCollectGameplayInput);
            combat.RequestFacing(Vector3.left); combat.RequestThrow();
            yield return Until(() => Dropped() != null);
            Assert.That(combat.LastExecution.ChargeFraction, Is.Zero, "A quick throw after resuming cannot inherit the canceled charge.");
        }

        [UnityTest] public IEnumerator SlipperCharge_CancelRejectsWrongLifeBindingAgeAndReplay()
        {
            yield return Live(); Arrange(); yield return Equip(target, CombatPickupKind.DamageBuff);
            var combat = target.GetComponent<NetworkCombat>();
            var timer = typeof(NetworkCombat).GetField("chargeLifeId", BindingFlags.Instance | BindingFlags.NonPublic);
            var started = typeof(NetworkCombat).GetField("chargeStartServerTime", BindingFlags.Instance | BindingFlags.NonPublic);
            GuestCombat("CmdBeginThrowCharge", GuestIntent(1));
            yield return Until(() => (long)timer.GetValue(combat) == target.LifeId);
            var firstStart = (double)started.GetValue(combat);
            var invalid = GuestIntent(2); invalid.LifeId++; GuestCombat("CmdCancelThrowCharge", invalid);
            invalid = GuestIntent(3); invalid.BindingGeneration++; GuestCombat("CmdCancelThrowCharge", invalid);
            invalid = GuestIntent(4); invalid.Timestamp -= 1; GuestCombat("CmdCancelThrowCharge", invalid);
            GuestCombat("CmdCancelThrowCharge", GuestIntent(1));
            yield return null; yield return null;
            Assert.That((long)timer.GetValue(combat), Is.EqualTo(target.LifeId));
            Assert.That((double)started.GetValue(combat), Is.EqualTo(firstStart));
            GuestCombat("CmdCancelThrowCharge", GuestIntent(5));
            yield return Until(() => (long)timer.GetValue(combat) == 0);
            GuestCombat("CmdBeginThrowCharge", GuestIntent(6));
            yield return Until(() => (long)timer.GetValue(combat) == target.LifeId);
            Assert.That((double)started.GetValue(combat), Is.GreaterThan(firstStart), "A new charge must get a new authoritative timer.");
            GuestCombat("CmdCancelThrowCharge", GuestIntent(5));
            yield return null; yield return null;
            Assert.That((long)timer.GetValue(combat), Is.EqualTo(target.LifeId), "Replaying a prior cancel cannot stop a newer charge.");
            GuestCombat("CmdCancelThrowCharge", GuestIntent(7));
            yield return Until(() => (long)timer.GetValue(combat) == 0);
            Assert.That(target.Durability, Is.EqualTo(4)); Assert.That(Dropped(), Is.Null);
        }

        [UnityTest] public IEnumerator SlipperCharge_ReboundKeyboardHoldLaunchesChargedThrow()
        {
            yield return Live(); Arrange();
            var mouse = InputSystem.AddDevice<Mouse>(); var keyboard = InputSystem.AddDevice<Keyboard>();
            var input = shooter.GetComponent<PlayerInputHandler>();
            var chargeInput = shooter.GetComponent<NetworkCombatInput>();
            var combat = shooter.GetComponent<NetworkCombat>();
            var keys = ClientKeybindService.Shared;
            var binding = ClientKeybindService.Entries.Single(e => e.Id == "charge");
            var previous = keys.GetEffectivePath(binding);
            try
            {
                Assert.That(keys.TrySetBinding(binding, "<Keyboard>/k", out var error), Is.True, error);
                Assert.That(shooter.ApplyCombatPickup(CombatPickupKind.DamageBuff), Is.True);
                yield return Until(() => input.CanCollectGameplayInput);
                Press(mouse.rightButton); InputSystem.Update(); yield return null; yield return null;
                Assert.That(chargeInput.IsChargingSlipper, Is.False, "The old mouse binding must not start a charge.");
                Release(mouse.rightButton); Press(keyboard.kKey); InputSystem.Update();
                yield return Until(() => chargeInput.IsChargingSlipper);
                yield return new WaitForSecondsRealtime(1.3f);
                Release(keyboard.kKey); InputSystem.Update();
                yield return Until(() => Dropped() != null);
                Assert.That(combat.LastExecution.ChargeFraction, Is.GreaterThan(.99f));
                Assert.That(shooter.HasEquippedWeapon, Is.False);
            }
            finally { Release(keyboard.kKey); Release(mouse.rightButton); keys.TrySetBinding(binding, previous, out _); }
        }

        [UnityTest] public IEnumerator SlipperThrow_RmbChargeScalesSpeedAndDamage_AndDurabilityDecrementsOnlyOnHit()
        {
            yield return Live(); Arrange();
            Assert.That(shooter.ApplyCombatPickup(CombatPickupKind.DamageBuff), Is.True);
            Assert.That(shooter.Durability, Is.EqualTo(4));
            var combat = shooter.GetComponent<NetworkCombat>();

            // 1) Throw slipper away from target across Island 0 (miss): durability must remain 4 after settling.
            Place(shooter, new Vector3(0, 1.05f, 0));
            Place(target, new Vector3(0, 1.05f, 4));
            combat.RequestFacing(Vector3.left);
            combat.RequestThrow();
            yield return Until(() => !shooter.HasEquippedWeapon && Dropped() != null);
            var missedSlipper = Dropped();
            var quickSpeed = new Vector2(missedSlipper.FlightVelocity.x, missedSlipper.FlightVelocity.z).magnitude;
            yield return Until(() => !missedSlipper.IsFlying);
            Assert.That(missedSlipper.StoredDurability, Is.EqualTo(4), "Missing a slipper throw must not decrement durability.");
            NetworkServer.Destroy(missedSlipper.gameObject);
            yield return new WaitForSeconds(1.05f);

            // 2) Full RMB charge throw hitting target: faster speed, extra damage, durability 4 -> 3.
            Assert.That(shooter.ApplyCombatPickup(CombatPickupKind.DamageBuff), Is.True);
            Arrange();
            combat.RequestBeginThrowCharge();
            yield return new WaitForSeconds(1.25f);
            combat.RequestFacing(Vector3.forward);
            combat.RequestThrow();
            yield return Until(() => Dropped() != null);
            var chargedSlipper = Dropped();
            var chargedSpeed = new Vector2(chargedSlipper.FlightVelocity.x, chargedSlipper.FlightVelocity.z).magnitude;
            Assert.That(chargedSpeed, Is.GreaterThan(quickSpeed * 1.4f), "Charged slipper throw must launch significantly faster.");
            yield return Until(() => target.CurrentHealth < 10);
            Assert.That(10 - target.CurrentHealth, Is.GreaterThanOrEqualTo(3), "Full RMB charged slipper throw must deal bonus damage.");
            Assert.That(chargedSlipper.StoredDurability, Is.EqualTo(3), "Hitting a target must decrement slipper durability by 1.");
            NetworkServer.Destroy(chargedSlipper.gameObject);
            yield return new WaitForSeconds(1.05f);

            // 3) Last-durability (1) slipper hitting target must destroy on impact instead of settling.
            Assert.That(shooter.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.DamageBuff, 0, 1, 0)), Is.True);
            Arrange();
            var hpBefore = target.CurrentHealth;
            combat.RequestFacing(Vector3.forward);
            combat.RequestThrow();
            yield return Until(() => target.CurrentHealth < hpBefore);
            yield return null;
            Assert.That(Dropped(), Is.Null, "Slipper reaching 0 durability on hit must be destroyed.");
        }

        [UnityTest] public IEnumerator ServerHitZones_AwardFaceAndHeadshotBonuses_AndShowHudPopups()
        {
            yield return Live(); Arrange();
            var feedback = Object.FindAnyObjectByType<CombatFeedbackPresenter>();
            // 1) Unarmed slap from front => Face bonus (+1 => 2 dmg) + FACE! HUD marker.
            Place(target, shooter.transform.position + Vector3.forward * 1.2f);
            target.GetComponent<NetworkCombat>().PublishMovementFacing(Vector3.back);
            confirmed = null;
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1);
            yield return Until(() => confirmed.HasValue);
            Assert.That(confirmed.Value.HitZone, Is.EqualTo(HitZone.Face));
            Assert.That(confirmed.Value.Damage, Is.EqualTo(2));
            Assert.That(target.CurrentHealth, Is.EqualTo(8));
            yield return null;
            Assert.That(feedback.MarkerText, Does.Contain("FACE!"));

            // 2) Damage deduction popup (-X HP) triggers when local player takes damage.
            Assert.That(shooter.TakeDamage(2), Is.True);
            yield return null;
            Assert.That(feedback.DamagePopupVisible, Is.True);
            Assert.That(feedback.DamagePopupText, Does.Contain("-2 HP"));

            // 3) FishGun aimed up at victim's head => Headshot bonus (+4 => 5 dmg) + HEADSHOT! HUD marker.
            yield return new WaitForSeconds(1.05f);
            Assert.That(shooter.ApplyCombatPickup(CombatPickupKind.RangedWeapon), Is.True);
            Place(target, shooter.transform.position + Vector3.forward * 3.0f);
            confirmed = null;
            var hpBeforeHeadshot = target.CurrentHealth;
            // Converge from side-offset FishGun muzzle onto target's head (y ≈ 1.78m) at 3m range => HitZone.Head (+4 => 5 dmg).
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim3D(0f, 0.16f, 1f, 3.0f);
            yield return Until(() => confirmed.HasValue);
            Assert.That(confirmed.Value.HitZone, Is.EqualTo(HitZone.Head),
                $"outcome={confirmed.Value.Outcome} dmg={confirmed.Value.Damage} impactY={confirmed.Value.ImpactY:F3} targetY={target.transform.position.y:F3} shooterY={shooter.transform.position.y:F3}");
            Assert.That(confirmed.Value.Damage, Is.EqualTo(5));
            Assert.That(target.CurrentHealth, Is.EqualTo(hpBeforeHeadshot - 5));
            yield return null;
            Assert.That(feedback.MarkerText, Does.Contain("HEADSHOT!"));
        }
    }
}
#endif
