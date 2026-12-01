using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Server.Combat
{
    public static class ServerBallisticsResolver
    {
        private static readonly RaycastHit[] hits = new RaycastHit[128];
        private static readonly Collider[] overlaps = new Collider[128];
        private static BallisticPoint Point(Vector3 v) => new BallisticPoint(v.x, v.y, v.z);
        public static BallisticTraceResult Trace(NetworkHealth shooter, Vector3 origin, Vector3 direction, float range)
        {
            var end = origin + direction * range;
            var result = new BallisticTraceResult { X = end.x, Y = end.y, Z = end.z };
            if (!NetworkServer.active || shooter == null || !shooter.CanAct) return result;
            var count = Physics.OverlapSphereNonAlloc(origin, .02f, overlaps, 1 << 6, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
                if (!overlaps[i].transform.IsChildOf(shooter.transform))
                    return new BallisticTraceResult { Blocked = true, X = origin.x, Y = origin.y, Z = origin.z };
            count = Physics.RaycastNonAlloc(origin, direction, hits, range, (1 << 6) | (1 << 7) | (1 << 8), QueryTriggerInteraction.Ignore);
            // Fail closed on truncated queries instead of selecting an unseen target behind cover.
            if (count == hits.Length) return new BallisticTraceResult { Blocked = true, X = origin.x, Y = origin.y, Z = origin.z };
            var nearest = range + 1; uint targetId = uint.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var hit = hits[i]; if (hit.transform.IsChildOf(shooter.transform)) continue;
                var bounds = hit.collider.bounds;
                if (!Ballistics.SegmentAabb(Point(origin), Point(end), Point(bounds.min), Point(bounds.max), out _)) continue;
                var target = hit.collider.GetComponentInParent<NetworkHealth>();
                var valid = target != null && target != shooter && target.isServer && target.CanBeDamaged
                    && target.SessionId == shooter.SessionId && target.LifeId > 0;
                var id = valid ? target.netId : 0;
                if (hit.distance > nearest || hit.distance == nearest && id >= targetId) continue;
                nearest = hit.distance; targetId = id;
                result = new BallisticTraceResult { Blocked = !valid, TargetNetId = id, TargetLifeId = valid ? target.LifeId : 0,
                    X = hit.point.x, Y = hit.point.y, Z = hit.point.z };
            }
            return result;
        }
    }
}
