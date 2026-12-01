#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Manages a persistent outbound kill switch for the official WireGuard client.
.EXAMPLE
    .\WireGuardKillSwitch.ps1 Enable -TunnelName 'MyVPN' -Endpoint '203.0.113.10:51820'
.EXAMPLE
    .\WireGuardKillSwitch.ps1 Enable -TunnelName 'MyVPN' -Endpoint 'vpn.example.com:51820'
.EXAMPLE
    .\WireGuardKillSwitch.ps1 Enable -TunnelName 'MyVPN' -Endpoint 'vpn.example.com:51820' -AllowLan
.EXAMPLE
    .\WireGuardKillSwitch.ps1 Status
.EXAMPLE
    .\WireGuardKillSwitch.ps1 Status -AsJson
.EXAMPLE
    .\WireGuardKillSwitch.ps1 Rollback
.EXAMPLE
    .\WireGuardKillSwitch.ps1 Discover -TunnelName 'MyVPN' -UseSystem
.NOTES
    Use 64-bit PowerShell in a local session. Activate the tunnel before Enable.
    A hostname is resolved to IPv4 at Enable and pinned in the Windows hosts
    file until Rollback, so WireGuard can reconnect without external DNS.
    If the server IP changes, run Rollback, reconnect, and run Enable again.
    By default, the outbound policy also blocks local-network connections and
    permits only the tunnel, Windows DHCPv4, and UDP to the VPN server.
    With -AllowLan, outbound IPv4 traffic to private and link-local subnets
    (10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16, 169.254.0.0/16) is allowed
    over TCP/UDP (excluding DNS ports 53 and 853) and ICMPv4.
    If an external allow is scoped to SharedAccess, the script blocks that
    service's outbound traffic while protection is enabled (or restricts it
    to non-DNS LAN traffic when -AllowLan is used).
    The backup is stored under HKLM\SOFTWARE\WireGuardKillSwitch.
    Status -AsJson prints one JSON object with State = Off, On or Broken
    instead of text, and does not fail when the configuration is broken.
    Discover prints one JSON object that helps to find the VPN server as it is
    written in the tunnel configuration: the endpoints the tunnel is connected
    to (wg.exe), host names that point to them in the Windows DNS cache, and the
    Endpoint lines of the configuration when it can be read. The official client
    encrypts configurations with DPAPI for the SYSTEM account, so -UseSystem
    reads them through a one-time scheduled task that runs as SYSTEM, returns
    only the Endpoint lines, and is deleted right away.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet('Enable', 'Status', 'Rollback', 'Discover')]
    [string]$Action,

    [string]$TunnelName,
    [string]$Endpoint,
    [switch]$AllowLan,
    [switch]$AsJson,
    [switch]$UseSystem
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module NetSecurity

$statePath = 'HKLM:\SOFTWARE\WireGuardKillSwitch'
$stateValue = 'BackupV1'
$profileNames = @('Domain', 'Private', 'Public')
$tunnelRule = 'WireGuardKillSwitch-Tunnel'
$endpointRule = 'WireGuardKillSwitch-Endpoint'
$dhcpRule = 'WireGuardKillSwitch-DhcpV4'
$baseAllowRuleNames = @($tunnelRule, $endpointRule, $dhcpRule)
$lanTcpRule = 'WireGuardKillSwitch-LanTcp'
$lanUdpRule = 'WireGuardKillSwitch-LanUdp'
$lanIcmpRule = 'WireGuardKillSwitch-LanIcmpV4'
$lanAllowRuleNames = @($lanTcpRule, $lanUdpRule, $lanIcmpRule)
$sharingBlockRule = 'WireGuardKillSwitch-BlockSharedAccess'
$sharingBlockLanDnsUdpRule = 'WireGuardKillSwitch-BlockSharedAccessLanDnsUdp'
$sharingBlockLanDnsTcpRule = 'WireGuardKillSwitch-BlockSharedAccessLanDnsTcp'
$sharingBlockRuleNames = @($sharingBlockRule, $sharingBlockLanDnsUdpRule, $sharingBlockLanDnsTcpRule)
$ruleNames = $baseAllowRuleNames + $lanAllowRuleNames + $sharingBlockRuleNames
$lanAddresses = @('10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16', '169.254.0.0/16')
$nonLanAddresses = @(
    '0.0.0.0-9.255.255.255'
    '11.0.0.0-126.255.255.255'
    '128.0.0.0-169.253.255.255'
    '169.255.0.0-172.15.255.255'
    '172.32.0.0-192.167.255.255'
    '192.169.0.0-255.255.255.254'
    '::/1'
    '8000::/1'
)
$dnsPorts = @('53', '853')
$lanNonDnsPorts = @('1-52', '54-852', '854-65535')
$hostsPath = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
# Use a one-to-one byte conversion to preserve existing text and its encoding.
$hostsEncoding = [Text.Encoding]::GetEncoding(28591)
$wgPath = Join-Path $env:ProgramFiles 'WireGuard\wg.exe'
$wireGuardConfigDir = Join-Path $env:ProgramFiles 'WireGuard\Data\Configurations'
$discoveryPath = Join-Path $statePath 'Discovery'

