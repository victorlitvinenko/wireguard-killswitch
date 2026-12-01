using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace WireGuardKillSwitch;

internal sealed record ScriptResult(int ExitCode, string Output, string Error)
{
    public bool Success => ExitCode == 0;

    /// <summary>Текст ошибки вместе с предупреждениями, которые скрипт успел вывести.</summary>
    public string Message =>
        string.Join(Environment.NewLine + Environment.NewLine,
            new[] { Error, Output }.Where(text => !string.IsNullOrWhiteSpace(text)));
}

/// <summary>
/// Запускает встроенный в программу скрипт WireGuardKillSwitch.ps1 в 64-разрядном Windows PowerShell.
/// Скрипт не записывается на диск: его текст передаётся через стандартный ввод,
/// поэтому его нельзя подменить между проверкой и запуском.
/// </summary>
internal static class ScriptRunner
{
    private const string ResourceName = "WireGuardKillSwitch.ps1";

    // Загрузчик получает текст скрипта (Base64, UTF-8) через стандартный ввод и запускает его
    // как блок сценария. Строки #Requires удаляются: в блоке сценария они не поддерживаются,
    // а права администратора и разрядность проверяет сама программа.
    private const string LoaderTemplate = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false } catch { }
        try {
            $data = @($input) -join ''
            if (-not $data) { $data = [Console]::In.ReadToEnd() }
            $code = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($data.Trim()))
            $code = [regex]::Replace($code, '(?m)^#Requires[^\r\n]*', '')
            $sb = [scriptblock]::Create($code)
            {INVOCATION} 3>&1 | ForEach-Object {
                if ($_ -is [System.Management.Automation.WarningRecord]) { 'WARNING: ' + $_.Message } else { [string]$_ }
            }
            exit 0
        } catch {
            [Console]::Error.WriteLine($_.Exception.Message)
            exit 1
        }
        """;

    private static readonly Lazy<string> ScriptBase64 = new(LoadScript);

    private static string PowerShellPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell", "v1.0", "powershell.exe");

    public static async Task<ScriptResult> RunAsync(
        string action, string? tunnelName = null, string? endpoint = null,
        bool asJson = false, bool useSystem = false, bool allowLan = false)
    {
        var invocation = new StringBuilder("& $sb -Action ").Append(Quote(action));
        if (tunnelName is not null) invocation.Append(" -TunnelName ").Append(Quote(tunnelName));
        if (endpoint is not null) invocation.Append(" -Endpoint ").Append(Quote(endpoint));
        if (allowLan) invocation.Append(" -AllowLan");
        if (asJson) invocation.Append(" -AsJson");
        if (useSystem) invocation.Append(" -UseSystem");

        var loader = LoaderTemplate.Replace("{INVOCATION}", invocation.ToString());

        var startInfo = new ProcessStartInfo(PowerShellPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand" })
        {
            startInfo.ArgumentList.Add(argument);
        }
        startInfo.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(loader)));

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Не удалось запустить Windows PowerShell.");

        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(ScriptBase64.Value);
        process.StandardInput.Close();
        await process.WaitForExitAsync();

        return new ScriptResult(process.ExitCode, Clean(await output), Clean(await error));
    }

    private static string LoadScript()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("Встроенный скрипт не найден.");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(reader.ReadToEnd()));
    }

    /// <summary>Строка в одинарных кавычках PowerShell. Типографские кавычки PowerShell тоже считает кавычками.</summary>
    private static string Quote(string value)
    {
        var builder = new StringBuilder("'");
        foreach (var ch in value)
        {
            if (ch is '\'' or '‘' or '’' or '‚' or '‛') builder.Append(ch);
            builder.Append(ch);
        }
        return builder.Append('\'').ToString();
    }

    private static string Clean(string text) => text.Replace("﻿", string.Empty).Trim();
}
