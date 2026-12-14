namespace StbImageSharp.Decoders;
/// <summary>
/// Provides methods to test, get information about and decode JPG images.
/// </summary>
internal static class JpgDecoder
{
    private static readonly byte[] _stbiProcessMarkerTag = { 65, 100, 111, 98, 101, 0 };
    private static readonly byte[] _stbiProcessFrameHeaderRgb = { 82, 71, 66 };

    private delegate void delegate0(FakePtr<byte> arg0, int arg1, FakePtr<short> arg2);

    private delegate void delegate1(FakePtr<byte> arg0, FakePtr<byte> arg1, FakePtr<byte> arg2, FakePtr<byte> arg3, int arg4, int arg5);

    private delegate FakePtr<byte> delegate2(FakePtr<byte> arg0, FakePtr<byte> arg1, FakePtr<byte> arg2, int arg3, int arg4);

    private static uint[] _stbiBmask =
        { 0, 1, 3, 7, 15, 31, 63, 127, 255, 511, 1023, 2047, 4095, 8191, 16383, 32767, 65535 };

    private static int[] _stbiJbias =
        { 0, -1, -3, -7, -15, -31, -63, -127, -255, -511, -1023, -2047, -4095, -8191, -16383, -32767 };

    private static byte[] _stbiJpegDezigzag =
    {
            0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7,
            14, 21, 28, 35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46,
            53, 60, 61, 54, 47, 55, 62, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63
        };

    /// <summary>Decodes a JPEG image from the specified stream.</summary>
    /// <param name="s">Stream containing the image data.</param>
    /// <param name="req_comp">Requested color components, or <c>null</c> for default.</param>
    /// <returns>The decoded image result.</returns>
    public static ImageResult Decode(Stream s, ColorComponents? req_comp = null)
    {
        var j = new stbi__jpeg();
        j.s = s;
        stbi__setup_jpeg(j);

        int x, y, comp;
        var data = load_jpeg_image(j, out x, out y, out comp, req_comp.ToInternalValue());

        var result = new ImageResult
        {
            Width = x,
            Height = y,
            SourceComp = (ColorComponents)comp
        };

        result.Comp = req_comp ?? result.SourceComp;
        result.Data = data.Data;

        return result;
    }

    private static int stbi__build_huffman(stbi__huffman h, int[] count)
    {
        var i = 0;
        var j = 0;
        var k = 0;
        uint code = 0;
        for (i = 0; i < 16; ++i)
        {
            for (j = 0; j < count[i]; ++j)
            {
                h.size[k++] = (byte)(i + 1);
                if (k >= 257)
                    throw new InvalidDataException("bad size list");
            }
        }

        h.size[k] = 0;
        code = 0;
        k = 0;
        for (j = 1; j <= 16; ++j)
        {
            h.delta[j] = (int)(k - code);
            if (h.size[k] == j)
            {
                while (h.size[k] == j)
                    h.code[k++] = (ushort)code++;

                if (code - 1 >= 1u << j)
                    throw new InvalidDataException("bad code lengths");
            }

            h.maxcode[j] = code << (16 - j);
            code <<= 1;
        }

        h.maxcode[j] = 0xffffffff;
        h.fast.Set((byte)255);
        for (i = 0; i < k; ++i)
        {
            int s = h.size[i];
            if (s <= 9)
            {
                var c = h.code[i] << (9 - s);
                var m = 1 << (9 - s);
                for (j = 0; j < m; ++j)
                    h.fast[c + j] = (byte)i;
            }
        }

        return 1;
    }

    private static void stbi__build_fast_ac(short[] fast_ac, stbi__huffman h)
    {
        var i = 0;
        for (i = 0; i < 1 << 9; ++i)
        {
            var fast = h.fast[i];
            fast_ac[i] = 0;
            if (fast < 255)
            {
                int rs = h.values[fast];
                var run = (rs >> 4) & 15;
                var magbits = rs & 15;
                int len = h.size[fast];
                if (magbits != 0 && len + magbits <= 9)
                {
                    var k = ((i << len) & ((1 << 9) - 1)) >> (9 - magbits);
                    var m = 1 << (magbits - 1);
                    if (k < m)
                        k += (int)((~0U << magbits) + 1);
                    if (k >= -128 && k <= 127)
                        fast_ac[i] = (short)(k * 256 + run * 16 + len + magbits);
                }
            }
        }
    }

    private static void stbi__grow_buffer_unsafe(stbi__jpeg j)
    {
        do
        {
            var b = (uint)(j.nomore != 0 ? 0 : j.s.stbi__get8());
            if (b == 0xff)
            {
                int c = j.s.stbi__get8();
                while (c == 0xff)
                    c = j.s.stbi__get8();

                if (c != 0)
                {
                    j.marker = (byte)c;
                    j.nomore = 1;
                    return;
                }
            }

            j.code_buffer |= b << (24 - j.code_bits);
            j.code_bits += 8;
        } while (j.code_bits <= 24);
    }

    private static int stbi__jpeg_huff_decode(stbi__jpeg j, stbi__huffman h)
    {
        uint temp = 0;
        var c = 0;
        var k = 0;
        if (j.code_bits < 16)
            stbi__grow_buffer_unsafe(j);
        c = (int)((j.code_buffer >> (32 - 9)) & ((1 << 9) - 1));
        k = h.fast[c];
        if (k < 255)
        {
            int s = h.size[k];
            if (s > j.code_bits)
                return -1;
            j.code_buffer <<= s;
            j.code_bits -= s;
            return h.values[k];
        }

        temp = j.code_buffer >> 16;
        for (k = 9 + 1; ; ++k)
            if (temp < h.maxcode[k])
                break;

        if (k == 17)
        {
            j.code_bits -= 16;
            return -1;
        }

        if (k > j.code_bits)
            return -1;
        c = (int)(((j.code_buffer >> (32 - k)) & _stbiBmask[k]) + h.delta[k]);
        if (c < 0 || c >= 256)
            return -1;
        j.code_bits -= k;
        j.code_buffer <<= k;
        return h.values[c];
    }

    private static int stbi__extend_receive(stbi__jpeg j, int n)
    {
        uint k = 0;
        var sgn = 0;
        if (j.code_bits < n)
            stbi__grow_buffer_unsafe(j);
        if (j.code_bits < n)
            return 0;
        sgn = (int)(j.code_buffer >> 31);
        k = Utility._lrotl(j.code_buffer, n);
        j.code_buffer = k & ~_stbiBmask[n];
        k &= _stbiBmask[n];
        j.code_bits -= n;
        return (int)(k + (_stbiJbias[n] & (sgn - 1)));
    }

    private static int stbi__jpeg_get_bits(stbi__jpeg j, int n)
    {
        uint k = 0;
        if (j.code_bits < n)
            stbi__grow_buffer_unsafe(j);
        if (j.code_bits < n)
            return 0;
        k = Utility._lrotl(j.code_buffer, n);
        j.code_buffer = k & ~_stbiBmask[n];
        k &= _stbiBmask[n];
        j.code_bits -= n;
        return (int)k;
    }

