using SmallArena.Domain;
using SmallArena.Networking;
using UnityEngine;

namespace SmallArena.Client.Presentation
{
    /// <summary>Read-only actor decoration; official pose, input, collision and combat stay on the parent.</summary>
    [DisallowMultipleComponent]
    public sealed class BeanVisual : MonoBehaviour
    {
        [SerializeField] private Renderer[] skin = null;
        [SerializeField] private Material[] slotMaterials = null;
        [SerializeField] private Transform[] limbs = null;
        [SerializeField] private GameObject stick = null;
        [SerializeField, Range(0, 3)] private int offlineSlot = 0;
        private Transform actor;
        private NetworkHealth health;
        private NetworkCombat combat;
        private IDamageSource offlineDamage;
        private IHealthSource offlineHealth;
        private Vector3 rest, previous;
        private Quaternion[] limbRest;
        private int appliedSlot = -1;
        private float stride;
        public int DisplayedSlot => appliedSlot;
        public bool WeaponVisible => stick != null && stick.activeSelf;

        private void Awake()
        {
            actor = transform.parent != null ? transform.parent : transform;
            health = actor.GetComponent<NetworkHealth>(); combat = actor.GetComponent<NetworkCombat>();
            offlineDamage = actor.GetComponent<IDamageSource>(); offlineHealth = actor.GetComponent<IHealthSource>();
            rest = transform.localPosition;
            limbRest = new Quaternion[limbs.Length];
            for (var i = 0; i < limbs.Length; i++) limbRest[i] = limbs[i].localRotation;
            if (actor != transform && actor.TryGetComponent<Renderer>(out var legacy)) legacy.forceRenderingOff = true;
        }
        private void OnEnable() { appliedSlot = -1; previous = transform.parent != null ? transform.parent.position : transform.position; }
        private void LateUpdate()
        {
            var networked = health != null && health.IsLifecycleBound;
            var slot = networked ? health.SlotIndex : offlineSlot;
            if (slot >= 0 && slot < slotMaterials.Length && appliedSlot != slot)
            {
                // Reassign asset references on this instance, never mutate the shared material.
                foreach (var renderer in skin) renderer.sharedMaterial = slotMaterials[slot];
                appliedSlot = slot;
            }
            var alive = health != null ? !health.IsDead : offlineHealth == null || offlineHealth.CurrentHealth > 0;
            var damage = health != null ? combat != null ? combat.CurrentDamage : 1 : offlineDamage?.CurrentDamage ?? 1;
            var buffed = alive && damage > (networked ? health.BaseDamage : 1);
            if (stick != null && stick.activeSelf != buffed) stick.SetActive(buffed);
            var delta = actor.position - previous; previous = actor.position;
            var speed = Time.deltaTime > 0 ? new Vector2(delta.x, delta.z).magnitude / Time.deltaTime : 0;
            // Teleports and new lives are not locomotion or an attack cue.
            if (delta.sqrMagnitude > 1) { stride = 0; speed = 0; }
            var walking = alive && speed > .12f;
            stride += Time.deltaTime * (walking ? 10 : 2);
            var airborne = Mathf.Abs(delta.y) > .008f;
            transform.localPosition = rest + Vector3.up * (alive && !airborne ? Mathf.Sin(stride) * (walking ? .025f : .012f) : 0);
            for (var i = 0; i < limbs.Length; i++)
                limbs[i].localRotation = limbRest[i] * Quaternion.Euler(alive ? airborne ? -12 : walking ? Mathf.Sin(stride + i % 2 * Mathf.PI) * 18 : 0 : 0, 0, 0);
        }
        private void OnDisable()
        {
            transform.localPosition = rest;
            if (stick != null) stick.SetActive(false);
        }
    }
}
