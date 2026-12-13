using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace xPrivacyGuard.Services;

public sealed record DnsQuestion(string QName, ushort QType, ushort QClass, int QuestionEndOffset);

public static class PacketInspector
{
    private const byte ProtoIcmp = 1;
    private const byte ProtoUdp = 17;

    /// <summary>
    /// Fast zero-allocation check for packets addressed to RFC1918, loopback, link-local,
    /// multicast, or IPv6 ULA/link-local destinations so private LAN / xServer traffic
    /// is never sent out over the Cloudflare MASQUE tunnel.
    /// </summary>
    public static bool IsPrivateOrLocalDestination(byte[] packet, int length)
    {
        if (length < 20 || length > packet.Length) return false;
        var version = (packet[0] >> 4) & 0x0F;
        if (version == 4)
        {
            var b0 = packet[16];
            var b1 = packet[17];
            return b0 == 0
                   || b0 == 10
                   || b0 == 127
                   || (b0 == 169 && b1 == 254)
                   || (b0 == 172 && b1 >= 16 && b1 <= 31)
                   || (b0 == 192 && b1 == 168)
                   || b0 >= 224;
        }
        if (version == 6)
        {
            if (length < 40) return false;
            var b0 = packet[24];
            var b1 = packet[25];
            // fe80::/10 link-local
            if (b0 == 0xFE && (b1 & 0xC0) == 0x80) return true;
            // fc00::/7 ULA (includes fd00::/8)
            if ((b0 & 0xFE) == 0xFC) return true;
            // ff00::/8 multicast
            if (b0 == 0xFF) return true;
            // :: and ::1 loopback
            var anyNonZero = false;
            for (var i = 24; i < 39; i++)
            {
                if (packet[i] != 0)
                {
                    anyNonZero = true;
                    break;
                }
            }
            if (!anyNonZero && (packet[39] == 0 || packet[39] == 1)) return true;
        }
        return false;
    }

