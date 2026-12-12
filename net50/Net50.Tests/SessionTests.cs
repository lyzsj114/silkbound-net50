using Net50.Networking;
using Net50.Protocol;

namespace Net50.Tests;

public sealed class SessionTests
{
    [Fact]
    public void Session_Requires_FullSnapshot_Before_Ready()
    {
        var session = new SessionStateMachine();
        session.BeginConnect();
        session.BeginHandshake();
        session.EnterScene(1);

        Assert.Equal(SessionPhase.LoadingScene, session.Phase);
        Assert.Throws<InvalidOperationException>(() => session.MarkReady());

        session.BeginFullSnapshot();
        session.MarkReady();
        session.BeginPlaying();

        Assert.Equal(SessionPhase.Playing, session.Phase);
    }

    [Fact]
    public void Session_Rejects_Stale_Epoch_Header()
    {
        var session = new SessionStateMachine();
        session.BeginConnect();
        session.BeginHandshake();
        session.EnterScene(1);
        session.BeginFullSnapshot();
        session.MarkReady();
        session.BeginPlaying();

        var current = session.CreateHeader(PacketType.EntitySnapshot, 1, 1);
        var stale = new PacketHeader(
            PacketType.EntitySnapshot,
            session.SessionEpoch - 1,
            session.SceneEpoch,
            session.AuthorityEpoch,
            session.SceneAuthorityId,
            1,
            2);

        Assert.True(session.Accepts(current));
        Assert.False(session.Accepts(stale));
    }
}
