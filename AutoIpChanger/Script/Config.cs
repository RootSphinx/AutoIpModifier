#nullable enable
using System.Text.Json.Serialization;

namespace AutoIpChanger.Script;

[Serializable]
public class Config
{
    [JsonIgnore]
    public int Ip { get; set; }
    public int SubnetMask { get; set; }
    public int Gateway { get; set; }
    public int Dns1 { get; set; }
    public int Dns2 { get; set; }
    public string Interface { get; set; } = "以太网";
    public List<int> BlackedIp { get; set; } = new List<int>();
    public bool AutoModifyOnApipa { get; set; } = true;
    
    public Config()
    {
        
    }

    public static Config CreateDefault()
    {
        return new Config
        {
            Ip = IpToInt(192, 168, 1, 100),
            SubnetMask = IpToInt(255, 255, 255, 0),
            Gateway = IpToInt(192, 168, 1, 1),
            Dns1 = IpToInt(8, 8, 8, 8),
            Dns2 = IpToInt(8, 8, 4, 4),
            Interface = "以太网",
            BlackedIp = new List<int> { IpToInt(192, 168, 1, 200) }
        };
    }

    public static int IpToInt(byte a, byte b, byte c, byte d)
    {
        return unchecked((a << 24) | (b << 16) | (c << 8) | d);
    }

    public override string ToString()
    {
        string blackedIps = BlackedIp.Count > 0 
            ? string.Join(", ", BlackedIp.Select(IntToIp)) 
            : "空";

        return 
            $"IP: {IntToIp(Ip)}\n" +
            $"子网掩码: {IntToIp(SubnetMask)}\n" +
            $"网关: {IntToIp(Gateway)}\n" +
            $"首选 DNS: {IntToIp(Dns1)}\n" +
            $"备用 DNS: {IntToIp(Dns2)}\n" +
            $"接口: {Interface}\n" +
            $"黑名单 IP: {blackedIps}";
    }
    
    public static string IntToIp(int value)
    {
        byte[] bytes = BitConverter.GetBytes(value);
        if (BitConverter.IsLittleEndian)
            Array.Reverse(bytes);   // 转为大端序
        return $"{bytes[0]}.{bytes[1]}.{bytes[2]}.{bytes[3]}";
    }
}
