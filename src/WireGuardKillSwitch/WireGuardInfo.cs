using System.Net.NetworkInformation;
using Microsoft.Win32;

namespace WireGuardKillSwitch;

/// <summary>Сведения об официальном клиенте WireGuard.</summary>
internal static class WireGuardInfo
{
    private const string SettingsKey = @"Software\WireGuardKillSwitch";
    private const string EndpointsKey = @"Software\WireGuardKillSwitch\Endpoints";
    private const string AllowLanValue = "AllowLan";

    /// <summary>Имена подключённых туннелей WireGuard (совпадают с именами сетевых адаптеров).</summary>
    public static IReadOnlyList<string> GetActiveTunnels()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up &&
                    IsWireGuardTunnelDescription(adapter.Description))
                .Select(adapter => adapter.Name)
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    // Официальный адаптер WireGuard называется «WireGuard Tunnel» или «WireGuard Tunnel #N»;
    // NDIS-фильтры (например, WireSock) добавляют суффикс через дефис и не являются туннелями.
    private static bool IsWireGuardTunnelDescription(string description)
    {
        const string prefix = "WireGuard Tunnel";
        if (description.Equals(prefix, StringComparison.Ordinal))
        {
            return true;
        }
        if (!description.StartsWith(prefix + " #", StringComparison.Ordinal))
        {
            return false;
        }
        var suffix = description.AsSpan(prefix.Length + 2);
        return !suffix.IsEmpty && !suffix.ContainsAnyExceptInRange('0', '9');
    }

    /// <summary>Сервер, указанный при последнем успешном включении защиты для этого туннеля.</summary>
    public static string? LoadSavedEndpoint(string tunnelName)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(EndpointsKey);
            return key?.GetValue(tunnelName) as string;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    public static void SaveEndpoint(string tunnelName, string endpoint)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(EndpointsKey);
            key.SetValue(tunnelName, endpoint, RegistryValueKind.String);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Запоминать сервер необязательно: при следующем запуске его можно ввести заново.
        }
    }

    /// <summary>Настройка «Разрешить локальную сеть»; по умолчанию включена.</summary>
    public static bool LoadAllowLanPreference()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SettingsKey);
            return key?.GetValue(AllowLanValue) is int value ? value != 0 : true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return true;
        }
    }

    public static void SaveAllowLanPreference(bool allowLan)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(SettingsKey);
            key.SetValue(AllowLanValue, allowLan ? 1 : 0, RegistryValueKind.DWord);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Запоминать настройку необязательно.
        }
    }
}
