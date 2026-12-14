using System;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Server.Combat
{
    /// <summary>Entity hit points and terminal death notification; independent of input and combat detection.</summary>
    [DisallowMultipleComponent]
    public sealed class Health : MonoBehaviour, IHealthSource, SmallArena.Protocol.ICombatMotionSource
    {
        [SerializeField] private int maxHealth = 10;
        [SerializeField] private int currentHealth = 10;

        public int MaxHealth => maxHealth;
        public int CurrentHealth => currentHealth;
        public bool IsDead => currentHealth <= 0;
        public double ProtectionUntil { get; private set; }
        public event Action<float, float, bool, float, float> ImpulseAccepted;
        public void BeginSpawnProtection(double now) { if (!IsDead) ProtectionUntil = now + 1; }
        public void ApplyCombatImpulse(Vector3 direction, bool recoil = false, float speed = 0f, float duration = 0f)
        {
            if (IsDead || !recoil && Time.timeAsDouble < ProtectionUntil) return;
            ImpulseAccepted?.Invoke(direction.x, direction.z, recoil, speed, duration);
        }

        public event Action<int, int> OnHealthChanged;
        public event Action OnDeath;
        public Func<Health, Health, int, bool> DamageAuthority { get; set; }
        public Func<Health, Health, int, SmallArena.Protocol.AttackExecutedEvent, bool> CombatDamageAuthority { get; set; }
        public bool TakeCombatDamageFrom(Health attacker, int amount, SmallArena.Protocol.AttackExecutedEvent action)
            => CombatDamageAuthority != null ? CombatDamageAuthority(attacker, this, amount, action) : TakeDamageFrom(attacker, amount);

        private void Awake() => ClampHealth();

        private void OnValidate() => ClampHealth();

        private void ClampHealth()
        {
            maxHealth = Mathf.Max(1, maxHealth);
            currentHealth = Mathf.Clamp(currentHealth, 0, maxHealth);
        }

        public bool TakeDamage(int amount) => TakeDamageFrom(null, amount);

        public bool TakeDamageFrom(Health attacker, int amount)
        {
            if (IsDead || amount <= 0) return false;
            if (DamageAuthority != null) return DamageAuthority(attacker, this, amount);
            if (Time.timeAsDouble < ProtectionUntil) return false;
            return ApplyLocalDamage(amount);
        }

        private bool ApplyLocalDamage(int amount)
        {
            currentHealth = Mathf.Max(0, currentHealth - amount);
            var died = currentHealth == 0;
            try { OnHealthChanged?.Invoke(currentHealth, maxHealth); }
            finally
            {
                // A failing health observer must not suppress the terminal notification.
                if (died) OnDeath?.Invoke();
            }
            return true;
        }

        public void ApplyRuntimeHealth(int nextHealth, int nextMax, bool triggerDeath)
        {
            maxHealth = Mathf.Max(1, nextMax);
            currentHealth = Mathf.Clamp(nextHealth, 0, maxHealth);
            try { OnHealthChanged?.Invoke(currentHealth, maxHealth); }
            finally
            {
                if (triggerDeath) OnDeath?.Invoke();
            }
        }

        public void ResetForRespawn(double now, int nextMax = 0)
        {
            if (nextMax > 0) maxHealth = nextMax;
            currentHealth = maxHealth;
            ProtectionUntil = now + 1;
            OnHealthChanged?.Invoke(currentHealth, maxHealth);
        }

        public void ResetForStage(int nextMax = 0)
        {
            if (nextMax > 0) maxHealth = nextMax;
            currentHealth = maxHealth;
            ProtectionUntil = 0;
            OnHealthChanged?.Invoke(currentHealth, maxHealth);
        }
    }
}
