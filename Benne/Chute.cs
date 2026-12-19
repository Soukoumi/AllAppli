using System.Windows;
using System.Windows.Media;

namespace Benne;

// Un objet qui tombe : une boîte, ou une balle quand Round est donné.
internal sealed class Corps
{
    internal readonly double HalfW, HalfH, Round, InvMass, InvTurn;
    internal double X, Y, Turn, SpeedX, SpeedY, Spin, Scale = 1, Fade = 1;
    internal int Id;
    // Ghost : il sort de la poubelle et traverse les autres. Held : montré devant, hors de la chute.
    internal bool Ghost, Held;
    internal Point? Hand;
    internal (double X, double Y, double Turn, double Scale)? Goal;
    internal Action? Arrived, Above;
    // Vrai quand il éclate ou s'efface.
    internal bool Going;
    internal object Tag = null!;
    internal DrawingVisual Picture = null!;
    internal readonly Vector[] Corners = new Vector[4];
    internal double Reach => Round > 0 ? Round : Math.Sqrt(HalfW * HalfW + HalfH * HalfH);

    internal Corps(double w, double h)
    {
        (HalfW, HalfH) = (w / 2, h / 2);
        var mass = Math.Max(0.05, w * h / 9000);
        (InvMass, InvTurn) = (1 / mass, 12 / (mass * (w * w + h * h)));
    }

    internal Corps(double round)
    {
        (Round, HalfW, HalfH) = (round, round, round);
        var mass = Math.PI * round * round / 9000;
        (InvMass, InvTurn) = (1 / mass, 2 / (mass * round * round));
    }

    internal void Place()
    {
        var (c, s) = (Math.Cos(Turn), Math.Sin(Turn));
        Corners[0] = At(-HalfW, -HalfH); Corners[1] = At(HalfW, -HalfH); Corners[2] = At(HalfW, HalfH); Corners[3] = At(-HalfW, HalfH);
        Vector At(double x, double y) => new(X + c * x - s * y, Y + s * x + c * y);
    }

    internal bool Contains(Point p)
    {
        var (x, y) = (p.X - X, p.Y - Y);
        if (Round > 0) return x * x + y * y <= Round * Round;
        var (c, s) = (Math.Cos(Turn), Math.Sin(Turn));
        return Math.Abs(c * x + s * y) <= HalfW * Scale && Math.Abs(c * y - s * x) <= HalfH * Scale;
    }
}

// Les objets tombent, se poussent et s'empilent pour de vrai.
internal sealed class Chute
{
    internal const double Gravity = 2500;
    private const double Grip = 0.45;
    internal readonly List<Corps> All = [];
    internal double Width, Height;
    // Faux quand le sol s'ouvre.
    internal bool Floor = true;
    private int count;

    private sealed class Contact
    {
        internal Corps? A;
        internal Corps B = null!;
        internal Vector N, T, Ra, Rb;
        internal double Deep, MassN, MassT, Bias, PushN, PushT;
        internal (int, int, int) Key;
    }

    private Dictionary<(int, int, int), (double N, double T)> memory = [];
    private readonly List<Contact> contacts = [];

    internal void Add(Corps b) { b.Id = ++count; All.Add(b); }
    internal void Clear() { All.Clear(); memory.Clear(); Floor = true; }

