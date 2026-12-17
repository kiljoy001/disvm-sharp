using System.Reflection;
using Draw9;

namespace Draw9.Tests;

public sealed class Draw9TypesExtraTests
{
    private sealed class EmptyTarget : Draw9Target { }

    [Fact]
    public void Rect_dimensions_and_connection_defaults()
    {
        var r = new Draw9Rect(2, 5, 10, 7);
        Assert.Equal(8, r.Width);
        Assert.Equal(2, r.Height);
        Assert.Equal(-3, new Draw9Rect(5, 5, 2, 5).Width);
        Assert.Equal(-4, new Draw9Rect(0, 5, 0, 1).Height);

        var target = new EmptyTarget();
        var connection = new Draw9Connection(target);
        Assert.Same(target, connection.Target);
        Assert.Equal(Draw9Op.SoverD, connection.Op);
        Assert.Null(connection.Reply);
    }

    [Fact]
    public void Target_defaults_fail_all_commands()
    {
        var t = new EmptyTarget();
        Assert.Equal(-1, t.ImageAlloc(1, 0, 0, 0, 0, default, default, 0));
        Assert.Equal(-1, t.ImageFree(1));
        Assert.Equal(-1, t.ImageClip(1, 0, default));
        Assert.Equal(-1, t.ImageInfo(1, out _, out _));
        Assert.Equal(-1, t.ImageWrite(1, default, ReadOnlySpan<byte>.Empty));
        Assert.Equal(-1, t.ImageRead(1, default, Span<byte>.Empty));
        Assert.Equal(-1, t.Screen(0, 1, 2, 0));
        Assert.Equal(-1, t.Draw(0, 1, 2, default, default, default, Draw9Op.SoverD));
        Assert.Equal(-1, t.Line(0, default, default, 0, 0, 0, 1, default, Draw9Op.SoverD));
        Assert.Equal(-1, t.Poly(0, ReadOnlySpan<Draw9Point>.Empty, 0, 0, 0, 1, default, Draw9Op.SoverD));
        Assert.Equal(-1, t.FillPoly(0, ReadOnlySpan<Draw9Point>.Empty, 0, 1, default, Draw9Op.SoverD));
        Assert.Equal(-1, t.Ellipse(0, 1, default, 0, 0, 0, default, 0, 0, Draw9Op.SoverD));
        Assert.Equal(-1, t.FontInit(1, 0, 0));
        Assert.Equal(-1, t.FontChar(1, 1, 0, default, default, 0, 0));
        Assert.Equal(-1, t.String(0, 1, 2, default, default, default, ReadOnlySpan<ushort>.Empty, 0, default));
        Assert.Equal(-1, t.Top(0, ReadOnlySpan<uint>.Empty));
        Assert.Equal(-1, t.Visible());
    }

    [Fact]
    public void Buffer_encodes_integers_points_rects_and_coordinates()
    {
        var b = new Draw9Buffer();
        Assert.True(b.Ok);
        Assert.False(b.Error);
        Assert.Equal(0, b.Length);
        b.Put(new byte[] { 1, 2, 3 });
        Assert.Equal(3, b.Length);
        Assert.Equal(new byte[] { 1, 2, 3 }, b.ToArray());

        b.Reset();
        Assert.Equal(0, b.Length);
        b.PutUInt16(0x1234);
        b.PutUInt32(0x89ABCDEFu);
        b.PutPoint(new Draw9Point(-2, 0x01020304));
        b.PutRect(new Draw9Rect(-1, 2, -3, 4));
        Assert.Equal(new byte[]
        {
            0x34, 0x12,
            0xEF, 0xCD, 0xAB, 0x89,
            0xFE, 0xFF, 0xFF, 0xFF, 0x04, 0x03, 0x02, 0x01,
            0xFF, 0xFF, 0xFF, 0xFF, 0x02, 0, 0, 0,
            0xFD, 0xFF, 0xFF, 0xFF, 0x04, 0, 0, 0,
        }, b.ToArray());

        b.Reset();
        b.PutCoord(10, 73); // delta 63: inline one-byte delta
        b.PutCoord(10, -54); // delta -64: inline one-byte delta
        b.PutCoord(10, 74); // delta 64: absolute three-byte coordinate
        b.PutCoord(10, -55); // delta -65: absolute three-byte coordinate
        b.PutCoord(0, 0x123456);
        Assert.Equal(new byte[]
        {
            0x3F, 0x40,
            0xCA, 0x00, 0x00,
            0xC9, 0xFF, 0xFF,
            0xD6, 0x68, 0x24,
        }, b.ToArray());
    }

    [Fact]
    public void Buffer_error_flag_skips_put_and_reset_clears_it()
    {
        var b = new Draw9Buffer();
        var field = typeof(Draw9Buffer).GetField("<Error>k__BackingField",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        field.SetValue(b, true);
        Assert.False(b.Ok);
        Assert.True(b.Error);
        b.Put(new byte[] { 1, 2 });
        Assert.Equal(0, b.Length);
        b.PutByte(7);
        Assert.Equal(1, b.Length);
        b.Reset();
        Assert.True(b.Ok);
        Assert.False(b.Error);
        Assert.Equal(0, b.Length);
        b.Put(new byte[] { 9 });
        Assert.Equal(new byte[] { 9 }, b.ToArray());
    }
}
