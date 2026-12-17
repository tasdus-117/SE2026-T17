using SmallArena.Protocol;
using SmallArena.Domain;
using Mirror;
using UnityEngine;

namespace SmallArena.Client
{
    /// <summary>Camera heading for locomotion and viewport-centre targets for combat.</summary>
    public static class CameraAim
    {
        private static readonly RaycastHit[] hits = new RaycastHit[64];
        public static bool TryDirection(Camera camera, out Vector3 direction)
        {
            direction = Vector3.zero;
            if (camera == null || !CombatAim.TryNormalizeHorizontal(camera.transform.forward.x,
                camera.transform.forward.z, out var x, out var z)) return false;
            direction = new Vector3(x, 0, z);
            return true;
        }

        public static bool TryDirection3D(Camera camera, out Vector3 direction)
        {
            direction = Vector3.zero;
            if (camera == null) return false;
            direction = camera.ViewportPointToRay(new Vector3(.5f, .5f)).direction;
            return true;
        }

        public static bool TryTarget(Camera camera, Vector3 origin, Transform owner, out Vector3 target)
        {
            target = origin;
            if (camera == null) return false;
            var ray = camera.ViewportPointToRay(new Vector3(.5f, .5f));
            var toOrigin = origin - ray.origin;
            var along = Vector3.Dot(toOrigin, ray.direction);
            var perpendicularSq = Mathf.Max(0, toOrigin.sqrMagnitude - along * along);
            var range = (float)WeaponProfile.Ranged.Range;
            if (perpendicularSq >= range * range) return false;
            var maximum = along + Mathf.Sqrt(range * range - perpendicularSq);
            // Ignore hits behind the player/hand plane so foreground cover behind the character never hijacks aim,
            // while keeping close-range targets (>= 0.35m ahead of origin) accurate.
            var minimum = Mathf.Max(0, along + 0.35f);
            if (maximum <= minimum) return false;
            var count = Physics.RaycastNonAlloc(ray, hits, maximum, (1 << 6) | (1 << 7) | (1 << 8), QueryTriggerInteraction.Ignore);
            var contacts = count == hits.Length
                ? Physics.RaycastAll(ray, maximum, (1 << 6) | (1 << 7) | (1 << 8), QueryTriggerInteraction.Ignore) : hits;
            if (contacts != hits) count = contacts.Length;
            var distance = maximum;
            for (var i = 0; i < count; i++)
            {
                var hit = contacts[i];
                if (hit.distance < minimum) continue;
                if (owner != null && hit.collider.transform.IsChildOf(owner)) continue;
                distance = Mathf.Min(distance, hit.distance);
            }
            // Remote replicas disable their movement collider. Use its capsule geometry for aim only.
            foreach (var identity in NetworkClient.spawned.Values)
            {
                if (identity == null || identity.transform == owner || !identity.gameObject.activeInHierarchy
                    || !identity.TryGetComponent<CharacterController>(out var capsule) || capsule.enabled) continue;
                if (identity.TryGetComponent<SmallArena.Networking.NetworkHealth>(out var health) && health.IsDead) continue;
                var capsuleDistance = CapsuleDistance(ray, capsule);
                if (capsuleDistance >= minimum) distance = Mathf.Min(distance, capsuleDistance);
            }
            target = ray.GetPoint(Mathf.Max(minimum, distance));
            return !float.IsNaN(target.x) && !float.IsNaN(target.y) && !float.IsNaN(target.z)
                && !float.IsInfinity(target.x) && !float.IsInfinity(target.y) && !float.IsInfinity(target.z);
        }

        private static float CapsuleDistance(Ray ray, CharacterController capsule)
        {
            var scale = capsule.transform.lossyScale;
            var radius = capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            var half = Mathf.Max(0, capsule.height * Mathf.Abs(scale.y) * .5f - radius);
            var offset = ray.origin - capsule.transform.TransformPoint(capsule.center);
            var d = ray.direction;
            var nearest = float.PositiveInfinity;
            var a = d.x * d.x + d.z * d.z;
            var b = offset.x * d.x + offset.z * d.z;
            var c = offset.x * offset.x + offset.z * offset.z - radius * radius;
            var discriminant = b * b - a * c;
            if (a > .000001f && discriminant >= 0)
            {
                var t = (-b - Mathf.Sqrt(discriminant)) / a;
                if (t >= 0 && Mathf.Abs(offset.y + t * d.y) <= half) nearest = t;
            }
            for (var end = -1; end <= 1; end += 2)
            {
                var sphere = offset - Vector3.up * (end * half);
                var projection = Vector3.Dot(sphere, d);
                discriminant = projection * projection - sphere.sqrMagnitude + radius * radius;
                if (discriminant < 0) continue;
                var t = -projection - Mathf.Sqrt(discriminant);
                if (t >= 0) nearest = Mathf.Min(nearest, t);
            }
            return nearest;
        }

        public static bool TryAim(Camera camera, Vector3 origin, Transform owner, out Vector3 direction, out float distance)
        {
            direction = Vector3.zero; distance = 0;
            if (!TryTarget(camera, origin, owner, out var target)) return false;
            var delta = target - origin;
            var horizontal = new Vector2(delta.x, delta.z).magnitude;
            if (horizontal < .001f) return false;
            // Existing ShotIntent carries horizontal unit heading, vertical slope, and distance.
            direction = delta / horizontal;
            distance = Mathf.Min(delta.magnitude, (float)WeaponProfile.Ranged.Range);
            return true;
        }

        public static Vector2 Move(Vector2 input, Camera camera)
        {
            if (!TryDirection(camera, out var forward)) forward = Vector3.forward;
            var right = Vector3.Cross(Vector3.up, forward);
            var world = Vector3.ClampMagnitude(right * input.x + forward * input.y, 1);
            return new Vector2(world.x, world.z);
        }
    }
}
