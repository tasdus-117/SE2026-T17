using UnityEngine;

namespace SmallArena.Server.Combat
{
    public readonly struct CombatPhysicsContact
    {
        public CombatPhysicsContact(bool contact, Collider collider, Vector3 point, Vector3 normal)
        { Contact = contact; Collider = collider; Point = point; Normal = normal; }
        public bool Contact { get; }
        public Collider Collider { get; }
        public Vector3 Point { get; }
        public Vector3 Normal { get; }
    }
    /// <summary>Shared bounded swept collision query for network and offline flights.</summary>
    public static class CombatPhysicsTrace
    {
        private static readonly RaycastHit[] hits = new RaycastHit[128];
        private static readonly Collider[] overlaps = new Collider[128];
        private static bool WinsTie(Collider candidate, Collider previous)
        {
            if (previous == null) return true;
            var blocker = candidate.gameObject.layer == 6;
            var previousBlocker = previous.gameObject.layer == 6;
            return blocker != previousBlocker ? blocker
                : candidate.GetEntityId().GetHashCode() < previous.GetEntityId().GetHashCode();
        }
        public static CombatPhysicsContact Trace(Transform owner, Vector3 origin, Vector3 direction, float range,
            float radius = .04f, bool includePlayers = true)
        {
            var result = new CombatPhysicsContact(false, null, origin + direction * range, Vector3.zero);
            var mask = (1 << 6) | (includePlayers ? (1 << 7) | (1 << 8) : 0);
            var nearest = range + 1;
            var count = Physics.OverlapSphereNonAlloc(origin, radius, overlaps, mask, QueryTriggerInteraction.Ignore);
            if (count == overlaps.Length) return new CombatPhysicsContact(true, null, origin, -direction);
            for (var i = 0; i < count; i++)
            {
                var collider = overlaps[i];
                if (owner != null && collider.transform.IsChildOf(owner)) continue;
                if (nearest == 0 && !WinsTie(collider, result.Collider)) continue;
                nearest = 0; result = new CombatPhysicsContact(true, collider, origin, -direction);
            }
            count = Physics.SphereCastNonAlloc(origin, radius, direction, hits, range, mask, QueryTriggerInteraction.Ignore);
            if (count == hits.Length) return new CombatPhysicsContact(true, null, origin, -direction);
            for (var i = 0; i < count; i++)
            {
                var hit = hits[i];
                if (owner != null && hit.transform.IsChildOf(owner)) continue;
                if (hit.distance > nearest || hit.distance == nearest && !WinsTie(hit.collider, result.Collider)) continue;
                nearest = hit.distance;
                result = new CombatPhysicsContact(true, hit.collider, origin + direction * hit.distance, hit.normal);
            }
            return result;
        }
    }
}
