namespace SmallArena.Protocol
{
    /// <summary>Local input adapter contract; transport adapters will translate network requests separately.</summary>
    public interface ICombatInputSource
    {
        bool IsInputReady { get; }
        bool ConsumePunchPressed();
        bool ConsumeInteractPressed();
    }

    public interface IWeaponInputSource : ICombatInputSource
    {
        event System.Action GameplayInvalidated;
        bool CanCollectGameplayInput { get; }
        bool ConsumeThrowPressed();
        bool ConsumeKeyboardAttackPressed();
        bool TryReadAim(out float x, out float z);
    }

    public interface ISlipperInputSource
    {
        bool ConsumeMousePunchPressed();
        bool ConsumeSecondaryPressed();
        bool TryReadSecondaryHeld(out bool held);
        bool TryReadAim3D(out float x, out float y, out float z);
    }

    /// <summary>Offline startup readiness, not proof that movement is authoritative over the network.</summary>
    public interface IMovementReadiness
    {
        bool IsMovementReady { get; }
    }

    public interface IOfflineMovement
    {
        void ResetMotionForTeleport();
    }

    public interface ISprintStateSource
    {
        bool IsSprinting { get; }
        bool TrySpendStamina(double cost);
    }
}