    private static int stbi__jpeg_get_bit(stbi__jpeg j)
    {
        uint k = 0;
        if (j.code_bits < 1)
            stbi__grow_buffer_unsafe(j);
        if (j.code_bits < 1)
            return 0;
        k = j.code_buffer;
        j.code_buffer <<= 1;
        --j.code_bits;
        return (int)(k & 0x80000000);
    }

    private static int stbi__jpeg_decode_block(stbi__jpeg j, FakePtr<short> data, stbi__huffman hdc, stbi__huffman hac,
        short[] fac, int b, ushort[] dequant)
    {
        var diff = 0;
        var dc = 0;
        var k = 0;
        var t = 0;
        if (j.code_bits < 16)
            stbi__grow_buffer_unsafe(j);
        t = stbi__jpeg_huff_decode(j, hdc);
        if (t < 0 || t > 15)
            throw new InvalidDataException("bad huffman code");
        data.Set(0, 64);
        diff = t != 0 ? stbi__extend_receive(j, t) : 0;
        if (Utility.stbi__addints_valid(j.img_comp[b].dc_pred, diff) == 0)
            throw new InvalidDataException("bad delta");
        dc = j.img_comp[b].dc_pred + diff;
        j.img_comp[b].dc_pred = dc;
        if (Utility.stbi__mul2shorts_valid(dc, dequant[0]) == 0)
            throw new InvalidDataException("can't merge dc and ac");
        data[0] = (short)(dc * dequant[0]);
        k = 1;
        do
        {
            uint zig = 0;
            var c = 0;
            var r = 0;
            var s = 0;
            if (j.code_bits < 16)
                stbi__grow_buffer_unsafe(j);
            c = (int)((j.code_buffer >> (32 - 9)) & ((1 << 9) - 1));
            r = fac[c];
            if (r != 0)
            {
                k += (r >> 4) & 15;
                s = r & 15;
                if (s > j.code_bits)
                    throw new InvalidDataException("bad huffman code");
                j.code_buffer <<= s;
                j.code_bits -= s;
                zig = _stbiJpegDezigzag[k++];
                data[zig] = (short)((r >> 8) * dequant[zig]);
            }
            else
            {
                var rs = stbi__jpeg_huff_decode(j, hac);
                if (rs < 0)
                    throw new InvalidDataException("bad huffman code");
                s = rs & 15;
                r = rs >> 4;
                if (s == 0)
                {
                    if (rs != 0xf0)
                        break;
                    k += 16;
                }
                else
                {
                    k += r;
                    zig = _stbiJpegDezigzag[k++];
                    data[zig] = (short)(stbi__extend_receive(j, s) * dequant[zig]);
                }
            }
        } while (k < 64);

        return 1;
    }

    private static int stbi__jpeg_decode_block_prog_dc(stbi__jpeg j, FakePtr<short> data, stbi__huffman hdc, int b)
    {
        var diff = 0;
        var dc = 0;
        var t = 0;
        if (j.spec_end != 0)
            throw new InvalidDataException("can't merge dc and ac");
        if (j.code_bits < 16)
            stbi__grow_buffer_unsafe(j);
        if (j.succ_high == 0)
        {
            data.Set(0, 64);
            t = stbi__jpeg_huff_decode(j, hdc);
            if (t < 0 || t > 15)
                throw new InvalidDataException("can't merge dc and ac");
            diff = t != 0 ? stbi__extend_receive(j, t) : 0;
            if (Utility.stbi__addints_valid(j.img_comp[b].dc_pred, diff) == 0)
                throw new InvalidDataException("bad delta");
            dc = j.img_comp[b].dc_pred + diff;
            j.img_comp[b].dc_pred = dc;
            if (Utility.stbi__mul2shorts_valid(dc, 1 << j.succ_low) == 0)
                throw new InvalidDataException("can't merge dc and ac");
            data[0] = (short)(dc * (1 << j.succ_low));
        }
        else
        {
            if (stbi__jpeg_get_bit(j) != 0)
                data[0] += (short)(1 << j.succ_low);
        }

        return 1;
    }

    private static int stbi__jpeg_decode_block_prog_ac(stbi__jpeg j, FakePtr<short> data, stbi__huffman hac, short[] fac)
    {
        var k = 0;
        if (j.spec_start == 0)
            throw new InvalidDataException("can't merge dc and ac");
        if (j.succ_high == 0)
        {
            var shift = j.succ_low;
            if (j.eob_run != 0)
            {
                --j.eob_run;
                return 1;
            }

            k = j.spec_start;
            do
            {
                uint zig = 0;
                var c = 0;
                var r = 0;
                var s = 0;
                if (j.code_bits < 16)
                    stbi__grow_buffer_unsafe(j);
                c = (int)((j.code_buffer >> (32 - 9)) & ((1 << 9) - 1));
                r = fac[c];
                if (r != 0)
                {
                    k += (r >> 4) & 15;
                    s = r & 15;
                    if (s > j.code_bits)
                        throw new InvalidDataException("bad huffman code");
                    j.code_buffer <<= s;
                    j.code_bits -= s;
                    zig = _stbiJpegDezigzag[k++];
                    data[zig] = (short)((r >> 8) * (1 << shift));
                }
                else
                {
                    var rs = stbi__jpeg_huff_decode(j, hac);
                    if (rs < 0)
                        throw new InvalidDataException("bad huffman code");
                    s = rs & 15;
                    r = rs >> 4;
                    if (s == 0)
                    {
                        if (r < 15)
                        {
                            j.eob_run = 1 << r;
                            if (r != 0)
                                j.eob_run += stbi__jpeg_get_bits(j, r);
                            --j.eob_run;
                            break;
                        }

                        k += 16;
                    }
                    else
                    {
                        k += r;
                        zig = _stbiJpegDezigzag[k++];
                        data[zig] = (short)(stbi__extend_receive(j, s) * (1 << shift));
                    }
                }
            } while (k <= j.spec_end);
        }
        else
        {
            var bit = (short)(1 << j.succ_low);
            if (j.eob_run != 0)
            {
                --j.eob_run;
                for (k = j.spec_start; k <= j.spec_end; ++k)
                {
                    var p = data.SubBuffer(_stbiJpegDezigzag[k]);
                    if (p.FirstValue != 0)
                    {
                        if (stbi__jpeg_get_bit(j) != 0)
                        {
                            if ((p.FirstValue & bit) == 0)
                            {
                                if (p.FirstValue > 0)
                                    p.FirstValue += bit;
                                else
                                    p.FirstValue -= bit;
                            }
                        }
                    }
                }
            }
            else
            {
                k = j.spec_start;
                do
                {
                    var r = 0;
                    var s = 0;
                    var rs = stbi__jpeg_huff_decode(j, hac);
                    if (rs < 0)
                        throw new InvalidDataException("bad huffman code");
                    s = rs & 15;
                    r = rs >> 4;
                    if (s == 0)
                    {
                        if (r < 15)
                        {
                            j.eob_run = (1 << r) - 1;
                            if (r != 0)
                                j.eob_run += stbi__jpeg_get_bits(j, r);
                            r = 64;
                        }
                    }
                    else
                    {
                        if (s != 1)
                            throw new InvalidDataException("bad huffman code");
                        if (stbi__jpeg_get_bit(j) != 0)
                            s = bit;
                        else
                            s = -bit;
                    }

                    while (k <= j.spec_end)
                    {
                        var p = data.SubBuffer(_stbiJpegDezigzag[k++]);
                        if (p.FirstValue != 0)
                        {
                            if (stbi__jpeg_get_bit(j) != 0)
                            {
                                if ((p.FirstValue & bit) == 0)
                                {
                                    if (p.FirstValue > 0)
                                        p.FirstValue += bit;
                                    else
                                        p.FirstValue -= bit;
                                }
                            }
                        }
                        else
                        {
                            if (r == 0)
                            {
                                p.FirstValue = (short)s;
                                break;
                            }

                            --r;
                        }
                    }
                } while (k <= j.spec_end);
            }
        }

        return 1;
    }

