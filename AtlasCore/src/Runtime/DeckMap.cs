using System;
using System.Collections.Generic;
using AtlasCore.Physics;
using Vintagestory.API.MathTools;

namespace AtlasCore.Runtime
{
    /// <summary>How big somebody is and what they can do.</summary>
    internal readonly record struct Walker(double Width, double Height, double Step, double Fall, bool Climbs, bool OpensDoors);

    /// <summary>
    /// Where somebody can walk on a body: the floors, steps, doors and ladders among its blocks, and the way from one place to another. All of it is in the body's own measure, so it holds
    /// however the body lies and wherever it flies. The game's own search looks only at the land, and there a ship is nothing but air. It is worked out as it is asked for, and anew when a block changes.
    /// </summary>
    internal sealed class DeckMap
    {
        /// <summary>With the feet in this cell. On a ladder the feet are at its lower edge, otherwise on whatever floor there is.</summary>
        internal readonly record struct Spot(int X, int Y, int Z, bool Ladder);
        /// <summary>The next place on the way. Door: what has to be opened to get there.</summary>
        internal readonly record struct Leg(V3 At, bool Climb, (int X, int Y, int Z)? Door);
        /// <summary>A walkable spot on the outer edge of a body facing a direction where there is no deck beside it.</summary>
        internal readonly record struct EdgeSpot(Spot Spot, V3 At, int Dx, int Dz, (int X, int Y, int Z)? Door);
        readonly record struct Link(Spot To, float Cost, (int, int, int)? Door);

        /// <summary>The solid things of a body, cell by cell.</summary>
        internal sealed class Grid
        {
            public readonly int X0, Y0, Z0, Nx, Ny, Nz; readonly Cuboidf[][] cells;
            public readonly (int X, int Y, int Z)[] Occupied;
            public Grid(Dictionary<(int X, int Y, int Z), Cuboidf[]> boxes)
            {
                int x1 = 0, y1 = 0, z1 = 0; bool first = true;
                foreach (var (x, y, z) in boxes.Keys)
                {
                    if (first) (X0, Y0, Z0, x1, y1, z1, first) = (x, y, z, x, y, z, false);
                    (X0, Y0, Z0, x1, y1, z1) = (System.Math.Min(X0, x), System.Math.Min(Y0, y), System.Math.Min(Z0, z), System.Math.Max(x1, x), System.Math.Max(y1, y), System.Math.Max(z1, z));
                }
                // One cell more all round, and three above for whoever stands on top.
                (X0, Y0, Z0, Nx, Ny, Nz) = (X0 - 2, Y0 - 2, Z0 - 2, x1 - X0 + 5, y1 - Y0 + 7, z1 - Z0 + 5);
                cells = new Cuboidf[Nx * Ny * Nz][];
                Occupied = new (int, int, int)[boxes.Count]; int idx = 0;
                foreach (var ((x, y, z), b) in boxes) { Occupied[idx++] = (x, y, z); cells[((x - X0) * Nz + z - Z0) * Ny + y - Y0] = b; }
            }
            public Cuboidf[] At(int x, int y, int z)
            {
                x -= X0; y -= Y0; z -= Z0;
                return (uint)x < (uint)Nx && (uint)y < (uint)Ny && (uint)z < (uint)Nz ? cells[(x * Nz + z) * Ny + y] : null;
            }
        }

        readonly Grid grid;
        readonly System.Func<int, int, int, bool> ladderAt, doorAt;
        readonly System.Func<int, int, int, bool, double> trouble;
        /// <summary>half: as wide as they are. foot: what has to have something under it, a little less, so that a toe on a ledge does not count as standing there.</summary>
        readonly Walker who; readonly double half, foot;
        /// <summary>Whoever is wider than a cell stands a little off its middle where there is a wall beside it.</summary>
        readonly Dictionary<int, (double X, double Z)> aside = new();
        static readonly double[] Asides = { .13, .25 };
        readonly Dictionary<int, double> floors = new();
        readonly Dictionary<int, List<Link>> links = new();
        readonly Dictionary<int, bool> edges = new();
        List<EdgeSpot> perimeter;
        const double Eps = 1e-3;
        static readonly (int, int)[] Sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        internal Walker Who => who;
        internal double Half => half;
        internal double Foot => foot;

