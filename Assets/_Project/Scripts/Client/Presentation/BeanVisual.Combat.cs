using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Client.Presentation
{
    public sealed partial class BeanVisual
    {
        private GameObject broom, deathEyes, tongue, angel;
        private Transform smile, tooth, fishTail, bristles;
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
                if (stick != null) { stick.SetActive(false); stick.name = "Legacy weapon (hidden)"; }
                stick = CombatModels.Build(socket, propMaterial, CombatPickupKind.DamageBuff); stick.SetActive(false);
                broom = CombatModels.Build(socket, propMaterial, CombatPickupKind.Broom); broom.SetActive(false);
                slipperScale = stick.transform.localScale; broomScale = broom.transform.localScale;
                if (gun != null) { fishTail = gun.transform.Find("Tail"); fishScale = gun.transform.localScale; }
                bristles = broom.transform.Find("Bristles");
            }
        }

        private void InitializeCombatVisuals()
        {
            if (propMaterial == null) propMaterial = CombatModels.Material();
            motionSource = actor.GetComponent<ICombatMotionSource>();
            EnsureWeaponProps();
            var face = transform.Find("Face");
            if (face != null)
            {
                smile = face.Find("SmileMesh"); tooth = face.Find("OneTooth");
                deathEyes = new GameObject("DeathEyes"); deathEyes.transform.SetParent(face, false);
                for (var i = 0; i < 2; i++) for (var arm = -1; arm <= 1; arm += 2)
                {
                    var line = CombatModels.Part(deathEyes.transform, propMaterial, new Color(.12f,.10f,.19f),
                        new Vector3(i == 0 ? -.22f : .22f, .32f, .55f), new Vector3(.075f,.36f,.055f));
                    line.transform.localRotation = Quaternion.Euler(0,0,arm * 43);
                }
                tongue = CombatModels.Named(face, propMaterial, "Tongue", new Color(1,.30f,.43f),
                    new Vector3(.10f,-.27f,.46f),new Vector3(.16f,.26f,.09f),PrimitiveType.Capsule);
                tongue.transform.localRotation=Quaternion.Euler(-25,0,-12);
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
            if(tooth!=null)tooth.gameObject.SetActive(alive);
            var remaining=alive && motionSource!=null ? motionSource.ProtectionUntil-now : 0;
            if(angel!=null)angel.SetActive(remaining>0);
            if(!alive)
            {
                var t=Mathf.SmoothStep(0,1,Mathf.Clamp01((float)(now-deathStarted)/.24f));
                transform.localRotation*=Quaternion.Euler(0,0,-22*t);
                transform.localScale=Vector3.Scale(rootPose.Scale,new Vector3(1+.12f*t,1-.15f*t,1));
                if(limbPoses.Length>1)
                {
                    limbPoses[0].Target.localRotation=limbPoses[0].Rotation*Quaternion.Euler(-40,0,-45*t);
                    limbPoses[1].Target.localRotation=limbPoses[1].Rotation*Quaternion.Euler(-40,0,45*t);
                }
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
                foreach(var eye in eyePoses)if(eye.Target!=null && elapsed<.16f)
                    eye.Target.localScale=Vector3.Scale(eye.Scale,new Vector3(1.05f,.12f,1));
                var flinch=Mathf.Sin(Mathf.Clamp01(elapsed/.22f)*Mathf.PI);
                transform.localRotation*=Quaternion.Euler(-12*flinch,0,6*flinch);
                transform.localScale=Vector3.Scale(transform.localScale,new Vector3(1+.06f*flinch,1-.08f*flinch,1));
                for(var i=0;i<2 && i<limbPoses.Length;i++)
                    limbPoses[i].Target.localRotation=limbPoses[i].Rotation*Quaternion.Euler(-35*flinch,0,(i==0?-1:1)*25*flinch);
            }
        }
        private void ApplyProtectionTint(float amount)
        {
            if(pulseProperties==null || skin==null)return;
            foreach(var renderer in skin)
            {
                if(renderer==null || renderer.sharedMaterial==null)continue;
                var color=Color.Lerp(renderer.sharedMaterial.GetColor("_BaseColor"),new Color(1,.96f,.63f),amount);
                pulseProperties.SetColor("_BaseColor",color);pulseProperties.SetColor("_Color",color);renderer.SetPropertyBlock(pulseProperties);
            }
        }
        private void ResetExpressions()
        {
            hurtUntil=deathStarted=0;
            if(deathEyes!=null)deathEyes.SetActive(false);if(tongue!=null)tongue.SetActive(false);if(angel!=null)angel.SetActive(false);
            if(eyePoses!=null)foreach(var eye in eyePoses)if(eye.Target!=null){eye.Restore();eye.Target.gameObject.SetActive(true);}
            if(tooth!=null)tooth.gameObject.SetActive(true);
            if(smile!=null)smile.gameObject.SetActive(true);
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
                socketPose.Target.position=actor.position+Vector3.up*.25f-Vector3.Cross(Vector3.up,direction)*.42f-direction*(recoil*.10f);
                socketPose.Target.rotation=Quaternion.LookRotation(direction)*Quaternion.Euler(-recoil*12,0,0);
                gun.transform.localScale=Vector3.Scale(fishScale,new Vector3(1+recoil*.12f,1-recoil*.12f,1));
                if(fishTail!=null)fishTail.localRotation=Quaternion.Euler(0,active?Mathf.Sin(age*42)*Mathf.Exp(-age*10)*25:0,0);
                transform.localRotation*=Quaternion.Euler(recoil*5,0,0);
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
