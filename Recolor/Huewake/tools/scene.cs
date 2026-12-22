// Renders the test picture (an original scene). Usage: dotnet run scene.cs -- <out.png> <width> <samples>
using System.IO.Compression;
using System.Numerics;
using V = System.Numerics.Vector3;

string outFile = args[0];
int W = int.Parse(args[1]), H = W * 9 / 16, spp = int.Parse(args[2]);
System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal;

var prims = new List<Prim>();
void Box(float x0, float x1, float y0, float y1, float z0, float z1, int mat, V col, float turn = 0) =>
    prims.Add(new Prim { Kind = 0, C = new((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), R = new((x1 - x0) / 2, (y1 - y0) / 2, (z1 - z0) / 2), Mat = mat, Col = col, Cos = MathF.Cos(turn), Sin = MathF.Sin(turn) });
void Ball(float x, float y, float z, float rx, float ry, float rz, V col, int mat = 0, float glow = 0) =>
    prims.Add(new Prim { Kind = 1, C = new(x, y, z), R = new(rx, ry, rz), Mat = mat, Col = col, Glow = glow, Cos = 1 });
void Cyl(float x, float z, float r, float y0, float y1, int mat, V col) =>
    prims.Add(new Prim { Kind = 2, C = new(x, (y0 + y1) / 2, z), R = new(r, (y1 - y0) / 2, r), Mat = mat, Col = col, Cos = 1 });
void Gem(float x, float y, float z, float r, float h, V col, float turn) =>
    prims.Add(new Prim { Kind = 3, C = new(x, y, z), R = new(r, h, r), Mat = 0, Col = col, Glow = .55f, Cos = MathF.Cos(turn), Sin = MathF.Sin(turn) });

V stone = new(.50f, .46f, .42f), wood = new(.42f, .25f, .12f), marble = new(.86f, .85f, .82f), gold = new(.85f, .58f, .16f);
// room: 1 = stone blocks, 2 = floor tiles, 3 = planks
Box(-6.5f, 6.5f, -.5f, 0, -9, 6.2f, 2, new(.46f, .42f, .40f));
Box(-6.5f, -6, 0, 5.2f, -9, 6.2f, 1, stone);
Box(6, 6.5f, 0, 5.2f, -9, 6.2f, 1, stone);
Box(-6.5f, 6.5f, 5, 5.5f, -9, 6.2f, 3, wood * .7f);
Box(-6.5f, 6.5f, 0, 5.2f, -9.5f, -9, 1, stone);
prims.Add(new Prim { Kind = 4, C = new(1.6f, 2.5f, 6), R = new(2.1f, 2.4f, 0), Mat = 1, Col = stone, Cos = 1 }); // back wall with arch
Box(-3.05f, -2.65f, 0, 5, 2.6f, 6, 1, stone);      // wall that shades the dark corner
Box(-6, -2.65f, 3.9f, 5, 2.6f, 3.0f, 1, stone);    // beam above it
Cyl(-.85f, 5.6f, .3f, 0, 5, 0, marble * .85f); Cyl(4.05f, 5.6f, .3f, 0, 5, 0, marble * .85f);
Box(-1.25f, -.45f, 0, .3f, 5.2f, 6, 0, marble * .7f); Box(3.65f, 4.45f, 0, .3f, 5.2f, 6, 0, marble * .7f);
// banners
Box(5.93f, 6, 1.9f, 4.2f, 3.2f, 4.2f, 4, new(.70f, .06f, .10f));
Box(-2.64f, -2.58f, 1.6f, 4.0f, 3.5f, 4.5f, 4, new(.08f, .18f, .62f));
// crystals on stands
V[] gems = [new(.95f, .08f, .10f), new(.98f, .78f, .06f), new(.08f, .80f, .22f), new(.10f, .30f, .98f), new(.70f, .14f, .92f)];
for (int i = 0; i < 5; i++)
{
    float x = 1.15f + i * .80f, z = 2.7f - i * .42f;
    Cyl(x, z, .22f, 0, .55f, 0, stone * 1.1f);
    Gem(x, 1.02f, z, .20f, .40f, gems[i], i * .5f);
}
// crates and a white marble ball on the right
Box(4.5f, 5.6f, 0, 1.05f, -1.9f, -.8f, 3, wood * 1.5f, .2f);
Box(4.6f, 5.4f, 1.05f, 1.8f, -1.75f, -.95f, 3, new(.12f, .45f, .55f), -.25f);
Cyl(3.55f, -1.2f, .36f, 0, .5f, 0, marble * .75f); Ball(3.55f, .92f, -1.2f, .42f, .42f, .42f, marble);
// plants at the arch
var rnd = new Random(5);
foreach (var (px, pz) in new[] { (-.3f, 4.9f), (3.4f, 5.1f), (-2.2f, 3.3f) })
    for (int i = 0; i < 9; i++)
        Ball(px + rnd.NextSingle() * .7f - .35f, .15f + rnd.NextSingle() * .5f, pz + rnd.NextSingle() * .5f - .25f, .16f, .22f, .16f, new(.10f + rnd.NextSingle() * .15f, .38f + rnd.NextSingle() * .2f, .08f));
// the traveller, seen from behind
float hx = -.35f, hz = -1.1f;
Ball(hx - .13f, .16f, hz, .11f, .2f, .15f, new(.16f, .10f, .07f)); Ball(hx + .13f, .16f, hz + .1f, .11f, .2f, .15f, new(.16f, .10f, .07f));
Ball(hx, .72f, hz, .34f, .52f, .29f, new(.05f, .42f, .44f));
Ball(hx, 1.38f, hz, .25f, .27f, .25f, new(.90f, .40f, .06f));
Ball(hx, 1.16f, hz, .27f, .10f, .25f, new(.95f, .52f, .10f));
Box(hx - .2f, hx + .2f, .58f, 1.05f, hz - .42f, hz - .2f, 0, new(.48f, .29f, .13f)); Box(hx - .24f, hx + .24f, 1.05f, 1.17f, hz - .4f, hz - .22f, 0, new(.75f, .68f, .50f));
Ball(hx + .42f, .82f, hz + .05f, .10f, .24f, .10f, new(.05f, .38f, .40f));
// the dark corner: chest, barrels and a hidden creature
Box(-5.75f, -4.75f, 0, .55f, 4.1f, 4.8f, 3, wood * 1.3f, .15f); Box(-5.78f, -4.72f, .55f, .8f, 4.07f, 4.83f, 3, wood * 1.5f, .15f);
Box(-5.36f, -5.14f, .42f, .68f, 3.98f, 4.1f, 0, gold, .15f);
Cyl(-5.45f, 5.5f, .4f, 0, 1.15f, 3, wood * 1.2f); Cyl(-3.4f, 5.45f, .33f, 0, .95f, 3, wood * 1.2f);
Ball(-4.15f, .72f, 4.75f, .50f, .72f, .42f, new(.42f, .30f, .55f));
Ball(-4.15f, 1.52f, 4.65f, .37f, .33f, .33f, new(.48f, .34f, .60f));
Ball(-4.45f, 1.90f, 4.65f, .08f, .27f, .08f, marble); Ball(-3.85f, 1.90f, 4.65f, .08f, .27f, .08f, marble);
Ball(-4.28f, 1.57f, 4.34f, .065f, .075f, .05f, new(.9f, .85f, .3f), 0, .035f); Ball(-4.02f, 1.57f, 4.34f, .065f, .075f, .05f, new(.9f, .85f, .3f), 0, .035f);
// torches
foreach (var tz in new[] { 1.2f, -4.5f }) { Box(5.75f, 6, 2.1f, 2.2f, tz - .05f, tz + .05f, 0, wood); Cyl(5.72f, tz, .07f, 1.9f, 2.45f, 0, wood); Ball(5.72f, 2.62f, tz, .10f, .20f, .10f, new(1f, .50f, .12f), 0, 7); }

var P = prims.ToArray();
(V pos, V col, float r)[] lamps = [(new(5.5f, 2.7f, 1.2f), new V(1f, .50f, .18f) * 9f, .14f), (new(5.5f, 2.7f, -4.5f), new V(1f, .50f, .18f) * 9f, .14f), (new(4.6f, 4.4f, -6.5f), new V(.55f, .70f, 1f) * 17f, .5f)];
V sunDir = V.Normalize(new(.10f, .30f, 1)), sunCol = new V(1f, .62f, .32f) * 5.5f;

float Hash(int x, int y, int z) { uint h = (uint)(x * 374761393 + y * 668265263 + z * 1274126177); h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xffffff) / 16777215f; }
float Noise(V p)
{
    int x = (int)MathF.Floor(p.X), y = (int)MathF.Floor(p.Y), z = (int)MathF.Floor(p.Z);
    V f = p - new V(x, y, z); f = f * f * (new V(3) - 2 * f);
    float L(float a, float b, float t) => a + (b - a) * t;
    return L(L(L(Hash(x, y, z), Hash(x + 1, y, z), f.X), L(Hash(x, y + 1, z), Hash(x + 1, y + 1, z), f.X), f.Y),
             L(L(Hash(x, y, z + 1), Hash(x + 1, y, z + 1), f.X), L(Hash(x, y + 1, z + 1), Hash(x + 1, y + 1, z + 1), f.X), f.Y), f.Z);
}
float Fbm(V p) => Noise(p) * .5f + Noise(p * 2.1f) * .27f + Noise(p * 4.3f) * .15f + Noise(p * 9.1f) * .08f;

