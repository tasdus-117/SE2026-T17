using Mirror;
using SmallArena.Networking;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Server.Combat
{
    /// <summary>Map the shared swept collision query to authoritative network identities.</summary>
    public static class ServerBallisticsResolver
    {
        public static BallisticTraceResult Trace(NetworkHealth shooter, Vector3 origin, Vector3 direction, float range,
            float radius = .04f, bool includePlayers = true)
        {
            var end = origin + direction * range;
            if (!NetworkServer.active) return new BallisticTraceResult { X = end.x, Y = end.y, Z = end.z };
            var hit = CombatPhysicsTrace.Trace(shooter != null ? shooter.transform : null, origin, direction, range, radius, includePlayers);
            var target = hit.Collider != null ? hit.Collider.GetComponentInParent<NetworkHealth>() : null;
            return new BallisticTraceResult { Contact = hit.Contact, Blocked = hit.Contact && target == null,
                TargetNetId = target != null ? target.netId : 0, TargetLifeId = target != null ? target.LifeId : 0,
                X = hit.Point.x, Y = hit.Point.y, Z = hit.Point.z, NormalX = hit.Normal.x, NormalY = hit.Normal.y, NormalZ = hit.Normal.z };
        }
    }
}
