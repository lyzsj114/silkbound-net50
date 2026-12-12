using System;
using SSMP.Api.Command;
using SSMP.Api.Command.Client;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using SSMP.Logging;
using SSMP.Networking;
using Steamworks;

namespace SSMP.Game.Command.Client;

internal sealed class Net50Command : IClientCommand, ICommandWithDescription
{
    private readonly EntityManager _entityManager;
    private readonly SaveManager _saveManager;

    public string Trigger => "/net50";
    public string[] Aliases => Array.Empty<string>();
    public string Description => "Start the experimental net50 Steam host/join bridge.";

    public Net50Command(EntityManager entityManager, SaveManager saveManager)
    {
        _entityManager = entityManager;
        _saveManager = saveManager;
    }

    public void Execute(string[] arguments)
    {
        if (arguments.Length < 2)
        {
            Logger.Info("Usage: /net50 host [authoritySteamId] | /net50 hostlobby | /net50 join <hostSteamId> | /net50 joinlobby <lobbyId> | /net50 invite | /net50 stop | /net50 status");
            return;
        }

        switch (arguments[1].ToLowerInvariant())
        {
            case "host":
            {
                ulong? authority = null;
                if (arguments.Length > 2 && ulong.TryParse(arguments[2], out var parsed)) authority = parsed;
                Net50Runtime.StartHost(_entityManager, _saveManager, authority);
                break;
            }
            case "hostlobby":
                Net50Runtime.StartHostLobby(_entityManager, _saveManager);
                break;
            case "join":
                if (arguments.Length < 3 || !ulong.TryParse(arguments[2], out var hostId) || hostId == 0)
                {
                    Logger.Error("Usage: /net50 join <hostSteamId>");
                    return;
                }

                Net50Runtime.StartClient(_entityManager, _saveManager, hostId);
                break;
            case "joinlobby":
                if (arguments.Length < 3 || !ulong.TryParse(arguments[2], out var lobbyId) || lobbyId == 0)
                {
                    Logger.Error("Usage: /net50 joinlobby <lobbyId>");
                    return;
                }
                Net50Runtime.JoinLobby(_entityManager, _saveManager, new CSteamID(lobbyId));
                break;
            case "invite":
                Net50Runtime.OpenInviteDialog();
                break;
            case "loopback":
                Net50Runtime.RunSteamLoopbackProbe();
                break;
            case "stop":
                Net50Runtime.Stop();
                Logger.Info("net50 stopped.");
                break;
            case "status":
                Logger.Info($"net50 {Net50Runtime.GetStatusSummary()}");
                break;
            default:
                Logger.Error("Unknown net50 action.");
                break;
        }
    }
}