# Runs as SYSTEM in a one-time scheduled task. It decrypts one tunnel configuration
# and stores only its Endpoint values in the registry for the calling process.
$systemReaderTemplate = @'
$ErrorActionPreference = 'Stop'
$path = '__PATH__'
$valueName = '__VALUE__'
$key = 'HKLM:\SOFTWARE\WireGuardKillSwitch\Discovery'
try {
    Add-Type -AssemblyName System.Security
    $data = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($path), $null,
        [Security.Cryptography.DataProtectionScope]::CurrentUser)
    try {
        $text = [Text.Encoding]::UTF8.GetString($data)
    } finally {
        [Array]::Clear($data, 0, $data.Length)
    }
    $endpoints = @(foreach ($line in $text -split '\r?\n') {
        if ($line -match '^\s*Endpoint\s*=\s*(\S+)\s*$') { $Matches[1] }
    })
    $text = $null
    $result = 'OK ' + ($endpoints -join ' ')
} catch {
    $result = 'ERROR ' + $_.Exception.Message
}
if (-not (Test-Path -LiteralPath $key)) { New-Item -Path $key -Force | Out-Null }
New-ItemProperty -LiteralPath $key -Name $valueName -Value $result -PropertyType String -Force | Out-Null
'@

function Get-LocalRules {
    Get-NetFirewallRule -PolicyStore PersistentStore -Direction Outbound
}

function Get-EffectiveAllows {
    Get-NetFirewallRule -PolicyStore ActiveStore -Direction Outbound -Enabled True -Action Allow
}

function Test-SharingAllow($rule) {
    $service = Get-NetFirewallServiceFilter -AssociatedNetFirewallRule $rule
    if ($service.Service -ne 'SharedAccess') { return $false }
    $security = Get-NetFirewallSecurityFilter -AssociatedNetFirewallRule $rule
    return [string]$security.OverrideBlockRules -in @('False', 'NotConfigured', '0')
}

function Get-IpPrefixRange([Net.IPAddress]$address, [int]$prefixLength) {
    $bytes = $address.GetAddressBytes()
    $start = New-Object byte[] $bytes.Length
    $end = New-Object byte[] $bytes.Length
    for ($i = 0; $i -lt $bytes.Length; $i++) {
        $bits = [Math]::Max(0, [Math]::Min(8, $prefixLength - ($i * 8)))
        if ($bits -eq 8) {
            $mask = [byte]255
        } elseif ($bits -eq 0) {
            $mask = [byte]0
        } else {
            $mask = [byte](256 - [Math]::Pow(2, 8 - $bits))
        }
        $invMask = [byte](255 - $mask)
        $start[$i] = [byte]($bytes[$i] -band $mask)
        $end[$i] = [byte]($start[$i] -bor $invMask)
    }
    ([Net.IPAddress]::new($start)).ToString() + '-' + ([Net.IPAddress]::new($end)).ToString()
}

function Get-IpMaskRange([Net.IPAddress]$address, [Net.IPAddress]$maskAddress) {
    $bytes = $address.GetAddressBytes()
    $maskBytes = $maskAddress.GetAddressBytes()
    if ($bytes.Length -ne $maskBytes.Length) { return $null }
    $start = New-Object byte[] $bytes.Length
    $end = New-Object byte[] $bytes.Length
    for ($i = 0; $i -lt $bytes.Length; $i++) {
        $start[$i] = [byte]($bytes[$i] -band $maskBytes[$i])
        $end[$i] = [byte]($start[$i] -bor (255 - $maskBytes[$i]))
    }
    ([Net.IPAddress]::new($start)).ToString() + '-' + ([Net.IPAddress]::new($end)).ToString()
}

function Format-FirewallAddresses([object[]]$addresses) {
    $normalized = @(foreach ($raw in $addresses) {
        $item = ([string]$raw).Trim()
        if ([string]::IsNullOrEmpty($item)) { continue }
        if ($item -eq 'Any') { 'Any'; continue }
        if ($item -match '^([^/\-]+)-([^/\-]+)$') {
            $first = $null
            $second = $null
            if ([Net.IPAddress]::TryParse($Matches[1], [ref]$first) -and
                [Net.IPAddress]::TryParse($Matches[2], [ref]$second)) {
                "$($first.ToString())-$($second.ToString())"
                continue
            }
        }
        if ($item -match '^([^/]+)/([^/]+)$') {
            $ip = $null
            if ([Net.IPAddress]::TryParse($Matches[1], [ref]$ip)) {
                $suffix = $Matches[2]
                $maxPrefix = if ($ip.AddressFamily -eq 'InterNetwork') { 32 } else { 128 }
                if ($suffix -match '^\d+$') {
                    $prefix = [int]$suffix
                    if ($prefix -ge 0 -and $prefix -le $maxPrefix) {
                        Get-IpPrefixRange $ip $prefix
                        continue
                    }
                } else {
                    $maskIp = $null
                    if ([Net.IPAddress]::TryParse($suffix, [ref]$maskIp)) {
                        $range = Get-IpMaskRange $ip $maskIp
                        if ($range) { $range; continue }
                    }
                }
            }
        }
        $single = $null
        if ([Net.IPAddress]::TryParse($item, [ref]$single)) {
            "$($single.ToString())-$($single.ToString())"
            continue
        }
        $item
    })
    if ($normalized.Count -eq 0) { return 'Any' }
    ($normalized | Sort-Object -Unique) -join ','
}

function Format-FirewallProtocol([object]$protocol) {
    switch ([string]$protocol) {
        '1'   { 'ICMPv4' }
        '6'   { 'TCP' }
        '17'  { 'UDP' }
        '58'  { 'ICMPv6' }
        '256' { 'Any' }
        ''    { 'Any' }
        default { [string]$protocol }
    }
}

