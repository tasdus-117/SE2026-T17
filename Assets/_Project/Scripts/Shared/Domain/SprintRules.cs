using System;

namespace SmallArena.Domain
{
    /// <summary>Shared server-authoritative and offline sprint multipliers without stamina.</summary>
    public static class SprintRules
    {
        public const double SpeedMultiplier = 1.6;
        public const double JumpHeightMultiplier = 1.35;
        public const double ThrowSpeedMultiplier = 1.5;
        public const double BaseThrowSpeed = 10.0;
        // Modest vertical lift keeps 6m weapon throws from skimming under targets standing on gentle terrain rises.
        public const double ThrowUpwardSpeed = 3.5;
        public const double MinimumMoveSquared = 0.000001;

        public static bool IsActive(bool sprintHeld, double moveX, double moveZ)
        {
            if (!sprintHeld) return false;
            if (double.IsNaN(moveX) || double.IsInfinity(moveX) || double.IsNaN(moveZ) || double.IsInfinity(moveZ))
                return false;
            return moveX * moveX + moveZ * moveZ > MinimumMoveSquared;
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
