# Local Testing

## 1. Daily loop

Run the headless suite before every network/protocol change:

```powershell
..\..\work\.dotnet\dotnet.exe test Net50.sln -c Release
```

The tests use virtual time and do not require Steam, Unity, or the game.

## 2. Dual-client simulation

`Net50.TestKit.DualClientHarness` creates a host and guest transport pair in one process. It supports:

- one-way latency
- jitter
- packet loss on unreliable traffic
- client combat intent
- host combat result
- entity snapshots
- trace capture

Use the smoke runner to exercise all baseline profiles:

```powershell
..\..\work\.dotnet\dotnet.exe run --project Net50.Smoke\Net50.Smoke.csproj -c Release -- all
```

When Steam is running and Silksong is installed, validate the real Steamworks transport without a second account:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File net50\scripts\test-steam-loopback.ps1
```

Profiles:

- `lan`: 0ms
- `good50`: 25ms one-way + 3ms jitter
- `jitter50`: 25ms one-way + 8ms jitter
- `lossy50`: 25ms one-way + 5ms jitter + 3% loss

## 3. Real game integration

`Net50.Steam` is wired into Silkbound's runtime lifecycle. The game-side
`Net50Runtime` owns the transport, entity synchronizer, lobby callbacks and
frame tick. The startup probe in section 5 verifies this same production path.

The current runtime:

1. Reuses the Steamworks client initialized by Silkbound.
2. Constructs the transport with the local SteamID.
3. Creates and joins Steam friends-only lobbies.
4. Polls and updates Net50 sessions during the Unity frame update.
5. Forwards snapshots, FSM state/action events, checksums and save revisions.

Do not treat a successful build as proof of NAT traversal or relay behavior. Those require two real Steam clients.

The current experimental entry point is the chat command:

```text
/net50 host
/net50 hostlobby
/net50 join <host SteamID64>
/net50 joinlobby <lobbyId>
/net50 invite
/net50 loopback
/net50 stop
```

Build and deploy preview:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File net50\scripts\test-local.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File net50\scripts\stage-local.ps1
```

Install only while the game is closed and only when the printed paths are correct:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File net50\scripts\stage-local.ps1 -Install
```

## 5. Installed-game Steam probe

Close the game, deploy the latest build, then launch it once with:

```powershell
$env:NET50_LOOPBACK_ON_START='1'
& 'C:\Program Files (x86)\Steam\steamapps\common\Hollow Knight Silksong\Hollow Knight Silksong.exe'
Remove-Item Env:NET50_LOOPBACK_ON_START
```

`BepInEx/LogOutput.log` must contain:

```text
net50 Steam loopback: snapshot=True, fsm=True
net50 startup probe: PASS
```

This proves assembly loading, Steam initialization and the production socket
path on the installed game. It does not prove lobby/NAT behavior or gameplay
synchronization; use section 4 for that.

## 6. Real Steam validation

Use two machines with two authorized Steam accounts and the same game/mod versions. Test:

1. Steam friend invite.
2. Private lobby join.
3. Same room entity spawn and attack.
4. Simultaneous damage.
5. Boss phase transition.
6. Pause/inventory while world continues.
7. Scene transition and rejoin.
8. 30-minute soak.

Record both `LogOutput.log` files and the Net50 trace. A run is not a pass if only one side reaches Ready or if one side reports a stale authority epoch.
