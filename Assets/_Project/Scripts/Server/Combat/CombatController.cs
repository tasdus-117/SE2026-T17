using System;
using System.Collections.Generic;
using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Pickups;
using SmallArena.Server.Combat;
using UnityEngine;

namespace SmallArena.Player
{
    /// <summary>Offline physics adapter for the same loadout rules used by the server.</summary>
    [DisallowMultipleComponent]
    public sealed class CombatController : MonoBehaviour, IDamageSource, IMatchEndParticipant,
        IMatchGameplayParticipant, IAimedShotSink, ICombatPresentationSource, ISlipperChargePresentationSource
    {
        [SerializeField] private MonoBehaviour inputHandler = null;
        [SerializeField] private float hitSphereRadius = MeleeHitGeometry.Radius;
        [SerializeField] private Vector3 hitSphereOffset = MeleeHitGeometry.Offset;
        [SerializeField] private LayerMask targetLayerMask = 1 << 8;
        private bool matchEnded, gameplayAllowed;
        private bool chargingSlipper;
        private double chargeStartedAt;
        private double localNextAttackAt, poseUntil;
        private MatchSessionRuntime session;
        private string participantId;
        private Func<double> matchClock;
        private IReadOnlyList<Health> combatTargets;
        private readonly Dictionary<Health, long> pendingLives = new Dictionary<Health, long>(4);
        internal void CaptureTargetLives(Dictionary<Health, long> lives)
        {
            lives.Clear();
            if (combatTargets == null) return;
            for (var i = 0; i < combatTargets.Count; i++)
            {
                var target = combatTargets[i];
                if (target != null && target.TryGetComponent<CombatController>(out var combat))
                    lives[target] = combat.Participant?.LifeId ?? 0;
            }
        }
        internal bool MatchesTargetLife(Health target, Dictionary<Health, long> lives)
            => session == null || target != null && lives.TryGetValue(target, out var life)
                && target.TryGetComponent<CombatController>(out var combat) && combat.Participant?.LifeId == life;
        private MatchParticipantRuntime Participant => session?.ByParticipant(participantId);
        internal bool IsStageBound => session != null;
        private double MatchNow => matchClock != null ? matchClock() : Time.timeAsDouble;
        private double nextAttackAt { get => Participant?.Character.NextShotAtSeconds ?? localNextAttackAt; set => localNextAttackAt = value; }
        public void BindRuntime(MatchSessionRuntime runtime, string id, Func<double> clock, IReadOnlyList<Health> targets = null)
        { session = runtime; participantId = id; matchClock = clock; combatTargets = targets; }
        private ulong sequence;
        private ICombatInputSource inputSource;
        private IAimTargetSource aimTargetSource;
        private ISprintStateSource sprintSource;
        private NetworkIdentity netIdentity;
        private Health health;
        private CombatLoadout standaloneLoadout = CombatLoadout.Empty;
        private CombatLoadout loadout => Participant?.Character.Loadout ?? standaloneLoadout;
        private OfflineCombatFlights flights;
        private AttackExecutedEvent pendingMelee;
        private bool pendingLegacy;
        internal WeaponPickup PickupTemplate { get; private set; }
        internal Transform RoundObjectParent { get; private set; }
        public void ConfigurePickupTemplate(WeaponPickup template, Transform parent = null)
        { PickupTemplate = template; RoundObjectParent = parent; }
        private readonly HashSet<Health> damagedTargets = new HashSet<Health>();
        private readonly SlapComboState standaloneSlapCombo = new SlapComboState();
        private readonly List<MeleeHitGeometry.SlapArcContact> slapContacts = new List<MeleeHitGeometry.SlapArcContact>(8);
        private static readonly List<CombatController> activeControllers = new List<CombatController>(4);
        private static ulong nextContentionId;
        internal readonly ulong ContentionId = ++nextContentionId;
        internal static IReadOnlyList<CombatController> ActiveControllers => activeControllers;
        internal bool IsDead => health != null && health.IsDead;
        internal bool CanAcceptPickupKind(CombatPickupKind kind)
        {
            if (kind == CombatPickupKind.Ammo || HasEquippedWeapon) return false;
            return session == null || MatchStageRules.AllowsPickup(StageIndex, kind);
        }
        internal Health TrainingTarget { get; set; }
        internal long TrainingAttempt { get; set; } = 1;
        internal int TrainingStage { get; set; } = 4;
        internal bool HasPendingContact => pendingMelee.Sequence != 0 || flights.HasPendingContact;
        public int StageIndex => session?.StageIndex ?? TrainingStage;
        public int CurrentDamage => loadout.Mode == WeaponMode.Ranged ? WeaponProfile.Ranged.Damage : WeaponProfile.Melee.Damage + loadout.DamageBonus;
        public bool IsCombatReady => isActiveAndEnabled && !matchEnded;
        internal bool CanSimulate => isActiveAndEnabled && netIdentity == null && gameplayAllowed && !matchEnded
            && (health == null || !health.IsDead) && (session == null || session.CanAct(Participant, MatchNow));
        public bool CanInteract => CanSimulate;
        private bool InputAllowed => !(inputSource is IWeaponInputSource input) || input.CanCollectGameplayInput;
        public bool CanPunch => CanInteract && InputAllowed
            && MatchStageRules.AllowsAttack(StageIndex, loadout.Kind, false) && loadout.HasAmmunition && MatchNow >= nextAttackAt;
        public bool CanSubmit => CanInteract && InputAllowed;
        public double RequestIntervalSeconds => loadout.Profile.Cooldown;
        public WeaponMode EquippedWeapon => loadout.Mode;
        public WeaponKind EquippedKind => loadout.Kind;
        public bool HasEquippedWeapon => loadout.HasWeapon;
        public bool IsSlipperEquipped => loadout.Kind == WeaponKind.Slipper;
        public bool IsRangedEquipped => loadout.Mode == WeaponMode.Ranged;
        public bool IsChargingSlipper => chargingSlipper && CanInteract && loadout.Kind == WeaponKind.Slipper;
        public float ChargeProgress => IsChargingSlipper
            ? (float)SlipperChargeRules.ChargeFraction(Time.timeAsDouble - chargeStartedAt) : 0f;
        public bool IsBotControlled { get; private set; }
        public int TargetLayerMaskValue { get => targetLayerMask.value; set => targetLayerMask = value; }
        public int RemainingUses => loadout.RemainingUses;
        public int MaximumUses => loadout.MaximumUses;
        public double CooldownRemaining => Math.Max(0, nextAttackAt - MatchNow);
        public bool CanPresentCombat => CanInteract;
        public bool AttackPoseActive => CanInteract && Time.timeAsDouble < poseUntil;
        public event Action<int> OnDamageChanged;
        public event Action Invalidated;
        public event Action<AttackExecutedEvent> AttackExecuted;
        public event Action<AttackExecutedEvent> ImpactConfirmed;
        // Compatibility: damage 2 equips a finite club, never a permanent buff.
        public void SetDamage(int newDamage)
        {
            if (!matchEnded && isActiveAndEnabled && newDamage == 2 && session == null) SetLoadout(loadout.Pickup(CombatPickupKind.Broom, true));
        }
        public bool TryApplyPickup(CombatPickupKind kind)
        {
            if (!CanInteract) return false;
            if (session != null)
            {
                var previous = CurrentDamage;
                var accepted = session.TryCombatPickup(participantId, kind, MatchNow);
                if (accepted && previous != CurrentDamage) OnDamageChanged?.Invoke(CurrentDamage);
                return accepted;
            }
            var next = loadout.Pickup(kind, true);
            if (ReferenceEquals(next, loadout)) return false;
            SetLoadout(next); return true;
        }
        public bool TryRecoverWeapon(CombatWeaponDrop drop)
        {
            if (!CanInteract || !Ballistics.Finite(drop.NextAttackAt) || drop.NextAttackAt < 0) return false;
            if (session != null) return session.TryRecoverWeapon(participantId, drop, MatchNow);
            var next = loadout.Recover(drop, true);
            if (ReferenceEquals(next, loadout)) return false;
            nextAttackAt = Math.Max(nextAttackAt, drop.NextAttackAt);
            SetLoadout(next); return true;
        }
        private void SetLoadout(CombatLoadout value)
        {
            var previous = CurrentDamage;
            if (standaloneLoadout.Kind != value.Kind) standaloneSlapCombo.Reset();
            standaloneLoadout = value;
            if (previous != CurrentDamage) OnDamageChanged?.Invoke(CurrentDamage);
        }
        public void ConfigureBotDriver(WeaponPickup template, Transform parent = null, ISprintStateSource sprint = null)
        {
            IsBotControlled = true;
            inputHandler = null;
            inputSource = null;
            aimTargetSource = null;
            sprintSource = sprint ?? GetComponent<ISprintStateSource>();
            targetLayerMask = (1 << 7) | (1 << 8);
            ConfigurePickupTemplate(template, parent);
        }
        public void ResetForLife()
        {
            CancelSlipperCharge();
            standaloneSlapCombo.Reset();
            poseUntil = 0;
            pendingMelee = default;
            nextAttackAt = 0;
            SetLoadout(CombatLoadout.Empty);
            Invalidated?.Invoke();
        }
        public void ClearFlights() => flights?.Clear();
        public bool BeginSlipperCharge()
        {
            if (!CanInteract || !InputAllowed || loadout.Kind != WeaponKind.Slipper || chargingSlipper
                || session != null && !MatchStageRules.AllowsAttack(session.StageIndex, loadout.Kind, true)) return false;
            chargingSlipper = true;
            chargeStartedAt = Time.timeAsDouble;
            return true;
        }
        public void CancelSlipperCharge() { chargingSlipper = false; chargeStartedAt = 0; }
        public bool TryPickupNearby() => CanInteract && TryCollectNearbyPickup();
        public void EndMatch() { matchEnded = true; StopActions(); }
        public void SetGameplayAllowed(bool allowed) { gameplayAllowed = allowed; if (!allowed) StopActions(); }
        private void StopActions() { CancelSlipperCharge(); standaloneSlapCombo.Reset(); poseUntil = 0; pendingMelee = default; flights?.Clear(); Invalidated?.Invoke(); }
        private void Reset() => BindInput();
        private void Awake() { BindInput(); flights = new OfflineCombatFlights(this); }
        private void OnEnable()
        {
            if (netIdentity == null && !activeControllers.Contains(this)) activeControllers.Add(this);
            if (health != null) health.OnDeath += StopActions;
            if (inputSource is IWeaponInputSource input) input.GameplayInvalidated += ResetSlapCombo;
        }
        private void OnDisable()
        {
            activeControllers.Remove(this);
            if (health != null) health.OnDeath -= StopActions;
            if (inputSource is IWeaponInputSource input) input.GameplayInvalidated -= ResetSlapCombo;
            StopActions();
        }
        private void ResetSlapCombo()
        {
            standaloneSlapCombo.Reset();
            var participant = Participant;
            if (participant != null) session.ResetSlapCombo(participantId, participant.LifeId, participant.BindingGeneration);
        }
        private void BindInput()
        {
            netIdentity = GetComponent<NetworkIdentity>(); health = GetComponent<Health>();
            if (inputHandler == null)
                foreach (var component in GetComponents<MonoBehaviour>())
                    if (component is ICombatInputSource) { inputHandler = component; break; }
            inputSource = inputHandler as ICombatInputSource;
            aimTargetSource = inputSource as IAimTargetSource;
            sprintSource = GetComponent<ISprintStateSource>();
        }
        private void Update()
        {
            if (netIdentity != null || IsBotControlled || inputHandler == null || inputSource == null) return;
            var weaponInput = inputSource as IWeaponInputSource;
            var slipperInput = inputSource as ISlipperInputSource;
            var holdingSlipper = loadout.Kind == WeaponKind.Slipper;
            var throwPressed = weaponInput != null && weaponInput.ConsumeThrowPressed();
            var mouseThrowPressed = holdingSlipper && slipperInput != null && slipperInput.ConsumeMousePunchPressed();
            var secondaryPressed = slipperInput != null && slipperInput.ConsumeSecondaryPressed();
            var attack = weaponInput != null ? weaponInput.ConsumeKeyboardAttackPressed() : inputSource.ConsumePunchPressed();
            if (!CanInteract || !InputAllowed)
            {
                CancelSlipperCharge();
                return;
            }
            if (!throwPressed && !mouseThrowPressed && !secondaryPressed && !attack && !chargingSlipper && !holdingSlipper)
                return;
            var aim = transform.forward;
            var aimY = 0f;
            var held = false;
            var canReadSecondary = slipperInput != null && slipperInput.TryReadSecondaryHeld(out held);
            var rmbHeld = canReadSecondary && held;
            var quickThrow = mouseThrowPressed || TrainingTarget != null && holdingSlipper && attack;
            var needsAim = throwPressed || quickThrow || secondaryPressed || attack || chargingSlipper && !rmbHeld;
            var needsTarget = throwPressed || quickThrow || chargingSlipper && !rmbHeld || attack && loadout.Mode == WeaponMode.Ranged;
            if (needsAim && aimTargetSource == null && slipperInput != null && slipperInput.TryReadAim3D(out var ax, out var ay, out var az))
            {
                aim = new Vector3(ax, 0f, az);
                aimY = ay;
            }
            else if (weaponInput != null && weaponInput.TryReadAim(out var x, out var z)) aim = new Vector3(x, 0, z);
            var aimDistance = 0f;
            if (needsTarget && aimTargetSource != null && aimTargetSource.TryReadAimTarget(out var target))
            {
                var delta = target - (transform.position + NetworkCombat.ShotMuzzleOffset);
                var horizontal = new Vector2(delta.x, delta.z).magnitude;
                if (horizontal > .001f)
                {
                    aim = new Vector3(delta.x / horizontal, 0, delta.z / horizontal);
                    aimY = delta.y / horizontal;
                    aimDistance = Mathf.Min(delta.magnitude, (float)WeaponProfile.Ranged.Range);
                }
            }
            if (throwPressed) TryThrow(aim.x, aimY, aim.z, aimDistance);
            if (holdingSlipper && slipperInput != null)
            {
                if (TrainingTarget != null && !canReadSecondary) CancelSlipperCharge();
                else if (rmbHeld && !chargingSlipper) BeginSlipperCharge();
                else if (!rmbHeld && chargingSlipper) TryThrow(aim.x, aimY, aim.z, aimDistance);
                else if (quickThrow && !chargingSlipper) TryThrow(aim.x, aimY, aim.z, aimDistance);
                else if (attack && !chargingSlipper) SubmitAttack(aim.x, aimY, aim.z, 0f, weaponInput == null, false);
                return;
            }
            CancelSlipperCharge();
            if (secondaryPressed && loadout.Kind == WeaponKind.Unarmed && SlapComboRules.IsEnabled(StageIndex, loadout.Kind))
                SubmitSecondarySlap(aim.x, aimY, aim.z);
            else if (attack) SubmitAttack(aim.x, aimY, aim.z, aimDistance, weaponInput == null, false);
        }
        private void FixedUpdate()
        {
            if (!CanSimulate) { flights?.Clear(); pendingMelee = default; CancelSlipperCharge(); return; }
            flights?.Tick(Time.fixedDeltaTime);
            if (pendingMelee.Sequence != 0 && Time.timeAsDouble >= pendingMelee.ContactAt)
            {
                var value = pendingMelee; pendingMelee = default;
                var rayDir = new Vector3(value.ImpactX - value.OriginX, value.ImpactY - value.OriginY, value.ImpactZ - value.OriginZ).normalized;
                if (rayDir.sqrMagnitude < .000001f) rayDir = transform.forward;
                var baseRange = (float)WeaponProfile.For(value.Kind).Range;
                var range = value.ComboStep != SlapComboStep.None ? (float)SlapComboRules.ReachFor(value.ComboStep, baseRange) : baseRange;
                var resolved = ResolveMelee(value, rayDir, range, pendingLegacy);
                ImpactConfirmed?.Invoke(resolved);
            }
        }
        public void SubmitAim(float worldX, float worldZ)
            => SubmitAttack(worldX, 0f, worldZ, 0f, false, false);
        public void SubmitAim3D(float worldX, float worldY, float worldZ, float aimDistance = 0f)
            => SubmitAttack(worldX, worldY, worldZ, aimDistance, false, false);
        public void SubmitSecondarySlap(float worldX, float worldY, float worldZ)
            => SubmitAttack(worldX, worldY, worldZ, 0f, false, true);
        private void SubmitAttack(float worldX, float worldY, float worldZ, float aimDistance, bool legacyMelee, bool isSecondarySlap)
        {
            if (!CanPunch || !CombatAim.TryNormalizeHorizontal(worldX, worldZ, out var x, out var z)) return;
            var weapon = loadout.Mode;
            var kind = loadout.Kind; var profile = loadout.Profile;
            var damage = CurrentDamage;
            var slapEnabled = SlapComboRules.IsEnabled(StageIndex, kind);
            if (isSecondarySlap && !slapEnabled) return;
            if (weapon == WeaponMode.Ranged && !flights.CanLaunch) return;
            var direction = new Vector3(x, 0, z);
            if (!Ballistics.Finite(aimDistance) || aimDistance < 0 || aimDistance > WeaponProfile.Ranged.Range) return;
            var limit = weapon == WeaponMode.Ranged && aimDistance > 0 ? NetworkCombat.MaximumAimSlope : .6f;
            var clampedY = Ballistics.Finite(worldY) ? Mathf.Clamp(worldY, -limit, limit) : 0f;
            var rayDirection = new Vector3(x, clampedY, z).normalized;
            var comboStep = SlapComboStep.None;
            System.Func<double, bool> trySpendStamina = sprintSource != null ? sprintSource.TrySpendStamina : (System.Func<double, bool>)null;
            if (session != null)
            {
                if (!session.TryAttack(participantId, Participant.LifeId, MatchNow, isSecondarySlap, out comboStep, trySpendStamina)) return;
            }
            else
            {
                var cooldown = profile.Cooldown;
                if (slapEnabled)
                {
                    if (!standaloneSlapCombo.TryAdvance(MatchNow, isSecondarySlap, out comboStep, trySpendStamina)) return;
                    if (isSecondarySlap) cooldown = SlapComboRules.CooldownAfter(comboStep);
                }
                else standaloneSlapCombo.Reset();
                nextAttackAt = MatchNow + cooldown;
            }
            var facing = ReadFacing(direction);
            transform.rotation = Quaternion.LookRotation(facing);
            if (comboStep != SlapComboStep.None && isSecondarySlap) damage = SlapComboRules.BaseDamage(comboStep);
            var range = comboStep != SlapComboStep.None ? (float)SlapComboRules.ReachFor(comboStep, profile.Range) : (float)profile.Range;
            poseUntil = Time.timeAsDouble + (comboStep != SlapComboStep.None ? SlapComboRules.PoseSeconds(comboStep) : WeaponProfile.PoseSeconds(kind));
            if (session == null) SetLoadout(loadout.Consume());
            var origin = transform.position + new Vector3(0, .25f, 0);
            var action = CreateAction(weapon, origin, origin + rayDirection * range, damage, false);
            action.Kind = kind;
            action.ComboStep = comboStep;
            if (weapon == WeaponMode.Ranged)
            {
                var muzzle = origin - Vector3.Cross(Vector3.up, facing) * .42f + facing * .65f;
                var launchDir = aimDistance > 0f ? (origin + rayDirection * aimDistance - muzzle).normalized : rayDirection;
                action.OriginX = muzzle.x; action.OriginY = muzzle.y; action.OriginZ = muzzle.z;
                action.ImpactX = muzzle.x + launchDir.x * range;
                action.ImpactY = muzzle.y + launchDir.y * range;
                action.ImpactZ = muzzle.z + launchDir.z * range;
                flights.Launch(action, launchDir, null); health?.ApplyCombatImpulse(-direction, true); AttackExecuted?.Invoke(action); return;
            }
            var windup = comboStep != SlapComboStep.None ? SlapComboRules.WindupSeconds(comboStep) : WeaponProfile.Windup(kind);
            if (windup > 0)
            {
                action.ContactAt = action.ServerTime + windup;
                CaptureTargetLives(pendingLives);
                pendingMelee = action; pendingLegacy = legacyMelee; AttackExecuted?.Invoke(action); return;
            }
            action = ResolveMelee(action, rayDirection, range, legacyMelee);
            AttackExecuted?.Invoke(action);
            ImpactConfirmed?.Invoke(action);
        }
        private AttackExecutedEvent ResolveMelee(AttackExecutedEvent action, Vector3 rayDirection, float range, bool legacyMelee)
        {
            if (!CanSimulate) return action;
            var origin = transform.position + new Vector3(0, .25f, 0); var damage = action.Damage;
            var horizontal = new Vector3(rayDirection.x, 0f, rayDirection.z).normalized;
            if (horizontal.sqrMagnitude < .000001f) horizontal = transform.forward;
            if (!legacyMelee && MeleeHitGeometry.UsesFrontArc(action.Kind, action.ComboStep))
            {
                MeleeHitGeometry.ResolveMeleeArc(transform, origin, rayDirection, action.Kind, action.ComboStep, range, targetLayerMask,
                    slapContacts, out var blocked, out var blockedPoint);
                var result = ResolveImpact(action, blocked ? blockedPoint : origin + rayDirection * range, null, blocked, rayDirection);
                damagedTargets.Clear();
                var anyHit = false;
                var multiTarget = action.ComboStep == SlapComboStep.DoubleClap;
                for (var i = 0; i < slapContacts.Count; i++)
                {
                    if (!CanInteract) break;
                    var contact = slapContacts[i];
                    var target = contact.Collider != null ? contact.Collider.GetComponentInParent<Health>() : null;
                    if (target == null || target == health || target.IsDead
                        || action.ContactAt > action.ServerTime && !MatchesTargetLife(target, pendingLives)
                        || !damagedTargets.Add(target)) continue;
                    var push = target.transform.position - transform.position; push.y = 0f;
                    if (push.sqrMagnitude < .000001f) push = horizontal;
                    var candidate = action; candidate.Damage = damage;
                    var resolved = ResolveImpact(candidate, contact.Point, target, false, push);
                    if (resolved.Damage > 0)
                    {
                        if (!anyHit) { result = resolved; anyHit = true; }
                        if (!multiTarget) break;
                    }
                }
                return result;
            }
            if (!legacyMelee)
            {
                var trace = CombatRaycastTrace.Trace(transform, origin, rayDirection, range);
                var target = trace.Collider != null && trace.Collider.gameObject.layer != 6
                    ? trace.Collider.GetComponentInParent<Health>() : null;
                if (target != null && (target.IsDead || action.ContactAt > action.ServerTime && !MatchesTargetLife(target, pendingLives))) target = null;
                action = ResolveImpact(action, trace.Point, target, trace.Contact && target == null, rayDirection);
                return action;
            }
            var center = MeleeHitGeometry.Center(transform, Quaternion.Inverse(transform.rotation) * (Vector3.up * hitSphereOffset.y + horizontal * hitSphereOffset.z));
            var radius = hitSphereRadius * range / MeleeHitGeometry.Reach;
            var hits = Physics.OverlapSphere(center, MeleeHitGeometry.CandidateRadius(radius), targetLayerMask, QueryTriggerInteraction.Ignore);
            damagedTargets.Clear();
            foreach (var hit in hits)
            {
                if (!CanInteract) break;
                if (hit.transform.IsChildOf(transform) || !MeleeHitGeometry.InReach(transform.position, horizontal, hit.bounds.center, range)
                    || !MeleeHitGeometry.TouchesSphere(hit, center, radius)) continue;
                var target = hit.GetComponentInParent<Health>();
                if (target == null || action.ContactAt > action.ServerTime && !MatchesTargetLife(target, pendingLives)
                    || !damagedTargets.Add(target)) continue;
                if (Physics.Linecast(origin, hit.bounds.center, 1 << 6, QueryTriggerInteraction.Ignore)) continue;
                action.Damage = damage;
                var resolved = ResolveImpact(action, hit.bounds.center, target, false, horizontal);
                if (resolved.Damage > 0) action = resolved;
            }
            return action;
        }
        public bool TryThrow(float worldX, float worldZ) => TryThrow(worldX, 0f, worldZ);
        private Vector3 ReadFacing(Vector3 fallback) => aimTargetSource != null && inputSource is IWeaponInputSource input
            && input.TryReadAim(out var x, out var z) ? new Vector3(x, 0, z) : fallback;
        public bool TryThrow(float worldX, float worldY, float worldZ, float aimDistance = 0f)
        {
            var chargeFraction = loadout.Kind == WeaponKind.Slipper && chargingSlipper
                ? SlipperChargeRules.ChargeFraction(Time.timeAsDouble - chargeStartedAt) : 0.0;
            CancelSlipperCharge();
            if (!CanInteract || !InputAllowed || !loadout.HasWeapon || MatchNow < nextAttackAt || !flights.CanThrow
                || !CombatAim.TryNormalizeHorizontal(worldX, worldZ, out var x, out var z)) return false;
            if (!Ballistics.Finite(aimDistance) || aimDistance < 0 || aimDistance > WeaponProfile.Ranged.Range) return false;
            var direction = new Vector3(x, 0, z); var old = loadout;
            var clampedY = Ballistics.Finite(worldY) ? Mathf.Clamp(worldY, -0.45f, 0.55f) : 0f;
            var facing = ReadFacing(direction);
            transform.rotation = Quaternion.LookRotation(facing);
            CombatWeaponDrop drop;
            if (session != null)
            {
                if (!session.TryThrowWeapon(participantId, Participant.LifeId, MatchNow, out drop)) return false;
            }
            else
            {
                nextAttackAt = MatchNow + WeaponProfile.Melee.Cooldown;
                drop = new CombatWeaponDrop(WeaponProfile.PickupOf(old.Kind), old.Ammo, old.Durability, nextAttackAt);
                SetLoadout(old.DropEquipped());
            }
            poseUntil = Time.timeAsDouble + .5;
            var chest = transform.position + NetworkCombat.ShotMuzzleOffset;
            var origin = chest - Vector3.Cross(Vector3.up, facing) * .42f + facing * .65f;
            var end = aimDistance > 0
                ? chest + new Vector3(x, Mathf.Clamp(worldY, -NetworkCombat.MaximumAimSlope, NetworkCombat.MaximumAimSlope), z).normalized * aimDistance
                : origin + direction * 10f + Vector3.up * (clampedY * 10f);
            var throwDamage = old.Kind == WeaponKind.Slipper ? SlipperChargeRules.BaseThrowDamage(chargeFraction) : 1;
            var action = CreateAction(old.Mode, origin, end, throwDamage, true);
            action.Kind = old.Kind;
            action.ChargeFraction = (float)chargeFraction;
            var sprinting = sprintSource != null && sprintSource.IsSprinting;
            flights.Launch(action, direction, drop, sprinting, aimDistance > 0); AttackExecuted?.Invoke(action); return true;
        }
        private AttackExecutedEvent CreateAction(WeaponMode weapon, Vector3 origin, Vector3 end, int damage, bool isThrow) => new AttackExecutedEvent
        {
            SessionId = session?.SessionId ?? "offline", LifeId = Participant?.LifeId ?? TrainingAttempt,
            StageIndex = this.StageIndex, Sequence = ++sequence, Weapon = weapon, Damage = damage, IsThrow = isThrow,
            ServerTime = Time.timeAsDouble, OriginX = origin.x, OriginY = origin.y, OriginZ = origin.z,
            ImpactX = end.x, ImpactY = end.y, ImpactZ = end.z, Outcome = HitOutcome.Missed
        };
        private AttackExecutedEvent ResolveImpact(AttackExecutedEvent action, Vector3 point, Health target, bool blocked, Vector3 incoming = default)
        {
            var damage = action.Damage;
            action.ImpactX = point.x; action.ImpactY = point.y; action.ImpactZ = point.z;
            action.Damage = 0; action.Outcome = blocked ? HitOutcome.BlockedByObstacle : HitOutcome.Missed;
            if (session != null && (action.SessionId != session.SessionId || action.LifeId != Participant?.LifeId
                || action.StageIndex != session.StageIndex || !MatchStageRules.AllowsAttack(session.StageIndex, action.Kind, action.IsThrow))) return action;
            if (target != null && target != health && !target.IsDead)
            {
                var origin = new Vector3(action.OriginX, action.OriginY, action.OriginZ);
                var hitDir = incoming.sqrMagnitude > .000001f ? incoming : point - origin;
                var victimForward = target.transform.forward;
                var feetY = target.TryGetComponent<CharacterController>(out var cc)
                    ? target.transform.position.y + cc.center.y - cc.height * .5f : target.transform.position.y - 1f;
                var height = cc != null && cc.height > .01f ? cc.height : 2f;
                var zone = HitZoneResolver.Evaluate(action.Kind, action.IsThrow, point.y, feetY, height, hitDir.x, hitDir.z, victimForward.x, victimForward.z);
                var totalDamage = damage + HitZoneResolver.BonusDamage(action.Kind, action.IsThrow, zone);
                // Preserve the resolved contact for feedback while the practice target stays anchored.
                if (TrainingTarget != null)
                {
                    if (target != TrainingTarget || action.StageIndex != TrainingStage || action.LifeId != TrainingAttempt) return action;
                    action.Damage = totalDamage;
                    action.HitZone = zone;
                    action.Outcome = totalDamage > 1 || zone != HitZone.Body ? HitOutcome.Buffed : HitOutcome.Normal;
                    return action;
                }
                var previous = target.CurrentHealth;
                if (!target.TakeCombatDamageFrom(health, totalDamage, action)) return action;
                action.Damage = previous - target.CurrentHealth;
                action.HitZone = zone;
                action.Outcome = target.IsDead ? HitOutcome.Elimination : totalDamage > 1 || zone != HitZone.Body ? HitOutcome.Buffed : HitOutcome.Normal;
                var direction = incoming.sqrMagnitude > .000001f ? incoming : target.transform.position - transform.position;
                if (Vector3.ProjectOnPlane(direction, Vector3.up).sqrMagnitude < .000001f) direction = transform.forward;
                if (!target.IsDead && action.Damage > 0)
                {
                    if (action.ComboStep != SlapComboStep.None)
                    {
                        SlapComboRules.KnockbackFor(action.ComboStep, out var kbSpeed, out var kbDuration);
                        target.ApplyCombatImpulse(direction, false, (float)kbSpeed, (float)kbDuration);
                    }
                    else target.ApplyCombatImpulse(direction);
                }
            }
            return action;
        }
        internal int ConfirmFlight(AttackExecutedEvent action, Vector3 point, Health target, bool blocked, Vector3 incoming)
        {
            if (!CanSimulate) return 0;
            var resolved = ResolveImpact(action, point, target, blocked, incoming);
            ImpactConfirmed?.Invoke(resolved);
            return resolved.Damage;
        }
        private bool TryCollectNearbyPickup()
        {
            var nearby = Physics.OverlapSphere(transform.position, 1.5f, LayerMask.GetMask("Pickup"), QueryTriggerInteraction.Collide);
            foreach (var collider in nearby)
            {
                var pickup = collider.GetComponentInParent<WeaponPickup>();
                if (pickup != null && pickup.TryCollect(this, transform.position)) return true;
            }
            return false;
        }
    }
}
