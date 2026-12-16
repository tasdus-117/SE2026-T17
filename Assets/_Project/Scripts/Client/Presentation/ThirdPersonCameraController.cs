using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Input;
using SmallArena.Protocol;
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
        [SerializeField] private Vector3 followOffset = new Vector3(.9f, 1.35f, -4f);
        [SerializeField] private float smoothTime = 0.15f;
        [SerializeField] private float pitchAngle = 15f;
        [SerializeField] private float lookSensitivity = .12f;
        [SerializeField] private float minimumPitch = -10f;
        [SerializeField] private float maximumPitch = 65f;
        [SerializeField] private float orbitSmoothTime = .05f;

        private const float SprintFovBoost = 7f;
        private const float FovSmoothTime = 0.12f;

        private Vector3 currentVelocity;
        private Camera cachedCamera;
        private float baseFov;
        private ClientSettingsService settings;
        private float fovVelocity;
        private NetworkIdentity targetIdentity;
        private NetworkHealth targetHealth;
        private PlayerInputHandler input;
        private ISprintStateSource sprintSource;
#if !UNITY_SERVER
        private SmallArena.Client.UI.SprintSpeedFx sprintFx;
#endif
        private float yaw, desiredYaw, desiredPitch;
        private float yawVelocity, pitchVelocity;

        public Transform Target => target;

        public void SetTarget(Transform newTarget)
        {
            if (newTarget != null && newTarget.TryGetComponent<NetworkIdentity>(out var identity)
                && !identity.isLocalPlayer) newTarget = null;
            target = newTarget;
            targetIdentity = target != null ? target.GetComponent<NetworkIdentity>() : null;
            targetHealth = target != null ? target.GetComponent<NetworkHealth>() : null;
            input = target != null ? target.GetComponent<PlayerInputHandler>() : null;
            sprintSource = target != null ? target.GetComponent<ISprintStateSource>() : null;
            currentVelocity = Vector3.zero;
            if (target == null) ResetSprintFxImmediate();
        }

        private void Awake()
        {
            // Upgrade the previous serialized camera profile without editing scenes or resetting on respawn.
            if (followOffset == new Vector3(0f, 4.5f, -6f))
            {
                followOffset = new Vector3(.9f, 1.35f, -4f);
                pitchAngle = 15f;
                if (minimumPitch == 5f) minimumPitch = -10f;
            }
            cachedCamera = GetComponent<Camera>();
            baseFov = cachedCamera != null ? cachedCamera.fieldOfView : 60f;
#if !UNITY_SERVER
            sprintFx = GetComponent<SmallArena.Client.UI.SprintSpeedFx>() ?? gameObject.AddComponent<SmallArena.Client.UI.SprintSpeedFx>();
#endif
            desiredPitch = pitchAngle;
            ApplyRotation();
            // Serialized offline targets need the same cached input/ownership binding as network spawns.
            if (target != null) SetTarget(target);
        }

        private void OnEnable()
        {
            settings = ClientSettingsService.Shared;
            settings.Changed += ApplySettings;
            ApplySettings();
            currentVelocity = Vector3.zero;
            NetworkPlayer.OnLocalPlayerSpawned += HandleLocalPlayerSpawned;
            NetworkPlayer.OnLocalPlayerDespawned += HandleLocalPlayerDespawned;
            // The scene camera can enable after the local-player spawn callback.
            if (NetworkClient.localPlayer != null) SetTarget(NetworkClient.localPlayer.transform);
        }

        private void OnDisable()
        {
            if (settings != null) settings.Changed -= ApplySettings;
            NetworkPlayer.OnLocalPlayerSpawned -= HandleLocalPlayerSpawned;
            NetworkPlayer.OnLocalPlayerDespawned -= HandleLocalPlayerDespawned;
            currentVelocity = Vector3.zero;
            ResetSprintFxImmediate();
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

            if (input != null && input.CanLookCamera)
            {
                var look = input.LookInput;
                var sensitivity = lookSensitivity * settings.LookSensitivity;
                desiredYaw += look.x * sensitivity;
                desiredPitch = Mathf.Clamp(desiredPitch - look.y * sensitivity * (settings.InvertY ? -1 : 1), minimumPitch, maximumPitch);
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
            UpdateSprintFeedback();
            if (target == null) return;
            var desiredPosition = target.position + Quaternion.Euler(pitchAngle - 15f, yaw, 0) * followOffset;
            transform.position = Vector3.SmoothDamp(transform.position, desiredPosition,
                ref currentVelocity, smoothTime);
            ApplyRotation();
        }

        private bool IsLocalTargetSprinting()
        {
            if (target == null || input == null || !input.CanCollectGameplayInput) return false;
            if (targetIdentity != null)
            {
                if (!targetIdentity.isLocalPlayer) return false;
                if (NetworkClient.active && !NetworkClient.ready) return false;
                if (targetHealth != null && !targetHealth.CanAct) return false;
                var move = input.MoveInput;
                return SprintRules.IsActive(input.SprintHeld, move.x, move.y);
            }
            return sprintSource != null && sprintSource.IsSprinting;
        }

        private void UpdateSprintFeedback()
        {
            var sprinting = IsLocalTargetSprinting() && settings.SprintFx;
            if (cachedCamera != null)
            {
                var desiredFov = sprinting ? baseFov + SprintFovBoost : baseFov;
                cachedCamera.fieldOfView = Mathf.SmoothDamp(cachedCamera.fieldOfView, desiredFov, ref fovVelocity, FovSmoothTime);
            }
#if !UNITY_SERVER
            if (sprintFx != null && sprintFx.isActiveAndEnabled) sprintFx.SetSprinting(sprinting, Time.deltaTime);
#endif
        }

        private void ResetSprintFxImmediate()
        {
            fovVelocity = 0f;
            if (cachedCamera != null) cachedCamera.fieldOfView = baseFov;
#if !UNITY_SERVER
            if (sprintFx != null) sprintFx.ResetImmediate();
#endif
        }

        private void ApplySettings()
        {
            baseFov = settings.FieldOfView;
            if (cachedCamera != null) cachedCamera.fieldOfView = baseFov;
        }

        private void ApplyRotation() => transform.rotation = Quaternion.Euler(pitchAngle, yaw, 0f);
    }
}