V Paint(Prim o, V p, V n)
{
    float u = MathF.Abs(n.X) > .7f ? p.Z : p.X, v = MathF.Abs(n.Y) > .7f ? p.Z : p.Y, g = Fbm(p * 3);
    switch (o.Mat)
    {
        case 1:
        {
            float row = MathF.Floor(v / .5f), fu = u / 1.1f + (((int)row & 1) == 0 ? 0 : .5f), cu = MathF.Floor(fu);
            float eu = MathF.Min(fu - cu, cu + 1 - fu) * 1.1f, ev = MathF.Min(v / .5f - row, row + 1 - v / .5f) * .5f;
            float seam = Math.Clamp((MathF.Min(eu, ev) - .008f) / .02f, .35f, 1);
            return o.Col * (.65f + .4f * Hash((int)cu, (int)row, 3)) * (.6f + .8f * g) * seam;
        }
        case 2:
        {
            float cu = MathF.Floor(p.X), cv = MathF.Floor(p.Z), e = MathF.Min(MathF.Min(p.X - cu, cu + 1 - p.X), MathF.Min(p.Z - cv, cv + 1 - p.Z));
            float path = MathF.Abs(p.X - 1.6f) < 1f ? 1.35f : .85f;
            return o.Col * path * (.75f + .35f * Hash((int)cu, (int)cv, 9)) * (.6f + .8f * g) * Math.Clamp((e - .008f) / .018f, .35f, 1);
        }
        case 3:
        {
            float q = (MathF.Abs(n.Y) > .7f ? p.X : p.Y) / .24f, c = MathF.Floor(q), e = MathF.Min(q - c, c + 1 - q);
            return o.Col * (.7f + .5f * Fbm(new V(u * 2, q * 5, p.Z * 2))) * (e < .05f ? .4f : 1) * (.8f + .3f * Hash((int)c, 1, 1));
        }
        case 4:
        {
            float a = MathF.Abs(p.Z - o.C.Z) / o.R.Z, b = (p.Y - o.C.Y) / o.R.Y;
            bool trim = a > .82f || b < -.9f || MathF.Abs(MathF.Abs(b) + a * .7f - .55f) < .07f;
            return (trim ? new V(.88f, .66f, .22f) : o.Col) * (.85f + .3f * g);
        }
        default: return o.Col * (.85f + .3f * g);
    }
}

