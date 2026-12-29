using System.Text;

namespace TypeFlow.Core;

public sealed class QrCodeMatrix
{
    public int Version { get; }
    public int Size { get; }
    public bool[,] Modules { get; }

    internal QrCodeMatrix(int version, bool[,] modules)
    {
        Version = version;
        Size = modules.GetLength(0);
        Modules = modules;
    }

    public bool IsDark(int x, int y) => Modules[y, x];
}

/// <summary>
/// Dependency-free QR Code encoder (Byte mode, error correction level M, versions 1..40).
/// Follows ISO/IEC 18004; used by the in-app QR tool and verified with an independent decoder.
/// </summary>
public static class QrCodeEncoder
{
    private const string TooLongMessage = "Text is too long for a QR code.";
    private const int EccMediumFormatBits = 0;

    private static readonly int[] EccCodewordsPerBlockM =
    {
        -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24,
        28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28,
        28, 28, 28, 28, 28, 28, 28, 28, 28
    };

    private static readonly int[] NumBlocksM =
    {
        -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10,
        10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31,
        33, 35, 37, 38, 40, 43, 45, 47, 49
    };

    public static QrCodeMatrix EncodeText(string? text) =>
        EncodeBytes(Encoding.UTF8.GetBytes(text ?? string.Empty));

    public static QrCodeMatrix EncodeBytes(byte[] data)
    {
        if (data.Length > 2331)
            throw new ArgumentException(TooLongMessage, nameof(data));

        for (int version = 1; version <= 40; version++)
        {
            int capacityBits = GetNumDataCodewords(version) * 8;
            int countBits = version <= 9 ? 8 : 16;
            int neededBits = 4 + countBits + data.Length * 8;
            if (neededBits > capacityBits) continue;
            return Build(version, data);
        }
        throw new ArgumentException(TooLongMessage, nameof(data));
    }

    private static QrCodeMatrix Build(int version, byte[] data)
    {
        int size = version * 4 + 17;
        bool[,] modules = new bool[size, size];
        bool[,] isFunction = new bool[size, size];

        void SetFunction(int x, int y, bool dark)
        {
            if (x < 0 || y < 0 || x >= size || y >= size) return;
            modules[y, x] = dark;
            isFunction[y, x] = true;
        }

        int[] alignmentPositions = GetAlignmentPatternPositions(version);
        void DrawFormatBits(int mask)
        {
            int dataBits = (EccMediumFormatBits << 3) | mask;
            int remainder = dataBits;
            for (int i = 0; i < 10; i++)
                remainder = (remainder << 1) ^ ((remainder >> 9) * 0x537);
            int bits = ((dataBits << 10) | remainder) ^ 0x5412;

            for (int i = 0; i <= 5; i++) SetFunction(8, i, GetBit(bits, i));
            SetFunction(8, 7, GetBit(bits, 6));
            SetFunction(8, 8, GetBit(bits, 7));
            SetFunction(7, 8, GetBit(bits, 8));
            for (int i = 9; i < 15; i++) SetFunction(14 - i, 8, GetBit(bits, i));

            for (int i = 0; i < 8; i++) SetFunction(size - 1 - i, 8, GetBit(bits, i));
            for (int i = 8; i < 15; i++) SetFunction(8, size - 15 + i, GetBit(bits, i));
            SetFunction(8, size - 8, true);
        }
        void DrawVersionBits()
        {
            if (version < 7) return;
            int remainder = version;
            for (int i = 0; i < 12; i++)
                remainder = (remainder << 1) ^ ((remainder >> 11) * 0x1F25);
            int bits = (version << 12) | remainder;
            for (int i = 0; i < 18; i++)
            {
                bool bit = GetBit(bits, i);
                int a = size - 11 + i % 3;
                int b = i / 3;
                SetFunction(a, b, bit);
                SetFunction(b, a, bit);
            }
        }
        void DrawFinder(int centerX, int centerY)
        {
            for (int dy = -4; dy <= 4; dy++)
            {
                for (int dx = -4; dx <= 4; dx++)
                {
                    int distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    SetFunction(centerX + dx, centerY + dy, distance != 2 && distance != 4);
                }
            }
        }
        void DrawAlignment(int centerX, int centerY)
        {
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    SetFunction(centerX + dx, centerY + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }

        for (int i = 0; i < size; i++)
        {
            SetFunction(6, i, i % 2 == 0);
            SetFunction(i, 6, i % 2 == 0);
        }
        DrawFinder(3, 3);
        DrawFinder(size - 4, 3);
        DrawFinder(3, size - 4);
        int alignCount = alignmentPositions.Length;
        for (int i = 0; i < alignCount; i++)
        {
            for (int j = 0; j < alignCount; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == alignCount - 1) || (i == alignCount - 1 && j == 0)) continue;
                DrawAlignment(alignmentPositions[i], alignmentPositions[j]);
            }
        }
        DrawFormatBits(0);
        DrawVersionBits();

