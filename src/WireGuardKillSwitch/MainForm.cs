using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Reflection;
using WireGuardKillSwitch.Ui;

namespace WireGuardKillSwitch;

internal sealed class MainForm : Form
{
    private const int ContentWidth = 420;

    private enum Mode
    {
        Checking,
        Off,
        On,
        Broken,
        Error,
    }

    /// <summary>Откуда взялось значение в поле «Эндпоинт».</summary>
    private enum EndpointSource
    {
        None,
        Config,
        Saved,
        DnsCache,
        Connected,
        User,
    }

    private readonly FlowLayoutPanel root;
    private readonly RoundedPanel header;
    private readonly ShieldIcon shield;
    private readonly Label headerLabel;
    private readonly Label detailsLabel;
    private readonly TextBox problemsBox;
    private readonly Label tunnelValue;
    private readonly Label tunnelState;
    private readonly ContextMenuStrip tunnelMenu = new();
    private readonly InfoRow endpointRow;
    private readonly TextBox endpointBox;
    private readonly Label endpointHint;
    private readonly OptionCheckBox allowLanCheckBox;
    private readonly UpdateBanner updateBanner;
    private readonly ActionButton actionButton;
    private readonly System.Windows.Forms.Timer networkRefreshTimer;
    private readonly CancellationTokenSource closingCts = new();

    private Mode mode = Mode.Checking;
    private KillSwitchStatus? status;
    private string? errorText;
    private IReadOnlyList<string> tunnels = [];
    private string? selectedTunnel;
    private UpdateInfo? availableUpdate;
    private bool allowLanPreference = WireGuardInfo.LoadAllowLanPreference();
    private bool updatingAllowLan;

    private EndpointDiscovery? discovery;

    // Настройки туннелей, прочитанные от имени SYSTEM: читаем один раз за время работы программы.
    private readonly Dictionary<string, EndpointDiscovery> configCache = new(StringComparer.OrdinalIgnoreCase);
    private EndpointSource endpointSource;
    private bool settingEndpoint;
    private bool discovering;
    private int discoveryRequest;

    private bool busy;
    private bool changingProtection;

    public MainForm()
    {
        SuspendLayout();
        DoubleBuffered = true;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = FormatWindowTitle();
        Icon = Theme.AppIcon;
        Font = Theme.UiFont(10.5f);
        tunnelMenu.Font = Theme.UiFont(9.5f);
        BackColor = Theme.Window;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        networkRefreshTimer = new System.Windows.Forms.Timer { Interval = 150 };
        networkRefreshTimer.Tick += (_, _) =>
        {
            networkRefreshTimer.Stop();
            RefreshTunnels();
        };

        root = new BufferedFlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(16, 18, 16, 18),
            Margin = Padding.Empty,
            BackColor = Theme.Window,
        };

        // Блок состояния.
        header = new RoundedPanel
        {
            Size = new Size(ContentWidth, 76),
            Margin = new Padding(0, 0, 0, 14),
            Radius = 10,
        };
        shield = new ShieldIcon { Location = new Point(22, 16), Size = new Size(38, 44) };
        headerLabel = new Label
        {
            Location = new Point(74, 0),
            Size = new Size(ContentWidth - 84, 76),
            TextAlign = ContentAlignment.MiddleLeft,
            Font = Theme.UiFont(17f, FontStyle.Bold),
            ForeColor = Theme.Text,
            BackColor = Color.Transparent,
            AutoEllipsis = true,
        };
        header.Controls.Add(shield);
        header.Controls.Add(headerLabel);