V Sky(V d)
{
    float up = MathF.Max(d.Y, 0), az = MathF.Atan2(d.X, d.Z);
    V c = V.Lerp(new V(1.5f, .72f, .34f), new V(.22f, .42f, .95f), MathF.Min(1, MathF.Pow(up * 2.4f, .6f)));
    float cloud = Fbm(new V(az * 7, d.Y * 30, 4)); cloud = Math.Clamp((cloud - .52f) * 5, 0, 1) * Math.Clamp(up * 14, 0, 1);
    c = V.Lerp(c, new V(1.9f, 1.15f, .85f), cloud * .7f);
    float s = V.Dot(d, V.Normalize(new(.02f, .115f, 1)));
    c += new V(1.6f, .8f, .3f) * MathF.Pow(MathF.Max(s, 0), 180) + (s > .9992f ? new V(12, 8, 4) : V.Zero);
    float far = .055f + .05f * Fbm(new V(az * 6, 1, 1)) + .02f * MathF.Sin(az * 9), near = .02f + .055f * Fbm(new V(az * 11, 7, 2));
    if (d.Y < far) c = new V(.52f, .36f, .46f);
    if (d.Y < near) c = new V(.12f, .26f, .20f) * (.7f + .6f * Fbm(new V(az * 60, d.Y * 90, 1)));
    if (d.Y < 0) { float w = Noise(new V(az * 40, -1 / (d.Y - .01f) * 1.3f, 0)); c = V.Lerp(new V(.10f, .34f, .46f), new V(1.3f, .75f, .42f), w * w * .8f); }
    return c;
}

