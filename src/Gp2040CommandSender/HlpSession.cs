using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Gp2040CommandSender;

// HLP 1.x. Exchange uses the 64 protocol bytes, excluding the HID report ID.
public sealed class HlpSession(Func<byte[],byte[]> exchange) : IDisposable
{
    private readonly byte[] token = RandomNumberGenerator.GetBytes(4);
    private byte sequence, holder;
    private bool ready;

    private byte[] Send(byte cmd, byte flags = 0, Action<byte[]>? write = null)
    {
        byte[] request = new byte[64];
        request[0] = cmd;
        request[1] = ++sequence;
        request[2] = (byte)(holder | flags);
        write?.Invoke(request);
        var reply = exchange(request);
        if (reply.Length != 64 || reply[0] != (cmd | 128) || reply[1] != sequence || reply[2] != 0)
            throw new IOException($"HLP reply invalid or refused (command {cmd:X2}, status {reply.ElementAtOrDefault(2)})");
        return reply;
    }

    public string Identify()
    {
        var hello = Send(1);
        if (!hello.AsSpan(3,4).SequenceEqual("GPHL"u8) || hello[7] != 1)
            throw new IOException("Expected GPHL v1");
        bool Has(int offset, int bit) => (hello[offset + bit/8] & (1 << (bit%8))) != 0;
        if ((hello[18] & 0x7d) != 0x7d || !Has(39,6) || !Has(41,0) ||
            new[] {1,3,4,16,33}.Any(cmd => !Has(19,cmd)))
            throw new IOException("Missing HLP RGB action capabilities");
        ready = true;
        return Convert.ToHexString(hello, 9, 8);
    }

    public void Claim()
    {
        if (!ready) throw new InvalidOperationException();
        if (token.All(x => x == 0)) token[0] = 1;
        var reply = Lease(0);
        if (!reply.AsSpan(8,4).SequenceEqual(token) || (reply[28]&1) == 0 || reply[29] is <1 or >7)
        {
            holder = 0;
            throw new IOException("Board busy or exclusive lease refused");
        }
        byte previous = holder;
        holder = (byte)(8 | reply[29] << 4);
        if (previous != 0 && previous != holder)
            throw new IOException("Lease expired, restart to replay panel");
        if (previous == 0)
            Send(4, write: b => { b[3] = 1; b[6] = 1; }); // overlay, 2 s, respect brightness
    }

    private byte[] Lease(byte action)
    {
        var reply = Send(3, (byte)(holder != 0 && action == 0 ? 4 : 0), b =>
        {
            b[3] = action;
            token.CopyTo(b,4);
            "LedManager"u8.CopyTo(b.AsSpan(8));
            b[24] = 1; // exclusive, never force a takeover
        });
        if (reply[3] != action || !reply.AsSpan(4,4).SequenceEqual(token))
            throw new IOException("Wrong claim echo");
        return reply;
    }

    public void Show(IReadOnlyDictionary<short,int> colors)
    {
        if (holder == 0 || colors.Count is <1 or >11) throw new InvalidOperationException();
        var reply = Send(0x10, 1, b =>
        {
            b[3] = 6; // action, RGB
            b[4] = (byte)colors.Count;
            int pos = 5;
            foreach (var (action, rgb) in colors)
            {
                BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(pos), action);
                b[pos+2] = (byte)(rgb >> 16);
                b[pos+3] = (byte)(rgb >> 8);
                b[pos+4] = (byte)rgb;
                pos += 5;
            }
        });
        if (reply[4] != 0) Console.Error.WriteLine($"HLP skipped {reply[4]} unmapped action(s)");
    }

    public void Dispose()
    {
        if (holder == 0) return;
        try { Send(0x21); }
        finally { Lease(2); holder = 0; }
    }
}
