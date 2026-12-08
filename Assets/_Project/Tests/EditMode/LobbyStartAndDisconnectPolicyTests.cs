using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class LobbyStartAndDisconnectPolicyTests
    {
        [TestCase(MatchLifecyclePhase.WaitingForPlayers, true)]
        [TestCase(MatchLifecyclePhase.Countdown, true)]
        [TestCase(MatchLifecyclePhase.InProgress, true)]
        [TestCase(MatchLifecyclePhase.Ended, false)]
        public void AdmittedDisconnect_UsesLastAuthoritativePhase(MatchLifecyclePhase phase, bool show)
            => Assert.That(RoomDisconnectPolicy.ShowConnectionLost(true, phase), Is.EqualTo(show));

        [Test]
        public void VoluntaryLeave_PreAdmission_AndExplicitPostMatchClosure_DoNotShowLoss()
        {
            Assert.That(RoomDisconnectPolicy.ShowConnectionLost(false, MatchLifecyclePhase.WaitingForPlayers), Is.False);
            Assert.That(RoomDisconnectPolicy.ShowConnectionLost(true, MatchLifecyclePhase.InProgress, voluntaryLeave: true), Is.False);
            Assert.That(RoomDisconnectPolicy.ShowConnectionLost(true, MatchLifecyclePhase.InProgress, postMatchClosure: true), Is.False);
        }
    }
}