        /// <param name="ladderAt">Is there something to climb in this cell?</param>
        /// <param name="doorAt">Does what is in this cell open?</param>
        /// <param name="trouble">What it costs to stand on what is in this cell (true) or amid it (false), 0 for most things. Infinite: never.</param>
        public DeckMap(Grid grid, Walker who, System.Func<int, int, int, bool> ladderAt, System.Func<int, int, int, bool> doorAt, System.Func<int, int, int, bool, double> trouble)
        {
            (this.grid, this.who, this.ladderAt, this.doorAt, this.trouble) = (grid, who, ladderAt, doorAt, trouble);
            half = System.Math.Min(who.Width, 2.5) / 2 * .98; foot = half * .92;
        }

        // ------------------------------------------------------------ what there is

        static int Fl(double v) => (int)System.Math.Floor(v);
        /// <summary>One number for a cell, and with it for a spot.</summary>
        int Id(int x, int y, int z) => (((x - grid.X0 + 8) * (grid.Nz + 16) + z - grid.Z0 + 8) * (grid.Ny + 16) + y - grid.Y0 + 8) * 2;
        int Id(Spot s) => Id(s.X, s.Y, s.Z) + (s.Ladder ? 1 : 0);

        /// <summary>The highest thing under these feet that is no higher than most, and no lower than least. NaN: nothing.</summary>
        double Under(double px, double pz, double most, double least)
        {
            double top = double.NaN;
            for (int x = Fl(px - foot); x <= Fl(px + foot); x++)
                for (int z = Fl(pz - foot); z <= Fl(pz + foot); z++)
                    for (int y = Fl(most); y >= Fl(least) - 1; y--)
                    {
                        if (grid.At(x, y, z) is not { } bs) continue;
                        if (double.IsInfinity(trouble(x, y, z, true))) continue;
                        foreach (var b in bs)
                        {
                            double t = y + b.Y2;
                            if (t > most + Eps || t < least - Eps || t <= top || x + b.X1 >= px + foot || x + b.X2 <= px - foot || z + b.Z1 >= pz + foot || z + b.Z2 <= pz - foot) continue;
                            // The top of a door is no step.
                            if (who.OpensDoors && System.Math.Min(b.X2 - b.X1, b.Z2 - b.Z1) < .3 && doorAt(x, y, z)) continue;
                            top = t;
                        }
                    }
            return top;
        }

        /// <summary>Is there room from here up to there? A door that can be opened is no obstacle, but it is remembered.</summary>
        bool Room(double px, double pz, double from, double to, ref (int, int, int)? door)
        {
            for (int x = Fl(px - half); x <= Fl(px + half); x++)
                for (int z = Fl(pz - half); z <= Fl(pz + half); z++)
                    for (int y = Fl(from) - 1; y <= Fl(to); y++)
                    {
                        if (grid.At(x, y, z) is not { } bs) continue;
                        foreach (var b in bs)
                        {
                            if (y + b.Y2 <= from + Eps || y + b.Y1 >= to - Eps || x + b.X1 >= px + half || x + b.X2 <= px - half || z + b.Z1 >= pz + half || z + b.Z2 <= pz - half) continue;
                            if (!who.OpensDoors || !doorAt(x, y, z)) return false;
                            door = (x, y, z);
                        }
                    }
            return true;
        }

        bool Free(double x1, double x2, double y1, double y2, double z1, double z2)
        {
            for (int x = Fl(x1); x <= Fl(x2); x++)
                for (int z = Fl(z1); z <= Fl(z2); z++)
                    for (int y = Fl(y1) - 1; y <= Fl(y2); y++)
                        if (grid.At(x, y, z) is { } bs)
                            foreach (var b in bs)
                                if (y + b.Y2 > y1 + Eps && y + b.Y1 < y2 - Eps && x + b.X1 < x2 && x + b.X2 > x1 && z + b.Z1 < z2 && z + b.Z2 > z1) return false;
            return true;
        }

