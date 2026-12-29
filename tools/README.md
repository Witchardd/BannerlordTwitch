# BLT setup and maintenance tools

## Grounded class profile

Before loading a campaign, close BLT Configure and run Windows PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\New-BLTGroundedProfile.ps1
```

This validates and stages Profile 2 without changing the installed profiles. Add
`-Install` to create Profile 2 using Profile 1's current commands, rewards, and
other settings, replacing only classes and powers with the bundled original
definitions. Profile 1 is backed up and left untouched; an existing Profile 2 is
backed up before replacement. Optional `-ConfigDirectory` and
`-YamlDotNetAssemblyPath` arguments support nonstandard installations.

Start the game, choose **Configuration → 2 → Save** before loading the campaign.
BLT remembers the selection on subsequent launches. Characters with custom-only
class IDs need to choose an available original class. Their later class changes
are saved to the campaign, so switching profiles is not a class-change undo.

## Dashboard sign-in

Fresh installs leave public dashboard URLs and viewer Twitch Client ID blank.
Use your own public dashboard address and Twitch application; register the exact
`dashboard.html` URL with Twitch. These settings are separate from authorizing
the streamer's BLT bot. Dashboard purchase buttons require viewer sign-in.

These helpers make the dashboard shareable without hand-running `cloudflared` every stream.

## Quick mode

Quick mode creates a temporary `trycloudflare.com` URL:

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\Start-BLTDashboardTunnel.ps1
```

The script waits for `http://localhost:8087` to come online, starts `cloudflared`, and writes the public link to:

```text
tools\.state\dashboard-public-url.txt
```

## Stable mode

For a stable link, copy:

```text
tools\BLTDashboardTunnel.example.json
```

to:

```text
tools\BLTDashboardTunnel.local.json
```

Then set:

- `mode` to `named`
- either `namedTunnel.token`
- or `namedTunnel.configPath` plus `namedTunnel.tunnelName`
- `namedTunnel.publicUrl` to the public dashboard URL you configured in Cloudflare

After that, run the same start script:

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\Start-BLTDashboardTunnel.ps1
```

## Stop the tunnel

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\Stop-BLTDashboardTunnel.ps1
```

## Building a release

Build `BannerlordTwitch\BannerlordTwitch.sln` in Release with your installed game
directory supplied as `BANNERLORD_GAME_DIR`. Pass `/p:SkipGameDeployment=true` to
prepare binaries without replacing installed game modules. `OutputBuildRoot`
can point to an isolated build directory.

Run the applicable `Test-BLT*.ps1` scripts in Windows PowerShell 5.1 against the
matching Release binaries and record their results. The authorization test is
an explicit live-token check; other targeted suites run offline, with installed
conversion files required by the conversion-specific suites.

`Package-BLTRelease.ps1 -BuildDirectory <build-root>\Release -ValidationReport <report>`
creates a versioned ZIP and SHA-256 checksum. It checks all four module versions,
excludes personal authentication/profile/tunnel data, game assemblies, and debug
symbols, and includes documentation and setup tools. Build outputs, test logs,
staging directories, and local tunnel configuration remain ignored by Git.
