using System.Buffers.Binary;

namespace ArpShaper;

/// <summary>
/// Decides whether a forwarded IPv4 packet belongs to a shaped target and which
/// direction it counts as. Kept pure so the wire logic is unit-testable.
/// </summary>
internal static class PacketClassifier
{
    /// <summary>
    /// Returns true when the packet belongs to a shaped target. <paramref name="down"/>
    /// is true when the packet is addressed *to* a target (traffic entering the LAN),
    /// false when it comes *from* a target.
    /// </summary>
    public static bool TryClassify(
        ReadOnlySpan<byte> packet,
        IReadOnlySet<uint> targets,
        out uint ip,
        out bool down)
    {
        ip = 0;
        down = false;

        if (packet.Length < 20) return false;
        if ((packet[0] >> 4) != 4) return false;

        int ihl = (packet[0] & 0x0F) * 4;
        if (ihl < 20 || packet.Length < ihl) return false;

        uint src = BinaryPrimitives.ReadUInt32BigEndian(packet.Slice(12, 4));
        uint dst = BinaryPrimitives.ReadUInt32BigEndian(packet.Slice(16, 4));

        bool srcTarget = targets.Contains(src);
        bool dstTarget = targets.Contains(dst);

        if (srcTarget && dstTarget) return false; // LAN-to-LAN, not ours to shape
        if (dstTarget) { ip = dst; down = true; return true; }
        if (srcTarget) { ip = src; down = false; return true; }
        return false;
    }
}