    public static (string QName, byte[] DnsQueryPayload)? ParseOutboundDnsQuery(byte[] packet, int length)
    {
        if (length < 40 || length > packet.Length) return null;
        try
        {
            var version = (packet[0] >> 4) & 0x0F;
            int udpOffset;
            if (version == 4)
            {
                var ihl = (packet[0] & 0x0F) * 4;
                if (ihl < 20 || length < ihl + 20 || packet[9] != ProtoUdp) return null;
                udpOffset = ihl;
            }
            else if (version == 6)
            {
                if (length < 60 || packet[6] != ProtoUdp) return null;
                udpOffset = 40;
            }
            else return null;

            var dstPort = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(udpOffset + 2, 2));
            if (dstPort != 53) return null;

            var dnsOffset = udpOffset + 8;
            var dnsLen = length - dnsOffset;
            if (dnsLen < 17) return null;

            var q = ParseDnsQuestion(packet, dnsOffset, dnsLen);
            if (q is null) return null;

            var rawDns = new byte[dnsLen];
            Buffer.BlockCopy(packet, dnsOffset, rawDns, 0, dnsLen);
            return (q.QName, rawDns);
        }
        catch
        {
            return null;
        }
    }

    public static (string QName, ushort QType, List<string> Ipv4Answers)? ParseInboundDnsResponse(byte[] packet, int length)
    {
        if (length < 40 || length > packet.Length) return null;
        try
        {
            var version = (packet[0] >> 4) & 0x0F;
            int udpOffset;
            if (version == 4)
            {
                var ihl = (packet[0] & 0x0F) * 4;
                if (ihl < 20 || length < ihl + 20 || packet[9] != ProtoUdp) return null;
                udpOffset = ihl;
            }
            else if (version == 6)
            {
                if (length < 60 || packet[6] != ProtoUdp) return null;
                udpOffset = 40;
            }
            else return null;

            var srcPort = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(udpOffset, 2));
            if (srcPort != 53) return null;

            var dnsOffset = udpOffset + 8;
            var dnsLen = length - dnsOffset;
            if (dnsLen < 17) return null;
            if ((packet[dnsOffset + 2] & 0x80) == 0) return null;

            var q = ParseDnsQuestion(packet, dnsOffset, dnsLen);
            if (q is null) return null;

            var dnsPayload = new byte[dnsLen];
            Buffer.BlockCopy(packet, dnsOffset, dnsPayload, 0, dnsLen);
            var ips = ExtractIpv4AnswersFromDnsResponse(dnsPayload);
            return (ips.Count > 0 || q.QType == 28) ? (q.QName, q.QType, ips) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Rewrites an inbound UDP/53 DNS response packet into a clean NODATA response (0 answers, RCODE=0)
    /// while preserving original src/dst IPs, ports, DNS transaction ID, and question section.
    /// Used to suppress AAAA records for split-tunneled domains on IPv4-only LANs so apps don't
    /// mix IPv6-over-VPN with IPv4-direct.
    /// </summary>
    public static byte[]? BuildNoDataFromInboundDnsResponse(byte[] packet, int length)
    {
        if (length < 40 || length > packet.Length) return null;
        try
        {
            var version = (packet[0] >> 4) & 0x0F;
            int udpOffset;
            if (version == 4)
            {
                var ihl = (packet[0] & 0x0F) * 4;
                if (ihl < 20 || length < ihl + 20 || packet[9] != ProtoUdp) return null;
                udpOffset = ihl;
            }
            else if (version == 6)
            {
                if (length < 60 || packet[6] != ProtoUdp) return null;
                udpOffset = 40;
            }
            else return null;

            var srcPort = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(udpOffset, 2));
            var dstPort = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(udpOffset + 2, 2));
            var dnsOffset = udpOffset + 8;
            var dnsLen = length - dnsOffset;
            var q = ParseDnsQuestion(packet, dnsOffset, dnsLen);
            if (q is null || q.QuestionEndOffset < 17 || q.QuestionEndOffset > dnsLen) return null;

            var noDataDns = new byte[q.QuestionEndOffset];
            Buffer.BlockCopy(packet, dnsOffset, noDataDns, 0, q.QuestionEndOffset);
            noDataDns[2] = (byte)((noDataDns[2] | 0x80) & ~0x02); // QR=1, TC=0
            noDataDns[3] = (byte)((noDataDns[3] & 0xF0) | 0x00);  // RCODE=0 (NOERROR)
            noDataDns[6] = 0; noDataDns[7] = 0;                   // ANCOUNT=0
            noDataDns[8] = 0; noDataDns[9] = 0;                   // NSCOUNT=0
            noDataDns[10] = 0; noDataDns[11] = 0;                 // ARCOUNT=0

            var udpLen = 8 + noDataDns.Length;
            if (version == 4)
            {
                var totalLen = 20 + udpLen;
                var outPkt = new byte[totalLen];
                outPkt[0] = 0x45;
                BinaryPrimitives.WriteUInt16BigEndian(outPkt.AsSpan(2, 2), (ushort)totalLen);
                outPkt[8] = 64;
                outPkt[9] = ProtoUdp;
                Buffer.BlockCopy(packet, 12, outPkt, 12, 8); // preserve src & dst IPv4
                BinaryPrimitives.WriteUInt16BigEndian(outPkt.AsSpan(10, 2), ComputeChecksum(outPkt, 0, 20));
                BinaryPrimitives.WriteUInt16BigEndian(outPkt.AsSpan(20, 2), srcPort);
                BinaryPrimitives.WriteUInt16BigEndian(outPkt.AsSpan(22, 2), dstPort);
                BinaryPrimitives.WriteUInt16BigEndian(outPkt.AsSpan(24, 2), (ushort)udpLen);
                Buffer.BlockCopy(noDataDns, 0, outPkt, 28, noDataDns.Length);
                BinaryPrimitives.WriteUInt16BigEndian(outPkt.AsSpan(26, 2), ComputeTransportChecksumV4(outPkt, 20, udpLen, ProtoUdp));
                return outPkt;
            }
            else
            {
                var outPkt = new byte[40 + udpLen];
                outPkt[0] = 0x60;
                BinaryPrimitives.WriteUInt16BigEndian(outPkt.AsSpan(4, 2), (ushort)udpLen);
                outPkt[6] = ProtoUdp;
                outPkt[7] = 64;
                Buffer.BlockCopy(packet, 8, outPkt, 8, 32); // preserve src & dst IPv6
                BinaryPrimitives.WriteUInt16BigEndian(outPkt.AsSpan(40, 2), srcPort);
                BinaryPrimitives.WriteUInt16BigEndian(outPkt.AsSpan(42, 2), dstPort);
                BinaryPrimitives.WriteUInt16BigEndian(outPkt.AsSpan(44, 2), (ushort)udpLen);
                Buffer.BlockCopy(noDataDns, 0, outPkt, 48, noDataDns.Length);
                BinaryPrimitives.WriteUInt16BigEndian(outPkt.AsSpan(46, 2), ComputeTransportChecksumV6(outPkt, 40, udpLen, ProtoUdp));
                return outPkt;
            }
        }
        catch
        {
            return null;
        }
    }

    public static byte[]? BuildDnsReplyFromUpstream(byte[] originalPacket, int length, byte[] dnsResponsePayload)
    {
        if (length < 28) return null;
        var version = (originalPacket[0] >> 4) & 0x0F;
        if (version == 4)
        {
            var ihl = (originalPacket[0] & 0x0F) * 4;
            if (length < ihl + 8) return null;
            var srcPort = BinaryPrimitives.ReadUInt16BigEndian(originalPacket.AsSpan(ihl, 2));
            var dstPort = BinaryPrimitives.ReadUInt16BigEndian(originalPacket.AsSpan(ihl + 2, 2));
            return BuildIpv4UdpReply(originalPacket, srcPort, dstPort, dnsResponsePayload);
        }
        if (version == 6)
        {
            const int ipv6HeaderLen = 40;
            if (length < ipv6HeaderLen + 8) return null;
            var srcPort = BinaryPrimitives.ReadUInt16BigEndian(originalPacket.AsSpan(ipv6HeaderLen, 2));
            var dstPort = BinaryPrimitives.ReadUInt16BigEndian(originalPacket.AsSpan(ipv6HeaderLen + 2, 2));
            return BuildIpv6UdpReply(originalPacket, srcPort, dstPort, dnsResponsePayload);
        }
        return null;
    }

    public static DnsQuestion? ParseDnsQuestion(byte[] packet, int dnsOffset, int dnsLen)
    {
        if (dnsLen < 17) return null;
        var qdCount = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(dnsOffset + 4, 2));
        if (qdCount == 0) return null;

        var pos = dnsOffset + 12;
        var end = dnsOffset + dnsLen;
        var sb = new StringBuilder(64);
        while (pos < end)
        {
            var labelLen = packet[pos++];
            if (labelLen == 0) break;
            if ((labelLen & 0xC0) != 0 || pos + labelLen > end) return null;
            if (sb.Length > 0) sb.Append('.');
            sb.Append(Encoding.ASCII.GetString(packet, pos, labelLen));
            pos += labelLen;
        }
        if (pos + 4 > end || sb.Length == 0) return null;
        var qtype = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(pos, 2));
        var qclass = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(pos + 2, 2));
        return new DnsQuestion(sb.ToString(), qtype, qclass, pos + 4 - dnsOffset);
    }

    public static List<string> ExtractIpv4AnswersFromDnsResponse(byte[] dnsPayload)
    {
        var ips = new List<string>();
        if (dnsPayload.Length < 12) return ips;
        var qdCount = BinaryPrimitives.ReadUInt16BigEndian(dnsPayload.AsSpan(4, 2));
        var anCount = BinaryPrimitives.ReadUInt16BigEndian(dnsPayload.AsSpan(6, 2));
        if (anCount == 0) return ips;

        var pos = 12;
        for (var i = 0; i < qdCount && pos < dnsPayload.Length; i++)
        {
            pos = SkipDnsName(dnsPayload, pos);
            pos += 4;
        }

        for (var i = 0; i < anCount && pos + 10 <= dnsPayload.Length; i++)
        {
            pos = SkipDnsName(dnsPayload, pos);
            if (pos + 10 > dnsPayload.Length) break;
            var rtype = BinaryPrimitives.ReadUInt16BigEndian(dnsPayload.AsSpan(pos, 2));
            var rdLen = BinaryPrimitives.ReadUInt16BigEndian(dnsPayload.AsSpan(pos + 8, 2));
            pos += 10;
            if (pos + rdLen > dnsPayload.Length) break;
            if (rtype == 1 && rdLen == 4)
                ips.Add($"{dnsPayload[pos]}.{dnsPayload[pos + 1]}.{dnsPayload[pos + 2]}.{dnsPayload[pos + 3]}");
            pos += rdLen;
        }
        return ips;
    }

    private static int SkipDnsName(byte[] buf, int pos)
    {
        while (pos < buf.Length)
        {
            var len = buf[pos];
            if (len == 0) return pos + 1;
            if ((len & 0xC0) == 0xC0) return pos + 2;
            pos += 1 + len;
        }
        return pos;
    }

    /// <summary>
    /// Builds a minimal 28-byte IPv4 ICMP Echo Request packet for in-tunnel liveness probes and keepalives.
    /// </summary>
    public static byte[]? BuildIcmpEchoRequestV4(string? srcIpv4, string dstIpv4, ushort identifier, ushort sequence)
    {
        if (string.IsNullOrWhiteSpace(srcIpv4) || string.IsNullOrWhiteSpace(dstIpv4)) return null;
        var cleanSrc = srcIpv4.Trim();
        var slash = cleanSrc.IndexOf('/');
        if (slash > 0) cleanSrc = cleanSrc[..slash];

        if (!IPAddress.TryParse(cleanSrc, out var src) || src.AddressFamily != AddressFamily.InterNetwork) return null;
        if (!IPAddress.TryParse(dstIpv4.Trim(), out var dst) || dst.AddressFamily != AddressFamily.InterNetwork) return null;

        var pkt = new byte[28];
        pkt[0] = 0x45; // IPv4, IHL=5 (20 bytes)
        BinaryPrimitives.WriteUInt16BigEndian(pkt.AsSpan(2, 2), 28);
        BinaryPrimitives.WriteUInt16BigEndian(pkt.AsSpan(4, 2), sequence);
        pkt[8] = 64; // TTL
        pkt[9] = ProtoIcmp;
        src.TryWriteBytes(pkt.AsSpan(12, 4), out _);
        dst.TryWriteBytes(pkt.AsSpan(16, 4), out _);
        BinaryPrimitives.WriteUInt16BigEndian(pkt.AsSpan(10, 2), ComputeChecksum(pkt, 0, 20));

        // ICMP Echo Request (type=8, code=0)
        pkt[20] = 8;
        pkt[21] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(pkt.AsSpan(24, 2), identifier);
        BinaryPrimitives.WriteUInt16BigEndian(pkt.AsSpan(26, 2), sequence);
        BinaryPrimitives.WriteUInt16BigEndian(pkt.AsSpan(22, 2), ComputeChecksum(pkt, 20, 8));
        return pkt;
    }

    public static bool IsIcmpEchoReplyV4(byte[] packet, int length, ushort identifier)
    {
        if (length < 28 || length > packet.Length) return false;
        if (((packet[0] >> 4) & 0x0F) != 4) return false;
        var ihl = (packet[0] & 0x0F) * 4;
        if (ihl < 20 || length < ihl + 8 || packet[9] != ProtoIcmp) return false;
        if (packet[ihl] != 0 || packet[ihl + 1] != 0) return false; // Type=0 (Echo Reply), Code=0
        return BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(ihl + 4, 2)) == identifier;
    }

    private static byte[] BuildIpv4UdpReply(byte[] orig, ushort origSrcPort, ushort origDstPort, byte[] udpPayload)
    {
        var udpLen = 8 + udpPayload.Length;
        var totalLen = 20 + udpLen;
        var reply = new byte[totalLen];
        reply[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(2, 2), (ushort)totalLen);
        reply[8] = 64;
        reply[9] = ProtoUdp;
        Buffer.BlockCopy(orig, 16, reply, 12, 4);
        Buffer.BlockCopy(orig, 12, reply, 16, 4);
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(10, 2), ComputeChecksum(reply, 0, 20));

        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(20, 2), origDstPort);
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(22, 2), origSrcPort);
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(24, 2), (ushort)udpLen);
        Buffer.BlockCopy(udpPayload, 0, reply, 28, udpPayload.Length);
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(26, 2), ComputeTransportChecksumV4(reply, 20, udpLen, ProtoUdp));
        return reply;
    }

    private static byte[] BuildIpv6UdpReply(byte[] orig, ushort origSrcPort, ushort origDstPort, byte[] udpPayload)
    {
        var udpLen = 8 + udpPayload.Length;
        var reply = new byte[40 + udpLen];
        reply[0] = 0x60;
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(4, 2), (ushort)udpLen);
        reply[6] = ProtoUdp;
        reply[7] = 64;
        Buffer.BlockCopy(orig, 24, reply, 8, 16);
        Buffer.BlockCopy(orig, 8, reply, 24, 16);

        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(40, 2), origDstPort);
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(42, 2), origSrcPort);
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(44, 2), (ushort)udpLen);
        Buffer.BlockCopy(udpPayload, 0, reply, 48, udpPayload.Length);
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(46, 2), ComputeTransportChecksumV6(reply, 40, udpLen, ProtoUdp));
        return reply;
    }

    private static ushort ComputeChecksum(byte[] data, int offset, int length)
    {
        uint sum = 0;
        var i = offset;
        var end = offset + length;
        while (i + 1 < end)
        {
            sum += (uint)((data[i] << 8) | data[i + 1]);
            i += 2;
        }
        if (i < end) sum += (uint)(data[i] << 8);
        while ((sum >> 16) != 0) sum = (sum & 0xFFFF) + (sum >> 16);
        return (ushort)~sum;
    }

    private static ushort ComputeTransportChecksumV4(byte[] packet, int transportOffset, int transportLen, byte proto)
    {
        uint sum = 0;
        for (var i = 12; i < 20; i += 2) sum += (uint)((packet[i] << 8) | packet[i + 1]);
        sum += proto;
        sum += (uint)transportLen;
        sum += PartialSum(packet, transportOffset, transportLen);
        while ((sum >> 16) != 0) sum = (sum & 0xFFFF) + (sum >> 16);
        return (ushort)~sum;
    }

    private static ushort ComputeTransportChecksumV6(byte[] packet, int transportOffset, int transportLen, byte proto)
    {
        uint sum = 0;
        for (var i = 8; i < 40; i += 2) sum += (uint)((packet[i] << 8) | packet[i + 1]);
        sum += (uint)transportLen;
        sum += proto;
        sum += PartialSum(packet, transportOffset, transportLen);
        while ((sum >> 16) != 0) sum = (sum & 0xFFFF) + (sum >> 16);
        return (ushort)~sum;
    }

    private static uint PartialSum(byte[] data, int offset, int length)
    {
        uint sum = 0;
        var i = offset;
        var end = offset + length;
        while (i + 1 < end)
        {
            sum += (uint)((data[i] << 8) | data[i + 1]);
            i += 2;
        }
        if (i < end) sum += (uint)(data[i] << 8);
        return sum;
    }
}
