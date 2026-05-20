using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AutoIpChanger.Script;
using AutoIpChanger.Script.Save;

namespace AutoIpChanger
{
    public partial class MainWindow : Window
    {
        private Config _currentConfig = null!;
        private bool _updatingIpFields;
        private readonly DispatcherTimer _pingTimer;
        private bool _isPinging;
        private readonly Queue<long?> _pingHistory = new();
        private string? _lastPingSourceIp;

        public MainWindow()
        {
            InitializeComponent();

            // 加载或创建默认配置
            LoadConfig();
            if (TryGetStartupIp(out uint startupIp))
            {
                _currentConfig.Ip = unchecked((int)startupIp);
            }

            PopulateIpFields();
            ApplySubnetMaskDisabling();
            ClampIpToSubnetRange();
            UpdateCurrentIpText();
            UpdateElevationButtonState();

            _pingTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            _pingTimer.Tick += async (_, _) => await UpdatePingStatusAsync();
            Closed += (_, _) => _pingTimer.Stop();
            _pingTimer.Start();
            _ = UpdatePingStatusAsync();
            App.Log($"主窗口初始化完成，接口={_currentConfig.Interface}，IP={Config.IntToIp(_currentConfig.Ip)}，网关={Config.IntToIp(_currentConfig.Gateway)}，DNS={Config.IntToIp(_currentConfig.Dns1)},{Config.IntToIp(_currentConfig.Dns2)}");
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

        private void PopulateIpFields()
        {
            if (_currentConfig == null) return;

            byte[] ipBytes = IntToBytes(_currentConfig.Ip);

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

            byte[] maskBytes = IntToBytes(_currentConfig.SubnetMask);

            IpPart1.IsEnabled = maskBytes[0] != 255;
            IpPart2.IsEnabled = maskBytes[1] != 255;
            IpPart3.IsEnabled = maskBytes[2] != 255;
            IpPart4.IsEnabled = maskBytes[3] != 255;
        }

        // 自动跳转逻辑：输入满3位或粘贴后移动焦点
        private void IpPart_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_updatingIpFields) return;

            var textBox = sender as TextBox;
            if (textBox == null) return;

            // 移除非法字符（非数字）
            string text = textBox.Text;
            string digits = new string(text.Where(char.IsDigit).ToArray());
            if (digits != text)
            {
                SetTextBoxValue(textBox, digits);
            }

            if (int.TryParse(digits, out int octet) && octet > 255)
            {
                SetTextBoxValue(textBox, "255");
            }

            ClampIpToSubnetRange();

            // 如果当前输入长度达到3，自动跳转下一个可用输入框
            if (textBox.Text.Length == 3)
            {
                MoveToNextEnabledInput(textBox);
            }
        }

        // 键盘事件：空格跳转、Tab 默认支持，但需配合禁用空格输入
        private void IpPart_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var textBox = sender as TextBox;
            if (textBox == null) return;

            switch (e.Key)
            {
                case Key.Space:
                    // 空格键：跳过当前输入框（不输入空格）
                    e.Handled = true;
                    MoveToNextEnabledInput(textBox);
                    break;

                case Key.Tab:
                    // Tab 默认行为即可，但需确保焦点停在可用输入框上
                    // 可通过处理 Tab 键手动控制顺序（可选）
                    break;

                case Key.OemPeriod:
                case Key.Decimal:
                    // 点号：也跳转到下一个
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

            // 寻找下一个启用的输入框
            for (int i = idx + 1; i < order.Count; i++)
            {
                if (order[i].IsEnabled)
                {
                    order[i].Focus();
                    order[i].SelectAll();
                    return;
                }
            }
            // 如果没有下一个，可考虑将焦点移到其他控件
        }

