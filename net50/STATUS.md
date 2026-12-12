# Implementation Status

## Done

- Imported Silkbound 0.3.38 as the game baseline on branch `net50`.
- Added an engine-independent `Net50.Core` project.
- Added a deterministic `Net50.TestKit` dual-client harness.
- Added `Net50.Steam` using SteamNetworkingSockets P2P.
- Added a game-side `Net50EntitySynchronizer` bridge and `/net50` debug command.
- Added reliable FSM state-change events and action payload forwarding on top of snapshots.
- Added custom OnExit action hooks and ActionFinished replication.
- Added per-entity/per-FSM event replay and out-of-order filtering.
- Added periodic entity checksums for drift detection.
- Added automatic checksum mismatch notification and host snapshot replay.
- Added idempotent world-event protocol for future Silkbound SaveManager integration.
- Wired SaveManager updates through net50 world events while keeping the existing save logic.
- Added a single-account SteamNetworkingSockets loopback probe.
- Verified real Steamworks loopback with snapshot and FSM packets (`snapshot=True fsm=True`).
- Added Steam lobby host/join/invite entry points for net50 testing.
- Added protocol, authority, snapshot, revision, interpolation and session tests.
- Added a runnable LAN/50ms/jitter/loss smoke runner.
- Added an opt-in in-game startup probe controlled by `NET50_LOOPBACK_ON_START=1`.
- Deployed the latest SSMP and net50 assemblies into the installed game on 2026-12-12.
- Verified the deployed assemblies load through BepInEx and complete a real
  SteamNetworkingSockets loopback probe inside the running game.
- Added a reproducible GitHub release workflow, installer, uninstaller and
  pinned Silkbound 0.3.38 release packaging script.
- Verified the generated release ZIP structure, SHA256 verification and
  install/upgrade behavior against an isolated game directory.

## Verification

```text
dotnet build SSMP.sln -c Release
Solution build OK

dotnet test SSMP.Tests -c Release
Passed: 809, Failed: 0

dotnet test BossRule.Tests -c Release
Passed: 308, Failed: 0

dotnet test Net50.sln -c Release
Passed: 21, Failed: 0

dotnet run --project Net50.Smoke -c Release -- all
lan: host=60 guest=60 PASS
good50: host=60 guest=60 PASS
jitter50: host=60 guest=60 PASS
lossy50: host=60 guest=60 PASS

dotnet run --project Net50.SteamProbe -c Release
steam loopback: snapshot=True fsm=True
```

Deployed in-game startup probe:

```text
[SSMP.Networking.Net50Runtime] net50 Steam loopback: snapshot=True, fsm=True
[SSMP.Networking.Net50Runtime+<>c] net50 startup probe: PASS
```

The deployed `SSMP.dll`, `Net50.Core.dll`, `Net50.Steam.dll`, and
`SSMP.deps.json` matched the Release build by SHA256. The install script created
timestamped backups in the installed `BepInEx/plugins/SSMP` directory.

## Game assembly setup

`SSMP/SSMP/LocalBuildProperties.props` points the build at the installed Silksong 1.1 managed assemblies. `BepInEx.AssemblyPublicizer.MSBuild` exposes the private fields used by Silkbound, and the resulting SSMP build succeeds against the currently installed game.

The remaining integration work is to:

- Run the two-machine Steam gameplay matrix

The network layer builds against the current installed game. Real Steam/NAT and in-game entity behavior still require the two-machine test matrix.

## Installed game

The current build is installed at:

```text
C:\Program Files (x86)\Steam\steamapps\common\Hollow Knight Silksong\BepInEx\plugins\SSMP
```

To redeploy after building:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass `
  -File net50\scripts\stage-local.ps1 -Install
```

To repeat the installed-game Steam socket probe:

```powershell
$env:NET50_LOOPBACK_ON_START = '1'
& 'C:\Program Files (x86)\Steam\steamapps\common\Hollow Knight Silksong\Hollow Knight Silksong.exe'
Remove-Item Env:NET50_LOOPBACK_ON_START
```

Then check `BepInEx/LogOutput.log` for `snapshot=True, fsm=True` and
`startup probe: PASS`. This proves Steamworks initialization, assembly loading,
and the production socket/session path. It does not replace the two-machine
lobby, NAT/SDR, gameplay, reconnect, or long-session checks.
