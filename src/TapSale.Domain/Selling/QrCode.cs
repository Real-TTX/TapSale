using System.Text;

namespace TapSale.Domain.Selling;

/// <summary>
/// A QR code (ISO/IEC 18004) of a text, for the receipt: bytes in UTF-8, error correction M (a seventh of the code may be unreadable: crumpled paper), the smallest version it fits
/// in. Only the dark modules; who draws it leaves four light ones around. js/qr.js is the same for the browser.
/// </summary>
public sealed class QrCode
{
    // codewords of error correction per block, and blocks, at level M, by version
    private static readonly int[] EccPerBlock = [0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28];
    private static readonly int[] Blocks = [0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49];

    private readonly bool[,] _dark;
    private readonly bool[,] _fixed;

    private QrCode(int version)
    {
        Version = version;
        Size = (version * 4) + 17;
        _dark = new bool[Size, Size];
        _fixed = new bool[Size, Size];
    }

    public int Version { get; }

    /// <summary>The modules of one side.</summary>
    public int Size { get; }

    /// <summary>Whether a module is dark; outside of the code everything is light.</summary>
    public bool this[int x, int y] => x >= 0 && y >= 0 && x < Size && y < Size && _dark[y, x];

    /// <summary>The code of a text of at most 2331 bytes.</summary>
    public static QrCode Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var data = Encoding.UTF8.GetBytes(text);
        var version = 1;
        while (version <= 40 && 4 + LengthBits(version) + (data.Length * 8) > DataCodewords(version) * 8)
        {
            version++;
        }

        if (version > 40)
        {
            throw new ArgumentException("Too long for a QR code.", nameof(text));
        }

        var bits = new List<bool>();
        void Append(int value, int count)
        {
            for (var i = count - 1; i >= 0; i--)
            {
                bits.Add(((value >> i) & 1) != 0);
            }
        }

        Append(4, 4); // bytes
        Append(data.Length, LengthBits(version));
        foreach (var b in data)
        {
            Append(b, 8);
        }

        var capacity = DataCodewords(version) * 8;
        Append(0, Math.Min(4, capacity - bits.Count));
        Append(0, (8 - (bits.Count % 8)) % 8);
        for (var pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11)
        {
            Append(pad, 8);
        }

        var words = new byte[bits.Count / 8];
        for (var i = 0; i < bits.Count; i++)
        {
            words[i >> 3] |= (byte)((bits[i] ? 1 : 0) << (7 - (i & 7)));
        }