        /// <summary>How high one stands in the middle of this cell. NaN: not at all.</summary>
        public double Floor(int x, int y, int z)
        {
            if (x < grid.X0 || y < grid.Y0 || z < grid.Z0 || x >= grid.X0 + grid.Nx || y >= grid.Y0 + grid.Ny || z >= grid.Z0 + grid.Nz) return double.NaN;
            int id = Id(x, y, z); if (floors.TryGetValue(id, out double known)) return known;
            double f = Stand(x + .5, z + .5);
            if (double.IsNaN(f) && !double.IsNaN(Under(x + .5, z + .5, y + 1 - 2 * Eps, y)))
                foreach (double o in Asides)
                {
                    for (int k = 0; k < 8 && double.IsNaN(f); k++)
                    {
                        double ox = k < 4 ? Sides[k].Item1 * o : (k & 1) == 0 ? o : -o, oz = k < 4 ? Sides[k].Item2 * o : k < 6 ? o : -o;
                        if (!double.IsNaN(f = Stand(x + .5 + ox, z + .5 + oz))) aside[id] = (ox, oz);
                    }
                    if (!double.IsNaN(f)) break;
                }
            if (double.IsInfinity(Trouble(x, f, z))) f = double.NaN;
            return floors[id] = f;

            double Stand(double px, double pz)
            {
                double on = Under(px, pz, y + 1 - 2 * Eps, y); (int, int, int)? door = null;
                return !double.IsNaN(on) && Room(px, pz, on, on + who.Height, ref door) ? on : double.NaN;
            }
        }

        (double X, double Z) Spot2(int x, int y, int z) => aside.TryGetValue(Id(x, y, z), out var o) ? (x + .5 + o.X, z + .5 + o.Z) : (x + .5, z + .5);
        double Trouble(int x, double feet, int z) => double.IsNaN(feet) ? 0 : trouble(x, Fl(feet - .01), z, true) + trouble(x, Fl(feet + .01), z, false);

        bool Rung(int x, int y, int z)
        {
            (int, int, int)? door = null;
            return who.Climbs && (ladderAt(x, y, z) || ladderAt(x, y - 1, z)) && Room(x + .5, z + .5, y, y + who.Height, ref door);
        }

        double Height(Spot s) => s.Ladder ? s.Y : Floor(s.X, s.Y, s.Z);
        public V3 At(Spot s) { double h = Height(s); var (x, z) = s.Ladder ? (s.X + .5, s.Z + .5) : Spot2(s.X, s.Y, s.Z); return new(x, h, z); }

        // ------------------------------------------------------------ from one spot to the next

        /// <summary>Walks from the middle of one cell to that of another, as a body with a step height does. True if it arrives on that floor.</summary>
        bool Walk(double x0, double z0, double h, double x1, double z1, double end, bool overNothing, bool aslant, ref (int, int, int)? door)
        {
            // Level, and nothing in the way: that is most of any deck.
            if (System.Math.Abs(end - h) < .02 && Free(System.Math.Min(x0, x1) - half, System.Math.Max(x0, x1) + half, h, h + who.Height, System.Math.Min(z0, z1) - half, System.Math.Max(z0, z1) + half)) return true;
            if (aslant) return false;
            const int n = 5;
            for (int i = 1; i <= n; i++)
            {
                double x = x0 + (x1 - x0) * i / n, z = z0 + (z1 - z0) * i / n, f = Under(x, z, h + who.Step, System.Math.Min(h, end) - .6);
                if (double.IsNaN(f)) { if (!overNothing && h - end <= who.Step || i == n) return false; f = h; }
                if (f < h - who.Step && i < n) f = h;                     // over the edge, the fall comes at the end
                if (!Room(x, z, System.Math.Max(f, i == n ? end : f), System.Math.Max(h, f) + who.Height, ref door)) return false;
                h = f;
            }
            return System.Math.Abs(h - end) < .02;
        }