function Format-FirewallPorts([object[]]$ports) {
    $items = @(foreach ($raw in $ports) {
        $item = ([string]$raw).Trim()
        if (-not [string]::IsNullOrEmpty($item)) { $item }
    })
    if ($items.Count -eq 0) { return 'Any' }
    ($items | Sort-Object -Unique) -join ','
}

function Test-BlockRule($activeBlocks, [string]$name, [string]$serviceName, [object[]]$expectedRemoteAddresses, [string]$expectedProtocol, [object[]]$expectedRemotePorts) {
    $rules = @($activeBlocks | Where-Object {
        $_.Name -eq $name -and $_.Profile -eq 'Any' -and $_.PolicyStoreSourceType -eq 'Local'
    })
    if ($rules.Count -ne 1) { return $false }

    $rule = $rules[0]
    $service = Get-NetFirewallServiceFilter -AssociatedNetFirewallRule $rule
    $application = Get-NetFirewallApplicationFilter -AssociatedNetFirewallRule $rule
    $interface = Get-NetFirewallInterfaceFilter -AssociatedNetFirewallRule $rule
    $interfaceType = Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $rule
    $addresses = Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $rule
    $ports = Get-NetFirewallPortFilter -AssociatedNetFirewallRule $rule
    return ($service.Service -eq $serviceName -and $application.Program -eq 'Any' -and
        $application.Package -in @('Any', '', $null) -and ($interface.InterfaceAlias -join ',') -eq 'Any' -and
        ($interfaceType.InterfaceType -join ',') -eq 'Any' -and
        (Format-FirewallAddresses @($addresses.LocalAddress)) -eq 'Any' -and
        (Format-FirewallAddresses @($addresses.RemoteAddress)) -eq (Format-FirewallAddresses $expectedRemoteAddresses) -and
        (Format-FirewallProtocol $ports.Protocol) -eq $expectedProtocol -and
        (Format-FirewallPorts @($ports.LocalPort)) -eq 'Any' -and
        (Format-FirewallPorts @($ports.RemotePort)) -eq (Format-FirewallPorts $expectedRemotePorts))
}

function Test-SharingBlock([bool]$allowLan) {
    $activeBlocks = @(Get-NetFirewallRule -PolicyStore ActiveStore -Direction Outbound -Enabled True -Action Block)
    if ($allowLan) {
        return (Test-BlockRule $activeBlocks $sharingBlockRule 'SharedAccess' $nonLanAddresses 'Any' @('Any')) -and
            (Test-BlockRule $activeBlocks $sharingBlockLanDnsUdpRule 'SharedAccess' $lanAddresses 'UDP' $dnsPorts) -and
            (Test-BlockRule $activeBlocks $sharingBlockLanDnsTcpRule 'SharedAccess' $lanAddresses 'TCP' $dnsPorts)
    }
    return Test-BlockRule $activeBlocks $sharingBlockRule 'SharedAccess' @('Any') 'Any' @('Any')
}

function Read-Backup {
    if (Test-Path -LiteralPath $statePath) {
        $key = Get-Item -LiteralPath $statePath
        $json = $key.GetValue($stateValue)
        if ($null -ne $json) { ConvertFrom-Json -InputObject $json }
    }
}

function Save-Backup($backup) {
    if (-not (Test-Path -LiteralPath $statePath)) {
        New-Item -Path $statePath -Force | Out-Null
    }
    $json = ConvertTo-Json -InputObject $backup -Depth 5 -Compress
    New-ItemProperty -LiteralPath $statePath -Name $stateValue -Value $json -PropertyType String -Force | Out-Null
}

function Test-TunnelAdapter([string]$name) {
    $adapters = @(Get-NetAdapter | Where-Object {
        $_.Name -eq $name -and $_.InterfaceDescription -match '^WireGuard Tunnel( #\d+)?$' -and $_.Status -eq 'Up'
    })
    $adapters.Count -eq 1
}

function Resolve-EndpointIPv4([string]$hostname, [string[]]$preferred) {
    try {
        $addresses = [Net.Dns]::GetHostAddresses($hostname)
    } catch {
        throw "Could not resolve '$hostname' before enabling protection: $($_.Exception.Message)"
    }
    $candidates = @(foreach ($address in $addresses) {
        if ($address.AddressFamily -eq 'InterNetwork' -and $address -ne [Net.IPAddress]::Any) {
            $address.ToString()
        }
    })
    if ($candidates.Count -eq 0) {
        throw "No usable IPv4 address was found for '$hostname'."
    }
    # With several addresses, keep the one the tunnel is connected to right now.
    foreach ($candidate in $candidates) {
        if ($candidate -in $preferred) { return $candidate }
    }
    return $candidates[0]
}

function Get-ConnectedEndpoints([string]$name) {
    if (-not (Test-Path -LiteralPath $wgPath)) { return }
    # Native stderr must not become a terminating error here.
    $ErrorActionPreference = 'Continue'
    $lines = @(& $wgPath show $name endpoints 2>$null)
    if ($LASTEXITCODE -ne 0) { return }
    foreach ($line in $lines) {
        $parts = @(([string]$line).Trim() -split '\t')
        if ($parts.Count -eq 2 -and $parts[1] -ne '(none)') { $parts[1] }
    }
}

function Get-CachedNames([string]$ip) {
    try {
        @(Get-DnsClientCache | Where-Object { [string]$_.Data -eq $ip -and $_.Entry -and $_.Entry -ne $ip } |
            ForEach-Object { ([string]$_.Entry).ToLowerInvariant() } | Select-Object -Unique)
    } catch {
        @()
    }
}

