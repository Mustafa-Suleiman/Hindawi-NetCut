using System.Runtime.InteropServices;
using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class WinDivertAddressTests
{
    [Fact]
    public void NativeAddressMatchesWinDivert22Abi()
    {
        // 8 timestamp + 4 flags + 4 reserved + 64 byte union.
        Assert.Equal(80, Marshal.SizeOf<WinDivertAddress>());
    }

    [Fact]
    public void NativeAddressFieldsAreAtTheRightOffsets()
    {
        Assert.Equal(0, Marshal.OffsetOf<WinDivertAddress>(nameof(WinDivertAddress.Timestamp)).ToInt32());
        Assert.Equal(8, Marshal.OffsetOf<WinDivertAddress>(nameof(WinDivertAddress.Flags)).ToInt32());
        Assert.Equal(12, Marshal.OffsetOf<WinDivertAddress>(nameof(WinDivertAddress.Reserved2)).ToInt32());
        Assert.Equal(16, Marshal.OffsetOf<WinDivertAddress>(nameof(WinDivertAddress.IfIdx)).ToInt32());
        Assert.Equal(20, Marshal.OffsetOf<WinDivertAddress>(nameof(WinDivertAddress.SubIfIdx)).ToInt32());
    }
}
