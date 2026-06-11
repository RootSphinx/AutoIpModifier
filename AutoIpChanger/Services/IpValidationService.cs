using AutoIpChanger.Script;

namespace AutoIpChanger.Services;

internal static class IpValidationService
{
    public static uint ClampToUsableSubnet(uint currentIp, int subnetMask, int gatewayAddress)
    {
        uint mask = unchecked((uint)subnetMask);
        uint gateway = unchecked((uint)gatewayAddress);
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

        return Math.Min(Math.Max(currentIp, minIp), maxIp);
    }

    public static bool TryValidateTargetIp(Config config, uint ip, out string error)
    {
        uint mask = unchecked((uint)config.SubnetMask);
        uint gateway = unchecked((uint)config.Gateway);
        uint network = gateway & mask;
        uint broadcast = network | ~mask;

        string ipText = IpAddressHelper.UIntToIp(ip);
        string gatewayText = IpAddressHelper.UIntToIp(gateway);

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

        if (config.BlackedIp?.Contains(unchecked((int)ip)) == true)
        {
            error = $"IP {ipText} 在黑名单中。";
            return false;
        }

        error = string.Empty;
        return true;
    }
}
