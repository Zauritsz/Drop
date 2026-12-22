using System.Text;

namespace Drop.Shared;

/// <summary>Makes the QR code for the phone link: version 3, error correction L, up to 53 bytes.</summary>
public static class Qr
{
    public const int Size = 29;

    public static bool[,] Encode(string text)
    {
        var data = Encoding.UTF8.GetBytes(text); if (data.Length > 53) throw new ArgumentException("Too long for this QR code.");
        var bits = new List<bool>(); void Add(int v, int n) { for (int i = n - 1; i >= 0; i--) bits.Add((v >> i & 1) == 1); }
        Add(4, 4); Add(data.Length, 8); foreach (var b in data) Add(b, 8); for (int i = 0; i < 4 && bits.Count < 440; i++) bits.Add(false); while (bits.Count % 8 != 0) bits.Add(false);
        for (int p = 0; bits.Count < 440; p++) Add(p % 2 == 0 ? 0xEC : 0x11, 8);
        var words = Enumerable.Range(0, 55).Select(i => Enumerable.Range(0, 8).Aggregate(0, (a, j) => a << 1 | (bits[i * 8 + j] ? 1 : 0))).ToList();
        foreach (var w in Correct(words, 15)) { words.Add(w); Add(w, 8); }

        var m = new bool[Size, Size]; var used = new bool[Size, Size];   // [row, column]
        void Put(int r, int c, bool v) { if (r is >= 0 and < Size && c is >= 0 and < Size) { m[r, c] = v; used[r, c] = true; } }
        foreach (var (r0, c0) in new[] { (0, 0), (0, Size - 7), (Size - 7, 0) })
            for (int r = -1; r < 8; r++) for (int c = -1; c < 8; c++) { int d = Math.Max(Math.Abs(r - 3), Math.Abs(c - 3)); Put(r0 + r, c0 + c, d != 2 && d != 4); }
        for (int r = -2; r <= 2; r++) for (int c = -2; c <= 2; c++) Put(22 + r, 22 + c, Math.Max(Math.Abs(r), Math.Abs(c)) != 1);
        for (int i = 8; i < Size - 8; i++) { Put(6, i, i % 2 == 0); Put(i, 6, i % 2 == 0); }
        Put(Size - 8, 8, true);
        for (int i = 0; i < 9; i++) { used[8, i] = used[i, 8] = true; if (i < 8) used[8, Size - 1 - i] = used[Size - 1 - i, 8] = true; }

        int k = 0;
        for (int right = Size - 1; right > 0; right -= 2)
        {
            if (right == 6) right--;
            for (int v = 0; v < Size; v++) for (int j = 0; j < 2; j++)
                {
                    int c = right - j, r = ((right + 1) & 2) == 0 ? Size - 1 - v : v;
                    if (!used[r, c]) m[r, c] = k < bits.Count && bits[k++];
                }
        }
        return Enumerable.Range(0, 8).Select(i => Mask(m, used, i)).MinBy(Penalty)!;
    }

    static bool[,] Mask(bool[,] src, bool[,] used, int mask)
    {
        var m = (bool[,])src.Clone();
        for (int r = 0; r < Size; r++) for (int c = 0; c < Size; c++)
                if (!used[r, c]) m[r, c] ^= mask switch { 0 => (r + c) % 2 == 0, 1 => r % 2 == 0, 2 => c % 3 == 0, 3 => (r + c) % 3 == 0, 4 => (r / 2 + c / 3) % 2 == 0, 5 => r * c % 2 + r * c % 3 == 0, 6 => (r * c % 2 + r * c % 3) % 2 == 0, _ => ((r + c) % 2 + r * c % 3) % 2 == 0 };
        int f = 1 << 3 | mask, e = f; for (int i = 0; i < 10; i++) e = e << 1 ^ (e >> 9) * 0x537; f = (f << 10 | e) ^ 0x5412;
        bool B(int i) => (f >> i & 1) == 1;
        for (int i = 0; i < 6; i++) { m[i, 8] = B(i); m[8, 5 - i] = B(9 + i); }
        m[7, 8] = B(6); m[8, 8] = B(7); m[8, 7] = B(8);
        for (int i = 0; i < 8; i++) m[8, Size - 1 - i] = B(i);
        for (int i = 8; i < 15; i++) m[Size - 15 + i, 8] = B(i);
        return m;
    }

    static int Penalty(bool[,] m)
    {
        int p = 0, dark = 0;
        for (int a = 0; a < Size; a++) foreach (bool row in new[] { true, false })
            {
                int run = 0; bool last = false;
                for (int b = 0; b < Size; b++) { bool v = row ? m[a, b] : m[b, a]; run = b > 0 && v == last ? run + 1 : 1; last = v; if (run == 5) p += 3; else if (run > 5) p++; if (row && v) dark++; }
            }
        for (int r = 0; r < Size - 1; r++) for (int c = 0; c < Size - 1; c++) if (m[r, c] == m[r, c + 1] && m[r, c] == m[r + 1, c] && m[r, c] == m[r + 1, c + 1]) p += 3;
        return p + Math.Abs(dark * 20 - Size * Size * 10) / (Size * Size) * 10;
    }

    static int Mul(int a, int b) { int z = 0; for (int i = 7; i >= 0; i--) { z = z << 1 ^ (z >> 7) * 0x11D; z ^= (b >> i & 1) * a; } return z; }

    static int[] Correct(List<int> data, int n)
    {
        var g = new int[n]; g[n - 1] = 1; int root = 1;
        for (int i = 0; i < n; i++) { for (int j = 0; j < n; j++) { g[j] = Mul(g[j], root); if (j + 1 < n) g[j] ^= g[j + 1]; } root = Mul(root, 2); }
        var rem = new int[n];
        foreach (var d in data) { int f = d ^ rem[0]; Array.Copy(rem, 1, rem, 0, n - 1); rem[n - 1] = 0; for (int i = 0; i < n; i++) rem[i] ^= Mul(g[i], f); }
        return rem;
    }
}
