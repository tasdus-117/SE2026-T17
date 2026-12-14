using System;
namespace SmallArena.Protocol
{
    /// <summary>NEW local adapter boundary, not a wire message. Never route this to legacy melee.</summary>
    public interface IShotIntentSink
    {
        bool CanSubmit { get; }
        double RequestIntervalSeconds { get; }
        // Synchronous, including revoke/restore between frames; reset on life/binding/baseline changes.
        event Action Invalidated;
        void SubmitAim(float worldX, float worldZ);
    }
    /// <summary>Optional cursor point input; the server still determines the launch origin and trajectory.</summary>
    public interface IShotAimPointSink : IShotIntentSink
    {
        void SubmitAimPoint(float worldX, float worldZ);
    }

    /// <summary>Optional 3D aim and weapon-state projection shared by Online and Offline shot sinks.</summary>
    public interface IAimedShotSink : IShotIntentSink
    {
        bool IsSlipperEquipped { get; }
        bool IsRangedEquipped { get; }
        void SubmitAim3D(float worldX, float worldY, float worldZ, float aimDistance = 0f);
        void SubmitSecondarySlap(float worldX, float worldY, float worldZ);
    }
}
