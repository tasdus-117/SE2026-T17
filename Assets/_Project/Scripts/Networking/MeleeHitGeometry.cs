using System.Collections.Generic;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Networking
{
    /// <summary>Shared geometry for server simulation and the offline rules adapter; no client hit resolution.</summary>
    public static class MeleeHitGeometry
    {
        public readonly struct SlapArcContact
        {
            public SlapArcContact(Collider collider, Vector3 point, float distance)
            { Collider = collider; Point = point; Distance = distance; }
            public Collider Collider { get; }
            public Vector3 Point { get; }
            public float Distance { get; }
        }

        public const float Cooldown = 1f;
        public const float Radius = 1.2f;
        public const float Reach = 1.8f;
        public const float HalfAngle = 70f;
        public static readonly Vector3 Offset = new Vector3(0f, 0.25f, 0.5f);
        private static readonly Collider[] slapOverlaps = new Collider[64];
        private static readonly Collider[] envOverlaps = new Collider[16];

        // CharacterController query shapes can shrink around their skin/contact boundary.
        // Gather conservatively, then test the intended sphere against the authoritative capsule.
        public static float CandidateRadius(float radius) => radius + 0.5f;

        public static bool TouchesSphere(Collider target, Vector3 center, float radius)
        {
            if (target is CharacterController body)
            {
                var scale = body.transform.lossyScale;
                var bodyRadius = body.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
                var halfSegment = Mathf.Max(0, body.height * Mathf.Abs(scale.y) * 0.5f - bodyRadius);
                var bodyCenter = body.transform.TransformPoint(body.center);
                var axis = body.transform.up;
                var closest = bodyCenter + axis * Mathf.Clamp(Vector3.Dot(center - bodyCenter, axis), -halfSegment, halfSegment);
                var combined = radius + bodyRadius;
                return (center - closest).sqrMagnitude <= combined * combined;
            }
            if (target is MeshCollider mesh && !mesh.convex) return false;
            return (target.ClosestPoint(center) - center).sqrMagnitude <= radius * radius;
        }

        public static Vector3 Center(Transform actor, Vector3 offset)
        {
            // Player roots are at capsule centre, not at the feet. Follow the actual controller
            // centre so the query stays at chest height instead of grazing the head cap.
            var body = actor.GetComponent<CharacterController>();
            var center = body != null ? actor.TransformPoint(body.center) : actor.position;
            return center + actor.rotation * offset;
        }

        public static bool InReach(Vector3 origin, Vector3 forward, Vector3 targetCenter, float reach = Reach)
        {
            var delta = targetCenter - origin;
            delta.y = 0;
            if (delta.sqrMagnitude > (reach + 0.001f) * (reach + 0.001f)) return false;
            return delta.sqrMagnitude < 0.000001f
                || Vector3.Dot(forward, delta.normalized) >= Mathf.Cos(HalfAngle * Mathf.Deg2Rad);
        }

        public static bool UsesFrontArc(WeaponKind kind, SlapComboStep step)
            => step != SlapComboStep.None || kind == WeaponKind.Unarmed || kind == WeaponKind.Broom;

        /// <summary>Capsule-accurate slap arc query with Layer 6 obstruction check, shared by Online server and Offline combat.</summary>
        public static void ResolveSlapArc(Transform owner, Vector3 origin, Vector3 rayDirection, SlapComboStep step,
            float baseRange, int targetLayerMask, List<SlapArcContact> results, out bool blockedByObstacle, out Vector3 blockedPoint)
            => ResolveMeleeArc(owner, origin, rayDirection, WeaponKind.Unarmed, step, baseRange, targetLayerMask, results, out blockedByObstacle, out blockedPoint);

        /// <summary>Capsule-accurate front melee arc query for Unarmed (combo or fallback) and Broom, with Layer 6 obstruction check.</summary>
        public static void ResolveMeleeArc(Transform owner, Vector3 origin, Vector3 rayDirection, WeaponKind kind, SlapComboStep step,
            float baseRange, int targetLayerMask, List<SlapArcContact> results, out bool blockedByObstacle, out Vector3 blockedPoint)
        {
            results.Clear();
            blockedByObstacle = false;
            var reach = step != SlapComboStep.None ? (float)SlapComboRules.ReachFor(step, baseRange) : baseRange;
            var horizontal = new Vector3(rayDirection.x, 0f, rayDirection.z);
            if (horizontal.sqrMagnitude < 0.000001f) horizontal = owner != null ? new Vector3(owner.forward.x, 0f, owner.forward.z) : Vector3.forward;
            if (horizontal.sqrMagnitude < 0.000001f) horizontal = Vector3.forward;
            horizontal.Normalize();
            blockedPoint = origin + rayDirection.normalized * reach;

            var embedded = Physics.OverlapSphereNonAlloc(origin, 0.02f, envOverlaps, 1 << 6, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < embedded; i++)
                if (envOverlaps[i] != null && (owner == null || !envOverlaps[i].transform.IsChildOf(owner)))
                { blockedByObstacle = true; blockedPoint = origin; return; }

            float centerYaw, halfAngle, sweepRadius;
            if (step != SlapComboStep.None)
            {
                centerYaw = step == SlapComboStep.LeftSlap ? -17.5f : step == SlapComboStep.RightSlap ? 17.5f : 0f;
                halfAngle = step == SlapComboStep.DoubleClap ? 48f : 42.5f;
                sweepRadius = step == SlapComboStep.DoubleClap ? 0.75f : 0.65f;
            }
            else if (kind == WeaponKind.Broom)
            {
                centerYaw = 0f;
                halfAngle = 55f;
                sweepRadius = 0.75f;
            }
            else
            {
                centerYaw = 0f;
                halfAngle = 45f;
                sweepRadius = 0.65f;
            }
            var arcForward = Quaternion.AngleAxis(centerYaw, Vector3.up) * horizontal;

            var queryCenter = origin + arcForward * (reach * 0.5f);
            var queryRadius = reach * 0.5f + sweepRadius + 0.55f;
            var count = Physics.OverlapSphereNonAlloc(queryCenter, queryRadius, slapOverlaps, targetLayerMask, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                var col = slapOverlaps[i];
                if (col == null || owner != null && col.transform.IsChildOf(owner)) continue;
                if (!TryComputeCapsuleContact(col, origin, rayDirection, arcForward, reach, halfAngle, sweepRadius, out var contactPoint, out var distance))
                    continue;
                if (Physics.Linecast(origin, contactPoint, out var blockHit, 1 << 6, QueryTriggerInteraction.Ignore))
                {
                    if (!blockedByObstacle || (blockHit.point - origin).sqrMagnitude < (blockedPoint - origin).sqrMagnitude)
                    { blockedByObstacle = true; blockedPoint = blockHit.point; }
                    continue;
                }
                results.Add(new SlapArcContact(col, contactPoint, distance));
            }
            if (results.Count > 1)
                results.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        }

        private static bool TryComputeCapsuleContact(Collider col, Vector3 origin, Vector3 rayDirection, Vector3 arcForward,
            float reach, float halfAngleDeg, float sweepRadius, out Vector3 contactPoint, out float surfaceDistance)
        {
            contactPoint = default;
            surfaceDistance = 0f;
            Vector3 bodyCenter;
            float bodyRadius, feetY, headY;
            if (col is CharacterController body)
            {
                var scale = body.transform.lossyScale;
                bodyRadius = body.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
                var halfHeight = Mathf.Max(bodyRadius, body.height * Mathf.Abs(scale.y) * 0.5f);
                bodyCenter = body.transform.TransformPoint(body.center);
                feetY = bodyCenter.y - halfHeight;
                headY = bodyCenter.y + halfHeight;
            }
            else if (col is MeshCollider mesh && !mesh.convex) return false;
            else
            {
                var bounds = col.bounds;
                bodyCenter = bounds.center;
                bodyRadius = Mathf.Max(bounds.extents.x, bounds.extents.z);
                feetY = bounds.min.y;
                headY = bounds.max.y;
            }

            if (origin.y < feetY - sweepRadius || origin.y > headY + sweepRadius) return false;
            var toCenter = new Vector3(bodyCenter.x - origin.x, 0f, bodyCenter.z - origin.z);
            var horizDist = toCenter.magnitude;
            surfaceDistance = Mathf.Max(0f, horizDist - bodyRadius);
            if (surfaceDistance > reach + 0.001f) return false;

            if (horizDist > 0.001f)
            {
                var angle = Vector3.Angle(arcForward, toCenter / horizDist);
                var radiusSlack = Mathf.Rad2Deg * Mathf.Atan2(bodyRadius * 0.5f, Mathf.Max(bodyRadius, horizDist));
                if (angle > halfAngleDeg + radiusSlack) return false;
            }

            var dir = horizDist > 0.001f ? toCenter / horizDist : arcForward;
            var hitY = Mathf.Clamp(origin.y + rayDirection.y * surfaceDistance, feetY, headY);
            var radiusAtHeight = bodyRadius;
            if (col is CharacterController)
            {
                var capOffset = hitY - Mathf.Clamp(hitY, feetY + bodyRadius, headY - bodyRadius);
                radiusAtHeight = Mathf.Sqrt(Mathf.Max(0f, bodyRadius * bodyRadius - capOffset * capOffset));
                surfaceDistance = Mathf.Max(0f, horizDist - radiusAtHeight);
                if (surfaceDistance > reach + 0.001f) return false;
            }
            contactPoint = new Vector3(bodyCenter.x - dir.x * radiusAtHeight, hitY, bodyCenter.z - dir.z * radiusAtHeight);
            return true;
        }
    }
}
