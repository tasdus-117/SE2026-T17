using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Client.Presentation
{
    /// <summary>Read-only actor decoration; official pose, input, collision and combat stay on the parent.</summary>
    [DisallowMultipleComponent]
    public sealed partial class BeanVisual : MonoBehaviour, IOfflineVisualRefresh
    {
        [SerializeField] private Renderer[] skin = null;
        [SerializeField] private Material[] slotMaterials = null;
        [SerializeField] private GameObject[] speciesVariants = null;
        [SerializeField] private Transform[] limbs = null;
        [SerializeField] private GameObject stick = null;
        [SerializeField, Range(0, 3)] private int offlineSlot = 0;
        [SerializeField] private float idleSway = 2.5f;
        [SerializeField, Min(1)] private float idleSeconds = 2.6f;
        [SerializeField, Range(0, .03f)] private float idleBreath = .015f;
        [SerializeField] private float strideLength = 1.5f;
        [SerializeField, Min(1)] private float turnResponse = 28f;
        [SerializeField, Range(0, .25f)] private float footLift = .16f;
        [SerializeField, Range(0, 70)] private float armSwing = 48f;
        [SerializeField] private float walkSway = 7f;
        [SerializeField, Range(0, .1f)] private float walkBounce = .06f;
        [SerializeField, Range(.08f, .12f)] private float landingSquash = .1f;
        [SerializeField, Range(.15f, .25f)] private float landingSeconds = .22f;
        [SerializeField] private LayerMask supportLayers = 1 << 6;
        private Transform actor;
        private NetworkHealth health;
        private NetworkCombat combat;
        private ICombatPresentationSource combatSource;
        private IOfflineSlotSource slotSource;
        private CharacterController observedController;
        private IHealthSource offlineHealth;
        private PlayerController offlinePlayer;
        private Vector3 previous, velocity;
        private Vector3 fixedPosition, fixedVelocity;
        private double observedFixedTime;
        private Quaternion facing, desiredFacing;
        private bool moving;
        // Builder binds Arm0/Arm1/Foot0/Foot1 to left/right in this order.
        private const int LeftArm = 0, RightArm = 1, LeftFoot = 2, RightFoot = 3;
        private RestPose rootPose, socketPose;
        private RestPose[] limbPoses, eyePoses;
        private SpeciesPose[] speciesPoses;
        private Spring wobblePitch, wobbleRoll, earSpring;
        private float earLag, airPhase, wagPhase, idleTime;
        private Quaternion heading;
        private float bodyPitch, bodyRoll;

        private void AddTilt(float pitch, float roll)
        {
            bodyPitch += pitch;
            bodyRoll += roll;
            transform.localRotation = heading * Quaternion.Euler(bodyPitch, 0, bodyRoll);
        }
        private IMatchStateSource offlineMatch;
        private int appliedSlot = -1;
        private float stride, idlePhase, walkWeight, airWeight;
        private float capsuleBottom = -1, airTime, landingTime;
        private bool motionReady, grounded, landingArmed;
        private long observedLife;
        private string observedSession;
        private GameObject gun = null, muzzleFlash = null;
        private Material propMaterial = null;
        private AttackExecutedEvent action;
        private double actionUntil, actionStarted;
        public bool GunVisible => gun != null && gun.activeSelf;
        public bool CombatPoseActive => isActiveAndEnabled && combatSource != null && combatSource.CanPresentCombat && Time.timeAsDouble < actionUntil;
        private readonly struct RestPose
        {
            public readonly Transform Target;
            public readonly Vector3 Position, Scale;
            public readonly Quaternion Rotation;
            public RestPose(Transform target)
            { Target = target; Position = target.localPosition; Rotation = target.localRotation; Scale = target.localScale; }
            public void Restore() { if (Target == null) return; Target.localPosition = Position; Target.localRotation = Rotation; Target.localScale = Scale; }
        }
        private struct Spring
        {
            private float angle, rate;

            // Integrate a damped oscillator in closed form, including long render frames.
            public float Step(float impulse, float dt, float limit)
            {
                const float damping = 8f, frequency = 15f;
                rate += impulse;
                var decay = Mathf.Exp(-damping * dt);
                var sin = Mathf.Sin(frequency * dt);
                var cos = Mathf.Cos(frequency * dt);
                var b = (rate + damping * angle) / frequency;
                var next = decay * (angle * cos + b * sin);
                rate = decay * frequency * (b * cos - angle * sin) - damping * next;
                angle = Mathf.Clamp(next, -limit, limit);
                return angle;
            }
        }

        private readonly struct SpeciesPose
        {
            public readonly RestPose Left, Right, Tail;
            public SpeciesPose(Transform root)
            {
                Left = new RestPose(root.Find("Ear0"));
                Right = new RestPose(root.Find("Ear1"));
                Tail = new RestPose(root.Find("Tail"));
            }

            public void Restore() { Left.Restore(); Right.Restore(); Tail.Restore(); }
        }

        private void AnimateSpecies(float dt, float sprint, float roll, float verticalChange, float glance)
        {
            if (appliedSlot < 0) return;
            var pose = speciesPoses[appliedSlot];
            var softness = appliedSlot == 1 ? 1.5f : appliedSlot == 0 ? 1f : .55f;
            var bend = earSpring.Step(-verticalChange * 56, dt, 22);
            var flutter = Mathf.Sin(stride - .85f) * walkWeight;
            var twitch = Mathf.Sin(idlePhase * 3) * 2 + glance * 11;
            var pitch = (bend + flutter * 8 - sprint * 15) * softness;
            earLag = Mathf.Lerp(earLag, roll, 1 - Mathf.Exp(-dt * 13));
            var sway = (earLag - roll) * softness;
            pose.Left.Target.localRotation = pose.Left.Rotation * Quaternion.Euler(pitch, 0, sway + twitch);
            pose.Right.Target.localRotation = pose.Right.Rotation * Quaternion.Euler(pitch - flutter * 5, 0, sway - twitch * .7f);
            wagPhase = Mathf.Repeat(wagPhase + dt * (4 + 11 * walkWeight + 9 * sprint), 2 * Mathf.PI);
            var wag = Mathf.Sin(wagPhase) * (14 + 17 * walkWeight);
            pose.Tail.Target.localRotation = Quaternion.Euler(7 * Mathf.Cos(wagPhase) - bend * .4f, wag, wag * .38f)
                * pose.Tail.Rotation;
        }

        private void PoseLimbs(Vector3 localVelocity, bool ranged, bool buffed, float sprint)
        {
            var travel = new Vector3(localVelocity.x, 0, localVelocity.z).normalized;
            for (var i = 0; i < limbPoses.Length; i++)
            {
                var pose = limbPoses[i];
                var left = i == LeftArm || i == LeftFoot;
                var side = left ? -1 : 1;
                var phase = Mathf.Repeat(stride + (left ? 0 : Mathf.PI), Mathf.PI * 2);
                var swing = phase < Mathf.PI;
                var progress = swing ? phase / Mathf.PI : (phase - Mathf.PI) / Mathf.PI;
                var reach = swing ? Mathf.SmoothStep(-1, 1, progress) : Mathf.Lerp(1, -1, progress);
                var kick = side * Mathf.Sin(airPhase);
                if (i >= LeftFoot)
                {
                    var step = travel * (reach * strideLength * .25f)
                        + Vector3.up * (swing ? Mathf.Sin(progress * Mathf.PI) * footLift : 0);
                    var tuck = new Vector3(side * .04f, .13f + .065f * kick, kick * .205f);
                    pose.Target.localPosition = pose.Position + Vector3.Lerp(step * walkWeight, tuck, airWeight);
                    pose.Target.localRotation = pose.Rotation * Quaternion.Euler(
                        Mathf.Lerp((-Mathf.Sin(phase) * 11 - 30 * reach * travel.z) * walkWeight,
                            -24 - kick * 32, airWeight), 0, side * airWeight * 12 + reach * travel.x * 30 * walkWeight);
                    continue;
                }

                var grip = left && buffed;
                var weight = walkWeight * (grip ? .22f : 1);
                var spread = side * (12 + 8 * Mathf.Sin(phase) + sprint * 9) * weight;
                var rotation = Quaternion.Euler(reach * (armSwing + 13 * sprint) * weight, 0, spread);
                if (ranged || CombatPoseActive)
                {
                    var remaining = Mathf.Clamp01((float)(actionUntil - Time.timeAsDouble) / (action.IsThrow ? .5f : action.Weapon == WeaponMode.Ranged ? .26f : .4f));
                    var extension = CombatPoseActive ? remaining * remaining : 0;
                    rotation = Quaternion.Euler(ranged ? -72 - extension * 16 : -95 * extension, side * extension * 12, 0);
                }
                else if (!grip)
                {
                    var wave = Quaternion.Euler(24 + kick * 33, 0, side * (83 + 22 * Mathf.Cos(airPhase + side)));
                    rotation = Quaternion.Slerp(rotation, wave, airWeight);
                }
                RotateArm(pose, rotation);
            }
        }

        private static void RotateArm(RestPose pose, Quaternion rotation)
        {
            var upper = pose.Rotation * Vector3.up * (pose.Scale.y * .5f);
            pose.Target.localRotation = rotation * pose.Rotation;
            pose.Target.localPosition = pose.Position + upper - rotation * upper;
        }

        public int DisplayedSlot => appliedSlot;
        public bool WeaponVisible => stick != null && stick.activeSelf;
        public bool SlapHandsVisible
        {
            get
            {
#if UNITY_SERVER
                return false;
#else
                return leftSlapHand != null && leftSlapHand.activeSelf && rightSlapHand != null && rightSlapHand.activeSelf;
#endif
            }
        }

        private void Awake()
        {
#if !UNITY_SERVER
#if !UNITY_EDITOR
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                enabled = false;
                return;
            }
#endif
            InitializeVisuals();
#else
            enabled = false;
#endif
        }
        private void InitializeVisuals()
        {
            actor = transform.parent != null ? transform.parent : transform;
            health = actor.GetComponent<NetworkHealth>(); combat = actor.GetComponent<NetworkCombat>();
            combatSource = combat != null ? (ICombatPresentationSource)combat : actor.GetComponent<ICombatPresentationSource>();
            slotSource = actor.GetComponent<IOfflineSlotSource>();
            offlineHealth = actor.GetComponent<IHealthSource>();
            offlinePlayer = actor.GetComponent<PlayerController>();
            rootPose = new RestPose(transform);
            facing = desiredFacing = actor == transform ? transform.rotation : Quaternion.LookRotation(actor.forward);
            limbPoses = new RestPose[limbs.Length];
            for (var i = 0; i < limbs.Length; i++) limbPoses[i] = new RestPose(limbs[i]);
            speciesPoses = new SpeciesPose[speciesVariants.Length];
            for (var i = 0; i < speciesVariants.Length; i++)
                speciesPoses[i] = new SpeciesPose(speciesVariants[i].transform);
            eyePoses = new RestPose[4];
            for (var i = 0; i < 4; i++)
            {
                var eye = transform.Find("Face/" + (i < 2 ? "Eye" : "Pupil") + i % 2);
                if (eye != null) eyePoses[i] = new RestPose(eye);
            }
            var socket = transform.Find("WeaponSocket"); if (socket != null) socketPose = new RestPose(socket);
            observedController = actor.GetComponent<CharacterController>();
            if (observedController != null) capsuleBottom = observedController.center.y - observedController.height * .5f;
            else if (actor.TryGetComponent<CapsuleCollider>(out var capsule)) capsuleBottom = capsule.center.y - capsule.height * .5f;
            if (health == null && offlineHealth != null)
                foreach (var root in actor.gameObject.scene.GetRootGameObjects())
                    foreach (var component in root.GetComponents<MonoBehaviour>())
                        if (component is IMatchStateSource source) offlineMatch = source;
            if (actor != transform && actor.TryGetComponent<Renderer>(out var legacy)) legacy.forceRenderingOff = true;
            InitializeCombatVisuals();
        }
        private void OnEnable()
        {
            // Offline fixtures/scene overrides can remove network adapters between enables.
            if (speciesPoses == null) return;
            if (actor != null)
            {
                health = actor.GetComponent<NetworkHealth>(); combat = actor.GetComponent<NetworkCombat>();
                combatSource = combat != null ? (ICombatPresentationSource)combat : actor.GetComponent<ICombatPresentationSource>();
                slotSource = actor.GetComponent<IOfflineSlotSource>();
                offlineHealth = actor.GetComponent<IHealthSource>(); motionSource = actor.GetComponent<ICombatMotionSource>();
                offlinePlayer = actor.GetComponent<PlayerController>();
            }
            if (combatSource != null)
            {
                EnsureWeaponProps();
                combatSource.AttackExecuted += ObserveAction;
            }
            if (offlineHealth != null) { observedHp = offlineHealth.CurrentHealth; offlineHealth.OnHealthChanged += ObserveHealth; }
            appliedSlot = -1; ResetMotion(); ResetExpressions();
        }
        public void RefreshOfflineSources()
        {
#if !UNITY_SERVER
            if (speciesPoses == null) return;
            if (combatSource != null) combatSource.AttackExecuted -= ObserveAction;
            health = actor.GetComponent<NetworkHealth>();
            combat = actor.GetComponent<NetworkCombat>();
            combatSource = combat != null ? (ICombatPresentationSource)combat : actor.GetComponent<ICombatPresentationSource>();
            slotSource = actor.GetComponent<IOfflineSlotSource>();
            offlinePlayer = actor.GetComponent<PlayerController>();
            motionSource = actor.GetComponent<ICombatMotionSource>();
            if (combatSource != null)
            {
                combatSource.AttackExecuted += ObserveAction;
                EnsureWeaponProps();
            }
            appliedSlot = -1;
#endif
        }
        private void ObserveAction(AttackExecutedEvent value)
        {
            if (combatSource == null || !combatSource.CanPresentCombat) return;
            if (health != null && health.IsLifecycleBound && (value.SessionId != health.SessionId
                || value.LifeId != health.LifeId || value.BindingGeneration != health.BindingGeneration)) return;
            if (value.Sequence != 0 && action.Sequence == value.Sequence && action.LifeId == value.LifeId
                && action.SessionId == value.SessionId && action.BindingGeneration == value.BindingGeneration) return;
            var age = Mathf.Max(0, (float)(VisualNow - value.ServerTime));
            var duration = value.IsThrow ? .5 : value.ComboStep != SlapComboStep.None ? SlapComboRules.PoseSeconds(value.ComboStep) : WeaponProfile.PoseSeconds(value.Kind);
            if (age >= duration) return;
            action = value; actionStarted = Time.timeAsDouble - age;
            actionUntil = actionStarted + duration;
        }
        private void LateUpdate()
        {
#if !UNITY_SERVER
            UpdateVisuals();
#endif
        }
        private void UpdateVisuals()
        {
            var networked = health != null && health.IsLifecycleBound;
            var slot = networked ? health.SlotIndex : slotSource != null ? slotSource.OfflineSlot : offlineSlot;
            if (slot >= 0 && slot < slotMaterials.Length && appliedSlot != slot)
            {
                // Reassign asset references on this instance, never mutate the shared material.
                foreach (var renderer in skin) renderer.sharedMaterial = slotMaterials[slot];
                if (appliedSlot >= 0) speciesPoses[appliedSlot].Restore();
                for (var i = 0; i < speciesVariants.Length; i++) speciesVariants[i].SetActive(i == slot);
                appliedSlot = slot;
                TintSlapHandsForSlot(slot);
            }
            var alive = health != null ? !health.IsDead : offlineHealth == null || offlineHealth.CurrentHealth > 0;
            if (combat != null && combat.PendingAttack.Sequence != 0) ObserveAction(combat.PendingAttack);
            if (combatSource != null && !combatSource.CanPresentCombat) actionUntil = 0;
            if (combatSource != null && combatSource.HasEquippedWeapon && action.IsThrow) actionUntil = 0;
            var kind = CombatPoseActive ? action.Kind : combatSource != null ? combatSource.EquippedKind : WeaponKind.Unarmed;
            var equipped = alive && combatSource != null && (combatSource.HasEquippedWeapon || CombatPoseActive && !action.IsThrow && action.Kind != WeaponKind.Unarmed);
            var ranged = equipped && kind == WeaponKind.FishGun;
            var buffed = equipped && !ranged;
            var slapHandsActive = alive && !equipped && combatSource != null && SlapComboRules.IsEnabled(combatSource.StageIndex, combatSource.EquippedKind);
            if (gun != null) gun.SetActive(ranged);
            if (stick != null) stick.SetActive(equipped && kind == WeaponKind.Slipper);
            if (broom != null) broom.SetActive(equipped && kind == WeaponKind.Broom);
            SetSlapHandsActive(slapHandsActive);
            if (muzzleFlash != null) muzzleFlash.SetActive(ranged && CombatPoseActive && !action.IsThrow && action.Weapon == WeaponMode.Ranged && Time.timeAsDouble - actionStarted < .08);
            var delta = actor == transform ? Vector3.zero : actor.position - previous; previous = actor.position;
            var dt = Time.deltaTime;
            var terminal = health != null ? health.Result != PlayerMatchResult.Playing || networked && health.MatchPhase == MatchLifecyclePhase.Ended
                : offlineMatch != null && offlineMatch.CurrentState != MatchState.Playing;
            var newLife = health != null && (observedLife != health.LifeId || observedSession != health.SessionId);
            if (!alive || terminal || newLife || dt <= 0 || dt > .25f || delta.sqrMagnitude > 6.25f)
            {
                if (newLife) { hurtUntil = 0; deathStarted = 0; }
                ResetMotion(); UpdateSlapHands(slapHandsActive); UpdateExpressions(alive); return;
            }
            var observedVelocity = delta / dt;
            if (health != null && health.isServer && observedController != null && observedController.enabled)
            {
                // Host poses advance on physics ticks; retain that sample between render frames.
                var fixedTime = Time.fixedTimeAsDouble;
                if (fixedTime > observedFixedTime)
                {
                    fixedVelocity = (actor.position - fixedPosition) / (float)(fixedTime - observedFixedTime);
                    fixedPosition = actor.position; observedFixedTime = fixedTime;
                }
                observedVelocity = fixedVelocity;
            }
            var lastVelocity = velocity;
            velocity = Vector3.Lerp(velocity, Vector3.ClampMagnitude(observedVelocity, 12), 1 - Mathf.Exp(-dt * 12));
            var observedMove = new Vector3(observedVelocity.x, 0, observedVelocity.z);
            moving = observedMove.sqrMagnitude > (moving ? .08f * .08f : .18f * .18f);
            var offlineHuman = health == null && offlinePlayer != null && offlinePlayer.isActiveAndEnabled;
            if (networked && combat != null) desiredFacing = Quaternion.LookRotation(PoseDirection);
            else if (offlineHuman || combatSource != null && combatSource.AttackPoseActive) desiredFacing = ActorHorizontalFacing();
            else if (moving) desiredFacing = Quaternion.LookRotation(observedMove);
            facing = networked || offlineHuman ? desiredFacing : Quaternion.Slerp(facing, desiredFacing, 1 - Mathf.Exp(-turnResponse * dt));
            var localVelocity = Quaternion.Inverse(facing) * velocity;
            // Replica controllers are disabled. Probe only the replicated Environment geometry.
            // A 1cm contact margin covers the exact 8cm controller skin/float boundary on replicas.
            // shortcut: moving platforms/short unannounced teleports need an authoritative pose flag if introduced.
            var supported = actor == transform || observedController != null && observedController.enabled && observedController.isGrounded
                || observedVelocity.y < .6f && Physics.SphereCast(actor.TransformPoint(new Vector3(0, capsuleBottom + .23f, 0)),
                .12f, Vector3.down, out _, .20f, supportLayers, QueryTriggerInteraction.Ignore);
            if (!motionReady) { grounded = supported; motionReady = true; }
            else if (!supported)
            {
                airTime += dt;
                // Do not arm a bounce on the first unsupported sample after a teleport.
                if (airTime > .045f) { grounded = false; landingArmed = true; }
            }
            else
            {
                if (!grounded && landingArmed) landingTime = landingSeconds;
                grounded = true; airTime = 0; landingArmed = false;
            }
            var airborne = !grounded && landingArmed;
            airWeight = Mathf.Lerp(airWeight, airborne ? 1 : 0, 1 - Mathf.Exp(-dt * 18));
            landingTime = Mathf.Max(0, landingTime - dt);
            var landing = 1 - landingTime / landingSeconds;
            var squash = Mathf.Sin(3 * Mathf.PI * landing) * (1 - landing) * landingSquash * 1.22f;
            var speed = new Vector2(velocity.x, velocity.z).magnitude;
            walkWeight = Mathf.Lerp(walkWeight, grounded ? Mathf.Clamp01((speed - .12f) / 3f) : 0, 1 - Mathf.Exp(-dt * 12));
            var sprint = Mathf.InverseLerp(5.2f, 7.8f, speed) * walkWeight;
            idleTime = Mathf.Repeat(idleTime + dt, 2 * idleSeconds);
            idlePhase = idleTime * Mathf.PI * 2 / idleSeconds;
            var glance = Mathf.SmoothStep(0, 1, 1 - Mathf.Abs(idleTime - 1.7f) / .52f) * (1 - walkWeight);
            // Limit phase jumps from delayed replica packets while allowing full sprint cadence.
            if (grounded) stride = Mathf.Repeat(stride + Mathf.Min(dt * 36,
                observedMove.magnitude * dt * Mathf.PI * 2 / Mathf.Max(.5f, strideLength)), Mathf.PI * 2);
            else airPhase = Mathf.Repeat(airPhase + dt * 17, 2 * Mathf.PI);
            var cycle = Mathf.Sin(stride);
            var breathing = Mathf.Sin(idlePhase);
            var scaleY = grounded ? 1 + breathing * idleBreath * (1 - walkWeight) - squash
                : 1 + airWeight * Mathf.Lerp(.02f, .07f, Mathf.Clamp01(velocity.y / 6));
            var width = 1 / Mathf.Sqrt(scaleY);
            transform.localScale = Vector3.Scale(rootPose.Scale, new Vector3(width, scaleY, width));

            var change = Quaternion.Inverse(facing) * (velocity - lastVelocity);
            var pitch = wobblePitch.Step(-change.z * 54, dt, 10);
            var roll = wobbleRoll.Step(change.x * 54, dt, 10);
            // Add weight transfer over the planted foot to the authored base sway.
            roll += Mathf.Lerp(breathing * idleSway + glance * 6, cycle * (walkSway + 5 + sprint * 2), walkWeight);
            pitch += Mathf.Lerp(walkWeight * 3 + sprint * 11, Mathf.Clamp(-velocity.y * 1.8f, -10, 12), airWeight);
            heading = actor == transform ? rootPose.Rotation : Quaternion.Inverse(actor.rotation) * facing;
            bodyPitch = bodyRoll = 0;
            AddTilt(pitch, roll);
            AnimateSpecies(dt, sprint, roll, change.y, glance);
            PoseLimbs(localVelocity, ranged, buffed, sprint);
            if (socketPose.Target != null && limbPoses.Length > 0)
            {
                var arm = limbPoses[LeftArm]; var hand = Vector3.down * arm.Scale.y * .5f;
                socketPose.Target.localPosition = socketPose.Position + arm.Target.localPosition + arm.Target.localRotation * hand
                    - arm.Position - arm.Rotation * hand;
                // The existing stick uses world +Z melee, independent of locomotion yaw/sway.
                socketPose.Target.rotation = (networked ? facing : Quaternion.LookRotation(actor.forward)) * socketPose.Rotation;
                if (CombatPoseActive) socketPose.Target.rotation *= Quaternion.Euler(-12 * Mathf.Clamp01((float)(actionUntil - Time.timeAsDouble) * 3), 0, 0);
            }
            // Anchor the lowest ellipsoid foot to its authored floor; never move the actor/collider.
            var lowest = float.PositiveInfinity; var floor = float.PositiveInfinity;
            for (var i = LeftFoot; i <= RightFoot && i < limbPoses.Length; i++)
            {
                var foot = limbPoses[i]; var t = foot.Target;
                var matrix = Matrix4x4.TRS(Vector3.zero, transform.localRotation, transform.localScale)
                    * Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale);
                lowest = Mathf.Min(lowest, matrix.m13 - .5f * Mathf.Sqrt(matrix.m10 * matrix.m10 + matrix.m11 * matrix.m11 + matrix.m12 * matrix.m12));
                floor = Mathf.Min(floor, (foot.Position.y - foot.Scale.y * .5f) * rootPose.Scale.y);
            }
            transform.localPosition = rootPose.Position + Vector3.up * (grounded ? floor - lowest + Mathf.Abs(cycle) * walkBounce * walkWeight : 0);
            var blinkTime = Mathf.Repeat(idleTime, idleSeconds);
            var openness = 1 - .94f * Mathf.SmoothStep(0, 1, 1 - Mathf.Abs(blinkTime - idleSeconds + .13f) / .095f);
            SetEyeOpenness(openness);
            UpdateExpressions(alive);
            UpdateSlapHands(slapHandsActive);
            AnimateWeapon(kind);
        }
        private void SetEyeOpenness(float openness)
        {
            for (var i = 0; i < eyePoses.Length; i++)
            {
                var eye = eyePoses[i];
                if (eye.Target == null) continue;
                eye.Target.localScale = Vector3.Scale(eye.Scale, new Vector3(1, openness, 1));
                if (i >= 2)
                {
                    var center = eyePoses[i - 2].Position.y;
                    eye.Target.localPosition = eye.Position + Vector3.up * ((center - eye.Position.y) * (1 - openness));
                }
            }
        }

        private void ResetMotion()
        {
            if (actor == null) return;
            actionUntil = 0;
            action = default;
            if (muzzleFlash != null) muzzleFlash.SetActive(false);
            previous = actor.position; velocity = Vector3.zero; stride = idlePhase = walkWeight = airWeight = 0;
            wobblePitch = wobbleRoll = earSpring = default;
            idleTime = airPhase = wagPhase = earLag = 0;
            foreach (var pose in speciesPoses) pose.Restore();
            fixedPosition = actor.position; fixedVelocity = Vector3.zero; observedFixedTime = Time.fixedTimeAsDouble;
            if (health == null && offlinePlayer != null && offlinePlayer.isActiveAndEnabled)
                facing = desiredFacing = ActorHorizontalFacing();
            else
                desiredFacing = facing;
            moving = false;
            motionReady = grounded = landingArmed = false; airTime = landingTime = 0;
            if (health != null) { observedLife = health.LifeId; observedSession = health.SessionId; }
            rootPose.Restore(); foreach (var pose in limbPoses) pose.Restore();
            heading = actor == transform ? rootPose.Rotation : Quaternion.Inverse(actor.rotation) * facing;
            bodyPitch = bodyRoll = 0;
            transform.localRotation = heading;
            foreach (var eye in eyePoses) eye.Restore(); socketPose.Restore();
            if (socketPose.Target != null) socketPose.Target.rotation = Quaternion.LookRotation(actor.forward) * socketPose.Rotation;
        }
        private void OnDisable()
        {
            if (speciesPoses == null) return;
            if (combatSource != null) combatSource.AttackExecuted -= ObserveAction;
            if (offlineHealth != null) offlineHealth.OnHealthChanged -= ObserveHealth;
            ResetMotion();
            ResetExpressions();
            if (stick != null) stick.SetActive(false);
            if (gun != null) gun.SetActive(false);
            if (broom != null) broom.SetActive(false);
            SetSlapHandsActive(false);
        }
        private Quaternion ActorHorizontalFacing()
        {
            var forward = new Vector3(actor.forward.x, 0, actor.forward.z);
            return Quaternion.LookRotation(forward.sqrMagnitude > .000001f ? forward : Vector3.forward);
        }
        private void OnDestroy() { if (propMaterial != null) Destroy(propMaterial); }
    }
}