bool Hit(V o, V d, float max, out float t, out V n, out int id)
{
    t = max; n = default; id = -1;
    for (int i = 0; i < P.Length; i++)
        if (P[i].Hit(o, d, t, out float ti, out V ni)) { t = ti; n = ni; id = i; }
    return id >= 0;
}
bool Blocked(V o, V d, float max)
{
    for (int i = 0; i < P.Length; i++) if (P[i].Glow < 1 && P[i].Hit(o, d, max, out _, out _)) return true;
    return false;
}
V Ball3(Random r) { while (true) { V v = new(r.NextSingle() * 2 - 1, r.NextSingle() * 2 - 1, r.NextSingle() * 2 - 1); if (v.LengthSquared() is < 1 and > .001f) return v; } }

V Trace(V o, V d, Random r, out V alb0, out V n0, out V p0, out bool sky0)
{
    V sum = V.Zero, thr = V.One; alb0 = V.One; n0 = V.Zero; p0 = V.Zero; sky0 = false;
    for (int depth = 0; depth < 4; depth++)
    {
        if (!Hit(o, d, 1e6f, out float t, out V n, out int id))
        {
            if (depth == 0) sky0 = true;
            return sum + thr * V.Min(Sky(d), depth == 0 ? new V(20) : new V(2));
        }
        var q = P[id]; V p = o + d * t; if (V.Dot(n, d) > 0) n = -n;
        V a = V.Min(Paint(q, p, n), new V(.95f));
        if (p.X < -3.05f && p.Z > 2.9f) a *= .55f; // keep the corner really dark
        if (depth == 0) { alb0 = a; n0 = n; p0 = p; }
        if (q.Glow > 0 && depth == 0) { float f = q.Kind == 3 ? .55f + .9f * MathF.Abs(V.Dot(n, V.Normalize(new(-.4f, .5f, -.8f)))) : 1; sum += q.Col * q.Glow * f; if (q.Glow > 1) return sum; }
        thr *= a; V at = p + n * .002f;
        V sd = V.Normalize(sunDir + Ball3(r) * .012f); float c = V.Dot(n, sd);
        if (c > 0 && !Blocked(at, sd, 1e6f)) sum += thr * sunCol * c;
        foreach (var (lp, lc, lr) in lamps)
        {
            V l = lp + Ball3(r) * lr - at; float dist = l.Length(); l /= dist; c = V.Dot(n, l);
            if (c > 0 && !Blocked(at, l, dist - .05f)) sum += thr * lc * c / (1 + dist * dist);
        }
        d = V.Normalize(n + V.Normalize(Ball3(r)) * .999f); o = at;
    }
    return sum;
}

