using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace AutoIpChanger.Services;

internal static class NetworkAdapterService
{
    public static int? GetSystemIp(string interfaceName, bool allowFallback)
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
            : allowFallback ? adapters : Enumerable.Empty<NetworkInterface>();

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
}
