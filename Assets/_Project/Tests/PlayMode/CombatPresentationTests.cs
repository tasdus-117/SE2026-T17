#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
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
    public sealed class PresentationCombatSource : MonoBehaviour, ICombatPresentationSource, IHealthSource, ICombatLootPresentationSource, ISlipperChargePresentationSource
    {
        public WeaponMode EquippedWeapon { get; set; } = WeaponMode.Ranged;
        public WeaponKind EquippedKind { get; set; } = WeaponKind.FishGun;
        public int StageIndex { get; set; } = 0;
        public bool HasEquippedWeapon { get; set; } = true;
        public int RemainingUses { get; set; } = 12;
        public int MaximumUses => HasEquippedWeapon ? 12 : 0;
        public double CooldownRemaining => 0;
        public bool CanPresentCombat { get; set; } = true;
        public bool AttackPoseActive { get; set; }
        public bool IsChargingSlipper { get; set; }
        public float ChargeProgress { get; set; }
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
        public void Attack() => AttackExecuted?.Invoke(new AttackExecutedEvent { Weapon = EquippedWeapon, Kind = EquippedKind, ServerTime = Time.timeAsDouble });
        public void Hit() => ImpactConfirmed?.Invoke(new AttackExecutedEvent { Weapon = EquippedWeapon, Outcome = HitOutcome.Normal, Damage = 1 });
    }

    public sealed class CombatPresentationTests
    {
        [UnityTest] public IEnumerator ExpressiveMeleeReachesContactPoseAtAuthoritativeWindupBoundary()
        {
            var actor=new GameObject("Contact pose actor");var source=actor.AddComponent<PresentationCombatSource>();
            var model=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"),actor.transform);
            try
            {
                yield return null;var visual=model.GetComponent<BeanVisual>();
                var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
                foreach(var kind in new[]{WeaponKind.Slipper,WeaponKind.Broom})
                {
                    source.EquippedKind=kind;source.EquippedWeapon=WeaponMode.Melee;source.Attack();
                    typeof(BeanVisual).GetField("actionStarted",flags).SetValue(visual,Time.timeAsDouble-WeaponProfile.Windup(kind));
                    typeof(BeanVisual).GetMethod("AnimateWeapon",flags).Invoke(visual,new object[]{kind});
                    Assert.That(Quaternion.Angle(model.transform.Find("WeaponSocket").rotation,actor.transform.rotation),Is.LessThan(2),kind+" must reach contact when damage resolves.");
                }
            }
            finally { Object.Destroy(actor); }
        }
        [UnityTest] public IEnumerator ExpressiveFishMouthRestPoseMatchesAuthoritativeMuzzle()
        {
            var actor=new GameObject("Fish muzzle actor");actor.AddComponent<PresentationCombatSource>();
            var model=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"),actor.transform);
            try
            {
                for(var i=0;i<20;i++)yield return null;
                var mouth=model.transform.Find("WeaponSocket/Bean gun/Mouth");
                Assert.That(Vector3.Distance(mouth.position,new Vector3(-.42f,.25f,.65f)),Is.LessThan(.025f));
                Assert.That(actor.transform.position,Is.EqualTo(Vector3.zero));
            }
            finally { Object.Destroy(actor); }
        }
        [UnityTest] public IEnumerator ExpressiveWeaponsHaveRecognizableSharedGeometry()
        {
            var root = new GameObject("Props"); var material = CombatModels.Material();
            try
            {
                var slipper = CombatModels.Build(root.transform, material, CombatPickupKind.DamageBuff);
                var broom = CombatModels.Build(root.transform, material, CombatPickupKind.Broom);
                var fish = CombatModels.Build(root.transform, material, CombatPickupKind.RangedWeapon);
                Assert.That(slipper.transform.Find("Sole"), Is.Not.Null);
                Assert.That(slipper.transform.Find("StrapLeft"), Is.Not.Null);
                Assert.That(broom.transform.Find("Handle"), Is.Not.Null);
                Assert.That(broom.transform.Find("Bristles"), Is.Not.Null);
                Assert.That(fish.transform.Find("Mouth"), Is.Not.Null);
                Assert.That(fish.transform.Find("Tail"), Is.Not.Null);
                yield return null;
                Assert.That(root.GetComponentsInChildren<Collider>(), Is.Empty);
            }
            finally { Object.Destroy(root); Object.Destroy(material); }
        }
        [UnityTest] public IEnumerator ExpressiveDeathOverridesHurtAndDisableRestoresFace()
        {
            var actor = new GameObject("Expression actor"); var hp = actor.AddComponent<SmallArena.Server.Combat.Health>();
            var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform);
            try
            {
                yield return null; var eyes = model.transform.Find("Face/Eye0"); var normalScale = eyes.localScale;
                hp.TakeDamage(1); yield return null;
                Assert.That(eyes.localScale.y, Is.LessThan(normalScale.y * .4f));
                hp.TakeDamage(20); yield return null;
                Assert.That(model.transform.Find("Face/DeathEyes").gameObject.activeSelf, Is.True);
                Assert.That(model.transform.Find("Face/Tongue").gameObject.activeSelf, Is.True);
                Assert.That(eyes.gameObject.activeSelf, Is.False);
                yield return new WaitForSeconds(.3f);
                Assert.That(eyes.gameObject.activeSelf, Is.False, "Idle blinking must not replace death.");
                model.GetComponent<BeanVisual>().enabled = false;
                Assert.That(eyes.gameObject.activeSelf, Is.True);
                Assert.That(eyes.localScale, Is.EqualTo(normalScale));
                Assert.That(model.transform.Find("Face/Tongue").gameObject.activeSelf, Is.False);
            }
            finally { Object.Destroy(actor); }
        }
        [UnityTest] public IEnumerator ExpressiveAngelMovesOnlyVisualAndProtectionExpiresWithoutExtension()
        {
            var actor = new GameObject("Angel actor"); actor.transform.position = new Vector3(1000, 1, 1000);
            var hp = actor.AddComponent<SmallArena.Server.Combat.Health>();
            var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform);
            try
            {
                yield return null; var origin = actor.transform.position;
                hp.BeginSpawnProtection(Time.timeAsDouble); var deadline = hp.ProtectionUntil;
                Assert.That(hp.TakeDamage(1), Is.False); yield return null;
                Assert.That(model.transform.localPosition.y, Is.GreaterThan(.3f));
                Assert.That(model.transform.Find("Angel").gameObject.activeSelf, Is.True);
                yield return new WaitForSeconds(1.05f);
                Assert.That(hp.ProtectionUntil, Is.EqualTo(deadline));
                Assert.That(hp.TakeDamage(1), Is.True);
                Assert.That(model.transform.Find("Angel").gameObject.activeSelf, Is.False);
                Assert.That(actor.transform.position, Is.EqualTo(origin));
            }
            finally { Object.Destroy(actor); }
        }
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
                Assert.That((string)prompt.GetValue(presenter), Is.Empty, "Auto-pickup removes E-key pickup prompts while unarmed.");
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
                source.EquippedWeapon = WeaponMode.Melee; source.EquippedKind = WeaponKind.Slipper; source.RemainingUses = 12; yield return null;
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
                Assert.That(presenter.WeaponText, Is.EqualTo("FISH GUN | 12/12"));
                var icon = hud.transform.Find("Combat feedback/Loadout panel/WeaponIconSlot/WeaponIcon").GetComponent<Image>();
                Assert.That(presenter.ActiveWeaponIconKey, Is.EqualTo(WeaponIconCatalog.FishGunKey));
                Assert.That(icon.enabled, Is.True); Assert.That(icon.sprite, Is.EqualTo(WeaponIconCatalog.Load(WeaponIconCatalog.FishGunKey)));
                Assert.That(presenter.WeaponText, Does.Not.Contain("Q:"));
                var bar = hud.transform.Find("Combat feedback/Weapon uses/Remaining").GetComponent<Image>();
                Assert.That(bar.fillAmount, Is.EqualTo(1));
                source.RemainingUses = 6; yield return null;
                Assert.That(bar.fillAmount, Is.EqualTo(.5f));
                Assert.That(presenter.WeaponText, Is.EqualTo("FISH GUN | 6/12"));
                source.RemainingUses = 0; yield return null;
                Assert.That(presenter.WeaponText, Is.EqualTo("FISH GUN | 0/12"));
                Assert.That(presenter.WeaponText, Does.Not.Contain("G:").And.Not.Contain("E:"));
                Assert.That(icon.sprite, Is.EqualTo(WeaponIconCatalog.Load(WeaponIconCatalog.FishGunKey)));
                source.Hit(); yield return null;
                Assert.That(presenter.MarkerVisible, Is.True);
                var marker = hud.transform.Find("Combat feedback/Confirmed hit").GetComponent<TMP_Text>();
                Assert.That(marker.rectTransform.anchoredPosition, Is.EqualTo(Vector2.zero));
                Assert.That(hud.transform.Find("Combat feedback/Crosshair").gameObject.activeInHierarchy, Is.True);
                source.HasEquippedWeapon = false; yield return null;
                Assert.That(bar.transform.parent.gameObject.activeSelf, Is.False);
                Assert.That(presenter.WeaponText, Is.EqualTo("UNARMED"));
                Assert.That(presenter.ActiveWeaponIconKey, Is.EqualTo(WeaponIconCatalog.FistKey));
                Assert.That(icon.enabled, Is.True); Assert.That(icon.sprite, Is.EqualTo(WeaponIconCatalog.Load(WeaponIconCatalog.FistKey)));
                presenter.enabled = false; source.Hit(); Assert.That(presenter.LastHit, Is.Null);
            }
            finally { Object.Destroy(hud); Object.Destroy(actor); }
        }

        [UnityTest] public IEnumerator ProceduralReticle_AdaptsToWeaponsAndSlipperCharge_WithHighContrastOutlineAndCleanTeardown()
        {
            var actor = new GameObject("Reticle actor"); var source = actor.AddComponent<PresentationCombatSource>();
            var hud = new GameObject("Reticle HUD"); var presenter = hud.AddComponent<CombatFeedbackPresenter>();
            presenter.ConfigureOffline(source, source);
            try
            {
                // FishGun: tight precision 4-tick + dot reticle with dark outline, zero raycast targets.
                source.HasEquippedWeapon = true; source.EquippedWeapon = WeaponMode.Ranged; source.EquippedKind = WeaponKind.FishGun;
                yield return null;
                var crosshair = (RectTransform)hud.transform.Find("Combat feedback/Crosshair");
                Assert.That(crosshair, Is.Not.Null);
                Assert.That(crosshair.anchorMin, Is.EqualTo(new Vector2(.5f, .5f)));
                Assert.That(crosshair.anchoredPosition, Is.EqualTo(Vector2.zero));
                Assert.That(crosshair.GetComponent<TMP_Text>(), Is.Null);
                Assert.That(crosshair.GetComponentsInChildren<Outline>(true).Length, Is.EqualTo(5));
                Assert.That(crosshair.GetComponentsInChildren<Image>(true).All(i => !i.raycastTarget), Is.True);
                Assert.That(presenter.CrosshairVisible, Is.True);
                Assert.That(presenter.CrosshairTicksVisible, Is.True);
                var fishGap = presenter.CrosshairTickGap;

                // Broom: wider clear throw/aim reticle distinct from FishGun.
                source.EquippedWeapon = WeaponMode.Melee; source.EquippedKind = WeaponKind.Broom;
                yield return null;
                Assert.That(presenter.CrosshairTicksVisible, Is.True);
                Assert.That(presenter.CrosshairTickGap, Is.GreaterThan(fishGap));

                // Slipper: tightens and shifts highlight color as RMB charge increases.
                source.EquippedKind = WeaponKind.Slipper; source.IsChargingSlipper = false; source.ChargeProgress = 0f;
                yield return null;
                var slipperUnchargedGap = presenter.CrosshairTickGap;
                var slipperUnchargedColor = presenter.CrosshairColor;
                source.IsChargingSlipper = true; source.ChargeProgress = 1f;
                yield return null;
                Assert.That(presenter.CrosshairTickGap, Is.LessThan(slipperUnchargedGap - 4f), "Charged Slipper reticle must visibly tighten.");
                Assert.That(presenter.CrosshairColor, Is.Not.EqualTo(slipperUnchargedColor), "Charged Slipper reticle must shift highlight color.");

                // Unarmed: subtle minimal center indicator (4 outer ticks hidden, center dot stays visible).
                source.IsChargingSlipper = false; source.ChargeProgress = 0f;
                source.HasEquippedWeapon = false; source.EquippedKind = WeaponKind.Unarmed;
                yield return null;
                Assert.That(presenter.CrosshairVisible, Is.True);
                Assert.That(presenter.CrosshairTicksVisible, Is.False);
                Assert.That(crosshair.Find("CenterDot").gameObject.activeSelf, Is.True);

                // Symmetric OnDisable cleanup destroys canvas cleanly.
                presenter.enabled = false;
                yield return null;
                Assert.That(hud.transform.Find("Combat feedback"), Is.Null);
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
