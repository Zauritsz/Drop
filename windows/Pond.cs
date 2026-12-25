using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Drop;

/// <summary>A device on the water: a little lantern on a raft. It glows when it can be sent to.</summary>
public class Lantern { public bool Phone, Lit; public double X, Y, Bob, Glow; }

/// <summary>
/// The pond behind everything: a low-bit picture drawn pixel by pixel. The water is a row of springs, so it answers
/// to whatever touches it. The same picture as shared/src/pond.js, which the phone page uses.
/// </summary>
public class Pond : Image
{
    record Time(int[] Sky, int[] Sea, int[] Hill, int Reed);
    static readonly Dictionary<string, Time> Times = new()
    {
        ["night"] = new([0x0b1430, 0x101f40, 0x17304f, 0x21485f, 0x356a76], [0xa6e6d8, 0x3f9c9f, 0x277c88, 0x1b6074, 0x154a60, 0x10374d, 0x0b283b], [0x1b3c50, 0x122b3f], 0x081a28),
        ["dusk"] = new([0x1c2048, 0x342f66, 0x63447c, 0xa75d7e, 0xea9478], [0xffe2ba, 0x6cbcae, 0x3c989b, 0x277689, 0x1c5873, 0x16415c, 0x102d47], [0x4a3a68, 0x2c2c55], 0x151a38),
        ["morning"] = new([0x244a74, 0x34628a, 0x6f9fb0, 0xb4cdba, 0xffe0a8], [0xfff6d8, 0x93d5bd, 0x58b9ae, 0x2b8296, 0x26758c, 0x1c5874, 0x153f5a], [0x5f8f9c, 0x3b6f84], 0x1a4358),
        ["day"] = new([0x174c7d, 0x215f92, 0x5a9fc3, 0x96cad2, 0xd8eed6], [0xf4fff0, 0x86d6c4, 0x4cbab4, 0x237f98, 0x207792, 0x185a7a, 0x12415f], [0x5ea08f, 0x38807e], 0x17505a),
    };
    static readonly int[] Warm = [0xfff0c4, 0xffcf92, 0xffa676, 0xf77f66, 0xdc5a64], Wood = [0x8a5a44, 0x5d3a38], Off = [0x2f6f7c, 0x3f8790];
    const int Foam = 0xfffff0, Dark = 0x181c30;
    static readonly double[] Dither = new[] { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 }.Select(v => v / 16.0 - .47).ToArray();
    static readonly double[] Half = Outline();
    static readonly float[] Wave = Enumerable.Range(0, 4096).Select(i => (float)Math.Sin(i * Math.PI / 2048)).ToArray();
    static double Sin(double a) => Wave[(int)Math.Floor(a * (2048 / Math.PI)) & 4095];

    // Half the drop's width at each height, in a 240 x 310 box.
    static double[] Outline()
    {
        var o = new double[311];
        for (int i = 0; i <= 600; i++) { double t = i / 600.0, u = 1 - t; o[(int)Math.Round(u * u * u * 6 + 3 * u * u * t * 62 + 3 * u * t * t * 118 + t * t * t * 196)] = 3 * u * u * t * 22 + 3 * u * t * t * 102 + t * t * t * 102; }
        for (int y = 196; y <= 298; y++) o[y] = Math.Sqrt(Math.Max(0, 10404 - (y - 196) * (y - 196)));
        for (int y = 7; y < 196; y++) if (o[y] == 0) o[y] = o[y - 1];
        return o;
    }

    class Dot { public double X, Y, A, B; public int Z; }
    enum Mode { Float, Fall, Melt, Away, Rise }
    readonly Random random = new();
    readonly DispatcherTimer timer = new(DispatcherPriority.Render);
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    WriteableBitmap? picture; int[] px = [];
    double[] h = [], v = []; List<Dot> dots = [];
    int W, H, sea; double t = 20, y, vy, squash, squashSpeed, shown = .95, big = 1, last, left; Mode mode; bool half;
    float[] dye = [], old = []; int cw, ch; double wetness, ringY, ringR, ringS;   // colour in the water, in blocks of two, and the whirls that carry it
    (bool In, double Delay, Action Show)? want;