    private static void stbi__idct_block(FakePtr<byte> _out_, int out_stride, FakePtr<short> data)
    {
        var i = 0;
        var val = new int[64];
        var v = new FakePtr<int>(val);
        FakePtr<byte> o;
        var d = data;
        for (i = 0; i < 8; ++i, ++d.Offset, ++v.Offset)
            if (d[8] == 0 && d[16] == 0 && d[24] == 0 && d[32] == 0 && d[40] == 0 && d[48] == 0 && d[56] == 0)
            {
                var dcterm = d[0] * 4;
                v[0] = v[8] = v[16] = v[24] = v[32] = v[40] = v[48] = v[56] = dcterm;
            }
            else
            {
                var t0 = 0;
                var t1 = 0;
                var t2 = 0;
                var t3 = 0;
                var p1 = 0;
                var p2 = 0;
                var p3 = 0;
                var p4 = 0;
                var p5 = 0;
                var x0 = 0;
                var x1 = 0;
                var x2 = 0;
                var x3 = 0;
                p2 = d[16];
                p3 = d[48];
                p1 = (p2 + p3) * (int)(0.5411961f * 4096 + 0.5);
                t2 = p1 + p3 * (int)(-1.847759065f * 4096 + 0.5);
                t3 = p1 + p2 * (int)(0.765366865f * 4096 + 0.5);
                p2 = d[0];
                p3 = d[32];
                t0 = (p2 + p3) * 4096;
                t1 = (p2 - p3) * 4096;
                x0 = t0 + t3;
                x3 = t0 - t3;
                x1 = t1 + t2;
                x2 = t1 - t2;
                t0 = d[56];
                t1 = d[40];
                t2 = d[24];
                t3 = d[8];
                p3 = t0 + t2;
                p4 = t1 + t3;
                p1 = t0 + t3;
                p2 = t1 + t2;
                p5 = (p3 + p4) * (int)(1.175875602f * 4096 + 0.5);
                t0 = t0 * (int)(0.298631336f * 4096 + 0.5);
                t1 = t1 * (int)(2.053119869f * 4096 + 0.5);
                t2 = t2 * (int)(3.072711026f * 4096 + 0.5);
                t3 = t3 * (int)(1.501321110f * 4096 + 0.5);
                p1 = p5 + p1 * (int)(-0.899976223f * 4096 + 0.5);
                p2 = p5 + p2 * (int)(-2.562915447f * 4096 + 0.5);
                p3 = p3 * (int)(-1.961570560f * 4096 + 0.5);
                p4 = p4 * (int)(-0.390180644f * 4096 + 0.5);
                t3 += p1 + p4;
                t2 += p2 + p3;
                t1 += p2 + p4;
                t0 += p1 + p3;
                x0 += 512;
                x1 += 512;
                x2 += 512;
                x3 += 512;
                v[0] = (x0 + t3) >> 10;
                v[56] = (x0 - t3) >> 10;
                v[8] = (x1 + t2) >> 10;
                v[48] = (x1 - t2) >> 10;
                v[16] = (x2 + t1) >> 10;
                v[40] = (x2 - t1) >> 10;
                v[24] = (x3 + t0) >> 10;
                v[32] = (x3 - t0) >> 10;
            }

        for (i = 0, v = new FakePtr<int>(val), o = _out_; i < 8; ++i, v += 8, o += out_stride)
        {
            var t0 = 0;
            var t1 = 0;
            var t2 = 0;
            var t3 = 0;
            var p1 = 0;
            var p2 = 0;
            var p3 = 0;
            var p4 = 0;
            var p5 = 0;
            var x0 = 0;
            var x1 = 0;
            var x2 = 0;
            var x3 = 0;
            p2 = v[2];
            p3 = v[6];
            p1 = (p2 + p3) * (int)(0.5411961f * 4096 + 0.5);
            t2 = p1 + p3 * (int)(-1.847759065f * 4096 + 0.5);
            t3 = p1 + p2 * (int)(0.765366865f * 4096 + 0.5);
            p2 = v[0];
            p3 = v[4];
            t0 = (p2 + p3) * 4096;
            t1 = (p2 - p3) * 4096;
            x0 = t0 + t3;
            x3 = t0 - t3;
            x1 = t1 + t2;
            x2 = t1 - t2;
            t0 = v[7];
            t1 = v[5];
            t2 = v[3];
            t3 = v[1];
            p3 = t0 + t2;
            p4 = t1 + t3;
            p1 = t0 + t3;
            p2 = t1 + t2;
            p5 = (p3 + p4) * (int)(1.175875602f * 4096 + 0.5);
            t0 = t0 * (int)(0.298631336f * 4096 + 0.5);
            t1 = t1 * (int)(2.053119869f * 4096 + 0.5);
            t2 = t2 * (int)(3.072711026f * 4096 + 0.5);
            t3 = t3 * (int)(1.501321110f * 4096 + 0.5);
            p1 = p5 + p1 * (int)(-0.899976223f * 4096 + 0.5);
            p2 = p5 + p2 * (int)(-2.562915447f * 4096 + 0.5);
            p3 = p3 * (int)(-1.961570560f * 4096 + 0.5);
            p4 = p4 * (int)(-0.390180644f * 4096 + 0.5);
            t3 += p1 + p4;
            t2 += p2 + p3;
            t1 += p2 + p4;
            t0 += p1 + p3;
            x0 += 65536 + (128 << 17);
            x1 += 65536 + (128 << 17);
            x2 += 65536 + (128 << 17);
            x3 += 65536 + (128 << 17);
            o[0] = Utility.stbi__clamp((x0 + t3) >> 17);
            o[7] = Utility.stbi__clamp((x0 - t3) >> 17);
            o[1] = Utility.stbi__clamp((x1 + t2) >> 17);
            o[6] = Utility.stbi__clamp((x1 - t2) >> 17);
            o[2] = Utility.stbi__clamp((x2 + t1) >> 17);
            o[5] = Utility.stbi__clamp((x2 - t1) >> 17);
            o[3] = Utility.stbi__clamp((x3 + t0) >> 17);
            o[4] = Utility.stbi__clamp((x3 - t0) >> 17);
        }
    }

