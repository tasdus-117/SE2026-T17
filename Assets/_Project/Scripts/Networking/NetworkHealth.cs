using System;
using Mirror;
using UnityEngine;
using SmallArena.Domain;

namespace SmallArena.Networking
{
    public enum PlayerMatchResult : byte { Playing, Victory, Defeat, Draw }

    /// <summary>Server-owned hit points; clients observe SyncVar hooks only.</summary>
    [DisallowMultipleComponent]
    public sealed class NetworkHealth : NetworkBehaviour, IHealthSource, SmallArena.Protocol.ICombatMotionSource
    {
        [SyncVar, SerializeField] private int maxHealth = 10;
        [SyncVar(hook = nameof(HealthChanged)), SerializeField] private int currentHealth = 10;
        [SyncVar(hook = nameof(ResultChanged))] private PlayerMatchResult result;
        [SyncVar(hook = nameof(SessionChanged))] private string sessionId = "";
        [SyncVar] private string participantId = "";
        [SyncVar(hook = nameof(LifeIdChanged))] private long lifeId;
        [SyncVar] private int slotIndex;
        [SyncVar] private int remainingLives;
        [SyncVar(hook = nameof(LifeChanged))] private ParticipantLifeState lifeState;
        [SyncVar(hook = nameof(PhaseChanged))] private MatchLifecyclePhase matchPhase;
        [SyncVar] private double respawnAt;
        [SyncVar] private int baseDamage = 1;
        [SyncVar] private double attackCooldown = 1;
        [SyncVar] private double shotRange = 1.8;
        [SyncVar] private WeaponMode weaponMode;
        [SyncVar] private WeaponKind weaponKind;
        [SyncVar] private int stageIndex;
        [SyncVar] private double protectionUntil;
        public WeaponKind WeaponKind => weaponKind;
        public int StageIndex => stageIndex;
        public double ProtectionUntil => protectionUntil;
        public bool IsSpawnProtected => !IsDead && NetworkTime.time < protectionUntil;
        public event Action<float, float, bool, float, float> ImpulseAccepted;
        [Server] public void ApplyCombatImpulse(Vector3 direction, bool recoil = false, float speed = 0f, float duration = 0f)
        {
            if (!isServer || IsDead || !CanAct && !IsRetainedBody) return;
            if (!recoil && IsSpawnProtected) return;
            ImpulseAccepted?.Invoke(direction.x, direction.z, recoil, speed, duration);
        }
        [SyncVar] private int ammunition;
        [SyncVar] private bool ownsRanged;
        [SyncVar] private int damageBonus;
        [SyncVar] private int durability;
        public WeaponMode WeaponMode => weaponMode;
        public int Ammunition => ammunition;
        public int Durability => durability;
        public bool HasEquippedWeapon => ownsRanged || durability > 0;
        public int RemainingWeaponUses => ownsRanged ? ammunition : durability;
        public bool OwnsRangedWeapon => ownsRanged;
        public bool RangedWeaponsEnabled => runtimeConfiguration != null && runtimeConfiguration.EnableRangedWeapons;
        private NetworkCombat runtimeCombat;
        public int DamageBonus => damageBonus;
        private Func<CombatPickupKind, bool> pickup;
        private Func<bool> switchWeapon, removeBuff;
        private Func<CombatWeaponDrop?> throwWeapon;
        private Func<CombatWeaponDrop, bool> recoverWeapon;
        [Server] public void BindWeaponTransfer(Func<CombatWeaponDrop?> drop, Func<CombatWeaponDrop, bool> recover)
        { throwWeapon = drop; recoverWeapon = recover; }
        [Server] public CombatWeaponDrop? ThrowCombatWeapon() => isServer && CanAct ? throwWeapon?.Invoke() : null;
        [Server] public bool RecoverCombatWeapon(CombatWeaponDrop drop) => isServer && CanAct && recoverWeapon != null && recoverWeapon(drop);
        [Server] public void BindCombat(Func<CombatPickupKind, bool> collect, Func<bool> toggle, Func<bool> clearBuff)
        { pickup = collect; switchWeapon = toggle; removeBuff = clearBuff; }
        [Server] public bool ApplyCombatPickup(CombatPickupKind kind) => isServer && pickup != null && pickup(kind);
        [Server] public bool ToggleCombatWeapon() => isServer && CanAct && switchWeapon != null && switchWeapon();
        [Server] public void RemoveCombatBuff() { if (isServer) removeBuff?.Invoke(); }
        [SyncVar] private bool placementReady = true;
        [Server] public void PublishPlacementReady(bool ready) { placementReady = ready; }
        private Func<bool> runtimeCanAct;
        private Func<bool> runtimeCanReceiveDamage;
        [SyncVar(hook = nameof(BindingChanged))] private uint bindingGeneration;
        [SyncVar(hook = nameof(BindingReadyChanged))] private bool bindingReady = true;
        [SyncVar] private SessionConnectionState connectionState;
        public uint BindingGeneration => bindingGeneration;
        public bool IsBindingReady => bindingReady;
        public SessionConnectionState ConnectionState => connectionState;
        public bool IsRetainedBody => connectionState == SessionConnectionState.DisconnectedGrace || connectionState == SessionConnectionState.AwaitingBaselineAck;
        public bool AcceptsBinding(uint generation) => generation == bindingGeneration && bindingReady && !IsRetainedBody;
        [Server] public void PublishBinding(uint generation, bool ready, SessionConnectionState state)
        {
            var changed = bindingGeneration != generation || bindingReady != ready || connectionState != state;
            bindingGeneration = generation; bindingReady = ready; connectionState = state;
            if (changed) OnLifecycleChanged?.Invoke();
        }
        private void BindingChanged(uint previous, uint current) => OnLifecycleChanged?.Invoke();
        private void BindingReadyChanged(bool previous, bool current) => OnLifecycleChanged?.Invoke();
        public delegate bool RuntimeSlapAttackHandler(bool isSecondarySlap, out SlapComboStep comboStep);
        private Func<int, NetworkHealth, bool> runtimeDamage;
        private Func<bool> runtimeAttack;
        private RuntimeSlapAttackHandler runtimeSlapAttack;
        private MatchSessionRuntime stageSession;
        private Func<int, NetworkHealth, SmallArena.Protocol.AttackExecutedEvent, bool> runtimeCombatDamage;
        public int ServerStageIndex => stageSession?.StageIndex ?? 0;
        [Server] public void BindStageRuntime(MatchSessionRuntime session,
            Func<int, NetworkHealth, SmallArena.Protocol.AttackExecutedEvent, bool> damage)
        { stageSession = session; runtimeCombatDamage = damage; stageIndex = session?.StageIndex ?? 0; }
        public bool AllowsStagePickup(CombatPickupKind kind)
            => !IsLifecycleBound || stageSession != null && MatchStageRules.AllowsPickup(stageSession.StageIndex, kind);
        public bool AllowsStageAttack(WeaponKind kind, bool isThrow)
            => !IsLifecycleBound || stageSession != null && MatchStageRules.AllowsAttack(stageSession.StageIndex, kind, isThrow);
        [Server] public bool TakeCombatDamageFrom(NetworkHealth attacker, int amount, SmallArena.Protocol.AttackExecutedEvent action)
        {
            if (attacker == null || !attacker.isServer || !attacker.CanAct || !CanBeDamaged || amount <= 0) return false;
            return IsLifecycleBound ? runtimeCombatDamage != null && runtimeCombatDamage(amount, attacker, action)
                : TakeDamageFrom(attacker, amount);
        }
        private GameplayConfiguration runtimeConfiguration;
        [SyncVar] private double reconnectGraceSeconds = 15;
        public double ReconnectGraceSeconds => reconnectGraceSeconds;
        public double MovementSpeed => runtimeConfiguration == null ? 5 : Math.Min(5, runtimeConfiguration.MaxHorizontalSpeedMetresPerSecond);
        public double InputTimeoutSeconds => runtimeConfiguration?.ValidInputTimeoutSeconds ?? .25;
        public bool IsLifecycleBound => !string.IsNullOrEmpty(sessionId);
        public string SessionId => sessionId;
        public string ParticipantId => participantId;
        public long LifeId => lifeId;
        public int SlotIndex => slotIndex;
        public int RemainingLives => remainingLives;
        public ParticipantLifeState LifeState => lifeState;
        public MatchLifecyclePhase MatchPhase => matchPhase;
        public int BaseDamage => IsLifecycleBound ? baseDamage : 1;
        public double AttackCooldownSeconds => IsLifecycleBound ? attackCooldown : NetworkCombat.Cooldown;
        public double ShotRangeMetres => shotRange;
        public double RespawnRemainingSeconds => lifeState == ParticipantLifeState.Respawning ? Math.Max(0, respawnAt - NetworkTime.time) : 0;
        public event Action OnLifecycleChanged;
        public int MaxHealth => maxHealth;
        public int CurrentHealth => currentHealth;
        public bool IsDead => currentHealth <= 0;
        public bool CanAct => placementReady && bindingReady && !IsRetainedBody && !IsDead && result == PlayerMatchResult.Playing && (!IsLifecycleBound
            || (isServer ? runtimeCanAct != null && runtimeCanAct() : matchPhase == MatchLifecyclePhase.InProgress && lifeState == ParticipantLifeState.Alive));
        public PlayerMatchResult Result => result;
        public bool CanBeDamaged => placementReady && !IsDead && result == PlayerMatchResult.Playing && (!IsLifecycleBound
            || (isServer ? (runtimeCanReceiveDamage ?? runtimeCanAct)?.Invoke() == true : matchPhase == MatchLifecyclePhase.InProgress && lifeState == ParticipantLifeState.Alive));
        public event Action<int, int> OnHealthChanged;
        public event Action<PlayerMatchResult> OnResultChanged;
        public event Action OnDeath;

