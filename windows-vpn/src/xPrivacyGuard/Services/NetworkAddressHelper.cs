using System.Net;
using System.Net.Sockets;

namespace xPrivacyGuard.Services;

/// <summary>
/// IP/CIDR parsing and address-classification helpers ensuring local/LAN/CGNAT ranges
/// are never hijacked by dynamic public bypass routes.
/// </summary>
public static class NetworkAddressHelper
{
    public static bool TryParseIpOrCidr(
        string? raw,
        out IPAddress networkAddress,
        out int prefixLength,
        out string normalized)
    {
        networkAddress = IPAddress.None;
        prefixLength = 0;
        normalized = "";

        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var trimmed = raw.Trim();
        var slash = trimmed.IndexOf('/');
        string ipPart;
        int? parsedPrefix = null;

        if (slash >= 0)
        {
            ipPart = trimmed[..slash].Trim();
            var prefixPart = trimmed[(slash + 1)..].Trim();
            if (!int.TryParse(prefixPart, out var p))
                return false;
            parsedPrefix = p;
        }
        else
        {
            ipPart = trimmed;
        }

        // Strip IPv6 zone index if present
        var zoneIdx = ipPart.IndexOf('%');
        if (zoneIdx >= 0)
            ipPart = ipPart[..zoneIdx];

        if (!IPAddress.TryParse(ipPart, out var parsedIp))
            return false;

        if (parsedIp.AddressFamily == AddressFamily.InterNetwork)
        {
            var p = parsedPrefix ?? 32;
            if (p < 0 || p > 32)
                return false;

            var bytes = parsedIp.GetAddressBytes();
            uint addr = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
            uint mask = p == 0 ? 0u : 0xFFFFFFFFu << (32 - p);
            uint masked = addr & mask;

            var maskedBytes = new[]
            {
                (byte)((masked >> 24) & 0xFF),
                (byte)((masked >> 16) & 0xFF),
                (byte)((masked >> 8) & 0xFF),
                (byte)(masked & 0xFF)
            };

            networkAddress = new IPAddress(maskedBytes);
            prefixLength = p;
            normalized = $"{networkAddress}/{p}";
            return true;
        }

        if (parsedIp.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var p = parsedPrefix ?? 128;
            if (p < 0 || p > 128)
                return false;

            var bytes = parsedIp.GetAddressBytes();
            var fullBytes = p / 8;
            var remBits = p % 8;

            for (var i = fullBytes + (remBits > 0 ? 1 : 0); i < 16; i++)
                bytes[i] = 0;

            if (remBits > 0 && fullBytes < 16)
            {
                byte bitMask = (byte)(0xFF << (8 - remBits));
                bytes[fullBytes] &= bitMask;
            }

            networkAddress = new IPAddress(bytes);
            prefixLength = p;
            normalized = $"{networkAddress}/{p}";
            return true;
        }

        return false;
    }

    public static bool IsPrivateOrLocalAddress(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 0                                    // 0.0.0.0/8
                   || b[0] == 10                                // 10.0.0.0/8
                   || b[0] == 127                               // 127.0.0.0/8
                   || (b[0] == 169 && b[1] == 254)              // 169.254.0.0/16
                   || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) // 172.16.0.0/12
                   || (b[0] == 192 && b[1] == 168)              // 192.168.0.0/16
                   || b[0] >= 224;                              // 224.0.0.0/4 multicast + 240/4 reserved/broadcast
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (IPAddress.IPv6Any.Equals(ip) || IPAddress.IPv6Loopback.Equals(ip))
                return true;

            var b = ip.GetAddressBytes();
            // fe80::/10 link-local
            if (b[0] == 0xFE && (b[1] & 0xC0) == 0x80) return true;
            // fc00::/7 ULA (includes fd88::)
            if ((b[0] & 0xFE) == 0xFC) return true;
            // ff00::/8 multicast
            if (b[0] == 0xFF) return true;
        }

        return false;
    }

    public static bool IsPublicRoutableIpv4(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork)
            return false;

        if (IsPrivateOrLocalAddress(ip))
            return false;

        // Exclude CGNAT 100.64.0.0/10 (used by WARP/Tailscale virtual interfaces)
        var b = ip.GetAddressBytes();
        if (b[0] == 100 && b[1] >= 64 && b[1] <= 127)
            return false;

        return true;
    }
}