    private static byte stbi__get_marker(stbi__jpeg j)
    {
        byte x = 0;
        if (j.marker != 0xff)
        {
            x = j.marker;
            j.marker = 0xff;
            return x;
        }

        x = j.s.stbi__get8();
        if (x != 0xff)
            return 0xff;
        while (x == 0xff)
            x = j.s.stbi__get8();

        return x;
    }

    private static void stbi__jpeg_reset(stbi__jpeg j)
    {
        j.code_bits = 0;
        j.code_buffer = 0;
        j.nomore = 0;
        j.img_comp[0].dc_pred = j.img_comp[1].dc_pred = j.img_comp[2].dc_pred = j.img_comp[3].dc_pred = 0;
        j.marker = 0xff;
        j.todo = j.restart_interval != 0 ? j.restart_interval : 0x7fffffff;
        j.eob_run = 0;
    }

    private static int stbi__parse_entropy_coded_data(stbi__jpeg z)
    {
        stbi__jpeg_reset(z);
        if (z.progressive == 0)
        {
            var data = new FakePtr<short>(64);
            if (z.scan_n == 1)
            {
                var i = 0;
                var j = 0;
                var n = z.order[0];
                var w = (z.img_comp[n].x + 7) >> 3;
                var h = (z.img_comp[n].y + 7) >> 3;
                for (j = 0; j < h; ++j)
                    for (i = 0; i < w; ++i)
                    {
                        var ha = z.img_comp[n].ha;
                        if (stbi__jpeg_decode_block(z, data, z.huff_dc[z.img_comp[n].hd], z.huff_ac[ha],
                            z.fast_ac[ha], n, z.dequant[z.img_comp[n].tq]) == 0)
                            return 0;

                        z.idct_block_kernel(z.img_comp[n].data + z.img_comp[n].w2 * j * 8 + i * 8, z.img_comp[n].w2,
                            data);
                        if (--z.todo <= 0)
                        {
                            if (z.code_bits < 24)
                                stbi__grow_buffer_unsafe(z);
                            if (!(z.marker >= 0xd0 && z.marker <= 0xd7))
                                return 1;
                            stbi__jpeg_reset(z);
                        }
                    }

                return 1;
            }
            else
            {
                var i = 0;
                var j = 0;
                var k = 0;
                var x = 0;
                var y = 0;
                for (j = 0; j < z.img_mcu_y; ++j)
                    for (i = 0; i < z.img_mcu_x; ++i)
                    {
                        for (k = 0; k < z.scan_n; ++k)
                        {
                            var n = z.order[k];
                            for (y = 0; y < z.img_comp[n].v; ++y)
                                for (x = 0; x < z.img_comp[n].h; ++x)
                                {
                                    var x2 = (i * z.img_comp[n].h + x) * 8;
                                    var y2 = (j * z.img_comp[n].v + y) * 8;
                                    var ha = z.img_comp[n].ha;

                                    if (stbi__jpeg_decode_block(z, data, z.huff_dc[z.img_comp[n].hd], z.huff_ac[ha],
                                    z.fast_ac[ha], n, z.dequant[z.img_comp[n].tq]) == 0)
                                        return 0;

                                    z.idct_block_kernel(z.img_comp[n].data + z.img_comp[n].w2 * y2 + x2, z.img_comp[n].w2,
                                        data);
                                }
                        }

                        if (--z.todo <= 0)
                        {
                            if (z.code_bits < 24)
                                stbi__grow_buffer_unsafe(z);
                            if (!(z.marker >= 0xd0 && z.marker <= 0xd7))
                                return 1;
                            stbi__jpeg_reset(z);
                        }
                    }

                return 1;
            }
        }

        if (z.scan_n == 1)
        {
            var i = 0;
            var j = 0;
            var n = z.order[0];
            var w = (z.img_comp[n].x + 7) >> 3;
            var h = (z.img_comp[n].y + 7) >> 3;
            for (j = 0; j < h; ++j)
                for (i = 0; i < w; ++i)
                {
                    var data = z.img_comp[n].coeff + 64 * (i + j * z.img_comp[n].coeff_w);
                    if (z.spec_start == 0)
                    {
                        if (stbi__jpeg_decode_block_prog_dc(z, data, z.huff_dc[z.img_comp[n].hd], n) == 0)
                            return 0;
                    }
                    else
                    {
                        var ha = z.img_comp[n].ha;
                        if (stbi__jpeg_decode_block_prog_ac(z, data, z.huff_ac[ha], z.fast_ac[ha]) == 0)
                            return 0;
                    }

                    if (--z.todo <= 0)
                    {
                        if (z.code_bits < 24)
                            stbi__grow_buffer_unsafe(z);
                        if (!(z.marker >= 0xd0 && z.marker <= 0xd7))
                            return 1;
                        stbi__jpeg_reset(z);
                    }
                }

            return 1;
        }
        else
        {
            var i = 0;
            var j = 0;
            var k = 0;
            var x = 0;
            var y = 0;
            for (j = 0; j < z.img_mcu_y; ++j)
                for (i = 0; i < z.img_mcu_x; ++i)
                {
                    for (k = 0; k < z.scan_n; ++k)
                    {
                        var n = z.order[k];
                        for (y = 0; y < z.img_comp[n].v; ++y)
                            for (x = 0; x < z.img_comp[n].h; ++x)
                            {
                                var x2 = i * z.img_comp[n].h + x;
                                var y2 = j * z.img_comp[n].v + y;
                                var data = z.img_comp[n].coeff + 64 * (x2 + y2 * z.img_comp[n].coeff_w);

                                if (stbi__jpeg_decode_block_prog_dc(z, data, z.huff_dc[z.img_comp[n].hd], n) == 0)
                                    return 0;
                            }
                    }

                    if (--z.todo <= 0)
                    {
                        if (z.code_bits < 24)
                            stbi__grow_buffer_unsafe(z);
                        if (!(z.marker >= 0xd0 && z.marker <= 0xd7))
                            return 1;
                        stbi__jpeg_reset(z);
                    }
                }

            return 1;
        }
    }

    private static void stbi__jpeg_dequantize(FakePtr<short> data, ushort[] dequant)
    {
        var i = 0;
        for (i = 0; i < 64; ++i)
            data[i] *= (short)dequant[i];
    }

    private static void stbi__jpeg_finish(stbi__jpeg z)
    {
        if (z.progressive != 0)
        {
            var i = 0;
            var j = 0;
            var n = 0;
            for (n = 0; n < z.img_n; ++n)
            {
                var w = (z.img_comp[n].x + 7) >> 3;
                var h = (z.img_comp[n].y + 7) >> 3;
                for (j = 0; j < h; ++j)
                    for (i = 0; i < w; ++i)
                    {
                        var data = z.img_comp[n].coeff + 64 * (i + j * z.img_comp[n].coeff_w);
                        stbi__jpeg_dequantize(data, z.dequant[z.img_comp[n].tq]);
                        z.idct_block_kernel(z.img_comp[n].data + z.img_comp[n].w2 * j * 8 + i * 8, z.img_comp[n].w2,
                            data);
                    }
            }
        }
    }