        // Пояснение: показывается, только когда есть что сказать.
        detailsLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(ContentWidth, 0),
            Margin = new Padding(2, 0, 0, 14),
            ForeColor = Theme.Caption,
            Font = Theme.UiFont(9.5f),
            Visible = false,
        };

        // Список нарушений правил: ограничен по высоте с прокруткой, чтобы кнопка не уходила за экран.
        problemsBox = new TextBox
        {
            Size = new Size(ContentWidth, 120),
            Margin = new Padding(0, 0, 0, 14),
            Multiline = true,
            ReadOnly = true,
            WordWrap = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Surface,
            ForeColor = Theme.Caption,
            Font = Theme.UiFont(8.5f),
            TabStop = false,
            Visible = false,
        };

        // Строка «Туннель».
        var tunnelRow = new InfoRow("Туннель") { Size = new Size(ContentWidth, 50), Margin = new Padding(0, 0, 0, 10) };
        tunnelValue = new Label
        {
            AutoSize = true,
            Font = Theme.SemiboldFont(11.5f),
            ForeColor = Theme.Text,
            BackColor = Theme.Surface,
        };
        tunnelValue.Click += OnTunnelClick;
        tunnelState = new Label
        {
            AutoSize = true,
            Font = Theme.SemiboldFont(10.5f),
            BackColor = Theme.Surface,
        };
        tunnelRow.SetContent(tunnelValue, tunnelState);

        // Строка «Эндпоинт» и подсказка под ней.
        endpointRow = new InfoRow("Эндпоинт") { Size = new Size(ContentWidth, 50), Margin = new Padding(0, 0, 0, 20) };
        endpointBox = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Font = Theme.MonoFont(11f),
            ForeColor = Theme.Text,
            BackColor = Theme.Surface,
            ReadOnly = true,
            TabStop = false,
            PlaceholderText = "—",
        };
        endpointBox.TextChanged += OnEndpointTextChanged;
        endpointRow.SetContent(endpointBox);

        endpointHint = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(ContentWidth, 0),
            Margin = new Padding(2, 0, 0, 12),
            Font = Theme.UiFont(9f),
            ForeColor = Theme.Caption,
            Visible = false,
        };

        allowLanCheckBox = new OptionCheckBox
        {
            Width = ContentWidth,
            Margin = new Padding(0, 0, 0, 18),
            Font = Theme.UiFont(10f),
            Text = "Разрешить локальную сеть",
            Description = "Локальные устройства и WSL (DNS мимо туннеля заблокирован)",
            Checked = allowLanPreference,
        };
        allowLanCheckBox.CheckedChanged += OnAllowLanChanged;

        updateBanner = new UpdateBanner
        {
            Size = new Size(ContentWidth, 58),
            Margin = new Padding(0, 0, 0, 14),
            Visible = false,
        };
        updateBanner.DownloadClick += OnDownloadUpdateClick;

        actionButton = new ActionButton
        {
            Size = new Size(ContentWidth, 52),
            Margin = Padding.Empty,
            Font = Theme.SemiboldFont(12.5f),
        };
        actionButton.Click += OnActionClick;

        root.Controls.AddRange([header, detailsLabel, problemsBox, tunnelRow, endpointRow, endpointHint, allowLanCheckBox, updateBanner, actionButton]);
        Controls.Add(root);
        AcceptButton = actionButton;

        ResumeLayout(false);
        PerformLayout();

        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        Render();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ActiveControl = actionButton;
        _ = CheckForUpdateAsync();
        await RefreshStatusAsync();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        RefreshTunnels();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (changingProtection && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            MessageBox.Show(this, "Дождитесь окончания настройки брандмауэра.", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        closingCts.Cancel();
        closingCts.Dispose();
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        networkRefreshTimer.Dispose();
        base.OnFormClosed(e);
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        if (IsHandleCreated && !IsDisposed)
        {
            BeginInvoke(() =>
            {
                if (IsDisposed) return;
                networkRefreshTimer.Stop();
                networkRefreshTimer.Start();
            });
        }
    }

    // ---------- Состояние защиты ----------

    private async Task RefreshStatusAsync()
    {
        var previousMode = mode;
        busy = true;
        Render();
        try
        {
            var result = await ScriptRunner.RunAsync("Status", asJson: true);
            if (result.Success)
            {
                status = KillSwitchStatus.Parse(result.Output);
                errorText = null;
                mode = status.State switch
                {
                    "On" => Mode.On,
                    "Broken" => Mode.Broken,
                    _ => Mode.Off,
                };
            }
            else
            {
                status = null;
                errorText = result.Message;
                mode = Mode.Error;
            }
        }
        catch (Exception exception)
        {
            status = null;
            errorText = exception.Message;
            mode = Mode.Error;
        }
        finally
        {
            busy = false;
        }

        if (mode == Mode.Off && previousMode != Mode.Off)
        {
            // Поле сервера показывало сохранённые настройки: заполняем его заново для выбранного туннеля.
            selectedTunnel = null;
            SetEndpoint(string.Empty, EndpointSource.None);
        }
        RefreshTunnels();
    }

    // ---------- Туннель ----------

    private void RefreshTunnels()
    {
        tunnels = WireGuardInfo.GetActiveTunnels();
        if (mode == Mode.Off)
        {
            var next = selectedTunnel is not null && tunnels.Contains(selectedTunnel)
                ? selectedTunnel
                : tunnels.FirstOrDefault();
            if (next != selectedTunnel) SelectTunnel(next);
        }
        Render();
    }

    private void SelectTunnel(string? tunnel)
    {
        selectedTunnel = tunnel;
        discovery = null;
        SetEndpoint(string.Empty, EndpointSource.None);
        if (tunnel is null)
        {
            discoveryRequest++;
            discovering = false;
        }
        else
        {
            _ = DiscoverAsync(tunnel, useSystem: true, fill: FillMode.IfNotTyped);
        }
        Render();
    }

    private void OnTunnelClick(object? sender, EventArgs e)
    {
        if (mode != Mode.Off || busy || tunnels.Count < 2) return;

        tunnelMenu.Items.Clear();
        foreach (var tunnel in tunnels)
        {
            var item = new ToolStripMenuItem(tunnel) { Checked = tunnel == selectedTunnel };
            item.Click += (_, _) =>
            {
                if (tunnel != selectedTunnel) SelectTunnel(tunnel);
            };
            tunnelMenu.Items.Add(item);
        }
        tunnelMenu.Show(tunnelValue, new Point(0, tunnelValue.Height));
    }

    // ---------- Сервер VPN ----------

    private enum FillMode
    {
        /// <summary>Не трогать поле.</summary>
        Never,
        /// <summary>Заполнить, если пользователь ничего не вводил сам.</summary>
        IfNotTyped,
    }

    /// <summary>
    /// Запускает Discover для туннеля. С <paramref name="useSystem"/> зашифрованные настройки туннеля
    /// читаются от имени SYSTEM, если их ещё нет в <see cref="configCache"/>.
    /// Возвращает null, если пока шла работа, выбрали другой туннель.
    /// </summary>
    private async Task<EndpointDiscovery?> DiscoverAsync(string tunnel, bool useSystem, FillMode fill)
    {
        var request = ++discoveryRequest;
        discovering = true;
        Render();
        if (configCache.ContainsKey(tunnel)) useSystem = false;

        EndpointDiscovery? found = null;
        try
        {
            var result = await ScriptRunner.RunAsync("Discover", tunnel, useSystem: useSystem);
            if (result.Success) found = EndpointDiscovery.Parse(result.Output);
        }
        catch (Exception)
        {
            // Не удалось — поле останется пустым, сервер можно ввести вручную.
        }

        if (found is not null)
        {
            if (found.ConfigEndpoints is not null)
            {
                configCache[tunnel] = found;
            }
            else if (configCache.TryGetValue(tunnel, out var cached) && cached.ConfigPath == found.ConfigPath)
            {
                found = found with { ConfigEndpoints = cached.ConfigEndpoints, ConfigSource = cached.ConfigSource };
            }
        }

        if (request != discoveryRequest || selectedTunnel != tunnel) return null;
        if (found is not null || discovery is null)
        {
            discovery = found;
        }

        if (found is not null && fill != FillMode.Never)
        {
            await FillEndpointAsync(found, tunnel, fill);
        }
        if (request == discoveryRequest)
        {
            discovering = false;
            Render();
        }
        return found;
    }

    private async Task FillEndpointAsync(EndpointDiscovery found, string tunnel, FillMode fill)
    {
        var typed = endpointSource == EndpointSource.User && endpointBox.Text.Trim().Length > 0;
        var configured = found.Configured;
        if (configured is not null && !typed)
        {
            SetEndpoint(configured.Text, EndpointSource.Config);
            return;
        }
        if (typed) return;

        if (WireGuardInfo.LoadSavedEndpoint(tunnel) is { Length: > 0 } saved)
        {
            SetEndpoint(saved, EndpointSource.Saved);
            return;
        }

        var connected = found.Connected;
        if (connected is null)
        {
            SetEndpoint(string.Empty, EndpointSource.None);
            return;
        }

        var request = discoveryRequest;
        foreach (var name in found.CachedNames)
        {
            if (await EndpointValidator.ResolvesToAsync(name, connected.Host))
            {
                if (request != discoveryRequest || selectedTunnel != tunnel || endpointSource == EndpointSource.User) return;
                SetEndpoint($"{name}:{connected.Port}", EndpointSource.DnsCache);
                return;
            }
        }
        if (request != discoveryRequest || selectedTunnel != tunnel || endpointSource == EndpointSource.User) return;
        SetEndpoint(connected.Text, EndpointSource.Connected);
    }

    private void SetEndpoint(string text, EndpointSource source)
    {
        settingEndpoint = true;
        try
        {
            endpointBox.Text = text;
        }
        finally
        {
            settingEndpoint = false;
        }
        endpointSource = source;
        Render();
    }

    private void OnEndpointTextChanged(object? sender, EventArgs e)
    {
        if (!settingEndpoint && mode == Mode.Off)
        {
            endpointSource = EndpointSource.User;
        }
        Render();
    }

    private void OnAllowLanChanged(object? sender, EventArgs e)
    {
        if (updatingAllowLan || mode != Mode.Off) return;
        allowLanPreference = allowLanCheckBox.Checked;
        WireGuardInfo.SaveAllowLanPreference(allowLanPreference);
    }

    // ---------- Включение и выключение ----------

    private async void OnActionClick(object? sender, EventArgs e)
    {
        if (busy) return;
        switch (mode)
        {
            case Mode.Off:
                await EnableAsync();
                break;
            case Mode.On:
            case Mode.Broken:
                await RollbackAsync();
                break;
            default:
                await RefreshStatusAsync();
                break;
        }
    }

    private async Task EnableAsync()
    {
        var tunnel = selectedTunnel;
        if (tunnel is null || endpointBox.Text.Trim().Length == 0) return;

        // Перед проверкой обновляем сведения: туннель мог переподключиться к другому адресу.
        busy = true;
        Render();
        EndpointCheck check;
        try
        {
            await DiscoverAsync(tunnel, useSystem: false, fill: FillMode.Never);
            check = await EndpointValidator.CheckAsync(endpointBox.Text, discovery);
        }
        finally
        {
            busy = false;
            Render();
        }
        if (selectedTunnel != tunnel || mode != Mode.Off) return;

        if (!check.Allowed)
        {
            MessageBox.Show(this, check.Error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var endpoint = ServerAddress.Parse(endpointBox.Text)!;
        if (check.SuggestedHostname is { } name)
        {
            var suggested = new ServerAddress(name, endpoint.Port);
            var choice = MessageBox.Show(this,
                $"Сервер указан IP-адресом {endpoint.Host}, а в кэше DNS этот адрес связан с именем {name}.\n\n" +
                "Если в настройках туннеля сервер указан по имени, с IP-адресом туннель не сможет " +
                "переподключиться после перезагрузки: определить адрес по имени будет нельзя, " +
                "пока защита включена.\n\n" +
                $"Использовать {suggested.Text}?\n\n«Да» — использовать имя, «Нет» — оставить IP-адрес.",
                Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1);
            if (choice == DialogResult.Cancel) return;
            if (choice == DialogResult.Yes)
            {
                endpoint = suggested;
                SetEndpoint(suggested.Text, EndpointSource.DnsCache);
            }
        }

        var allowLan = allowLanPreference;
        var confirmation = allowLan
            ? $"Исходящий интернет-трафик в обход туннеля «{tunnel}» будет заблокирован. " +
              "Доступ к локальной сети и WSL сохранится, а DNS-запросы мимо туннеля останутся заблокированы. " +
              "Защита сохранится после перезагрузки и будет действовать, пока вы её не выключите.\n\nВключить защиту?"
            : $"Весь исходящий трафик в обход туннеля «{tunnel}» будет заблокирован, " +
              "в том числе доступ к устройствам локальной сети. Защита сохранится после перезагрузки " +
              "и будет действовать, пока вы её не выключите.\n\nВключить защиту?";
        var answer = MessageBox.Show(this, confirmation,
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;

        if (await ChangeProtectionAsync("Enable", tunnel, endpoint.Text, allowLan, "Не удалось включить защиту."))
        {
            WireGuardInfo.SaveEndpoint(tunnel, endpoint.Text);
            WireGuardInfo.SaveAllowLanPreference(allowLan);
        }
    }

    private Task RollbackAsync() =>
        ChangeProtectionAsync("Rollback", null, null, false, "Не удалось выключить защиту.");

    private async Task<bool> ChangeProtectionAsync(
        string action, string? tunnel, string? endpoint, bool allowLan, string failureTitle)
    {
        busy = true;
        changingProtection = true;
        Render();
        ScriptResult result;
        try
        {
            result = await ScriptRunner.RunAsync(action, tunnel, endpoint, allowLan: allowLan);
        }
        catch (Exception exception)
        {
            result = new ScriptResult(-1, string.Empty, exception.Message);
        }
        finally
        {
            busy = false;
            changingProtection = false;
        }

        if (!result.Success)
        {
            MessageBox.Show(this, failureTitle + "\n\n" + result.Message, Text,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        await RefreshStatusAsync();
        return result.Success;
    }

    // ---------- Обновления ----------

    private async Task CheckForUpdateAsync()
    {
        var token = closingCts.Token;
        var update = await UpdateChecker.CheckAsync(GetAppVersion(), token);
        if (update is null || IsDisposed || token.IsCancellationRequested) return;
        availableUpdate = update;
        Render();
    }

    private void OnDownloadUpdateClick(object? sender, EventArgs e)
    {
        var url = availableUpdate?.ReleaseUrl ?? UpdateChecker.ReleasesUrl;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            MessageBox.Show(this,
                $"Не удалось открыть страницу релизов:\n{url}\n\n{exception.Message}",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ---------- Отображение ----------

    private void Render()
    {
        var previousHeight = Height;
        var previousDetailsVisible = detailsLabel.Visible;
        var previousProblemsVisible = problemsBox.Visible;
        var previousHintVisible = endpointHint.Visible;
        var previousUpdateVisible = updateBanner.Visible;

        SuspendLayout();
        root.SuspendLayout();
        try
        {
            // Блок состояния.
            var (title, fill, accent, mark) = mode switch
            {
                Mode.Off => ("Защита выключена", Theme.NeutralFill, Theme.NeutralAccent, ShieldMark.None),
                Mode.On => ("Защита включена", Theme.SuccessFill, Theme.Success, ShieldMark.Check),
                Mode.Broken => ("Защита нарушена", Theme.WarningFill, Theme.Warning, ShieldMark.Alert),
                Mode.Error => ("Ошибка проверки", Theme.WarningFill, Theme.Warning, ShieldMark.Alert),
                _ => ("Проверка…", Theme.NeutralFill, Theme.Muted, ShieldMark.None),
            };
            headerLabel.Text = title;
            if (header.FillColor != fill) header.FillColor = fill;
            shield.Color = accent;
            shield.Mark = mark;

            // Пояснение под блоком состояния.
            var details = mode switch
            {
                Mode.Broken =>
                    "Правила брандмауэра изменились или включение не было завершено. " +
                    "Выключите защиту, чтобы вернуть прежние настройки, а затем включите её снова.",
                Mode.Error => errorText,
                Mode.Off when tunnels.Count == 0 && !busy =>
                    "Подключите туннель в клиенте WireGuard — программа найдёт его автоматически.",
                _ => null,
            };
            var detailsText = details ?? string.Empty;
            if (detailsLabel.Text != detailsText) detailsLabel.Text = detailsText;
            var detailsVisible = !string.IsNullOrEmpty(details);
            if (detailsLabel.Visible != detailsVisible) detailsLabel.Visible = detailsVisible;

            var problemsText = mode == Mode.Broken && status is { Problems.Length: > 0 }
                ? string.Join(Environment.NewLine, status.Problems)
                : string.Empty;
            var problemsVisible = problemsText.Length > 0;
            if (problemsBox.Text != problemsText) problemsBox.Text = problemsText;
            if (problemsBox.Visible != problemsVisible) problemsBox.Visible = problemsVisible;
            detailsLabel.Margin = new Padding(LogicalToDeviceUnits(2), 0, 0, LogicalToDeviceUnits(problemsVisible ? 8 : 14));

            // Туннель.
            var tunnel = mode is Mode.On or Mode.Broken ? status?.TunnelName : selectedTunnel;
            var canChooseTunnel = mode == Mode.Off && !busy && tunnels.Count > 1;
            tunnelValue.Text = tunnel is null ? "не найден" : canChooseTunnel ? tunnel + "  ▾" : tunnel;
            tunnelValue.ForeColor = tunnel is null ? Theme.Muted : Theme.Text;
            tunnelValue.Cursor = canChooseTunnel ? Cursors.Hand : Cursors.Default;
            var tunnelUp = tunnel is not null && tunnels.Contains(tunnel);
            tunnelState.Visible = tunnel is not null;
            tunnelState.Text = tunnelUp ? "● Активен" : "● Не подключён";
            tunnelState.ForeColor = tunnelUp ? Theme.Success : Theme.Muted;

            // Сервер VPN.
            if (mode is Mode.On or Mode.Broken)
            {
                var saved = status?.EndpointText ?? string.Empty;
                if (endpointBox.Text != saved) SetEndpointSilently(saved);
            }
            RenderEndpointHint();

            // Локальная сеть.
            var allowLanChecked = mode is Mode.On or Mode.Broken
                ? status?.AllowLan ?? false
                : allowLanPreference;
            SetAllowLanSilently(allowLanChecked);
            allowLanCheckBox.Enabled = mode == Mode.Off && !busy;

            // Уведомление об обновлении.
            var updateVisible = availableUpdate is not null;
            if (availableUpdate is not null)
            {
                updateBanner.Version = availableUpdate.Version;
            }
            if (updateBanner.Visible != updateVisible) updateBanner.Visible = updateVisible;

            // Кнопка.
            switch (mode)
            {
                case Mode.Off:
                    actionButton.Filled = true;
                    actionButton.Text = "Включить защиту";
                    actionButton.Enabled = !busy && !discovering && tunnelUp && endpointBox.Text.Trim().Length > 0;
                    break;
                case Mode.On:
                case Mode.Broken:
                    actionButton.Filled = false;
                    actionButton.Text = "Выключить защиту";
                    actionButton.Enabled = !busy;
                    break;
                case Mode.Error:
                    actionButton.Filled = true;
                    actionButton.Text = "Проверить снова";
                    actionButton.Enabled = !busy;
                    break;
                default:
                    actionButton.Filled = true;
                    actionButton.Enabled = false;
                    break;
            }
            if (busy) actionButton.Text = "Подождите…";
        }
        finally
        {
            root.ResumeLayout(true);
            ResumeLayout(true);
        }

        if (Height != previousHeight ||
            detailsLabel.Visible != previousDetailsVisible ||
            problemsBox.Visible != previousProblemsVisible ||
            endpointHint.Visible != previousHintVisible ||
            updateBanner.Visible != previousUpdateVisible)
        {
            root.Invalidate(true);
            Update();
        }
    }

    private void RenderEndpointHint()
    {
        // Статусы пустого поля показываем внутри самого поля (вместо прочерка), чтобы окно не дёргалось по высоте.
        // Подсказка под полем остаётся только для предупреждений, когда сервер уже заполнен из резервного источника.
        var placeholder = "—";
        string? text = null;
        if (mode == Mode.Off && selectedTunnel is not null)
        {
            if (discovering)
            {
                placeholder = "Определяю адрес сервера…";
            }
            else
            {
                switch (endpointSource)
                {
                    case EndpointSource.DnsCache:
                        text = "Имя сервера найдено в кэше DNS. Проверьте, что оно совпадает с настройками туннеля.";
                        break;
                    case EndpointSource.Connected:
                        text = "Это IP-адрес, к которому подключён туннель. Если в настройках туннеля сервер " +
                            "указан по имени, впишите имя: иначе после перезагрузки туннель не подключится.";
                        break;
                    case EndpointSource.None:
                        placeholder = "Не удалось определить";
                        break;
                }
            }
        }

        if (endpointBox.PlaceholderText != placeholder)
        {
            endpointBox.PlaceholderText = placeholder;
        }

        var hasUpdate = availableUpdate is not null;
        endpointHint.Text = text ?? string.Empty;
        endpointHint.Visible = text is not null;
        endpointRow.Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(text is not null ? 6 : 14));
        endpointHint.Margin = new Padding(LogicalToDeviceUnits(2), 0, 0, LogicalToDeviceUnits(12));
        allowLanCheckBox.Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(hasUpdate ? 14 : 18));
    }

    private void SetAllowLanSilently(bool value)
    {
        updatingAllowLan = true;
        try
        {
            allowLanCheckBox.Checked = value;
        }
        finally
        {
            updatingAllowLan = false;
        }
    }

    private void SetEndpointSilently(string text)
    {
        settingEndpoint = true;
        try
        {
            endpointBox.Text = text;
        }
        finally
        {
            settingEndpoint = false;
        }
    }

    private static string FormatWindowTitle()
    {
        var version = GetAppVersion();
        return string.IsNullOrEmpty(version)
            ? "WireGuard Kill Switch"
            : $"WireGuard Kill Switch v{version}";
    }

    private static string GetAppVersion()
    {
        var info = typeof(MainForm).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+');
            return plus >= 0 ? info[..plus] : info;
        }

        return typeof(MainForm).Assembly.GetName().Version?.ToString(3) ?? string.Empty;
    }

    private sealed class BufferedFlowLayoutPanel : FlowLayoutPanel
    {
        public BufferedFlowLayoutPanel() => DoubleBuffered = true;
    }
}
