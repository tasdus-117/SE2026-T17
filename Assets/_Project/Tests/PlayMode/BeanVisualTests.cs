#if UNITY_EDITOR
using NUnit.Framework;
using System.Collections;
using SmallArena.Client.Presentation;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.Rendering;

namespace SmallArena.Tests.PlayMode
{
    public sealed class BeanVisualTests
    {
        [TestCase("Characters/Player")]
        [TestCase("Characters/Bot")]
        public void AuthoredVisualRoot_IsDecorativeAndPreservesGameplayRoot(string path)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/" + path + ".prefab");
            var visual = prefab.transform.Find("VisualRoot");
            Assert.That(visual, Is.Not.Null, "Approved bean model must be authored into gameplay prefab.");
            Assert.That(visual.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(visual.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            Assert.That(visual.GetComponentsInChildren<Mirror.NetworkIdentity>(true), Is.Empty);
            Assert.That(prefab.transform.localScale, Is.EqualTo(Vector3.one));
            var capsule = prefab.GetComponent<CapsuleCollider>();
            if (capsule != null) { Assert.That(capsule.radius, Is.EqualTo(.5f)); Assert.That(capsule.height, Is.EqualTo(2)); }
            var controller = prefab.GetComponent<CharacterController>();
            if (controller != null) { Assert.That(controller.radius, Is.EqualTo(.5f)); Assert.That(controller.height, Is.EqualTo(2)); }
            Assert.That(visual.Find("WeaponSocket"), Is.Not.Null);
        }

        [UnityTest] public IEnumerator AuthoredPickupMovesOnlyVisual_AndCollectionHidesIt()
        {
            var root = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Combat/WeaponPickup.prefab"));
            try
            {
                var visual = root.transform.Find("VisualRoot"); Assert.That(visual, Is.Not.Null);
                var position = root.transform.position; var rotation = root.transform.rotation;
                yield return null; yield return null;
                Assert.That(root.GetComponent<Renderer>().forceRenderingOff, Is.True);
                Assert.That(root.transform.position, Is.EqualTo(position)); Assert.That(root.transform.rotation, Is.EqualTo(rotation));
                root.GetComponent<Renderer>().enabled = false;
                yield return null;
                Assert.That(visual.gameObject.activeSelf, Is.False);
                Assert.That(root.GetComponentsInChildren<Collider>().Length, Is.EqualTo(1));
            }
            finally { Object.Destroy(root); }
        }

        [UnityTest] public IEnumerator DecorativeExtentsOcclude_WhenReplicaColliderIsDisabled()
        {
            var actor = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            var wing = GameObject.CreatePrimitive(PrimitiveType.Cube); Object.DestroyImmediate(wing.GetComponent<Collider>());
            wing.transform.SetParent(actor.transform, false); wing.transform.localPosition = Vector3.right; wing.transform.localScale = Vector3.one * .5f;
            actor.GetComponent<Collider>().enabled = false;
            var camera = new GameObject("Visual bounds camera", typeof(Camera));
            var cover = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                camera.transform.position = new Vector3(0, 3, -5);
                var follow = camera.AddComponent<ThirdPersonCameraController>(); follow.SetTarget(actor.transform); follow.enabled = false;
                var occlusion = camera.AddComponent<CameraOcclusionController>();
                var data = new SerializedObject(occlusion); data.FindProperty("occlusionLayers").intValue = 1 << 6; data.ApplyModifiedPropertiesWithoutUndo();
                var bounds = actor.GetComponent<Renderer>().bounds; bounds.Encapsulate(wing.GetComponent<Renderer>().bounds);
                cover.layer = 6; cover.transform.localScale = Vector3.one * .035f;
                cover.transform.position = Vector3.Lerp(bounds.center + Vector3.right * bounds.extents.x * .95f, camera.transform.position, .5f);
                Physics.SyncTransforms(); yield return null; yield return null;
                Assert.That(cover.GetComponent<Renderer>().shadowCastingMode, Is.EqualTo(ShadowCastingMode.ShadowsOnly));
                Assert.That(cover.GetComponent<Collider>().enabled, Is.True);
            }
            finally { Object.Destroy(actor); Object.Destroy(camera); Object.Destroy(cover); }
        }
    }
}
#endif
