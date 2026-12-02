using UnityEngine;

namespace SmallArena.Networking
{
    public readonly struct CombatRaycastContact
    {
        public CombatRaycastContact(bool contact, Collider collider, Vector3 point, float distance)
        { Contact = contact; Collider = collider; Point = point; Distance = distance; }
        public bool Contact { get; }
        public Collider Collider { get; }
        public Vector3 Point { get; }
        public float Distance { get; }
    }
    /// <summary>Closest aimed melee contact shared by network and offline physics adapters.</summary>
    public static class CombatRaycastTrace
    {
        private static readonly RaycastHit[] hits = new RaycastHit[128];
        private static readonly Collider[] overlaps = new Collider[128];
        public static CombatRaycastContact Trace(Transform owner, Vector3 origin, Vector3 direction, float range)
        {
            var count = Physics.OverlapSphereNonAlloc(origin, .02f, overlaps, 1 << 6, QueryTriggerInteraction.Ignore);
            if (count == overlaps.Length) return new CombatRaycastContact(true, null, origin, 0);
            for (var i = 0; i < count; i++)
                if (owner == null || !overlaps[i].transform.IsChildOf(owner))
                    return new CombatRaycastContact(true, overlaps[i], origin, 0);
            var result = new CombatRaycastContact(false, null, origin + direction * range, range);
            var nearest = range + 1;
            count = Physics.RaycastNonAlloc(origin, direction, hits, range, (1 << 6) | (1 << 7) | (1 << 8), QueryTriggerInteraction.Ignore);
            if (count == hits.Length) return new CombatRaycastContact(true, null, origin, 0);
            for (var i = 0; i < count; i++)
            {
                var hit = hits[i];
                if (owner != null && hit.transform.IsChildOf(owner)) continue;
                if (hit.distance > nearest) continue;
                if (hit.distance == nearest && result.Collider != null)
                {
                    var blocker = hit.collider.gameObject.layer == 6;
                    var previousBlocker = result.Collider.gameObject.layer == 6;
                    if (previousBlocker && !blocker || previousBlocker == blocker
                        && hit.collider.GetEntityId().GetHashCode() >= result.Collider.GetEntityId().GetHashCode()) continue;
                }
                nearest = hit.distance;
                result = new CombatRaycastContact(true, hit.collider, hit.point, hit.distance);
            }
            return result;
        }
    }
}
