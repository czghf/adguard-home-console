using System;
using System.IO;
using System.Runtime.InteropServices;

/// <summary>
/// 把 .ico 作为 Win32 资源写入 PE 文件（RT_ICON + RT_GROUP_ICON）。
/// Add-Type 没有 /win32icon 参数，所以编译后用这套 API 补上图标。
/// </summary>
public static class IconPatch
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr BeginUpdateResource(string pFileName, bool bDeleteExistingResources);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateResource(IntPtr hUpdate, IntPtr lpType, IntPtr lpName, ushort wLanguage, byte[] lpData, uint cbData);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EndUpdateResource(IntPtr hUpdate, bool fDiscard);

    private const int RT_ICON = 3;
    private const int RT_GROUP_ICON = 14;

    private static ushort U16(byte[] b, int o)
    {
        return (ushort)(b[o] | (b[o + 1] << 8));
    }

    private static uint U32(byte[] b, int o)
    {
        return (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
    }

    public static string Apply(string exePath, string icoPath)
    {
        byte[] ico = File.ReadAllBytes(icoPath);
        if (ico.Length < 6) { throw new InvalidDataException("ICO 文件过短"); }

        int reserved = U16(ico, 0);
        int type = U16(ico, 2);
        int count = U16(ico, 4);
        if (reserved != 0 || type != 1 || count <= 0 || 6 + count * 16 > ico.Length)
        {
            throw new InvalidDataException("不是合法的 ICO 文件");
        }

        IntPtr h = BeginUpdateResource(exePath, false);
        if (h == IntPtr.Zero)
        {
            throw new Exception("BeginUpdateResource 失败，错误码 " + Marshal.GetLastWin32Error());
        }

        byte[] group = new byte[6 + 14 * count];
        group[0] = 0; group[1] = 0;              // reserved
        group[2] = 1; group[3] = 0;              // type = icon
        group[4] = (byte)(count & 0xFF);
        group[5] = (byte)((count >> 8) & 0xFF);

        try
        {
            for (int i = 0; i < count; i++)
            {
                int e = 6 + i * 16;
                byte width = ico[e];
                byte height = ico[e + 1];
                byte colorCount = ico[e + 2];
                byte entryReserved = ico[e + 3];
                byte planesLo = ico[e + 4], planesHi = ico[e + 5];
                byte bitsLo = ico[e + 6], bitsHi = ico[e + 7];
                uint bytesInRes = U32(ico, e + 8);
                uint offset = U32(ico, e + 12);

                if ((long)offset + bytesInRes > ico.Length)
                {
                    throw new InvalidDataException("第 " + (i + 1) + " 个图像数据越界");
                }

                byte[] img = new byte[bytesInRes];
                Buffer.BlockCopy(ico, (int)offset, img, 0, (int)bytesInRes);

                int id = i + 1;
                if (!UpdateResource(h, (IntPtr)RT_ICON, (IntPtr)id, 0, img, bytesInRes))
                {
                    throw new Exception("写入 RT_ICON #" + id + " 失败，错误码 " + Marshal.GetLastWin32Error());
                }

                int g = 6 + i * 14;
                group[g] = width;
                group[g + 1] = height;
                group[g + 2] = colorCount;
                group[g + 3] = entryReserved;
                group[g + 4] = planesLo;
                group[g + 5] = planesHi;
                group[g + 6] = bitsLo;
                group[g + 7] = bitsHi;
                group[g + 8] = (byte)(bytesInRes & 0xFF);
                group[g + 9] = (byte)((bytesInRes >> 8) & 0xFF);
                group[g + 10] = (byte)((bytesInRes >> 16) & 0xFF);
                group[g + 11] = (byte)((bytesInRes >> 24) & 0xFF);
                group[g + 12] = (byte)(id & 0xFF);
                group[g + 13] = (byte)((id >> 8) & 0xFF);
            }

            if (!UpdateResource(h, (IntPtr)RT_GROUP_ICON, (IntPtr)1, 0, group, (uint)group.Length))
            {
                throw new Exception("写入 RT_GROUP_ICON 失败，错误码 " + Marshal.GetLastWin32Error());
            }
        }
        catch
        {
            EndUpdateResource(h, true);
            throw;
        }

        if (!EndUpdateResource(h, false))
        {
            throw new Exception("EndUpdateResource 失败，错误码 " + Marshal.GetLastWin32Error());
        }

        return "已写入 " + count + " 个尺寸的图标资源";
    }
}
