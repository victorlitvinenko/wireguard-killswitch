using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace WireGuardKillSwitch;

/// <summary>Адрес сервера VPN в виде «имя или IPv4:порт», как его принимает скрипт.</summary>
internal sealed partial record ServerAddress(string Host, int Port)
{
    public bool IsIPv4 => IPAddress.TryParse(Host, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork;

    public string Text => $"{Host}:{Port}";

    public static ServerAddress? Parse(string? text)
    {
        var match = Pattern().Match(text?.Trim() ?? string.Empty);
        if (!match.Success || !int.TryParse(match.Groups["port"].Value, out var port) || port is < 1 or > 65535)
        {
            return null;
        }
        return new ServerAddress(match.Groups["host"].Value.ToLowerInvariant(), port);
    }

    public bool SameAs(ServerAddress other) =>
        Port == other.Port && string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("^(?<host>[A-Za-z0-9.-]+):(?<port>[0-9]{1,5})$")]
    private static partial Regex Pattern();
}

/// <summary>Результат команды <c>Discover</c>: что удалось узнать о сервере туннеля.</summary>
internal sealed record EndpointDiscovery
{
    public string TunnelName { get; init; } = string.Empty;

    /// <summary>Адреса, к которым туннель подключён сейчас (по данным wg.exe).</summary>
    public string[] ConnectedEndpoints { get; init; } = [];

    /// <summary>Имена из кэша DNS Windows, которые указывают на адрес подключённого сервера.</summary>
    public string[] CachedNames { get; init; } = [];

    public string? ConfigPath { get; init; }

    /// <summary>Настройки туннеля зашифрованы, и прочитать их может только SYSTEM.</summary>
    public bool ConfigEncrypted { get; init; }

    /// <summary>Строки Endpoint из настроек туннеля или null, если настройки не прочитаны.</summary>
    public string[]? ConfigEndpoints { get; init; }

    /// <summary>File — обычный файл .conf, System — расшифровано от имени SYSTEM.</summary>
    public string? ConfigSource { get; init; }

    public string? ConfigError { get; init; }

    /// <summary>Сервер, к которому подключён туннель, если он один и это IPv4.</summary>
    public ServerAddress? Connected =>
        ConnectedEndpoints.Length == 1 && ServerAddress.Parse(ConnectedEndpoints[0]) is { IsIPv4: true } address
            ? address
            : null;

    /// <summary>Сервер из настроек туннеля, если там ровно один узел.</summary>
    public ServerAddress? Configured =>
        ConfigEndpoints is { Length: 1 } endpoints ? ServerAddress.Parse(endpoints[0]) : null;

    public static EndpointDiscovery Parse(string output) => ScriptJson.Parse<EndpointDiscovery>(output);
}

/// <summary>Итог проверки сервера перед включением защиты.</summary>
internal sealed record EndpointCheck(bool Allowed, string? Error = null, string? SuggestedHostname = null)
{
    public static readonly EndpointCheck Ok = new(true);

    public static EndpointCheck Fail(string error) => new(false, error);
}

internal static class EndpointValidator
{
    /// <summary>
    /// Проверяет, что введённый сервер совпадает с тем, к которому подключён туннель, и с настройками туннеля.
    /// Если сервер указан IP-адресом, а в кэше DNS для него есть имя, предлагает это имя.
    /// </summary>
    public static async Task<EndpointCheck> CheckAsync(string text, EndpointDiscovery? discovery)
    {
        var entered = ServerAddress.Parse(text);
        if (entered is null)
        {
            return EndpointCheck.Fail(
                "Укажите сервер в виде имя:порт или IPv4-адрес:порт, например vpn.example.com:51820.");
        }

        var configured = discovery?.Configured;
        if (configured is not null && !configured.SameAs(entered))
        {
            return EndpointCheck.Fail(
                $"В настройках туннеля указан сервер {configured.Text}, а введён {entered.Text}. " +
                "Укажите сервер так же, как в настройках туннеля.");
        }

        var connected = discovery?.Connected;
        if (connected is null)
        {
            // Сверить не с чем: адрес подключённого сервера неизвестен. Остальное проверит скрипт.
            return EndpointCheck.Ok;
        }

        if (entered.Port != connected.Port)
        {
            return EndpointCheck.Fail(
                $"Туннель подключён к порту {connected.Port}, а указан порт {entered.Port}.");
        }

        if (entered.IsIPv4)
        {
            if (entered.Host != connected.Host)
            {
                return EndpointCheck.Fail(
                    $"Туннель подключён к серверу {connected.Host}, а указан {entered.Host}.");
            }
            if (configured is null)
            {
                foreach (var name in discovery!.CachedNames)
                {
                    if (await ResolvesToAsync(name, connected.Host))
                    {
                        return new EndpointCheck(true, SuggestedHostname: name);
                    }
                }
            }
            return EndpointCheck.Ok;
        }

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(entered.Host);
        }
        catch (SocketException)
        {
            return EndpointCheck.Fail($"Не удалось найти адрес сервера {entered.Host}. Проверьте имя.");
        }
        var ipv4 = addresses.Where(address => address.AddressFamily == AddressFamily.InterNetwork)
            .Select(address => address.ToString())
            .ToList();
        if (!ipv4.Contains(connected.Host))
        {
            var found = ipv4.Count > 0 ? string.Join(", ", ipv4) : "ни один IPv4-адрес";
            return EndpointCheck.Fail(
                $"Имя {entered.Host} указывает на {found}, а туннель подключён к серверу {connected.Host}. " +
                "Проверьте имя.");
        }
        return EndpointCheck.Ok;
    }

    /// <summary>Указывает ли имя на данный IPv4-адрес прямо сейчас.</summary>
    public static async Task<bool> ResolvesToAsync(string hostname, string ip)
    {
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(hostname);
            return addresses.Any(address => address.ToString() == ip);
        }
        catch (Exception exception) when (exception is SocketException or ArgumentException)
        {
            return false;
        }
    }
}
