using System;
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
        [Serializable]
        public struct AnimalRigBinding
        {
            public GameObject Root;
            public Renderer MeshRenderer;
            public Transform Hips;
            public Transform Spine;
            public Transform Chest;
            public Transform Neck;
            public Transform Head;
            public Transform LeftShoulder;
            public Transform LeftArm;
            public Transform LeftForeArm;
            public Transform LeftHand;
            public Transform RightShoulder;
            public Transform RightArm;
            public Transform RightForeArm;
            public Transform RightHand;
            public Transform LeftUpLeg;
            public Transform LeftLeg;
            public Transform LeftFoot;
            public Transform RightUpLeg;
            public Transform RightLeg;
            public Transform RightFoot;
            public Transform Tail;
        }

        [SerializeField] private Renderer[] skin = null;
        [SerializeField] private Material[] slotMaterials = null;
        [SerializeField] private GameObject[] speciesVariants = null;
        [SerializeField] private AnimalRigBinding[] animalRigs = null;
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
        private Quaternion facing, desiredFacing, previousFacing;
        private bool moving;
        // Builder binds Arm0/Arm1/Foot0/Foot1 to left/right in this order.
        private const int LeftArm = 0, RightArm = 1, LeftFoot = 2, RightFoot = 3;
        private RestPose rootPose, socketPose;
        private RestPose[] limbPoses, eyePoses;
        private SpeciesPose[] speciesPoses;
        private AnimalRigRuntime[] rigRuntimes;
        private Spring wobblePitch, wobbleRoll, earSpring;
        private Spring headPitchSpring, headRollSpring;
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
#if !UNITY_SERVER
        private Transform fishGrip;
