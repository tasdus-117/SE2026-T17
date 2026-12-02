using Mirror;
using SmallArena.Networking;
using SmallArena.Input;
using UnityEngine;

namespace SmallArena.Client.Presentation
{
    /// <summary>Local orbit view independent of actor heading, followed after character movement.</summary>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class ThirdPersonCameraController : MonoBehaviour
    {
        [SerializeField] private Transform target;
        [SerializeField] private Vector3 followOffset = new Vector3(0f, 4.5f, -6f);
        [SerializeField] private float smoothTime = 0.15f;
        [SerializeField] private float pitchAngle = 30f;
        [SerializeField] private float lookSensitivity = .12f;
        [SerializeField] private float minimumPitch = 5f;
        [SerializeField] private float maximumPitch = 65f;
        [SerializeField] private float orbitSmoothTime = .05f;

        private Vector3 currentVelocity;
        private NetworkIdentity targetIdentity;
        private PlayerInputHandler input;
        private float yaw, desiredYaw, desiredPitch;
        private float yawVelocity, pitchVelocity;

        public Transform Target => target;

        public void SetTarget(Transform newTarget)
        {
            if (newTarget != null && newTarget.TryGetComponent<NetworkIdentity>(out var identity)
                && !identity.isLocalPlayer) newTarget = null;
            target = newTarget;
            targetIdentity = target != null ? target.GetComponent<NetworkIdentity>() : null;
            input = target != null ? target.GetComponent<PlayerInputHandler>() : null;
            currentVelocity = Vector3.zero;
            yawVelocity = pitchVelocity = 0;
            desiredYaw = yaw;
            desiredPitch = pitchAngle;
        }

        private void Awake()
        {
            desiredPitch = pitchAngle;
            ApplyRotation();
            // Serialized offline targets need the same cached input/ownership binding as network spawns.
            if (target != null) SetTarget(target);
        }

        private void OnEnable()
        {
            currentVelocity = Vector3.zero;
            NetworkPlayer.OnLocalPlayerSpawned += HandleLocalPlayerSpawned;
            NetworkPlayer.OnLocalPlayerDespawned += HandleLocalPlayerDespawned;
            // The scene camera can enable after the local-player spawn callback.
            if (NetworkClient.localPlayer != null) SetTarget(NetworkClient.localPlayer.transform);
        }

        private void OnDisable()
        {
            NetworkPlayer.OnLocalPlayerSpawned -= HandleLocalPlayerSpawned;
            NetworkPlayer.OnLocalPlayerDespawned -= HandleLocalPlayerDespawned;
            currentVelocity = Vector3.zero;
        }

        private void HandleLocalPlayerSpawned(NetworkPlayer player)
        {
            if (player.IsLocalControllable) SetTarget(player.transform);
        }

        private void HandleLocalPlayerDespawned(NetworkPlayer player)
        {
            if (target == player.transform) SetTarget(null);
        }

        private void Update()
        {
            if (target == null) return;
            if (targetIdentity != null && !targetIdentity.isLocalPlayer)
            {
                SetTarget(null);
                return;
            }

            if (input != null && input.CanCollectGameplayInput)
            {
                var look = input.LookInput;
                desiredYaw += look.x * lookSensitivity;
                desiredPitch = Mathf.Clamp(desiredPitch - look.y * lookSensitivity, minimumPitch, maximumPitch);
                yaw = Mathf.SmoothDampAngle(yaw, desiredYaw, ref yawVelocity, orbitSmoothTime);
                pitchAngle = Mathf.SmoothDampAngle(pitchAngle, desiredPitch, ref pitchVelocity, orbitSmoothTime);
            }
            else
            {
                desiredYaw = yaw; desiredPitch = pitchAngle;
                yawVelocity = pitchVelocity = 0;
            }
            ApplyRotation();
        }

        private void LateUpdate()
        {
            if (target == null) return;
            var desiredPosition = target.position + Quaternion.Euler(pitchAngle - 30f, yaw, 0) * followOffset;
            transform.position = Vector3.SmoothDamp(transform.position, desiredPosition,
                ref currentVelocity, smoothTime);
            ApplyRotation();
        }

        private void ApplyRotation() => transform.rotation = Quaternion.Euler(pitchAngle, yaw, 0f);
    }
}
