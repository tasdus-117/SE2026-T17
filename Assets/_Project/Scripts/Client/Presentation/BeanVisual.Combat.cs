using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Client.Presentation
{
    public sealed partial class BeanVisual
    {
        private GameObject broom, deathEyes, tongue, angel;
#if !UNITY_SERVER
        private GameObject leftSlapHand, rightSlapHand;
        private Vector3 slapCuffOffset;
        private MaterialPropertyBlock slapHandProperties;
        private Renderer[] handRenderers;
        private Color[,] handColors;
#endif
        private Transform fishTail, bristles;
        private Vector3 fishScale, slipperScale, broomScale;
        private ICombatMotionSource motionSource;
        private int observedHp;
        private double hurtUntil, deathStarted;
        private MaterialPropertyBlock pulseProperties;
        private double VisualNow => health != null ? Mirror.NetworkTime.time : Time.timeAsDouble;
        private Vector3 PoseDirection
        {
            get
            {
                if (CombatPoseActive && (action.Weapon == WeaponMode.Melee || action.IsThrow)
                    && CombatAim.TryNormalizeHorizontal(action.ImpactX-action.OriginX, action.ImpactZ-action.OriginZ, out var x, out var z))
                    return new Vector3(x, 0, z);
                return health != null && combat != null ? combat.FacingDirection : actor.forward;
            }
        }

        private void EnsureWeaponProps()
        {
            if (propMaterial == null) propMaterial = CombatModels.Material();
            var socket = socketPose.Target != null ? socketPose.Target : transform.Find("WeaponSocket");
            if (combatSource == null || socket == null) return;
            if (gun == null)
            {
                gun = CombatModels.Build(socket, propMaterial, CombatPickupKind.RangedWeapon);
                gun.transform.localPosition = Vector3.zero; gun.SetActive(false);
                muzzleFlash = CombatModels.Part(gun.transform, propMaterial, Color.yellow, new Vector3(0, 0, .69f), new Vector3(.24f, .24f, .20f), PrimitiveType.Sphere);
                muzzleFlash.name = "Muzzle flash"; muzzleFlash.SetActive(false);
            }
            if (broom == null)
            {
                if (stick != null) stick.SetActive(false);
                stick = CombatModels.Build(socket, propMaterial, CombatPickupKind.DamageBuff); stick.SetActive(false);
                broom = CombatModels.Build(socket, propMaterial, CombatPickupKind.Broom); broom.SetActive(false);
                slipperScale = stick.transform.localScale; broomScale = broom.transform.localScale;
                if (gun != null) { fishTail = gun.transform.Find("Tail"); fishScale = gun.transform.localScale; }
                bristles = broom.transform.Find("Bristles");
            }
            EnsureSlapHands();
        }

        private void EnsureSlapHands()
        {
#if !UNITY_SERVER
            if (leftSlapHand != null && rightSlapHand != null) return;
            if (propMaterial == null) propMaterial = CombatModels.Material();
            if (slapHandProperties == null) slapHandProperties = new MaterialPropertyBlock();
            var baseColor = slotMaterials != null && slotMaterials.Length > 0 && slotMaterials[0] != null
                ? ReadBaseColor(slotMaterials[0]) : new Color(0.95f, 0.55f, 0.25f);
            if (leftSlapHand == null) { leftSlapHand = CombatModels.BuildSlapHand(transform, propMaterial, true, baseColor); leftSlapHand.SetActive(false); }
            if (rightSlapHand == null) { rightSlapHand = CombatModels.BuildSlapHand(transform, propMaterial, false, baseColor); rightSlapHand.SetActive(false); }

            // Resolve the model-specific palette and renderer layout once, before LateUpdate.
            slapCuffOffset = leftSlapHand.transform.Find("WristCuff").localPosition;
            var left = leftSlapHand.GetComponentsInChildren<Renderer>(true);
            var right = rightSlapHand.GetComponentsInChildren<Renderer>(true);
            handRenderers = new Renderer[left.Length + right.Length];
            left.CopyTo(handRenderers, 0);
            right.CopyTo(handRenderers, left.Length);
            handColors = new Color[slotMaterials.Length, handRenderers.Length];
            for (var slot = 0; slot < slotMaterials.Length; slot++)
            {
                var color = ReadBaseColor(slotMaterials[slot]);
                CombatModels.TintSlapHand(leftSlapHand, color, slapHandProperties);
                CombatModels.TintSlapHand(rightSlapHand, color, slapHandProperties);
                for (var i = 0; i < handRenderers.Length; i++)
                {
                    handRenderers[i].GetPropertyBlock(slapHandProperties);
                    handColors[slot, i] = slapHandProperties.GetColor("_BaseColor");
                }
            }
#endif
        }

        private static Color ReadBaseColor(Material mat)
            => mat == null ? Color.white : mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : mat.color;

        private void TintSlapHandsForSlot(int slot)
        {
#if !UNITY_SERVER
            if (handRenderers == null) return;
            for (var i = 0; i < handRenderers.Length; i++)
            {
                var color = handColors[slot, i];
                slapHandProperties.SetColor("_BaseColor", color);
                slapHandProperties.SetColor("_Color", color);
                handRenderers[i].SetPropertyBlock(slapHandProperties);
            }
#endif
        }

        private void SetSlapHandsActive(bool active)
        {
#if !UNITY_SERVER
            if (leftSlapHand != null && leftSlapHand.activeSelf != active) leftSlapHand.SetActive(active);
            if (rightSlapHand != null && rightSlapHand.activeSelf != active) rightSlapHand.SetActive(active);
#endif
        }

        private void UpdateSlapHands(bool active)
        {
#if !UNITY_SERVER
            if (!active || leftSlapHand == null || rightSlapHand == null) return;
            var left = leftSlapHand.transform;
            var right = rightSlapHand.transform;
            var useWrists = TryGetActiveRig(out var rig) && rig.LeftHand.Target != null && rig.RightHand.Target != null;
            if (useWrists)
            {
                left.localScale = right.localScale = Vector3.one;
            }
            else
            {
                if (limbPoses == null || limbPoses.Length <= RightArm) return;
                PositionHandAtArmTip(left, limbPoses[LeftArm], true);
                PositionHandAtArmTip(right, limbPoses[RightArm], false);
            }

            var step = CombatPoseActive && !action.IsThrow && action.Kind == WeaponKind.Unarmed ? action.ComboStep : SlapComboStep.None;
            var clap = 0f;
            var age = step == SlapComboStep.None ? 0f : Mathf.Max(0f, (float)(Time.timeAsDouble - actionStarted));
            if (step == SlapComboStep.LeftSlap || step == SlapComboStep.RightSlap)
            {
                var isLeft = step == SlapComboStep.LeftSlap;
                var sign = isLeft ? -1f : 1f;
                var hand = isLeft ? left : right;
                var duration = (float)SlapComboRules.SingleSlapPoseSeconds;

                // Wide backswing -> snappy cross-body slap -> follow-through return.
                float sweep, lift, pop, twist;
                if (age < 0.07f)
                {
                    var u = Mathf.SmoothStep(0f, 1f, age / 0.07f);
                    sweep = Mathf.Lerp(0f, -68f, u); lift = 0.24f * u; pop = 1f + 0.14f * u; twist = -14f * u;
                }
                else if (age < 0.17f)
                {
                    var u = Mathf.SmoothStep(0f, 1f, (age - 0.07f) / 0.10f);
                    sweep = Mathf.Lerp(-68f, 58f, u); lift = Mathf.Lerp(0.24f, 0.10f, u); pop = 1.14f + 0.16f * Mathf.Sin(u * Mathf.PI); twist = Mathf.Lerp(-14f, 26f, u);
                }
                else
                {
                    var u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((age - 0.17f) / Mathf.Max(0.01f, duration - 0.17f)));
                    sweep = Mathf.Lerp(58f, 0f, u); lift = Mathf.Lerp(0.10f, 0f, u); pop = Mathf.Lerp(1.14f, 1f, u); twist = Mathf.Lerp(26f, 0f, u);
                }

                var arcRad = sweep * Mathf.Deg2Rad;
                var reach = 0.62f;
                var target = new Vector3(sign * (0.58f - Mathf.Sin(arcRad) * 0.56f), 0.02f + lift, 0.18f + Mathf.Cos(arcRad) * reach);
                if (useWrists) PoseSlapArmBones(rig, isLeft, target, sweep, clap: false);
                else
                {
                    hand.localPosition = target;
                    hand.localRotation = Quaternion.Euler(-82f, -sign * (sweep * 0.85f), sign * (22f + sweep * 0.35f));
                    var offHand = isLeft ? right : left;
                    offHand.localPosition += new Vector3(-sign * 0.08f, -0.04f, -0.10f);
                }
                hand.localScale = Vector3.one * pop;
                AddTilt(0, sign * twist * .36f);
            }
            else if (step == SlapComboStep.DoubleClap)
            {
                var windup = (float)SlapComboRules.DoubleClapWindupSeconds;
                var anticipation = windup * .55f;
                var duration = (float)SlapComboRules.DoubleClapPoseSeconds;
                float spread, forward, scalePop, squash, lean;
                if (age < anticipation)
                {
                    // Wide dramatic windup flaring both giant hands outward.
                    var u = Mathf.SmoothStep(0f, 1f, age / Mathf.Max(0.01f, anticipation));
                    spread = Mathf.Lerp(0.62f, 1.08f, u);
                    forward = Mathf.Lerp(0.18f, -0.12f, u);
                    scalePop = Mathf.Lerp(1f, 1.18f, u);
                    squash = -0.08f * u; // Inhale stretch.
                    lean = -10f * u;
                }
                else if (age < windup)
                {
                    // Slam inward together at exact authoritative contact!
                    var u = Mathf.SmoothStep(0f, 1f, (age - anticipation) / Mathf.Max(.01f, windup - anticipation));
                    spread = Mathf.Lerp(1.08f, 0.12f, u);
                    forward = Mathf.Lerp(-0.12f, 0.88f, u);
                    scalePop = 1.18f + 0.18f * Mathf.Sin(u * Mathf.PI);
                    squash = Mathf.Lerp(-0.08f, 0.16f, u); // Exaggerated squash on clap!
                    lean = Mathf.Lerp(-10f, 15f, u);
                }
                else
                {
                    // Comedic recoil & settle back to rest.
                    var u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((age - windup) / Mathf.Max(0.01f, duration - windup)));
                    spread = Mathf.Lerp(0.12f, 0.56f, u);
                    forward = Mathf.Lerp(0.88f, 0.16f, u);
                    scalePop = Mathf.Lerp(1.18f, 1f, u);
                    squash = Mathf.Lerp(0.16f, 0f, u);
                    lean = Mathf.Lerp(15f, 0f, u);
                }

                var leftTarget = new Vector3(-spread, 0.12f, forward);
                var rightTarget = new Vector3(spread, 0.12f, forward);
                clap = Mathf.InverseLerp(1.08f, 0.12f, spread);
                if (useWrists)
                {
                    PoseSlapArmBones(rig, true, leftTarget, 0f, clap: true);
                    PoseSlapArmBones(rig, false, rightTarget, 0f, clap: true);
                }
                else
                {
                    left.localPosition = leftTarget;
                    right.localPosition = rightTarget;
                    var yaw = Mathf.Lerp(82f, 8f, clap);
                    left.localRotation = Quaternion.Euler(-85f, yaw, 90f);
                    right.localRotation = Quaternion.Euler(-85f, -yaw, -90f);
                }
                left.localScale = right.localScale = Vector3.one * scalePop;
                AddTilt(lean, 0);
                transform.localScale = Vector3.Scale(transform.localScale, new Vector3(1f + squash * 0.75f, 1f - squash, 1f + squash * 0.75f));
            }
            if (useWrists)
            {
                PositionGloveAtWrist(left, rig.LeftForeArm.Target, rig.LeftHand.Target, -1f, clap);
                PositionGloveAtWrist(right, rig.RightForeArm.Target, rig.RightHand.Target, 1f, clap);
            }
#endif
        }