function Get-ConfigEndpoints([string]$text) {
    foreach ($line in $text -split '\r?\n') {
        if ($line -match '^\s*Endpoint\s*=\s*(\S+)\s*$') { $Matches[1] }
    }
}

function Get-TunnelConfigPath([string]$name) {
    $key = "HKLM:\SYSTEM\CurrentControlSet\Services\WireGuardTunnel`$$name"
    if (-not (Test-Path -LiteralPath $key)) { return $null }
    $imagePath = [string](Get-Item -LiteralPath $key).GetValue('ImagePath')
    if ($imagePath -match '/tunnelservice\s+"([^"]+)"') { return $Matches[1] }
    if ($imagePath -match '/tunnelservice\s+(\S+)') { return $Matches[1] }
    return $null
}

function Read-ConfigEndpointsAsSystem([string]$path) {
    $id = [guid]::NewGuid().ToString('N')
    $taskName = "WireGuardKillSwitch-Discover-$id"
    $payload = $systemReaderTemplate.Replace('__PATH__', $path.Replace("'", "''")).Replace('__VALUE__', $id)
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($payload))
    $powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $taskAction = New-ScheduledTaskAction -Execute $powershell -Argument "-NoLogo -NoProfile -NonInteractive -EncodedCommand $encoded"
    $principal = New-ScheduledTaskPrincipal -UserId 'S-1-5-18' -LogonType ServiceAccount -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 1)
    $result = $null
    try {
        Register-ScheduledTask -TaskName $taskName -TaskPath '\' -Action $taskAction -Principal $principal -Settings $settings -Force | Out-Null
        Start-ScheduledTask -TaskName $taskName -TaskPath '\'
        $deadline = [DateTime]::UtcNow.AddSeconds(30)
        while ($null -eq $result -and [DateTime]::UtcNow -lt $deadline) {
            Start-Sleep -Milliseconds 250
            if (Test-Path -LiteralPath $discoveryPath) {
                $result = (Get-Item -LiteralPath $discoveryPath).GetValue($id)
            }
        }
    } finally {
        Unregister-ScheduledTask -TaskName $taskName -TaskPath '\' -Confirm:$false -ErrorAction SilentlyContinue
        if (Test-Path -LiteralPath $discoveryPath) {
            Remove-ItemProperty -LiteralPath $discoveryPath -Name $id -ErrorAction SilentlyContinue
            if (@((Get-Item -LiteralPath $discoveryPath).GetValueNames()).Count -eq 0) {
                Remove-Item -LiteralPath $discoveryPath -ErrorAction SilentlyContinue
            }
        }
    }
    if ($null -eq $result) { throw 'The SYSTEM task did not return a result within 30 seconds.' }
    if ($result.StartsWith('ERROR ')) { throw "Could not decrypt the tunnel configuration: $($result.Substring(6))" }
    @($result.Substring(3).Split([char[]]@(' '), [StringSplitOptions]::RemoveEmptyEntries))
}

