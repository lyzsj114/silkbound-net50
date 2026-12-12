# Release and deployment

## Why the game plugin is not built on hosted GitHub Actions

The installed Silksong 1.1 build uses game reference assemblies that are not yet
available as a matching public `Silksong.GameLibs` package. Hosted CI therefore
builds and tests the engine-independent `Net50` layer, but cannot produce a
safe final game plugin.

Final releases are built on a licensed developer machine with Silksong 1.1
installed. The build does not copy game assemblies into the release ZIP.

## One-time GitHub setup

```powershell
gh auth login
gh repo create <owner>/silkbound-net50 --public --source . --remote origin
git push -u origin net50
```

Keep the original upstream repository as a separate remote:

```powershell
git remote add upstream https://github.com/Dahshan228/silkbound.git
```

Do not put a personal access token in the repository, scripts, release ZIP, or
commit history. `gh auth login` stores credentials in the operating system.

## Build and test locally

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File net50\scripts\test-local.ps1
```

The build requires `SSMP/SSMP/LocalBuildProperties.props` pointing at a licensed
Silksong installation.

## Create a release ZIP

Choose a net50 version independent from the upstream Silkbound version:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass `
  -File net50\scripts\package-release.ps1 `
  -Version 0.1.0 `
  -RepositoryUrl https://github.com/<owner>/silkbound-net50
```

The package script:

1. Downloads and verifies the pinned Silkbound 0.3.38 baseline.
2. Builds and tests the local SSMP/BossRule/net50 code.
3. Overlays only our built DLLs onto the baseline package.
4. Adds an installer, uninstaller, version information, source notice and
   SHA256 manifest.
5. Writes `artifacts/release/SilkboundNet50-<version>.zip`.

The output is ignored by git. Release binaries belong in GitHub Releases, not
in normal source commits.

## Publish the release

```powershell
powershell -NoProfile -ExecutionPolicy Bypass `
  -File net50\scripts\publish-release.ps1 `
  -Version 0.1.0 `
  -Repository <owner>/silkbound-net50 `
  -Prerelease
```

The release tag is `net50-v0.1.0`. Existing installations can run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass `
  -File install.ps1 `
  -Repository <owner>/silkbound-net50
```

That command downloads the latest release ZIP, backs up saves/plugins and updates
the game in place. Each player must run the same net50 version.

## Updating another machine

For a machine that already has the installer URL:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass `
  -File install.ps1 `
  -Repository <owner>/silkbound-net50
```

The installer preserves:

- player saves
- `BepInEx/config`
- BossRule marks

It backs up the previous `SSMP` and `BossRule` plugins under
`Documents\SilkboundNet50-Backups`.

## Release checklist

1. `test-local.ps1` passes.
2. Game startup log reports `net50 startup probe: PASS`.
3. Two-machine Steam lobby and gameplay matrix passes.
4. No game DLLs, saves, tokens, logs or local paths are in the ZIP.
5. GitHub release is marked prerelease until the two-machine matrix passes.