    private static int stbi__process_marker(stbi__jpeg z, int m)
    {
        var L = 0;
        switch (m)
        {
            case 0xff:
                throw new InvalidDataException("expected marker");
            case 0xDD:
                if (z.s.stbi__get16be() != 4)
                    throw new InvalidDataException("bad DRI len");
                z.restart_interval = z.s.stbi__get16be();
                return 1;
            case 0xDB:
                L = z.s.stbi__get16be() - 2;
                while (L > 0)
                {
                    int q = z.s.stbi__get8();
                    var p = q >> 4;
                    var sixteen = p != 0 ? 1 : 0;
                    var t = q & 15;
                    var i = 0;
                    if (p != 0 && p != 1)
                        throw new InvalidDataException("bad DQT type");
                    if (t > 3)
                        throw new InvalidDataException("bad DQT table");
                    for (i = 0; i < 64; ++i)
                        z.dequant[t][_stbiJpegDezigzag[i]] =
                            (ushort)(sixteen != 0 ? z.s.stbi__get16be() : z.s.stbi__get8());
                    L -= sixteen != 0 ? 129 : 65;
                }

                return L == 0 ? 1 : 0;
            case 0xC4:
                L = z.s.stbi__get16be() - 2;
                var sizes = new int[16];
                while (L > 0)
                {
                    var i = 0;
                    var n = 0;
                    int q = z.s.stbi__get8();
                    var tc = q >> 4;
                    var th = q & 15;
                    if (tc > 1 || th > 3)
                        throw new InvalidDataException("bad DHT header");
                    for (i = 0; i < 16; ++i)
                    {
                        sizes[i] = z.s.stbi__get8();
                        n += sizes[i];
                    }
                    if (n > 256)
                        throw new InvalidDataException("bad DHT header");

                    L -= 17;
                    if (tc == 0)
                    {
                        var h = z.huff_dc[th];
                        if (stbi__build_huffman(h, sizes) == 0)
                            return 0;

                        var v = h.values;
                        for (i = 0; i < n; ++i)
                            v[i] = z.s.stbi__get8();
                    }
                    else
                    {
                        var a = z.huff_ac[th];
                        if (stbi__build_huffman(a, sizes) == 0)
                            return 0;

                        var v = a.values;
                        for (i = 0; i < n; ++i)
                            v[i] = z.s.stbi__get8();
                    }

                    if (tc != 0)
                    {
                        stbi__build_fast_ac(z.fast_ac[th], z.huff_ac[th]);
                    }
                    L -= n;
                }

                return L == 0 ? 1 : 0;
        }

        if (m >= 0xE0 && m <= 0xEF || m == 0xFE)
        {
            L = z.s.stbi__get16be();
            if (L < 2)
            {
                if (m == 0xFE)
                    throw new InvalidDataException("bad COM len");
                throw new InvalidDataException("bad APP len");
            }

            L -= 2;
            if (m == 0xE0 && L >= 5)
            {
                var ok = 1;
                var i = 0;
                for (i = 0; i < 5; ++i)
                    if (z.s.stbi__get8() != _stbiProcessMarkerTag[i])
                        ok = 0;
                L -= 5;
                if (ok != 0)
                    z.jfif = 1;
            }
            else if (m == 0xEE && L >= 12)
            {
                var ok = 1;
                var i = 0;
                for (i = 0; i < 6; ++i)
                    if (z.s.stbi__get8() != _stbiProcessMarkerTag[i])
                        ok = 0;
                L -= 6;
                if (ok != 0)
                {
                    z.s.stbi__get8();
                    z.s.stbi__get16be();
                    z.s.stbi__get16be();
                    z.app14_color_transform = z.s.stbi__get8();
                    L -= 6;
                }
            }

            z.s.stbi__skip(L);
            return 1;
        }

        throw new InvalidDataException("unknown marker");
    }

    private static int stbi__process_scan_header(stbi__jpeg z)
    {
        var i = 0;
        var Ls = z.s.stbi__get16be();
        z.scan_n = z.s.stbi__get8();
        if (z.scan_n < 1 || z.scan_n > 4 || z.scan_n > z.img_n)
            throw new InvalidDataException("bad SOS component count");
        if (Ls != 6 + 2 * z.scan_n)
            throw new InvalidDataException("bad SOS len");
        for (i = 0; i < z.scan_n; ++i)
        {
            int id = z.s.stbi__get8();
            var which = 0;
            int q = z.s.stbi__get8();
            for (which = 0; which < z.img_n; ++which)
                if (z.img_comp[which].id == id)
                    break;

            if (which == z.img_n)
                return 0;
            z.img_comp[which].hd = q >> 4;
            if (z.img_comp[which].hd > 3)
                throw new InvalidDataException("bad DC huff");
            z.img_comp[which].ha = q & 15;
            if (z.img_comp[which].ha > 3)
                throw new InvalidDataException("bad AC huff");
            z.order[i] = which;
        }

        {
            var aa = 0;
            z.spec_start = z.s.stbi__get8();
            z.spec_end = z.s.stbi__get8();
            aa = z.s.stbi__get8();
            z.succ_high = aa >> 4;
            z.succ_low = aa & 15;
            if (z.progressive != 0)
            {
                if (z.spec_start > 63 || z.spec_end > 63 || z.spec_start > z.spec_end || z.succ_high > 13 ||
                    z.succ_low > 13)
                    throw new InvalidDataException("bad SOS");
            }
            else
            {
                if (z.spec_start != 0)
                    throw new InvalidDataException("bad SOS");
                if (z.succ_high != 0 || z.succ_low != 0)
                    throw new InvalidDataException("bad SOS");
                z.spec_end = 63;
            }
        }

        return 1;
    }

