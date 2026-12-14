using System;
using SmallArena.Domain;

namespace SmallArena.Protocol
{
    /// <summary>Read-only combat presentation shared by offline and replicated actors.</summary>
    public interface ICombatPresentationSource
    {
        WeaponMode EquippedWeapon { get; }
        WeaponKind EquippedKind { get; }
        int StageIndex { get; }
        bool HasEquippedWeapon { get; }
        int RemainingUses { get; }
        int MaximumUses { get; }
        double CooldownRemaining { get; }
        bool CanPresentCombat { get; }
        bool AttackPoseActive { get; }
        event Action<AttackExecutedEvent> AttackExecuted;
        event Action<AttackExecutedEvent> ImpactConfirmed;
    }

    public interface ICombatLootPresentationSource
    {
        CombatPickupKind Kind { get; }
        bool IsBullet { get; }
        bool IsFlying { get; }
        bool IsCollected { get; }
        float VelocityX { get; }
        float VelocityY { get; }
        float VelocityZ { get; }
        double FlightStarted { get; }
    }

    public interface ICombatMotionSource
    {
        double ProtectionUntil { get; }
        event Action<float, float, bool, float, float> ImpulseAccepted;
    }

    public interface ISlipperChargePresentationSource
    {
        bool IsChargingSlipper { get; }
        float ChargeProgress { get; }
    }

    public interface IOfflineSlotSource
    {
        int OfflineSlot { get; }
    }

    public interface IOfflineVisualRefresh
    {
        void RefreshOfflineSources();
    }
}
