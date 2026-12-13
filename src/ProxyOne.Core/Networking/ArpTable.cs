using System.Net;
using System.Runtime.InteropServices;

namespace ProxyOne.Core.Networking;

public static class ArpTable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MibIpNetRow
    {
        public int Index;
        public int PhysAddrLen;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public byte[] PhysAddr;
        public uint Addr;
        public int Type;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern int GetIpNetTable(IntPtr pIpNetTable, ref int pdwSize, bool bOrder);

    public static string? GetMacForIp(IPAddress address)
    {
        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return null;
        }

        foreach (var entry in GetEntries())
        {
            if (entry.Ip.Equals(address))
            {
                return entry.Mac;
            }
        }

        return null;
    }

    public static IReadOnlyList<(IPAddress Ip, string Mac)> GetEntries()
    {
        var size = 0;
        GetIpNetTable(IntPtr.Zero, ref size, false);
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            var result = GetIpNetTable(buffer, ref size, false);
            if (result != 0)
            {
                return Array.Empty<(IPAddress, string)>();
            }

            var count = Marshal.ReadInt32(buffer);
            var rowSize = Marshal.SizeOf<MibIpNetRow>();
            var list = new List<(IPAddress, string)>(count);
            var ptr = buffer + 4;
            for (var i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MibIpNetRow>(ptr + i * rowSize);
                if (row.PhysAddrLen < 6)
                {
                    continue;
                }

                var ip = new IPAddress(BitConverter.GetBytes(row.Addr));
                var mac = string.Join("-", row.PhysAddr.Take(6).Select(b => b.ToString("X2")));
                if (mac == "00-00-00-00-00-00")
                {
                    continue;
                }

                list.Add((ip, mac));
            }

            return list;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
