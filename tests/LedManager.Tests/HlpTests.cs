using Gp2040CommandSender;
using Xunit;

public class HlpTests
{
    private readonly List<byte[]> sent = new();
    private byte[] Reply(byte[] request)
    {
        Assert.Equal(64, request.Length);
        sent.Add(request);
        var r = new byte[64];
        r[0] = (byte)(request[0] | 128);
        r[1] = request[1];
        if (request[0] == 1)
        {
            "GPHL"u8.CopyTo(r.AsSpan(3));
            r[7] = 1;
            r[18] = 0x7f; r[19] = 0x3e; r[21] = 15; r[23] = 3;
            r[39] = 0xf3; r[41] = 7;
        }
        if (request[0] == 3)
        {
            Array.Copy(request,3,r,3,5);
            Array.Copy(request,4,r,8,4);
            r[28] = 1; r[29] = 2;
        }
        return r;
    }

    [Fact]
    public void BatchUsesOneCommitThenRenewsAndReleases()
    {
        var panel = new Panel();
        Assert.True(panel.Apply("BATCH SLOTPWM 1 RED;SLOT 8 #112233;START ON"));
        using (var board = new HlpSession(Reply))
        {
            board.Identify();
            board.Claim();
            board.Show(panel.Colors);
            board.Claim();
        }
        Assert.Equal(new byte[]{1,3,4,16,3,33,3}, sent.Select(x=>x[0]));
        Assert.Equal(new byte[]{0x29,6,3,5,0,255,0,0,12,0,17,34,51,14,0,255,255,255}, sent[3][2..20]);
        Assert.Equal(0x2c, sent[4][2]);
        Assert.Equal(2, sent[^1][3]);
    }

    [Fact]
    public void DoNotTakeOverAnotherApplication()
    {
        using var board = new HlpSession(b => {
            var r = Reply(b);
            if (b[0] == 3) r[8] ^= 1;
            return r;
        });
        board.Identify();
        Assert.Throws<IOException>(board.Claim);
        Assert.Equal(2, sent.Count);
        Assert.Equal(0, sent[1][3]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(39)]
    public void RejectWrongSequenceErrorMagicVersionOrCapabilities(int offset)
    {
        using var board = new HlpSession(b => {
            var r = Reply(b);
            r[offset] ^= 0x40;
            return r;
        });
        Assert.Throws<IOException>(() => board.Identify());
    }

    [Fact]
    public void RejectInvalidCommandsAndKeepOtherSlots()
    {
        var panel = new Panel();
        Assert.True(panel.Apply("ALL BLUE"));
        Assert.False(panel.Colors.ContainsKey(14));
        Assert.False(panel.Apply("SLOT 99 RED;SLOT 2 nonsense"));
        Assert.True(panel.Apply("SET SELECT OFF"));
        Assert.Equal(0, panel.Colors[13]);
        Assert.Equal(255, panel.Colors[6]);
        Assert.True(panel.Apply("CLEAR"));
        Assert.All(panel.Colors.Values, c => Assert.Equal(0,c));
    }
}
