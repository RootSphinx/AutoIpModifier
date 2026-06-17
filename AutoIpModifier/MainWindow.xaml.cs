using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AutoIpChanger.Script;
using AutoIpChanger.Script.Save;
using AutoIpChanger.Services;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace AutoIpChanger
{
    public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
    {
        private Config _currentConfig = null!;
        private bool _updatingIpFields;
        private readonly DispatcherTimer _interfaceRefreshTimer;
        private ContinuousPingSession? _pingSession;
        private AutoModifyService? _autoModifier;
        private bool _isClosing;
        private readonly Queue<long?> _pingHistory = new();
        private string? _lastPingSourceIp;
        private FloatingWindow? _floatingWindow;
        private System.Windows.Forms.NotifyIcon? _trayIcon;
        private const string PingTargetIp = "8.8.8.8";
        private const int PingTimeoutMilliseconds = 1000;

        public MainWindow()
        {
            InitializeComponent();

            LoadConfig();
            if (StartupArguments.TryGetStartupIp(out uint startupIp))
            {
                _currentConfig.Ip = unchecked((int)startupIp);
            }

            RefreshMainIpView();
            UpdateCurrentIpText();
            UpdateElevationButtonState();
            _autoModifier = new AutoModifyService
            {
                ExecuteAction = ExecuteAutoModifyAsync,
                AutoModifyOnApipa = _currentConfig.AutoModifyOnApipa
            };

            _interfaceRefreshTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            _interfaceRefreshTimer.Tick += async (_, _) => await EnsureContinuousPingAsync();
            Closing += MainWindow_Closing;
            _interfaceRefreshTimer.Start();
            _ = EnsureContinuousPingAsync();
            App.Log($"主窗口初始化完成，接口={_currentConfig.Interface}，IP={Config.IntToIp(_currentConfig.Ip)}，网关={Config.IntToIp(_currentConfig.Gateway)}，DNS={Config.IntToIp(_currentConfig.Dns1)},{Config.IntToIp(_currentConfig.Dns2)}");
        }

        private async void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            if (_isClosing)
            {
                return;
            }

            e.Cancel = true;
            await ShutdownCurrentInstanceAsync("窗口关闭，开始清理后台任务");
        }

        private async Task ShutdownCurrentInstanceAsync(string reason)
        {
            if (_isClosing)
            {
                return;
            }

            _isClosing = true;
            IsEnabled = false;
            _interfaceRefreshTimer.Stop();
            App.Log(reason);

            // 优先隐藏窗口，让用户感觉瞬间关闭
            //Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Hide();
            await Task.Yield();
            try
            {
                if (_autoModifier != null)
                {
                    await _autoModifier.DisposeAsync();
                    _autoModifier = null;
                }

                await StopContinuousPingAsync();

                // 清理浮窗和托盘（不用 CloseFloatingWindow，避免其内部 ShowMainWindow 重新显示窗口）
                Dispatcher.Invoke(() =>
                {
                    if (_floatingWindow != null)
                    {
                        _floatingWindow.Closed -= FloatingWindow_Closed;
                        _floatingWindow.Close();
                        _floatingWindow = null;
                    }
                    RemoveTrayIcon();
                });
            }
            finally
            {
                App.Log("后台任务清理完成，退出程序");
                Closing -= MainWindow_Closing;
                Application.Current.Shutdown();
                Environment.Exit(0);
            }
        }

        private void LoadConfig()
        {
            if (JsonSaver.Load(out Config config))
            {
                _currentConfig = config;
                App.Log("配置加载成功");
            }
            else
            {
                _currentConfig = Config.CreateDefault();
                JsonSaver.Save(_currentConfig);
                App.Log("配置不存在，已创建默认配置");
            }

            RefreshSystemIp();
        }

        private void RefreshMainIpView()
        {
            PopulateIpFields();
            ApplySubnetMaskDisabling();
            ClampIpToSubnetRange();
        }

        private void PopulateIpFields()
        {
            if (_currentConfig == null) return;

            byte[] ipBytes = IpAddressHelper.IntToBytes(_currentConfig.Ip);

            _updatingIpFields = true;
            try
            {
                IpPart1.Text = ipBytes[0].ToString();
                IpPart2.Text = ipBytes[1].ToString();
                IpPart3.Text = ipBytes[2].ToString();
                IpPart4.Text = ipBytes[3].ToString();
            }
            finally
            {
                _updatingIpFields = false;
            }
        }

        private void ApplySubnetMaskDisabling()
        {
            if (_currentConfig == null) return;

            byte[] maskBytes = IpAddressHelper.IntToBytes(_currentConfig.SubnetMask);

            IpPart1.IsEnabled = maskBytes[0] != 255;
            IpPart2.IsEnabled = maskBytes[1] != 255;
            IpPart3.IsEnabled = maskBytes[2] != 255;
            IpPart4.IsEnabled = maskBytes[3] != 255;
        }

        private void IpPart_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (_updatingIpFields) return;

            if (sender is not TextBox textBox) return;

            string text = textBox.Text;
            string digits = new(text.Where(char.IsDigit).ToArray());
            if (digits != text)
            {
                SetTextBoxValue(textBox, digits);
            }

            if (int.TryParse(digits, out int octet) && octet > 255)
            {
                SetTextBoxValue(textBox, "255");
            }

            ClampIpToSubnetRange();

            if (textBox.Text.Length == 3)
            {
                MoveToNextEnabledInput(textBox);
            }
        }

        private void IpPart_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not TextBox textBox) return;

            switch (e.Key)
            {
                case Key.Space:
                case Key.OemPeriod:
                case Key.Decimal:
                    e.Handled = true;
                    MoveToNextEnabledInput(textBox);
                    break;
            }
        }

        private void MoveToNextEnabledInput(TextBox current)
        {
            var order = new List<TextBox> { IpPart1, IpPart2, IpPart3, IpPart4 };
            int idx = order.IndexOf(current);
            if (idx == -1) return;

            for (int i = idx + 1; i < order.Count; i++)
            {
                if (order[i].IsEnabled)
                {
                    order[i].Focus();
                    order[i].SelectAll();
                    return;
                }
            }
        }

        private void ClampIpToSubnetRange()
        {
            if (_currentConfig == null || !TryReadIpFromFields(out uint currentIp)) return;

            uint clampedIp = IpValidationService.ClampToUsableSubnet(
                currentIp,
                _currentConfig.SubnetMask,
                _currentConfig.Gateway);
            if (clampedIp != currentIp)
            {
                SetIpFields(clampedIp);
            }
        }

        private bool TryReadIpFromFields(out uint ip)
        {
            ip = 0;
            foreach (TextBox textBox in new[] { IpPart1, IpPart2, IpPart3, IpPart4 })
            {
                if (!byte.TryParse(textBox.Text, out byte value))
                {
                    return false;
                }

                ip = (ip << 8) | value;
            }

            return true;
        }

        private void SetIpFields(uint ip)
        {
            byte[] bytes = IpAddressHelper.UIntToBytes(ip);

            _updatingIpFields = true;
            try
            {
                IpPart1.Text = bytes[0].ToString();
                IpPart2.Text = bytes[1].ToString();
                IpPart3.Text = bytes[2].ToString();
                IpPart4.Text = bytes[3].ToString();
            }
            finally
            {
                _updatingIpFields = false;
            }
        }

        private void SetTextBoxValue(TextBox textBox, string value)
        {
            _updatingIpFields = true;
            try
            {
                textBox.Text = value;
                textBox.CaretIndex = textBox.Text.Length;
            }
            finally
            {
                _updatingIpFields = false;
            }
        }

        private void UpdateElevationButtonState()
        {
            if (ElevationService.IsRunningAsAdministrator())
            {
                ElevateButton.Content = "已管理员运行";
                ElevateButton.IsEnabled = false;
                return;
            }

            ElevateButton.Content = "提权";
            ElevateButton.IsEnabled = true;
        }

        private void RefreshSystemIp()
        {
            int? systemIp = NetworkAdapterService.GetSystemIp(_currentConfig.Interface, allowFallback: true);
            if (systemIp != null)
            {
                _currentConfig.Ip = systemIp.Value;
                App.Log($"刷新系统 IP: {Config.IntToIp(systemIp.Value)}");
            }
        }

        private void UpdateCurrentIpText()
        {
            if (_currentConfig == null)
            {
                CurrentIpText.Text = "当前 IP: 未加载配置";
                return;
            }

            int? systemIp = NetworkAdapterService.GetSystemIp(_currentConfig.Interface, allowFallback: false);
            CurrentIpText.Text = systemIp == null
                ? $"当前 IP: 无接口 IP ({_currentConfig.Interface})"
                : $"当前 IP: {Config.IntToIp(systemIp.Value)}";
        }

        private async Task EnsureContinuousPingAsync()
        {
            if (_isClosing)
            {
                return;
            }

            int? sourceIp = NetworkAdapterService.GetSystemIp(_currentConfig.Interface, allowFallback: false);

            PingTargetText.Text = $"Ping {PingTargetIp} ({_currentConfig.Interface}, 最近 {_pingHistory.Count}/10 次)";
            if (sourceIp == null)
            {
                await StopContinuousPingAsync();
                ShowMissingInterfacePingState();
                return;
            }

            string sourceIpText = Config.IntToIp(sourceIp.Value);
            CurrentIpText.Text = $"当前 IP: {sourceIpText}";
            if (string.Equals(_lastPingSourceIp, sourceIpText, StringComparison.OrdinalIgnoreCase) &&
                _pingSession?.IsRunning == true)
            {
                return;
            }

            await RestartContinuousPingAsync(sourceIpText);
        }

        private async Task RestartContinuousPingAsync(string sourceIpText)
        {
            await StopContinuousPingAsync();
            ResetPingHistoryWhenSourceChanges(sourceIpText);

            _pingSession = new ContinuousPingSession();
            await _pingSession.StartAsync(
                sourceIpText,
                PingTargetIp,
                PingTimeoutMilliseconds,
                HandlePingResult,
                HandlePingRawLine);
            PingTargetText.Text = $"Ping {PingTargetIp} ({_currentConfig.Interface}, 最近 0/10 次)";
        }

        private async Task StopContinuousPingAsync()
        {
            if (_pingSession == null)
            {
                return;
            }

            await _pingSession.StopAsync();
            _pingSession = null;
        }

        private void ShowMissingInterfacePingState()
        {
            _pingHistory.Clear();
            _lastPingSourceIp = null;
            UpdateCurrentIpText();
            PingTargetText.Text = $"Ping {PingTargetIp} ({_currentConfig.Interface}, 最近 0/10 次)";
            PingLatencyText.Text = "无接口 IP";
            PacketLossText.Text = "100%";
            PacketLossText.Foreground = Brushes.Red;
            LastPingResultText.Text = "最近一次: 无接口 IP";
            LastPingResultText.Foreground = Brushes.Red;
            App.Log($"PING {PingTargetIp} 失败: 接口 {_currentConfig.Interface} 无 IPv4 地址，丢包率=100%");
        }

        private void ResetPingHistoryWhenSourceChanges(string sourceIpText)
        {
            if (string.Equals(_lastPingSourceIp, sourceIpText, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _autoModifier?.Reset();
            _pingHistory.Clear();
            _lastPingSourceIp = sourceIpText;
        }

        private void HandlePingRawLine(string line)
        {
            App.Log($"ping.exe raw: {line}");
        }

        private void HandlePingResult(PingResult result)
        {
            if (_isClosing)
            {
                return;
            }

            Dispatcher.Invoke(() =>
            {
                RecordPingResult(result);
                UpdatePingUi(result);
            });
            _autoModifier?.PingResultReceived?.Invoke(result);
        }

        private Task ExecuteAutoModifyAsync()
        {
            return Dispatcher.InvokeAsync(async () =>
            {
                RandomIp();
                await Apply();
            }).Task.Unwrap();
        }

        private void RecordPingResult(PingResult result)
        {
            _pingHistory.Enqueue(result.Success ? result.LatencyMilliseconds : null);
            while (_pingHistory.Count > 10)
            {
                _pingHistory.Dequeue();
            }
        }

        private void UpdatePingUi(PingResult result)
        {
            var successfulPings = _pingHistory.Where(value => value != null).Select(value => value!.Value).ToList();
            int lostPackets = _pingHistory.Count - successfulPings.Count;
            double lossRate = lostPackets * 100.0 / _pingHistory.Count;

            PacketLossText.Text = $"{lossRate:0.#}% ({lostPackets}/{_pingHistory.Count})";
            PacketLossText.Foreground = lostPackets > 0 ? Brushes.Red : Brushes.Black;
            PingLatencyText.Text = successfulPings.Count == 0
                ? "超时"
                : $"{successfulPings.Average():0} ms";
            LastPingResultText.Text = !result.Success
                ? "最近一次: 超时"
                : $"最近一次: {result.LatencyMilliseconds!.Value} ms";
            LastPingResultText.Foreground = result.Success ? Brushes.Gray : Brushes.Red;
            PingTargetText.Text = $"Ping {PingTargetIp} ({_currentConfig.Interface}, 最近 {_pingHistory.Count}/10 次)";
            App.Log(result.Success
                ? $"PING {PingTargetIp} source={_lastPingSourceIp} result=成功 latency={result.LatencyMilliseconds!.Value}ms avg={successfulPings.Average():0}ms loss={lossRate:0.#}% ({lostPackets}/{_pingHistory.Count})"
                : $"PING {PingTargetIp} source={_lastPingSourceIp} result=超时 loss={lossRate:0.#}% ({lostPackets}/{_pingHistory.Count})");

            // 同步更新浮窗
            _floatingWindow?.UpdateInfo(
                _lastPingSourceIp ?? "--",
                PingLatencyText.Text,
                PacketLossText.Text);
        }

        private void RandomIpButton_Click(object sender, RoutedEventArgs e)
        {
            RandomIp();
        }

        private void RandomIp()
        {
            // 将掩码从 int 转为 uint（处理负数情况）
            uint mask = unchecked((uint)_currentConfig.SubnetMask);
            uint gateway = unchecked((uint)_currentConfig.Gateway);

            // 计算网络地址和广播地址
            uint network = gateway & mask;
            uint broadcast = network | ~mask;   // ~mask 得到主机位全 1

            uint firstHost = network + 1;
            uint lastHost = broadcast - 1;

            if (firstHost > lastHost)
                throw new InvalidOperationException("子网内没有可用的主机地址（掩码可能为 255.255.255.255）");

            //andom random = Random.Shared; // 线程安全的随机数生成器
            Random random = new();

            for (int attempt = 0; attempt < 100; attempt++)
            {
                // 生成 [firstHost, lastHost] 范围内的随机 IP
                long range = (long)lastHost - firstHost + 1;
                uint randomIp = (uint)(random.Next((int)range) + firstHost);

                // 避免生成网关本身（可选，验证方法通常也会拒绝，但提前跳过可减少无效尝试）
                if (randomIp == gateway)
                    continue;
                App.Log($"尝试生成随机 IP: {IpAddressHelper.UIntToIp(randomIp)}");
                
                // 调用给定的验证方法
                if (IpValidationService.TryValidateTargetIp(_currentConfig, randomIp, out string error))
                {
                    SetIpFields(randomIp);
                    return;
                }
            }

            throw new Exception($"多次尝试 ({100}) 后仍未生成通过验证的 IP");
        }

        private async void ApplyIpButton_Click(object sender, RoutedEventArgs e)
        {
            await Apply();
        }

        private async Task Apply()
        {
            if (!TryReadIpFromFields(out uint ip))
            {
                MessageBox.Show("请输入完整有效的 IP 地址。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string ipText = IpAddressHelper.UIntToIp(ip);
            if (!IpValidationService.TryValidateTargetIp(_currentConfig, ip, out string validationError))
            {
                StatusText.Text = $"禁止修改为非法 IP：{ipText}";
                MessageBox.Show(
                    $"{validationError} 已禁止修改。",
                    "非法 IP",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            string interfaceName = _currentConfig.Interface?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(interfaceName))
            {
                MessageBox.Show("请先在高级配置中选择网络接口。", "缺少接口", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            await ApplyNetworkConfigAsync(ip, ipText, interfaceName);
        }

        private async Task ApplyNetworkConfigAsync(uint ip, string ipText, string interfaceName)
        {
            string maskText = Config.IntToIp(_currentConfig.SubnetMask);
            string gatewayText = Config.IntToIp(_currentConfig.Gateway);
            string dns1Text = Config.IntToIp(_currentConfig.Dns1);
            string dns2Text = Config.IntToIp(_currentConfig.Dns2);

            ApplyIpButton.IsEnabled = false;
            StatusText.Text = $"正在修改 IP/DNS：{interfaceName} -> {ipText}";
            App.Log($"开始修改网络配置: interface={interfaceName}, ip={ipText}, mask={maskText}, gateway={gatewayText}, dns={dns1Text},{dns2Text}");

            try
            {
                var result = await NetworkConfigService.SetStaticNetworkAsync(interfaceName, ipText, maskText, gatewayText, dns1Text, dns2Text);
                if (!result.Success)
                {
                    StatusText.Text = "修改 IP/DNS 失败";
                    App.Log($"修改网络配置失败: {result.Output}");
                    MessageBox.Show(
                        $"执行 netsh 修改 IP/DNS 失败，请确认程序以管理员权限运行。\n\n{result.Output}",
                        "修改失败",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    return;
                }

                _currentConfig.Ip = unchecked((int)ip);
                _pingHistory.Clear();
                _lastPingSourceIp = null;
                StatusText.Text = $"已修改 IP/DNS：{ipText} / {maskText}，网关 {gatewayText}，DNS {dns1Text}, {dns2Text}";
                App.Log("修改网络配置成功");

                await Task.Delay(500);
                LoadConfig();
                RefreshMainIpView();
                UpdateCurrentIpText();
                await EnsureContinuousPingAsync();
            }
            finally
            {
                ApplyIpButton.IsEnabled = true;
            }
        }

        private async void ElevateButton_Click(object sender, RoutedEventArgs e)
        {
            if (ElevationService.IsRunningAsAdministrator())
            {
                UpdateElevationButtonState();
                StatusText.Text = "当前已管理员运行。";
                App.Log("提权请求被忽略：当前已管理员运行");
                return;
            }

            if (!TryReadIpFromFields(out uint ip))
            {
                MessageBox.Show("请输入完整有效的 IP 地址。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string ipText = IpAddressHelper.UIntToIp(ip);
            StatusText.Text = "正在请求管理员权限...";
            ElevationResult result = ElevationService.RestartAsAdministrator(
                ipText,
                StartupArguments.IsDebugEnabled(),
                out string error);
            switch (result)
            {
                case ElevationResult.Started:
                    App.Log("管理员实例已启动，关闭当前实例");
                    await ShutdownCurrentInstanceAsync("提权成功，关闭当前普通权限实例");
                    break;
                case ElevationResult.Cancelled:
                    StatusText.Text = "已取消提权。";
                    App.Log("用户取消提权");
                    break;
                case ElevationResult.Failed:
                    StatusText.Text = string.IsNullOrWhiteSpace(error)
                        ? "提权失败：管理员实例未启动。"
                        : $"提权失败：{error}";
                    App.Log(StatusText.Text);
                    break;
            }
        }

        private async void OpenConfigWindow_Click(object sender, RoutedEventArgs e)
        {
            LoadConfig();
            RefreshMainIpView();
            UpdateCurrentIpText();
            App.Log("打开高级配置窗口");

            var configWindow = new ConfigWindow(_currentConfig);
            if (configWindow.ShowDialog() == true)
            {
                LoadConfig();
                if (_autoModifier != null)
                {
                    _autoModifier.AutoModifyOnApipa = _currentConfig.AutoModifyOnApipa;
                }
                RefreshMainIpView();
                UpdateCurrentIpText();
                await EnsureContinuousPingAsync();
            }
        }

        private void AutoConfigButton_Click(object sender, RoutedEventArgs e)
        {
            if (_autoModifier == null)
            {
                AutoConfigButton.Content = "初始化失败";
                App.Log("初始化失败, AutoModifier为空");
                return;
            }

            if (!ElevationService.IsRunningAsAdministrator())
            {
                MessageBox.Show("请先以管理员权限运行程序。", "权限不足", MessageBoxButton.OK, MessageBoxImage.Warning);
                AutoConfigButton.Content = "权限不足";
                AutoConfigButton.IsEnabled = false;
                App.Log("初始化失败, 权限不足");
                return;
            }
            _autoModifier.Switch();
            AutoConfigButton.Content = _autoModifier.State ? "停止自动配置" : "开启自动配置";
            AutoConfigButton.Appearance = _autoModifier.State
                ? Wpf.Ui.Controls.ControlAppearance.Success
                : Wpf.Ui.Controls.ControlAppearance.Secondary;
        }

        // ═══════════════════════════════════════════
        // 浮窗模式
        // ═══════════════════════════════════════════
        private void ShowFloatingStandardButton_Click(object sender, RoutedEventArgs e)
        {
            ShowOrSwitchFloatingWindow(FloatingMode.Standard);
        }

        private void ShowFloatingClickThroughButton_Click(object sender, RoutedEventArgs e)
        {
            ShowOrSwitchFloatingWindow(FloatingMode.ClickThrough);
        }

        private void ShowOrSwitchFloatingWindow(FloatingMode mode)
        {
            if (_floatingWindow == null)
            {
                _floatingWindow = new FloatingWindow(mode);
                _floatingWindow.Closed += FloatingWindow_Closed;
                _floatingWindow.Show();

                // 隐藏主窗口
                Hide();

                CreateTrayIcon();
                StatusText.Text = mode == FloatingMode.Standard
                    ? "浮窗已开启：标准模式（可交互、右键关闭）"
                    : "浮窗已开启：穿透模式（鼠标可穿透、托盘控制）";
                App.Log($"浮窗已创建，模式={mode}");

                // 立即推送当前数据
                _floatingWindow.UpdateInfo(
                    _lastPingSourceIp ?? "--",
                    PingLatencyText.Text,
                    PacketLossText.Text);
            }
            else if (_floatingWindow.CurrentMode != mode)
            {
                _floatingWindow.SwitchMode(mode);
                StatusText.Text = mode == FloatingMode.Standard
                    ? "浮窗已切换：标准模式"
                    : "浮窗已切换：穿透模式";
                App.Log($"浮窗已切换模式为 {mode}");
            }
            else
            {
                // 同模式按钮再次点击 → 关闭
                CloseFloatingWindow();
            }
        }

        private void FloatingWindow_Closed(object? sender, EventArgs e)
        {
            _floatingWindow = null;
            RemoveTrayIcon();
            ShowMainWindow();
            StatusText.Text = "浮窗已关闭";
            App.Log("浮窗已关闭（窗口事件）");
        }

        private void CloseFloatingWindow()
        {
            if (_floatingWindow != null)
            {
                _floatingWindow.Closed -= FloatingWindow_Closed;
                _floatingWindow.Close();
                _floatingWindow = null;
            }
            RemoveTrayIcon();
            ShowMainWindow();
            StatusText.Text = "浮窗已关闭";
            App.Log("浮窗已关闭（手动）");
        }

        // ═══════════════════════════════════════════
        // 系统托盘（WinForms NotifyIcon，完全限定名）
        // ═══════════════════════════════════════════
        private void CreateTrayIcon()
        {
            if (_trayIcon != null) return;

            System.Drawing.Icon appIcon;
            try
            {
                appIcon = System.Drawing.Icon.ExtractAssociatedIcon(
                    System.Reflection.Assembly.GetExecutingAssembly().Location)
                    ?? System.Drawing.SystemIcons.Application;
            }
            catch
            {
                appIcon = System.Drawing.SystemIcons.Application;
            }

            var contextMenu = new System.Windows.Forms.ContextMenuStrip();
            contextMenu.Items.Add("返回正常模式", null, (_, _) => ReturnToNormal());
            contextMenu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            contextMenu.Items.Add("退出程序", null, (_, _) => ExitApplication());

            _trayIcon = new System.Windows.Forms.NotifyIcon
            {
                Icon = appIcon,
                Text = "AutoIpModifier - 浮窗模式",
                Visible = true,
                ContextMenuStrip = contextMenu
            };

            _trayIcon.DoubleClick += (_, _) => ReturnToNormal();

            App.Log("系统托盘图标已创建");
        }

        private void RemoveTrayIcon()
        {
            if (_trayIcon == null) return;

            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;

            App.Log("系统托盘图标已移除");
        }

        private void ReturnToNormal()
        {
            CloseFloatingWindow();
            ShowMainWindow();
        }

        private void ShowMainWindow()
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
            ShowInTaskbar = true;
            StatusText.Text = "已返回正常模式";
            App.Log("已返回正常模式");
        }

        private void ExitApplication()
        {
            RemoveTrayIcon();
            _ = ShutdownCurrentInstanceAsync("托盘退出");
        }
    }
}
