using SmallArena.Networking;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Client.Presentation
{
    [DisallowMultipleComponent]
    public sealed class NetworkLootPresentation : MonoBehaviour
    {
#if !UNITY_SERVER
        private ICombatLootPresentationSource item;
        private NetworkLootItem networkItem;
        private GameObject model;
        private Material material;
        private Renderer[] originals;
        private bool[] previousForceOff;
        private bool flying;
        private void Awake()
        {
            item = GetComponent<ICombatLootPresentationSource>();
            networkItem = GetComponent<NetworkLootItem>();
        }
        private void Start() => Initialize();
        private void Initialize()
        {
            if (model != null || item == null || networkItem != null && !networkItem.isClient) return;
            originals = GetComponentsInChildren<Renderer>(true); previousForceOff = new bool[originals.Length];
            for (var i = 0; i < originals.Length; i++)
            { previousForceOff[i] = originals[i].forceRenderingOff; originals[i].forceRenderingOff = true; }
            material = CombatModels.Material(); model = CombatModels.Build(transform, material, item.Kind, item.IsBullet);
            flying = item.IsFlying; SetScale();
        }
        private void SetScale()
        {
            var scale = transform.lossyScale;
            var size = item.IsBullet || item.IsFlying ? 1 : 1.5f;
            model.transform.localScale = new Vector3(size / Mathf.Max(.001f, Mathf.Abs(scale.x)),
                size / Mathf.Max(.001f, Mathf.Abs(scale.y)), size / Mathf.Max(.001f, Mathf.Abs(scale.z)));
        }
        private void Update()
        {
            Initialize(); if (model == null) return;
            model.SetActive(!item.IsCollected && (networkItem == null || networkItem.isClient));
            if (!model.activeSelf) return;
            if (flying != item.IsFlying) { flying = item.IsFlying; SetScale(); }
            var now = networkItem != null ? Mirror.NetworkTime.time : Time.timeAsDouble;
            var velocity = new Vector3(item.VelocityX, item.VelocityY, item.VelocityZ);
            if (item.IsFlying && velocity.sqrMagnitude > .001f)
                model.transform.rotation = Quaternion.LookRotation(velocity) * (item.IsBullet ? Quaternion.identity
                    : item.Kind == SmallArena.Domain.CombatPickupKind.Broom ? Quaternion.Euler(0, 0, (float)(now-item.FlightStarted)*300)
                    : item.Kind == SmallArena.Domain.CombatPickupKind.RangedWeapon ? Quaternion.Euler((float)(now-item.FlightStarted)*260, 0, 15)
                    : Quaternion.Euler((float)(now-item.FlightStarted)*540, 0, 0));
            else model.transform.localRotation = Quaternion.Euler(0, (float)now * 45, 0);
        }
        private void OnDestroy()
        {
            if (originals != null)
                for (var i = 0; i < originals.Length; i++)
                    if (originals[i] != null) originals[i].forceRenderingOff = previousForceOff[i];
            if (model != null) Destroy(model);
            if (material != null) Destroy(material);
        }
#endif
    }
}
