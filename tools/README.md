# BLT Dashboard Tunnel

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
