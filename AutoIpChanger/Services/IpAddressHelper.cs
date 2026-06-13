namespace AutoIpChanger.Services;

internal static class IpAddressHelper
{
    public static byte[] IntToBytes(int value)
    {
        return UIntToBytes(unchecked((uint)value));
    }

    public static byte[] UIntToBytes(uint value)
    {
        return new byte[]
        {
            (byte)(value >> 24),
            (byte)(value >> 16),
            (byte)(value >> 8),
            (byte)value
        };
    }

    public static string UIntToIp(uint value)
    {
        byte[] bytes = UIntToBytes(value);
        return $"{bytes[0]}.{bytes[1]}.{bytes[2]}.{bytes[3]}";
    }

    public static bool TryParseIp(string value, out uint ip)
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
}
