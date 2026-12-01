#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Mirror;
using Mirror.RemoteCalls;
using NUnit.Framework;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Combat;
using SmallArena.Server.Sessions;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public struct BallisticsFixtureFence : NetworkMessage { public int Value; }
    public sealed class NetworkCombatBallisticsTests : LobbyTestFixture
    {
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
        private IEnumerator Live()
        {
            confirmed = null; baseline = null; credential = default; covers.Clear(); transport.MessageToVirtual += Observe;
            yield return Host(); lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1, shotRangeMetres: 1.8,
                countdownDurationSeconds: .1, spawnProtectionSeconds: .01, matchDurationSeconds: 60, enableRangedWeapons: true),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            Connect(2); yield return Until(() => server.Room.Count == 2 && credential.ReconnectToken != null);
            ReadyRemote(2, true); view.ReadyButton.onClick.Invoke(); yield return Until(() => view.StartButton.interactable);
            manager.RequestRoomStart(); yield return Until(() => NetworkClient.localPlayer != null);
            transport.SendFromVirtual(2, new ReadyMessage()); transport.SendFromVirtual(2, new AddPlayerMessage());
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            shooter = NetworkClient.localPlayer.GetComponent<NetworkHealth>(); target = NetworkServer.connections[2].identity.GetComponent<NetworkHealth>();
            yield return Until(() => shooter.CanBeDamaged && target.CanBeDamaged);
            foreach (var arena in Object.FindObjectsByType<ArenaObstacles>())
                foreach (var collider in arena.GetComponentsInChildren<Collider>())
                    if (collider.enabled && collider != arena.FloorCollider && collider.bounds.Intersects(new Bounds(new Vector3(0, 1, 0), new Vector3(3, 3, 10))))
                    { covers.Add(collider); collider.enabled = false; }
            shooter.GetComponent<NetworkCombat>().HitConfirmed += Hit;
        }
        private void Hit(HitConfirmedMessage message) => confirmed = message.Attack;
        private static void Place(NetworkHealth health, Vector3 position)
        { health.GetComponent<NetworkTransformReliable>().ServerTeleport(position, Quaternion.identity); Physics.SyncTransforms(); }
        private IEnumerator Equip(NetworkHealth player, CombatPickupKind kind)
        {
            NetworkLootItem item = null;
            yield return Until(() => (item = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>()).FirstOrDefault(i => i != null && i.Kind == kind)) != null);
            Place(player, item.transform.position + Vector3.up * .74f);
            if (player.isLocalPlayer) { player.GetComponent<NetworkPlayer>().RequestPickup(item.netId); yield return Until(() => item == null); }
            else Assert.That(item.TryCollectServer(player.GetComponent<NetworkPlayer>()), Is.True);
        }
        private void Arrange()
        { Place(shooter, new Vector3(0, 1.05f, -3)); Place(target, new Vector3(0, 1.05f, 3)); }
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
            Assert.That(feedback.WeaponText, Does.Contain("RANGED"));
        }
        [UnityTest] public IEnumerator WallBlocksDamageButConsumesExactlyOneRoundAndCooldown()
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.RangedWeapon); Arrange();
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube); wall.layer = 6;
            wall.transform.position = new Vector3(0, 1, 0); wall.transform.localScale = new Vector3(3, 3, .2f); Physics.SyncTransforms();
            yield return Until(() => shooter.GetComponent<NetworkShotIntentAdapter>().CanSubmit);
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1); yield return Until(() => confirmed.HasValue);
            Assert.That(confirmed.Value.Outcome, Is.EqualTo(HitOutcome.BlockedByObstacle)); Assert.That(target.CurrentHealth, Is.EqualTo(10));
            Assert.That(shooter.Ammunition, Is.EqualTo(11)); Assert.That(shooter.GetComponent<NetworkCombat>().CooldownRemaining, Is.GreaterThan(0));
            Assert.That(lifecycle.Session.ByParticipant(shooter.ParticipantId).DamageDealt, Is.Zero); Object.Destroy(wall);
        }
        [UnityTest] public IEnumerator BuffedEliminationAwardsActualDamageAndDistinctKillFeedback()
        {
            yield return Live(); yield return Equip(shooter, CombatPickupKind.RangedWeapon); yield return Equip(shooter, CombatPickupKind.DamageBuff); Arrange();
            Assert.That(target.TakeDamage(8), Is.True);
            yield return Until(() => shooter.GetComponent<NetworkShotIntentAdapter>().CanSubmit);
            shooter.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0, 1); yield return Until(() => confirmed.HasValue);
            Assert.That(confirmed.Value.Outcome, Is.EqualTo(HitOutcome.Elimination)); Assert.That(confirmed.Value.Damage, Is.EqualTo(2));
            var p = lifecycle.Session.ByParticipant(shooter.ParticipantId); Assert.That(p.Kills, Is.EqualTo(1)); Assert.That(p.DamageDealt, Is.EqualTo(2));
            Assert.That(lifecycle.Session.ByParticipant(target.ParticipantId).Deaths, Is.EqualTo(1));
        }
        private void GuestShot(int id, uint generation, ulong sequence)
        {
            ushort hash = 0; var found = false;
            for (var n = 0; n <= ushort.MaxValue; n++)
                if (RemoteProcedureCalls.GetDelegate((ushort)n)?.Method.Name.Contains("CmdSubmitShot") == true)
                { hash = (ushort)n; found = true; break; }
            Assert.That(found, Is.True);
            using (var writer = NetworkWriterPool.Get())
            {
                writer.Write(new ShotIntent { AimZ = -1, LifeId = target.LifeId, Timestamp = NetworkTime.localTime, Sequence = sequence, BindingGeneration = generation });
                transport.SendFromVirtual(id, new CommandMessage { netId = target.netId, componentIndex = target.GetComponent<NetworkShotIntentAdapter>().ComponentIndex,
                    functionHash = hash, payload = writer.ToArraySegment() });
            }
        }
        [UnityTest] public IEnumerator ReconnectBaselineKeepsWeaponAmmoAndFencesFireUntilExactAck()
        {
            yield return Live(); yield return Equip(target, CombatPickupKind.RangedWeapon); Arrange();
            GuestShot(2, target.BindingGeneration, 1); yield return Until(() => shooter.CurrentHealth == 9);
            yield return Equip(target, CombatPickupKind.DamageBuff); Arrange();
            var actor = target.netIdentity; var life = target.LifeId;
            transport.DisconnectVirtual(2); yield return Until(() => !NetworkServer.connections.ContainsKey(2));
            yield return new WaitForSeconds(1.05f);
            transport.ConnectResumeVirtual(5); yield return Until(() => NetworkServer.connections.ContainsKey(5));
            transport.SendFromVirtual(5, new ReconnectAttemptMessage { Value = new ReconnectAttemptRequest { Version = ReconnectProtocol.Version,
                RoomCode = credential.RoomCode, RoomInstanceId = credential.RoomInstanceId, PlayerSessionId = credential.PlayerSessionId,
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
    }
}
#endif
