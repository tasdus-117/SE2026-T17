using SmallArena.Networking;
using UnityEngine;

namespace SmallArena.Client.Presentation
{
    [DisallowMultipleComponent]
    public sealed class NetworkLootPresentation : MonoBehaviour
    {
        private NetworkLootItem item;
        private GameObject model;
        private Material material;
        private void Awake() => item = GetComponent<NetworkLootItem>();
        private void Update()
        {
            if (item == null || !item.isClient) return;
            if (model == null)
            {
                foreach (var renderer in GetComponentsInChildren<Renderer>()) renderer.enabled = false;
                material = CombatModels.Material(); model = CombatModels.Build(transform, material, item.Kind, item.IsBullet);
                // Props are authored in metres; the existing loot root has scale 0.6.
                model.transform.localScale = Vector3.one / .6f * (item.IsBullet || item.IsFlying ? 1 : 1.5f);
            }
            if (item.IsFlying && item.FlightVelocity.sqrMagnitude > .001f)
                model.transform.rotation = Quaternion.LookRotation(item.FlightVelocity) * (item.IsBullet ? Quaternion.identity : Quaternion.Euler((float)(Mirror.NetworkTime.time - item.FlightStarted) * 450, 0, 0));
            else model.transform.localRotation = Quaternion.Euler(0, (float)Mirror.NetworkTime.time * 45, 0);
        }
        private void OnDestroy() { if (material != null) Destroy(material); }
    }
}
