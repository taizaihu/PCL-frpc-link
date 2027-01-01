namespace PCLCS.Minecraft;

/// <summary>Offline byte-mode QR for LINK text, version 10-L.</summary>
public static class InviteQrCode {
    private const int Size = 57;
    private const int DataCodewords = 274;
    private const int CorrectionCodewords = 18;

    public static bool[,]? Encode(string text) {
        // LINK codes normally use ASCII, the default byte-mode encoding shared by QR readers.
        if (text.Any(c => c > 0x7f) || text.Length > 271) return null;
        var bits = new List<bool>(DataCodewords * 8);
        WriteBits(bits, 4, 4);
        WriteBits(bits, text.Length, 16);
        foreach (var character in text) WriteBits(bits, character, 8);
        WriteBits(bits, 0, Math.Min(4, DataCodewords * 8 - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);
        var data = new List<byte>(DataCodewords);
        for (var i = 0; i < bits.Count; i += 8) {
            byte value = 0;
            for (var j = 0; j < 8; j++) value = (byte)((value << 1) | (bits[i + j] ? 1 : 0));
            data.Add(value);
        }
        for (var pad = true; data.Count < DataCodewords; pad = !pad) data.Add(pad ? (byte)0xec : (byte)0x11);
        return Draw(Interleave(data.ToArray()));
    }

    private static void WriteBits(List<bool> bits, int number, int count) {
        for (var i = count - 1; i >= 0; i--) bits.Add(((number >> i) & 1) != 0);
    }

    private static byte[] Interleave(byte[] data) {
        int[] lengths = [68, 68, 69, 69];
        var blocks = new byte[lengths.Length][];
        var parity = new byte[lengths.Length][];
        var polynomial = new byte[CorrectionCodewords];
        polynomial[CorrectionCodewords - 1] = 1;
        byte root = 1;
        for (var i = 0; i < CorrectionCodewords; i++) {
            for (var j = 0; j < CorrectionCodewords; j++) {
                polynomial[j] = Multiply(polynomial[j], root);
                if (j + 1 < CorrectionCodewords) polynomial[j] ^= polynomial[j + 1];
            }
            root = Multiply(root, 2);
        }
        var offset = 0;
        for (var i = 0; i < lengths.Length; i++) {
            blocks[i] = new byte[lengths[i]];
            parity[i] = new byte[CorrectionCodewords];
            Array.Copy(data, offset, blocks[i], 0, lengths[i]);
            offset += lengths[i];
            foreach (var word in blocks[i]) {
                var factor = (byte)(word ^ parity[i][0]);
                Array.Copy(parity[i], 1, parity[i], 0, CorrectionCodewords - 1);
                parity[i][CorrectionCodewords - 1] = 0;
                for (var j = 0; j < CorrectionCodewords; j++) parity[i][j] ^= Multiply(polynomial[j], factor);
            }
        }
        var result = new List<byte>(346);
        for (var i = 0; i < 69; i++) {
            foreach (var block in blocks) if (i < block.Length) result.Add(block[i]);
        }
        for (var i = 0; i < CorrectionCodewords; i++) {
            foreach (var block in parity) result.Add(block[i]);
        }
        return result.ToArray();
    }

    private static byte Multiply(byte a, byte b) {
        int product = 0;
        for (var i = 7; i >= 0; i--) {
            product = (product << 1) ^ ((product >> 7) * 0x11d);
            product ^= ((b >> i) & 1) * a;
        }
        return (byte)product;
    }

    private static bool[,] Draw(byte[] codewords) {
        var modules = new bool[Size, Size];
        var reserved = new bool[Size, Size];
        void Set(int x, int y, bool value) {
            if (x < 0 || y < 0 || x >= Size || y >= Size) return;
            reserved[y, x] = true;
            modules[y, x] = value;
        }
        void Finder(int x, int y) {
            for (var dy = -4; dy <= 4; dy++) {
                for (var dx = -4; dx <= 4; dx++) {
                    var distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    Set(x + dx, y + dy, distance != 2 && distance != 4);
                }
            }
        }
        static bool Bit(int value, int index) => ((value >> index) & 1) != 0;
        for (var i = 0; i < Size; i++) {
            Set(6, i, i % 2 == 0);
            Set(i, 6, i % 2 == 0);
        }
        Finder(3, 3);
        Finder(Size - 4, 3);
        Finder(3, Size - 4);
        int[] centers = [6, 28, 50];
        foreach (var y in centers) {
            foreach (var x in centers) {
                if ((x == 6 && (y == 6 || y == 50)) || (x == 50 && y == 6)) continue;
                for (var dy = -2; dy <= 2; dy++) {
                    for (var dx = -2; dx <= 2; dx++) Set(x + dx, y + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                }
            }
        }
        const int formatLMask0 = 0x77c4;
        for (var i = 0; i <= 5; i++) Set(8, i, Bit(formatLMask0, i));
        Set(8, 7, Bit(formatLMask0, 6));
        Set(8, 8, Bit(formatLMask0, 7));
        Set(7, 8, Bit(formatLMask0, 8));
        for (var i = 9; i < 15; i++) Set(14 - i, 8, Bit(formatLMask0, i));
        for (var i = 0; i < 8; i++) Set(Size - 1 - i, 8, Bit(formatLMask0, i));
        for (var i = 8; i < 15; i++) Set(8, Size - 15 + i, Bit(formatLMask0, i));
        Set(8, Size - 8, true);
        const int version10 = 0x0a4d3;
        for (var i = 0; i < 18; i++) {
            var x = Size - 11 + i % 3;
            var y = i / 3;
            Set(x, y, Bit(version10, i));
            Set(y, x, Bit(version10, i));
        }
        var index = 0;
        var upward = true;
        for (var right = Size - 1; right >= 1; right -= 2, upward = !upward) {
            if (right == 6) right = 5;
            for (var step = 0; step < Size; step++) {
                var y = upward ? Size - 1 - step : step;
                for (var x = right; x > right - 2; x--) {
                    if (reserved[y, x]) continue;
                    var set = index < codewords.Length * 8 && Bit(codewords[index / 8], 7 - index % 8);
                    modules[y, x] = set ^ ((x + y) % 2 == 0);
                    index++;
                }
            }
        }
        return modules;
    }
}