    private static int stbi__process_frame_header(stbi__jpeg z, int scan)
    {
        var s = z.s;
        var Lf = 0;
        var p = 0;
        var i = 0;
        var q = 0;
        var h_max = 1;
        var v_max = 1;
        var c = 0;
        Lf = s.stbi__get16be();
        if (Lf < 11)
            throw new InvalidDataException("bad SOF len");
        p = s.stbi__get8();
        if (p != 8)
            throw new InvalidDataException("only 8-bit");
        z.img_y = (uint)s.stbi__get16be();
        if (z.img_y == 0)
            throw new InvalidDataException("no header height");
        z.img_x = (uint)s.stbi__get16be();
        if (z.img_x == 0)
            throw new InvalidDataException("0 width");
        if (z.img_y > 1 << 24)
            throw new InvalidDataException("too large");
        if (z.img_x > 1 << 24)
            throw new InvalidDataException("too large");
        if ((long)z.img_x * z.img_y * 4 > Array.MaxLength) { throw new InvalidDataException("JPEG output exceeds the array limit."); }
        c = s.stbi__get8();
        if (c != 3 && c != 1 && c != 4)
            throw new InvalidDataException("bad component count");
        z.img_n = c;
        for (i = 0; i < c; ++i)
        {
            z.img_comp[i].data = FakePtr<byte>.Null;
            z.img_comp[i].linebuf = FakePtr<byte>.Null;
        }

        if (Lf != 8 + 3 * z.img_n)
            throw new InvalidDataException("bad SOF len");
        z.rgb = 0;
        for (i = 0; i < z.img_n; ++i)
        {
            z.img_comp[i].id = s.stbi__get8();
            if (z.img_n == 3 && z.img_comp[i].id == _stbiProcessFrameHeaderRgb[i])
                ++z.rgb;
            q = s.stbi__get8();
            z.img_comp[i].h = q >> 4;
            if (z.img_comp[i].h == 0 || z.img_comp[i].h > 4)
                throw new InvalidDataException("bad H");
            z.img_comp[i].v = q & 15;
            if (z.img_comp[i].v == 0 || z.img_comp[i].v > 4)
                throw new InvalidDataException("bad V");
            z.img_comp[i].tq = s.stbi__get8();
            if (z.img_comp[i].tq > 3)
                throw new InvalidDataException("bad TQ");
        }

        if (scan != Constants.STBI__SCAN_load)
            return 1;

        for (i = 0; i < z.img_n; ++i)
        {
            if (z.img_comp[i].h > h_max)
                h_max = z.img_comp[i].h;
            if (z.img_comp[i].v > v_max)
                v_max = z.img_comp[i].v;
        }

        for (i = 0; i < z.img_n; ++i)
        {
            if (h_max % z.img_comp[i].h != 0)
                throw new InvalidDataException("bad H");
            if (v_max % z.img_comp[i].v != 0)
                throw new InvalidDataException("bad V");
        }

        z.img_h_max = h_max;
        z.img_v_max = v_max;
        z.img_mcu_w = h_max * 8;
        z.img_mcu_h = v_max * 8;
        z.img_mcu_x = (int)((z.img_x + z.img_mcu_w - 1) / z.img_mcu_w);
        z.img_mcu_y = (int)((z.img_y + z.img_mcu_h - 1) / z.img_mcu_h);
        for (i = 0; i < z.img_n; ++i)
        {
            z.img_comp[i].x = (int)((z.img_x * z.img_comp[i].h + h_max - 1) / h_max);
            z.img_comp[i].y = (int)((z.img_y * z.img_comp[i].v + v_max - 1) / v_max);
            z.img_comp[i].w2 = z.img_mcu_x * z.img_comp[i].h * 8;
            z.img_comp[i].h2 = z.img_mcu_y * z.img_comp[i].v * 8;
            z.img_comp[i].coeff = FakePtr<short>.Null;
            z.img_comp[i].linebuf = FakePtr<byte>.Null;
            z.img_comp[i].data = new FakePtr<byte>(checked((long)z.img_comp[i].w2 * z.img_comp[i].h2));
            if (z.progressive != 0)
            {
                z.img_comp[i].coeff_w = z.img_comp[i].w2 / 8;
                z.img_comp[i].coeff_h = z.img_comp[i].h2 / 8;
                z.img_comp[i].coeff = new FakePtr<short>(checked((long)z.img_comp[i].w2 * z.img_comp[i].h2));
            }
        }

        return 1;
    }

    private static bool stbi__decode_jpeg_header(stbi__jpeg z, int scan, bool throwOnError)
    {
        var m = 0;
        z.jfif = 0;
        z.app14_color_transform = -1;
        z.marker = 0xff;
        m = stbi__get_marker(z);
        if (!(m == 0xd8))
        {
            if (throwOnError)
            {
                throw new InvalidDataException("no SOI");
            }
            else
            {
                return false;
            }
        }

        if (scan == Constants.STBI__SCAN_type)
            return true;

        m = stbi__get_marker(z);
        while (!(m == 0xc0 || m == 0xc1 || m == 0xc2))
        {
            if (stbi__process_marker(z, m) == 0)
                return false;
            m = stbi__get_marker(z);
            while (m == 0xff)
            {
                if (z.s.stbi__at_eof())
                {
                    if (throwOnError)
                    {
                        throw new InvalidDataException("no SOF");
                    }
                    else
                    {
                        return false;
                    }
                }
                m = stbi__get_marker(z);
            }
        }

        z.progressive = m == 0xc2 ? 1 : 0;
        if (stbi__process_frame_header(z, scan) == 0)
            return false;
        return true;
    }

    private static byte stbi__skip_jpeg_junk_at_end(stbi__jpeg j)
    {
        while (!j.s.stbi__at_eof())
        {
            var x = j.s.stbi__get8();
            while (x == 0xff)
            {
                if (j.s.stbi__at_eof())
                    return 0xff;
                x = j.s.stbi__get8();
                if (x != 0x00 && x != 0xff)
                    return x;
            }
        }

        return 0xff;
    }

    private static int stbi__decode_jpeg_image(stbi__jpeg j)
    {
        var m = 0;
        for (m = 0; m < 4; m++)
        {
            j.img_comp[m].data = FakePtr<byte>.Null;
            j.img_comp[m].coeff = FakePtr<short>.Null;
        }

        j.restart_interval = 0;
        if (!stbi__decode_jpeg_header(j, Constants.STBI__SCAN_load, true))
            return 0;
        m = stbi__get_marker(j);
        while (!(m == 0xd9))
            if (m == 0xda)
            {
                if (stbi__process_scan_header(j) == 0)
                    return 0;
                if (stbi__parse_entropy_coded_data(j) == 0)
                    return 0;
                if (j.marker == 0xff)
                    j.marker = stbi__skip_jpeg_junk_at_end(j);

                m = stbi__get_marker(j);
                if (m >= 0xd0 && m <= 0xd7)
                    m = stbi__get_marker(j);
            }
            else if (m == 0xdc)
            {
                var Ld = j.s.stbi__get16be();
                var NL = (uint)j.s.stbi__get16be();
                if (Ld != 4)
                    throw new InvalidDataException("bad DNL len");
                if (NL != j.img_y)
                    throw new InvalidDataException("bad DNL height");
                m = stbi__get_marker(j);
            }
            else
            {
                if (stbi__process_marker(j, m) == 0)
                    return 1;
                m = stbi__get_marker(j);
            }

        if (j.progressive != 0)
            stbi__jpeg_finish(j);
        return 1;
    }

    private static FakePtr<byte> resample_row_1(FakePtr<byte> _out_, FakePtr<byte> in_near, FakePtr<byte> in_far, int w, int hs)
    {
        return in_near;
    }

    private static FakePtr<byte> stbi__resample_row_v_2(FakePtr<byte> _out_, FakePtr<byte> in_near, FakePtr<byte> in_far, int w, int hs)
    {
        var i = 0;
        for (i = 0; i < w; ++i)
            _out_[i] = (byte)((3 * in_near[i] + in_far[i] + 2) >> 2);

        return _out_;
    }

