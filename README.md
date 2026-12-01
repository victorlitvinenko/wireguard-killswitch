# WireGuard Kill Switch

A Windows 10 and 11 app that enables and disables a persistent outbound kill switch for the official
WireGuard client with a single button.

**[Download latest WireGuardKillSwitch.exe](https://github.com/victorlitvinenko/wireguard-killswitch/releases/latest/download/WireGuardKillSwitch.exe)** ([release page & checksums](https://github.com/victorlitvinenko/wireguard-killswitch/releases/latest))

<img src="docs/screenshot.jpg" alt="WireGuard Kill Switch" width="378" />

- `scripts/WireGuardKillSwitch.ps1` — PowerShell script that configures Windows Defender Firewall.
  It can also be run standalone in 64-bit PowerShell as Administrator.
- `src/WireGuardKillSwitch` — .NET 10 (WinForms) desktop app. The script is embedded in the
  executable and passed to Windows PowerShell over standard input without being written to disk.

## How It Works

- On startup, the app requests administrator privileges (UAC) and checks the current firewall state
  via `Status -AsJson`.
- Active tunnels are detected automatically by looking for connected `WireGuard Tunnel` network
  adapters. If multiple tunnels are active, click the tunnel name to switch between them.
- The VPN endpoint must match the tunnel configuration. If it uses a hostname (for example,
  `vpn.example.com:51820`), the script pins it in the Windows `hosts` file so WireGuard can
  reconnect without external DNS. Using an IP address instead of a configured hostname prevents the
  tunnel from reconnecting after a reboot.
  The app fills in the endpoint automatically (`Discover -UseSystem`) in this order:
  1. from the tunnel configuration;
  2. the endpoint used when protection was last enabled (`HKCU\Software\WireGuardKillSwitch\Endpoints`);
  3. a hostname from the Windows DNS cache currently pointing to the connected server;
  4. the connected server IP from `wg.exe show <tunnel> endpoints`.
- Tunnel configurations (`C:\Program Files\WireGuard\Data\Configurations\<tunnel>.conf.dpapi`) are
  read automatically once a tunnel is selected. Because the official WireGuard client encrypts them
  with DPAPI for the `SYSTEM` account, the script runs a one-time scheduled task as `SYSTEM` that
  returns only the `Endpoint` lines (via `HKLM\SOFTWARE\WireGuardKillSwitch\Discovery`) and deletes
  itself immediately. Tunnel keys are never exposed. Discovered values are cached until the app
  closes. Antivirus software may flag this scheduled task. If a tunnel was installed from a plain
  `.conf` file, it is read directly without a task.
- Before enabling protection, the app validates the endpoint: the port and IP must match the active
  connection, a hostname must resolve to that IP, and if the tunnel config was read, the endpoint
  must match it. If an IP is entered while a matching hostname exists in the DNS cache, the app
  prompts to use the hostname instead.
- **Allow local network** (enabled by default; `-AllowLan` in the script) permits outbound IPv4
  traffic to private and link-local subnets (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`,
  `169.254.0.0/16`) over TCP/UDP and ICMPv4, preserving access to local devices and WSL. Outbound
  DNS ports `53` and `853` (TCP/UDP) outside the tunnel remain blocked so DNS queries cannot leak
  through a local router. The preference is saved in `HKCU\Software\WireGuardKillSwitch\AllowLan`.
- Enabling protection runs `Enable`; disabling protection runs `Rollback`.
- If firewall rules change or enabling was interrupted, the app reports broken protection and offers
  to disable protection to restore the previous firewall settings.

## Building

Requires the .NET 10 SDK. On Windows, install it with:

```powershell
winget install Microsoft.DotNet.SDK.10
```

Publish a self-contained single-file executable:

```powershell
dotnet publish src\WireGuardKillSwitch -c Release
```

Output file: `src\WireGuardKillSwitch\bin\Release\net10.0-windows\win-x64\publish\WireGuardKillSwitch.exe`.

The project can also be built on Linux/WSL (`EnableWindowsTargeting` is enabled), though the
resulting binary runs only on Windows.

### Building from WSL with Windows `dotnet.exe`

If the repository is in the WSL filesystem and the .NET 10 SDK is installed only on Windows, you can
build directly from WSL using Windows `dotnet.exe`:

```bash
"/mnt/c/Program Files/dotnet/dotnet.exe" publish src/WireGuardKillSwitch -c Release --disable-build-servers < /dev/null
```

The `--disable-build-servers` flag and `< /dev/null` redirection prevent background
MSBuild/VBCSCompiler processes from holding WSL interop handles and hanging after the build
finishes. For incremental builds with no dependency changes, you can add `--no-restore`.

## Limitations

- Supports IPv4 VPN server addresses only.
- When **Allow local network** is unchecked, local-network traffic is blocked as well: only the
  tunnel, UDP to the VPN endpoint, and DHCPv4 are allowed. When checked, private IPv4 subnets and
  `169.254.0.0/16` are allowed (excluding DNS ports `53` and `853`), while public IPv4 and all IPv6
  traffic outside the tunnel remain blocked.
- If the VPN server's IP address changes, disable protection, reconnect the tunnel, and enable
  protection again.
