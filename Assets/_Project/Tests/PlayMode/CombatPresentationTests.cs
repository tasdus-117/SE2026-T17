#if UNITY_EDITOR
using System;
using System.Collections;
using NUnit.Framework;
using SmallArena.Client.Presentation;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Protocol;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class PresentationCombatSource : MonoBehaviour, ICombatPresentationSource, IHealthSource, ICombatLootPresentationSource
    {
        public WeaponMode EquippedWeapon { get; set; } = WeaponMode.Ranged;
        public bool HasEquippedWeapon { get; set; } = true;
        public int RemainingUses { get; set; } = 12;
        public int MaximumUses => HasEquippedWeapon ? 12 : 0;
        public double CooldownRemaining => 0;
        public bool CanPresentCombat { get; set; } = true;
        public bool AttackPoseActive { get; set; }
        public int CurrentHealth => 10;
        public int MaxHealth => 10;
        public event Action<int, int> OnHealthChanged { add { } remove { } }
        public event Action<AttackExecutedEvent> AttackExecuted;
        public event Action<AttackExecutedEvent> ImpactConfirmed;
        public CombatPickupKind Kind => CombatPickupKind.RangedWeapon;
        public bool IsBullet => false;
        public bool IsFlying => false;
        public bool IsCollected => false;
        public float VelocityX => 0;
        public float VelocityY => 0;
        public float VelocityZ => 0;
        public double FlightStarted => 0;
        public void Attack() => AttackExecuted?.Invoke(new AttackExecutedEvent { Weapon = EquippedWeapon, ServerTime = Mirror.NetworkTime.time });
        public void Hit() => ImpactConfirmed?.Invoke(new AttackExecutedEvent { Weapon = EquippedWeapon, Outcome = HitOutcome.Normal, Damage = 1 });
    }

    public sealed class CombatPresentationTests
    {
        [UnityTest] public IEnumerator PickupPrompt_RequiresNearbyGroundLoot_AndExplainsFullHands()
        {
            var actor = new GameObject("Prompt actor"); var source = actor.AddComponent<PresentationCombatSource>(); source.HasEquippedWeapon = false;
            var loot = new GameObject("Prompt loot"); loot.layer = 9;
            loot.AddComponent<BoxCollider>().isTrigger = true;
            var pickup = loot.AddComponent<SmallArena.Pickups.WeaponPickup>(); pickup.ConfigureKind(CombatPickupKind.RangedWeapon);
            var hud = new GameObject("Prompt HUD"); var presenter = hud.AddComponent<CombatFeedbackPresenter>();
            presenter.ConfigureOffline(source, source);
            try
            {
                var prompt = presenter.GetType().GetProperty("PickupText"); Assert.That(prompt, Is.Not.Null);
                loot.transform.position = Vector3.right * 5; Physics.SyncTransforms(); yield return new WaitForSecondsRealtime(.15f);
                Assert.That((string)prompt.GetValue(presenter), Is.Empty);
                loot.transform.position = Vector3.right; Physics.SyncTransforms(); yield return new WaitForSecondsRealtime(.15f);
                Assert.That((string)prompt.GetValue(presenter), Does.Contain("E").And.Contain("gun"));
                source.HasEquippedWeapon = true; yield return new WaitForSecondsRealtime(.15f);
                Assert.That((string)prompt.GetValue(presenter), Does.Contain("G").And.Contain("full"));
                pickup.ConfigureFlight(true, Vector3.right); Physics.SyncTransforms(); yield return new WaitForSecondsRealtime(.15f);
                Assert.That((string)prompt.GetValue(presenter), Is.Empty);
            }
            finally { Object.Destroy(hud); Object.Destroy(loot); Object.Destroy(actor); }
        }
        [UnityTest] public IEnumerator OfflineAttackFacesCameraAimWhileStandingAndMoving()
        {
            var previousCapture = Time.captureDeltaTime; Time.captureDeltaTime = 1f / 60f;
            var actor = new GameObject("Offline attack heading");
            var source = actor.AddComponent<PresentationCombatSource>();
            var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform);
            try
            {
                yield return null;
                actor.transform.rotation = Quaternion.LookRotation(Vector3.right);
                source.AttackPoseActive = true; source.Attack();
                for (var frame = 0; frame < 15; frame++) yield return null;
                Assert.That(Vector3.Dot(model.transform.forward, Vector3.right), Is.GreaterThan(.95f), "Idle attacks must turn the visible bean with its authoritative actor.");
                for (var frame = 0; frame < 15; frame++)
                { actor.transform.position += Vector3.forward * .02f; yield return null; }
                Assert.That(Vector3.Dot(model.transform.forward, Vector3.right), Is.GreaterThan(.95f), "Locomotion animation must respect attack-facing priority.");
            }
            finally { Time.captureDeltaTime = previousCapture; Object.Destroy(actor); }
        }
        [UnityTest] public IEnumerator OfflineActor_EmptyGunStaysVisible_ClubDisappearsWhenBroken()
        {
            var actor = new GameObject("Offline combat presentation");
            var source = actor.AddComponent<PresentationCombatSource>();
            var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform);
            var visual = model.GetComponent<BeanVisual>();
            try
            {
                yield return null;
                Assert.That(visual.GunVisible, Is.True, "Offline loadout must display the gun through the shared contract.");
                Assert.That(visual.WeaponVisible, Is.False);
                source.RemainingUses = 0; yield return null;
                Assert.That(visual.GunVisible, Is.True, "An empty gun remains equipped until G discards it.");
                source.EquippedWeapon = WeaponMode.Melee; source.RemainingUses = 12; yield return null;
                Assert.That(visual.GunVisible, Is.False); Assert.That(visual.WeaponVisible, Is.True);
                source.RemainingUses = 0; source.HasEquippedWeapon = false; yield return null;
                Assert.That(visual.WeaponVisible, Is.False);
                source.Attack(); Assert.That(visual.CombatPoseActive, Is.True);
                visual.enabled = false; source.Attack(); Assert.That(visual.CombatPoseActive, Is.False);
            }
            finally { Object.Destroy(actor); }
        }

        [UnityTest] public IEnumerator OfflineHud_TracksFiniteUsesAndCenteredHit_AndStopsOnDisable()
        {
            var actor = new GameObject("Offline HUD source"); var source = actor.AddComponent<PresentationCombatSource>();
            var hud = new GameObject("Offline HUD"); var presenter = hud.AddComponent<CombatFeedbackPresenter>();
            try
            {
                var configure = typeof(CombatFeedbackPresenter).GetMethod("ConfigureOffline");
                Assert.That(configure, Is.Not.Null, "HUD must accept the shared offline contract.");
                configure.Invoke(presenter, new object[] { source, source }); yield return null;
                Assert.That(presenter.WeaponText, Does.Contain("12/12"));
                Assert.That(presenter.WeaponText, Does.Not.Contain("Q:"));
                var bar = hud.transform.Find("Combat feedback/Weapon uses/Remaining").GetComponent<Image>();
                Assert.That(bar.fillAmount, Is.EqualTo(1));
                source.RemainingUses = 6; yield return null;
                Assert.That(bar.fillAmount, Is.EqualTo(.5f));
                source.RemainingUses = 0; yield return null;
                Assert.That(presenter.WeaponText, Does.Contain("G:")); Assert.That(presenter.WeaponText, Does.Not.Contain("E:"));
                source.Hit(); yield return null;
                Assert.That(presenter.MarkerVisible, Is.True);
                var marker = hud.transform.Find("Combat feedback/Confirmed hit").GetComponent<TMP_Text>();
                Assert.That(marker.rectTransform.anchoredPosition, Is.EqualTo(Vector2.zero));
                Assert.That(hud.transform.Find("Combat feedback/Crosshair").gameObject.activeInHierarchy, Is.True);
                source.HasEquippedWeapon = false; yield return null;
                Assert.That(bar.transform.parent.gameObject.activeSelf, Is.False);
                Assert.That(presenter.WeaponText, Does.Contain("E:"));
                presenter.enabled = false; source.Hit(); Assert.That(presenter.LastHit, Is.Null);
            }
            finally { Object.Destroy(hud); Object.Destroy(actor); }
        }

        [UnityTest] public IEnumerator OfflineWorldPickup_UsesGunModelWithoutChangingGameplayRoot()
        {
            var pickup = new GameObject("Offline gun pickup"); pickup.transform.localScale = Vector3.one * .6f;
            pickup.AddComponent<PresentationCombatSource>(); pickup.AddComponent<NetworkLootPresentation>();
            try
            {
                yield return null;
                var model = pickup.transform.Find("Bean gun");
                Assert.That(model, Is.Not.Null, "Offline loot must share the same recognisable gun model.");
                Assert.That(pickup.transform.localScale, Is.EqualTo(Vector3.one * .6f));
                Assert.That(model.GetComponentsInChildren<Collider>(), Is.Empty);
            }
            finally { Object.Destroy(pickup); }
        }
    }
}
#endif