        private void ClampIpToSubnetRange()
        {
            if (_currentConfig == null || !TryReadIpFromFields(out uint currentIp)) return;

            uint mask = unchecked((uint)_currentConfig.SubnetMask);
            uint gateway = unchecked((uint)_currentConfig.Gateway);
            uint network = gateway & mask;
            uint broadcast = network | ~mask;

            uint minIp = network;
            uint maxIp = broadcast;
            if (broadcast - network > 1)
            {
                minIp = network + 1;
                maxIp = broadcast - 1;
            }

            if (minIp == gateway && minIp < maxIp)
            {
                minIp++;
            }
            else if (maxIp == gateway && maxIp > minIp)
            {
                maxIp--;
            }

            uint clampedIp = Math.Min(Math.Max(currentIp, minIp), maxIp);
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

        private static bool TryParseIp(string value, out uint ip)
        {
            ip = 0;
            string[] parts = value.Split('.');
            if (parts.Length != 4)
            {
                return false;
            }

            foreach (string part in parts)
            {
                if (!byte.TryParse(part, out byte octet))
                {
                    return false;
                }

                ip = (ip << 8) | octet;
            }

            return true;
        }

        private static bool TryGetStartupIp(out uint ip)
        {
            ip = 0;
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 1; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "--ip", StringComparison.OrdinalIgnoreCase))
                {
                    return TryParseIp(args[i + 1], out ip);
                }
            }

            return false;
        }

        private bool TryValidateTargetIp(uint ip, out string error)
        {
            uint mask = unchecked((uint)_currentConfig.SubnetMask);
            uint gateway = unchecked((uint)_currentConfig.Gateway);
            uint network = gateway & mask;
            uint broadcast = network | ~mask;

            string ipText = UIntToIp(ip);
            string gatewayText = UIntToIp(gateway);

            if ((ip & mask) != network)
            {
                error = $"IP {ipText} 与网关 {gatewayText} 不在同一子网。";
                return false;
            }

            if (ip == gateway)
            {
                error = $"IP {ipText} 与网关地址冲突。";
                return false;
            }

            if (broadcast - network > 1)
            {
                if (ip == network)
                {
                    error = $"IP {ipText} 是网络地址，不能使用。";
                    return false;
                }

                if (ip == broadcast)
                {
                    error = $"IP {ipText} 是广播地址，不能使用。";
                    return false;
                }
            }

            if (_currentConfig.BlackedIp?.Contains(unchecked((int)ip)) == true)
            {
                error = $"IP {ipText} 在黑名单中。";
                return false;
            }

            error = string.Empty;
            return true;
        }

        private void SetIpFields(uint ip)
        {
            byte[] bytes = UIntToBytes(ip);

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

        private static byte[] IntToBytes(int value)
        {
            return UIntToBytes(unchecked((uint)value));
        }

        private static byte[] UIntToBytes(uint value)
        {
            return
            [
                (byte)(value >> 24),
                (byte)(value >> 16),
                (byte)(value >> 8),
                (byte)value
            ];
        }

        private static string UIntToIp(uint value)
        {
            byte[] bytes = UIntToBytes(value);
            return $"{bytes[0]}.{bytes[1]}.{bytes[2]}.{bytes[3]}";
        }

        private static bool IsRunningAsAdministrator()
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            WindowsPrincipal principal = new(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }

        private void UpdateElevationButtonState()
        {
            if (IsRunningAsAdministrator())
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
            int? systemIp = GetSystemIp(_currentConfig.Interface, allowFallback: true);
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

            int? systemIp = GetSystemIp(_currentConfig.Interface, allowFallback: false);
            CurrentIpText.Text = systemIp == null
                ? $"当前 IP: 无接口 IP ({_currentConfig.Interface})"
                : $"当前 IP: {Config.IntToIp(systemIp.Value)}";
        }

        private static int? GetSystemIp(string interfaceName, bool allowFallback)
        {
            var adapters = NetworkInterface.GetAllNetworkInterfaces()
                .Where(adapter =>
                    adapter.OperationalStatus == OperationalStatus.Up &&
                    adapter.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    adapter.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .ToList();

            var matchedAdapter = adapters.FirstOrDefault(adapter =>
                string.Equals(adapter.Name, interfaceName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(adapter.Description, interfaceName, StringComparison.OrdinalIgnoreCase));

            var orderedAdapters = matchedAdapter != null
                ? new[] { matchedAdapter }.AsEnumerable()
                : allowFallback ? adapters : [];

            foreach (var adapter in orderedAdapters)
            {
                var address = adapter.GetIPProperties().UnicastAddresses
                    .FirstOrDefault(ip =>
                        ip.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(ip.Address));

                if (address != null)
                {
                    byte[] bytes = address.Address.GetAddressBytes();
                    return unchecked((bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3]);
                }
            }

            return null;
        }

        private async Task UpdatePingStatusAsync()
        {
            if (_isPinging) return;

            _isPinging = true;
            try
            {
                const int timeoutMilliseconds = 1000;
                int? sourceIp = GetSystemIp(_currentConfig.Interface, allowFallback: false);

                PingTargetText.Text = $"Ping 8.8.8.8 ({_currentConfig.Interface})";
                if (sourceIp == null)
                {
                    _pingHistory.Clear();
                    _lastPingSourceIp = null;
                    UpdateCurrentIpText();
                    PingLatencyText.Text = "无接口 IP";
                    PacketLossText.Text = "100%";
                    PacketLossText.Foreground = Brushes.Red;
                    LastPingResultText.Text = "最近一次: 无接口 IP";
                    LastPingResultText.Foreground = Brushes.Red;
                    App.Log($"PING 8.8.8.8 失败: 接口 {_currentConfig.Interface} 无 IPv4 地址，丢包率=100%");
                    return;
                }

                string sourceIpText = Config.IntToIp(sourceIp.Value);
                CurrentIpText.Text = $"当前 IP: {sourceIpText}";
                if (!string.Equals(_lastPingSourceIp, sourceIpText, StringComparison.OrdinalIgnoreCase))
                {
                    _pingHistory.Clear();
                    _lastPingSourceIp = sourceIpText;
                }

                long? roundTrip = await PingWithSourceAsync(sourceIpText, "8.8.8.8", timeoutMilliseconds);
                _pingHistory.Enqueue(roundTrip);
                while (_pingHistory.Count > 10)
                {
                    _pingHistory.Dequeue();
                }

                var successfulPings = _pingHistory.Where(value => value != null).Select(value => value!.Value).ToList();
                int lostPackets = _pingHistory.Count - successfulPings.Count;
                double lossRate = lostPackets * 100.0 / _pingHistory.Count;

                PacketLossText.Text = $"{lossRate:0.#}% ({lostPackets}/{_pingHistory.Count})";
                PacketLossText.Foreground = lostPackets > 0 ? Brushes.Red : Brushes.Black;
                PingLatencyText.Text = successfulPings.Count == 0
                    ? "超时"
                    : $"{successfulPings.Average():0} ms";
                LastPingResultText.Text = roundTrip == null
                    ? "最近一次: 超时"
                    : $"最近一次: {roundTrip.Value} ms";
                LastPingResultText.Foreground = roundTrip == null ? Brushes.Red : Brushes.Gray;
                PingTargetText.Text = $"Ping 8.8.8.8 ({_currentConfig.Interface}, 最近 {_pingHistory.Count}/10 次)";
                App.Log(roundTrip == null
                    ? $"PING 8.8.8.8 source={sourceIpText} result=超时 loss={lossRate:0.#}% ({lostPackets}/{_pingHistory.Count})"
                    : $"PING 8.8.8.8 source={sourceIpText} result=成功 latency={roundTrip.Value}ms avg={successfulPings.Average():0}ms loss={lossRate:0.#}% ({lostPackets}/{_pingHistory.Count})");
            }
            finally
            {
                _isPinging = false;
            }
        }

        private static async Task<long?> PingWithSourceAsync(string sourceIp, string targetIp, int timeoutMilliseconds)
        {
            try
            {
                using var process = new Process();
                process.StartInfo.FileName = "ping.exe";
                process.StartInfo.UseShellExecute = false;
                process.StartInfo.CreateNoWindow = true;
                process.StartInfo.RedirectStandardOutput = true;
                process.StartInfo.RedirectStandardError = true;
                process.StartInfo.ArgumentList.Add("-n");
                process.StartInfo.ArgumentList.Add("1");
                process.StartInfo.ArgumentList.Add("-w");
                process.StartInfo.ArgumentList.Add(timeoutMilliseconds.ToString());
                process.StartInfo.ArgumentList.Add("-S");
                process.StartInfo.ArgumentList.Add(sourceIp);
                process.StartInfo.ArgumentList.Add(targetIp);

                process.Start();
                string output = await process.StandardOutput.ReadToEndAsync();
                string error = await process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                string text = output + Environment.NewLine + error;
                App.Log($"ping.exe exit={process.ExitCode} source={sourceIp} target={targetIp}:{Environment.NewLine}{text.Trim()}");

                if (process.ExitCode != 0)
                {
                    return null;
                }

                Match match = Regex.Match(text, @"(?:time|时间)[=<]\s*(\d+)\s*ms|(\d+)\s*ms", RegexOptions.IgnoreCase);
                if (!match.Success)
                {
                    return null;
                }

                string value = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
                return long.TryParse(value, out long milliseconds) ? milliseconds : null;
            }
            catch
            {
                return null;
            }
        }

        private async void ApplyIpButton_Click(object sender, RoutedEventArgs e)
        {
            if (!TryReadIpFromFields(out uint ip))
            {
                MessageBox.Show("请输入完整有效的 IP 地址。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string ipText = UIntToIp(ip);
            if (!TryValidateTargetIp(ip, out string validationError))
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

            string maskText = Config.IntToIp(_currentConfig.SubnetMask);
            string gatewayText = Config.IntToIp(_currentConfig.Gateway);
            string dns1Text = Config.IntToIp(_currentConfig.Dns1);
            string dns2Text = Config.IntToIp(_currentConfig.Dns2);

            ApplyIpButton.IsEnabled = false;
            StatusText.Text = $"正在修改 IP/DNS：{interfaceName} -> {ipText}";
            App.Log($"开始修改网络配置: interface={interfaceName}, ip={ipText}, mask={maskText}, gateway={gatewayText}, dns={dns1Text},{dns2Text}");

            try
            {
                var result = await SetStaticNetworkAsync(interfaceName, ipText, maskText, gatewayText, dns1Text, dns2Text);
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
                RefreshSystemIp();
                PopulateIpFields();
                UpdateCurrentIpText();
                await UpdatePingStatusAsync();
            }
            finally
            {
                ApplyIpButton.IsEnabled = true;
            }
        }

        private void ElevateButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsRunningAsAdministrator())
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

            string? executablePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(executablePath))
            {
                StatusText.Text = "提权失败：无法获取当前程序路径。";
                return;
            }

            string ipText = UIntToIp(ip);
            try
            {
                using var process = new Process();
                process.StartInfo.FileName = executablePath;
                process.StartInfo.UseShellExecute = true;
                process.StartInfo.Verb = "runas";
                process.StartInfo.Arguments = $"--ip {ipText}";

                StatusText.Text = "正在请求管理员权限...";
                App.Log($"请求管理员权限重启: {executablePath} --ip {ipText}");
                if (process.Start())
                {
                    App.Log("管理员实例已启动，关闭当前实例");
                    Close();
                }
                else
                {
                    StatusText.Text = "提权失败：管理员实例未启动。";
                }
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                StatusText.Text = "已取消提权。";
                App.Log("用户取消提权");
            }
            catch (Exception ex)
            {
                StatusText.Text = $"提权失败：{ex.Message}";
                App.Log($"提权失败: {ex.Message}");
            }
        }

        private static async Task<(bool Success, string Output)> SetStaticNetworkAsync(
            string interfaceName,
            string ip,
            string subnetMask,
            string gateway,
            string dns1,
            string dns2)
        {
            var outputs = new List<string>();

            var addressResult = await RunNetshAsync(
                "interface",
                "ip",
                "set",
                "address",
                $"name={interfaceName}",
                "static",
                ip,
                subnetMask,
                gateway);
            outputs.Add($"set address: {addressResult.Output}");
            App.Log($"netsh set address success={addressResult.Success}: {addressResult.Output}");
            if (!addressResult.Success)
            {
                return (false, string.Join(Environment.NewLine, outputs));
            }

            var dns1Result = await RunNetshAsync(
                "interface",
                "ip",
                "set",
                "dns",
                $"name={interfaceName}",
                "static",
                $"addr={dns1}");
            outputs.Add($"set dns: {dns1Result.Output}");
            App.Log($"netsh set dns success={dns1Result.Success}: {dns1Result.Output}");
            if (!dns1Result.Success)
            {
                return (false, string.Join(Environment.NewLine, outputs));
            }

            if (!string.Equals(dns2, "0.0.0.0", StringComparison.Ordinal))
            {
                var dns2Result = await RunNetshAsync(
                    "interface",
                    "ip",
                    "add",
                    "dns",
                    $"name={interfaceName}",
                    $"addr={dns2}",
                    "index=2");
                outputs.Add($"add dns: {dns2Result.Output}");
                App.Log($"netsh add dns success={dns2Result.Success}: {dns2Result.Output}");
                if (!dns2Result.Success)
                {
                    return (false, string.Join(Environment.NewLine, outputs));
                }
            }

            return (true, string.Join(Environment.NewLine, outputs));
        }

        private static async Task<(bool Success, string Output)> RunNetshAsync(params string[] arguments)
        {
            try
            {
                using var process = new Process();
                process.StartInfo.FileName = "netsh.exe";
                process.StartInfo.UseShellExecute = false;
                process.StartInfo.CreateNoWindow = true;
                process.StartInfo.RedirectStandardOutput = true;
                process.StartInfo.RedirectStandardError = true;

                foreach (string argument in arguments)
                {
                    process.StartInfo.ArgumentList.Add(argument);
                }

                App.Log($"执行 netsh {string.Join(" ", arguments)}");
                process.Start();
                string output = await process.StandardOutput.ReadToEndAsync();
                string error = await process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();

                string text = (output + Environment.NewLine + error).Trim();
                return (process.ExitCode == 0, text);
            }
            catch (Exception ex)
            {
                App.Log($"执行 netsh 异常: {ex.Message}");
                return (false, ex.Message);
            }
        }

        // 打开配置窗口
        private void OpenConfigWindow_Click(object sender, RoutedEventArgs e)
        {
            LoadConfig();
            PopulateIpFields();
            ApplySubnetMaskDisabling();
            ClampIpToSubnetRange();
            UpdateCurrentIpText();
            App.Log("打开高级配置窗口");

            var configWindow = new ConfigWindow(_currentConfig);
            if (configWindow.ShowDialog() == true)
            {
                // 配置已保存，重新加载以刷新主窗口状态
                LoadConfig();
                PopulateIpFields();
                ApplySubnetMaskDisabling();
                ClampIpToSubnetRange();
                UpdateCurrentIpText();
            }
        }
    }
}