        List<Link> From(Spot s)
        {
            if (links.TryGetValue(Id(s), out var known)) return known;
            var list = links[Id(s)] = new List<Link>(8); double h = Height(s); var (ax, az) = s.Ladder ? (s.X + .5, s.Z + .5) : Spot2(s.X, s.Y, s.Z);
            void Add(Spot to, double cost, (int, int, int)? door) => list.Add(new Link(to, (float)(cost + (door == null ? 0 : 2) + (to.Ladder ? 0 : Trouble(to.X, Floor(to.X, to.Y, to.Z), to.Z))), door));

            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0) continue;
                    bool aslant = dx != 0 && dz != 0; if (aslant && s.Ladder) continue;
                    int x = s.X + dx, z = s.Z + dz, top = Fl(h + (aslant ? who.Step : System.Math.Max(1, who.Step)) + Eps), low = Fl(h - (aslant ? .1 : s.Ladder ? 1 : who.Fall));
                    for (int y = top; y >= low; y--)
                    {
                        double f = Floor(x, y, z); (int, int, int)? door = null;
                        if (!double.IsNaN(f) && f <= h + System.Math.Max(1, who.Step) + Eps && f >= h - who.Fall - Eps && !(aslant && System.Math.Abs(f - h) > .1))
                        {
                            double go = s.Ladder ? System.Math.Max(h, f) : h;
                            if (s.Ladder && !Room(ax, az, go, go + who.Height, ref door)) continue;
                            var (tx, tz) = Spot2(x, y, z);
                            if (Walk(ax, az, go, tx, tz, f, s.Ladder, aslant, ref door) && !(aslant && door != null))
                            {
                                Add(new Spot(x, y, z, false), (aslant ? 1.42 : 1) + System.Math.Abs(f - h) * .4 + (h - f > 1.01 ? (h - f) * 4 : 0) + (Edge(x, f, z) ? 2 : 0), door);
                                break;
                            }
                        }
                    }
                    // Off a deck and onto a ladder beside it: the feet hang over nothing for a moment.
                    if (!aslant && !s.Ladder && who.Climbs)
                        for (int y = Fl(h - who.Step); y <= Fl(h + who.Step + Eps); y++)
                        {
                            (int, int, int)? door = null; double at = System.Math.Max(h, y);
                            if (System.Math.Abs(y - h) > who.Step + Eps || !Rung(x, y, z) || !Room(x + .5, z + .5, at, at + who.Height, ref door) || !Room(s.X + .5 + dx * .5, s.Z + .5 + dz * .5, at, at + who.Height, ref door)) continue;
                            Add(new Spot(x, y, z, true), 1.5, door);
                        }
                }