    public double SeaAt = .53, DropHeight = 226; public int P { get; private set; } = 3;
    public double Level = .95, Swell = 1; public bool Sloshing;
    public List<Lantern> Lanterns = [];
    /// <summary>Where the words on the drop belong, after each picture.</summary>
    public (double X, double Y, double Sx, double Sy, double Opacity) Words { get; private set; }
    public double SeaTop => sea * P;
    public event Action? Drawn;
    /// <summary>No movement at all: the picture changes only when something happens.</summary>
    public bool Still;
    static string Now => Environment.GetEnvironmentVariable("DROP_TIME") is { } s && Times.ContainsKey(s) ? s : DateTime.Now.Hour switch { < 6 or >= 21 => "night", < 10 => "morning", < 17 => "day", _ => "dusk" };

    public Pond()
    {
        Stretch = Stretch.Fill; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor); SnapsToDevicePixels = true;
        timer.Tick += (_, _) => Beat();
    }

    /// <summary>Full speed in front, calmer behind other windows, and nothing while minimized.</summary>
    public void Pace(bool visible, bool front)
    {
        timer.Interval = TimeSpan.FromMilliseconds(front || mode != Mode.Float ? 33 : 66); if (visible && !Still) { if (!timer.IsEnabled) { last = clock.Elapsed.TotalSeconds; timer.Start(); } } else timer.Stop();
    }

    public void Size(double w, double high)
    {
        P = Math.Max(3, (int)Math.Round(high / 260)); int nw = Math.Max(40, (int)Math.Ceiling(w / P)), nh = Math.Max(60, (int)Math.Ceiling(high / P)); if (nw == W && nh == H) return;
        W = nw; H = nh; sea = (int)Math.Round(H * SeaAt); h = new double[W]; v = new double[W]; px = new int[W * H]; if (mode == Mode.Float) y = sea + 6;
        cw = (W + 1) / 2; ch = (H - sea + 1) / 2 + 2; dye = new float[cw * ch]; old = new float[cw * ch]; ringS = 0;
        picture = new WriteableBitmap(W, H, 96, 96, PixelFormats.Bgr32, null); Source = picture; Width = W * P; Height = H * P; Paint();
    }

    void Beat()
    {
        double now = clock.Elapsed.TotalSeconds; left += Math.Min(.1, now - last); last = now; bool any = false;
        while (left >= 1 / 60.0) { Step(1 / 60.0); left -= 1 / 60.0; any = true; }
        if (any) Paint();
    }

    void Push(double x, double f, double r) { for (int i = Math.Max(0, (int)(x - r * 3)); i < Math.Min(W, x + r * 3); i++) v[i] += f * Math.Exp(-(i - x) * (i - x) / (r * r)); }
    double Surf(double x) { int i = Math.Clamp((int)Math.Round(x), 0, W - 1); return sea + h[i] + 1.5 * Sin(i * .045 + t * .7) + .9 * Sin(i * .095 - t * .95); }

    /// <summary>A finger or mouse on the water.</summary>
    public void Touch(Point p, bool press) { if (W > 0 && !Still && p.Y / P > sea - 8) Push(p.X / P, press ? 3 : .35, 3); }

    /// <summary>The drop melts into the water and colours it.</summary>
    public void Out() { if (mode == Mode.Float && !Still) { mode = Mode.Melt; vy = 0; ringY = 4; ringR = 12; ringS = .085; Push(W / 2, .9, 16); } }

    /// <summary>The drop leaves. Then a new one falls in from the sky, or the water gathers into one again.</summary>
    public void Next(bool fallsIn, double delay, Action show) { if (Still) { show(); Refresh(); return; } Out(); want = (fallsIn, delay, show); }
    public bool Resting => mode == Mode.Float && want == null;
    public void Refresh() { if (Still) { shown = Level; foreach (var l in Lanterns) l.Glow = l.Lit ? 1 : 0; Paint(); } }

    void Step(double d)
    {
        t += d;
        for (int n = 0; n < 2; n++)
        {
            for (int i = 0; i < W; i++) { v[i] += (h[i > 0 ? i - 1 : 0] + h[i < W - 1 ? i + 1 : W - 1] - 2 * h[i]) * .16 - h[i] * .004; v[i] *= .988; }
            for (int i = 0; i < W; i++) h[i] = Math.Clamp(h[i] + v[i] * .5, -13, 13);
        }
        double s = Surf(W / 2), bh = 292 * DropHeight / P / 298, lean = 0;
        if (mode == Mode.Fall)
        {
            vy += 330 * d; y += vy * d; lean = Math.Min(.14, vy * .0009);
            if (y > s + 3)
            {
                Push(W / 2, 2.2, 15); ringY = 3; ringR = 7; ringS = .1;
                for (int i = 0; i < 20; i++) { int q = i % 2 == 0 ? -1 : 1; dots.Add(new() { X = W / 2 + q * (8 + random.NextDouble() * 12), Y = sea - 2, A = q * (8 + random.NextDouble() * 34), B = -(30 + random.NextDouble() * 58), Z = random.NextDouble() < .35 ? 2 : 1 }); }
                vy *= .3; mode = Mode.Float; squashSpeed -= 5;
            }
        }
        else if (mode == Mode.Melt)
        {
            vy += (66 - vy) * 1.5 * d; y += vy * d; lean = -.2; if (random.NextDouble() < .12) Push(W / 2 + (random.NextDouble() - .5) * 30, .7, 5);
            if (y > s + bh * (1 + squash) + 2) { mode = Mode.Away; Push(W / 2, -1.3, 9); }
        }
        else if (mode == Mode.Away)
        {
            if (want is { } w)
            {
                want = w = (w.In, w.Delay - d, w.Show);
                if (w.Delay <= 0) { want = null; w.Show(); shown = Level; if (w.In) { mode = Mode.Fall; y = -10; vy = 40; } else { mode = Mode.Rise; y = s + bh + 3; vy = 0; ringS = 0; } }
            }
        }
        else if (mode == Mode.Rise) { vy += (-58 - vy) * 2.2 * d; y += vy * d; lean = .1; if (y < s + 12) { mode = Mode.Float; Push(W / 2, -1.2, 12); } }
        else { vy += (Math.Clamp(s + 6 - y, -26, 26) * 15 - vy * 3) * d; y += vy * d; }
        if (half = !half) Stir();
        if (random.NextDouble() < .02) Push(random.NextDouble() * W, .35, 3);
        squashSpeed += ((lean - squash) * 130 - squashSpeed * (mode == Mode.Melt ? 16 : 7)) * d; squash += squashSpeed * d;
        shown += ((Sloshing ? .14 + .05 * Sin(t * 2.8) : Level) - shown) * Math.Min(1, 6 * d); big += (Swell - big) * Math.Min(1, 9 * d);
        foreach (var l in Lanterns) l.Glow += ((l.Lit ? 1 : 0) - l.Glow) * Math.Min(1, 4 * d);
        dots = dots.Where(q => { q.B += 190 * d; q.X += q.A * d; q.Y += q.B * d; if (q.B > 0 && q.Y > Surf(q.X)) { Push(q.X, .5 * q.Z, 1.5); return false; } return true; }).ToList();
    }

    // How far from the middle the drop reaches where it meets the water.
    double Foot(double s) { double k = DropHeight / P / 298, v = 298 - (y - s) / k; return v is > 6 and < 298 ? Half[(int)Math.Round(v)] * k : 0; }

    // Colour in the water: carried by the current, by two whirls under the melting drop, and slowly thinning out.
    void Stir()
    {
        bool melt = mode == Mode.Melt, flow = melt || mode == Mode.Away, up = mode == Mode.Rise; double cx = W / 4.0, keep = up ? .955 : mode == Mode.Away ? .972 : .984, sum = 0, foot = mode == Mode.Away ? 0 : Foot(Surf(W / 2)) / 2;
        if (wetness < .01 && foot <= 0) return;
        if (ringS > 0) { ringY += .1 + ringS * 1.5; ringR += .17; ringS *= .985; if (ringS < .004) ringS = 0; }
        (dye, old) = (old, dye);
        for (int yy = 0, p = 0; yy < ch; yy++)
        {
            double u0 = .3 * Sin(yy * .27 + t * 1.1), near = .075 * Math.Exp(-yy / 7.0), dy = yy - ringY;
            for (int x = 0; x < cw; x++, p++)
            {
                double u = u0 + .2 * Sin(x * .21 - t * .8 + yy * .11), w = .2 * Sin(x * .33 + t * .9) + .12 * Sin(x * .71 - t * 1.3), dx = x - cx; if (flow) u += Math.Clamp(dx * near, -1.1, 1.1);
                if (ringS > 0) for (int q = -1; q < 2; q += 2) { double a = dx - q * ringR, r = (a * a + dy * dy) / (ringR * ringR * 1.1); if (r > 9) continue; double g = q * ringS * Math.Exp(-r); u += g * dy; w -= g * a; }
                if (up) { double l = Math.Sqrt(dx * dx + yy * yy) + 4; u -= dx / l * .9; w -= yy / l * .9; }
                dye[p] = (float)(Sample(old, x - u, yy - w) * keep); sum += dye[p];
            }
        }
        wetness = sum; if (foot <= 0) return;
        double full = melt ? 1 : up ? .75 : .5; int deep = melt ? 4 : 2;
        for (int yy = 0; yy < deep; yy++) for (int x = Math.Max(0, (int)Math.Ceiling(cx - foot)); x <= Math.Min(cw - 1, cx + foot); x++) { ref float a = ref dye[yy * cw + x]; a = Math.Max(a, (float)(full * (1 - yy * .12))); }
    }

    double Sample(float[] a, double x, double yy)
    {
        x = Math.Clamp(x, 0, cw - 1.01); yy = Math.Clamp(yy, 0, ch - 1.01); int i = (int)x, j = (int)yy, z = j * cw + i; double m = x - i, n = yy - j;
        return (a[z] * (1 - m) + a[z + 1] * m) * (1 - n) + (a[z + cw] * (1 - m) + a[z + cw + 1] * m) * n;
    }

    void Set(double x, double yy, int c) { int a = (int)Math.Floor(x), b = (int)Math.Floor(yy); if (a >= 0 && a < W && b >= 0 && b < H) px[b * W + a] = c; }
    static int Pick(int[] from, double q, int low, int high) => from[Math.Clamp((int)Math.Floor(q), low, high)];
    static int Mix(int a, int b, double m) { int r = 0; for (int s = 0; s < 24; s += 8) r |= (int)((a >> s & 255) * (1 - m) + (b >> s & 255) * m) << s; return r; }

    void Paint()
    {
        if (picture == null) return;
        var time = Now; var (sky, water, hill, reed) = Times[time]; bool night = time == "night", dusk = time == "dusk", morning = time == "morning";
        double k = DropHeight / P / 298 * big, cx = W / 2.0 + 1.3 * Sin(t * .6), sy = 1 + squash, sx = 1 - squash * .8, bh = 292 * k * sy, top = y - bh, lean = .05 * Sin(t * .6 + 1); bool vis = mode != Mode.Away;
        double glow = vis ? Math.Max(0, 1 - Math.Abs(y - sea - 9) / 90) : 0; int ox = (int)Math.Round(W * .79), oy = (int)Math.Round(dusk ? sea - 26 : morning ? sea - 34 : H * .17), or = dusk ? 13 : 9, orb = night ? 0xeef4dc : dusk ? 0xffd08c : 0xfff6cd;
        double touch = Math.Clamp((y - Surf(W / 2) + 1) / 5, 0, 1); bool wet = wetness > .5;
        var sf = new int[W]; var h1 = new double[W]; var h2 = new double[W];
        for (int x = 0; x < W; x++) { sf[x] = (int)Math.Round(Surf(x)); h1[x] = sea - 17 - 7 * Sin(x * .035 + 1) - 3.5 * Sin(x * .083 + 2); h2[x] = sea - 7 - 5 * Sin(x * .035 + 3.4) - 2.5 * Sin(x * .083 + 6.8); }
        for (int yy = 0, p = 0; yy < H; yy++)
        {
            double c1 = Sin(yy * .11) * 1.3, c2 = Sin(yy * .33 + 1), r1 = Sin(yy * 1.5 - t), r2 = 2 * Sin(yy * .7 + t * 1.4), g1 = 3.5 * Sin(yy * .55 + t * 1.7), g2 = Sin(yy * 1.25 + t * 1.1);
            double vv = (yy - top) / bh * 292 + 6; bool row = vis && yy >= top && yy <= y; double wide = row ? Half[Math.Clamp((int)Math.Round(vv), 0, 298)] + 4 * Math.Min(1, vv / 160) * Sin(vv * .035 - t * 2.2) : 0;
            for (int x = 0; x < W; x++, p++)
            {
                double b = Dither[(yy & 3) * 4 + (x & 3)]; int e = yy - sf[x], c;
                if (e < 0)
                {
                    double q = (double)yy / sea * 4.5 + b * .9, dx = x - ox, dy = yy - oy, r = dx * dx + dy * dy; if (r > or * or && r < (or + 18) * (or + 18)) q += Math.Max(0, 1.1 - (Math.Sqrt(r) - or) / 16);
                    if (yy < sea * .8) { double n = Sin(x * .052 + t * .05 + c1) + Sin(x * .021 - t * .03 + yy * .19) + c2; if (n > 1.55) q += .8 * (n - 1.2); }
                    c = Pick(sky, q, 0, 4);
                    if (night && yy < sea * .8) { int n = (int)((x * 7919L + yy * 104729L) % 2311); if (n < 7 && Sin(t * 1.3 + n * 9) > -.3) c = n < 2 ? Foam : water[0]; }
                    if (r < or * or) { c = orb; if (night && (dx + 4) * (dx + 4) + (dy - 3) * (dy - 3) < (or - 1.6) * (or - 1.6)) c = sky[1]; }
                    if (yy > h1[x]) c = hill[0]; if (yy > h2[x]) c = hill[1];
                }
                else if (e == 0) c = Foam;
                else if (e == 1) c = water[0];
                else
                {
                    double q = .9 + (double)e / (H - sea) * 6.2 + .55 * Sin(x * .07 + yy * .21 + t * .55) * Sin(x * .031 - yy * .13 - t * .4); if (e > 3 && Sin(yy * 1.9 + Sin(x * .05 + t * .5) * 1.4) * Sin(x * .09 + yy * .7 + t * .45) > .86) q -= 1.5;
                    c = Pick(water, q + b * .75, 1, 6);
                    if (e < 44 && r1 > .25 && Math.Abs(x - ox + r2) < or * .8 - e * .1) c = orb;
                    if (glow > 0 && e < 58 && (g2 > .1 || e < 4) && b < .42 - e * .012 && Math.Abs(x - cx + g1) < (24 - e * .3) * glow) c = e < 26 ? Warm[2] : Warm[3];
                    if (wet) { double g = Sample(dye, x / 2.0, e / 2.0); if (g > .05) { double z = g + b * .42; if (z > .4) c = Pick(Warm, 4.5 - g * 3 + b * .8, 1, 4); else if (z > .17) c = Mix(c, Warm[3], .45); } }
                }
                if (row && e < 2)
                {
                    double u = (x - cx - (y - yy) * lean) / (k * sx), a = Math.Abs(u), edge = wide + (touch > 0 ? Math.Min(wide + 3 / k, touch * 8 / k * Math.Exp(Math.Min(0, e) / 3.2)) : 0);   // its foot runs out into the water
                    if (a < edge)
                    {
                        double line = 300 - 296 * shown + 7 * Sin(u * .03 + t * 2.1) + 3 * Sin(u * .055 - t * 1.5); int w;
                        if (shown < .995 && vv < line) w = Off[a > edge - 1.3 / k ? 1 : 0];
                        else if (shown < .995 && vv < line + 2 / k) w = Warm[0];
                        else { double q = .9 + vv / 310 * 2.6 - u / 240 * 1.3 - Math.Max(0, 1 - Math.Sqrt((u - 38) * (u - 38) + (vv - 245) * (vv - 245)) / 120) * 2.4 + b * .8; if (a > edge - 1.2 / k) q += u < 0 ? 1.3 : -1; w = Pick(Warm, q, 0, 4); }
                        if (vv > 95 && vv < 152 && Math.Abs(u + 34 + (vv - 95) * .55) < 6.5) w = Foam;
                        c = w;
                    }
                }
                px[p] = c;
            }
        }
        foreach (var l in Lanterns) Draw(l, water);
        foreach (var (x0, z) in new[] { (4, 34), (8, 46), (12, 29), (17, 20), (W - 5, 40), (W - 10, 27), (W - 14, 36) })
            for (int i = -10; i < z; i++) { double x = x0 + Sin(t * .55 + x0) * (i > 0 ? i * i : 0) * .0028; Set(x, sea + 4 - i, reed); if (i > z - 9 && i < z - 2 && z > 28) { Set(x + 1, sea + 4 - i, reed); Set(x - 1, sea + 4 - i, reed); } }
        if (night || dusk)
            for (int i = 0; i < 9; i++)
            {
                double x = W * (.5 + .47 * Sin(t * .11 + i * 2.4)), yy = sea - 14 - 22 * (.5 + .5 * Sin(t * .17 + i * 1.7)) - 4 * Sin(t * .9 + i), on = Sin(t * 1.1 + i * 2.1); if (on < .1) continue; Set(x, yy, Warm[0]);
                if (on > .7) { Set(x + 1, yy, Warm[1]); Set(x - 1, yy, Warm[1]); Set(x, yy + 1, Warm[1]); Set(x, yy - 1, Warm[1]); }
            }
        foreach (var q in dots) for (int a = 0; a < q.Z; a++) for (int b = 0; b < q.Z; b++) Set(q.X + a, q.Y + b, q.Z > 1 ? water[0] : Foam);
        picture.WritePixels(new Int32Rect(0, 0, W, H), px, W * 4, 0);
        Words = (cx * P, (y - bh * .4) * P, sx * big, sy * big, vis ? Math.Clamp(mode == Mode.Melt ? 1 - (y - Surf(W / 2) - 10) / 14 : 1 - (y - Surf(W / 2) - 22) / 20, 0, 1) : 0); Drawn?.Invoke();
    }

    void Draw(Lantern l, int[] water)
    {
        int w = l.Phone ? 15 : 29, z = l.Phone ? 24 : 19; double cx = l.X / P; l.Bob = Still ? 0 : (Surf(cx) - sea) * .8; int x0 = (int)Math.Round(cx - w / 2.0 + Sin(t * .5 + cx)), y0 = (int)Math.Round(l.Y / P + l.Bob) - z; l.Bob *= P;
        for (int i = 0; i < z; i++) for (int j = 0; j < w; j++)
        {
            bool ex = i == 0 || i == z - 1, ey = j == 0 || j == w - 1; if (ex && ey) continue; if (ex || ey) { Set(x0 + j, y0 + i, Dark); continue; }
            double q = Dither[(i & 3) * 4 + (j & 3)], m = Math.Sqrt(Math.Pow((j - w / 2.0 + .5) * .8, 2) + Math.Pow(i - z * .55, 2)) / 9;
            Set(x0 + j, y0 + i, l.Phone && i == z - 3 && Math.Abs(j - 7) < 3 ? Dark : l.Glow > .5 + q * .9 ? Pick(Warm, m * 1.8 + q + .35 - .15 * Sin(t * 2 + cx), 0, 3) : Off[i + j > 5 && i + j < 9 ? 1 : 0]);
        }
        for (int j = -3; j < w + 3; j++) { Set(x0 + j, y0 + z, Wood[0]); if (j > -3 && j < w + 2) Set(x0 + j, y0 + z + 1, Wood[1]); if ((j + (int)(t * 2)) % 5 != 0) Set(x0 + j, y0 + z + 2, water[1]); }
        if (l.Glow > .1) for (int i = 1; i < 6; i += 2) for (int j = 0; j < w; j++) if (Dither[(i & 3) * 4 + (j & 3)] < .45 * l.Glow - i * .07) Set(x0 + j + 1.5 * Sin(i * .8 + t * 1.5), y0 + z + 3 + i, Warm[2]);
    }
}
