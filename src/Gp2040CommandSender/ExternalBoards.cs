using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers.Binary;

namespace Gp2040CommandSender;

public static class ExternalBoards
{
    // One contiguous ten-pixel panel: eight slots, S1 and S2.
    public static byte[] Ddp(IReadOnlyDictionary<short,int> colors, int first)
    {
        if (first < 0 || first > 65525) throw new ArgumentOutOfRangeException(nameof(first));
        byte[] packet = new byte[40];
        packet[0] = 0x41; // DDP v1, push, no sequencing
        packet[2] = 1;
        packet[3] = 1;
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(4),first*3);
        packet[9] = 30;
        foreach (var (action,rgb) in colors)
        {
            int p = 10 + (action-5)*3;
            packet[p]=(byte)(rgb>>16);
            packet[p+1]=(byte)(rgb>>8);
            packet[p+2]=(byte)rgb;
        }
        return packet;
    }

    public static int Wled(string sender,string address,int first)
    {
        var ip = IPAddress.Parse(address);
        if (ip.AddressFamily != AddressFamily.InterNetwork || ip.GetAddressBytes()[0] >= 224 || ip.Equals(IPAddress.Any))
            throw new ArgumentException("Expected unicast IPv4");
        using var udp = new UdpClient();
        udp.Connect(ip,4048);
        byte[]? frame = null;
        void Push() { if (frame != null) udp.Send(frame,frame.Length); }
        return SenderLoop.Run(sender,colors => { frame = Ddp(colors,first); Push(); },Push);
    }

    // Official Ultimarc x64 SDK. Load only when explicitly selected.
    private const string Dll = "PacDrive64.dll";
    [DllImport(Dll)] private static extern int PacInitialize();
    [DllImport(Dll)] private static extern void PacShutdown();
    [DllImport(Dll)] private static extern int PacGetDeviceType(int id);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern void PacGetDevicePath(int id,StringBuilder path);
    [DllImport(Dll)] private static extern bool Pac64SetLEDIntensity(int id,int port,byte intensity);

    public static int Pac(string? sender,string? board,int first)
    {
        NativeLibrary.SetDllImportResolver(typeof(ExternalBoards).Assembly,(name,_,_) =>
            name == Dll ? NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory,Dll)) : IntPtr.Zero);
        int count = PacInitialize();
        try
        {
            for (int id=0; id<count; id++)
            {
                int type = PacGetDeviceType(id);
                if (type is not (5 or 6)) continue;
                var path = new StringBuilder(1024);
                PacGetDevicePath(id,path);
                if (path.Length == 0) continue;
                var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    Encoding.UTF8.GetBytes(path.ToString())))[..16];
                if (sender == null)
                {
                    Console.WriteLine($"{(type==5?"PacLED64":"I-PAC-Ultimate")} {key}");
                    continue;
                }
                if (key != board) continue;
                if (first < 1 || first > (type==5?35:67)) throw new ArgumentOutOfRangeException(nameof(first));
                var last = new Dictionary<int,byte>();
                void Write(int index,byte value)
                {
                    if (last.TryGetValue(index,out byte prev) && prev == value) return;
                    if (!Pac64SetLEDIntensity(id,index,value)) throw new IOException("PacDrive write failed");
                    last[index] = value;
                }
                try
                {
                    return SenderLoop.Run(sender, colors => {
                        foreach (var (action,rgb) in colors)
                        {
                            int offset = first-1 + (action-5)*3;
                            Write(offset,(byte)(rgb>>16));
                            Write(offset+1,(byte)(rgb>>8));
                            Write(offset+2,(byte)rgb);
                        }
                    });
                }
                finally { foreach (int i in last.Keys) Pac64SetLEDIntensity(id,i,0); }
            }
            return sender == null ? 0 : 1;
        }
        finally { PacShutdown(); }
    }
}
