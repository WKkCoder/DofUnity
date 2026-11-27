using System.IO.Compression;
using System.Text;

namespace Dnf.NetFake.Tests;

/// <summary>"存储块"zlib:放弃回城窗口里两帧压缩内层要精确的帧体长度(17 与 57),靠它拼出来。</summary>
public sealed class FakeStoredZlibTests
{
    [Fact]
    public void Six_zero_bytes_make_exactly_this_17_byte_stream()
    {
        byte[] stored = FakeWireCodec.ZlibStored(new byte[6]);

        // 78 01 | 01 | LEN=6 | NLEN=0xFFF9 | 6 个 0 | Adler-32 = (b=6)<<16 | (a=1) = 0x00060001
        byte[] expected =
        {
            0x78, 0x01,
            0x01, 0x06, 0x00, 0xF9, 0xFF,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x06, 0x00, 0x01,
        };
        Assert.Equal(expected, stored);
        Assert.Equal(17, stored.Length);
    }

    [Fact]
    public void Forty_six_zero_bytes_make_a_57_byte_stream()
    {
        byte[] stored = FakeWireCodec.ZlibStored(new byte[46]);

        Assert.Equal(57, stored.Length);
        // LEN=46=0x002E,NLEN=0xFFD1
        Assert.Equal(new byte[] { 0x78, 0x01, 0x01, 0x2E, 0x00, 0xD1, 0xFF }, stored[..7]);
        // Adler-32 = (b=46)<<16 | 1 = 0x002E0001
        Assert.Equal(new byte[] { 0x00, 0x2E, 0x00, 0x01 }, stored[^4..]);
    }

    [Fact]
    public void The_total_length_is_eleven_plus_the_raw_length()
    {
        foreach (int n in new[] { 0, 1, 6, 46, 255, 256, 1000, 65535 })
        {
            Assert.Equal(11 + n, FakeWireCodec.ZlibStored(new byte[n]).Length);
        }
    }

    [Fact]
    public void Adler32_matches_the_published_vectors()
    {
        Assert.Equal(1u, FakeWireCodec.Adler32(Array.Empty<byte>()));
        Assert.Equal(0x11E60398u, FakeWireCodec.Adler32(Encoding.ASCII.GetBytes("Wikipedia")));
        Assert.Equal(0x024D0127u, FakeWireCodec.Adler32(Encoding.ASCII.GetBytes("abc")));
    }

    [Fact]
    public void A_standard_zlib_reader_decodes_the_stored_stream_back_to_the_raw_bytes()
    {
        byte[] raw = new byte[300];
        for (int i = 0; i < raw.Length; i++)
        {
            raw[i] = (byte)(i * 7 + 3);
        }

        byte[] stored = FakeWireCodec.ZlibStored(raw);
        using var input = new MemoryStream(stored);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);

        Assert.Equal(raw, output.ToArray());
    }

    [Fact]
    public void The_header_passes_the_zlib_header_check_the_client_applies()
    {
        byte[] stored = FakeWireCodec.ZlibStored(new byte[3]);

        Assert.Equal(8, stored[0] & 0x0F);
        Assert.Equal(0, ((stored[0] << 8) | stored[1]) % 31);
    }

    [Fact]
    public void More_than_one_block_worth_of_data_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FakeWireCodec.ZlibStored(new byte[65536]));
    }
}