    private static FakePtr<byte> stbi__resample_row_h_2(FakePtr<byte> _out_, FakePtr<byte> in_near, FakePtr<byte> in_far, int w, int hs)
    {
        var i = 0;
        var input = in_near;
        if (w == 1)
        {
            _out_[0] = _out_[1] = input[0];
            return _out_;
        }

        _out_[0] = input[0];
        _out_[1] = (byte)((input[0] * 3 + input[1] + 2) >> 2);
        for (i = 1; i < w - 1; ++i)
        {
            var n = 3 * input[i] + 2;
            _out_[i * 2 + 0] = (byte)((n + input[i - 1]) >> 2);
            _out_[i * 2 + 1] = (byte)((n + input[i + 1]) >> 2);
        }

        _out_[i * 2 + 0] = (byte)((input[w - 2] * 3 + input[w - 1] + 2) >> 2);
        _out_[i * 2 + 1] = input[w - 1];
        return _out_;
    }

    private static FakePtr<byte> stbi__resample_row_hv_2(FakePtr<byte> _out_, FakePtr<byte> in_near, FakePtr<byte> in_far, int w, int hs)
    {
        var i = 0;
        var t0 = 0;
        var t1 = 0;
        if (w == 1)
        {
            _out_[0] = _out_[1] = (byte)((3 * in_near[0] + in_far[0] + 2) >> 2);
            return _out_;
        }

        t1 = 3 * in_near[0] + in_far[0];
        _out_[0] = (byte)((t1 + 2) >> 2);
        for (i = 1; i < w; ++i)
        {
            t0 = t1;
            t1 = 3 * in_near[i] + in_far[i];
            _out_[i * 2 - 1] = (byte)((3 * t0 + t1 + 8) >> 4);
            _out_[i * 2] = (byte)((3 * t1 + t0 + 8) >> 4);
        }

        _out_[w * 2 - 1] = (byte)((t1 + 2) >> 2);
        return _out_;
    }

    private static FakePtr<byte> stbi__resample_row_generic(FakePtr<byte> _out_, FakePtr<byte> in_near, FakePtr<byte> in_far, int w, int hs)
    {
        var i = 0;
        var j = 0;
        for (i = 0; i < w; ++i)
            for (j = 0; j < hs; ++j)
                _out_[i * hs + j] = in_near[i];

        return _out_;
    }

    private static void stbi__YCbCr_to_RGB_row(FakePtr<byte> _out_, FakePtr<byte> y, FakePtr<byte> pcb, FakePtr<byte> pcr, int count, int step)
    {
        var i = 0;
        for (i = 0; i < count; ++i)
        {
            var y_fixed = (y[i] << 20) + (1 << 19);
            var r = 0;
            var g = 0;
            var b = 0;
            var cr = pcr[i] - 128;
            var cb = pcb[i] - 128;
            r = y_fixed + cr * ((int)(1.40200f * 4096.0f + 0.5f) << 8);
            g = (int)(y_fixed + cr * -((int)(0.71414f * 4096.0f + 0.5f) << 8) +
                      ((cb * -((int)(0.34414f * 4096.0f + 0.5f) << 8)) & 0xffff0000));
            b = y_fixed + cb * ((int)(1.77200f * 4096.0f + 0.5f) << 8);
            r >>= 20;
            g >>= 20;
            b >>= 20;
            if ((uint)r > 255)
            {
                if (r < 0)
                    r = 0;
                else
                    r = 255;
            }

            if ((uint)g > 255)
            {
                if (g < 0)
                    g = 0;
                else
                    g = 255;
            }

            if ((uint)b > 255)
            {
                if (b < 0)
                    b = 0;
                else
                    b = 255;
            }

            _out_[0] = (byte)r;
            _out_[1] = (byte)g;
            _out_[2] = (byte)b;
            _out_[3] = 255;
            _out_ += step;
        }
    }

    private static void stbi__setup_jpeg(stbi__jpeg j)
    {
        j.idct_block_kernel = stbi__idct_block;
        j.YCbCr_to_RGB_kernel = stbi__YCbCr_to_RGB_row;
        j.resample_row_hv_2_kernel = stbi__resample_row_hv_2;
    }

