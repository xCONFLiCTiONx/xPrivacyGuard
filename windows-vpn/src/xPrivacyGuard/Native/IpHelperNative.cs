using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace xPrivacyGuard.Native;

/// <summary>
/// Direct Win32 IP Helper (iphlpapi.dll) and DNS Client (dnsapi.dll) P/Invoke bindings.
/// Installing /32 split-tunnel routes via CreateIpForwardEntry2 takes ~50 microseconds
/// instead of ~150ms per netsh.exe process spawn, eliminating the DNS-to-SYN routing race.
/// </summary>
internal static class IpHelperNative
{
    internal const ushort AfInet = 2;
    internal const uint ErrorSuccess = 0;
    internal const uint ErrorObjectAlreadyExists = 5010;
    internal const int MibIpProtoNetMgmt = 3;

    [StructLayout(LayoutKind.Explicit, Size = 28)]
    internal struct SockAddrInet
    {
        [FieldOffset(0)] public ushort Family;
        [FieldOffset(2)] public ushort Port;
        [FieldOffset(4)] public uint Ipv4Addr; // network byte order
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct IpAddressPrefix
    {
        public SockAddrInet Prefix;
        public byte PrefixLength;
        private byte _pad1;
        private byte _pad2;
        private byte _pad3;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MibIpForwardRow2
    {
        public ulong InterfaceLuid;
        public uint InterfaceIndex;
        public IpAddressPrefix DestinationPrefix;
        public SockAddrInet NextHop;
        public byte SitePrefixLength;
        private byte _pad1;
        private byte _pad2;
        private byte _pad3;
        public uint ValidLifetime;
        public uint PreferredLifetime;
        public uint Metric;
        public int Protocol;
        public byte Loopback;
        public byte AutoconfigureAddress;
        public byte Publish;
        public byte Immortal;
        public uint Age;
        public int Origin;
    }

    [DllImport("iphlpapi.dll")]
    internal static extern void InitializeIpForwardEntry(out MibIpForwardRow2 row);

    [DllImport("iphlpapi.dll")]
    internal static extern uint CreateIpForwardEntry2(ref MibIpForwardRow2 row);

    [DllImport("iphlpapi.dll")]
    internal static extern uint DeleteIpForwardEntry2(ref MibIpForwardRow2 row);

    [DllImport("iphlpapi.dll")]
    internal static extern uint ConvertInterfaceGuidToLuid(ref Guid interfaceGuid, out ulong interfaceLuid);

    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DnsFlushResolverCache();

    internal static bool TryCreateHostRouteV4(
        string destinationIpv4,
        string nextHopIpv4,
        int interfaceIndex,
        uint metric,
        out MibIpForwardRow2 row,
        out uint win32Error)
    {
        row = default;
        win32Error = 0;

        if (interfaceIndex <= 0
            || !IPAddress.TryParse(destinationIpv4, out var destIp)
            || destIp.AddressFamily != AddressFamily.InterNetwork
            || !IPAddress.TryParse(nextHopIpv4, out var gwIp)
            || gwIp.AddressFamily != AddressFamily.InterNetwork)
        {
            win32Error = 87; // ERROR_INVALID_PARAMETER
            return false;
        }

        InitializeIpForwardEntry(out row);
        row.InterfaceIndex = (uint)interfaceIndex;
        row.DestinationPrefix.Prefix.Family = AfInet;
        row.DestinationPrefix.Prefix.Ipv4Addr = BitConverter.ToUInt32(destIp.GetAddressBytes(), 0);
        row.DestinationPrefix.PrefixLength = 32;
        row.NextHop.Family = AfInet;
        row.NextHop.Ipv4Addr = BitConverter.ToUInt32(gwIp.GetAddressBytes(), 0);
        row.Metric = metric;
        row.Protocol = MibIpProtoNetMgmt;

        win32Error = CreateIpForwardEntry2(ref row);
        return win32Error is ErrorSuccess or ErrorObjectAlreadyExists;
    }

    internal static void TryDeleteRoute(MibIpForwardRow2 row)
    {
        try { _ = DeleteIpForwardEntry2(ref row); } catch { }
    }

    internal static void FlushDnsCache()
    {
        try { _ = DnsFlushResolverCache(); } catch { }
    }
}
