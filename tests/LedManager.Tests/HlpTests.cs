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

public class HlpExtendedTests
{
    [Fact]
    public void FlashRestoresLatestBaseEvenWhenColorChanges()
    {
        var p = new TimedPanel();
        p.Update("SLOT 1 RED",0);
        p.Update("FLASH 1 WHITE 50",1);
        p.Update("SLOT 1 BLUE",5);
        Assert.Equal(0xffffff,p.Frame[5]);
        Assert.True(p.Update(null,51));
        Assert.Equal(255,p.Frame[5]);
        p.Update("FLASH START BLUE 30",55);
        p.Update("CLEAR",56);
        Assert.False(p.Update(null,100));
        Assert.Equal(0,p.Frame[14]);
    }

    [Fact]
    public void ReadPhysicalPagesAndStageReactiveBeforeRgbCommit()
    {
        List<byte[]> stages = new();
        using var session = new HlpSession(b => {
            var r = new byte[64]; r[0]=(byte)(128+b[0]); r[1]=b[1];
            switch(b[0])
            {
                case 1:
                    "GPHL"u8.CopyTo(r.AsSpan(3)); r[7]=1;
                    Array.Fill<byte>(r,255,18,25); break;
                case 2:
                    r[3]=b[3]; r[60]=9; r[6]=r[8]=1;
                    r[9]=b[3] switch {10=>18,12=>16,_=>6};
                    r[13]=5; break;
                case 3:
                    Array.Copy(b,3,r,3,5); Array.Copy(b,4,r,8,4);
                    r[28]=r[29]=1; break;
                case 16: stages.Add(b); break;
            }
            return r;
        });
        session.Identify();
        Assert.Equal(3,session.Map().Count());
        session.Claim();
        session.Show(new Dictionary<short,int>{{5,255}});
        Assert.Equal(new byte[]{9,6},stages.Select(b=>b[3]));
        Assert.Equal(0,stages[0][2]&1);
        Assert.Equal(1,stages[1][2]&1);
    }
}

public class DdpTests
{
    [Fact]
    public void RgbPanelHasCorrectByteOffsetAndPush()
    {
        var packet = ExternalBoards.Ddp(new Dictionary<short,int>{{5,0xaabbcc},{14,0x112233}},100);
        Assert.Equal(40,packet.Length);
        Assert.Equal(new byte[]{65,0,1,1,0,0,1,44,0,30,170,187,204},packet[..13]);
        Assert.Equal(new byte[]{17,34,51},packet[^3..]);
        Assert.Throws<ArgumentOutOfRangeException>(()=>ExternalBoards.Ddp(new Dictionary<short,int>(),-1));
    }
}
