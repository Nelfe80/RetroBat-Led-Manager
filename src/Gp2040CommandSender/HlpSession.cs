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
        capabilities = hello;
        ready = true;
        return Convert.ToHexString(hello, 9, 8);
    }

    private byte[] capabilities = [];
    private readonly HashSet<short> reactive = new();

    public IEnumerable<string> Map()
    {
        if (!ready) throw new InvalidOperationException();
        if ((capabilities[19] & 4) == 0) yield break;
        uint state = 0;
        foreach (var (page, stride) in new (byte,int)[] { (10,18), (12,16), (14,6) })
        {
            if ((capabilities[35+page/8] & (1 << (page%8))) == 0) continue;
            ushort start = 0;
            while (true)
            {
                var reply = Send(2, write: b =>
                {
                    b[3] = page;
                    BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4),start);
                    BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(6),state);
                });
                var next = BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(60));
                var total = BitConverter.ToUInt16(reply,6);
                int count = reply[8];
                if (next == 0 || state != 0 && next != state || reply[3] != page ||
                    BitConverter.ToUInt16(reply,4) != start || reply[9] != stride ||
                    count * stride > 48 || start + count > total || total > 4096 ||
                    (count == 0 && start != total)) throw new IOException("Invalid HLP page");
                state = next;
                for (int i=0; i<count; i++)
                {
                    var p = 12 + i * stride;
                    short action = BitConverter.ToInt16(reply,p+(page == 12 ? 7 : 1));
                    if (page == 14 && (capabilities[40] & 2) != 0) reactive.Add(action);
                    yield return page switch
                    {
                        10 => $"Input {reply[p]} → action {action}, lights {BitConverter.ToUInt16(reply,p+16)}",
                        12 => $"LED {BitConverter.ToUInt16(reply,p)} × {BitConverter.ToUInt16(reply,p+2)} → action {action}, pin {reply[p+6]}, XY {reply[p+13]},{reply[p+14]}",
                        _ => $"Reactive pin {reply[p]} → action {action}"
                    };
                }
                start += (ushort)count;
                if (start >= total) break;
            }
        }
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
        var mono = colors.Where(pair => reactive.Contains(pair.Key)).ToDictionary();
        if (mono.Count != 0) Stage(mono,9,0);
        Stage(colors,6,1);
    }

    private void Stage(IReadOnlyDictionary<short,int> colors, byte mode, byte commit)
    {
        var reply = Send(0x10, commit, b =>
        {
            b[3] = mode;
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