    // Un petit pas de temps. Rend la plus grande vitesse restante.
    internal double Step(double dt)
    {
        contacts.Clear();
        foreach (var b in All)
        {
            if (b.Held) continue;
            b.SpeedY += Gravity * dt;
            if (b.Hand is { } h) (b.SpeedX, b.SpeedY, b.Spin) = ((h.X - b.X) * 16, (h.Y - b.Y) * 16, b.Spin * 0.9);
            if (b.Ghost && b.SpeedY > -60) b.Ghost = false;
            b.Place();
        }
        for (var i = 0; i < All.Count; i++)
        {
            var a = All[i];
            if (a.Held || a.Going || a.Above is not null) continue;
            if (Floor && !a.Ghost) Wall(a, new(0, -1), -Height, 10);
            Wall(a, new(1, 0), 0, 20);
            Wall(a, new(-1, 0), -Width, 30);
            if (a.Ghost) continue;
            for (var j = i + 1; j < All.Count; j++)
            {
                var b = All[j];
                if (b.Held || b.Going || b.Ghost || b.Above is not null) continue;
                var (dx, dy, reach) = (b.X - a.X, b.Y - a.Y, a.Reach + b.Reach);
                var far = dx * dx + dy * dy;
                if (far > reach * reach) continue;
                if (a.Round > 0 && b.Round > 0)
                {
                    var d = Math.Max(0.001, Math.Sqrt(far));
                    var n = new Vector(dx / d, dy / d);
                    Meet(a, b, n, new Vector(a.X, a.Y) + n * a.Round, reach - d, 0);
                }
                else if (a.Round == 0 && b.Round == 0) Boxes(a, b);
            }
        }
        var next = new Dictionary<(int, int, int), (double, double)>(contacts.Count);
        foreach (var c in contacts)
        {
            var (ia, ja) = c.A is { } a ? (a.InvMass, a.InvTurn) : (0, 0);
            double Mass(Vector v) => 1 / (ia + c.B.InvMass + ja * Sq(Cross(c.Ra, v)) + c.B.InvTurn * Sq(Cross(c.Rb, v)));
            (c.MassN, c.MassT, c.Bias) = (Mass(c.N), Mass(c.T), Math.Min(420, 0.16 / dt * Math.Max(0, c.Deep - 0.6)));
            if (memory.TryGetValue(c.Key, out var old)) (c.PushN, c.PushT) = old;
            Push(c, c.N, c.PushN);
            Push(c, c.T, c.PushT);
        }
        for (var k = 0; k < 12; k++)
            foreach (var c in contacts)
            {
                var old = c.PushT;
                c.PushT = Math.Clamp(old - Slide(c, c.T) * c.MassT, -Grip * c.PushN, Grip * c.PushN);
                Push(c, c.T, c.PushT - old);
                old = c.PushN;
                c.PushN = Math.Max(0, old + (c.Bias - Slide(c, c.N)) * c.MassN);
                Push(c, c.N, c.PushN - old);
            }
        foreach (var c in contacts) next[c.Key] = (c.PushN, c.PushT);
        memory = next;
        // Une balle posée freine en roulant, sinon elle ne s'arrêterait presque jamais.
        foreach (var c in contacts)
        {
            if (c.PushN <= 0) continue;
            if (c.B.Round > 0) (c.B.SpeedX, c.B.Spin) = (c.B.SpeedX * 0.99, c.B.Spin * 0.99);
            if (c.A is { Round: > 0 } a) (a.SpeedX, a.Spin) = (a.SpeedX * 0.99, a.Spin * 0.99);
        }
        var most = 0.0;
        foreach (var b in All)
        {
            if (b.Held) continue;
            b.X += b.SpeedX * dt;
            b.Y += b.SpeedY * dt;
            b.Turn += b.Spin * dt;
            b.Spin *= 0.998;
            b.SpeedX *= 0.9995;
            most = Math.Max(most, Math.Max(Math.Abs(b.SpeedX), Math.Max(Math.Abs(b.SpeedY), Math.Abs(b.Spin) * 60)));
        }
        return most;
    }

    private static double Sq(double x) => x * x;
    private static double Cross(Vector a, Vector b) => a.X * b.Y - a.Y * b.X;

    private static double Slide(Contact c, Vector n)
    {
        var v = new Vector(c.B.SpeedX - c.B.Spin * c.Rb.Y, c.B.SpeedY + c.B.Spin * c.Rb.X);
        if (c.A is { } a) v -= new Vector(a.SpeedX - a.Spin * c.Ra.Y, a.SpeedY + a.Spin * c.Ra.X);
        return v * n;
    }