            if (!who.Climbs) return list;
            if (!s.Ladder)
            {
                for (int y = s.Y; y <= s.Y + 1; y++) if (System.Math.Abs(y - h) <= who.Step && Rung(s.X, y, s.Z)) Add(new Spot(s.X, y, s.Z, true), .5, null);
                return list;
            }
            for (int up = -1; up <= 1; up += 2)
            {
                (int, int, int)? door = null; int y = s.Y + up;
                if (Rung(s.X, y, s.Z) && Room(s.X + .5, s.Z + .5, System.Math.Min(s.Y, y), System.Math.Max(s.Y, y) + who.Height, ref door)) Add(new Spot(s.X, y, s.Z, true), 1.6, door);
            }
            for (int y = s.Y - 1; y <= s.Y; y++)
                if (Floor(s.X, y, s.Z) is var f && !double.IsNaN(f) && System.Math.Abs(f - s.Y) <= who.Step) Add(new Spot(s.X, y, s.Z, false), .5, null);
            return list;
        }

        /// <summary>One step further and one falls. Nobody walks there without need.</summary>
        bool Edge(int x, double h, int z)
        {
            int id = Id(x, Fl(h + .01), z);
            return edges.TryGetValue(id, out bool known) ? known : edges[id] = LooksDown(x, h, z);
        }

        bool LooksDown(int x, double h, int z)
        {
            foreach (var (dx, dz) in Sides)
            {
                (int, int, int)? door = null;
                if (double.IsNaN(Under(x + .5 + dx, z + .5 + dz, h + who.Step, h - who.Fall)) && Room(x + .5 + dx, z + .5 + dz, h + who.Step, h + who.Height, ref door)) return true;
            }
            return false;
        }

        // ------------------------------------------------------------ the way

        /// <summary>Every walkable spot on the body that opens onto air or another surface along a cardinal side (not blocked by a rail or wall). Cached until the body changes shape.</summary>
        public IReadOnlyList<EdgeSpot> Perimeter()
        {
            if (perimeter != null) return perimeter;
            var list = new List<EdgeSpot>();
            var visited = new HashSet<(int, int, int)>();
            foreach (var (x, y, z) in grid.Occupied)
            {
                for (int dy = 0; dy <= 1; dy++)
                {
                    int cy = y + dy;
                    if (!visited.Add((x, cy, z))) continue;
                    double f = Floor(x, cy, z);
                    if (double.IsNaN(f)) continue;
                    var (sx, sz) = Spot2(x, cy, z);
                    var spot = new Spot(x, cy, z, false);
                    var at = new V3(sx, f, sz);
                    foreach (var (dx, dz) in Sides)
                    {
                        bool hasNeighbor = false;
                        // Only treat (x+dx, z+dz) as an interior deck neighbor when that column itself has a supporting box
                        // whose top lies within step height of f (flared lower hulls or rub-rails deeper down must not hide deck edges for wide animals).
                        bool colHasSolid = false;
                        for (int sy = Fl(f + who.Step + Eps); sy >= Fl(f - who.Step - 1 - Eps) && !colHasSolid; sy--)
                            if (grid.At(x + dx, sy, z + dz) is { Length: > 0 } bs)
                                foreach (var box in bs)
                                {
                                    double bt = sy + box.Y2;
                                    if (bt >= f - who.Step - Eps && bt <= f + who.Step + Eps) { colHasSolid = true; break; }
                                }
                        if (colHasSolid)
                            for (int ny = Fl(f + who.Step + Eps); ny >= Fl(f - who.Step - Eps); ny--)
                            {
                                double nf = Floor(x + dx, ny, z + dz);
                                if (!double.IsNaN(nf) && System.Math.Abs(nf - f) <= who.Step + Eps) { hasNeighbor = true; break; }
                            }
                        if (hasNeighbor) continue;
                        (int, int, int)? door = null;
                        if (!Room(sx + dx * .5, sz + dz * .5, f + System.Math.Min(.35, who.Step) * .5, f + who.Height, ref door)) continue;
                        list.Add(new EdgeSpot(spot, at, dx, dz, door));
                    }
                }
            }
            return perimeter = list;
        }

        /// <summary>True when any solid box of this body supports a foot of radius footRadius at local (X, Z) with top height in [minY, maxY].</summary>
        internal bool HasSupportAt(V3 local, double footRadius, double minY, double maxY)
        {
            for (int x = Fl(local.X - footRadius); x <= Fl(local.X + footRadius); x++)
                for (int z = Fl(local.Z - footRadius); z <= Fl(local.Z + footRadius); z++)
                    for (int y = Fl(maxY); y >= Fl(minY) - 1; y--)
                    {
                        if (grid.At(x, y, z) is not { } bs) continue;
                        if (double.IsInfinity(trouble(x, y, z, true))) continue;
                        foreach (var b in bs)
                        {
                            double t = y + b.Y2;
                            if (t > maxY + Eps || t < minY - Eps || x + b.X1 >= local.X + footRadius || x + b.X2 <= local.X - footRadius || z + b.Z1 >= local.Z + footRadius || z + b.Z2 <= local.Z - footRadius) continue;
                            if (who.OpensDoors && System.Math.Min(b.X2 - b.X1, b.Z2 - b.Z1) < .3 && doorAt(x, y, z)) continue;
                            return true;
                        }
                    }
            return false;
        }

        /// <summary>True when there is room for halfRadius from fromY to toY at local (X, Z) without hitting non-door solid boxes.</summary>
        internal bool HasHeadroomAt(V3 local, double halfRadius, double fromY, double toY, out (int, int, int)? door)
        {
            door = null;
            for (int x = Fl(local.X - halfRadius); x <= Fl(local.X + halfRadius); x++)
                for (int z = Fl(local.Z - halfRadius); z <= Fl(local.Z + halfRadius); z++)
                    for (int y = Fl(fromY) - 1; y <= Fl(toY); y++)
                    {
                        if (grid.At(x, y, z) is not { } bs) continue;
                        foreach (var b in bs)
                        {
                            if (y + b.Y2 <= fromY + Eps || y + b.Y1 >= toY - Eps || x + b.X1 >= local.X + halfRadius || x + b.X2 <= local.X - halfRadius || z + b.Z1 >= local.Z + halfRadius || z + b.Z2 <= local.Z - halfRadius) continue;
                            if (!who.OpensDoors || !doorAt(x, y, z)) return false;
                            door = (x, y, z);
                        }
                    }
            return true;
        }

        /// <summary>The spot somebody is on. Up to reach cells away if there is none right here, for whoever leans over an edge or points at a table.</summary>
        public Spot? Nearest(V3 p, int reach)
        {
            int cx = Fl(p.X), cy = Fl(p.Y + .1), cz = Fl(p.Z); Spot? best = null; double least = double.MaxValue;
            for (int x = cx - reach; x <= cx + reach; x++)
                for (int z = cz - reach; z <= cz + reach; z++)
                    for (int y = cy + 1; y >= cy - 2; y--)
                    {
                        double f = Floor(x, y, z);
                        if (!double.IsNaN(f)) Try(new Spot(x, y, z, false), f);
                        if (who.Climbs && Rung(x, y, z)) Try(new Spot(x, y, z, true), y);
                    }
            return best;
            void Try(Spot s, double f)
            {
                var at = At(s); double dx = at.X - p.X, dz = at.Z - p.Z, dy = f - p.Y, d = dx * dx + dz * dz + dy * dy * (dy > who.Step ? 6 : 1) + (s.Ladder ? .3 : 0);
                if (d < least) (least, best) = (d, s);
            }
        }

        /// <summary>How many places the last search looked at.</summary>
        public int Looked => reached.Count;

        /// <summary>The way, without where one stands already. Null: there is none. Empty: here it is.</summary>
        public List<Leg> Find(V3 from, V3 to, int near = 0)
        {
            reached.Clear();
            if (Nearest(from, 1) is not { } a || Nearest(to, 1) is not { } b) return null;
            return Search(a, s => s == b || near > 0 && System.Math.Abs(s.X - b.X) <= near && System.Math.Abs(s.Z - b.Z) <= near && System.Math.Abs(s.Y - b.Y) <= near, s => { var p = At(s) - At(b); return System.Math.Sqrt(p.X * p.X + p.Z * p.Z) + System.Math.Abs(p.Y) * .4; });
        }

        /// <summary>Is somebody who is here on the rungs, rather than on their feet?</summary>
        public bool OnRungs(V3 at) => Nearest(at, 1) is { Ladder: true };

        /// <summary>Somewhere to wander off to, no further than this. Null: nowhere.</summary>
        public V3? Stroll(V3 from, System.Random any, double far)
        {
            if (Nearest(from, 1) is not { } a) return null;
            Search(a, _ => false, _ => 0, far);
            var there = reached.FindAll(s => !s.Ladder && s != a && !Edge(s.X, Height(s), s.Z));
            return there.Count == 0 ? null : At(there[any.Next(there.Count)]);
        }

        /// <summary>The way to the safest place: far from this, and no further than need be.</summary>
        public List<Leg> Flee(V3 from, V3 danger, double far)
        {
            if (Nearest(from, 1) is not { } a) return null;
            var good = Search(a, s => (At(s) - danger).Length >= far, _ => 0);
            if (good != null) return good;
            Spot best = a; double most = (At(a) - danger).Length;
            foreach (var s in reached) if (!s.Ladder && (At(s) - danger).Length is var d && d > most) (best, most) = (s, d);
            return best == a ? null : Search(a, s => s == best, _ => 0);
        }

        readonly List<Spot> reached = new(); readonly HashSet<int> done = new(); readonly Dictionary<int, (float Cost, Spot From, (int, int, int)? Door)> seen = new(); readonly PriorityQueue<Spot, float> open = new();
        List<Leg> Search(Spot a, System.Func<Spot, bool> there, System.Func<Spot, double> left, double most = double.MaxValue)
        {
            reached.Clear(); done.Clear(); seen.Clear(); open.Clear();
            seen[Id(a)] = (0, a, null); open.Enqueue(a, (float)left(a));
            while (open.TryDequeue(out var s, out _))
            {
                int id = Id(s); if (!done.Add(id)) continue;
                reached.Add(s);
                if (there(s))
                {
                    var way = new List<Leg>();
                    for (var at = s; at != a;) { var (_, from, door) = seen[Id(at)]; way.Add(new Leg(At(at), at.Ladder, door)); at = from; }
                    way.Reverse();
                    return way;
                }
                float so = seen[id].Cost;
                foreach (var l in From(s))
                {
                    float c = so + l.Cost; int to = Id(l.To);
                    if (float.IsInfinity(c) || c > most || done.Contains(to) || seen.TryGetValue(to, out var was) && was.Cost <= c + 1e-5f) continue;
                    seen[to] = (c, s, l.Door);
                    open.Enqueue(l.To, c + (float)left(l.To));
                }
            }
            return null;
        }
    }
}
