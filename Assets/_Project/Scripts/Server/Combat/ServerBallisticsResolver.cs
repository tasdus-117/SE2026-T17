using Mirror;
using SmallArena.Networking;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Server.Combat
{
    /// <summary>Server swept spheres, including colliders containing the starting point.</summary>
    public static class ServerBallisticsResolver
    {
        private static readonly RaycastHit[] hits = new RaycastHit[128];
        private static readonly Collider[] overlaps = new Collider[128];
        public static BallisticTraceResult Trace(NetworkHealth shooter, Vector3 origin, Vector3 direction, float range,
            float radius = .04f, bool includePlayers = true)
        {
            var end = origin + direction * range;
            var result = new BallisticTraceResult { X = end.x, Y = end.y, Z = end.z };
            if (!NetworkServer.active) return result;
            var mask = (1 << 6) | (includePlayers ? (1 << 7) | (1 << 8) : 0);
            var nearest = range + 1; uint selected = uint.MaxValue;
            var count = Physics.OverlapSphereNonAlloc(origin, radius, overlaps, mask, QueryTriggerInteraction.Ignore);
            if (count == overlaps.Length) return Contact(null, origin, -direction);
            for (var i = 0; i < count; i++)
            {
                var collider = overlaps[i]; if (shooter != null && collider.transform.IsChildOf(shooter.transform)) continue;
                var candidate = collider.GetComponentInParent<NetworkHealth>(); var id = candidate != null ? candidate.netId : 0;
                if (nearest == 0 && id >= selected) continue;
                nearest = 0; selected = id; result = Contact(candidate, origin, -direction);
            }
            count = Physics.SphereCastNonAlloc(origin, radius, direction, hits, range, mask, QueryTriggerInteraction.Ignore);
            if (count == hits.Length) return Contact(null, origin, -direction);
            for (var i = 0; i < count; i++)
            {
                var hit = hits[i]; if (shooter != null && hit.transform.IsChildOf(shooter.transform)) continue;
                var candidate = hit.collider.GetComponentInParent<NetworkHealth>(); var id = candidate != null ? candidate.netId : 0;
                if (hit.distance > nearest || hit.distance == nearest && id >= selected) continue;
                nearest = hit.distance; selected = id;
                result = Contact(candidate, origin + direction * hit.distance, hit.normal);
            }
            return result;
        }
        private static BallisticTraceResult Contact(NetworkHealth target, Vector3 point, Vector3 normal) => new BallisticTraceResult
        {
            Contact = true, Blocked = target == null, TargetNetId = target != null ? target.netId : 0, TargetLifeId = target != null ? target.LifeId : 0,
            X = point.x, Y = point.y, Z = point.z, NormalX = normal.x, NormalY = normal.y, NormalZ = normal.z
        };
    }
}