        public override void OnStartServer()
        {
            maxHealth = Mathf.Max(1, maxHealth);
            currentHealth = maxHealth;
            result = PlayerMatchResult.Playing;
        }
        public override void OnStartClient()
        {
            KeepReplicaCollisionDisabled();
            OnHealthChanged?.Invoke(currentHealth, maxHealth);
            OnResultChanged?.Invoke(result);
        }
        [Server]
        public bool TakeDamage(int amount)
            => ApplyDamage(amount, null);
        [Server] public bool TakeDamageFrom(NetworkHealth attacker, int amount)
        {
            if (attacker == null || !attacker.isServer || !attacker.CanAct) return false;
            return ApplyDamage(amount, attacker);
        }
        private bool ApplyDamage(int amount, NetworkHealth attacker)
        {
            if (!isServer || !CanBeDamaged || amount <= 0) return false;
            if (IsLifecycleBound)
            {
                if (attacker != null && (!attacker.IsLifecycleBound || attacker.SessionId != sessionId)) return false;
                return runtimeDamage != null && runtimeDamage(amount, attacker);
            }
            currentHealth = amount >= currentHealth ? 0 : currentHealth - amount;
            if (currentHealth == 0)
            {
                SetResult(PlayerMatchResult.Defeat);
                OnDeath?.Invoke();
                NetworkMatchRules.ReportDefeat();
            }
            return true;
        }
        [Server] public void BindDamageEligibility(Func<bool> eligible) { runtimeCanReceiveDamage = eligible; }
        [Server] public void BindRuntime(Func<bool> canAct, Func<int, NetworkHealth, bool> damage, Func<bool> attack, RuntimeSlapAttackHandler slapAttack = null)
        {
            if (!isServer) return;
            runtimeCanAct = canAct; runtimeDamage = damage; runtimeAttack = attack; runtimeSlapAttack = slapAttack;
        }
        [Server] public bool TryBeginRuntimeAttack() => TryBeginRuntimeAttack(false, out _);
        [Server] public void ResetRuntimeSlapCombo()
        {
            if (isServer) stageSession?.ResetSlapCombo(ParticipantId, LifeId, BindingGeneration);
        }
        [Server] public bool TryBeginRuntimeAttack(bool isSecondarySlap, out SlapComboStep comboStep)
        {
            comboStep = SlapComboStep.None;
            if (!isServer) return false;
            if (!IsLifecycleBound) return true;
            if (runtimeSlapAttack != null) return runtimeSlapAttack(isSecondarySlap, out comboStep);
            return !isSecondarySlap && runtimeAttack != null && runtimeAttack();
        }
        [Server] public void PublishRuntime(MatchParticipantRuntime participant, GameplayConfiguration configuration, MatchLifecyclePhase phase,
            PlayerMatchResult outcome = PlayerMatchResult.Playing)
        {
            if (!isServer) return;
            runtimeConfiguration = configuration;
            reconnectGraceSeconds = configuration.ReconnectGraceSeconds;
            var changed = sessionId != participant.SessionId || lifeId != participant.LifeId
                || lifeState != participant.LifeState || matchPhase != phase;
            var died = currentHealth > 0 && participant.Character.Health == 0;
            sessionId = participant.SessionId; participantId = participant.ParticipantId; lifeId = participant.LifeId;
            slotIndex = participant.SlotIndex; remainingLives = participant.RemainingLives;
            maxHealth = configuration.MaxHealth; currentHealth = participant.Character.Health;
            weaponMode = participant.Character.Loadout.Mode; ammunition = participant.Character.Loadout.Ammo;
            weaponKind = participant.Character.Loadout.Kind;
            stageIndex = stageSession?.StageIndex ?? 0;
            protectionUntil = participant.Character.ProtectionUntilSeconds;
            ownsRanged = participant.Character.Loadout.OwnsRanged; damageBonus = participant.Character.Loadout.DamageBonus;
            durability = participant.Character.Loadout.Durability;
            baseDamage = weaponMode == WeaponMode.Ranged ? WeaponProfile.Ranged.Damage : configuration.ShotDamage;
            attackCooldown = participant.Character.Loadout.HasWeapon ? participant.Character.Loadout.Profile.Cooldown : configuration.ShotCooldownSeconds;
            shotRange = participant.Character.Loadout.HasWeapon ? participant.Character.Loadout.Profile.Range : configuration.ShotRangeMetres;
            if (runtimeCombat == null) runtimeCombat = GetComponent<NetworkCombat>();
            runtimeCombat?.PublishDamage(baseDamage + damageBonus);
            runtimeCombat?.PublishRuntimeDeadline(participant.Character.NextShotAtSeconds);
            respawnAt = participant.Character.RespawnAtSeconds ?? 0;
            lifeState = participant.LifeState; matchPhase = phase; result = outcome;
            if (died) OnDeath?.Invoke();
            if (changed) OnLifecycleChanged?.Invoke();
        }
        private void LifeIdChanged(long previous, long current) => OnLifecycleChanged?.Invoke();
        private void SessionChanged(string previous, string current) => OnLifecycleChanged?.Invoke();
        private void LifeChanged(ParticipantLifeState previous, ParticipantLifeState current)
        { KeepReplicaCollisionDisabled(); OnLifecycleChanged?.Invoke(); }
        private void KeepReplicaCollisionDisabled()
        {
            if (!isServer && TryGetComponent<CharacterController>(out var character)) character.enabled = false;
        }
        private void PhaseChanged(MatchLifecyclePhase previous, MatchLifecyclePhase current) => OnLifecycleChanged?.Invoke();
        [Server]
        internal void SetResult(PlayerMatchResult next)
        {
            if (isServer && result == PlayerMatchResult.Playing) result = next;
        }
        private void HealthChanged(int previous, int current) => OnHealthChanged?.Invoke(current, maxHealth);
        private void ResultChanged(PlayerMatchResult previous, PlayerMatchResult current) => OnResultChanged?.Invoke(current);
    }
}