    private static FakePtr<byte> load_jpeg_image(stbi__jpeg z, out int out_x, out int out_y, out int comp, int req_comp)
    {
        out_x = out_y = comp = 0;
        var n = 0;
        var decode_n = 0;
        var is_rgb = 0;
        z.img_n = 0;
        if (req_comp < 0 || req_comp > 4)
            throw new InvalidDataException("bad req_comp");
        if (stbi__decode_jpeg_image(z) == 0)
        {
            return FakePtr<byte>.Null;
        }

        n = req_comp != 0 ? req_comp : z.img_n >= 3 ? 3 : 1;
        is_rgb = z.img_n == 3 && (z.rgb == 3 || (z.app14_color_transform == 0 && z.jfif == 0)) ? 1 : 0;
        if (z.img_n == 3 && n < 3 && is_rgb == 0)
            decode_n = 1;
        else
            decode_n = z.img_n;
        if (decode_n <= 0)
        {
            return FakePtr<byte>.Null;
        }

        {
            var k = 0;
            uint i = 0;
            uint j = 0;
            FakePtr<byte> output;
            var coutput = new FakePtr<byte>[4]
            {
                    FakePtr<byte>.Null,
                    FakePtr<byte>.Null,
                    FakePtr<byte>.Null,
                    FakePtr<byte>.Null
            };
            var res_comp = new stbi__resample[4];
            res_comp[0] = new stbi__resample();
            res_comp[1] = new stbi__resample();
            res_comp[2] = new stbi__resample();
            res_comp[3] = new stbi__resample();
            for (k = 0; k < decode_n; ++k)
            {
                var r = res_comp[k];
                z.img_comp[k].linebuf = new FakePtr<byte>(z.img_x + 3);

                r.hs = z.img_h_max / z.img_comp[k].h;
                r.vs = z.img_v_max / z.img_comp[k].v;
                r.ystep = r.vs >> 1;
                r.w_lores = (int)((z.img_x + r.hs - 1) / r.hs);
                r.ypos = 0;
                r.line0 = r.line1 = z.img_comp[k].data;
                if (r.hs == 1 && r.vs == 1)
                    r.resample = resample_row_1;
                else if (r.hs == 1 && r.vs == 2)
                    r.resample = stbi__resample_row_v_2;
                else if (r.hs == 2 && r.vs == 1)
                    r.resample = stbi__resample_row_h_2;
                else if (r.hs == 2 && r.vs == 2)
                    r.resample = z.resample_row_hv_2_kernel;
                else
                    r.resample = stbi__resample_row_generic;
            }

            var size = checked((long)n * z.img_x * z.img_y);
            if (n < 4)
            {
                // Since we always set the alpha channel to 255, we need 1 additional byte if n < 4
                ++size;
            }

            output = new FakePtr<byte>(size);
            for (j = 0; j < z.img_y; ++j)
            {
                var _out_ = output + n * z.img_x * j;
                for (k = 0; k < decode_n; ++k)
                {
                    var r = res_comp[k];
                    var y_bot = r.ystep >= r.vs >> 1 ? 1 : 0;
                    coutput[k] = r.resample(z.img_comp[k].linebuf, y_bot != 0 ? r.line1 : r.line0,
                        y_bot != 0 ? r.line0 : r.line1, r.w_lores, r.hs);
                    if (++r.ystep >= r.vs)
                    {
                        r.ystep = 0;
                        r.line0 = r.line1;
                        if (++r.ypos < z.img_comp[k].y)
                            r.line1 += z.img_comp[k].w2;
                    }
                }

                if (n >= 3)
                {
                    var y = coutput[0];
                    if (z.img_n == 3)
                    {
                        if (is_rgb != 0)
                            for (i = 0; i < z.img_x; ++i)
                            {
                                _out_[0] = y[i];
                                _out_[1] = coutput[1][i];
                                _out_[2] = coutput[2][i];
                                _out_[3] = 255;
                                _out_ += n;
                            }
                        else
                            z.YCbCr_to_RGB_kernel(_out_, y, coutput[1], coutput[2], (int)z.img_x, n);
                    }
                    else if (z.img_n == 4)
                    {
                        if (z.app14_color_transform == 0)
                        {
                            for (i = 0; i < z.img_x; ++i)
                            {
                                var m = coutput[3][i];
                                _out_[0] = Utility.stbi__blinn_8x8(coutput[0][i], m);
                                _out_[1] = Utility.stbi__blinn_8x8(coutput[1][i], m);
                                _out_[2] = Utility.stbi__blinn_8x8(coutput[2][i], m);
                                _out_[3] = 255;
                                _out_ += n;
                            }
                        }
                        else if (z.app14_color_transform == 2)
                        {
                            z.YCbCr_to_RGB_kernel(_out_, y, coutput[1], coutput[2], (int)z.img_x, n);
                            for (i = 0; i < z.img_x; ++i)
                            {
                                var m = coutput[3][i];
                                _out_[0] = Utility.stbi__blinn_8x8((byte)(255 - _out_[0]), m);
                                _out_[1] = Utility.stbi__blinn_8x8((byte)(255 - _out_[1]), m);
                                _out_[2] = Utility.stbi__blinn_8x8((byte)(255 - _out_[2]), m);
                                _out_ += n;
                            }
                        }
                        else
                        {
                            z.YCbCr_to_RGB_kernel(_out_, y, coutput[1], coutput[2], (int)z.img_x, n);
                        }
                    }
                    else
                    {
                        for (i = 0; i < z.img_x; ++i)
                        {
                            _out_[0] = _out_[1] = _out_[2] = y[i];
                            _out_[3] = 255;
                            _out_ += n;
                        }
                    }
                }
                else
                {
                    if (is_rgb != 0)
                    {
                        if (n == 1)
                            for (i = 0; i < z.img_x; ++i)
                                _out_.Write(Utility.stbi__compute_y(coutput[0][i], coutput[1][i], coutput[2][i]));
                        else
                            for (i = 0; i < z.img_x; ++i, _out_ += 2)
                            {
                                _out_[0] = Utility.stbi__compute_y(coutput[0][i], coutput[1][i], coutput[2][i]);
                                _out_[1] = 255;
                            }
                    }
                    else if (z.img_n == 4 && z.app14_color_transform == 0)
                    {
                        for (i = 0; i < z.img_x; ++i)
                        {
                            var m = coutput[3][i];
                            var r = Utility.stbi__blinn_8x8(coutput[0][i], m);
                            var g = Utility.stbi__blinn_8x8(coutput[1][i], m);
                            var b = Utility.stbi__blinn_8x8(coutput[2][i], m);
                            _out_[0] = Utility.stbi__compute_y(r, g, b);
                            _out_[1] = 255;
                            _out_ += n;
                        }
                    }
                    else if (z.img_n == 4 && z.app14_color_transform == 2)
                    {
                        for (i = 0; i < z.img_x; ++i)
                        {
                            _out_[0] = Utility.stbi__blinn_8x8((byte)(255 - coutput[0][i]), coutput[3][i]);
                            _out_[1] = 255;
                            _out_ += n;
                        }
                    }
                    else
                    {
                        var y = coutput[0];
                        if (n == 1)
                            for (i = 0; i < z.img_x; ++i)
                                _out_[i] = y[i];
                        else
                            for (i = 0; i < z.img_x; ++i)
                            {
                                _out_.Write(y[i]);
                                _out_.Write(255);
                            }
                    }
                }
            }

            out_x = (int)z.img_x;
            out_y = (int)z.img_y;
            comp = z.img_n >= 3 ? 3 : 1;
            return output;
        }
    }

    private sealed class stbi__huffman
    {
        public readonly byte[] fast = new byte[512];
        public readonly ushort[] code = new ushort[256];
        public readonly byte[] values = new byte[256];
        public readonly byte[] size = new byte[257];
        public readonly uint[] maxcode = new uint[18];
        public readonly int[] delta = new int[17];
    }

    private sealed class stbi__jpeg
    {
        public int app14_color_transform;
        public int code_bits;
        public uint code_buffer;
        public ushort[][] dequant = Utility.CreateArray<ushort>(4, 64);
        public int eob_run;
        public short[][] fast_ac = Utility.CreateArray<short>(4, 512);
        public stbi__huffman[] huff_ac = new stbi__huffman[4];
        public stbi__huffman[] huff_dc = new stbi__huffman[4];
        public delegate0 idct_block_kernel = stbi__idct_block;
        public unnamed1[] img_comp = new unnamed1[4];
        public int img_h_max;
        public int img_mcu_h;
        public int img_mcu_w;
        public int img_mcu_x;
        public int img_mcu_y;
        public int img_v_max;
        public int jfif;
        public byte marker;
        public int nomore;
        public int[] order = new int[4];
        public int progressive;
        public delegate2 resample_row_hv_2_kernel = stbi__resample_row_hv_2;
        public int restart_interval;
        public int rgb;
        public Stream s = Stream.Null;
        public int scan_n;
        public int spec_end;
        public int spec_start;
        public int succ_high;
        public int succ_low;
        public int todo;
        public delegate1 YCbCr_to_RGB_kernel = stbi__YCbCr_to_RGB_row;
        public uint img_x;
        public uint img_y;
        public int img_n;

        public struct unnamed1
        {
            public int id;
            public int h;
            public int v;
            public int tq;
            public int hd;
            public int ha;
            public int dc_pred;
            public int x;
            public int y;
            public int w2;
            public int h2;
            public FakePtr<byte> data;
            public FakePtr<byte> linebuf;
            public FakePtr<short> coeff;
            public int coeff_w;
            public int coeff_h;
        }

        public stbi__jpeg()
        {
            for (var i = 0; i < huff_ac.Length; ++i)
            {
                huff_ac[i] = new stbi__huffman();
            }

            for (var i = 0; i < huff_dc.Length; ++i)
            {
                huff_dc[i] = new stbi__huffman();
            }
        }
    }

    private sealed class stbi__resample
    {
        public int hs;
        public FakePtr<byte> line0;
        public FakePtr<byte> line1;
        public delegate2 resample = resample_row_1;
        public int vs;
        public int w_lores;
        public int ypos;
        public int ystep;
    }
}