V cam = new(-.35f, 2.05f, -7.6f), fwd = V.Normalize(new V(-.22f, 1.55f, 3) - cam), right = V.Normalize(V.Cross(V.UnitY, fwd)), upv = V.Cross(fwd, right);
var light = new V[W * H]; var alb = new V[W * H]; var nor = new V[W * H]; var pos = new V[W * H]; var skyA = new float[W * H]; var direct = new V[W * H];
var sw = System.Diagnostics.Stopwatch.StartNew();
Parallel.For(0, H, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) }, y =>
{
    var r = new Random(y * 7919 + 1);
    for (int x = 0; x < W; x++)
    {
        int k = y * W + x;
        for (int s = 0; s < spp; s++)
        {
            float fx = (x + r.NextSingle() - W / 2f) / W * 1.62f, fy = (H / 2f - y - r.NextSingle()) / W * 1.62f;
            V c = Trace(cam, V.Normalize(fwd + right * fx + upv * fy), r, out V a, out V n, out V p, out bool sk);
            if (sk) { skyA[k] += 1; direct[k] += V.Min(c, new V(4)); continue; }
            V il = c / V.Max(a, new V(.02f)); light[k] += V.Min(il, new V(12)); alb[k] += a; nor[k] += n; pos[k] += p;
        }
        float m = MathF.Max(1, spp - skyA[k]); light[k] /= m; alb[k] /= m; nor[k] /= m; pos[k] /= m; direct[k] /= MathF.Max(1, skyA[k]); skyA[k] /= spp;
    }
});
// Smooth the noise, but not across edges.
for (int step = 1; step <= 4; step *= 2)
{
    var src = light; var dst = new V[W * H];
    Parallel.For(0, H, y =>
    {
        for (int x = 0; x < W; x++)
        {
            int k = y * W + x; if (skyA[k] >= 1) continue;
            V sum = V.Zero; float ws = 0, lk = src[k].X + src[k].Y + src[k].Z + .02f;
            for (int j = -2; j <= 2; j++) for (int i = -2; i <= 2; i++)
            {
                int xx = x + i * step, yy = y + j * step; if (xx < 0 || yy < 0 || xx >= W || yy >= H) continue;
                int q = yy * W + xx; if (skyA[q] >= 1) continue;
                float ll = src[q].X + src[q].Y + src[q].Z + .02f, rel = MathF.Abs(ll - lk) / (ll + lk);
                float w = MathF.Exp(-(i * i + j * j) * .3f - (nor[q] - nor[k]).LengthSquared() * 25 - (pos[q] - pos[k]).LengthSquared() * 30 - rel * rel * 22);
                sum += src[q] * w; ws += w;
            }
            dst[k] = sum / ws;
        }
    });
    light = dst;
}
var raw = new byte[(W * 3 + 1) * H]; var dr = new Random(3); double darkSum = 0; int darkN = 0;
for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
{
    int k = y * W + x; V c = V.Lerp(light[k] * alb[k], direct[k], skyA[k]) * .95f;
    float vx = (x - W / 2f) / W, vy = (y - H / 2f) / W; c *= 1 - .45f * (vx * vx + vy * vy);
    for (int ch = 0; ch < 3; ch++)
    {
        float v = ch == 0 ? c.X : ch == 1 ? c.Y : c.Z;
        v = Math.Clamp(v * (2.51f * v + .03f) / (v * (2.43f * v + .59f) + .14f), 0, 1);
        v = v <= .0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - .055f;
        raw[y * (W * 3 + 1) + 1 + x * 3 + ch] = (byte)Math.Clamp(v * 255 + dr.NextSingle(), 0, 255);
        if (pos[k].X is > -6 and < -3.1f && pos[k].Z > 3.2f && skyA[k] == 0) { darkSum += v * 255; darkN++; }
    }
}
using var f = File.Create(outFile);
f.Write([137, 80, 78, 71, 13, 10, 26, 10]);
void Chunk(string type, byte[] data)
{
    var b = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray(); uint crc = 0xffffffff;
    foreach (var q in b) { crc ^= q; for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? 0xedb88320 ^ (crc >> 1) : crc >> 1; }
    void U(uint v) => f.Write([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);
    U((uint)data.Length); f.Write(b); U(~crc);
}
Chunk("IHDR", [(byte)(W >> 24), (byte)(W >> 16), (byte)(W >> 8), (byte)W, (byte)(H >> 24), (byte)(H >> 16), (byte)(H >> 8), (byte)H, 8, 2, 0, 0, 0]);
var ms = new MemoryStream(); using (var z = new ZLibStream(ms, CompressionLevel.SmallestSize, true)) z.Write(raw);
Chunk("IDAT", ms.ToArray()); Chunk("IEND", []);
Console.WriteLine($"{W}x{H}, {spp} samples, {sw.Elapsed.TotalSeconds:0}s, dark corner average {darkSum / Math.Max(1, darkN):0}/255");

class Prim
{
    public int Kind, Mat; public V C, R, Col; public float Glow, Cos, Sin;
    static readonly V[] Dia = [new(1, 1, 1), new(1, 1, -1), new(-1, 1, 1), new(-1, 1, -1)];
    V In(V v) => new(v.X * Cos - v.Z * Sin, v.Y, v.X * Sin + v.Z * Cos);
    V Out(V v) => new(v.X * Cos + v.Z * Sin, v.Y, -v.X * Sin + v.Z * Cos);
    public bool Hit(V o, V d, float max, out float t, out V n)
    {
        t = 0; n = default; const float eps = .0005f; V p = o - C;
        if (Kind == 4)
        {
            if (MathF.Abs(d.Z) < 1e-6f) return false;
            t = -p.Z / d.Z; if (t < eps || t >= max) return false;
            V q = o + d * t; if (q.Y < 0 || q.Y > 5.2f || MathF.Abs(q.X) > 6.5f) return false;
            float ax = q.X - C.X, ay = q.Y - C.Y;
            if (MathF.Abs(ax) < R.X && (ay < 0 || ax * ax + ay * ay < R.X * R.X)) return false;
            n = -V.UnitZ; return true;
        }
        if (Kind == 1)
        {
            V po = p / R, dd = d / R; float a = V.Dot(dd, dd), b = V.Dot(po, dd), h = b * b - a * (V.Dot(po, po) - 1);
            if (h < 0) return false; h = MathF.Sqrt(h); t = (-b - h) / a; if (t < eps) t = (-b + h) / a;
            if (t < eps || t >= max) return false; n = V.Normalize((po + dd * t) / R); return true;
        }
        float t0 = -1e9f, t1 = 1e9f; V n0 = default, n1 = default;
        bool Slab(float po, float dv, float ext, V nn)
        {
            if (MathF.Abs(dv) < 1e-7f) return MathF.Abs(po) <= ext;
            float a = (-ext - po) / dv, b = (ext - po) / dv; V na = -nn, nb = nn; if (a > b) { (a, b) = (b, a); (na, nb) = (nb, na); }
            if (a > t0) { t0 = a; n0 = na; } if (b < t1) { t1 = b; n1 = nb; } return t0 <= t1;
        }
        if (Kind == 2)
        {
            if (!Slab(p.Y, d.Y, R.Y, V.UnitY)) return false;
            float a = d.X * d.X + d.Z * d.Z, b = p.X * d.X + p.Z * d.Z, c = p.X * p.X + p.Z * p.Z - R.X * R.X;
            if (a < 1e-9f) { if (c > 0) return false; }
            else
            {
                float h = b * b - a * c; if (h < 0) return false; h = MathF.Sqrt(h); float s0 = (-b - h) / a, s1 = (-b + h) / a;
                if (s0 > t0) { t0 = s0; V q = p + d * s0; n0 = new V(q.X, 0, q.Z) / R.X; } if (s1 < t1) { t1 = s1; V q = p + d * s1; n1 = new V(q.X, 0, q.Z) / R.X; }
                if (t0 > t1) return false;
            }
        }
        else
        {
            V po = In(p), dd = In(d);
            if (Kind == 0) { if (!Slab(po.X, dd.X, R.X, V.UnitX) || !Slab(po.Y, dd.Y, R.Y, V.UnitY) || !Slab(po.Z, dd.Z, R.Z, V.UnitZ)) return false; }
            else foreach (var m in Dia) { V nn = m / R; if (!Slab(V.Dot(po, nn), V.Dot(dd, nn), 1, nn)) return false; }
            n0 = Out(n0); n1 = Out(n1);
        }
        if (t0 >= eps) { t = t0; n = n0; } else { t = t1; n = n1; }
        if (t < eps || t >= max) return false; n = V.Normalize(n); return true;
    }
}