    private static void Push(Contact c, Vector n, double by)
    {
        c.B.SpeedX += n.X * by * c.B.InvMass;
        c.B.SpeedY += n.Y * by * c.B.InvMass;
        c.B.Spin += c.B.InvTurn * Cross(c.Rb, n) * by;
        if (c.A is not { } a) return;
        a.SpeedX -= n.X * by * a.InvMass;
        a.SpeedY -= n.Y * by * a.InvMass;
        a.Spin -= a.InvTurn * Cross(c.Ra, n) * by;
    }

    private void Meet(Corps? a, Corps b, Vector n, Vector p, double deep, int id) => contacts.Add(new Contact
    {
        A = a, B = b, N = n, T = new(-n.Y, n.X), Deep = deep, Key = (a?.Id ?? 0, b.Id, id),
        Ra = a is null ? default : p - new Vector(a.X, a.Y), Rb = p - new Vector(b.X, b.Y)
    });

    private void Wall(Corps b, Vector n, double at, int id)
    {
        if (b.Round > 0)
        {
            var center = new Vector(b.X, b.Y);
            var deep = at - n * center + b.Round;
            if (deep > 0) Meet(null, b, n, center - n * b.Round, deep, id);
            return;
        }
        for (var k = 0; k < 4; k++)
        {
            var deep = at - n * b.Corners[k];
            if (deep > 0) Meet(null, b, n, b.Corners[k], deep, id + k);
        }
    }

    private static (Vector N, Vector T, Vector A, Vector B) Side(Vector[] p, int i)
    {
        var (a, b) = (p[i], p[(i + 1) % 4]);
        var t = b - a;
        t.Normalize();
        return (new(t.Y, -t.X), t, a, b);
    }

    // Le côté par lequel les deux boîtes se touchent le moins.
    private static (double Gap, int Side) Gap(Vector[] p, Vector[] q)
    {
        var (most, side) = (double.MinValue, 0);
        for (var i = 0; i < 4; i++)
        {
            var f = Side(p, i);
            var least = double.MaxValue;
            for (var k = 0; k < 4; k++) least = Math.Min(least, f.N * (q[k] - f.A));
            if (least > most) (most, side) = (least, i);
        }
        return (most, side);
    }

    private void Boxes(Corps a, Corps b)
    {
        var (s, i) = Gap(a.Corners, b.Corners);
        if (s > 0) return;
        var (u, j) = Gap(b.Corners, a.Corners);
        if (u > 0) return;
        var turned = u > s + 0.5;
        var (from, other) = turned ? (b.Corners, a.Corners) : (a.Corners, b.Corners);
        var f = Side(from, turned ? j : i);
        var (least, p, q) = (double.MaxValue, default(Vector), default(Vector));
        for (var k = 0; k < 4; k++)
        {
            var g = Side(other, k);
            if (g.N * f.N is var d && d < least) (least, p, q) = (d, g.A, g.B);
        }
        if (!Cut(ref p, ref q, f.T, f.T * f.B) || !Cut(ref p, ref q, -f.T, -(f.T * f.A))) return;
        var n = turned ? -f.N : f.N;
        if (f.N * (p - f.A) is var d1 && d1 <= 0) Meet(a, b, n, p, -d1, turned ? 2 : 0);
        if (f.N * (q - f.A) is var d2 && d2 <= 0) Meet(a, b, n, q, -d2, turned ? 3 : 1);
    }

    private static bool Cut(ref Vector p, ref Vector q, Vector n, double at)
    {
        var (a, b) = (n * p - at, n * q - at);
        if (a > 0 && b > 0) return false;
        if (a > 0) p += (q - p) * (a / (a - b));
        else if (b > 0) q += (p - q) * (b / (b - a));
        return true;
    }
}
