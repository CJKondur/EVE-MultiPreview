using System.Buffers.Binary;
using System.Linq;
using System.Net;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #47: the bytes GetExtendedTcpTable hands back (TCP_TABLE_OWNER_PID_CONNECTIONS) read into links. Every
/// table here is written by the test, with documentation addresses; no test asks Windows.</summary>
public class TcpTableTests
{
    private static byte[] Table4(params (uint State, string Remote, int Port, int Pid)[] rows)
    {
        var b = new byte[4 + rows.Length * 24];
        BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)rows.Length);
        for (int i = 0; i < rows.Length; i++)
        {
            int o = 4 + i * 24;
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o), rows[i].State);
            IPAddress.Parse("192.0.2.200").GetAddressBytes().CopyTo(b, o + 4);
            b[o + 8] = 0xC3; b[o + 9] = 0x50;                                   // local port 50000, network order
            IPAddress.Parse(rows[i].Remote).GetAddressBytes().CopyTo(b, o + 12);
            b[o + 16] = (byte)(rows[i].Port >> 8); b[o + 17] = (byte)rows[i].Port;
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o + 20), (uint)rows[i].Pid);
        }
        return b;
    }

    private static byte[] Table6(params (uint State, string Remote, int Port, int Pid)[] rows)
    {
        var b = new byte[4 + rows.Length * 56];
        BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)rows.Length);
        for (int i = 0; i < rows.Length; i++)
        {
            int o = 4 + i * 56;
            IPAddress.Parse("2001:db8::200").GetAddressBytes().CopyTo(b, o);
            IPAddress.Parse(rows[i].Remote).GetAddressBytes().CopyTo(b, o + 24);
            b[o + 44] = (byte)(rows[i].Port >> 8); b[o + 45] = (byte)rows[i].Port;
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o + 48), rows[i].State);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o + 52), (uint)rows[i].Pid);
        }
        return b;
    }

    [Fact]
    public void ARowOfFour_IsReadWithItsPort_InNetworkOrder_AndItsState()
    {
        var links = TcpTable.ParseV4(Table4((5, "192.0.2.10", 26000, 4321), (2, "198.51.100.7", 443, 4321)));
        Assert.Equal(new[]
        {
            new TcpLink(4321, IPAddress.Parse("192.0.2.10"), 26000, true),
            new TcpLink(4321, IPAddress.Parse("198.51.100.7"), 443, false),
        }, links);
    }

    [Fact]
    public void ARowOfSix_IsReadToo()
    {
        var link = Assert.Single(TcpTable.ParseV6(Table6((5, "2001:db8::10", 26000, 77))));
        Assert.Equal((77, IPAddress.Parse("2001:db8::10"), 26000, true), (link.Pid, link.Remote, link.RemotePort, link.Established));
    }

    [Fact]
    public void ATableShorterThanItsCount_GivesWhatItHolds_AndNeverThrows()
    {
        var full = Table4((5, "192.0.2.10", 26000, 1), (5, "192.0.2.11", 26000, 2));
        BinaryPrimitives.WriteUInt32LittleEndian(full, 9);                     // says nine rows, holds two
        Assert.Equal(2, TcpTable.ParseV4(full).Count);
        Assert.Empty(TcpTable.ParseV4(full.AsSpan(0, 3)));
        Assert.Empty(TcpTable.ParseV6(new byte[] { 1, 0, 0, 0, 9 }));
        Assert.Equal((26000, 5u), (TcpTable.ServerPort, TcpTable.EstablishedState));
    }
}
