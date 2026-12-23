using System;

namespace SmallArena.Domain
{
    /// <summary>One budget per actor. Only advance on active gameplay ticks.</summary>
    public sealed class SprintStamina
    {
        public const double Maximum = 50;
        public const double RecoveryThreshold = 15;
        private const double CostPerSecond = 20;
        private const double RegenPerSecond = 20;
        private const double RegenDelay = 1;
        // Fixed delta is a float: 125 ticks of .02f fall just short of 2.5 seconds.
        private const double Epsilon = .0001;
        private double delay;
        public double Current { get; private set; } = Maximum;
        public bool Exhausted { get; private set; }

        public void Reset()
        {
            Current = Maximum;
            delay = 0;
            Exhausted = false;
        }

        public bool TrySpend(double cost)
        {
            if (double.IsNaN(cost) || double.IsInfinity(cost) || cost < 0 || Exhausted || Current + Epsilon < cost)
                return false;
            if (cost == 0) return true;
            Current -= cost;
            delay = RegenDelay;
            if (Current <= Epsilon)
            {
                Current = 0;
                Exhausted = true;
            }
            return true;
        }

        public bool Step(bool held, double x, double z, double seconds)
        {
            var requested = SprintRules.IsActive(held, x, z);
            if (!(seconds > 0) || double.IsInfinity(seconds)) return false;
            if (requested && !Exhausted)
            {
                Current -= CostPerSecond * seconds;
                delay = RegenDelay;
                if (Current > Epsilon) return true;
                Current = 0;
                Exhausted = true;
                return false;
            }

            var waiting = Math.Min(delay, seconds);
            delay -= waiting;
            Current = Math.Min(Maximum, Current + RegenPerSecond * (seconds - waiting));
            if (Exhausted && Current >= RecoveryThreshold - Epsilon)
            {
                Current = Math.Max(Current, RecoveryThreshold);
                Exhausted = false;
            }
            return requested && !Exhausted;
        }
    }

    public static class SprintRules
    {
        public const double SpeedMultiplier = 1.6;
        public const double JumpHeightMultiplier = 1.35;
        public const double ThrowSpeedMultiplier = 1.5;
        public const double BaseThrowSpeed = 10.0;
        // Modest vertical lift keeps 6m weapon throws from skimming under targets standing on gentle terrain rises.
        public const double ThrowUpwardSpeed = 3.5;
        public const double MinimumMoveSquared = 0.25;

        public static bool IsActive(bool sprintHeld, double moveX, double moveZ)
        {
            if (!sprintHeld) return false;
            if (double.IsNaN(moveX) || double.IsInfinity(moveX) || double.IsNaN(moveZ) || double.IsInfinity(moveZ))
                return false;
            return moveX * moveX + moveZ * moveZ >= MinimumMoveSquared;
        }

        public static double ThrowSpeed(bool sprinting)
            => sprinting ? BaseThrowSpeed * ThrowSpeedMultiplier : BaseThrowSpeed;

        public static double JumpDistance(double horizontalSpeed, double jumpHeight, double gravity)
        {
            if (horizontalSpeed <= 0 || jumpHeight <= 0 || gravity >= 0) return 0;
            var airTime = 2.0 * Math.Sqrt(2.0 * jumpHeight / -gravity);
            return horizontalSpeed * airTime;
        }
    }
}