#if !UNITY_SERVER
        private void PositionGloveAtWrist(Transform glove, Transform forearm, Transform wrist, float side, float clap)
        {
            var point = transform.InverseTransformPoint(wrist.position);
            var axis = forearm != null ? (point - transform.InverseTransformPoint(forearm.position)).normalized : Vector3.down;
            // Fingers extend along local -Y. Turn the palms inward as the clap closes.
            var rotation = Quaternion.FromToRotation(Vector3.down, axis);
            if (clap > 0f)
                rotation = Quaternion.Slerp(rotation, Quaternion.LookRotation(-side * Vector3.right, Vector3.back), clap);
            glove.localRotation = rotation;
            // Keep the cuff center on the bone even when the glove pops in size.
            glove.localPosition = point - rotation * (slapCuffOffset * glove.localScale.x);
        }
#endif

        private static void PositionHandAtArmTip(Transform hand, RestPose armPose, bool isLeft)
        {
            if (armPose.Target == null) return;
            var side = isLeft ? -1f : 1f;
            var tipOffset = armPose.Target.localRotation * (Vector3.down * (armPose.Scale.y * 0.48f));
            hand.localPosition = armPose.Target.localPosition + tipOffset + new Vector3(side * 0.08f, -0.02f, 0.14f);
            hand.localRotation = armPose.Target.localRotation * Quaternion.Euler(-38f, side * 18f, side * 12f);
            hand.localScale = Vector3.one;
        }

        private void InitializeCombatVisuals()
        {
            if (propMaterial == null) propMaterial = CombatModels.Material();
            motionSource = actor.GetComponent<ICombatMotionSource>();
            EnsureWeaponProps();
            var face = transform.Find("Face");
            if (face != null)
            {
                deathEyes = face.Find("DeathEyes").gameObject;
                tongue = face.Find("Tongue").gameObject;
            }
            angel = new GameObject("Angel"); angel.transform.SetParent(transform,false);
            var halo = new GameObject("Halo").transform; halo.SetParent(angel.transform,false); halo.localPosition=Vector3.up*1.08f;
            for(var i=0;i<18;i++)
            {
                var a=i*Mathf.PI*2/18;
                CombatModels.Part(halo,propMaterial,new Color(1,.85f,.31f),new Vector3(Mathf.Cos(a)*.37f,0,Mathf.Sin(a)*.26f),new Vector3(.14f,.055f,.09f),PrimitiveType.Sphere);
            }
            for(var sign=-1;sign<=1;sign+=2) for(var i=0;i<3;i++)
            {
                var feather=CombatModels.Part(angel.transform,propMaterial,new Color(1,.97f,.78f),
                    new Vector3(sign*(.55f+i*.12f),.40f+i*.08f,-.17f),new Vector3(.16f,.40f,.08f),PrimitiveType.Sphere);
                feather.transform.localRotation=Quaternion.Euler(0,0,sign*(-25-i*16));
            }
            pulseProperties = new MaterialPropertyBlock(); ResetExpressions();
        }

        private void ObserveHealth(int hp, int maximum)
        {
            if (hp < observedHp && hp > 0) hurtUntil=VisualNow+.22;
            if (hp <= 0) { hurtUntil=0; if(deathStarted==0)deathStarted=VisualNow; }
            if (hp > observedHp) { hurtUntil=0; deathStarted=0; }
            observedHp=hp;
        }

        private void UpdateExpressions(bool alive)
        {
            var now=VisualNow;
            if (!alive && deathStarted==0) deathStarted=now;
            if(deathEyes!=null)deathEyes.SetActive(!alive);
            if(tongue!=null)tongue.SetActive(!alive);
            foreach(var eye in eyePoses) if(eye.Target!=null) eye.Target.gameObject.SetActive(alive);
            var remaining=alive && motionSource!=null ? motionSource.ProtectionUntil-now : 0;
            if(angel!=null)angel.SetActive(remaining>0);
            if(!alive)
            {
                var t=Mathf.SmoothStep(0,1,Mathf.Clamp01((float)(now-deathStarted)/.24f));
                AddTilt(0, -22 * t);
                transform.localScale=Vector3.Scale(rootPose.Scale,new Vector3(1+.12f*t,1-.15f*t,1));
                if(limbPoses.Length>1)
                {
                    RotateArm(limbPoses[0], Quaternion.Euler(-40, 0, -45 * t));
                    RotateArm(limbPoses[1], Quaternion.Euler(-40, 0, 45 * t));
                }
                PoseAnimalRigDeath(t);
                return;
            }
            if(remaining>0)
            {
                var age=Mathf.Clamp01(1-(float)remaining);
                var descent=age<.45f ? .8f*Mathf.Pow(1-age/.45f,2) : 0;
                transform.localPosition+=Vector3.up*descent;
                if(age>=.45f && age<.63f)
                {
                    var squash=Mathf.Sin((age-.45f)/.18f*Mathf.PI)*.10f;
                    transform.localScale=Vector3.Scale(rootPose.Scale,new Vector3(1+squash*.5f,1-squash,1+squash*.5f));
                }
                var pulse=.5f+.5f*Mathf.Cos(age*Mathf.PI*4);
                angel.transform.localScale=Vector3.one*(1+pulse*.08f);
                ApplyProtectionTint(.22f*pulse);
                return;
            }
            ApplyProtectionTint(0);
            if(now<hurtUntil)
            {
                var elapsed=.22f-(float)(hurtUntil-now);
                if (elapsed < .16f) SetEyeOpenness(.12f);
                var progress = Mathf.Clamp01(elapsed / .22f);
                var flinch = Mathf.Sin(progress * Mathf.PI * 2) * (1 - progress) * 1.35f;
                AddTilt(-12 * flinch, 8 * flinch);
                transform.localScale = Vector3.Scale(transform.localScale, new Vector3(1 + .06f * flinch, 1 - .08f * flinch, 1));
                var holdingWeapon = WeaponVisible || GunVisible || (broom != null && broom.activeSelf);
                if (!holdingWeapon)
                    for (var i = 0; i < 2; i++)
                        RotateArm(limbPoses[i], Quaternion.Euler(-35 * flinch, 0, (i == 0 ? -1 : 1) * 25 * flinch));
                PoseAnimalRigHurt(flinch, holdingWeapon);
            }
        }
        private void ApplyProtectionTint(float amount)
        {
            if (pulseProperties == null) return;
            if (skin != null)
            {
                for (var i = 0; i < skin.Length; i++)
                {
                    var renderer = skin[i];
                    if (renderer == null || renderer.sharedMaterial == null) continue;
                    var color = Color.Lerp(renderer.sharedMaterial.GetColor("_BaseColor"), new Color(1, .96f, .63f), amount);
                    pulseProperties.SetColor("_BaseColor", color);
                    pulseProperties.SetColor("_Color", color);
                    renderer.SetPropertyBlock(pulseProperties);
                }
            }
            if (rigRuntimes != null)
            {
                for (var i = 0; i < rigRuntimes.Length; i++)
                {
                    var renderer = rigRuntimes[i].MeshRenderer;
                    if (renderer == null) continue;
                    if (amount <= 0.0001f)
                    {
                        renderer.SetPropertyBlock(null);
                    }
                    else
                    {
                        var color = Color.Lerp(Color.white, new Color(1f, .96f, .63f), amount);
                        pulseProperties.SetColor("_BaseColor", color);
                        renderer.SetPropertyBlock(pulseProperties);
                    }
                }
            }
        }
        private void ResetExpressions()
        {
            hurtUntil=deathStarted=0;
            if(deathEyes!=null)deathEyes.SetActive(false);if(tongue!=null)tongue.SetActive(false);if(angel!=null)angel.SetActive(false);
            if(eyePoses!=null)foreach(var eye in eyePoses)if(eye.Target!=null){eye.Restore();eye.Target.gameObject.SetActive(true);}
            ApplyProtectionTint(0);
            if(gun!=null){gun.transform.localPosition=Vector3.zero;gun.transform.localScale=fishScale;gun.transform.localRotation=Quaternion.identity;}
            if(stick!=null){stick.transform.localScale=slipperScale;stick.transform.localRotation=Quaternion.identity;}
            if(broom!=null){broom.transform.localScale=broomScale;broom.transform.localRotation=Quaternion.identity;}
        }

        private void AnimateWeapon(WeaponKind kind)
        {
            if(socketPose.Target==null)return;
            if(stick!=null)stick.transform.localRotation=Quaternion.identity;
            if(bristles!=null)bristles.localRotation=Quaternion.identity;
            if(gun!=null)gun.transform.localScale=fishScale;
            if(fishTail!=null)fishTail.localRotation=Quaternion.identity;
            var active=CombatPoseActive;var age=active?(float)(Time.timeAsDouble-actionStarted):0;
            var time=active?Mathf.Clamp01(age/(action.IsThrow?.5f:(float)WeaponProfile.PoseSeconds(kind))):0;
            var direction=PoseDirection;
            if(kind==WeaponKind.FishGun)
            {
                var recoil=active && !action.IsThrow ? Mathf.Sin(Mathf.Clamp01(age/.10f)*Mathf.PI*.5f)*Mathf.Clamp01(1-age/.26f):0;
                AddTilt(recoil * 5, 0);
                socketPose.Target.position=actor.position+Vector3.up*.25f-Vector3.Cross(Vector3.up,direction)*.42f-direction*(recoil*.10f);
                socketPose.Target.rotation=Quaternion.LookRotation(direction)*Quaternion.Euler(-recoil*12,0,0);
                gun.transform.localScale=Vector3.Scale(fishScale,new Vector3(1+recoil*.12f,1-recoil*.12f,1));
                if(fishTail!=null)fishTail.localRotation=Quaternion.Euler(0,active?Mathf.Sin(age*42)*Mathf.Exp(-age*10)*25:0,0);
            }
            else if(active && kind!=WeaponKind.Unarmed)
            {
                var windup=(float)WeaponProfile.Windup(kind);var contact=kind==WeaponKind.Broom?.12f:.06f;
                var follow=kind==WeaponKind.Broom?.20f:.12f;
                float angle;
                if(age<windup*.65f)angle=Mathf.Lerp(0,-65,Mathf.SmoothStep(0,1,age/(windup*.65f)));
                else if(age<windup)angle=Mathf.Lerp(-65,0,Mathf.SmoothStep(0,1,(age-windup*.65f)/(windup*.35f)));
                else if(age<windup+contact)angle=Mathf.Lerp(0,75,(age-windup)/contact);
                else if(age<windup+contact+follow)angle=Mathf.Lerp(75,95,Mathf.SmoothStep(0,1,(age-windup-contact)/follow));
                else angle=Mathf.Lerp(95,0,Mathf.SmoothStep(0,1,(age-windup-contact-follow)/Mathf.Max(.01f,(float)WeaponProfile.PoseSeconds(kind)-windup-contact-follow)));
                socketPose.Target.rotation=Quaternion.LookRotation(direction)*Quaternion.Euler(kind==WeaponKind.Slipper?-angle:0,kind==WeaponKind.Broom?angle:0,0);
                if(kind==WeaponKind.Slipper)stick.transform.localRotation=Quaternion.Euler(Mathf.Sin(age*48)*Mathf.Exp(-age*8)*14,0,0);
                if(kind==WeaponKind.Broom && bristles!=null)bristles.localRotation=Quaternion.Euler(0,Mathf.Sin(age*27)*Mathf.Exp(-age*4)*12,0);
            }
            if(active && action.IsThrow)
                socketPose.Target.rotation=Quaternion.LookRotation(direction)*Quaternion.Euler(-Mathf.Sin(time*Mathf.PI)*100,kind==WeaponKind.Broom?Mathf.Sin(time*Mathf.PI)*25:0,0);
        }
    }
}
