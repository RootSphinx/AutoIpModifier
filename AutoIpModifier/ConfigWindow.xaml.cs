using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using AutoIpChanger.Script;
using AutoIpChanger.Script.Save;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace AutoIpChanger
{
    public partial class ConfigWindow : Wpf.Ui.Controls.FluentWindow
    {
        private Config _originalConfig;

        public ConfigWindow(Config existingConfig)
        {
            InitializeComponent();
            _originalConfig = existingConfig;
            PopulateInterfaces();
            PopulateFields();
        }

        private void PopulateFields()
        {
            if (_originalConfig == null) return;

            // SubnetMask
            var mask = IntToBytes(_originalConfig.SubnetMask);
            Mask1.Text = mask[0].ToString(); Mask2.Text = mask[1].ToString();
            Mask3.Text = mask[2].ToString(); Mask4.Text = mask[3].ToString();

            // Gateway
            var gw = IntToBytes(_originalConfig.Gateway);
            Gw1.Text = gw[0].ToString(); Gw2.Text = gw[1].ToString();
            Gw3.Text = gw[2].ToString(); Gw4.Text = gw[3].ToString();

            // DNS1
            var dns1 = IntToBytes(_originalConfig.Dns1);
            Dns11.Text = dns1[0].ToString(); Dns12.Text = dns1[1].ToString();
            Dns13.Text = dns1[2].ToString(); Dns14.Text = dns1[3].ToString();

            // DNS2
            var dns2 = IntToBytes(_originalConfig.Dns2);
            Dns21.Text = dns2[0].ToString(); Dns22.Text = dns2[1].ToString();
            Dns23.Text = dns2[2].ToString(); Dns24.Text = dns2[3].ToString();

            // Interface
            SelectInterface(_originalConfig.Interface);

            // APIPA auto-modify toggle
            ApipaToggle.IsChecked = _originalConfig.AutoModifyOnApipa;

            // BlackedIp
            BlackIpList.Items.Clear();
            foreach (var ipInt in _originalConfig.BlackedIp ?? new List<int>())
            {
                var bytes = IntToBytes(ipInt);
                BlackIpList.Items.Add($"{bytes[0]}.{bytes[1]}.{bytes[2]}.{bytes[3]}");
            }
        }

        // 工具：整数转4字节（大端）
        private byte[] IntToBytes(int value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            if (BitConverter.IsLittleEndian)
                Array.Reverse(bytes);
            return bytes;
        }

        // 工具：从4个TextBox生成整数（有错误处理）
        private int? BytesFromTextBoxes(TextBox a, TextBox b, TextBox c, TextBox d)
        {
            if (byte.TryParse(a.Text, out byte aa) &&
                byte.TryParse(b.Text, out byte bb) &&
                byte.TryParse(c.Text, out byte cc) &&
                byte.TryParse(d.Text, out byte dd))
            {
                return (aa << 24) | (bb << 16) | (cc << 8) | dd;
            }
            return null;
        }

        private void IpOctet_TextChanged(object sender, TextChangedEventArgs e)
        {
            // 限制只能输入数字（可选，已通过MaxLength和Parse保证）
        }

        private void PopulateInterfaces()
        {
            InterfaceBox.Items.Clear();

            var names = NetworkInterface.GetAllNetworkInterfaces()
                .Where(adapter =>
                    adapter.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    adapter.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .OrderByDescending(adapter => adapter.OperationalStatus == OperationalStatus.Up)
                .ThenBy(adapter => adapter.Name)
                .Select(adapter => adapter.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (string name in names)
            {
                InterfaceBox.Items.Add(name);
            }
        }

        private void SelectInterface(string interfaceName)
        {
            if (string.IsNullOrWhiteSpace(interfaceName)) return;

            foreach (string item in InterfaceBox.Items)
            {
                if (string.Equals(item, interfaceName, StringComparison.OrdinalIgnoreCase))
                {
                    InterfaceBox.SelectedItem = item;
                    return;
                }
            }

            InterfaceBox.Items.Add(interfaceName);
            InterfaceBox.SelectedItem = interfaceName;
        }

        private void AddBlackIp_Click(object sender, RoutedEventArgs e)
        {
            string ipStr = NewBlackIpBox.Text.Trim();
            if (string.IsNullOrEmpty(ipStr)) return;

            string[] parts = ipStr.Split('.');
            if (parts.Length == 4 &&
                byte.TryParse(parts[0], out byte a) &&
                byte.TryParse(parts[1], out byte b) &&
                byte.TryParse(parts[2], out byte c) &&
                byte.TryParse(parts[3], out byte d))
            {
                int ipInt = (a << 24) | (b << 16) | (c << 8) | d;
                BlackIpList.Items.Add($"{a}.{b}.{c}.{d}");
                NewBlackIpBox.Clear();
            }
            else
            {
                MessageBox.Show("请输入有效的 IP 地址，如 192.168.1.100", "格式错误", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void RemoveBlackIp_Click(object sender, RoutedEventArgs e)
        {
            if (BlackIpList.SelectedItem != null)
                BlackIpList.Items.Remove(BlackIpList.SelectedItem);
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            // 收集所有字段并构建 Config 对象
            var config = new Config
            {
                Ip = _originalConfig?.Ip ?? 0
            };

            // SubnetMask
            int? mask = BytesFromTextBoxes(Mask1, Mask2, Mask3, Mask4);
            if (mask == null) { ShowError("子网掩码"); return; }
            config.SubnetMask = mask.Value;

            // Gateway
            int? gw = BytesFromTextBoxes(Gw1, Gw2, Gw3, Gw4);
            if (gw == null) { ShowError("网关"); return; }
            config.Gateway = gw.Value;

            // DNS1
            int? dns1 = BytesFromTextBoxes(Dns11, Dns12, Dns13, Dns14);
            if (dns1 == null) { ShowError("首选 DNS"); return; }
            config.Dns1 = dns1.Value;

            // DNS2
            int? dns2 = BytesFromTextBoxes(Dns21, Dns22, Dns23, Dns24);
            if (dns2 == null) { ShowError("备用 DNS"); return; }
            config.Dns2 = dns2.Value;

            // Interface
            config.Interface = InterfaceBox.SelectedItem?.ToString()?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(config.Interface))
            {
                MessageBox.Show("请选择网络接口名称", "必填项", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // APIPA auto-modify
            config.AutoModifyOnApipa = ApipaToggle.IsChecked == true;

            // BlackedIp
            config.BlackedIp = new List<int>();
            foreach (string item in BlackIpList.Items)
            {
                string[] parts = item.Split('.');
                if (parts.Length == 4 &&
                    byte.TryParse(parts[0], out byte a) &&
                    byte.TryParse(parts[1], out byte b) &&
                    byte.TryParse(parts[2], out byte c) &&
                    byte.TryParse(parts[3], out byte d))
                {
                    config.BlackedIp.Add((a << 24) | (b << 16) | (c << 8) | d);
                }
            }

            // 调用保存
            JsonSaver.Save(config);
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void ShowError(string fieldName)
        {
            MessageBox.Show($"请输入有效的 {fieldName}（每个字段为0-255）", "输入错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
