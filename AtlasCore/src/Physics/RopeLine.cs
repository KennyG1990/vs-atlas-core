using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace AtlasCore.Physics
{
    /// <summary>Something heavy that ropes pull on: a ship, a balloon, a crate. Lives for one step; the ropes change its speed.</summary>
    internal sealed class RopeWeight
    {
        /// <summary>One over its mass; nothing for what cannot be moved, or hangs on an axle and can only turn.</summary>
        public double Give;
        public bool Moves;
        /// <summary>The land itself holds it. What lies on a ship or on a sled is held by that, and goes where that goes.</summary>
        public bool Stands;
        /// <summary>One over its inertia, in the world's directions: xx yy zz xy xz yz.</summary>
        public double[] Turn = new double[6];
        public V3 V, W;                  // speed and spin
        public V3 PushV, PushW;          // what everything else adds to them during this step
        public V3 Went, Turned;          // since the step began
        /// <summary>True for point-mass hook junctions that must collide against solid terrain and hulls.</summary>
        public bool IsJunction;
        public V3 Origin;
        public List<RopeWall> Walls, HullWalls;
        public V3 Spun(V3 t) => new(Turn[0] * t.X + Turn[3] * t.Y + Turn[4] * t.Z, Turn[3] * t.X + Turn[1] * t.Y + Turn[5] * t.Z, Turn[4] * t.X + Turn[5] * t.Y + Turn[2] * t.Z);
    }

    /// <summary>An intermediate sheave or capstan post bound for one physics step.</summary>
    internal sealed class RopeGuideHold
    {
        public RopeHold Hold;
        public double Friction = 0.04;
        public int Turns;
    }

    /// <summary>What one end of a rope is tied to. Without a weight it is a fixed point, or a hand that moves as it likes.</summary>
    internal sealed class RopeHold
    {
        public RopeWeight On;
        public V3 From, Arm, Speed;      // where it is when the step begins, how far from the weight's middle, and how fast when there is no weight
        public V3 At(double t) => On == null ? From + Speed * t : From + On.Went + On.Turned.Cross(Arm);
        public V3 V => On == null ? Speed : On.V + On.W.Cross(Arm);
        /// <summary>How fast this end gives way to a push of one newton second.</summary>
        public double Give(V3 n) => On == null || !On.Moves ? 0 : On.Give + On.Spun(Arm.Cross(n)).Cross(Arm).Dot(n);
        public void Push(V3 p) { if (On == null || !On.Moves) return; On.V += p * On.Give; On.W += On.Spun(Arm.Cross(p)); }
    }

    /// <summary>
    /// A drum at end B with the rest of the rope on it. No windings are worked out: it is a weight that can only turn, so rope runs out when the pull is stronger than what holds the drum,
    /// and comes in when somebody turns it hard enough.
    /// </summary>
    internal sealed class RopeDrum
    {
        /// <summary>Slower than this it is let out by hand. Faster, it runs.</summary>
        public const double Slow = 5;
        public double Kg = 10;           // how sluggish it is, as if that much hung on the rope
        public double Drag = 60;         // newtons it takes to turn it. A brake is a lot of drag: it holds that much, and slips before it breaks anything
        public double Each;              // and so much more for every block that is out: the rope's own weight does not run it off
        public double Out = 60;          // never runs out faster than this
        public double Pull, Speed, Power = double.MaxValue;      // winds in: how strong, how fast at most, and how much of both together
        public double V;                 // blocks a second, running out
        public double Felt;              // what has pulled on it lately, in newtons: nobody winds in between two tugs of something too heavy
        public double Least = .6, Most;  // how much is out at least, and at most
        /// <summary>Somebody has it in hand, or it has a pawl and never lets anything out again. Then nothing that pulls on the rope moves it: it goes at the pace of whoever turns it, or it stands.
        /// Were it loose in between, a heavy load would drag it along by fits and starts, and every tremor of a tight rope would take it one tooth further.</summary>
        public bool Fast;
        /// <summary>What it takes to turn it with this much rope out.</summary>
        public double Holds(double length) => length >= Most ? System.Math.Max(End, Drag + Each * length) : Drag + Each * length;
        /// <summary>With all of its rope out it holds at least this much, brake or no brake. Only a harder jolt still makes it give a little, so that a fall which ends there does not tear every rope.</summary>
        public double End;
        public bool Stands => Fast || Stuck;
        /// <summary>The brake stands like a rock, and nothing that the rope does moves the drum.</summary>
        public bool Stuck;
        /// <summary>How fast it ran out when this slice of time began.</summary>
        public double Ran;
        /// <summary>
        /// What holds a drum that nobody winds takes part in the sum with the rope. It stops the drum if it can, and else it takes away as much as it has: the rope never feels more than that. Were it only
        /// taken off afterwards, the drum would give way to every tremor of the rope and never take it back, and what swings on a tight brake would creep down.
        /// </summary>
        public void Grip(double length, double h)
        {
            if (Fast || Pull > 0) { Stuck = false; return; }
            Ran = System.Math.Max(0, V); double stops = Holds(length) * h / Kg; Stuck = Ran <= stops; V = Stuck ? 0 : Ran - stops;
        }
        /// <summary>Whether so hard a tug turns a drum that stood. Then it turns at once, not only a moment later.</summary>
        public bool Slips(double tug, double length, double h)
        {
            if (!Stuck || Ran + (tug - Holds(length) * h) / Kg <= 0) return false;
            Stuck = false; V = Ran + (tug - Holds(length) * h) / Kg; return true;
        }
    }

    /// <summary>A solid box, and which of its sides have something solid right behind them (west east down up north south).</summary>
    internal struct RopeWall { public V3 Min, Max; public int Shut; }

    /// <summary>A hull that a rope may lie against. Its boxes are given in its own directions, counted from its middle, and what the rope presses on them the ship feels.</summary>
    internal sealed class RopeHull
    {
        public object Key; public RopeWeight On; public double Reach; public bool Grounded;
        public V3 Middle, X, Y, Z;       // where its middle is when the step begins (or its axle), and which way its own directions look
        public Action<V3, V3, List<RopeWall>> Solids;
        public V3 Into(V3 v) { v -= On.Turned.Cross(v); return new V3(v.Dot(X), v.Dot(Y), v.Dot(Z)); }
        public V3 Back(V3 v) { var u = X * v.X + Y * v.Y + Z * v.Z; return u + On.Turned.Cross(u); }
        public V3 In(V3 p) => Into(p - Middle - On.Went);
        public V3 Out(V3 p) => Middle + On.Went + Back(p);
        public V3 V(V3 p) => On.V + On.W.Cross(p - Middle - On.Went);
        public void Push(V3 p, V3 at) { if (!On.Moves) return; On.V += p * On.Give; On.W += On.Spun((at - Middle - On.Went).Cross(p)); }
    }

    /// <summary>
    /// A rope: a row of small weights that hold each other by the hand. It hangs, swings, lies on the ground, goes over edges and pulls only when it is tight.
    /// How hard it pulls is worked out for the whole rope at once and exactly, so a light line holds a heavy ship without giving way or shaking,
    /// and what it stretches is what the material stretches.
    /// </summary>
    internal sealed class RopeLine
    {
        public const double Thick = .06, Gravity = Air.Gravity;
        /// <summary>No piece is ever this long. One that is has an end that was moved to somewhere else altogether.</summary>
        public const double Torn = 12;
        /// <summary>No part of a rope is ever faster than this, in blocks a second. An end takes its speed from what it is tied to, and that may have gone wild.</summary>
        public const double Fastest = 60;
        static bool Whole(V3 a, V3 b) => (a - b).Length <= Torn;           // not so either when one of them is nowhere at all

        public double Length, KgPerBlock = .5, Breaks = 40000, Stretch = .08;
        /// <summary>Always tight and short, like a stay between hull and balloon: nothing in between needs working out.</summary>
        public bool Straight;
        public RopeHold A, B;
        /// <summary>Intermediate pulley sheaves (Turns == 0) or capstan posts (Turns 1..4) this continuous rope runs through from A toward B.</summary>
        public IReadOnlyList<RopeGuideHold> Guides;
        bool IsReeved => Guides is { Count: > 0 } && A != null && B != null;
        /// <summary>Only while end B is tied.</summary>
        public RopeDrum Drum;
        bool Turns => Drum != null && B != null && !Straight;
        /// <summary>The rope at a turning drum moves although the drum stays where it is.</summary>
        V3 EndV => Turns ? B.V - db[Pieces - 1] * Drum.V : B.V;
        /// <summary>The hulls that are near enough to touch it in this step.</summary>
        public IReadOnlyList<RopeHull> Hulls = System.Array.Empty<RopeHull>();
        public V3[] P, V;
        public double[] Extra;           // kilograms that hang on each point: a climber, a hook
        /// <summary>What each piece bears right now, in newtons, evened out over a seventh of a second.</summary>
        public double[] Load;
        public double Tension, Rest;
        public int Tightest;
        public bool Asleep;
        V3[] still = System.Array.Empty<V3>();

        double taken;                     // how much of that came back in this step
        double carry;                     // what the edges had made longer before the rope got another length
        double[] was, give;               // how long the way of a piece was in the last slice, and how much of it came by a jump to another edge
        double[] push, dl, dr, rhs, mid, off, w; bool[] on; V3[] da, db, seen; int[] mask; double[] age; List<RopeWall>[] walls; bool[] wet; V3[] pressed, all; int[] bite;
        RopeHull[] hull, lean, bend; List<RopeWall>[] skin; object[] skinOf; double[] skinAge; V3[] skinAt, bendAt;      // of each piece the hull beside it, of each point the one it leans on
        public int Pieces => P.Length - 1;
        public double Piece => Length / Pieces;

        public static int PiecesFor(double length, bool straight, bool coarse = false) =>
            straight ? 1 : coarse
                ? System.Math.Clamp((int)System.Math.Ceiling(length / 1.8), 2, 20)
                : System.Math.Clamp((int)System.Math.Ceiling(length / .8), 2, 48);

        public void Lay(V3[] points)
        {
            int n = points.Length;
            P = points; V = new V3[n]; Extra = new double[n]; Load = new double[n - 1];
            was = new double[n - 1]; System.Array.Fill(was, -1); give = new double[n - 1];
            push = new double[n - 1]; rhs = new double[n - 1]; mid = new double[n - 1]; off = new double[n - 1]; dl = new double[n - 1]; dr = new double[n - 1]; on = new bool[n - 1]; da = new V3[n - 1]; db = new V3[n - 1]; seen = new V3[(n - 1) * 2]; age = new double[n - 1];
            w = new double[n]; mask = new int[n]; walls = new List<RopeWall>[n - 1]; wet = new bool[n]; pressed = new V3[n]; all = new V3[n]; bite = new int[n];
            hull = new RopeHull[n - 1]; bend = new RopeHull[n - 1]; bendAt = new V3[n - 1]; lean = new RopeHull[n]; skin = new List<RopeWall>[n - 1]; skinOf = new object[n - 1]; skinAge = new double[n - 1]; skinAt = new V3[(n - 1) * 2];
            Asleep = false; Rest = 0; carry = 0;
        }

        /// <summary>Another length, paid out or hauled in at the end nearest to the hands. The rope keeps its shape as far as it can.</summary>
        public void Resize(double length, bool coarse = false)
        {
            length = System.Math.Max(.5, length);
            int minPieces = Guides != null ? Guides.Count + 1 : 0;
            int n = System.Math.Max(minPieces, PiecesFor(length, Straight, coarse));
            double old = Length; Length = length; Asleep = false; Rest = 0;
            if (n == Pieces) return;
            var (p, v, load) = (P, V, Load); double had = carry; foreach (double g in give) had += g;
            var q = new V3[n + 1]; var u = new V3[n + 1];
            for (int i = 0; i <= n; i++) { double s = (double)i / n * (p.Length - 1); int k = System.Math.Min((int)s, p.Length - 2); q[i] = p[k] + (p[k + 1] - p[k]) * (s - k); u[i] = v[k] + (v[k + 1] - v[k]) * (s - k); }
            Lay(q); V = u; carry = had; System.Array.Fill(was, -2);
            for (int i = 0; i < n; i++) Load[i] = load[System.Math.Min(load.Length - 1, i * load.Length / n)];
        }

        /// <summary>A coil leaves the hand in one piece, in flat loops, and pays out from the side of its knot.</summary>
        public void Throw(V3 knot, V3 hand, V3 v)
        {
            int n = Pieces, lead = System.Math.Clamp((int)System.Math.Ceiling((hand - knot).Length / Piece), 1, n); double flat = System.Math.Sqrt(v.X * v.X + v.Z * v.Z);
            V3 ahead = flat > .01 ? new V3(v.X / flat, 0, v.Z / flat) : new V3(1, 0, 0), side = new(-ahead.Z, 0, ahead.X), from = hand + new V3(0, .35, 0);
            for (int i = 0; i <= n; i++)
            {
                double k = System.Math.Min(1, (double)i / lead), turn = System.Math.Max(0, i - lead) * .9;
                P[i] = knot + (from - knot) * k + (i > lead ? ahead * (.3 - .3 * System.Math.Cos(turn)) + side * (.3 * System.Math.Sin(turn)) : new V3());
                V[i] = v * k;
            }
        }

        public V3 PointAt(double along)
        {
            double s = System.Math.Clamp(along / Length, 0, 1) * Pieces; int k = System.Math.Min((int)s, Pieces - 1);
            return P[k] + (P[k + 1] - P[k]) * (s - k);
        }
        public V3 SpeedAt(double along)
        {
            double s = System.Math.Clamp(along / Length, 0, 1) * Pieces; int k = System.Math.Min((int)s, Pieces - 1);
            return V[k] + (V[k + 1] - V[k]) * (s - k);
        }
        public void Hang(double along, double kg)
        {
            double s = System.Math.Clamp(along / Length, 0, 1) * Pieces; int k = System.Math.Min((int)s, Pieces - 1);
            Extra[k] += kg * (1 - (s - k)); Extra[k + 1] += kg * (s - k);
            Asleep = false; Rest = 0;
        }

        /// <summary>How finely a step has to be cut for this rope: the tighter and lighter, the faster it hums.</summary>
        public int Cuts(double dt)
        {
            if (IsReeved) return 6;
            if (Straight) return 2;                     // a stay does not swing by itself, so there is nothing fast to follow
            double most = System.Math.Max(100, jerk); foreach (double l in Load) most = System.Math.Max(most, l);
            return System.Math.Clamp((int)System.Math.Ceiling(dt / System.Math.Sqrt(.5 * KgPerBlock * Piece * Piece / most)), 4, 30);
        }

        // ------------------------------------------------------------------ one step

        double jerk;                     // the hardest pull of the last step
        internal double Hardest => jerk;
        double[] kg = System.Array.Empty<double>();
        // Pooled scratch buffers for multi-sheave block-and-tackle & capstan solver (max 8 guides => 10 nodes, 9 spans).
        readonly V3[] rPos = new V3[10], rDir = new V3[9];
        readonly double[] rLen = new double[9], rRatio = new double[9];
        readonly RopeHold[] rHold = new RopeHold[10];
        readonly RopeWeight[] rW = new RopeWeight[10];
        readonly V3[] rJg = new V3[10], rJtg = new V3[10], rJf = new V3[10], rJtf = new V3[10];
        int rSpanCount, rBodyCount;
        double rLambda, rStot, rTailTension, rLoadPrev;
        /// <summary>Tension at End B (the hauling/drum end) in newtons — equals Load[Pieces - 1].</summary>
        internal double TailTension => Load.Length > 0 ? Load[^1] : Tension;

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Begin(Action<V3, V3, List<RopeWall>> solids, Func<V3, bool> water, double dt)
        {
            jerk = 0;
            for (int i = 0; i < V.Length; i++) V[i] = Held(V[i]);
            if (IsReeved) return;
            if (kg.Length < P.Length) kg = new double[P.Length];
            for (int i = 0; i < P.Length; i++)
            {
                kg[i] = (KgPerBlock * Piece * (i == 0 || i == Pieces ? .5 : 1) + Extra[i]); w[i] = 1 / kg[i];
                if (Straight || i == 0 && A != null || i == Pieces && B != null) continue;
                wet[i] = water != null && water(P[i]);
            }
            if (!Straight) for (int i = 0; i < Pieces; i++) Beside(i, dt);
            if (Straight || solids == null) return;
            // What is solid around a piece is asked again only when it has moved on since its own last query or a while has passed.
            for (int i = 0; i < Pieces; i++)
            {
                const double room = .3;
                double gone = System.Math.Max((P[i] - seen[i * 2]).Length + V[i].Length * dt, (P[i + 1] - seen[i * 2 + 1]).Length + V[i + 1].Length * dt);
                if (walls[i] != null && gone < room && (age[i] -= dt) > 0) continue;
                (walls[i] ??= new List<RopeWall>()).Clear();
                bool calm = V[i].Dot(V[i]) < .04 && V[i + 1].Dot(V[i + 1]) < .04;
                age[i] = (calm ? 1.2 : .5) + i % 7 * .05;
                seen[i * 2] = P[i]; seen[i * 2 + 1] = P[i + 1];
                V3 a = P[i], b = P[i + 1]; if (!Whole(a, b)) continue;             // asking for every block along the way would take for ever
                double far = room + .1 + System.Math.Max(V[i].Length, V[i + 1].Length) * dt;
                solids(new V3(System.Math.Min(a.X, b.X) - far, System.Math.Min(a.Y, b.Y) - far, System.Math.Min(a.Z, b.Z) - far), new V3(System.Math.Max(a.X, b.X) + far, System.Math.Max(a.Y, b.Y) + far, System.Math.Max(a.Z, b.Z) + far), walls[i]);
            }
        }

        /// <summary>The blocks around it have just changed: it looks again before it moves on. Else it falls through what has only now become solid.</summary>
        public void Forget() { for (int i = 0; i < Pieces; i++) age[i] = 0; }

        static V3 Held(V3 v) { if (!v.Sound) return default; double fast = v.Length; return fast > Fastest ? v * (Fastest / fast) : v; }

        /// <summary>Which hull a piece is beside, and what of it is near.</summary>
        void Beside(int i, double dt)
        {
            const double room = .3; hull[i] = null; V3 a = P[i], b = P[i + 1]; var near = skin[i] ??= new List<RopeWall>();
            if (Hulls.Count == 0 || !Whole(a, b)) { near.Clear(); skinOf[i] = null; return; }
            foreach (var h in Hulls)
            {
                if (!ReferenceEquals(h.Key, skinOf[i]) && !h.Key.Equals(skinOf[i])) continue;
                V3 u = h.In(a), v = h.In(b);
                double gone = System.Math.Max((u - skinAt[i * 2]).Length + (V[i] - h.V(a)).Length * dt, (v - skinAt[i * 2 + 1]).Length + (V[i + 1] - h.V(b)).Length * dt);
                if (gone < room && (skinAge[i] -= dt) > 0) { hull[i] = h; return; }
            }
            near.Clear(); skinOf[i] = null;
            foreach (var h in Hulls)
            {
                V3 u = h.In(a), v = h.In(b); if (u.Length > h.Reach + 2 && v.Length > h.Reach + 2) continue;
                double far = room + .1 + System.Math.Max(Held(V[i] - h.V(a)).Length, Held(V[i + 1] - h.V(b)).Length) * dt;
                h.Solids(new V3(System.Math.Min(u.X, v.X) - far, System.Math.Min(u.Y, v.Y) - far, System.Math.Min(u.Z, v.Z) - far), new V3(System.Math.Max(u.X, v.X) + far, System.Math.Max(u.Y, v.Y) + far, System.Math.Max(u.Z, v.Z) + far), near);
                if (near.Count == 0) continue;
                (hull[i], skinOf[i], skinAge[i], skinAt[i * 2], skinAt[i * 2 + 1]) = (h, h.Key, .5 + i % 7 * .05, u, v); return;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Fall(double h, V3 wind)
        {
            if (IsReeved)
            {
                if (Turns) { Drum.End = .6 * Breaks; if (Drum.Fast = Drum.Out <= RopeDrum.Slow) Pace(h); Drum.Grip(Length, h); }
                known = false;
                rLambda = 0;
                return;
            }
            if (Turns) { Drum.End = .6 * Breaks; if (Drum.Fast = Drum.Out <= RopeDrum.Slow) Pace(h); Drum.Grip(Length, h); }
            for (int i = 0; i < P.Length; i++)
            {
                if (i == 0 && A != null || i == Pieces && B != null) continue;
                // A jerk makes a light rope hum faster than a step can follow. For that moment its points get as sluggish as they have to be, or the rope would shake itself to pieces.
                double pull = System.Math.Max(i > 0 ? System.Math.Max(push[i - 1] / h, Load[i - 1]) : 0, i < Pieces ? System.Math.Max(push[i] / h, Load[i]) : 0);
                w[i] = 1 / System.Math.Max(kg[i], 1.5 * pull * h * h / Piece);
                V[i].Y -= Gravity * h * (wet[i] ? .15 : 1);
                // The air that carries ships is hundreds of times too thick for people and ropes, who weigh what they really weigh. They feel an ordinary one.
                // A coil in flight goes through it as one lump: what lies in loops is in each other's lee.
                int from = System.Math.Max(0, i - 3), to = System.Math.Min(Pieces, i + 3); double open = System.Math.Clamp((P[to] - P[from]).Length / ((to - from) * Piece), .15, 1);
                var u = wet[i] ? V[i] : V[i] - wind; double k = (wet[i] ? 5.0 : .08 * open + .3 * Extra[i] / 80) * Piece * u.Length / kg[i];
                V[i] -= u * (1 - 1 / (1 + h * (k + .05)));
            }
            // Fibres rub on each other, and that calms the small waves.
            for (int i = 1; i < Pieces; i++) V[i] += (V[i - 1] * .5 + V[i + 1] * .5 - V[i]) * System.Math.Min(.4, h * 3);
            // A rope is no thread. It does not fold flat, it falls in loops.
            double l0 = Piece;
            for (int far = 1; far <= 2; far++)
                for (int i = 0; i + far <= Pieces; i++)
                {
                    var d = P[i + far] - P[i]; double len = d.Length, room = l0 * (far == 1 ? .8 : 1.1);
                    if (len >= room) continue;
                    double turn = i * .9;                       // lying right on top of itself it gives way round a circle
                    // Loops are pushed apart to the side. Were it stiff upwards as well, a rope that weighs little, as under water, would stand there like a folding rule.
                    double side = System.Math.Sqrt(d.X * d.X + d.Z * d.Z); d = side > .05 * l0 ? new V3(d.X / side, .05, d.Z / side) : new V3(System.Math.Cos(turn), .05, System.Math.Sin(turn));
                    double shove = System.Math.Min(4, (room - len) * 60 * h), a = w[i], b = w[i + far], all = a + b;
                    if (i > 0 || A == null) V[i] -= d * (shove * a / all);
                    if (i + far < Pieces || B == null) V[i + far] += d * (shove * b / all);
                }
            known = false;
        }
        bool known;

        /// <summary>How hard every piece has to pull so that none gets longer than its load allows. All pieces at once: what one does, the next one feels.</summary>
        /// <summary>What a piece passes on from one side of the rope to the other: the smaller pull of the two. One that is stuck pulls hard at its own side only.</summary>
        double Through(int i)
        {
            double a = -1, b = -1;
            for (int k = i - 1; k >= 0 && a < 0; k--) if (give[k] <= 0) a = Load[k];
            for (int k = i + 1; k < Pieces && b < 0; k++) if (give[k] <= 0) b = Load[k];
            return System.Math.Min(.5 * Breaks, a < 0 ? System.Math.Max(0, b) : b < 0 ? a : System.Math.Min(a, b));
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Pull(double h, double t)
        {
            if (IsReeved) { PullReeved(h, t); return; }
            int n = Pieces; double l0 = Piece, stiff = Breaks / (Stretch * l0), damp = stiff * .08, soft = 1 / (h * (stiff * h + damp));
            if (!known)
            {
                // First time in this slice: where everything is, and what it touches.
                known = true; double hopA = 0, hopB = 0;
                // Between two steps something else can have put an end back: a load that is pulled against a ceiling stands where it stood.
                if (A != null) { var at = A.At(t); hopA = (at - P[0]).Length; P[0] = at; V[0] = A.V; }
                if (B != null) { var at = B.At(t); hopB = (at - P[n]).Length; P[n] = at; V[n] = B.V; }
                for (int i = 0; i < n; i++)
                {
                    var d = P[i + 1] - P[i]; double len = d.Length;
                    da[i] = db[i] = len > 1e-9 ? d * (1 / len) : new V3(0, -1, 0);
                    double can = double.MaxValue; V3 rim = default; bool round = false; bool tiedA = i == 0 && A != null, tiedB = i == n - 1 && B != null;
                    V3 one = P[i], two = P[i + 1]; if (walls[i] is { Count: > 0 }) { if (i == 0 && A != null) one = Clear(one, two, walls[i]); if (i == n - 1 && B != null) two = Clear(two, one, walls[i]); }
                    if (walls[i] is { Count: > 0 } && Way(ref one, ref two, walls[i], out var edge, out var leaves))
                    {
                        // Round an edge it runs as over a pulley: each side pulls towards the edge.
                        V3 d1 = edge - one, d2 = two - leaves; double l1 = d1.Length, l2 = d2.Length;
                        if (l1 > .01 && l2 > .01) { len = l1 + (leaves - edge).Length + l2; da[i] = d1 * (1 / l1); db[i] = d2 * (1 / l2); round = true; if (tiedA && A.On == null) can = l2; if (tiedB && B.On == null) can = System.Math.Min(can, l1); }
                    }
                    bend[i] = null;
                    if (hull[i] is { } ship)
                    {
                        V3 p = ship.In(P[i]), q = ship.In(P[i + 1]); if (i == 0 && A != null) p = Clear(p, q, skin[i]); if (i == n - 1 && B != null) q = Clear(q, p, skin[i]);
                        if (Way(ref p, ref q, skin[i], out var rail, out var off))
                        {
                            // The same round the edge of a ship, only that the ship gives way: it feels what the rope presses on it.
                            V3 d1 = rail - p, d2 = q - off; double l1 = d1.Length, l2 = d2.Length;
                            if (l1 > .01 && l2 > .01) { len = l1 + (off - rail).Length + l2; da[i] = ship.Back(d1 * (1 / l1)); db[i] = ship.Back(d2 * (1 / l2)); (bend[i], bendAt[i]) = (ship, ship.Out((rail + off) * .5)); round = true; rim = ship.V(bendAt[i]); if (tiedA && A.On == ship.On) can = l2; if (tiedB && B.On == ship.On) can = System.Math.Min(can, l1); }
                        }
                    }
                    // From a knot to the edge of the thing it is tied to nothing gets shorter, however hard it is pulled. Only what is beyond the edge does.
                    // And when the shortest way changes over to another edge, it gets longer without anybody having moved. A rope slides there bit by bit, so that is no stretch. It is taken up until the piece pulls a tenth of what it bears harder than what goes through the whole rope there.
                    bool own = bend[i] is { } mine && Follows(mine.On); double over0 = own && round ? System.Math.Max(0, System.Math.Min(len - (P[i + 1] - P[i]).Length, len - l0 * (1 + .5 * Stretch))) : 0;
                    if (was[i] >= 0)
                    {
                        double went = ((V[i] - rim).Length + (V[i + 1] - rim).Length) * h + .002 + (i == 0 ? hopA : 0) + (i == n - 1 ? hopB : 0), jump = len - was[i];
                        double full = own || give[i] > 0 ? l0 * (1 + Stretch * (.1 + Through(i) / Breaks)) : 0;
                        if (jump > went && own) give[i] += System.Math.Min(jump - went, System.Math.Max(0, len - give[i] - full)); else if (jump < -went) give[i] = System.Math.Max(0, give[i] + jump + went);
                        double free = give[i] > 0 ? full - (len - give[i]) : 0; if (free > 0) { double back = System.Math.Min(give[i], System.Math.Min(.2 * h, free)); give[i] -= back; taken += back; }
                    }
                    // Just tied, or just loaded: what the edge makes longer than the rope can stretch was never there.
                    else if (was[i] == -1) give[i] = over0;
                    // Wound in or let out it has other pieces. They share what there was, and nothing is added to it: a winch would let its load down with every piece.
                    else { give[i] = System.Math.Min(carry, over0); carry -= give[i]; }
                    was[i] = len; double c = System.Math.Min(len - give[i] - l0, can);
                    dl[i] = c > 0 ? stiff * c / (stiff * h + damp) : c / h;
                    push[i] = System.Math.Max(0, push[i]);
                }
                carry = 0;
                if (Turns) V[n] = EndV;
                for (int i = 0; i <= n; i++) { mask[i] = Touching(i); Bite(i, h); if (mask[i] != 0) Lean(i); }
                // Begin with what was needed a moment ago.
                for (int i = 0; i < n; i++) { on[i] = true; if (push[i] > 0) Haul(i, push[i]); }
                // What it rubs on holds it back before anybody works out how hard it has to be pulled.
                for (int i = 0; i <= n; i++) if (mask[i] != 0) Rub(i, h * .4);
                if (Turns) { Turn(h); V[n] = EndV; }
            }
            else { if (A != null) V[0] = A.V; if (B != null) V[n] = EndV; }

            for (int i = 0; i < n; i++)
            {
                rhs[i] = db[i].Dot(V[i + 1]) - da[i].Dot(V[i]) + dl[i] - soft * push[i];
                if (bend[i] is { } over) rhs[i] -= (db[i] - da[i]).Dot(over.V(bendAt[i]));
                dr[i] = (bend[i] is { } bent ? GiveRound(i, bent) : GiveOf(i, da[i], da[i]) + GiveOf(i + 1, db[i], db[i])) + soft;
                off[i] = i + 1 < n ? -GiveOf(i + 1, db[i], da[i + 1]) : 0;
                on[i] = true;
            }
            bool settled = false;
            for (int round = 0; round < 8 && !settled; round++)
            {
                // Thomas' algorithm over the pieces that pull; the slack ones drop out.
                bool changed = false; double c0 = 0, r0 = 0;
                for (int i = 0; i < n; i++)
                {
                    if (!on[i]) { mid[i] = 0; Take(i, -push[i]); c0 = 0; r0 = -push[i]; continue; }
                    double a = i > 0 ? off[i - 1] : 0, m = dr[i] - a * c0;
                    c0 = off[i] / m; r0 = (rhs[i] - a * r0) / m; mid[i] = c0; Take(i, r0);
                }
                for (int i = n - 2; i >= 0; i--) if (on[i]) slack[i] -= mid[i] * slack[i + 1];
                for (int i = 0; i < n; i++)
                    if (on[i]) { if (push[i] + slack[i] < -1e-9) mid[i] = 1; else mid[i] = 0; }
                    else mid[i] = Lacks(i) > 1e-9 ? 1 : 0;             // slack a moment ago, but with the others as they are now it would get too long
                for (int i = 0; i < n; i++) if (mid[i] == 1) { on[i] = !on[i]; changed = true; }
                settled = !changed;
            }
            if (!settled)
            {
                // Rarely the pieces cannot agree on who pulls. Then they haggle one after another, which always ends well.
                for (int i = 0; i < n; i++) slack[i] = System.Math.Max(-push[i], slack[i]);
                for (int round = 0; round < 30; round++)
                    for (int k = 0; k < n; k++) { int i = (round & 1) == 0 ? k : n - 1 - k; slack[i] = System.Math.Max(-push[i], slack[i] + Lacks(i) / dr[i]); }
            }
            for (int i = 0; i < n; i++)
            {
                double more = System.Math.Max(-push[i], slack[i]);
                push[i] += more;
                Haul(i, more);
            }
            // Harder than the brake: the drum runs, and the rope feels no more than that.
            if (Turns && Drum.Slips(push[n - 1], Length, h)) { V[n] = EndV; Pull(h, t); }
        }
        double[] slack = System.Array.Empty<double>();
        void Take(int i, double v) { if (slack.Length < Pieces) slack = new double[Pieces]; slack[i] = v; }

        /// <summary>How much too fast a piece still grows with the pulls worked out so far.</summary>
        double Lacks(int i) => rhs[i] - dr[i] * slack[i] - (i + 1 < Pieces ? off[i] * slack[i + 1] : 0) - (i > 0 ? off[i - 1] * slack[i - 1] : 0);

        /// <summary>A drum that somebody has in hand. Wound in it gets to its pace within half a second or so, and stands once the rope pulls harder than whoever winds. Let out it does the same the other way,
        /// as long as something pulls on the rope. Where the rope's own weight counts, it goes the slower the less there is beyond that weight, so that it does not hurry ahead of what hangs on it and sag.</summary>
        void Pace(double h)
        {
            var d = Drum; double load = System.Math.Max(Load[Pieces - 1], push[Pieces - 1] / h); d.Felt += (load - d.Felt) * System.Math.Min(1, h / .4); if (d.Pull > 0) load = System.Math.Max(load, d.Felt); double pace = d.Pull > load ? System.Math.Min(d.Speed, d.Power / System.Math.Max(1, Load[Pieces - 1])) : 0;
            if (d.Out > 0 && pace <= 0) { double over = load - d.Drag - d.Each * Length, to = over <= 0 ? 0 : d.Each <= 0 ? d.Out : d.Out * System.Math.Min(1, over / (2 * d.Each * Length)); d.V = d.V < to ? System.Math.Min(to, System.Math.Max(0, d.V) + 1.5 * h) : System.Math.Max(to, d.V - 6 * h); }
            else d.V = pace <= 0 ? 0 : System.Math.Max(System.Math.Min(0, d.V) - 1.5 * h, -pace);
        }

        /// <summary>What holds the drum, and who winds. The rope has pulled already as hard as a moment ago: what is left is what it runs with.</summary>
        void Turn(double h)
        {
            var d = Drum; if (d.Fast) return; if (d.Pull <= 0) { d.V = System.Math.Min(d.V, d.Out); return; } double rub = d.Holds(Length) * h / d.Kg; d.V = System.Math.Abs(d.V) <= rub ? 0 : d.V - System.Math.Sign(d.V) * rub;
            d.V = System.Math.Max(d.V - d.Pull * h / d.Kg, System.Math.Min(d.V, -System.Math.Min(d.Speed, d.Power / System.Math.Max(1, Load[Pieces - 1]))));
            d.V = System.Math.Min(d.V, d.Out);
        }

        /// <summary>
        /// Does this edge come along when the rope pulls? It does if the rope is tied to the very thing that has the edge, and that gives way more easily than what holds the other end. Then no pull makes the way round it any shorter.
        /// So with a crate that is lashed to the ground, to the sled it lies on or to a ship. Not with a winch on a cart that stands on the ground and lifts more than the cart weighs: there the load comes up, and the cart stays. If the ground holds both or neither, the lighter one comes along.
        /// Every other edge stays behind: over a quay, or over the rail of a ship with a lighter load outside, a rope is exactly as long as it is.
        /// </summary>
        bool Follows(RopeWeight edge) => edge is { Moves: true, Give: > 0 } && (A?.On == edge && B != null && Stands(B.On, edge) || B?.On == edge && A != null && Stands(A.On, edge));

        static bool Stands(RopeWeight o, RopeWeight edge) => o == edge || o is not { Moves: true, Give: > 0 } || (o.Stands == edge.Stands ? o.Give <= edge.Give : o.Stands);

        /// <summary>A piece pulls its two ends towards each other, and presses on the edge that it runs over.</summary>
        void Haul(int i, double p) { Kick(i, da[i] * p); Kick(i + 1, db[i] * -p); bend[i]?.Push((db[i] - da[i]) * p, bendAt[i]); }

        double GiveOf(int i, V3 a, V3 b)
        {
            if (i == 0 && A != null) return A.Give(a);
            if (i == Pieces && B != null) return B.Give(a) + (Turns && !Drum.Stands ? 1 / Drum.Kg : 0);
            int m = mask[i]; if (lean[i] is { } h) (a, b) = (h.Into(a), h.Into(b));
            return w[i] * (((m & 3) == 0 ? a.X * b.X : 0) + ((m & 12) == 0 ? a.Y * b.Y : 0) + ((m & 48) == 0 ? a.Z * b.Z : 0));
        }

        /// <summary>The same for a piece that goes round the edge of a ship. The ship gives way at the edge too, and an end that is tied to it moves with it. Left out, a light load is pulled more than twice as hard as it should be, and more every time.</summary>
        double GiveRound(int i, RopeHull over)
        {
            V3 one = da[i], two = db[i], line = two - one, turn = (bendAt[i] - over.Middle - over.On.Went).Cross(line); double give = 0;
            if (i == 0 && A != null && A.On == over.On) { line += one; turn += A.Arm.Cross(one); } else give += GiveOf(i, one, one);
            if (i == Pieces - 1 && B != null && B.On == over.On) { line -= two; turn -= B.Arm.Cross(two); if (Turns && !Drum.Stands) give += 1 / Drum.Kg; } else give += GiveOf(i + 1, two, two);
            return over.On.Moves ? give + over.On.Give * line.Dot(line) + over.On.Spun(turn).Dot(turn) : give;
        }

        void Kick(int i, V3 p)
        {
            if (i == 0 && A != null) { A.Push(p); V[0] = A.V; return; }
            if (i == Pieces && B != null) { B.Push(p); if (Turns && !Drum.Stands) Drum.V -= p.Dot(db[Pieces - 1]) / Drum.Kg; V[i] = EndV; return; }
            int m = mask[i];
            if (lean[i] is { } h)
            {
                // What presses it against a hull moves the hull.
                V3 u = h.Into(p), on = default;
                for (int ax = 0; ax < 3; ax++) if ((m >> ax * 2 & 3) != 0) { on[ax] = u[ax]; pressed[i][ax] += u[ax] * w[i]; u[ax] = 0; }
                V[i] += h.Back(u) * w[i]; h.Push(h.Back(on), P[i]);
                return;
            }
            var v = p * w[i];
            // What presses it against a wall does not move it. It makes it rub.
            if ((m & 3) != 0) { pressed[i].X += v.X; v.X = 0; }
            if ((m & 12) != 0) { pressed[i].Y += v.Y; v.Y = 0; }
            if ((m & 48) != 0) { pressed[i].Z += v.Z; v.Z = 0; }
            V[i] += v;
        }

        /// <summary>A wall takes the speed that goes into it, and the point rubs along it all the harder.</summary>
        void Lean(int i)
        {
            var h = lean[i]; var u = h == null ? V[i] : h.Into(V[i] - h.V(P[i]));
            for (int side = 0; side < 6; side++)
            {
                if ((mask[i] >> side & 1) == 0) continue;
                int ax = side >> 1; double v = u[ax];
                if ((side & 1) != 0 ? v < 0 : v > 0) { pressed[i][ax] += v; u[ax] = 0; }
            }
            Set(i, h, u);
        }

        /// <summary>Slows what slides along something, by how hard it has been pressed on it since the last time.</summary>
        void Rub(int i, double more)
        {
            var h = lean[i]; var u = h == null ? V[i] : h.Into(V[i] - h.V(P[i])); double s = u.Length; all[i] += pressed[i]; if (bite[i] >= 0) pressed[i][bite[i]] = 0; double hard = pressed[i].Length; pressed[i] = default;
            if (s > 0) Set(i, h, u * System.Math.Max(0, 1 - (.6 * hard + more) / s));
        }

        /// <summary>
        /// Pressed on hard, a tight rope does not slide sideways: for that direction it stands as against a wall, until something pulls harder than it grips.
        /// Without this two ropes under a long load would creep together, a hair at a time, and drop it.
        /// </summary>
        void Bite(int i, double h)
        {
            bite[i] = -1; all[i] = default; int m = mask[i]; if (m == 0 || i == 0 || i == Pieces || System.Math.Max(push[i - 1], push[i]) < 300 * h) return;
            var run = db[i - 1] + da[i]; double len = run.Length; if (len < .1) return; run *= 1 / len; if (lean[i] is { } on) run = on.Into(run);
            double least = .5; for (int ax = 0; ax < 3; ax++) if ((m >> ax * 2 & 3) == 0 && System.Math.Abs(run[ax]) < least) (least, bite[i]) = (System.Math.Abs(run[ax]), ax);
            if (bite[i] >= 0) mask[i] |= 3 << bite[i] * 2;
        }

        void Slip(int i)
        {
            int ax = bite[i]; if (ax < 0) return;
            double side = all[i][ax]; all[i][ax] = 0;
            // Most of the pressing is done on the edges to its left and right.
            double edges = ((db[i - 1] - da[i - 1]).Length * push[i - 1] + (db[i] - da[i]).Length * push[i]) * .5 * w[i], grip = .6 * (all[i].Length + edges); if (System.Math.Abs(side) <= grip) return;
            var h = lean[i]; var u = h == null ? V[i] : h.Into(V[i] - h.V(P[i])); u[ax] = side * (1 - grip / System.Math.Abs(side)); Set(i, h, u);
        }

        /// <summary>A new speed for a point, seen from the hull it leans on. What it loses the hull gets.</summary>
        void Set(int i, RopeHull h, V3 u)
        {
            if (h == null) { V[i] = u; return; }
            var v = h.V(P[i]) + h.Back(u); h.Push((V[i] - v) * (1 / w[i]), P[i]); V[i] = v;
        }

        /// <summary>The sides this point leans on: bit pairs for x, y and z, low and high side.</summary>
        int Touching(int i)
        {
            pressed[i] = default; lean[i] = null;
            if (i == 0 && A != null || i == Pieces && B != null) return 0;
            var f = new V3(0, -Gravity * .003 / w[i], 0);
            if (i < Pieces) f += da[i] * push[i];
            if (i > 0) f -= db[i - 1] * push[i - 1];
            int k = i < Pieces && hull[i] != null ? i : i - 1;
            if (k >= 0 && hull[k] is { } h && Sides(skin[k], h.In(P[i]), h.Into(V[i] - h.V(P[i])), h.Into(f)) is not 0 and var on) { lean[i] = h; return on; }
            return Sides(walls[System.Math.Min(i, Pieces - 1)], P[i], V[i], f);
        }

        static int Sides(List<RopeWall> near, V3 p, V3 v, V3 f)
        {
            if (near == null || near.Count == 0) return 0;
            int m = 0;
            foreach (var b in near)
                for (int side = 0; side < 6; side++)
                {
                    if ((b.Shut >> side & 1) != 0) continue;
                    int ax = side >> 1; bool high = (side & 1) != 0;
                    double gap = high ? p[ax] - Thick - b.Max[ax] : b.Min[ax] - Thick - p[ax];
                    if (gap < -.35 || gap > .004) continue;
                    int o1 = (ax + 1) % 3, o2 = (ax + 2) % 3;
                    if (gap < -Thick - .02 && Shallower(b, p, side, -gap)) continue;        // deep in a corner only the nearest side holds it
                    if (p[o1] <= b.Min[o1] - Thick * .5 || p[o1] >= b.Max[o1] + Thick * .5 || p[o2] <= b.Min[o2] - Thick * .5 || p[o2] >= b.Max[o2] + Thick * .5) continue;
                    if (high ? f[ax] > 0 || v[ax] > .5 : f[ax] < 0 || v[ax] < -.5) continue;
                    m |= 1 << side;
                }
            return m;
        }

        /// <summary>Where a piece goes round an edge between its two points, if something solid stands in the way of the straight line.</summary>
        internal static bool Edge(V3 p, V3 q, List<RopeWall> near, out V3 edge) => Edge(p, q, near, out edge, out _);

        /// <summary>A piece can be longer than what stands in its way is thick, a railing for instance. Then it goes round two edges, along the side that makes the shortest way.</summary>
        static bool Edge(V3 p, V3 q, List<RopeWall> near, out V3 edge, out V3 last)
        {
            edge = last = default; V3 least = new(1e9, 1e9, 1e9), most = new(-1e9, -1e9, -1e9); int shut = 63; const double r = Thick * .97; var d = q - p; double from = 2, to = -1; int inAt = -1, outAt = -1; double inPlane = 0, outPlane = 0;
            foreach (var b in near)
            {
                double t0 = 0, t1 = 1; int a0 = -1, a1 = -1; bool miss = false;
                for (int ax = 0; ax < 3 && !miss; ax++)
                {
                    double lo = b.Min[ax] - r, hi = b.Max[ax] + r, s = p[ax], v = d[ax];
                    if (System.Math.Abs(v) < 1e-9) { miss = s <= lo || s >= hi; continue; }
                    double u0 = (lo - s) / v, u1 = (hi - s) / v; if (u0 > u1) (u0, u1) = (u1, u0);
                    if (u0 > t0) { t0 = u0; a0 = ax; }
                    if (u1 < t1) { t1 = u1; a1 = ax; }
                    miss = t0 >= t1;
                }
                if (miss) continue;
                if (a0 < 0 || a1 < 0) return false;                  // one end is inside: that one gets pushed out first
                if (t0 < from) { from = t0; inAt = a0; inPlane = d[a0] > 0 ? b.Min[a0] - Thick : b.Max[a0] + Thick; }
                if (t1 > to) { to = t1; outAt = a1; outPlane = d[a1] > 0 ? b.Max[a1] + Thick : b.Min[a1] - Thick; }
                least = new V3(System.Math.Min(least.X, b.Min.X), System.Math.Min(least.Y, b.Min.Y), System.Math.Min(least.Z, b.Min.Z)); most = new V3(System.Math.Max(most.X, b.Max.X), System.Math.Max(most.Y, b.Max.Y), System.Math.Max(most.Z, b.Max.Z)); shut &= b.Shut;
            }
            if (inAt < 0) return false;
            if (inAt == outAt)
            {
                double best = 1e9; V3 whole = q - p; double span = whole[inAt]; if (System.Math.Abs(span) < 1e-9) return false;
                for (int side = 0; side < 6; side++)
                {
                    int ax = side >> 1; if (ax == inAt || (shut >> side & 1) != 0) continue;
                    V3 e1 = p + whole * ((inPlane - p[inAt]) / span), e2 = p + whole * ((outPlane - p[inAt]) / span); e1[inAt] = inPlane; e2[inAt] = outPlane; e1[ax] = e2[ax] = (side & 1) != 0 ? most[ax] + Thick : least[ax] - Thick;
                    double way = (e1 - p).Length + (e2 - e1).Length + (q - e2).Length; if (way < best) (best, edge, last) = (way, e1, e2);
                }
                return best < 1e8;
            }
            int c = 3 - inAt - outAt;
            double x1 = inPlane - p[inAt], y1 = outPlane - p[outAt], x2 = q[inAt] - inPlane, y2 = q[outAt] - outPlane;
            double l1 = System.Math.Sqrt(x1 * x1 + y1 * y1), l2 = System.Math.Sqrt(x2 * x2 + y2 * y2);
            edge[inAt] = inPlane; edge[outAt] = outPlane; edge[c] = p[c] + d[c] * (l1 + l2 > 1e-9 ? l1 / (l1 + l2) : .5); last = edge;
            return true;
        }

        /// <summary>The way round what is between two points, also when one of them is pressed a little into it or wedged under it. Else it would run straight through for a moment, and each change gives a kick.</summary>
        static bool Way(ref V3 p, ref V3 q, List<RopeWall> near, out V3 edge, out V3 last)
        {
            if (Edge(p, q, near, out edge, out last)) return true;
            if (near.Count == 0 || !Barred(p, q, near)) return false;
            V3 a = Clear(p, q, near), b = Clear(q, a, near); if (!Edge(a, b, near, out edge, out last)) return false;
            (p, q) = (a, b); return true;
        }

        /// <summary>
        /// A knot sits right on the wood. The rope leaves it as from the surface, and on an edge or a corner, where there are two or three surfaces, by the one that makes its way shortest.
        /// Always the shortest: if it were now this side and now that, every change would give a kick to what hangs on it.
        /// </summary>
        static V3 Clear(V3 p, V3 to, List<RopeWall> near)
        {
            V3 best = p; double least = double.MaxValue;
            foreach (var b in near)
            {
                bool inside = true; for (int ax = 0; ax < 3; ax++) inside &= p[ax] > b.Min[ax] - Thick && p[ax] < b.Max[ax] + Thick;
                if (!inside) continue;
                for (int side = 0; side < 6; side++)
                {
                    int ax = side >> 1; double deep = (side & 1) != 0 ? b.Max[ax] + Thick - p[ax] : p[ax] - b.Min[ax] + Thick;
                    if ((b.Shut >> side & 1) != 0 || deep >= Thick * 1.5) continue;
                    var c = p; c[ax] += (side & 1) != 0 ? deep + 1e-4 : -deep - 1e-4; double way = (to - c).Length;
                    if (Edge(c, to, near, out var edge, out var leaves)) way = (edge - c).Length + (leaves - edge).Length + (to - leaves).Length; else if (Barred(c, to, near)) way += 9;
                    if (way < least) (least, best) = (way, c);
                }
            }
            return best;
        }

        /// <summary>The edge between two points of a rope, for whoever draws it. The same one that it is reckoned with, also where a point lies a little too deep because it is on its way to the next.</summary>
        internal static bool Round(V3 p, V3 q, List<RopeWall> near, out RopeWay.Bend bend)
        {
            bend = default; if (near.Count == 0) return false; p = Clear(p, q, near); q = Clear(q, p, near);
            if (!Edge(p, q, near, out var edge, out var last) || (edge - p).Length < .01 || (q - last).Length < .01) return false;
            bend = new RopeWay.Bend(edge, last); return true;
        }

        /// <summary>Something solid stands in the straight line between two points, or one of them is in it.</summary>
        static bool Barred(V3 p, V3 q, List<RopeWall> near)
        {
            const double r = Thick * .97; var d = q - p;
            foreach (var b in near)
            {
                double t0 = 0, t1 = 1;
                for (int ax = 0; ax < 3 && t0 < t1; ax++)
                {
                    double lo = b.Min[ax] - r - p[ax], hi = b.Max[ax] + r - p[ax];
                    if (System.Math.Abs(d[ax]) < 1e-9) { if (lo >= 0 || hi <= 0) t1 = -1; continue; }
                    double u0 = lo / d[ax], u1 = hi / d[ax]; if (u0 > u1) (u0, u1) = (u1, u0);
                    t0 = System.Math.Max(t0, u0); t1 = System.Math.Min(t1, u1);
                }
                if (t0 < t1) return true;
            }
            return false;
        }

        static bool Shallower(RopeWall b, V3 p, int than, double depth)
        {
            for (int side = 0; side < 6; side++)
            {
                if (side == than || (b.Shut >> side & 1) != 0) continue;
                int ax = side >> 1;
                if (((side & 1) != 0 ? b.Max[ax] + Thick - p[ax] : p[ax] - b.Min[ax] + Thick) < depth) return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        void PullReeved(double h, double t)
        {
            int m = System.Math.Min(8, Guides.Count);
            int spans = m + 1;
            rSpanCount = spans;
            rHold[0] = A;
            for (int k = 0; k < m; k++) rHold[k + 1] = Guides[k].Hold;
            rHold[spans] = B;

            if (!known)
            {
                known = true;
                double tot = 0;
                for (int k = 0; k <= spans; k++) rPos[k] = rHold[k].At(t);
                for (int j = 0; j < spans; j++)
                {
                    V3 d = rPos[j + 1] - rPos[j];
                    double sl = d.Length;
                    rLen[j] = sl;
                    rDir[j] = sl > 1e-6 ? d * (1.0 / sl) : new V3(0, -1, 0);
                    tot += sl;
                }
                rStot = tot;

                // Determine hauling vs holding/lowering direction to orient sheave bearing friction and Euler-Eytelwein capstan friction.
                double haulRate = Turns ? -Drum.V : -(rDir[spans - 1].Dot(rHold[spans].V - rHold[spans - 1].V));
                bool drumHauling = Turns && Drum.Pull > 0;
                double totalCap = 1.0;
                for (int k = 0; k < m; k++)
                {
                    if (Guides[k].Turns <= 0) continue;
                    double mu = System.Math.Clamp(Guides[k].Friction, 0.05, 0.40);
                    totalCap = System.Math.Min(500.0, totalCap * System.Math.Exp(2.0 * System.Math.PI * mu * Guides[k].Turns));
                }

                if (Turns)
                {
                    // Drum sits at End B (rRatio[spans - 1] = 1.0); distribute multi-capstan deadband once across totalCap (never square across chained posts).
                    double totalStep = 1.0;
                    double logTotalCap = totalCap > 1.001 ? System.Math.Log(totalCap) : 1.0;
                    if (drumHauling && totalCap > 1.001)
                        totalStep = rLoadPrev > 1.0 ? System.Math.Clamp(rLoadPrev / Drum.Pull, 1.0 / totalCap, totalCap) : 1.0;
                    rRatio[spans - 1] = 1.0;
                    for (int k = m - 1; k >= 0; k--)
                    {
                        var g = Guides[k];
                        double step;
                        if (g.Turns > 0)
                        {
                            double mu = System.Math.Clamp(g.Friction, 0.05, 0.40);
                            double cap = System.Math.Min(500.0, System.Math.Exp(2.0 * System.Math.PI * mu * g.Turns));
                            if (drumHauling)
                                step = totalCap > 1.001 ? System.Math.Pow(totalStep, System.Math.Log(cap) / logTotalCap) : 1.0;
                            else
                                step = haulRate > 0.05 ? 1.0 / cap : cap;
                        }
                        else
                        {
                            double f = System.Math.Clamp(g.Friction, 0.0, 0.25);
                            double blend = System.Math.Clamp(haulRate / 0.15, -1.0, 1.0);
                            step = blend >= 0 ? 1.0 / (1.0 + f * blend) : 1.0 + f * (-blend);
                        }
                        rRatio[k] = System.Math.Clamp(rRatio[k + 1] * step, 1e-4, 500.0);
                    }
                }
                else if (totalCap > 1.001)
                {
                    // Hand/post-tied capstan without a drum: capstan friction is strictly dissipative (0 < rRatio <= 1.0) and NEVER amplifies a passive end above the driving load!
                    bool movesA = rHold[0].On is { Moves: true };
                    bool movesB = rHold[spans].On is { Moves: true };
                    double logTotalCap = System.Math.Log(totalCap);
                    if (!movesA && !movesB)
                    {
                        for (int j = 0; j < spans; j++) rRatio[j] = 1.0;
                    }
                    else
                    {
                        bool bDrives;
                        double targetAtt = 1.0 / totalCap;
                        if (movesA && !movesB) bDrives = false;
                        else if (!movesA && movesB) bDrives = true;
                        else
                        {
                            double mA = rHold[0].On.Give > 1e-12 ? 1.0 / rHold[0].On.Give : 1e9;
                            double mB = rHold[spans].On.Give > 1e-12 ? 1.0 / rHold[spans].On.Give : 1e9;
                            double pA = System.Math.Max(0.0, -rDir[0].Dot(rHold[0].V - rHold[1].V) * mA);
                            double pB = System.Math.Max(0.0, rDir[spans - 1].Dot(rHold[spans].V - rHold[spans - 1].V) * mB);
                            if (pA <= 1e-6 && pB <= 1e-6)
                            {
                                bDrives = true;
                                targetAtt = 1.0;
                            }
                            else if (pB >= pA)
                            {
                                bDrives = true;
                                targetAtt = System.Math.Clamp(pA / pB, 1.0 / totalCap, 1.0);
                            }
                            else
                            {
                                bDrives = false;
                                targetAtt = System.Math.Clamp(pB / pA, 1.0 / totalCap, 1.0);
                            }
                        }
                        if (bDrives)
                        {
                            rRatio[spans - 1] = 1.0;
                            for (int k = m - 1; k >= 0; k--)
                            {
                                var g = Guides[k];
                                double step;
                                if (g.Turns > 0)
                                {
                                    double mu = System.Math.Clamp(g.Friction, 0.05, 0.40);
                                    double cap = System.Math.Min(500.0, System.Math.Exp(2.0 * System.Math.PI * mu * g.Turns));
                                    step = System.Math.Pow(targetAtt, System.Math.Log(cap) / logTotalCap);
                                }
                                else
                                {
                                    double f = System.Math.Clamp(g.Friction, 0.0, 0.25);
                                    step = 1.0 / (1.0 + f);
                                }
                                rRatio[k] = System.Math.Clamp(rRatio[k + 1] * step, 1e-4, 1.0);
                            }
                        }
                        else
                        {
                            rRatio[0] = 1.0;
                            for (int k = 0; k < m; k++)
                            {
                                var g = Guides[k];
                                double step;
                                if (g.Turns > 0)
                                {
                                    double mu = System.Math.Clamp(g.Friction, 0.05, 0.40);
                                    double cap = System.Math.Min(500.0, System.Math.Exp(2.0 * System.Math.PI * mu * g.Turns));
                                    step = System.Math.Pow(targetAtt, System.Math.Log(cap) / logTotalCap);
                                }
                                else
                                {
                                    double f = System.Math.Clamp(g.Friction, 0.0, 0.25);
                                    step = 1.0 / (1.0 + f);
                                }
                                rRatio[k + 1] = System.Math.Clamp(rRatio[k] * step, 1e-4, 1.0);
                            }
                        }
                    }
                }
                else
                {
                    // Pure pulley block-and-tackle without capstan turns: small sheave bearing friction only.
                    rRatio[spans - 1] = 1.0;
                    for (int k = m - 1; k >= 0; k--)
                    {
                        double f = System.Math.Clamp(Guides[k].Friction, 0.0, 0.25);
                        double blend = System.Math.Clamp(haulRate / 0.15, -1.0, 1.0);
                        double step = blend >= 0 ? 1.0 / (1.0 + f * blend) : 1.0 + f * (-blend);
                        rRatio[k] = System.Math.Clamp(rRatio[k + 1] * step, 1e-4, 10.0);
                    }
                }

                // Group geometric and force-weighted Jacobians per distinct moving RopeWeight so multi-sheave bodies (2:1, 4:1, 6:1) solve stably in one scalar XPBD step.
                rBodyCount = 0;
                void AddJ(RopeHold hold, V3 jg, V3 jf)
                {
                    var ow = hold.On;
                    if (ow == null || !ow.Moves) return;
                    int idx = -1;
                    for (int bi = 0; bi < rBodyCount; bi++) if (ReferenceEquals(rW[bi], ow)) { idx = bi; break; }
                    if (idx < 0)
                    {
                        idx = rBodyCount++;
                        rW[idx] = ow;
                        rJg[idx] = rJtg[idx] = rJf[idx] = rJtf[idx] = default;
                    }
                    rJg[idx] += jg;
                    rJf[idx] += jf;
                    if (hold.Arm.Dot(hold.Arm) > 1e-12)
                    {
                        rJtg[idx] += hold.Arm.Cross(jg);
                        rJtf[idx] += hold.Arm.Cross(jf);
                    }
                }
                for (int j = 0; j < spans; j++)
                {
                    V3 u = rDir[j], uf = u * rRatio[j];
                    AddJ(rHold[j], u * -1.0, uf * -1.0);
                    AddJ(rHold[j + 1], u, uf);
                }
            }

            double effLen = 0;
            for (int j = 0; j < spans; j++) effLen += rRatio[j] * rLen[j];
            effLen = System.Math.Max(0.5, System.Math.Max(effLen, Length * 0.5));
            double stiff = Breaks / (Stretch * effLen);
            double damp = stiff * .08;
            double soft = 1.0 / (h * (stiff * h + damp));
            double c = rStot - Length;
            double bias = c > 0 ? stiff * c / (stiff * h + damp) : c / h;

            double cDot = 0;
            for (int j = 0; j < spans; j++)
                cDot += rDir[j].Dot(rHold[j + 1].V - rHold[j].V);
            if (Turns) cDot -= Drum.V;

            double wEff = soft;
            if (Turns && !Drum.Stands) wEff += 1.0 / Drum.Kg;
            for (int bi = 0; bi < rBodyCount; bi++)
            {
                var ow = rW[bi];
                double term = ow.Give * rJg[bi].Dot(rJf[bi]) + rJtg[bi].Dot(ow.Spun(rJtf[bi]));
                if (term > 0) wEff += term;
            }
            if (wEff <= 1e-12) return;

            double dlNow = System.Math.Max(-rLambda, (cDot + bias - soft * rLambda) / wEff);
            rLambda += dlNow;
            for (int bi = 0; bi < rBodyCount; bi++)
            {
                var ow = rW[bi];
                ow.V -= rJf[bi] * (dlNow * ow.Give);
                ow.W -= ow.Spun(rJtf[bi] * dlNow);
            }
            if (Turns && !Drum.Stands) Drum.V += dlNow / Drum.Kg;
            if (Turns && Drum.Slips(rLambda, Length, h)) PullReeved(h, t);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Move(double h, double t)
        {
            int n = Pieces; double calm = System.Math.Min(1, h / .14);
            if (IsReeved)
            {
                double baseT = rLambda / h;
                if (Turns)
                {
                    if (!Drum.Fast) Turn(h);
                    var d = Drum; if (d.Pull <= 0 && !d.Fast) d.V = System.Math.Max(0, d.V); d.V = System.Math.Min(d.V, d.Out); double now = Length + d.V * h;
                    if (now > d.Most) { now = System.Math.Max(Length, d.Most); d.V = System.Math.Min(0, d.V); } else if (now < d.Least) { now = System.Math.Min(Length, d.Least); d.V = System.Math.Max(0, d.V); }
                    Length = now;
                }
                int spans = rSpanCount;
                double tot = 0;
                for (int k = 0; k <= spans; k++) rPos[k] = rHold[k].At(t + h);
                for (int j = 0; j < spans; j++) { rLen[j] = (rPos[j + 1] - rPos[j]).Length; tot += rLen[j]; }
                double slackAll = System.Math.Max(0, Length - tot);
                // Distribute vertices & per-span tension cleanly across spans so every sheave sits on an exact vertex and End B load reflects exact drum/tail tension.
                int vi = 0;
                for (int j = 0; j < spans; j++)
                {
                    int remSpans = spans - j;
                    int cnt = j == spans - 1
                        ? System.Math.Max(0, n - vi)
                        : System.Math.Clamp((int)System.Math.Round((tot > 1e-4 ? rLen[j] / tot : 1.0 / spans) * n), 1, System.Math.Max(1, (n - vi) - (remSpans - 1)));
                    double spanT = baseT * rRatio[j];
                    double spanSlack = tot > 1e-4 ? slackAll * (rLen[j] / tot) : slackAll / spans;
                    double sag = spanSlack > 0.01 ? System.Math.Min(spanSlack * 0.5, System.Math.Sqrt(0.375 * System.Math.Max(0.2, rLen[j]) * spanSlack)) : 0;
                    V3 p0 = rPos[j], p1 = rPos[j + 1];
                    V3 v0 = rHold[j].V, v1 = rHold[j + 1].V;
                    for (int s = 0; s < cnt && vi + s < n; s++)
                    {
                        int pi = vi + s;
                        double u = (double)s / System.Math.Max(1, cnt);
                        double drop = 4.0 * u * (1.0 - u) * sag;
                        P[pi] = p0 + (p1 - p0) * u - new V3(0, drop, 0);
                        V[pi] = v0 + (v1 - v0) * u;
                        push[pi] = spanT * h;
                        Load[pi] += (spanT - Load[pi]) * calm;
                        if (spanT > jerk) jerk = spanT;
                    }
                    vi += cnt;
                }
                P[n] = rPos[spans];
                V[n] = rHold[spans].V;
                rTailTension = Load.Length > 0 ? Load[^1] : baseT;
                rLoadPrev = baseT > 1e-3 && spans > 0 ? baseT * rRatio[0] : 0;
                return;
            }
            for (int i = 0; i < n; i++) Load[i] += (push[i] / h - Load[i]) * calm;
            for (int i = 0; i < n; i++) jerk = System.Math.Max(jerk, push[i] / h);
            if (Turns)
            {
                // What runs off the drum makes the rope longer. At its end the drum stops dead, and the rope feels it. A brake winds nothing in.
                var d = Drum; if (d.Pull <= 0 && !d.Fast) d.V = System.Math.Max(0, d.V); d.V = System.Math.Min(d.V, d.Out); double now = Length + d.V * h;
                if (now > d.Most) { now = System.Math.Max(Length, d.Most); d.V = System.Math.Min(0, d.V); } else if (now < d.Least) { now = System.Math.Min(Length, d.Least); d.V = System.Math.Max(0, d.V); }
                Length = now;
            }
            for (int i = 0; i <= n; i++)
            {
                if (i == 0 && A != null) { P[0] = A.At(t + h); continue; }
                if (i == n && B != null) { P[n] = B.At(t + h); continue; }
                if (mask[i] != 0) { Lean(i); Rub(i, 0); Slip(i); }
                var v = V[i] = Held(V[i]);
                var q = P[i] + v * h;
                Keep(walls[System.Math.Min(i, n - 1)], ref q, ref v);
                int k = i < n && hull[i] != null ? i : i - 1;
                if (k >= 0 && hull[k] is { } ship) { V3 at = ship.In(q), go = ship.Into(v - ship.V(q)); if (Keep(skin[k], ref at, ref go)) { q = ship.Out(at); v = ship.V(q) + ship.Back(go); } }
                V[i] = v; P[i] = q;
            }
        }

        /// <summary>Whatever got into something solid comes out again by the nearest side.</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        static bool Keep(List<RopeWall> near, ref V3 q, ref V3 v)
        {
            bool moved = false; if (near == null) return false;
            foreach (var b in near)
            {
                if (q.X <= b.Min.X - Thick || q.X >= b.Max.X + Thick || q.Y <= b.Min.Y - Thick || q.Y >= b.Max.Y + Thick || q.Z <= b.Min.Z - Thick || q.Z >= b.Max.Z + Thick) continue;
                int best = -1; double least = 1e9;
                for (int side = 0; side < 6; side++)
                {
                    if ((b.Shut >> side & 1) != 0) continue;
                    int ax = side >> 1; double deep = (side & 1) != 0 ? b.Max[ax] + Thick - q[ax] : q[ax] - b.Min[ax] + Thick;
                    if (deep < least) { least = deep; best = side; }
                }
                if (best < 0) continue;
                int a = best >> 1; bool high = (best & 1) != 0; moved = true;
                q[a] += high ? System.Math.Min(least, .05) : -System.Math.Min(least, .05);
                if (high ? v[a] < 0 : v[a] > 0) { double hit = System.Math.Abs(v[a]); v[a] = 0; double s = v.Length; if (s > 0) v *= System.Math.Max(0, 1 - .6 * hit / s); }
            }
            return moved;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void End(double dt)
        {
            double fast = 0; Tension = 0; Tightest = 0;
            for (int i = 0; i < Pieces; i++) if (Load[i] > Tension) { Tension = Load[i]; Tightest = i; }
            for (int i = 0; i <= Pieces; i++)
            {
                if (!P[i].Sound || !V[i].Sound) { P[i] = A?.From ?? B?.From ?? (i > 0 ? P[i - 1] : new V3()); V[i] = new V3(); System.Array.Clear(push); System.Array.Clear(Load); System.Array.Clear(give); System.Array.Fill(was, -2); carry = 0; }
                V[i] = Held(V[i]); fast = System.Math.Max(fast, V[i].Length); Extra[i] = 0;
            }
            // At rest is what has not got anywhere for a while. Small tremors do not count. Never sleep while a drum is actively turning or winding.
            bool drumActive = Turns && (System.Math.Abs(Drum.V) > .01 || Drum.Pull > 0);
            // And as long as it takes up what an edge had made too long, it is not done either.
            bool moved = fast > .5 || still.Length != P.Length || drumActive || taken > .02 * dt; taken = 0;
            for (int i = 0; i <= Pieces && !moved; i++) moved = (P[i] - still[i]).Length > .06;
            if (moved)
            {
                if (still.Length != P.Length) still = new V3[P.Length];
                System.Array.Copy(P, still, P.Length);
                Rest = 0;
            }
            else Rest += dt;
            Asleep = Rest > .75;
        }

        /// <summary>A break at a piece: this rope keeps the first part, the other one comes back. Either may be too short to be worth keeping.</summary>
        public RopeLine Snap(int at)
        {
            double l0 = Piece; var (p, v, load) = (P, V, Load); int n = Pieces;
            // What is left springs back to its own length, towards the end that is still tied. Left as long as it was when it tore, it would tear again in the next step, and so would its pieces, by the thousand.
            RopeLine Part(int from, int to, bool tiedLast)
            {
                var r = new RopeLine { Length = System.Math.Max(.25, (to - from) * l0 + l0 * .5), KgPerBlock = KgPerBlock, Breaks = Breaks, Stretch = Stretch };
                int k = PiecesFor(r.Length, false); var q = new V3[k + 1]; var u = new V3[k + 1];
                for (int i = 0; i <= k; i++) { double s = from + (to - from) * (double)i / k; int j = System.Math.Min((int)s, System.Math.Max(from, to - 1)); double f = s - j; var next = System.Math.Min(j + 1, n); q[i] = p[j] + (p[next] - p[j]) * f; u[i] = v[j] + (v[next] - v[j]) * f; if (from == to) q[i] = p[from] - new V3(0, .3 * i, 0); }
                double most = r.Length / k; void Near(int i, int to) { var d = q[i] - q[to]; double len = d.Length; if (len > most) { q[i] = q[to] + d * (most / len); u[i] = u[to] + (u[i] - u[to]) * (most / len); } }
                if (tiedLast) for (int i = k - 1; i >= 0; i--) Near(i, i + 1); else for (int i = 1; i <= k; i++) Near(i, i - 1);
                for (int i = 0; i <= k; i++) { double fast = u[i].Length; if (fast > 30) u[i] *= 30 / fast; }
                r.Lay(q); r.V = u; return r;
            }
            var first = Part(0, at, false); var second = Part(at + 1, n, true);
            second.B = B; first.A = A;
            Length = first.Length; Straight = false; B = null; Lay(first.P); V = first.V;
            return second;
        }

        /// <summary>Parted at a place along it: this one keeps the first part, the other one comes back. Together they are exactly as long as before.</summary>
        public RopeLine Cut(double along)
        {
            RopeLine Part(double from, double to)
            {
                var r = new RopeLine { Length = to - from, KgPerBlock = KgPerBlock, Breaks = Breaks, Stretch = Stretch };
                int k = PiecesFor(r.Length, false); var q = new V3[k + 1]; var u = new V3[k + 1];
                for (int i = 0; i <= k; i++) { double s = from + (to - from) * i / k; q[i] = PointAt(s); u[i] = SpeedAt(s); }
                r.Lay(q); r.V = u; return r;
            }
            var first = Part(0, along); var second = Part(along, Length); second.B = B;
            Length = along; Straight = false; B = null; Lay(first.P); V = first.V;
            return second;
        }

        // ------------------------------------------------------------------ all of them

        /// <summary>Moves ropes that pull on the same things through one step, together.</summary>
        V3 gust; double gustIn;
        /// <summary>Asking for the wind takes the game longer than a whole step of the rope, and it does not change that fast. A taut stay does not feel it at all.</summary>
        void Feel(Func<V3, V3> wind, double dt) { if (Straight || (gustIn -= dt) > 0) return; gust = wind(P[Pieces / 2]); gustIn = .4 + .2 * System.Math.Abs(System.Math.IEEERemainder(P[0].X + P[0].Z, 1)); }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public static void Step(IReadOnlyList<RopeLine> ropes, IReadOnlyCollection<RopeWeight> weights, double dt, Func<V3, V3> wind, Action<V3, V3, List<RopeWall>> solids, Func<V3, bool> water)
        {
            bool hasJunction = false;
            foreach (var m in weights)
                if (m.IsJunction) { hasJunction = true; break; }
            int cuts = hasJunction ? 8 : 1;
            int sweeps = ropes.Count <= 1 ? 1 : hasJunction ? 8 : weights.Count > 0 ? 3 : 1;
            foreach (var r in ropes) { r.Begin(solids, water, dt); cuts = System.Math.Max(cuts, r.Cuts(dt)); }
            if (hasJunction && solids != null)
            {
                foreach (var m in weights)
                {
                    if (!m.IsJunction) continue;
                    m.Walls ??= new List<RopeWall>(32);
                    m.Walls.Clear();
                    var pad = new V3(1.5, 2.5, 1.5);
                    solids(m.Origin - pad, m.Origin + pad, m.Walls);
                }
            }
            double h = dt / cuts; if (wind != null) foreach (var r in ropes) r.Feel(wind, dt);
            for (int c = 0; c < cuts; c++)
            {
                double t = c * h;
                foreach (var m in weights) { m.V += m.PushV * (1.0 / cuts); m.W += m.PushW * (1.0 / cuts); }
                for (int i = 0; i < ropes.Count; i++) ropes[i].Fall(h, ropes[i].gust);
                for (int s = 0; s < sweeps; s++)
                    if (((c + s) & 1) == 0) for (int i = 0; i < ropes.Count; i++) ropes[i].Pull(h, t);
                    else for (int i = ropes.Count - 1; i >= 0; i--) ropes[i].Pull(h, t);
                foreach (var m in weights)
                {
                    if (m.IsJunction)
                    {
                        double fast = m.V.Length;
                        if (fast > 60) m.V *= 60 / fast;
                    }
                    m.Went += m.V * h;
                    m.Turned += m.W * h;
                    if (m.IsJunction)
                    {
                        V3 q = m.Origin + m.Went;
                        V3 v = m.V;
                        bool hit = false;
                        if (m.Walls is { Count: > 0 } && Keep(m.Walls, ref q, ref v)) hit = true;
                        for (int ri = 0; ri < ropes.Count; ri++)
                        {
                            var hs = ropes[ri].Hulls;
                            for (int hi = 0; hi < hs.Count; hi++)
                            {
                                var ship = hs[hi];
                                if (ship?.Solids == null) continue;
                                if ((q - ship.Middle - ship.On.Went).Length > ship.Reach + 1.0) continue;
                                V3 at = ship.In(q), go = ship.Into(v - ship.V(q));
                                m.HullWalls ??= new List<RopeWall>(16);
                                m.HullWalls.Clear();
                                var hpad = new V3(0.5, 0.5, 0.5);
                                ship.Solids(at - hpad, at + hpad, m.HullWalls);
                                if (Keep(m.HullWalls, ref at, ref go)) { q = ship.Out(at); v = ship.V(q) + ship.Back(go); hit = true; }
                            }
                        }
                        if (hit) { m.Went = q - m.Origin; m.V = v; }
                    }
                }
                foreach (var r in ropes) r.Move(h, t);
            }
            foreach (var r in ropes) r.End(dt);
        }
    }
}