        byte[] dataCodewords = AddEccAndInterleave(BuildDataCodewords(version, data), version);

        int bitIndex = 0;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < size; vert++)
            {
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool upward = ((right + 1) & 2) == 0;
                    int y = upward ? size - 1 - vert : vert;
                    if (!isFunction[y, x] && bitIndex < dataCodewords.Length * 8)
                    {
                        modules[y, x] = GetBit(dataCodewords[bitIndex >> 3], 7 - (bitIndex & 7));
                        bitIndex++;
                    }
                }
            }
        }

        int bestMask = 0;
        long minPenalty = long.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            ApplyMask(modules, isFunction, size, mask);
            DrawFormatBits(mask);
            long penalty = GetPenaltyScore(modules, size);
            if (penalty < minPenalty)
            {
                bestMask = mask;
                minPenalty = penalty;
            }
            ApplyMask(modules, isFunction, size, mask);
        }
        ApplyMask(modules, isFunction, size, bestMask);
        DrawFormatBits(bestMask);
        return new QrCodeMatrix(version, modules);
    }

    private static byte[] BuildDataCodewords(int version, byte[] data)
    {
        var bits = new List<bool>(GetNumDataCodewords(version) * 8);
        void AppendBits(int value, int length)
        {
            for (int i = length - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
        }

        AppendBits(4, 4);
        AppendBits(data.Length, version <= 9 ? 8 : 16);
        foreach (byte b in data) AppendBits(b, 8);

        int capacityBits = GetNumDataCodewords(version) * 8;
        AppendBits(0, Math.Min(4, capacityBits - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);
        for (int pad = 0xEC; bits.Count < capacityBits; pad ^= 0xEC ^ 0x11) AppendBits(pad, 8);

        byte[] result = new byte[bits.Count / 8];
        for (int i = 0; i < bits.Count; i++)
            if (bits[i]) result[i >> 3] |= (byte)(1 << (7 - (i & 7)));
        return result;
    }

    private static byte[] AddEccAndInterleave(byte[] data, int version)
    {
        int numBlocks = NumBlocksM[version];
        int blockEccLen = EccCodewordsPerBlockM[version];
        int rawCodewords = GetNumRawDataModules(version) / 8;
        int numShortBlocks = numBlocks - rawCodewords % numBlocks;
        int shortBlockLen = rawCodewords / numBlocks;
        byte[] divisor = ReedSolomonComputeDivisor(blockEccLen);
        byte[][] blocks = new byte[numBlocks][];
        int dataOffset = 0;
        for (int i = 0; i < numBlocks; i++)
        {
            int dataLength = shortBlockLen - blockEccLen + (i < numShortBlocks ? 0 : 1);
            byte[] blockData = new byte[dataLength];
            Array.Copy(data, dataOffset, blockData, 0, dataLength);
            dataOffset += dataLength;
            byte[] block = new byte[shortBlockLen + 1];
            Array.Copy(blockData, block, dataLength);
            byte[] ecc = ReedSolomonComputeRemainder(blockData, divisor);
            Array.Copy(ecc, 0, block, block.Length - blockEccLen, ecc.Length);
            blocks[i] = block;
        }

        byte[] result = new byte[rawCodewords];
        int k = 0;
        for (int i = 0; i < blocks[0].Length; i++)
        {
            for (int j = 0; j < blocks.Length; j++)
            {
                if (i != shortBlockLen - blockEccLen || j >= numShortBlocks)
                {
                    result[k++] = blocks[j][i];
                }
            }
        }
        return result;
    }

    private static byte[] ReedSolomonComputeDivisor(int degree)
    {
        byte[] result = new byte[degree];
        result[degree - 1] = 1;
        int root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < result.Length; j++)
            {
                result[j] = (byte)ReedSolomonMultiply(result[j] & 0xFF, root);
                if (j + 1 < result.Length) result[j] ^= result[j + 1];
            }
            root = ReedSolomonMultiply(root, 0x02);
        }
        return result;
    }

    private static byte[] ReedSolomonComputeRemainder(byte[] data, byte[] divisor)
    {
        byte[] result = new byte[divisor.Length];
        foreach (byte b in data)
        {
            int factor = (b ^ result[0]) & 0xFF;
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[result.Length - 1] = 0;
            for (int i = 0; i < result.Length; i++)
                result[i] ^= (byte)ReedSolomonMultiply(divisor[i] & 0xFF, factor);
        }
        return result;
    }

    private static int ReedSolomonMultiply(int x, int y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return z & 0xFF;
    }

    private static void ApplyMask(bool[,] modules, bool[,] isFunction, int size, int mask)
    {
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (isFunction[y, x]) continue;
                bool invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => (x / 3 + y / 2) % 2 == 0,
                    5 => (x * y) % 2 + (x * y) % 3 == 0,
                    6 => ((x * y) % 2 + (x * y) % 3) % 2 == 0,
                    7 => ((x + y) % 2 + (x * y) % 3) % 2 == 0,
                    _ => false
                };
                if (invert) modules[y, x] = !modules[y, x];
            }
        }
    }

    private static long GetPenaltyScore(bool[,] modules, int size)
    {
        long result = 0;

        for (int y = 0; y < size; y++)
        {
            bool runColor = false;
            int runLength = 0;
            int[] history = new int[7];
            for (int x = 0; x < size; x++)
            {
                if (modules[y, x] == runColor)
                {
                    runLength++;
                    if (runLength == 5) result += 3;
                    else if (runLength > 5) result += 1;
                }
                else
                {
                    AddRunHistory(runLength, history, size);
                    if (!runColor) result += CountFinderPatterns(history) * 40;
                    runColor = modules[y, x];
                    runLength = 1;
                }
            }
            result += TerminateAndCountFinderPatterns(runColor, runLength, history, size) * 40;
        }

        for (int x = 0; x < size; x++)
        {
            bool runColor = false;
            int runLength = 0;
            int[] history = new int[7];
            for (int y = 0; y < size; y++)
            {
                if (modules[y, x] == runColor)
                {
                    runLength++;
                    if (runLength == 5) result += 3;
                    else if (runLength > 5) result += 1;
                }
                else
                {
                    AddRunHistory(runLength, history, size);
                    if (!runColor) result += CountFinderPatterns(history) * 40;
                    runColor = modules[y, x];
                    runLength = 1;
                }
            }
            result += TerminateAndCountFinderPatterns(runColor, runLength, history, size) * 40;
        }

        for (int y = 0; y < size - 1; y++)
        {
            for (int x = 0; x < size - 1; x++)
            {
                bool color = modules[y, x];
                if (color == modules[y, x + 1] && color == modules[y + 1, x] && color == modules[y + 1, x + 1])
                    result += 3;
            }
        }

        int dark = 0;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (modules[y, x]) dark++;
        int total = size * size;
        int k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
        result += k * 10;
        return result;
    }

    private static void AddRunHistory(int runLength, int[] history, int size)
    {
        if (history[0] == 0) runLength += size;
        Array.Copy(history, 0, history, 1, history.Length - 1);
        history[0] = runLength;
    }

    private static int CountFinderPatterns(int[] history)
    {
        int n = history[1];
        bool core = n > 0 && history[2] == n && history[3] == n * 3 && history[4] == n && history[5] == n;
        int result = 0;
        if (core && history[0] >= n * 4 && history[6] >= n) result++;
        if (core && history[6] >= n * 4 && history[0] >= n) result++;
        return result;
    }

    private static int TerminateAndCountFinderPatterns(bool runColor, int runLength, int[] history, int size)
    {
        if (runColor)
        {
            AddRunHistory(runLength, history, size);
            runLength = 0;
        }
        runLength += size;
        AddRunHistory(runLength, history, size);
        return CountFinderPatterns(history);
    }

    private static int[] GetAlignmentPatternPositions(int version)
    {
        if (version == 1) return Array.Empty<int>();
        int numAlign = version / 7 + 2;
        int step = version == 32 ? 26 : ((version * 4 + numAlign * 2 + 1) / (numAlign * 2 - 2)) * 2;
        int size = version * 4 + 17;
        int[] result = new int[numAlign];
        result[0] = 6;
        for (int i = numAlign - 1, pos = size - 7; i >= 1; i--, pos -= step) result[i] = pos;
        return result;
    }

    private static int GetNumRawDataModules(int version)
    {
        int result = (16 * version + 128) * version + 64;
        if (version >= 2)
        {
            int numAlign = version / 7 + 2;
            result -= (25 * numAlign - 10) * numAlign - 55;
            if (version >= 7) result -= 36;
        }
        return result;
    }

    private static int GetNumDataCodewords(int version) =>
        GetNumRawDataModules(version) / 8 - EccCodewordsPerBlockM[version] * NumBlocksM[version];

    private static bool GetBit(int value, int index) => ((value >> index) & 1) != 0;
}
