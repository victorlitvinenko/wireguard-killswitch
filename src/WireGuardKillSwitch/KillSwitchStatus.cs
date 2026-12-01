using System.Text.Json;

namespace WireGuardKillSwitch;

/// <summary>Результат команды <c>Status -AsJson</c>.</summary>
internal sealed class KillSwitchStatus
{
    /// <summary>Off, On или Broken.</summary>
    public string State { get; init; } = "Off";
    public string? Phase { get; init; }
    public string? TunnelName { get; init; }
    public bool TunnelUp { get; init; }
    public string? EndpointIP { get; init; }
    public int? EndpointPort { get; init; }
    public string? EndpointHost { get; init; }
    public bool AllowLan { get; init; }
    public bool BlockSharedAccess { get; init; }
    public string[] Problems { get; init; } = [];

    /// <summary>Сервер в том виде, в котором его вводил пользователь: имя хоста или IP-адрес с портом.</summary>
    public string? EndpointText
    {
        get
        {
            var server = string.IsNullOrEmpty(EndpointHost) ? EndpointIP : EndpointHost;
            if (string.IsNullOrEmpty(server)) return null;
            return EndpointPort is { } port ? $"{server}:{port}" : server;
        }
    }

    public static KillSwitchStatus Parse(string output) => ScriptJson.Parse<KillSwitchStatus>(output);
}

/// <summary>Разбор JSON, который скрипт выводит последней строкой.</summary>
internal static class ScriptJson
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static T Parse<T>(string output) where T : class
    {
        var json = output.Split('\n')
            .Select(line => line.Trim())
            .LastOrDefault(line => line.StartsWith('{'))
            ?? throw new FormatException("Скрипт не вернул ожидаемый ответ.");
        return JsonSerializer.Deserialize<T>(json, Options)
            ?? throw new FormatException("Скрипт вернул пустой ответ.");
    }
}
