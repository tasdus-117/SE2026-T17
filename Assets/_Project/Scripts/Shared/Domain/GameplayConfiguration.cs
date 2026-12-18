using System;

namespace SmallArena.Domain
{
    /// <summary>
    /// Immutable server-owned tuning snapshot. A match retains this instance; tuning changes
    /// apply to new matches. HP/damage are integral HP, distances metres, speed metres/second,
    /// all durations seconds. Zero speed/distance/countdown is permitted; zero stocks/target
    /// disables that limit. Other durations and HP/damage must be positive.
    /// These zero boundaries are local validation policy where rules-v0.1 is silent.
    /// </summary>
    public sealed class GameplayConfiguration
    {
        public const string SupportedRevision = "rules-v0.1";
        // Fixed scoring rule for TV2-009; this type does not execute scoring.
        public const int LethalOpponentHitScore = 1;

        public GameplayConfiguration(string revision = SupportedRevision, int maxHealth = 10,
            int shotDamage = 1, double shotCooldownSeconds = 1, double shotRangeMetres = 1.8,
            double maxHorizontalSpeedMetresPerSecond = 5, double validInputTimeoutSeconds = 0.25,
            double matchDurationSeconds = MatchStageRules.BaseDurationSeconds, double respawnDelaySeconds = 4,
            double minimumSafeSpawnDistanceMetres = 5, double spawnRetryIntervalSeconds = 0.5,
            double spawnProtectionSeconds = 1, double reconnectGraceSeconds = 15,
            double countdownDurationSeconds = 10, int maximumLives = 0, double spawnGraceSeconds = 10,
            double weaponRespawnDelaySeconds = 30, int targetKills = 0, double postMatchDurationSeconds = 10,
            bool enableRangedWeapons = true, int stageCount = MatchStageRules.TotalStages)
        {
            if (!string.Equals(revision, SupportedRevision, StringComparison.Ordinal))
                throw new ArgumentException("Unsupported gameplay revision.", nameof(revision));
            if (maxHealth <= 0) throw new ArgumentOutOfRangeException(nameof(maxHealth));
            if (shotDamage <= 0) throw new ArgumentOutOfRangeException(nameof(shotDamage));
            RequireValue(shotCooldownSeconds, nameof(shotCooldownSeconds));
            RequireValue(shotRangeMetres, nameof(shotRangeMetres));
            RequireValue(maxHorizontalSpeedMetresPerSecond, nameof(maxHorizontalSpeedMetresPerSecond), true);
            RequireValue(validInputTimeoutSeconds, nameof(validInputTimeoutSeconds));
            RequireValue(matchDurationSeconds, nameof(matchDurationSeconds));
            RequireValue(respawnDelaySeconds, nameof(respawnDelaySeconds));
            RequireValue(minimumSafeSpawnDistanceMetres, nameof(minimumSafeSpawnDistanceMetres), true);
            RequireValue(spawnRetryIntervalSeconds, nameof(spawnRetryIntervalSeconds));
            RequireValue(spawnProtectionSeconds, nameof(spawnProtectionSeconds));
            RequireValue(reconnectGraceSeconds, nameof(reconnectGraceSeconds));
            RequireValue(countdownDurationSeconds, nameof(countdownDurationSeconds), true);
            RequireValue(spawnGraceSeconds, nameof(spawnGraceSeconds));
            RequireValue(weaponRespawnDelaySeconds, nameof(weaponRespawnDelaySeconds));
            RequireValue(postMatchDurationSeconds, nameof(postMatchDurationSeconds));
            if (targetKills < 0) throw new ArgumentOutOfRangeException(nameof(targetKills));
            if (maximumLives < 0) throw new ArgumentOutOfRangeException(nameof(maximumLives));
            if (stageCount < 1 || stageCount > MatchStageRules.TotalStages) throw new ArgumentOutOfRangeException(nameof(stageCount));
            Revision = revision;
            MaxHealth = maxHealth;
            ShotDamage = shotDamage;
            ShotCooldownSeconds = shotCooldownSeconds;
            ShotRangeMetres = shotRangeMetres;
            MaxHorizontalSpeedMetresPerSecond = maxHorizontalSpeedMetresPerSecond;
            ValidInputTimeoutSeconds = validInputTimeoutSeconds;
            MatchDurationSeconds = matchDurationSeconds;
            RespawnDelaySeconds = respawnDelaySeconds;
            MinimumSafeSpawnDistanceMetres = minimumSafeSpawnDistanceMetres;
            SpawnRetryIntervalSeconds = spawnRetryIntervalSeconds;
            SpawnProtectionSeconds = spawnProtectionSeconds;
            ReconnectGraceSeconds = reconnectGraceSeconds;
            CountdownDurationSeconds = countdownDurationSeconds;
            MaximumLives = maximumLives;
            SpawnGraceSeconds = spawnGraceSeconds;
            WeaponRespawnDelaySeconds = weaponRespawnDelaySeconds;
            TargetKills = targetKills; PostMatchDurationSeconds = postMatchDurationSeconds; EnableRangedWeapons = enableRangedWeapons; StageCount = stageCount;
        }

        public bool EnableRangedWeapons { get; }
        public int StageCount { get; }
        public string Revision { get; }
        public int MaxHealth { get; }
        public int ShotDamage { get; }
        public double ShotCooldownSeconds { get; }
        public double ShotRangeMetres { get; }
        public double MaxHorizontalSpeedMetresPerSecond { get; }
        public double ValidInputTimeoutSeconds { get; }
        public double MatchDurationSeconds { get; }
        public double RespawnDelaySeconds { get; }
        public double MinimumSafeSpawnDistanceMetres { get; }
        public double SpawnRetryIntervalSeconds { get; }
        public double SpawnProtectionSeconds { get; }
        public double ReconnectGraceSeconds { get; }
        public double CountdownDurationSeconds { get; }
        public int MaximumLives { get; } // Zero means unlimited; positive values include the current life.
        public double SpawnGraceSeconds { get; }
        public double WeaponRespawnDelaySeconds { get; }
        public int TargetKills { get; } // Zero disables the target-kill trigger; timeout still ranks players.
        public double PostMatchDurationSeconds { get; }

        private static void RequireValue(double value, string name, bool allowZero = false)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || (allowZero ? value < 0 : value <= 0))
                throw new ArgumentOutOfRangeException(name);
        }
    }
}