        var code = new QrCode(version);
        code.DrawFixed();
        code.DrawData(Interleave(words, version));
        code.Mask();
        return code;
    }

    private static int LengthBits(int version) => version < 10 ? 8 : 16;

    private static int RawModules(int version)
    {
        var modules = (((16 * version) + 128) * version) + 64;
        if (version >= 2)
        {
            var align = (version / 7) + 2;
            modules -= (((25 * align) - 10) * align) - 55;
            modules -= version >= 7 ? 36 : 0;
        }

        return modules;
    }

    private static int DataCodewords(int version) => (RawModules(version) / 8) - (EccPerBlock[version] * Blocks[version]);

    private static byte[] Interleave(byte[] data, int version)
    {
        var (count, ecc, raw) = (Blocks[version], EccPerBlock[version], RawModules(version) / 8);
        var shortBlocks = count - (raw % count);
        var shortLength = raw / count;
        var divisor = Divisor(ecc);
        var blocks = new List<byte[]>();
        for (int i = 0, at = 0; i < count; i++)
        {
            var length = shortLength - ecc + (i < shortBlocks ? 0 : 1);
            var block = new byte[shortLength + 1];
            data.AsSpan(at, length).CopyTo(block);
            Remainder(data.AsSpan(at, length), divisor).CopyTo(block, block.Length - ecc);
            blocks.Add(block);
            at += length;
        }

        var result = new List<byte>(raw);
        for (var i = 0; i < blocks[0].Length; i++)
        {
            for (var j = 0; j < count; j++)
            {
                // the place a short block does not have
                if (i != shortLength - ecc || j >= shortBlocks)
                {
                    result.Add(blocks[j][i]);
                }
            }
        }

        return [.. result];
    }

    private static byte Multiply(int x, int y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }

        return (byte)z;
    }

    private static byte[] Divisor(int degree)
    {
        var result = new byte[degree];
        result[^1] = 1;
        var root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                result[j] = (byte)(Multiply(result[j], root) ^ (j + 1 < degree ? result[j + 1] : 0));
            }

            root = Multiply(root, 2);
        }

        return result;
    }

    private static byte[] Remainder(ReadOnlySpan<byte> data, byte[] divisor)
    {
        var result = new byte[divisor.Length];
        foreach (var b in data)
        {
            var factor = b ^ result[0];
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;
            for (var i = 0; i < result.Length; i++)
            {
                result[i] ^= Multiply(divisor[i], factor);
            }
        }

        return result;
    }

    // ---- drawing ---------------------------------------------------------------------------------------------------------------------------------------

    private void Set(int x, int y, bool dark)
    {
        _dark[y, x] = dark;
        _fixed[y, x] = true;
    }

    private void DrawFixed()
    {
        for (var i = 0; i < Size; i++)
        {
            Set(6, i, i % 2 == 0);
            Set(i, 6, i % 2 == 0);
        }

        Finder(3, 3);
        Finder(Size - 4, 3);
        Finder(3, Size - 4);
        var at = Alignment();
        for (var i = 0; i < at.Length; i++)
        {
            for (var j = 0; j < at.Length; j++)
            {
                if (!((i == 0 && j == 0) || (i == 0 && j == at.Length - 1) || (i == at.Length - 1 && j == 0)))
                {
                    for (var dy = -2; dy <= 2; dy++)
                    {
                        for (var dx = -2; dx <= 2; dx++)
                        {
                            Set(at[i] + dx, at[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                        }
                    }
                }
            }
        }

        Format(0);
        if (Version >= 7)
        {
            var rest = Version;
            for (var i = 0; i < 12; i++)
            {
                rest = (rest << 1) ^ ((rest >> 11) * 0x1F25);
            }

            var bits = (Version << 12) | rest;
            for (var i = 0; i < 18; i++)
            {
                var dark = ((bits >> i) & 1) != 0;
                Set(Size - 11 + (i % 3), i / 3, dark);
                Set(i / 3, Size - 11 + (i % 3), dark);
            }
        }
    }

    private void Finder(int x, int y)
    {
        for (var dy = -4; dy <= 4; dy++)
        {
            for (var dx = -4; dx <= 4; dx++)
            {
                var distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                if (x + dx >= 0 && x + dx < Size && y + dy >= 0 && y + dy < Size)
                {
                    Set(x + dx, y + dy, distance is not (2 or 4));
                }
            }
        }
    }

    private int[] Alignment()
    {
        if (Version == 1)
        {
            return [];
        }

        var count = (Version / 7) + 2;
        var step = ((Version * 8) + (count * 3) + 5) / ((count * 4) - 4) * 2;
        var result = new int[count];
        result[0] = 6;
        for (int i = count - 1, position = Size - 7; i >= 1; i--, position -= step)
        {
            result[i] = position;
        }

        return result;
    }

    /// <summary>Level M (00) and the mask, twice.</summary>
    private void Format(int mask)
    {
        var rest = mask;
        for (var i = 0; i < 10; i++)
        {
            rest = (rest << 1) ^ ((rest >> 9) * 0x537);
        }

        var bits = ((mask << 10) | rest) ^ 0x5412;
        bool Bit(int i) => ((bits >> i) & 1) != 0;
        for (var i = 0; i <= 5; i++)
        {
            Set(8, i, Bit(i));
        }

        Set(8, 7, Bit(6));
        Set(8, 8, Bit(7));
        Set(7, 8, Bit(8));
        for (var i = 9; i < 15; i++)
        {
            Set(14 - i, 8, Bit(i));
        }

        for (var i = 0; i < 8; i++)
        {
            Set(Size - 1 - i, 8, Bit(i));
        }

        for (var i = 8; i < 15; i++)
        {
            Set(8, Size - 15 + i, Bit(i));
        }

        Set(8, Size - 8, true);
    }

    private void DrawData(byte[] words)
    {
        var i = 0;
        for (var right = Size - 1; right >= 1; right -= 2)
        {
            right = right == 6 ? 5 : right;
            for (var step = 0; step < Size; step++)
            {
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var y = ((right + 1) & 2) == 0 ? Size - 1 - step : step;
                    if (!_fixed[y, x] && i < words.Length * 8)
                    {
                        _dark[y, x] = ((words[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                        i++;
                    }
                }
            }
        }
    }

    /// <summary>The mask with the fewest patterns a reader stumbles over.</summary>
    private void Mask()
    {
        var (best, least) = (0, int.MaxValue);
        for (var mask = 0; mask < 8; mask++)
        {
            Apply(mask);
            Format(mask);
            var penalty = Penalty();
            (best, least) = penalty < least ? (mask, penalty) : (best, least);
            Apply(mask); // back again
        }

        Apply(best);
        Format(best);
    }

    private void Apply(int mask)
    {
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => ((x / 3) + (y / 2)) % 2 == 0,
                    5 => (x * y % 2) + (x * y % 3) == 0,
                    6 => ((x * y % 2) + (x * y % 3)) % 2 == 0,
                    _ => (((x + y) % 2) + (x * y % 3)) % 2 == 0,
                };
                _dark[y, x] ^= invert && !_fixed[y, x];
            }
        }
    }

    private int Penalty()
    {
        var penalty = 0;
        for (var turn = 0; turn < 2; turn++)
        {
            bool At(int line, int i) => turn == 0 ? _dark[line, i] : _dark[i, line];
            for (var line = 0; line < Size; line++)
            {
                var (colour, run) = (false, 0);
                var history = new int[7];
                for (var i = 0; i < Size; i++)
                {
                    if (At(line, i) == colour)
                    {
                        run++;
                        penalty += run == 5 ? 3 : run > 5 ? 1 : 0;
                        continue;
                    }

                    Push(run, history);
                    penalty += colour ? 0 : FinderLike(history) * 40;
                    (colour, run) = (At(line, i), 1);
                }

                if (colour)
                {
                    Push(run, history);
                    run = 0;
                }

                Push(run + Size, history);
                penalty += FinderLike(history) * 40;
            }
        }

        var dark = 0;
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                dark += _dark[y, x] ? 1 : 0;
                if (x + 1 < Size && y + 1 < Size && _dark[y, x] == _dark[y, x + 1] && _dark[y, x] == _dark[y + 1, x] && _dark[y, x] == _dark[y + 1, x + 1])
                {
                    penalty += 3;
                }
            }
        }

        var total = Size * Size;
        return penalty + ((((Math.Abs((dark * 20) - (total * 10)) + total - 1) / total) - 1) * 10);

        void Push(int length, int[] history)
        {
            length += history[0] == 0 ? Size : 0; // the light border before the first one
            Array.Copy(history, 0, history, 1, history.Length - 1);
            history[0] = length;
        }

        static int FinderLike(int[] history)
        {
            var n = history[1];
            var core = n > 0 && history[2] == n && history[3] == n * 3 && history[4] == n && history[5] == n;
            return (core && history[0] >= n * 4 && history[6] >= n ? 1 : 0) + (core && history[6] >= n * 4 && history[0] >= n ? 1 : 0);
        }
    }
}
