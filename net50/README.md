# net50

`net50` is the engine-independent networking and local-testing layer for the Silkbound 0.3.38 baseline.

## Player releases

The user-facing artifact is `SilkboundNet50-<version>.zip`, built from the
pinned Silkbound 0.3.38 package with the locally compiled SSMP, BossRule and
net50 assemblies overlaid. It includes an installer, uninstaller, source notice,
version manifest and SHA256 checksums.

Build and publish a release from a licensed Silksong installation:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass `
  -File net50\scripts\package-release.ps1 `
  -Version 0.1.0 `
  -RepositoryUrl https://github.com/lyzsj114/silkbound-net50
```

See [`docs/release-and-deploy.md`](docs/release-and-deploy.md) for GitHub setup,
publishing and update workflow.

## Projects

| Project | Purpose |
|---|---|
| `Net50.Core` | Protocol, epochs, stable entity keys, authority rules, interpolation, revisions and checksums |
| `Net50.TestKit` | Deterministic in-memory dual-client harness with latency, jitter and loss controls |
| `Net50.Steam` | SteamNetworkingSockets P2P transport adapter |
| `Net50.Tests` | Fast headless tests for protocol and state invariants |
| `Net50.Smoke` | Reproducible local smoke profiles |

## Build and test

From `silksong-net50/net50`:

```powershell
..\..\work\.dotnet\dotnet.exe test Net50.sln -c Release
..\..\work\.dotnet\dotnet.exe run --project Net50.Smoke\Net50.Smoke.csproj -c Release -- all
```

The local screenshot or game smoke still requires the real Silkbound game build. The network core and tests do not require the game.

Run the complete local automation:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File net50\scripts\test-local.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File net50\scripts\test-steam-loopback.ps1
```

Preview the game deployment, then install only after closing the game:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File net50\scripts\stage-local.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File net50\scripts\stage-local.ps1 -Install
```

## Experimental in-game entry point

After installing the build, open the in-game chat with `Y`:

```text
/net50 host
/net50 hostlobby
/net50 join <host SteamID64>
/net50 joinlobby <lobbyId>
/net50 invite
/net50 loopback
/net50 status
/net50 stop
```

This bypasses the current SSMP menu and starts the net50 Steam Sockets session directly. `hostlobby`, `joinlobby`, and `invite` exercise the Steam lobby lifecycle, `host` and `join` provide the deterministic direct-ID path, and `loopback` validates real SteamNetworkingSockets in one Steam client.

## Current increment

The first increment establishes the shared contract and deterministic test harness:

- Versioned packet header with session, scene, authority and sequence fields.
- Stable entity identity derived from scene, hierarchy and template.
- Host-authoritative enemy HP and duplicate-sequence rejection.
- Reliable FSM state-change, action start payload, and custom OnExit action events, with snapshot fallback.
- Periodic entity checksums with automatic resync requests and host snapshot replay.
- Revision-filtered world events for doors, switches, pickups and persistent state.
- SaveManager compatibility bridge using the existing save encoding and update path.
- Snapshot monotonicity and no-resurrection rule.
- World revision ledger.
- Adaptive interpolation delay and snapshot buffer.
- In-memory host/guest link with latency, jitter and loss.
- Compile-checked SteamNetworkingSockets transport.

The next integration step is to route Silkbound's entity snapshots and FSM events through this contract while preserving its existing gameplay-specific serializers.
