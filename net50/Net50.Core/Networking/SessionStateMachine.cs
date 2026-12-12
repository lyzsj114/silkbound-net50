using System;
using Net50.Protocol;

namespace Net50.Networking;

public enum SessionPhase : byte
{
    Disconnected = 0,
    Connecting = 1,
    Handshaking = 2,
    LoadingScene = 3,
    FullSnapshot = 4,
    Ready = 5,
    Playing = 6,
    Reconnecting = 7,
    Failed = 8
}

public sealed class SessionStateMachine
{
    public SessionPhase Phase { get; private set; } = SessionPhase.Disconnected;
    public uint SessionEpoch { get; private set; }
    public uint SceneEpoch { get; private set; }
    public uint AuthorityEpoch { get; private set; }
    public ulong SceneAuthorityId { get; private set; }

    public bool IsConnectedPhase =>
        Phase is SessionPhase.Ready or SessionPhase.Playing or SessionPhase.FullSnapshot;

    public void BeginConnect()
    {
        RequirePhase(SessionPhase.Disconnected, SessionPhase.Failed);
        SessionEpoch++;
        SceneEpoch = 0;
        AuthorityEpoch = 0;
        SceneAuthorityId = 0;
        Phase = SessionPhase.Connecting;
    }

    public void BeginHandshake()
    {
        RequirePhase(SessionPhase.Connecting);
        Phase = SessionPhase.Handshaking;
    }

    public void EnterScene(ulong sceneAuthorityId)
    {
        if (sceneAuthorityId == 0) throw new ArgumentOutOfRangeException(nameof(sceneAuthorityId));
        RequirePhase(SessionPhase.Handshaking, SessionPhase.LoadingScene, SessionPhase.Ready, SessionPhase.Playing);
        SceneEpoch++;
        AuthorityEpoch++;
        SceneAuthorityId = sceneAuthorityId;
        Phase = SessionPhase.LoadingScene;
    }

    /// <summary>
    /// Adopts the host's authoritative scene and authority epochs when synchronizing
    /// into a shared scene, preventing permanent epoch divergence after independent
    /// scene transitions.
    /// </summary>
    public void AdoptScene(uint sceneEpoch, uint authorityEpoch, ulong sceneAuthorityId)
    {
        if (sceneAuthorityId == 0) throw new ArgumentOutOfRangeException(nameof(sceneAuthorityId));
        RequirePhase(SessionPhase.Handshaking, SessionPhase.LoadingScene, SessionPhase.FullSnapshot, SessionPhase.Ready, SessionPhase.Playing);
        SceneEpoch = sceneEpoch;
        AuthorityEpoch = authorityEpoch;
        SceneAuthorityId = sceneAuthorityId;
        Phase = SessionPhase.LoadingScene;
    }

    public void BeginFullSnapshot()
    {
        RequirePhase(SessionPhase.LoadingScene);
        Phase = SessionPhase.FullSnapshot;
    }

    public void MarkReady()
    {
        RequirePhase(SessionPhase.FullSnapshot);
        Phase = SessionPhase.Ready;
    }

    public void BeginPlaying()
    {
        RequirePhase(SessionPhase.Ready);
        Phase = SessionPhase.Playing;
    }

    public void TransferSceneAuthority(ulong sceneAuthorityId)
    {
        if (sceneAuthorityId == 0) throw new ArgumentOutOfRangeException(nameof(sceneAuthorityId));
        RequirePhase(SessionPhase.Playing, SessionPhase.Ready);
        SceneAuthorityId = sceneAuthorityId;
        AuthorityEpoch++;
        Phase = SessionPhase.FullSnapshot;
    }

    public void BeginReconnect()
    {
        if (Phase == SessionPhase.Disconnected) throw new InvalidOperationException("Not connected.");
        Phase = SessionPhase.Reconnecting;
    }

    public void Disconnect()
    {
        Phase = SessionPhase.Disconnected;
        SceneEpoch = 0;
        AuthorityEpoch = 0;
        SceneAuthorityId = 0;
    }

    public void Fail()
    {
        Phase = SessionPhase.Failed;
    }

    public bool Accepts(PacketHeader header)
    {
        if (Phase is not (SessionPhase.Handshaking or SessionPhase.LoadingScene or SessionPhase.Ready or SessionPhase.Playing or SessionPhase.FullSnapshot))
            return false;
        if (header.SessionEpoch != SessionEpoch) return false;

        // Session-level control packets (scene handshakes and RTT probes) must pass
        // even when scene/authority epochs have not yet converged.
        if (header.Type is PacketType.Hello or PacketType.HelloAck or PacketType.SceneLoad or PacketType.Ping or PacketType.Pong)
            return true;

        if (Phase is not (SessionPhase.Ready or SessionPhase.Playing or SessionPhase.FullSnapshot))
            return false;
        if (header.SceneEpoch != SceneEpoch) return false;
        if (header.AuthorityEpoch != AuthorityEpoch) return false;
        return header.SceneAuthorityId == SceneAuthorityId;
    }

    public PacketHeader CreateHeader(PacketType type, uint tick, uint sequence) =>
        new(type, SessionEpoch, SceneEpoch, AuthorityEpoch, SceneAuthorityId, tick, sequence);

    private void RequirePhase(params SessionPhase[] allowed)
    {
        foreach (var phase in allowed)
            if (Phase == phase) return;
        throw new InvalidOperationException($"Phase {Phase} is not valid for this transition.");
    }
}
