using Mirror;
using SmallArena.Domain;
using SmallArena.Protocol;

namespace SmallArena.Networking
{
    public struct SessionCredentialMessage : NetworkMessage { public SessionCredentialAssignedMessage Value; }
    public struct ReconnectAttemptMessage : NetworkMessage { public ReconnectAttemptRequest Value; }
    public struct ReconnectBaselineMessage : NetworkMessage { public MatchBaselineSnapshot Value; }
    public struct ReconnectAckMessage : NetworkMessage { public MatchBaselineAckMessage Value; }
    public struct ReconnectCommitMessage : NetworkMessage { public MatchBaselineAckMessage Value; }
    public struct ReconnectRejectedMessage : NetworkMessage { public ReconnectRejectedReason Reason; }
    public struct HostedRoomClosedMessage : NetworkMessage { public bool MatchEnded; }
    public struct VoluntaryLeaveMessage : NetworkMessage { }
    public struct VoluntaryLeaveAck : NetworkMessage { }
    public struct VoluntaryLeaveConfirm : NetworkMessage { }
}