#endif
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
            {
                Target = target;
                if (target == null)
                {
                    Position = Vector3.zero;
                    Rotation = Quaternion.identity;
                    Scale = Vector3.one;
                    return;
                }
                Position = target.localPosition;
                Rotation = target.localRotation;
                Scale = target.localScale;
            }
            public void Restore() { if (Target == null) return; Target.localPosition = Position; Target.localRotation = Rotation; Target.localScale = Scale; }
        }

        private readonly struct BoneRest
        {
            public readonly Transform Target;
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;
            public readonly Quaternion ParentToRoot;
            public readonly Quaternion RootToParent;
            public readonly Vector3 RightInParent;
            public readonly Vector3 UpInParent;
            public readonly Vector3 ForwardInParent;

            public BoneRest(Transform target, Transform root, Quaternion rootInvRotation)
            {
                Target = target;
                if (target == null)
                {
                    Position = Vector3.zero;
                    Rotation = ParentToRoot = RootToParent = Quaternion.identity;
                    RightInParent = Vector3.right;
                    UpInParent = Vector3.up;
                    ForwardInParent = Vector3.forward;
                    return;
                }
                Position = target.localPosition;
                Rotation = target.localRotation;
                var parent = target.parent;
                ParentToRoot = parent != null ? rootInvRotation * parent.rotation : Quaternion.identity;
                RootToParent = Quaternion.Inverse(ParentToRoot);
                RightInParent = parent != null && root != null ? parent.InverseTransformVector(root.right) : Vector3.right;
                UpInParent = parent != null && root != null ? parent.InverseTransformVector(root.up) : Vector3.up;
                ForwardInParent = parent != null && root != null ? parent.InverseTransformVector(root.forward) : Vector3.forward;
            }

            public void ApplyCharacterDelta(Quaternion charDelta)
            {
                if (Target == null) return;
                Target.localRotation = RootToParent * charDelta * ParentToRoot * Rotation;
            }

            public void ApplyCharacterDeltaEuler(float pitchX, float yawY, float rollZ)
            {
                if (Target == null) return;
                ApplyCharacterDelta(Quaternion.Euler(pitchX, yawY, rollZ));
            }

            public void ApplyCharacterOffset(float x, float y, float z)
            {
                if (Target == null) return;
                Target.localPosition = Position + RightInParent * x + UpInParent * y + ForwardInParent * z;
            }

            public void Restore()
            {
                if (Target == null) return;
                Target.localPosition = Position;
                Target.localRotation = Rotation;
            }
        }

        private readonly struct AnimalRigRuntime
        {
            public readonly bool HasRig;
            public readonly Renderer MeshRenderer;
            public readonly BoneRest Hips, Spine, Chest, Neck, Head;
            public readonly BoneRest LeftShoulder, LeftArm, LeftForeArm, LeftHand;
            public readonly BoneRest RightShoulder, RightArm, RightForeArm, RightHand;
            public readonly BoneRest LeftUpLeg, LeftLeg, LeftFoot;
            public readonly BoneRest RightUpLeg, RightLeg, RightFoot;
            public readonly BoneRest Tail;
            public readonly Vector3 LeftArmRestDir, RightArmRestDir;

            public AnimalRigRuntime(AnimalRigBinding b, Transform root, Quaternion rootInvRotation)
            {
                MeshRenderer = b.MeshRenderer;
                Hips = new BoneRest(b.Hips, root, rootInvRotation);
                Spine = new BoneRest(b.Spine, root, rootInvRotation);
                Chest = new BoneRest(b.Chest, root, rootInvRotation);
                Neck = new BoneRest(b.Neck, root, rootInvRotation);
                Head = new BoneRest(b.Head, root, rootInvRotation);
                LeftShoulder = new BoneRest(b.LeftShoulder, root, rootInvRotation);
                LeftArm = new BoneRest(b.LeftArm, root, rootInvRotation);
                LeftForeArm = new BoneRest(b.LeftForeArm, root, rootInvRotation);
                LeftHand = new BoneRest(b.LeftHand, root, rootInvRotation);
                RightShoulder = new BoneRest(b.RightShoulder, root, rootInvRotation);
                RightArm = new BoneRest(b.RightArm, root, rootInvRotation);
                RightForeArm = new BoneRest(b.RightForeArm, root, rootInvRotation);
                RightHand = new BoneRest(b.RightHand, root, rootInvRotation);
                LeftUpLeg = new BoneRest(b.LeftUpLeg, root, rootInvRotation);
                LeftLeg = new BoneRest(b.LeftLeg, root, rootInvRotation);
                LeftFoot = new BoneRest(b.LeftFoot, root, rootInvRotation);
                RightUpLeg = new BoneRest(b.RightUpLeg, root, rootInvRotation);
                RightLeg = new BoneRest(b.RightLeg, root, rootInvRotation);
                RightFoot = new BoneRest(b.RightFoot, root, rootInvRotation);
                Tail = new BoneRest(b.Tail, root, rootInvRotation);
                HasRig = b.Hips != null && (b.Head != null || b.LeftArm != null || b.LeftUpLeg != null);

                var leftVec = b.LeftArm != null && b.LeftForeArm != null
                    ? rootInvRotation * (b.LeftForeArm.position - b.LeftArm.position)
                    : new Vector3(-0.7f, -0.7f, 0f);
                LeftArmRestDir = leftVec.sqrMagnitude > 1e-6f ? leftVec.normalized : new Vector3(-0.7f, -0.7f, 0f);

                var rightVec = b.RightArm != null && b.RightForeArm != null
                    ? rootInvRotation * (b.RightForeArm.position - b.RightArm.position)
                    : new Vector3(0.7f, -0.7f, 0f);
                RightArmRestDir = rightVec.sqrMagnitude > 1e-6f ? rightVec.normalized : new Vector3(0.7f, -0.7f, 0f);
            }

            public void Restore()
            {
                if (!HasRig) return;
                Hips.Restore();
                Spine.Restore();
                Chest.Restore();
                Neck.Restore();
                Head.Restore();
                LeftShoulder.Restore();
                LeftArm.Restore();
                LeftForeArm.Restore();
                LeftHand.Restore();
                RightShoulder.Restore();
                RightArm.Restore();
                RightForeArm.Restore();
                RightHand.Restore();
                LeftUpLeg.Restore();
                LeftLeg.Restore();
                LeftFoot.Restore();
                RightUpLeg.Restore();
                RightLeg.Restore();
                RightFoot.Restore();
                Tail.Restore();
            }
        }

        private struct Spring
        {
            private float angle, rate;

            // Integrate a damped oscillator in closed form, including long render frames.
            public float Step(float impulse, float dt, float limit, float damping = 8f, float frequency = 15f)
            {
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
                Left = new RestPose(root != null ? root.Find("Ear0") : null);
                Right = new RestPose(root != null ? root.Find("Ear1") : null);
                Tail = new RestPose(root != null ? root.Find("Tail") : null);
            }

            public void Restore() { Left.Restore(); Right.Restore(); Tail.Restore(); }
        }

        private bool TryGetActiveRig(out AnimalRigRuntime rig)
        {
            if (rigRuntimes != null && appliedSlot >= 0 && appliedSlot < rigRuntimes.Length && rigRuntimes[appliedSlot].HasRig)
            {
                rig = rigRuntimes[appliedSlot];
                return true;
            }
            rig = default;
            return false;
        }

        private void AnimateSpecies(float dt, float sprint, float roll, float verticalChange, float glance)
        {
            if (appliedSlot < 0 || speciesPoses == null || appliedSlot >= speciesPoses.Length) return;
            var pose = speciesPoses[appliedSlot];
            var softness = appliedSlot == 1 ? 1.5f : appliedSlot == 0 ? 1f : .55f;
            var bend = earSpring.Step(-verticalChange * 56, dt, 22);
            var flutter = Mathf.Sin(stride - .85f) * walkWeight;
            var twitch = Mathf.Sin(idlePhase * 3) * 2 + glance * 11;
            var pitch = (bend + flutter * 8 - sprint * 15) * softness;
            earLag = Mathf.Lerp(earLag, roll, 1 - Mathf.Exp(-dt * 13));
            var sway = (earLag - roll) * softness;
            if (pose.Left.Target != null)
                pose.Left.Target.localRotation = pose.Left.Rotation * Quaternion.Euler(pitch, 0, sway + twitch);
            if (pose.Right.Target != null)
                pose.Right.Target.localRotation = pose.Right.Rotation * Quaternion.Euler(pitch - flutter * 5, 0, sway - twitch * .7f);
            wagPhase = Mathf.Repeat(wagPhase + dt * (4 + 11 * walkWeight + 9 * sprint), 2 * Mathf.PI);
            var wag = Mathf.Sin(wagPhase) * (14 + 17 * walkWeight);
            if (pose.Tail.Target != null)
                pose.Tail.Target.localRotation = Quaternion.Euler(7 * Mathf.Cos(wagPhase) - bend * .4f, wag, wag * .38f)
                    * pose.Tail.Rotation;
        }

        private void AnimateAnimalRig(
            float dt,
            Vector3 localVelocity,
            Vector3 velocityDelta,
            float turnDeltaDeg,
            float sprint,
            float breathing,
            float cycle,
            float glance,
            float landingSquashFactor,
            bool ranged,
            bool buffed,
            bool equipped,
            WeaponKind kind)
        {
            if (!TryGetActiveRig(out var rig)) return;

            var groundWeight = walkWeight * (1f - airWeight);

            // 1) Plush torso & heavy head inertia springs (goofy Party Animals lag & overshoot).
            var headPitch = headPitchSpring.Step(-velocityDelta.z * 68f - landingSquashFactor * 95f, dt, 26f, 6.2f, 11.5f);
            var headRoll = headRollSpring.Step(velocityDelta.x * 64f - turnDeltaDeg * 2.4f, dt, 24f, 6.0f, 11.0f);

            var waddleRoll = Mathf.Lerp(breathing * 2.0f + glance * 3.5f, cycle * (9.5f + sprint * 5.0f), walkWeight);
            var doubleBounce = Mathf.Sin(2f * stride - 0.6f);
            var leanPitch = Mathf.Lerp(
                breathing * 1.8f,
                5.0f + sprint * 14.0f + (0.5f + 0.5f * doubleBounce) * (3.0f + sprint * 3.5f),
                walkWeight);
            leanPitch = Mathf.Lerp(leanPitch, Mathf.Clamp(-velocity.y * 1.4f, -10f, 14f), airWeight);
            leanPitch += landingSquashFactor * 26f;

            // Counter-rotating hip/chest yaw twist strictly on child bones (VisualRoot forward stays aligned with heading).
            var hipYaw = -Mathf.Cos(stride) * (8.5f + sprint * 4.5f) * groundWeight;
            var spineYaw = -hipYaw * 0.55f;
            var chestYaw = -hipYaw * 0.85f;

            // Double-frequency hip bob (dip on step absorption, lift on pass-through) + subtle lateral weight shift.
            var hipBob = (doubleBounce * (0.024f + 0.018f * sprint) - 0.014f * sprint) * groundWeight
                - Mathf.Max(0f, landingSquashFactor) * 0.085f;
            var hipShiftX = -cycle * (0.022f + 0.012f * sprint) * groundWeight;
            rig.Hips.ApplyCharacterOffset(hipShiftX, hipBob, 0f);

            rig.Hips.ApplyCharacterDeltaEuler(leanPitch * 0.25f, hipYaw, waddleRoll * 0.60f);
            rig.Spine.ApplyCharacterDeltaEuler(leanPitch * 0.35f, spineYaw, -waddleRoll * 0.25f);
            rig.Chest.ApplyCharacterDeltaEuler(leanPitch * 0.40f + breathing * 2.2f, chestYaw, waddleRoll * 0.45f);

            // Head follow-through (0.45 rad phase lag) + counter-yaw gaze stabilization + spring wobble.
            var headLagRoll = Mathf.Sin(stride - 0.45f) * (5.5f + sprint * 3.5f) * groundWeight;
            var headLagNod = Mathf.Sin(2f * stride - 0.45f) * (3.6f + sprint * 2.4f) * groundWeight;
            var neckPitch = headPitch * 0.36f + headLagNod * 0.35f + Mathf.Lerp(0f, -6f, airWeight);
            var neckRoll = headRoll * 0.36f + headLagRoll * 0.35f;
            rig.Neck.ApplyCharacterDeltaEuler(neckPitch, hipYaw * 0.35f, neckRoll);

            var idleHeadTilt = (Mathf.Sin(idlePhase * 0.5f) * 4.5f + glance * 11f) * (1f - walkWeight) * (1f - airWeight);
            var finalHeadPitch = headPitch * 0.72f - sprint * 7.0f + headLagNod - airWeight * 10f;
            var finalHeadRoll = headRoll * 0.72f + idleHeadTilt - headLagRoll * 0.65f + Mathf.Sin(airPhase * 0.5f) * 8f * airWeight;
            rig.Head.ApplyCharacterDeltaEuler(finalHeadPitch, hipYaw * 0.45f, finalHeadRoll);

            if (rig.Tail.Target != null)
            {
                var wag = Mathf.Sin(wagPhase) * (15f + 18f * walkWeight + 10f * sprint);
                rig.Tail.ApplyCharacterDeltaEuler(6f * Mathf.Cos(wagPhase) - sprint * 10f, wag, wag * 0.35f);
            }

            // 2) C2-smooth harmonic legs: 2-phase flexible knee (swing lift + stance absorption) & heel-to-toe ankle roll.
            var travelZ = Mathf.Clamp(localVelocity.z * 0.28f, -1f, 1f);
            var travelX = Mathf.Clamp(localVelocity.x * 0.28f, -1f, 1f);
            var forwardSign = Mathf.Abs(travelZ) > 0.05f ? Mathf.Sign(travelZ) : 1f;
            PoseLegBones(rig.LeftUpLeg, rig.LeftLeg, rig.LeftFoot, -1f, stride, forwardSign, travelX, sprint, landingSquashFactor);
            PoseLegBones(rig.RightUpLeg, rig.RightLeg, rig.RightFoot, 1f, Mathf.Repeat(stride + Mathf.PI, Mathf.PI * 2f), forwardSign, travelX, sprint, landingSquashFactor);

            // 3) Smooth follow-through arms; combat weapons & slap combos take strict priority over locomotion swing.
            var slapStep = CombatPoseActive && !action.IsThrow && action.Kind == WeaponKind.Unarmed ? action.ComboStep : SlapComboStep.None;
            if (slapStep != SlapComboStep.None)
            {
                PoseSlapArmBones(rig, slapStep);
                return;
            }

            var isThrowPose = CombatPoseActive && action.IsThrow;
            PoseFreeArmBones(rig.LeftShoulder, rig.LeftArm, rig.LeftForeArm, rig.LeftHand, -1f, stride, sprint, breathing, equipped || isThrowPose);
            PoseFreeArmBones(rig.RightShoulder, rig.RightArm, rig.RightForeArm, rig.RightHand, 1f, Mathf.Repeat(stride + Mathf.PI, Mathf.PI * 2f), sprint, breathing, ranged);

            if (isThrowPose || (equipped && !ranged))
            {
                PoseMeleeWeaponArmBones(rig, kind);
            }
            else if (ranged)
            {
                PoseRangedWeaponArmBones(rig);
            }
        }

        private void PoseLegBones(
            BoneRest upLeg,
            BoneRest knee,
            BoneRest foot,
            float side,
            float phase,
            float forwardSign,
            float travelX,
            float sprint,
            float landingSquashFactor)
        {
            // C-infinity harmonic gait curve (no derivative kink at phase 0 or pi) with punchy push-off 2nd harmonic.
            var reach = -Mathf.Cos(phase) - 0.14f * Mathf.Sin(2f * phase);
            var swingSin = Mathf.Max(0f, Mathf.Sin(phase));
            var swingLift = swingSin * swingSin;
            // Stance landing shock-absorption knee flex peaks smoothly right after heel strike.
            var absorbSin = Mathf.Max(0f, -Mathf.Sin(phase - 0.55f));
            var stanceAbsorb = absorbSin * absorbSin;
            var pushOff = Mathf.Max(0f, -Mathf.Cos(phase + 0.55f));
            var kick = side * Mathf.Sin(airPhase);

            // Ground walk/sprint hip pitch (-X swings leg forward, +X swings leg back).
            var walkHipPitch = (-reach * forwardSign * (32f + sprint * 20f) - swingLift * (10f + sprint * 8f)) * walkWeight;
            var walkHipRoll = side * (4.5f + 6.5f * swingLift + sprint * 4f) * walkWeight + reach * travelX * 16f * walkWeight;
            // 2-phase knee bend: high fold on swing lift + soft cushion bend on stance impact.
            var walkKneePitch = (swingLift * (50f + sprint * 26f) + stanceAbsorb * (18f + sprint * 12f) + (7f + sprint * 5f)) * walkWeight;
            // Smooth heel-to-toe ankle roll: slight toe-up at strike, strong push-off at back of stance.
            var walkFootPitch = (-swingLift * 12f - Mathf.Max(0f, reach) * 10f + pushOff * (22f + sprint * 12f)) * walkWeight;

            // Landing jelly knee bend.
            var crouch = Mathf.Max(0f, landingSquashFactor);
            walkHipPitch -= crouch * 26f;
            walkKneePitch += crouch * 52f;
            walkFootPitch -= crouch * 22f;

            // Airborne frantic kicking legs.
            var airHipPitch = -26f - kick * 34f;
            var airHipRoll = side * (14f + 6f * Mathf.Cos(airPhase));
            var airKneePitch = 44f + Mathf.Max(0f, kick) * 28f;
            var airFootPitch = 18f - kick * 20f;

            upLeg.ApplyCharacterDeltaEuler(
                Mathf.Lerp(walkHipPitch, airHipPitch, airWeight),
                0f,
                Mathf.Lerp(walkHipRoll, airHipRoll, airWeight));
            knee.ApplyCharacterDeltaEuler(Mathf.Lerp(walkKneePitch, airKneePitch, airWeight), 0f, 0f);
            foot.ApplyCharacterDeltaEuler(Mathf.Lerp(walkFootPitch, airFootPitch, airWeight), 0f, 0f);
        }

        private void PoseFreeArmBones(
            BoneRest shoulder,
            BoneRest arm,
            BoneRest foreArm,
            BoneRest hand,
            float side,
            float phase,
            float sprint,
            float breathing,
            bool suppressedByWeapon)
        {
            if (suppressedByWeapon)
            {
                shoulder.Restore();
                hand.Restore();
                return;
            }

            // Smooth harmonic swing with phase-lagged follow-through on forearm (-0.5 rad) and hand (-0.9 rad).
            var armReach = -Mathf.Cos(phase) - 0.10f * Mathf.Sin(2f * phase);
            var foreLag = -Mathf.Cos(phase - 0.50f);
            var handLag = -Mathf.Cos(phase - 0.90f);
            var kick = side * Mathf.Sin(airPhase);

            // Relax A-pose at idle; clear visual separation between loose walk bounce and punchy sprint pump.
            var relaxRoll = -side * (16f - breathing * 2.5f);
            var walkPitch = armReach * (38f + sprint * 30f) * walkWeight;
            var walkRoll = Mathf.Lerp(relaxRoll, side * (10f + 8f * Mathf.Sin(phase) + sprint * 20f), walkWeight);
            var walkElbowPitch = -14f - (18f + sprint * 28f + Mathf.Max(0f, -foreLag) * (18f + sprint * 14f)) * walkWeight;
            var walkElbowRoll = -side * (6f + sprint * 10f - foreLag * 5f) * walkWeight;
            var walkHandPitch = handLag * (14f + sprint * 12f) * walkWeight;
            var walkHandRoll = side * Mathf.Sin(phase - 0.90f) * (8f + sprint * 6f) * walkWeight;

            // Panic overhead arm flailing in mid-air!
            var airPitch = -18f + kick * 30f;
            var airRoll = side * (88f + 22f * Mathf.Cos(airPhase + side));
            var airElbowPitch = -24f - 20f * Mathf.Sin(airPhase - side * 0.7f);
            var airElbowRoll = side * 18f * Mathf.Cos(airPhase);

            shoulder.ApplyCharacterDeltaEuler(
                Mathf.Lerp(-armReach * (4f + sprint * 5f) * walkWeight, 0f, airWeight),
                0f,
                Mathf.Lerp(side * (4f + sprint * 4f) * walkWeight, side * 14f, airWeight));
            arm.ApplyCharacterDeltaEuler(
                Mathf.Lerp(walkPitch, airPitch, airWeight),
                0f,
                Mathf.Lerp(walkRoll, airRoll, airWeight));
            foreArm.ApplyCharacterDeltaEuler(
                Mathf.Lerp(walkElbowPitch, airElbowPitch, airWeight),
                0f,
                Mathf.Lerp(walkElbowRoll, airElbowRoll, airWeight));
            hand.ApplyCharacterDeltaEuler(
                Mathf.Lerp(walkHandPitch, kick * 22f, airWeight),
                0f,
                Mathf.Lerp(walkHandRoll, 0f, airWeight));
        }

        private void PoseMeleeWeaponArmBones(AnimalRigRuntime rig, WeaponKind kind)
        {
            var age = CombatPoseActive ? Mathf.Max(0f, (float)(Time.timeAsDouble - actionStarted)) : 0f;
            var pitch = -52f;
            var yaw = 14f;
            var roll = -12f;
            var elbow = -28f;

            if (CombatPoseActive && action.IsThrow)
            {
                var t = Mathf.Clamp01(age / 0.5f);
                var arc = Mathf.Sin(t * Mathf.PI);
                pitch = Mathf.Lerp(-52f, -135f, arc);
                roll = -18f * arc;
                elbow = -15f;
            }
            else if (CombatPoseActive && kind != WeaponKind.Unarmed)
            {
                var windup = (float)WeaponProfile.Windup(kind);
                var contact = kind == WeaponKind.Broom ? 0.12f : 0.06f;
                var follow = kind == WeaponKind.Broom ? 0.20f : 0.12f;
                var total = (float)WeaponProfile.PoseSeconds(kind);
                float swingAngle;
                if (age < windup * 0.65f)
                    swingAngle = Mathf.Lerp(0f, -65f, Mathf.SmoothStep(0f, 1f, age / Mathf.Max(0.01f, windup * 0.65f)));
                else if (age < windup)
                    swingAngle = Mathf.Lerp(-65f, 0f, Mathf.SmoothStep(0f, 1f, (age - windup * 0.65f) / Mathf.Max(0.01f, windup * 0.35f)));
                else if (age < windup + contact)
                    swingAngle = Mathf.Lerp(0f, 75f, (age - windup) / contact);
                else if (age < windup + contact + follow)
                    swingAngle = Mathf.Lerp(75f, 95f, Mathf.SmoothStep(0f, 1f, (age - windup - contact) / follow));
                else
                    swingAngle = Mathf.Lerp(95f, 0f, Mathf.SmoothStep(0f, 1f, (age - windup - contact - follow) / Mathf.Max(0.01f, total - windup - contact - follow)));

                if (kind == WeaponKind.Slipper)
                {
                    pitch = -58f - swingAngle * 0.65f;
                    roll = -10f;
                    elbow = -22f - Mathf.Max(0f, -swingAngle) * 0.35f;
                }
                else
                {
                    // Broom horizontal sweep across body.
                    pitch = -62f;
                    yaw = -24f + swingAngle * 0.85f;
                    roll = -16f;
                    elbow = -24f;
                }
            }

            rig.LeftShoulder.ApplyCharacterDeltaEuler(-8f, 0f, -6f);
            rig.LeftArm.ApplyCharacterDeltaEuler(pitch, yaw, roll);
            rig.LeftForeArm.ApplyCharacterDeltaEuler(elbow, 0f, 0f);
            rig.LeftHand.Restore();
        }

        private void PoseRangedWeaponArmBones(AnimalRigRuntime rig)
        {
            var age = CombatPoseActive ? Mathf.Max(0f, (float)(Time.timeAsDouble - actionStarted)) : 0f;
            var recoil = CombatPoseActive && !action.IsThrow
                ? Mathf.Sin(Mathf.Clamp01(age / 0.10f) * Mathf.PI * 0.5f) * Mathf.Clamp01(1f - age / 0.26f)
                : 0f;

            // Aim LeftArm cleanly toward FishGun WeaponSocket; RightArm braces forward as comedic two-hand grip.
            rig.LeftShoulder.ApplyCharacterDeltaEuler(-10f - recoil * 6f, 0f, -4f);
            rig.LeftArm.ApplyCharacterDeltaEuler(-60f - recoil * 18f, 10f, -10f);
            rig.LeftForeArm.ApplyCharacterDeltaEuler(-18f + recoil * 10f, 0f, 0f);
            rig.LeftHand.Restore();

            rig.RightShoulder.ApplyCharacterDeltaEuler(-8f - recoil * 4f, 0f, 4f);
            rig.RightArm.ApplyCharacterDeltaEuler(-64f - recoil * 12f, -32f, 14f);
            rig.RightForeArm.ApplyCharacterDeltaEuler(-36f, -12f, 0f);
            rig.RightHand.Restore();
        }

        private void PoseSlapArmBones(AnimalRigRuntime rig, SlapComboStep step)
        {
            var age = Mathf.Max(0f, (float)(Time.timeAsDouble - actionStarted));
            if (step == SlapComboStep.LeftSlap || step == SlapComboStep.RightSlap)
            {
                var isLeft = step == SlapComboStep.LeftSlap;
                var sign = isLeft ? -1f : 1f;
                var duration = (float)SlapComboRules.SingleSlapPoseSeconds;
                float sweep;
                if (age < 0.07f) sweep = Mathf.Lerp(0f, -68f, Mathf.SmoothStep(0f, 1f, age / 0.07f));
                else if (age < 0.17f) sweep = Mathf.Lerp(-68f, 58f, Mathf.SmoothStep(0f, 1f, (age - 0.07f) / 0.10f));
                else sweep = Mathf.Lerp(58f, 0f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((age - 0.17f) / Mathf.Max(0.01f, duration - 0.17f))));

                var slapShoulder = isLeft ? rig.LeftShoulder : rig.RightShoulder;
                var slapArm = isLeft ? rig.LeftArm : rig.RightArm;
                var slapFore = isLeft ? rig.LeftForeArm : rig.RightForeArm;
                var offShoulder = isLeft ? rig.RightShoulder : rig.LeftShoulder;
                var offArm = isLeft ? rig.RightArm : rig.LeftArm;
                var offFore = isLeft ? rig.RightForeArm : rig.LeftForeArm;

                slapShoulder.ApplyCharacterDeltaEuler(-8f, 0f, sign * 12f);
                slapArm.ApplyCharacterDeltaEuler(-68f, -sign * sweep * 0.85f, sign * (24f - sweep * 0.25f));
                slapFore.ApplyCharacterDeltaEuler(-18f, 0f, 0f);

                offShoulder.Restore();
                offArm.ApplyCharacterDeltaEuler(18f, 0f, -sign * 20f);
                offFore.ApplyCharacterDeltaEuler(-24f, 0f, 0f);
            }
            else if (step == SlapComboStep.DoubleClap)
            {
                var windup = (float)SlapComboRules.DoubleClapWindupSeconds;
                var anticipation = windup * 0.55f;
                var duration = (float)SlapComboRules.DoubleClapPoseSeconds;
                float clapOpen;
                if (age < anticipation)
                    clapOpen = Mathf.Lerp(0.25f, 1f, Mathf.SmoothStep(0f, 1f, age / Mathf.Max(0.01f, anticipation)));
                else if (age < windup)
                    clapOpen = Mathf.Lerp(1f, -0.35f, Mathf.SmoothStep(0f, 1f, (age - anticipation) / Mathf.Max(0.01f, windup - anticipation)));
                else
                    clapOpen = Mathf.Lerp(-0.35f, 0.25f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((age - windup) / Mathf.Max(0.01f, duration - windup))));

                var yawMag = clapOpen * 65f;
                rig.LeftShoulder.ApplyCharacterDeltaEuler(-10f, 0f, -12f * clapOpen);
                rig.RightShoulder.ApplyCharacterDeltaEuler(-10f, 0f, 12f * clapOpen);
                rig.LeftArm.ApplyCharacterDeltaEuler(-78f, -yawMag, -24f * Mathf.Max(0f, clapOpen));
                rig.RightArm.ApplyCharacterDeltaEuler(-78f, yawMag, 24f * Mathf.Max(0f, clapOpen));
                rig.LeftForeArm.ApplyCharacterDeltaEuler(-16f, 0f, 0f);
                rig.RightForeArm.ApplyCharacterDeltaEuler(-16f, 0f, 0f);
            }
        }

        private void PoseAnimalRigDeath(float t)
        {
            if (!TryGetActiveRig(out var rig)) return;
            rig.Spine.ApplyCharacterDeltaEuler(14f * t, 0f, -10f * t);
            rig.Chest.ApplyCharacterDeltaEuler(16f * t, 0f, -12f * t);
            rig.Neck.ApplyCharacterDeltaEuler(14f * t, 0f, -12f * t);
            rig.Head.ApplyCharacterDeltaEuler(26f * t, 0f, -24f * t);
            rig.LeftArm.ApplyCharacterDeltaEuler(-32f * t, 0f, -42f * t);
            rig.LeftForeArm.ApplyCharacterDeltaEuler(-18f * t, 0f, 0f);
            rig.RightArm.ApplyCharacterDeltaEuler(-32f * t, 0f, 42f * t);
            rig.RightForeArm.ApplyCharacterDeltaEuler(-18f * t, 0f, 0f);
            rig.LeftUpLeg.ApplyCharacterDeltaEuler(-18f * t, 0f, -14f * t);
            rig.RightUpLeg.ApplyCharacterDeltaEuler(-18f * t, 0f, 14f * t);
            rig.LeftLeg.ApplyCharacterDeltaEuler(34f * t, 0f, 0f);
            rig.RightLeg.ApplyCharacterDeltaEuler(34f * t, 0f, 0f);
        }

        private void PoseAnimalRigHurt(float flinch, bool holdingWeapon)
        {
            if (!TryGetActiveRig(out var rig)) return;
            rig.Head.ApplyCharacterDeltaEuler(-22f * flinch, 0f, 16f * flinch);
            rig.Chest.ApplyCharacterDeltaEuler(-14f * flinch, 0f, 10f * flinch);
            if (!holdingWeapon)
            {
                rig.LeftArm.ApplyCharacterDeltaEuler(-35f * flinch, 0f, -28f * flinch);
                rig.RightArm.ApplyCharacterDeltaEuler(-35f * flinch, 0f, 28f * flinch);
            }
        }

        private void PoseLimbs(Vector3 localVelocity, bool ranged, bool buffed, float sprint)
        {
            var travel = new Vector3(localVelocity.x, 0, localVelocity.z).normalized;
            for (var i = 0; i < limbPoses.Length; i++)
            {
                var pose = limbPoses[i];
                if (pose.Target == null) continue;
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
            if (pose.Target == null) return;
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
            facing = desiredFacing = previousFacing = actor == transform ? transform.rotation : Quaternion.LookRotation(actor.forward);
            limbPoses = new RestPose[limbs != null ? limbs.Length : 0];
            for (var i = 0; i < limbPoses.Length; i++) limbPoses[i] = new RestPose(limbs[i]);
            speciesPoses = new SpeciesPose[speciesVariants != null ? speciesVariants.Length : 0];
            for (var i = 0; i < speciesPoses.Length; i++)
                speciesPoses[i] = new SpeciesPose(speciesVariants[i] != null ? speciesVariants[i].transform : null);
            var rootInvRot = Quaternion.Inverse(transform.rotation);
            rigRuntimes = new AnimalRigRuntime[animalRigs != null ? animalRigs.Length : 0];
            for (var i = 0; i < rigRuntimes.Length; i++)
                rigRuntimes[i] = new AnimalRigRuntime(animalRigs[i], transform, rootInvRot);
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
                EnsureWeaponGrip();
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
            offlineHealth = actor.GetComponent<IHealthSource>();
            offlinePlayer = actor.GetComponent<PlayerController>();
            observedController = actor.GetComponent<CharacterController>();
            if (observedController != null) capsuleBottom = observedController.center.y - observedController.height * .5f;
            motionSource = actor.GetComponent<ICombatMotionSource>();
            if (combatSource != null)
            {
                combatSource.AttackExecuted += ObserveAction;
                EnsureWeaponGrip();
            }
            fixedPosition = actor.position;
            fixedVelocity = Vector3.zero;
            observedFixedTime = Time.fixedTimeAsDouble;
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

        private void EnsureWeaponGrip()
        {
#if !UNITY_SERVER
            EnsureWeaponProps();
            if (fishGrip == null && gun != null) fishGrip = gun.transform.Find("Grip");
#endif
        }

        // Menu clones select a species while inactive, before Awake and behaviour removal.
        public void ApplyStaticSlotVariant(int slotIndex)
        {
#if !UNITY_SERVER
            if (slotMaterials == null || slotIndex < 0 || slotIndex >= slotMaterials.Length) return;
            if (skin != null)
                for (var i = 0; i < skin.Length; i++)
                    if (skin[i] != null) skin[i].sharedMaterial = slotMaterials[slotIndex];
            if (speciesVariants != null)
                for (var i = 0; i < speciesVariants.Length; i++)
                    if (speciesVariants[i] != null) speciesVariants[i].SetActive(i == slotIndex);
#endif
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
            if (slot >= 0 && slotMaterials != null && slot < slotMaterials.Length && appliedSlot != slot)
            {
                if (appliedSlot >= 0)
                {
                    if (speciesPoses != null && appliedSlot < speciesPoses.Length) speciesPoses[appliedSlot].Restore();
                    if (rigRuntimes != null && appliedSlot < rigRuntimes.Length) rigRuntimes[appliedSlot].Restore();
                }
                ApplyStaticSlotVariant(slot);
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
            var useFixedSampling = observedController != null && observedController.enabled
                && (health != null && health.isServer || offlinePlayer == null);
            if (useFixedSampling)
            {
                // FixedUpdate drivers (online server host & offline AI bots) step at 50 Hz;
                // retain the latest physics-step velocity across intermediate render frames.
                var fixedTime = Time.fixedTimeAsDouble;
                if (fixedTime > observedFixedTime)
                {
                    var fixedDt = (float)(fixedTime - observedFixedTime);
                    if (fixedDt > 0.0001f)
                        fixedVelocity = (actor.position - fixedPosition) / fixedDt;
                    fixedPosition = actor.position;
                    observedFixedTime = fixedTime;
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
            previousFacing = facing;
            facing = networked || offlineHuman ? desiredFacing : Quaternion.Slerp(facing, desiredFacing, 1 - Mathf.Exp(-turnResponse * dt));
            var turnDeltaDeg = Mathf.DeltaAngle(previousFacing.eulerAngles.y, facing.eulerAngles.y);
            var localVelocity = Quaternion.Inverse(facing) * velocity;
            // Replica controllers are disabled. Probe only the replicated Environment geometry.
            // Active controllers get slightly extra downhill probe clearance so island relief slopes do not drop grounded.
            // shortcut: moving platforms/short unannounced teleports need an authoritative pose flag if introduced.
            var supportProbeDistance = observedController != null && observedController.enabled ? .28f : .20f;
            var supported = actor == transform || observedController != null && observedController.enabled && observedController.isGrounded
                || observedVelocity.y < .6f && Physics.SphereCast(actor.TransformPoint(new Vector3(0, capsuleBottom + .23f, 0)),
                .12f, Vector3.down, out _, supportProbeDistance, supportLayers, QueryTriggerInteraction.Ignore);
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
            var prevSpeed = new Vector2(lastVelocity.x, lastVelocity.z).magnitude;
            var speed = new Vector2(velocity.x, velocity.z).magnitude;
            walkWeight = Mathf.Lerp(walkWeight, grounded ? Mathf.Clamp01((speed - .12f) / 3f) : 0, 1 - Mathf.Exp(-dt * 12));
            var sprint = Mathf.InverseLerp(5.2f, 7.8f, speed) * walkWeight;
            idleTime = Mathf.Repeat(idleTime + dt, 2 * idleSeconds);
            idlePhase = idleTime * Mathf.PI * 2 / idleSeconds;
            var glance = Mathf.SmoothStep(0, 1, 1 - Mathf.Abs(idleTime - 1.7f) / .52f) * (1 - walkWeight);
            // Advance stride continuously using smoothed horizontal speed for FixedUpdate drivers (bots/host)
            // and exact observed displacement for per-frame movers/replicas to preserve zero-lag foot planting.
            var strideSpeed = useFixedSampling ? (prevSpeed + speed) * 0.5f : observedMove.magnitude;
            if (grounded) stride = Mathf.Repeat(stride + Mathf.Min(dt * 36,
                strideSpeed * dt * Mathf.PI * 2 / Mathf.Max(.5f, strideLength)), Mathf.PI * 2);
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
            // Balance root roll when a real skeleton drives internal Hips/Spine/Chest waddle.
            var hasActiveRig = TryGetActiveRig(out var rig);
            var rootWalkRoll = hasActiveRig ? (walkSway + 5 + sprint * 2) * 0.55f : (walkSway + 5 + sprint * 2);
            roll += Mathf.Lerp(breathing * idleSway + glance * 6, cycle * rootWalkRoll, walkWeight);
            pitch += Mathf.Lerp(walkWeight * 3 + sprint * 11, Mathf.Clamp(-velocity.y * 1.8f, -10, 12), airWeight);
            heading = actor == transform ? rootPose.Rotation : Quaternion.Inverse(actor.rotation) * facing;
            bodyPitch = bodyRoll = 0;
            AddTilt(pitch, roll);
            AnimateSpecies(dt, sprint, roll, change.y, glance);
            PoseLimbs(localVelocity, ranged, buffed, sprint);
            AnimateAnimalRig(dt, localVelocity, change, turnDeltaDeg, sprint, breathing, cycle, glance, squash, ranged, buffed, equipped, kind);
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
                if (t == null) continue;
                var matrix = Matrix4x4.TRS(Vector3.zero, transform.localRotation, transform.localScale)
                    * Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale);
                lowest = Mathf.Min(lowest, matrix.m13 - .5f * Mathf.Sqrt(matrix.m10 * matrix.m10 + matrix.m11 * matrix.m11 + matrix.m12 * matrix.m12));
                floor = Mathf.Min(floor, (foot.Position.y - foot.Scale.y * .5f) * rootPose.Scale.y);
            }
            transform.localPosition = rootPose.Position + Vector3.up * (grounded && floor < float.PositiveInfinity ? floor - lowest + Mathf.Abs(cycle) * walkBounce * walkWeight : 0);
            var blinkTime = Mathf.Repeat(idleTime, idleSeconds);
            var openness = 1 - .94f * Mathf.SmoothStep(0, 1, 1 - Mathf.Abs(blinkTime - idleSeconds + .13f) / .095f);
            SetEyeOpenness(openness);
            UpdateExpressions(alive);
            UpdateSlapHands(slapHandsActive);
            AnimateWeapon(kind);
#if !UNITY_SERVER
            // AnimateWeapon sets world aim and recoil. Correct only the grip after the final pose.
            if (hasActiveRig && rig.LeftHand.Target != null && socketPose.Target != null)
            {
                var hand = rig.LeftHand.Target;
                var socket = socketPose.Target;
                var offset = Vector3.zero;
                if (ranged && fishGrip != null)
                {
                    // Bend toward the aimed gun without stretching the forearm.
                    var elbow = rig.LeftForeArm.Target;
                    if (elbow != null)
                        elbow.rotation = Quaternion.FromToRotation(hand.position - elbow.position, fishGrip.position - elbow.position) * elbow.rotation;
                    offset = fishGrip.position - socket.position;
                }
                var gripPosition = transform.InverseTransformPoint(hand.position - offset);
                // Keep the legacy melee proxy's grip aligned with the visible hand.
                if (buffed && limbPoses.Length > 0)
                    limbPoses[LeftArm].Target.localPosition += gripPosition - socket.localPosition;
                socket.localPosition = gripPosition;
            }
#endif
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
            wobblePitch = wobbleRoll = earSpring = headPitchSpring = headRollSpring = default;
            idleTime = airPhase = wagPhase = earLag = 0;
            if (speciesPoses != null)
                for (var i = 0; i < speciesPoses.Length; i++) speciesPoses[i].Restore();
            if (rigRuntimes != null)
                for (var i = 0; i < rigRuntimes.Length; i++) rigRuntimes[i].Restore();
            fixedPosition = actor.position; fixedVelocity = Vector3.zero; observedFixedTime = Time.fixedTimeAsDouble;
            if (health == null && offlinePlayer != null && offlinePlayer.isActiveAndEnabled)
                facing = desiredFacing = previousFacing = ActorHorizontalFacing();
            else
                desiredFacing = previousFacing = facing;
            moving = false;
            motionReady = grounded = landingArmed = false; airTime = landingTime = 0;
            if (health != null) { observedLife = health.LifeId; observedSession = health.SessionId; }
            rootPose.Restore();
            if (limbPoses != null)
                for (var i = 0; i < limbPoses.Length; i++) limbPoses[i].Restore();
            heading = actor == transform ? rootPose.Rotation : Quaternion.Inverse(actor.rotation) * facing;
            bodyPitch = bodyRoll = 0;
            transform.localRotation = heading;
            if (eyePoses != null)
                for (var i = 0; i < eyePoses.Length; i++) eyePoses[i].Restore();
            socketPose.Restore();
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