function Invoke-Discover([string]$name, [bool]$useSystem) {
    if ($name -notmatch '^[A-Za-z0-9_=+.-]{1,32}$') {
        throw 'Provide the exact name of a WireGuard tunnel with -TunnelName.'
    }
    $connected = @(Get-ConnectedEndpoints $name)
    $cachedNames = @(@(foreach ($item in $connected) {
        if ($item -match '^(?<ip>[0-9.]+):[0-9]+$') { Get-CachedNames $Matches.ip }
    }) | Select-Object -Unique)

    $configPath = Get-TunnelConfigPath $name
    $encrypted = [bool]($configPath -and $configPath.EndsWith('.conf.dpapi', [StringComparison]::OrdinalIgnoreCase))
    $configEndpoints = $null
    $configSource = $null
    $configError = $null
    if ($configPath) {
        try {
            if ($configPath.EndsWith('.conf', [StringComparison]::OrdinalIgnoreCase)) {
                # A tunnel installed from a plain .conf file: no decryption needed.
                $configEndpoints = [string[]]@(Get-ConfigEndpoints ([IO.File]::ReadAllText($configPath)))
                $configSource = 'File'
            } elseif ($encrypted -and $useSystem) {
                $fullPath = [IO.Path]::GetFullPath($configPath)
                $allowedDir = [IO.Path]::GetFullPath($wireGuardConfigDir).TrimEnd('\') + '\'
                if (-not $fullPath.StartsWith($allowedDir, [StringComparison]::OrdinalIgnoreCase)) {
                    throw "Unexpected tunnel configuration path: $configPath"
                }
                $configEndpoints = [string[]]@(Read-ConfigEndpointsAsSystem $fullPath)
                $configSource = 'System'
            }
        } catch {
            $configEndpoints = $null
            $configSource = $null
            $configError = $_.Exception.Message
        }
    }

    $result = [pscustomobject][ordered]@{
        TunnelName         = $name
        ConnectedEndpoints = [string[]]$connected
        CachedNames        = [string[]]$cachedNames
        ConfigPath         = $configPath
        ConfigEncrypted    = $encrypted
        ConfigEndpoints    = $configEndpoints
        ConfigSource       = $configSource
        ConfigError        = $configError
    }
    Write-Output (ConvertTo-Json -InputObject $result -Depth 3 -Compress)
}

function Read-HostsText {
    $stream = [IO.File]::Open($hostsPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        $buffer = New-Object byte[] $stream.Length
        $offset = 0
        while ($offset -lt $buffer.Length) {
            $read = $stream.Read($buffer, $offset, $buffer.Length - $offset)
            if ($read -le 0) { break }
            $offset += $read
        }
    } finally {
        $stream.Dispose()
    }
    $text = $hostsEncoding.GetString($buffer, 0, $offset)
    if ($text.IndexOf([char]0) -ge 0) {
        throw 'The Windows hosts file uses an unsupported encoding.'
    }
    return $text
}

function Get-HostsAddresses([string]$text, [string]$hostname) {
    $utf8Bom = $hostsEncoding.GetString([byte[]]@(239, 187, 191))
    if ($text.StartsWith($utf8Bom, [StringComparison]::Ordinal)) { $text = $text.Substring(3) }
    foreach ($line in $text -split '\r\n|\n|\r') {
        $fields = @(($line -split '#', 2)[0].Trim() -split '\s+')
        if ($fields.Count -gt 1 -and $hostname -in $fields[1..($fields.Count - 1)]) {
            $fields[0]
        }
    }
}

function Set-HostsText([string]$previous, [string]$updated) {
    $bytes = $hostsEncoding.GetBytes($updated)
    $temp = Join-Path ([IO.Path]::GetDirectoryName($hostsPath)) ('wgks-' + [guid]::NewGuid().ToString('N') + '.tmp')
    try {
        [IO.File]::WriteAllBytes($temp, $bytes)
        if (-not [string]::Equals((Read-HostsText), $previous, [StringComparison]::Ordinal)) {
            throw 'The Windows hosts file changed during the operation. Try again.'
        }

        # Пробуем атомарную замену; если файл временно занят (Dnscache / антивирус), повторяем.
        $replaced = $false
        for ($attempt = 0; $attempt -lt 5; $attempt++) {
            try {
                [IO.File]::Replace($temp, $hostsPath, [NullString]::Value)
                $replaced = $true
                break
            } catch [IO.IOException] {
                Start-Sleep -Milliseconds 200
            }
        }

        if (-not $replaced) {
            # Dnscache часто держит hosts открытым с FILE_SHARE_READ | FILE_SHARE_WRITE (без DELETE),
            # поэтому Replace не срабатывает, а перезапись на месте через FileStream проходит.
            if (-not [string]::Equals((Read-HostsText), $previous, [StringComparison]::Ordinal)) {
                throw 'The Windows hosts file changed during the operation. Try again.'
            }
            for ($attempt = 0; $attempt -lt 5; $attempt++) {
                try {
                    $stream = [IO.File]::Open($hostsPath, [IO.FileMode]::Open, [IO.FileAccess]::Write, [IO.FileShare]::ReadWrite)
                    try {
                        $stream.SetLength(0)
                        $stream.Write($bytes, 0, $bytes.Length)
                        $stream.Flush($true)
                    } finally {
                        $stream.Dispose()
                    }
                    $replaced = $true
                    break
                } catch [IO.IOException] {
                    if ($attempt -eq 4) { throw }
                    Start-Sleep -Milliseconds 200
                }
            }
        }
    } finally {
        if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
    }
}

function Get-PolicyProblems($backup) {
    if ($backup.PSObject.Properties['EndpointHost'] -and $backup.EndpointHost) {
        $addresses = @(Get-HostsAddresses (Read-HostsText) $backup.EndpointHost | Select-Object -Unique)
        if ($addresses.Count -ne 1 -or $addresses[0] -ne $backup.EndpointIP) {
            "The Windows hosts file no longer pins $($backup.EndpointHost) to $($backup.EndpointIP)."
        }
    }
    foreach ($profile in Get-NetFirewallProfile -PolicyStore ActiveStore) {
        if ($profile.Enabled -ne 'True' -or $profile.DefaultOutboundAction -ne 'Block') {
            "Profile $($profile.Name) does not have an active outbound default block."
        }
    }

    $allowLan = [bool]($backup.PSObject.Properties['AllowLan'] -and $backup.AllowLan)
    $expectedAllowRules = @($baseAllowRuleNames)
    if ($allowLan) {
        $expectedAllowRules += $lanAllowRuleNames
    }

    $effective = @(Get-EffectiveAllows)
    $sharingBlocked = $false
    if ($backup.PSObject.Properties['BlockSharedAccess'] -and $backup.BlockSharedAccess) {
        $sharingBlocked = Test-SharingBlock $allowLan
        if (-not $sharingBlocked) { 'The expected outbound SharedAccess block is missing or has changed.' }
    }
    foreach ($rule in $effective | Where-Object { $_.Name -notin $expectedAllowRules }) {
        if (-not ($sharingBlocked -and (Test-SharingAllow $rule))) {
            "Unexpected outbound allow: $($rule.DisplayName) [$($rule.Name)]"
        }
    }
    $expectedLanAddresses = Format-FirewallAddresses $lanAddresses
    $expectedLanPorts = Format-FirewallPorts $lanNonDnsPorts
    $expectedEndpointAddress = Format-FirewallAddresses @($backup.EndpointIP)
    foreach ($name in $expectedAllowRules) {
        $matchingRules = @($effective | Where-Object { $_.Name -eq $name })
        if ($matchingRules.Count -ne 1) {
            "Expected outbound allow is missing or duplicated: $name"
            continue
        }
        $rule = $matchingRules[0]
        $interface = Get-NetFirewallInterfaceFilter -AssociatedNetFirewallRule $rule
        $address = Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $rule
        $ports = Get-NetFirewallPortFilter -AssociatedNetFirewallRule $rule
        $service = Get-NetFirewallServiceFilter -AssociatedNetFirewallRule $rule
        $actual = @(
            $rule.Profile
            $interface.InterfaceAlias -join ','
            (Format-FirewallAddresses @($address.RemoteAddress))
            (Format-FirewallProtocol $ports.Protocol)
            (Format-FirewallPorts @($ports.LocalPort))
            (Format-FirewallPorts @($ports.RemotePort))
            $service.Service
        ) -join '|'
        $expected = switch ($name) {
            $tunnelRule   { "Any|$($backup.TunnelName)|Any|Any|Any|Any|Any" }
            $endpointRule { "Any|Any|$expectedEndpointAddress|UDP|Any|$($backup.EndpointPort)|Any" }
            $dhcpRule     { 'Any|Any|Any|UDP|68|67|Dhcp' }
            $lanTcpRule   { "Any|Any|$expectedLanAddresses|TCP|Any|$expectedLanPorts|Any" }
            $lanUdpRule   { "Any|Any|$expectedLanAddresses|UDP|Any|$expectedLanPorts|Any" }
            $lanIcmpRule  { "Any|Any|$expectedLanAddresses|ICMPv4|Any|Any|Any" }
        }
        if ($actual -ne $expected) {
            "Outbound allow differs from the saved settings: $name"
        }
    }
}

function Undo-Protection($backup) {
    foreach ($profile in $backup.Profiles) {
        Set-NetFirewallProfile -PolicyStore PersistentStore -Name $profile.Name -DefaultOutboundAction $profile.DefaultOutboundAction
    }
    $localRules = @(Get-LocalRules)
    foreach ($rule in $localRules | Where-Object { $_.Name -in $backup.DisabledRules -and $_.Enabled -ne 'True' }) {
        Set-NetFirewallRule -InputObject $rule -Enabled True
    }
    foreach ($rule in $localRules | Where-Object { $_.Name -in $ruleNames }) {
        Remove-NetFirewallRule -InputObject $rule
    }
    if ($backup.PSObject.Properties['HostsEntry'] -and $backup.HostsEntry) {
        $entry = $backup.HostsEntry
        $text = Read-HostsText
        $index = $text.IndexOf($entry, [StringComparison]::Ordinal)
        if ($index -ge 0) {
            Set-HostsText $text ($text.Remove($index, $entry.Length))
            Clear-DnsClientCache
        } elseif ($text.Contains($entry.Substring($entry.IndexOf('#')).Trim())) {
            throw 'The managed hosts entry was edited. Firewall settings were restored. Remove the marked hosts entry, then run Rollback again.'
        }
    }
    Remove-ItemProperty -LiteralPath $statePath -Name $stateValue
}

function Get-BackupText($backup, [string]$name) {
    if ($backup.PSObject.Properties[$name] -and $backup.$name) { [string]$backup.$name } else { $null }
}

if (-not [Environment]::Is64BitProcess) {
    throw 'Run this script in 64-bit PowerShell.'
}
if ($PSBoundParameters.ContainsKey('TunnelName') -and $Action -notin @('Enable', 'Discover')) {
    throw 'TunnelName is only used with Enable and Discover.'
}
if ($PSBoundParameters.ContainsKey('Endpoint') -and $Action -ne 'Enable') {
    throw 'Endpoint is only used with Enable.'
}
if ($AllowLan -and $Action -ne 'Enable') {
    throw 'AllowLan is only used with Enable.'
}
if ($AsJson -and $Action -ne 'Status') {
    throw 'AsJson is only used with Status.'
}
if ($UseSystem -and $Action -ne 'Discover') {
    throw 'UseSystem is only used with Discover.'
}

# Discover does not change the firewall, so it does not wait for the lock.
if ($Action -eq 'Discover') {
    Invoke-Discover $TunnelName $UseSystem.IsPresent
    return
}

$mutex = [Threading.Mutex]::new($false, 'Global\WireGuardKillSwitch-PowerShell')
$locked = $false
try {
    try {
        $locked = $mutex.WaitOne(0)
    } catch [Threading.AbandonedMutexException] {
        $locked = $true
    }
    if (-not $locked) { throw 'Another WireGuardKillSwitch command is running.' }

    $backup = Read-Backup
    if ($null -ne $backup -and $backup.Version -ne 1) {
        throw 'Unknown rollback data version.'
    }
    if ($null -eq $backup -and @(Get-LocalRules | Where-Object { $_.Name -in $ruleNames }).Count -gt 0) {
        throw 'Kill switch rules exist, but the rollback data is missing.'
    }

    switch ($Action) {
        'Status' {
            if ($AsJson) {
                $result = [ordered]@{
                    State             = 'Off'
                    Phase             = $null
                    TunnelName        = $null
                    TunnelUp          = $false
                    EndpointIP        = $null
                    EndpointPort      = $null
                    EndpointHost      = $null
                    AllowLan          = $false
                    BlockSharedAccess = $false
                    Problems          = @()
                }
                if ($null -ne $backup) {
                    $problems = @(Get-PolicyProblems $backup)
                    if ($backup.Phase -ne 'Enabled') {
                        $problems = @("Enable did not finish (phase: $($backup.Phase)).") + $problems
                    }
                    $result.State = if ($problems.Count -gt 0) { 'Broken' } else { 'On' }
                    $result.Phase = [string]$backup.Phase
                    $result.TunnelName = Get-BackupText $backup 'TunnelName'
                    if ($result.TunnelName) { $result.TunnelUp = [bool](Test-TunnelAdapter $result.TunnelName) }
                    $result.EndpointIP = Get-BackupText $backup 'EndpointIP'
                    if ($backup.PSObject.Properties['EndpointPort']) { $result.EndpointPort = [int]$backup.EndpointPort }
                    $result.EndpointHost = Get-BackupText $backup 'EndpointHost'
                    $result.AllowLan = [bool]($backup.PSObject.Properties['AllowLan'] -and $backup.AllowLan)
                    $result.BlockSharedAccess = [bool]($backup.PSObject.Properties['BlockSharedAccess'] -and $backup.BlockSharedAccess)
                    $result.Problems = [string[]]$problems
                }
                Write-Output (ConvertTo-Json -InputObject ([pscustomobject]$result) -Depth 3 -Compress)
                break
            }
            if ($null -eq $backup) {
                Write-Output 'Kill switch: OFF (no saved configuration).'
                break
            }
            $problems = @(Get-PolicyProblems $backup)
            if ($backup.Phase -ne 'Enabled' -or $problems.Count -gt 0) {
                foreach ($problem in $problems) { Write-Warning $problem }
                throw 'Kill switch: configuration incomplete or changed. Run Rollback before enabling again.'
            }
            $tunnelActive = Test-TunnelAdapter $backup.TunnelName
            $allowLanEnabled = [bool]($backup.PSObject.Properties['AllowLan'] -and $backup.AllowLan)
            Write-Output 'Kill switch: ON (firewall policy check passed).'
            Write-Output "WireGuard adapter: $($backup.TunnelName). Up: $tunnelActive."
            Write-Output "Allowed VPN endpoint: $($backup.EndpointIP):$($backup.EndpointPort)/UDP."
            if ($backup.PSObject.Properties['EndpointHost'] -and $backup.EndpointHost) {
                Write-Output "Pinned hostname: $($backup.EndpointHost)."
            }
            if ($allowLanEnabled) {
                Write-Output 'Local network (LAN): allowed (DNS ports 53 and 853 remain blocked outside the tunnel).'
            } else {
                Write-Output 'Local network (LAN): blocked.'
            }
            if ($backup.PSObject.Properties['BlockSharedAccess'] -and $backup.BlockSharedAccess) {
                if ($allowLanEnabled) {
                    Write-Output 'Windows Internet Connection Sharing outbound traffic: restricted to LAN (non-DNS).'
                } else {
                    Write-Output 'Windows Internet Connection Sharing outbound traffic: blocked.'
                }
            }
        }
        'Rollback' {
            if ($null -eq $backup) {
                Write-Output 'No saved changes to roll back.'
                break
            }
            Undo-Protection $backup
            Write-Output 'Rollback complete. The previous outbound firewall settings were restored.'
        }
        'Enable' {
            if ($null -ne $backup) {
                throw 'A saved configuration already exists. Run Status or Rollback.'
            }
            if ([string]::IsNullOrWhiteSpace($TunnelName) -or $TunnelName -match '[*?\[\]|]') {
                throw 'Provide the exact name of the active tunnel with -TunnelName.'
            }
            if ($Endpoint -notmatch '^(?<server>[A-Za-z0-9.-]+):(?<port>[0-9]{1,5})$') {
                throw 'Use -Endpoint with an IPv4 address or DNS hostname, followed by :port.'
            }
            $server = $Matches.server
            $port = [int]$Matches.port
            if ($port -lt 1 -or $port -gt 65535) { throw 'Invalid UDP port.' }
            $hostname = ''
            if ($server -match '^[0-9.]+$') {
                $ip = $null
                if (-not [Net.IPAddress]::TryParse($server, [ref]$ip) -or $ip.ToString() -ne $server -or
                    $ip.AddressFamily -ne 'InterNetwork' -or $ip -eq [Net.IPAddress]::Any) {
                    throw 'Invalid IPv4 address.'
                }
                $ipText = $server
            } else {
                if ($server.Length -gt 253 -or $server -notmatch '^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z](?:[a-z0-9-]{0,61}[a-z0-9])?$') {
                    throw 'Use a fully qualified DNS hostname, such as vpn.example.com.'
                }
                $hostname = $server.ToLowerInvariant()
            }
            if (-not (Test-TunnelAdapter $TunnelName)) {
                throw "Activate the '$TunnelName' tunnel in the official WireGuard client first."
            }
            $effectiveProfiles = @(Get-NetFirewallProfile -PolicyStore ActiveStore)
            if (@($effectiveProfiles | Where-Object { $_.Enabled -ne 'True' -or $_.AllowLocalFirewallRules -eq 'False' }).Count -gt 0) {
                throw 'All three firewall profiles must be enabled and accept local rules.'
            }
            $allowsToDisable = @(Get-LocalRules | Where-Object { $_.Enabled -eq 'True' -and $_.Action -eq 'Allow' })
            $savedRuleNames = @($allowsToDisable | ForEach-Object { [string]$_.Name })
            $externalAllows = @(Get-EffectiveAllows | Where-Object {
                $_.PolicyStoreSourceType -ne 'Local' -or $_.Name -notin $savedRuleNames
            })
            $blockSharing = $false
            $unhandledAllows = @(foreach ($rule in $externalAllows) {
                if (Test-SharingAllow $rule) { $blockSharing = $true } else { $rule }
            })
            if ($unhandledAllows.Count -gt 0) {
                foreach ($rule in $unhandledAllows) {
                    $service = Get-NetFirewallServiceFilter -AssociatedNetFirewallRule $rule
                    Write-Warning "Outbound allow outside the local store: $($rule.DisplayName) [$($rule.Name)]; service=$($service.Service); source=$($rule.PolicyStoreSourceType)"
                }
                throw 'The effective firewall policy has outbound allows this script cannot disable.'
            }
            $hostsEntry = ''
            if ($hostname) {
                $connectedIps = @(Get-ConnectedEndpoints $TunnelName | ForEach-Object { $_ -replace ':[0-9]+$', '' })
                $ipText = Resolve-EndpointIPv4 $hostname $connectedIps
                $previousHosts = Read-HostsText
                $addresses = @(Get-HostsAddresses $previousHosts $hostname | Select-Object -Unique)
                if ($addresses.Count -eq 0) {
                    $marker = '# WireGuardKillSwitch ' + [guid]::NewGuid().ToString('N')
                    $eol = [string][char]13 + [char]10
                    $hostsEntry = $eol + "$ipText $hostname $marker" + $eol
                } elseif ($addresses.Count -ne 1 -or $addresses[0] -ne $ipText) {
                    throw "The Windows hosts file already has conflicting entries for '$hostname'."
                }
            }
            $backup = [pscustomobject][ordered]@{
                Version       = 1
                Phase         = 'Applying'
                TunnelName    = $TunnelName
                EndpointIP    = $ipText
                EndpointPort  = $port
                EndpointHost  = $hostname
                HostsEntry    = $hostsEntry
                AllowLan      = $AllowLan.IsPresent
                BlockSharedAccess = $blockSharing
                Profiles      = @(Get-NetFirewallProfile -PolicyStore PersistentStore | ForEach-Object {
                    @{ Name = [string]$_.Name; DefaultOutboundAction = [string]$_.DefaultOutboundAction }
                })
                DisabledRules = $savedRuleNames
            }
            Save-Backup $backup
            try {
                if ($hostsEntry) {
                    Set-HostsText $previousHosts ($previousHosts + $hostsEntry)
                    Clear-DnsClientCache
                }
                $common = @{
                    PolicyStore = 'PersistentStore'
                    Profile     = 'Any'
                    Direction   = 'Outbound'
                    Action      = 'Allow'
                    Enabled     = 'True'
                }
                New-NetFirewallRule @common -Name $tunnelRule -DisplayName 'WireGuard kill switch - tunnel' -InterfaceAlias $TunnelName | Out-Null
                New-NetFirewallRule @common -Name $endpointRule -DisplayName 'WireGuard kill switch - VPN endpoint' -Protocol UDP -RemoteAddress $ipText -RemotePort $port | Out-Null
                New-NetFirewallRule @common -Name $dhcpRule -DisplayName 'WireGuard kill switch - Windows DHCPv4' -Protocol UDP -LocalPort 68 -RemotePort 67 -Service Dhcp | Out-Null
                if ($AllowLan) {
                    New-NetFirewallRule @common -Name $lanTcpRule -DisplayName 'WireGuard kill switch - LAN (TCP, no DNS)' -Protocol TCP -RemoteAddress $lanAddresses -RemotePort $lanNonDnsPorts | Out-Null
                    New-NetFirewallRule @common -Name $lanUdpRule -DisplayName 'WireGuard kill switch - LAN (UDP, no DNS)' -Protocol UDP -RemoteAddress $lanAddresses -RemotePort $lanNonDnsPorts | Out-Null
                    New-NetFirewallRule @common -Name $lanIcmpRule -DisplayName 'WireGuard kill switch - LAN (ICMPv4)' -Protocol ICMPv4 -RemoteAddress $lanAddresses | Out-Null
                }
                if ($blockSharing) {
                    $blockCommon = @{
                        PolicyStore = 'PersistentStore'
                        Profile     = 'Any'
                        Direction   = 'Outbound'
                        Action      = 'Block'
                        Enabled     = 'True'
                        Service     = 'SharedAccess'
                    }
                    if ($AllowLan) {
                        New-NetFirewallRule @blockCommon -Name $sharingBlockRule -DisplayName 'WireGuard kill switch - block Internet Connection Sharing (non-LAN)' -RemoteAddress $nonLanAddresses | Out-Null
                        New-NetFirewallRule @blockCommon -Name $sharingBlockLanDnsUdpRule -DisplayName 'WireGuard kill switch - block Internet Connection Sharing LAN DNS (UDP)' -Protocol UDP -RemoteAddress $lanAddresses -RemotePort $dnsPorts | Out-Null
                        New-NetFirewallRule @blockCommon -Name $sharingBlockLanDnsTcpRule -DisplayName 'WireGuard kill switch - block Internet Connection Sharing LAN DNS (TCP)' -Protocol TCP -RemoteAddress $lanAddresses -RemotePort $dnsPorts | Out-Null
                    } else {
                        New-NetFirewallRule @blockCommon -Name $sharingBlockRule -DisplayName 'WireGuard kill switch - block Internet Connection Sharing' | Out-Null
                    }
                }
                foreach ($rule in $allowsToDisable) {
                    Set-NetFirewallRule -InputObject $rule -Enabled False
                }
                Set-NetFirewallProfile -PolicyStore PersistentStore -Name $profileNames -DefaultOutboundAction Block

                $problems = @(Get-PolicyProblems $backup)
                if ($problems.Count -gt 0) { throw ($problems -join [Environment]::NewLine) }
                $backup.Phase = 'Enabled'
                Save-Backup $backup
            } catch {
                $applyError = $_
                try {
                    Undo-Protection $backup
                } catch {
                    throw "Enable failed: $applyError. Automatic rollback also failed: $_. Run Rollback in an elevated PowerShell."
                }
                throw "Enable failed. Previous firewall settings were restored. $applyError"
            }
            Write-Output 'Kill switch enabled. Run Status to inspect it or Rollback to restore the previous settings.'
        }
    }
} finally {
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
