using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Client
{
    /// <summary>Pitch changes the view; combat and locomotion remain on the horizontal arena plane.</summary>
    public static class CameraAim
    {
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
            if (camera == null || !CombatAim.TryNormalizeHorizontal(camera.transform.forward.x,
                camera.transform.forward.z, out var x, out var z)) return false;
            // Default 30-deg downward third-person pitch (rawY = -0.5) stays horizontal so shots/throws never slam
            // into the floor; tilting upward past ~22 deg (down to ThirdPersonCameraController's 5-deg minimum pitch)
            // smoothly raises aim so human players can land headshots on level ground.
            const float neutralCeilingY = -0.375f;
            var rawY = camera.transform.forward.y;
            var y = rawY > neutralCeilingY ? Mathf.Clamp((rawY - neutralCeilingY) * 0.9f, 0f, 0.45f) : 0f;
            direction = new Vector3(x, y, z);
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
