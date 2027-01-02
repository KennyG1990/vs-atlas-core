using System;
using System.Collections.Generic;

namespace AtlasCore.Physics
{
    /// <summary>
    /// A walkable cable-and-slat span: either two side cables linked by cross slats (catenary plank or overhead-cable suspension bridge)
    /// or one foot-rope (Tibetan V-bridge). Dynamic station sizing handles arbitrary rope lengths while staying fast, and sleeps at 0.00 ms when still.
    /// </summary>
    internal sealed class Ribbon
    {
        public const double Thick = 0.08;
        public const double SlatThick = 0.06;
        const int Parts = 6;
        const int Sweeps = 3;
        const double Rubs = 4.5;

        public int Style;                 // 0 = Deck, 1 = VBridge, 2 = Suspension
        public double Width;              // spacing between left and right cables (blocks)
        public double Length;             // rest cable length (blocks)
        public double CableKgPerBlock;    // per rail cable
        public double SlatKgPerBlock;     // deck slat mass per linear block when planked
        public double Breaks;             // per rail cable breaking load (N)
        public double Stretch;            // fractional elongation at Breaks
        public double MaxSlopeCos = 0.68;

        /// <summary>Number of station intervals (points are 0..N).</summary>
        public int N { get; private set; }
        public double SegLen => Length / System.Math.Max(1, N);
        public bool SingleCable => Style == 1;

        /// <summary>Left (or sole V-bridge foot) cable points and velocities, length N+1.</summary>
        public V3[] L, VL;
        /// <summary>Right cable points and velocities (same as L when SingleCable), length N+1.</summary>
        public V3[] R, VR;
        /// <summary>Which intervals 0..N-1 carry an intact walkable slat (always true for VBridge).</summary>
        public bool[] Planks;
        /// <summary>Which cable segments 0..N-1 are intact (false where cut or snapped).</summary>
        public bool[] IntactL, IntactR;
        /// <summary>Per-segment tension smoothed over the step, in newtons.</summary>
        public double[] LoadL, LoadR;

        // Suspension bridge overhead anchor & hanger data (optional, Style == 2)
        public V3[] OverheadL, OverheadR;
        public double[] HangerRestL, HangerRestR;
        double towerSpanL, towerSpanR, overSagL, overSagR, towerSlopeL, towerSlopeR;
        /// <summary>The shortest hanger, in the middle of the bridge, in blocks.</summary>
        public const double ShortHanger = 1.3;
        /// <summary>How deep the main cables hang below the line between the tower tops, in blocks. Nothing without towers.</summary>
        public double MainSag => HasTowers ? (overSagL + overSagR) * .5 : 0;
        /// <summary>The same for the left and for the right cable. Kept with the bridge, because its ends may have moved since it was hung.</summary>
        public double[] MainSags => HasTowers ? new[] { overSagL, overSagR } : null;
        /// <summary>Tower tops that no longer hold: 1 and 2 for the left and the right one at A, 4 and 8 at B. A main cable that has lost one of its two carries nothing.</summary>
        public int TopsGone;
        /// <summary>What each tower top feels, in newtons: left at A, right at A, left at B, right at B.</summary>
        public readonly V3[] TopPull = new V3[4];
        public bool HasTowers => OverheadL != null && OverheadL.Length == N + 1;

        // Rider point loads queued for the next step (cleared after Step)
        struct RiderLoad { public int Seg; public double T, V, Kg, Moves; public V3 Impulse; }
        readonly List<RiderLoad> loads = new();

        // Anchor pins for the current step (0=ALeft, 1=ARight, 2=BLeft, 3=BRight)
        public bool PinAL = true, PinAR = true, PinBL = true, PinBR = true;
        public V3 AtAL, AtAR, AtBL, AtBR;
        public V3 VelAL, VelAR, VelBL, VelBR;
        /// <summary>Reaction force exerted BY the span ON each pinned anchor (N).</summary>
        public readonly V3[] Pull = new V3[4];

        // Dynamic state
        int state;
        /// <summary>0=Intact, 1=LeftCut, 2=RightCut, 3=HangingFromA, 4=HangingFromB, 5=Collapsed. Only a whole bridge hangs on its towers. From the cut on they feel nothing, also when nobody is near and the bridge is not worked out.</summary>
        public int State { get => state; set { state = value; if (value != 0) Array.Clear(TopPull); } }
        public double Tension;
        public double Strain;
        public int WorstSeg;
        public bool WorstRight;
        public double Over;               // sustained overload timer (s)
        public double Torn;               // post-break grace timer (s)
        public double Rest;
        public bool Asleep;

        /// <summary>World-space AABB updated after each step for fast collision culling.</summary>
        public V3 Min, Max;

        // Scratch arrays (zero per-step allocations)
        double[] giveL, giveR, kgL, kgR, wEffL, wEffR, moreL, moreR;
        V3[] prevL, prevR, extraForceL, extraForceR;
        double[] lamL, lamR, lamCross, lamDiag1, lamDiag2, lamHangL, lamHangR, hangL, hangR;

        // Spatial solid cache (same pattern as Sheet.cs for cliff collision when hanging)
        readonly List<RopeWall> walls = new();
        int[] first, next = Array.Empty<int>(), box = Array.Empty<int>();
        int ox, oy, oz, nx, ny, nz, entries;
        double wallAge = 9;

        /// <summary>Dynamic station count with no arbitrary bridge length cap: crisp ~0.85 m resolution up to ~36 m, scaling smoothly up to 72 stations for huge spans.</summary>
        public static int StationsFor(double length)
        {
            if (length <= 38) return System.Math.Clamp((int)System.Math.Ceiling(length / 0.95), 3, 40);
            return System.Math.Clamp((int)System.Math.Ceiling(40 + (length - 38) / 3.2), 40, 68);
        }

        public Ribbon(int style, double width, double length, double cableKg, double slatKg, double breaks, double stretch, double maxSlopeCos = 0.68)
        {
            Style = style;
            Width = style == 1 ? System.Math.Max(0.35, width) : System.Math.Clamp(width, 0.5, 4.0);
            Length = System.Math.Max(1.0, length);
            CableKgPerBlock = System.Math.Max(0.05, cableKg);
            SlatKgPerBlock = System.Math.Max(0, slatKg);
            Breaks = System.Math.Max(500, breaks);
            Stretch = System.Math.Clamp(stretch, 0.005, 0.5);
            MaxSlopeCos = System.Math.Clamp(maxSlopeCos, 0.3, 0.95);
            Allocate(StationsFor(Length));
        }

        void Allocate(int n)
        {
            N = n;
            int pts = n + 1;
            moreL = new double[pts]; moreR = new double[pts]; L = new V3[pts]; VL = new V3[pts]; prevL = new V3[pts]; extraForceL = new V3[pts]; kgL = new double[pts]; giveL = new double[pts]; wEffL = new double[pts];
            R = new V3[pts]; VR = new V3[pts]; prevR = new V3[pts]; extraForceR = new V3[pts]; kgR = new double[pts]; giveR = new double[pts]; wEffR = new double[pts];
            Planks = new bool[n];
            IntactL = new bool[n]; IntactR = new bool[n];
            LoadL = new double[n]; LoadR = new double[n]; openL = new double[n]; openR = new double[n];
            lamL = new double[n]; lamR = new double[n]; lamCross = new double[pts]; lamDiag1 = new double[n]; lamDiag2 = new double[n]; across = new double[pts]; braceL = new double[n]; braceR = new double[n]; spotL = new V3[pts]; spotR = new V3[pts]; bracedSeg = -1;
            lamHangL = new double[pts]; lamHangR = new double[pts];
            hangL = new double[pts]; hangR = new double[pts]; lateL = new double[pts]; lateR = new double[pts];
            Array.Fill(Planks, true);
            Array.Fill(IntactL, true);
            Array.Fill(IntactR, true);
            RebuildMasses();
        }

        /// <summary>Initializes points along an approximate catenary between anchors.</summary>
        public void Lay(V3 aL, V3 aR, V3 bL, V3 bR, bool[] planks = null, IReadOnlyList<V3> towers = null)
        {
            (AtAL, AtAR, AtBL, AtBR) = (aL, aR, bL, bR);
            VelAL = VelAR = VelBL = VelBR = default;
            if (planks != null) SetPlanks(planks);
            double chord = ((bL - aL).Length + (SingleCable ? (bL - aL).Length : (bR - aR).Length)) * 0.5;
            bool isSus = Style == 2 && towers is { Count: >= 4 };
            double sag = isSus
                ? System.Math.Min(0.6, chord * 0.015)
                : (Length > chord + 1e-4 ? System.Math.Sqrt(System.Math.Max(0, 0.375 * chord * (Length - chord))) : 0);
            for (int i = 0; i <= N; i++)
            {
                double s = (double)i / N;
                double dip = 4 * s * (1 - s) * sag;
                L[i] = aL + (bL - aL) * s - new V3(0, dip, 0);
                R[i] = SingleCable ? L[i] : aR + (bR - aR) * s - new V3(0, dip, 0);
                VL[i] = VR[i] = default;
            }
            SetupTowers(towers);
            RebuildMasses();
            UpdateBounds();
            Torn = 0.25;
            Asleep = false; Rest = 0;
        }

        /// <summary>Configures overhead suspension cables and vertical hangers from 4 tower saddle points (AL, AR, BL, BR).</summary>
        public void SetupTowers(IReadOnlyList<V3> towers, double[] sags = null, double[] overs = null)
        {
            if (Style != 2 || towers == null || towers.Count < 4)
            {
                OverheadL = OverheadR = null; HangerRestL = HangerRestR = null; TopsOver = null;
                towerSpanL = towerSpanR = overSagL = overSagR = towerSlopeL = towerSlopeR = 0;
                return;
            }
            for (int k = 0; k < 4; k++) Tops[k] = towers[k];
            TopsOver = overs is { Length: 4 } && System.Array.TrueForAll(overs, double.IsFinite) ? (double[])overs.Clone() : new[] { Tops[0].Y - AtAL.Y, Tops[1].Y - AtAR.Y, Tops[2].Y - AtBL.Y, Tops[3].Y - AtBR.Y };
            bool known = sags is { Length: 2 } && System.Array.TrueForAll(sags, s => double.IsFinite(s) && s >= .4);
            overSagL = known ? sags[0] : SagUnder(TopsOver[0], TopsOver[2], (Tops[2] - Tops[0]).Length);
            overSagR = known ? sags[1] : SagUnder(TopsOver[1], TopsOver[3], (Tops[3] - Tops[1]).Length);
            OverheadL = new V3[N + 1]; OverheadR = new V3[N + 1];
            HangerRestL = new double[N + 1]; HangerRestR = new double[N + 1];
            Hang();
        }

        /// <summary>The four tower tops as they are now, and how high each was over its end of the deck when the bridge was built.</summary>
        public readonly V3[] Tops = new V3[4]; public double[] TopsOver;
        readonly V3[] hungTops = new V3[4], hungEnds = new V3[4];

        /// <summary>How far apart the two ropes are at each plank, and how long the two braces of each bay are: from left to right and from right to left.</summary>
        double[] across, braceL, braceR; readonly V3[] bracedEnds = new V3[4]; double bracedSeg = -1;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining | System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        bool Askew()
        {
            static bool Far(V3 a, V3 b) { double dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z; return dx * dx + dy * dy + dz * dz > 1e-4; }
            return bracedSeg != SegLen || Far(AtAL, bracedEnds[0]) || Far(AtAR, bracedEnds[1]) || Far(AtBL, bracedEnds[2]) || Far(AtBR, bracedEnds[3]);
        }

        /// <summary>
        /// Cuts the braces to length for the bridge as it hangs between its four ends. Only between posts that stand square to each other is a bay a rectangle. Else it is a parallelogram with a long and
        /// a short diagonal, and braces of one length would pull against the ropes with every kilogram on the deck.
        /// </summary>
        void Brace()
        {
            bracedEnds[0] = AtAL; bracedEnds[1] = AtAR; bracedEnds[2] = AtBL; bracedEnds[3] = AtBR; bracedSeg = SegLen;
            Hangs(AtAL, AtBL, spotL); Hangs(AtAR, AtBR, spotR);
            for (int i = 0; i <= N; i++) across[i] = System.Math.Max(.1, (spotR[i] - spotL[i]).Length);
            for (int i = 0; i < N; i++) { braceL[i] = System.Math.Max(.1, (spotR[i + 1] - spotL[i]).Length); braceR[i] = System.Math.Max(.1, (spotL[i + 1] - spotR[i]).Length); }
        }
        V3[] spotL, spotR;

        /// <summary>Where the planks are on a rope that hangs between two points by its own weight: as deep as its length lets it, or flat under a main cable. Every plank is as far along the rope as the next.</summary>
        void Hangs(V3 a, V3 b, V3[] spots)
        {
            V3 d = b - a; double chord = d.Length, sag = HasTowers ? System.Math.Min(.6, chord * .015) : 0, all = 0; int parts = N * 4;
            V3 At(double s) => a + d * s - new V3(0, 4 * s * (1 - s) * sag, 0);
            double Whole() { double sum = 0; V3 was = a; for (int k = 1; k <= parts; k++) { var now = At((double)k / parts); sum += (now - was).Length; was = now; } return sum; }
            if (!HasTowers && Length > chord && chord > .01)
            {
                sag = System.Math.Sqrt(.375 * chord * (Length - chord));
                for (int turn = 0; turn < 4; turn++) { double over = Whole() - chord; if (over < 1e-9) break; sag *= System.Math.Sqrt((Length - chord) / over); }
            }
            all = Whole(); double gone = 0; V3 last = a; int next = 1; spots[0] = a; spots[N] = b;
            for (int k = 1; k <= parts && next < N; k++)
            {
                var now = At((double)k / parts); double step = (now - last).Length;
                while (next < N && gone + step >= all * next / N) { spots[next] = last + (now - last) * (step < 1e-12 ? 0 : (all * next / N - gone) / step); next++; }
                gone += step; last = now;
            }
            for (; next < N; next++) spots[next] = b;
        }

        /// <summary>
        /// Lays the main cables from tower to tower, and gives every hanger the length it needs. When an end of the deck sinks below its place, with a ship, the hangers give so far. When it comes
        /// up again they are as they were. Else the last of them would hold the deck up against the ship, with tons.
        /// </summary>
        void Hang()
        {
            hungEnds[0] = AtAL; hungEnds[1] = AtAR; hungEnds[2] = AtBL; hungEnds[3] = AtBR; Array.Copy(Tops, hungTops, 4);
            for (int side = 0; side < 2; side++)
            {
                V3 a = Tops[side], d = Tops[side + 2] - a, from = hungEnds[side], to = hungEnds[side + 2]; double span = d.Length, slope = d.Y / System.Math.Max(0.5, System.Math.Sqrt(d.X * d.X + d.Z * d.Z)), sag = side == 0 ? overSagL : overSagR;
                if (side == 0) (towerSpanL, towerSlopeL) = (span, slope); else (towerSpanR, towerSlopeR) = (span, slope);
                from.Y = System.Math.Min(from.Y, a.Y - TopsOver[side]); to.Y = System.Math.Min(to.Y, Tops[side + 2].Y - TopsOver[side + 2]);
                var over = side == 0 ? OverheadL : OverheadR; var rest = side == 0 ? HangerRestL : HangerRestR; double flat = System.Math.Min(0.6, span * 0.015);
                for (int i = 0; i <= N; i++)
                {
                    double s = (double)i / N, dip = 4 * s * (1 - s);
                    over[i] = a + d * s - new V3(0, dip * sag, 0);
                    rest[i] = System.Math.Max(0.25, (over[i] - (from + (to - from) * s - new V3(0, dip * flat, 0))).Length);
                }
            }
            Unhang();
        }

        /// <summary>An end of the deck or a tower has moved since the hangers were measured.</summary>
        bool Moved()
        {
            bool Far(V3 a, V3 b) => (a - b).Dot(a - b) > 1e-4;
            return Far(AtAL, hungEnds[0]) || Far(AtAR, hungEnds[1]) || Far(AtBL, hungEnds[2]) || Far(AtBR, hungEnds[3]) || Far(Tops[0], hungTops[0]) || Far(Tops[1], hungTops[1]) || Far(Tops[2], hungTops[2]) || Far(Tops[3], hungTops[3]);
        }

        /// <summary>The cable has come off one of its towers, or the tower is gone. From now on the deck hangs on its own ropes on that side.</summary>
        public void LoseTop(int k) { if (!HasTowers || (TopsGone & (1 << k)) != 0) return; TopsGone |= 1 << k; Unhang(); Wake(); }

        void Unhang()
        {
            if ((TopsGone & 5) != 0) { Array.Fill(HangerRestL, double.PositiveInfinity); TopPull[0] = TopPull[2] = default; }
            if ((TopsGone & 10) != 0) { Array.Fill(HangerRestR, double.PositiveInfinity); TopPull[1] = TopPull[3] = default; }
        }

        /// <summary>
        /// As deep as fits: at its lowest the cable is still a short hanger above the deck, also between towers of different height, and no deeper than a third of the span. The pull in it is the moment of
        /// the load divided by this, so tall towers are what makes a suspension bridge strong. Between low ones it runs down beside the deck and carries that from below: a tenth of the span it always hangs.
        /// </summary>
        /// <param name="overA">How high the one tower top is over its end of the deck, and the other one over the other end.</param>
        static double SagUnder(double overA, double overB, double spanLen)
        {
            double a = System.Math.Sqrt(System.Math.Max(0, overA - ShortHanger)), b = System.Math.Sqrt(System.Math.Max(0, overB - ShortHanger));
            return System.Math.Max(System.Math.Clamp(spanLen * .1, .4, 8), System.Math.Min((a + b) * (a + b) / 4, spanLen / 3));
        }

        public void SetPlanks(bool[] planks)
        {
            if (planks == null || planks.Length == 0) return;
            for (int i = 0; i < N; i++)
            {
                int src = System.Math.Clamp(i * planks.Length / N, 0, planks.Length - 1);
                Planks[i] = SingleCable || planks[src];
            }
            RebuildMasses();
            Wake();
        }

        public void SetSlat(int index, bool present)
        {
            if (index < 0 || index >= N) return;
            if (Planks[index] == present) return;
            Planks[index] = SingleCable || present;
            RebuildMasses();
            Wake();
        }

        public void SetSlatMass(double kgPerBlock)
        {
            if (!double.IsFinite(kgPerBlock) || kgPerBlock < 0) return;
            kgPerBlock = System.Math.Min(kgPerBlock, 5000.0);
            if (System.Math.Abs(SlatKgPerBlock - kgPerBlock) < 1e-6) return;
            SlatKgPerBlock = kgPerBlock;
            RebuildMasses();
            Wake();
        }

        public void SetLength(double newLength)
        {
            newLength = System.Math.Max(1.0, newLength);
            if (System.Math.Abs(newLength - Length) < 1e-5) return;
            int targetN = StationsFor(newLength);
            if (targetN == N) { Length = newLength; RebuildMasses(); Wake(); return; }
            var sags = MainSags;
            double[] overs = TopsOver; V3[] savedTowers = HasTowers ? new[] { OverheadL[0], OverheadR[0], OverheadL[^1], OverheadR[^1] } : null;
            var (oldL, oldR, oldVL, oldVR, oldPlanks, wholeL, wholeR) = (L, R, VL, VR, Planks, IntactL, IntactR);
            Length = newLength;
            Allocate(targetN);
            Carry(oldL, oldVL, wholeL, L, VL, IntactL); Carry(oldR, oldVR, wholeR, R, VR, IntactR);
            if (savedTowers != null) SetupTowers(savedTowers, sags, overs);
            // What was still being drawn together goes on at that pace. And a cut sits on a whole bay, so what is left on one side of it can have become too short: that is taken in slowly as well.
            if (open || State != 0) Reopen(.25);
            SetPlanks(oldPlanks);
            UpdateBounds();
            Wake();
        }

        /// <summary>The same rope with another number of bays. A cut stays where it was along the rope, and either part keeps its own shape: nothing is laid across the gap.</summary>
        void Carry(V3[] p0, V3[] v0, bool[] whole0, V3[] p, V3[] v, bool[] whole)
        {
            int n0 = whole0.Length, from = 0, old = 0;
            for (int k = 0; k <= n0; k++)
            {
                if (k < n0 && (whole0[k] || from >= N)) continue;
                int to = k == n0 ? N : System.Math.Clamp((int)((k + .5) / n0 * N), from, N - 1);
                for (int i = from; i <= to; i++)
                {
                    double f = to > from ? old + (double)(i - from) / (to - from) * (k - old) : k == n0 ? k : old;
                    int a = System.Math.Clamp((int)f, old, System.Math.Max(old, k - 1)), b = System.Math.Min(a + 1, k); double t = f - a;
                    p[i] = p0[a] + (p0[b] - p0[a]) * t; v[i] = v0[a] + (v0[b] - v0[a]) * t;
                }
                if (k == n0) return;
                whole[to] = false; from = to + 1; old = k + 1;
            }
        }

        public void RebuildMasses()
        {
            double seg = SegLen;
            Array.Clear(kgL); Array.Clear(kgR);
            for (int i = 0; i < N; i++)
            {
                double slat = !SingleCable && Planks[i] ? SlatKgPerBlock * seg * 0.5 : 0;
                double cable = CableKgPerBlock * seg;
                double halfL = (cable + slat) * 0.5;
                kgL[i] += halfL; kgL[i + 1] += halfL;
                if (!SingleCable)
                {
                    kgR[i] += halfL; kgR[i + 1] += halfL;
                }
            }
            for (int i = 0; i <= N; i++)
            {
                giveL[i] = 1.0 / System.Math.Max(0.25, kgL[i]);
                giveR[i] = 1.0 / System.Math.Max(0.25, kgR[i]);
            }
        }

        public void Wake() { Asleep = false; Rest = 0; }

        /// <summary>Adds an entity's weight and optional step impulse at normalized span position u in [0,1] and lateral v in [-1,1].</summary>
        public void AddRiderLoad(double u, double v, double kg, V3 impulse = default) => AddLoad(u, v, kg, 0, impulse);
        /// <summary>A sled, a load, a cart: it weighs many times what the deck below it does, so the deck does not move without it.</summary>
        internal void AddBodyLoad(double u, double v, double kg, double moves) => AddLoad(u, v, kg, moves, default);
        void AddLoad(double u, double v, double kg, double moves, V3 impulse)
        {
            if (kg <= 0 || State is 3 or 4 or 5) return;
            double f = System.Math.Clamp(u, 0, 1) * N;
            int seg = System.Math.Clamp((int)f, 0, N - 1);
            loads.Add(new RiderLoad { Seg = seg, T = f - seg, V = System.Math.Clamp(v, -1, 1), Kg = kg, Moves = moves, Impulse = impulse });
            Wake();
        }

        /// <summary>Severs one cable at segment index; if both cables are now severed (or VBridge foot-rope cut), transitions to hanging ladder state.</summary>
        public bool SeverCable(bool rightSide, int segIndex)
        {
            int seg = System.Math.Clamp(segIndex, 0, N - 1);
            if (SingleCable)
            {
                if (!IntactL[seg]) return false;
                IntactL[seg] = false;
                TransitionToHanging(seg);
                Wake();
                return true;
            }
            var arr = rightSide ? IntactR : IntactL;
            if (!arr[seg]) return false;
            arr[seg] = false;
            bool anyLeftCut = HasCut(IntactL);
            bool anyRightCut = HasCut(IntactR);
            if (anyLeftCut && anyRightCut)
            {
                TransitionToHanging(seg);
            }
            else if (TornSide(!rightSide)) HangLonger();
            else State = anyLeftCut ? 1 : 2;
            Torn = 0.35;
            Over = 0;
            Wake();
            return true;
        }

        /// <summary>Releases one anchor corner (e.g. anchor block broken or ship left range).</summary>
        public void ReleaseAnchor(int corner)
        {
            switch (corner)
            {
                case 0: PinAL = false; break;
                case 1: PinAR = false; break;
                case 2: PinBL = false; break;
                case 3: PinBR = false; break;
            }
            bool aHeld = PinAL || (!SingleCable && PinAR);
            bool bHeld = PinBL || (!SingleCable && PinBR);
            if (!aHeld && !bHeld) State = 5;
            else if (!bHeld) { State = 3; PinBL = PinBR = false; Rejoin(); }
            else if (!aHeld) { State = 4; PinAL = PinAR = false; Rejoin(); }
            else if (!SingleCable && TornSide(false) && TornSide(true)) HangLonger();
            else if (!PinAL || !PinBL) State = 1;
            else if (!SingleCable && (!PinAR || !PinBR)) State = 2;
            // As after a cut: the jolt while the deck comes down on that side does not count.
            if (State is 1 or 2) { Torn = 0.35; Over = 0; }
            Wake();
        }

        /// <summary>This side holds nothing across the gap any more: its cable is cut, or it has lost a post.</summary>
        bool TornSide(bool right) => right ? !PinAR || !PinBR || HasCut(IntactR) : !PinAL || !PinBL || HasCut(IntactL);

        /// <summary>Torn on both sides, one of them by a lost post. The deck stays with the bank that still holds more of its two cables, and hangs down from there.</summary>
        void HangLonger()
        {
            int Until(bool[] whole, bool fromA) { int n = 0; while (n < N && whole[fromA ? n : N - 1 - n]) n++; return n; }
            int a = (PinAL ? Until(IntactL, true) : 0) + (PinAR ? Until(IntactR, true) : 0), b = (PinBL ? Until(IntactL, false) : 0) + (PinBR ? Until(IntactR, false) : 0);
            if (a >= b) { State = 3; PinBL = PinBR = false; } else { State = 4; PinAL = PinAR = false; }
            Rejoin(); Torn = 0.35; Over = 0;
        }

        void TransitionToHanging(int cutSeg)
        {
            // Hang the longer intact side from its cliff anchor so it swings down as a climbable ladder.
            bool hangFromA = cutSeg >= N / 2;
            if (hangFromA && (PinAL || (!SingleCable && PinAR)))
            {
                State = 3;
                PinBL = PinBR = false;
                Rejoin();
            }
            else if (PinBL || (!SingleCable && PinBR))
            {
                State = 4;
                PinAL = PinAR = false;
                Rejoin();
            }
            else State = 5;
        }

        /// <summary>
        /// A bridge that hangs from one bank is whole again. Where it was cut the ends can be blocks apart by now. They are drawn together at a walking pace: joined at once they would snap together
        /// and throw the whole deck onto its own bank.
        /// </summary>
        void Rejoin()
        {
            for (int i = 0; i < N; i++)
            {
                if (!IntactL[i]) { IntactL[i] = true; openL[i] = System.Math.Max(0, (L[i + 1] - L[i]).Length - SegLen); }
                if (!IntactR[i]) { IntactR[i] = true; openR[i] = SingleCable ? 0 : System.Math.Max(0, (R[i + 1] - R[i]).Length - SegLen); }
                open |= openL[i] > 0 || openR[i] > 0;
            }
        }
        /// <summary>
        /// A whole cable in the place of the torn one, between the two knots of that side. It comes up as loose as the torn one hung, and is hauled in at a walking pace until the deck is level: nobody on it is thrown off.
        /// Only for a bridge with one side torn or off its post.
        /// </summary>
        public bool Mend(bool rightSide)
        {
            if (!CanMend(rightSide)) return false;
            var (p, v, whole, gaps) = rightSide ? (R, VR, IntactR, openR) : (L, VL, IntactL, openL);
            if (rightSide) (PinAR, PinBR, p[0], p[N], v[0], v[N]) = (true, true, AtAR, AtBR, VelAR, VelBR); else (PinAL, PinBL, p[0], p[N], v[0], v[N]) = (true, true, AtAL, AtBL, VelAL, VelBL);
            for (int i = 0; i < N; i++) { whole[i] = true; gaps[i] = System.Math.Max(0, (p[i + 1] - p[i]).Length - SegLen); open |= gaps[i] > 0; }
            State = 0; Hoist(0); Torn = 0.35; Over = 0; UpdateBounds(); Wake(); return true;
        }

        /// <summary>Only this side is torn. The state names one side, also when the other one is cut or off its post as well.</summary>
        public bool CanMend(bool rightSide) => !SingleCable && State == (rightSide ? 2 : 1) && (rightSide ? PinAL && PinBL && !HasCut(IntactL) : PinAR && PinBR && !HasCut(IntactR));

        /// <summary>The same for a bridge that was saved while its ends were still being drawn together.</summary>
        public void Reopen(double share = 1)
        {
            for (int i = 0; i < N; i++)
            {
                double far = SegLen * (1 + share * Stretch); if (IntactL[i] && (L[i + 1] - L[i]).Length > far) openL[i] = (L[i + 1] - L[i]).Length - SegLen; if (!SingleCable && IntactR[i] && (R[i + 1] - R[i]).Length > far) openR[i] = (R[i + 1] - R[i]).Length - SegLen;
                open |= openL[i] > 0 || openR[i] > 0;
            }
            // What is further off than a load stretches it was still being taken up when the world was saved. Only under the heaviest load has one hanger more than a quarter of what the cables bear, and then the deck gives a few hundredths for a moment.
            Hoist(.25 * Stretch / .45);
        }
        double[] openL, openR; bool open;

        /// <summary>
        /// Under a main cable the deck of a torn bridge hangs from nothing but its own ropes, blocks too low. The hangers take it up again at the pace at which the cable is hauled in. All at once they would throw it into the air.
        /// </summary>
        void Hoist(double spare)
        {
            if (!HasTowers || State != 0) return;
            for (int i = 0; i <= N; i++)
            {
                double l = (OverheadL[i] - L[i]).Length - HangerRestL[i], r = (OverheadR[i] - R[i]).Length - HangerRestR[i];
                lateL[i] = l > spare ? l : 0; lateR[i] = r > spare ? r : 0; open |= lateL[i] > 0 || lateR[i] > 0;
            }
        }
        /// <summary>By how much each hanger is still too long.</summary>
        double[] lateL, lateR;
        /// <summary>How fast cut ends are drawn together, in blocks a second.</summary>
        const double Draws = 1.5;
        /// <summary>For how long that has been going on, in seconds.</summary>
        double drawn;

        static bool HasCut(bool[] intact)
        {
            for (int i = 0; i < intact.Length; i++) if (!intact[i]) return true;
            return false;
        }

        // ------------------------------------------------------------ Solid world collision (for dangling bridges against cliff walls)

        void RefreshWalls(Action<V3, V3, List<RopeWall>> solids, double dt)
        {
            if (solids == null) { nx = 0; return; }
            if ((wallAge += dt) < 0.45 && nx > 0 && Min.X >= ox + 0.3 && Min.Y >= oy + 0.3 && Min.Z >= oz + 0.3 && Max.X <= ox + nx - 0.3 && Max.Y <= oy + ny - 0.3 && Max.Z <= oz + nz - 0.3) return;
            wallAge = 0;
            (ox, oy, oz) = ((int)System.Math.Floor(Min.X - 1), (int)System.Math.Floor(Min.Y - 1), (int)System.Math.Floor(Min.Z - 1));
            (nx, ny, nz) = ((int)System.Math.Floor(Max.X + 1) - ox + 1, (int)System.Math.Floor(Max.Y + 1) - oy + 1, (int)System.Math.Floor(Max.Z + 1) - oz + 1);
            if ((long)nx * ny * nz > 40000) { nx = 0; return; }
            walls.Clear();
            solids(new V3(ox, oy, oz), new V3(ox + nx - 0.01, oy + ny - 0.01, oz + nz - 0.01), walls);
            // The posts it was tied to stand between its cables. A loose end would hook behind one, with the cable running right through it.
            // Whatever stands free right at a knot counts as such a post, whoever built it. Rock, and a block with others beside it, stays a wall.
            walls.RemoveAll(w => (w.Shut & 0b110011) == 0 && (Holds(w, AtAL) || Holds(w, AtAR) || Holds(w, (AtAL + AtAR) * .5) || Holds(w, AtBL) || Holds(w, AtBR) || Holds(w, (AtBL + AtBR) * .5)));
            int total = nx * ny * nz;
            if (first == null || first.Length < total) first = new int[total];
            Array.Fill(first, -1, 0, total);
            entries = 0;
            for (int i = 0; i < walls.Count; i++)
            {
                var w = walls[i];
                int C(double v, int o, int c) => System.Math.Clamp((int)System.Math.Floor(v) - o, 0, c - 1);
                for (int x = C(w.Min.X - Thick, ox, nx); x <= C(w.Max.X + Thick, ox, nx); x++)
                    for (int y = C(w.Min.Y - Thick, oy, ny); y <= C(w.Max.Y + Thick, oy, ny); y++)
                        for (int z = C(w.Min.Z - Thick, oz, nz); z <= C(w.Max.Z + Thick, oz, nz); z++)
                        {
                            if (entries == next.Length) { Array.Resize(ref next, System.Math.Max(64, entries * 2)); Array.Resize(ref box, next.Length); }
                            int cell = (y * nz + z) * nx + x;
                            box[entries] = i; next[entries] = first[cell]; first[cell] = entries++;
                        }
            }
        }

        static bool Holds(RopeWall w, V3 p) => p.X > w.Min.X - .1 && p.X < w.Max.X + .1 && p.Y > w.Min.Y - .1 && p.Y < w.Max.Y + .3 && p.Z > w.Min.Z - .1 && p.Z < w.Max.Z + .1;
        double Drawn(double[] lam, int i) => i == 0 || i == N ? 0 : 2 * System.Math.Min(lam[i - 1], lam[i]);

        /// <param name="goes">How far it would go in this step by its own weight, the wind and its speed.</param>
        /// <param name="drawn">How far the cable can draw it into an edge that it runs over, by the smaller of the pulls on both sides.</param>
        void PushOutOfWalls(ref V3 p, ref V3 prev, V3 goes, double drawn)
        {
            if (nx <= 0) return;
            int x = (int)System.Math.Floor(p.X) - ox, y = (int)System.Math.Floor(p.Y) - oy, z = (int)System.Math.Floor(p.Z) - oz;
            if (x < 0 || y < 0 || z < 0 || x >= nx || y >= ny || z >= nz) return;
            for (int e = first[(y * nz + z) * nx + x]; e >= 0; e = next[e])
            {
                var w = walls[box[e]];
                if (p.X <= w.Min.X - Thick || p.X >= w.Max.X + Thick || p.Y <= w.Min.Y - Thick || p.Y >= w.Max.Y + Thick || p.Z <= w.Min.Z - Thick || p.Z >= w.Max.Z + Thick) continue;
                double least = double.MaxValue; int side = -1;
                for (int s = 0; s < 6; s++)
                {
                    if ((w.Shut >> s & 1) != 0) continue;
                    int a = s >> 1;
                    double deep = (s & 1) == 0 ? p[a] - w.Min[a] + Thick : w.Max[a] + Thick - p[a];
                    if (deep < least) (least, side) = (deep, s);
                }
                if (side < 0) { least = w.Max.Y + Thick - p.Y; side = 3; }
                int axis = side >> 1;
                bool deepIn = least > Thick * 2;
                if (deepIn) least = 0.03;
                double push = (side & 1) == 0 ? -least : least;
                p[axis] += push;
                // Deep in the ground it comes out slowly and stays out: what speed it had into the ground is gone.
                if (deepIn) prev[axis] = p[axis];
                // Surface friction. A loose end that is hauled down over an edge is not pressed on by that pull: past the end nothing holds against it, so only its own weight rubs. Else one corner behind the edge would hold the whole deck.
                V3 slid = p - prev; slid[axis] = 0;
                double far = slid.Length, damp = 0.45 * System.Math.Min(least, System.Math.Max(0, (side & 1) == 0 ? goes[axis] : -goes[axis]) + drawn);
                if (far > 1e-9) p -= far <= damp ? slid : slid * (damp / far);
            }
        }

        // ------------------------------------------------------------ Physics Step

        /// <summary>No step this time: what stands on it now is asked again in the next one. Else it would pile up while nobody looks, and press all at once.</summary>
        internal void Skip() { loads.Clear(); Array.Clear(VL); Array.Clear(VR); }          // it stands still, and whoever stands on it does not go along with its last speed

        /// <summary>Advances the span by dt seconds. Returns true if an overload cable snap occurred this step.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        public bool Step(double dt, V3 wind, double airDensity = 1.225, Action<V3, V3, List<RopeWall>> solids = null)
        {
            if (Asleep && loads.Count == 0) return false;
            if (HasTowers && State == 0 && Moved()) Hang();
            // From the first cut on: what hangs loose lies on the bank or against the rock. If it sank into it, it would hold the whole deck there after the second cut.
            if (solids != null && (State != 0 || open)) RefreshWalls(solids, dt);

            double h = dt / Parts, hh = h * h;
            double seg = SegLen;
            double firm = Breaks / Stretch;
            double cableSoft = seg / firm;
            double crossSoft = Width / (firm * 2.5);
            double diagSoft = System.Math.Sqrt(seg * seg + Width * Width) / (firm * 0.12);
            double hangerSoft = 1.0 / (firm * 0.45);
            double gravity = Air.Gravity;

            Array.Clear(Pull);
            Array.Clear(LoadL);
            Array.Clear(LoadR);

            // Distribute queued rider weights & impulses per node (zero heap allocations)
            Array.Clear(extraForceL);
            if (!SingleCable) Array.Clear(extraForceR);
            bool heavy = false;
            for (int m = 0; m < loads.Count; m++)
            {
                var ld = loads[m]; if (ld.Moves > 0 && !heavy) { heavy = true; Array.Clear(moreL); Array.Clear(moreR); }
                int i = ld.Seg;
                double w1 = 1 - ld.T, w2 = ld.T;
                V3 f = new V3(0, -ld.Kg * gravity, 0) + ld.Impulse * (1.0 / dt);
                if (ld.Moves > 0) { double right = SingleCable ? 0 : (ld.V + 1) * .5; moreL[i] += ld.Moves * w1 * (1 - right); moreL[i + 1] += ld.Moves * w2 * (1 - right); moreR[i] += ld.Moves * w1 * right; moreR[i + 1] += ld.Moves * w2 * right; }
                if (SingleCable)
                {
                    extraForceL[i] += f * w1;
                    extraForceL[i + 1] += f * w2;
                }
                else
                {
                    double rightFrac = (ld.V + 1) * 0.5;
                    double leftFrac = 1 - rightFrac;
                    extraForceL[i] += f * (w1 * leftFrac);
                    extraForceL[i + 1] += f * (w2 * leftFrac);
                    extraForceR[i] += f * (w1 * rightFrac);
                    extraForceR[i + 1] += f * (w2 * rightFrac);
                }
            }
            bool hadRiders = loads.Count > 0;
            loads.Clear();

            // Wind force per node (gentle realistic lateral sway proportional to planked area)
            double windSpeed = wind.Length;
            V3 windNodeForce = windSpeed > 0.1 ? wind * (0.28 * airDensity * windSpeed * seg * (SingleCable ? 0.12 : 0.28)) : default;

            // Precompute effective inverse masses (0 for pinned anchors)
            for (int i = 0; i <= N; i++)
            {
                wEffL[i] = (i == 0 && PinAL) || (i == N && PinBL) ? 0 : giveL[i];
                if (!SingleCable) wEffR[i] = (i == 0 && PinAR) || (i == N && PinBR) ? 0 : giveR[i];
            }
            if (heavy)
            {
                for (int i = 0; i <= N; i++)
                {
                    if (wEffL[i] > 0) wEffL[i] = 1 / (1 / wEffL[i] + moreL[i]);
                    if (!SingleCable && wEffR[i] > 0) wEffR[i] = 1 / (1 / wEffR[i] + moreR[i]);
                }
            }
            // While a new cable is hauled in, the deck still hangs askew. Held square at once it would snap up.
            bool allowShear = !SingleCable && State == 0 && !open;
            if (allowShear && Askew()) Brace();
            bool useTowers = HasTowers && State == 0;
            if (useTowers)
            {
                Array.Clear(hangL);
                if (!SingleCable) Array.Clear(hangR);
            }

            for (int part = 0; part < Parts; part++)
            {
                double tNext = h * (part + 1);
                if (open)
                {
                    // It starts gently. From nothing to a walking pace in one step is a jerk that can break a long rope.
                    drawn += h; double by = Draws * System.Math.Min(1, drawn * 2) * h; open = false;
                    for (int i = 0; i < N; i++) { openL[i] = System.Math.Max(0, openL[i] - by); openR[i] = System.Math.Max(0, openR[i] - by); open |= openL[i] > 0 || openR[i] > 0; }
                    for (int i = 0; i <= N; i++) { lateL[i] = System.Math.Max(0, lateL[i] - by); lateR[i] = System.Math.Max(0, lateR[i] - by); open |= lateL[i] > 0 || lateR[i] > 0; }
                }
                else drawn = 0;
                Array.Clear(lamL);
                if (!SingleCable) { Array.Clear(lamR); Array.Clear(lamCross); }
                if (allowShear) { Array.Clear(lamDiag1); Array.Clear(lamDiag2); }
                if (useTowers) { Array.Clear(lamHangL); Array.Clear(lamHangR); }

                // 1. Predict positions
                for (int i = 0; i <= N; i++)
                {
                    prevL[i] = L[i];
                    if (wEffL[i] == 0)
                    {
                        if (i == 0) { L[0] = AtAL + VelAL * tNext; VL[0] = VelAL; Pull[0] += new V3(0, -kgL[0] * gravity, 0); }
                        else { L[N] = AtBL + VelBL * tNext; VL[N] = VelBL; Pull[2] += new V3(0, -kgL[N] * gravity, 0); }
                    }
                    else
                    {
                        V3 f = new V3(0, -kgL[i] * gravity, 0) + extraForceL[i] + windNodeForce;
                        VL[i] += f * (wEffL[i] * h);
                        L[i] += VL[i] * h;
                    }

                    if (!SingleCable)
                    {
                        prevR[i] = R[i];
                        if (wEffR[i] == 0)
                        {
                            if (i == 0) { R[0] = AtAR + VelAR * tNext; VR[0] = VelAR; Pull[1] += new V3(0, -kgR[0] * gravity, 0); }
                            else { R[N] = AtBR + VelBR * tNext; VR[N] = VelBR; Pull[3] += new V3(0, -kgR[N] * gravity, 0); }
                        }
                        else
                        {
                            V3 f = new V3(0, -kgR[i] * gravity, 0) + extraForceR[i] + windNodeForce;
                            VR[i] += f * (wEffR[i] * h);
                            R[i] += VR[i] * h;
                        }
                    }
                    else R[i] = L[i];
                }

                // 2. Symmetric XPBD distance sweeps (fast convergence even on stiff steel chains!)
                for (int sw = 0; sw < Sweeps; sw++)
                {
                    bool rev = (sw & 1) == 1;
                    for (int step = 0; step < N; step++)
                    {
                        int i = rev ? N - 1 - step : step;
                        if (IntactL[i])
                            SolveRopeLink(ref L[i], ref L[i + 1], wEffL[i], wEffL[i + 1], seg + openL[i], cableSoft, hh, ref lamL[i]);
                        if (!SingleCable && IntactR[i])
                            SolveRopeLink(ref R[i], ref R[i + 1], wEffR[i], wEffR[i + 1], seg + openR[i], cableSoft, hh, ref lamR[i]);
                    }

                    // Suspension bridge overhead vertical hangers (tension-only: hold deck up to flatter grade)
                    if (useTowers)
                    {
                        for (int i = 1; i < N; i++)
                        {
                            SolveFixedTension(ref L[i], OverheadL[i], wEffL[i], HangerRestL[i] + lateL[i], hangerSoft, hh, ref lamHangL[i]);
                            if (!SingleCable)
                                SolveFixedTension(ref R[i], OverheadR[i], wEffR[i], HangerRestR[i] + lateR[i], hangerSoft, hh, ref lamHangR[i]);
                        }
                    }

                    // Cross-slat width & anti-shear bracing on final sweep of each substep (cuts cost by >2x!)
                    if (sw == Sweeps - 1 && !SingleCable)
                    {
                        for (int i = 0; i <= N; i++)
                        {
                            bool slatHere = (i < N && Planks[i]) || (i > 0 && Planks[i - 1]);
                            if (!slatHere && i != 0 && i != N) continue;
                            SolveBilateral(ref L[i], ref R[i], wEffL[i], wEffR[i], allowShear ? across[i] : Width, crossSoft, hh, ref lamCross[i]);
                        }
                        if (allowShear)
                        {
                            for (int i = 0; i < N; i++)
                            {
                                if (!Planks[i] || !IntactL[i] || !IntactR[i]) continue;
                                SolveBilateral(ref L[i], ref R[i + 1], wEffL[i], wEffR[i + 1], braceL[i], diagSoft, hh, ref lamDiag1[i]);
                                SolveBilateral(ref R[i], ref L[i + 1], wEffR[i], wEffL[i + 1], braceR[i], diagSoft, hh, ref lamDiag2[i]);
                            }
                        }
                    }
                }

                // 3. Cliff / ground solid contact when dangling
                if (nx > 0 && (State != 0 || open))
                {
                    for (int i = 0; i <= N; i++)
                    {
                        if (wEffL[i] > 0) PushOutOfWalls(ref L[i], ref prevL[i], VL[i] * h, Drawn(lamL, i) * wEffL[i]);
                        if (!SingleCable && wEffR[i] > 0) PushOutOfWalls(ref R[i], ref prevR[i], VR[i] * h, Drawn(lamR, i) * wEffR[i]);
                    }
                }

                // 4. Derive velocities, accumulate segment tensions & anchor pulls
                double invH = 1.0 / h, invHH = 1.0 / hh;
                double drag = System.Math.Max(0, 1.0 - 0.85 * h);
                for (int i = 0; i <= N; i++)
                {
                    if (wEffL[i] > 0) VL[i] = (L[i] - prevL[i]) * (invH * drag);
                    if (!SingleCable && wEffR[i] > 0) VR[i] = (R[i] - prevR[i]) * (invH * drag);
                    else if (SingleCable) { R[i] = L[i]; VR[i] = VL[i]; }
                }

                // Internal cable damping (kills high-frequency jitter while keeping natural slow bridge sway!)
                double damp = System.Math.Min(0.45, Rubs * h);
                for (int i = 0; i < N; i++)
                {
                    if (IntactL[i])
                    {
                        double tN = lamL[i] * invHH;
                        LoadL[i] += tN;
                        double wa = wEffL[i], wb = wEffL[i + 1];
                        if (wa + wb > 0)
                        {
                            V3 dv = (VL[i + 1] - VL[i]) * (damp / (wa + wb));
                            if (wa > 0) VL[i] += dv * wa;
                            if (wb > 0) VL[i + 1] -= dv * wb;
                        }
                        if (i == 0 && PinAL) { var d = L[1] - L[0]; double dl = d.Length; if (dl > 1e-9) Pull[0] += d * (tN / dl); }
                        if (i == N - 1 && PinBL) { var d = L[N - 1] - L[N]; double dl = d.Length; if (dl > 1e-9) Pull[2] += d * (tN / dl); }
                    }
                    if (!SingleCable && IntactR[i])
                    {
                        double tN = lamR[i] * invHH;
                        LoadR[i] += tN;
                        double wa = wEffR[i], wb = wEffR[i + 1];
                        if (wa + wb > 0)
                        {
                            V3 dv = (VR[i + 1] - VR[i]) * (damp / (wa + wb));
                            if (wa > 0) VR[i] += dv * wa;
                            if (wb > 0) VR[i + 1] -= dv * wb;
                        }
                        if (i == 0 && PinAR) { var d = R[1] - R[0]; double dl = d.Length; if (dl > 1e-9) Pull[1] += d * (tN / dl); }
                        if (i == N - 1 && PinBR) { var d = R[N - 1] - R[N]; double dl = d.Length; if (dl > 1e-9) Pull[3] += d * (tN / dl); }
                    }
                }
                if (useTowers)
                {
                    for (int i = 1; i < N; i++)
                    {
                        hangL[i] += lamHangL[i] * invHH;
                        if (!SingleCable) hangR[i] += lamHangR[i] * invHH;
                    }
                }
            }

            // Average tensions & anchor pulls over substeps
            double invParts = 1.0 / Parts;
            for (int k = 0; k < 4; k++) Pull[k] *= invParts;
            for (int i = 0; i < N; i++)
            {
                LoadL[i] *= invParts;
                if (!SingleCable) LoadR[i] *= invParts;
            }
            // Fold overhead parabolic suspension cable & hanger tensions into LoadL/LoadR so Strain/Breaks reflect real main-cable load.
            if (useTowers)
            {
                FoldOverheadTension(hangL, LoadL, towerSpanL, overSagL, towerSlopeL, invParts, 0);
                if (!SingleCable)
                    FoldOverheadTension(hangR, LoadR, towerSpanR, overSagR, towerSlopeR, invParts, 1);
            }
            double maxLoad = 0;
            int worstSeg = 0;
            bool worstRight = false;
            for (int i = 0; i < N; i++)
            {
                if (IntactL[i] && LoadL[i] > maxLoad) { maxLoad = LoadL[i]; worstSeg = i; worstRight = false; }
                if (!SingleCable && IntactR[i] && LoadR[i] > maxLoad) { maxLoad = LoadR[i]; worstSeg = i; worstRight = true; }
            }
            Tension = maxLoad;
            Strain = maxLoad / Breaks;
            WorstSeg = worstSeg;
            WorstRight = worstRight;

            UpdateBounds();

            // Overload check (matches RopeYard: 0.1 s sustained over Breaks, or 1.6x jerk)
            bool snapped = false;
            if (Torn > 0) { Torn -= dt; Over = 0; }
            else if (State is 0 or 1 or 2)
            {
                Over = maxLoad > Breaks ? Over + dt : 0;
                if (Over >= 0.10 || maxLoad >= Breaks * 1.6)
                {
                    snapped = SeverCable(worstRight, worstSeg);
                }
            }

            // Sleep check (0.00 ms/tick when still!)
            double maxV2 = 0;
            for (int i = 0; i <= N; i++)
            {
                maxV2 = System.Math.Max(maxV2, VL[i].Dot(VL[i]));
                if (!SingleCable) maxV2 = System.Math.Max(maxV2, VR[i].Dot(VR[i]));
            }
            bool anchorsStill = VelAL.Dot(VelAL) + VelAR.Dot(VelAR) + VelBL.Dot(VelBL) + VelBR.Dot(VelBR) < 1e-6;
            if (!hadRiders && !open && anchorsStill && maxV2 < 0.0009 && windSpeed < 1.5 && Strain < 0.85)
            {
                Rest += dt;
                if (Rest >= 1.2)
                {
                    Asleep = true;
                    Array.Clear(VL); Array.Clear(VR);
                }
            }
            else Rest = 0;

            return snapped;
        }

        void FoldOverheadTension(double[] hang, double[] load, double spanLen, double sag, double slope, double invParts, int side)
        {
            if (spanLen < 0.5 || sag < 0.1) return;
            double vA = 0, mMid = 0;
            for (int i = 1; i < N; i++)
            {
                double f = hang[i] * invParts;
                if (f <= 0) continue;
                double s = (double)i / N;
                vA += f * (1.0 - s);
                double arm = s <= 0.5 ? s : 1.0 - s;
                mMid += f * (0.5 * spanLen * arm);
            }
            double H = mMid / System.Math.Max(0.25, sag), all = 0; for (int i = 1; i < N; i++) all += System.Math.Max(0, hang[i] * invParts);
            var over = side == 0 ? OverheadL : OverheadR; var along = over[N] - over[0]; double run = System.Math.Max(.01, System.Math.Sqrt(along.X * along.X + along.Z * along.Z)), hx = H * along.X / run, hz = H * along.Z / run;
            TopPull[side] = new V3(hx, -(vA - H * slope), hz); TopPull[side + 2] = new V3(-hx, -(all - vA + H * slope), -hz);
            double cumF = 0;
            for (int i = 0; i < N; i++)
            {
                if (i > 0) cumF += hang[i] * invParts;
                double vSeg = (vA - H * slope) - cumF;
                double tOver = System.Math.Sqrt(H * H + vSeg * vSeg);
                double tHang = System.Math.Max(i > 0 ? hang[i] * invParts : 0, i + 1 < N ? hang[i + 1] * invParts : 0);
                double peak = System.Math.Max(tOver, tHang);
                if (peak > load[i]) load[i] = peak;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining | System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        static void SolveRopeLink(ref V3 a, ref V3 b, double wa, double wb, double rest, double soft, double hh, ref double lambda)
        {
            double wSum = wa + wb;
            if (wSum <= 0) return;
            V3 d = b - a;
            double far = d.Length;
            double over = far - rest;
            if (over <= 0 || far < 1e-9) return;
            double alpha = soft / hh;
            double dl = (over - alpha * lambda) / (wSum + alpha);
            if (lambda + dl < 0) dl = -lambda;
            lambda += dl;
            V3 corr = d * (dl / far);
            if (wa > 0) a += corr * wa;
            if (wb > 0) b -= corr * wb;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining | System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        static void SolveBilateral(ref V3 a, ref V3 b, double wa, double wb, double rest, double soft, double hh, ref double lambda)
        {
            double wSum = wa + wb;
            if (wSum <= 0) return;
            V3 d = b - a;
            double far = d.Length;
            if (far < 1e-9) return;
            double c = far - rest;
            double alpha = soft / hh;
            double dl = (c - alpha * lambda) / (wSum + alpha);
            lambda += dl;
            V3 corr = d * (dl / far);
            if (wa > 0) a += corr * wa;
            if (wb > 0) b -= corr * wb;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining | System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        static void SolveFixedTension(ref V3 node, V3 anchor, double wNode, double rest, double soft, double hh, ref double lambda)
        {
            if (wNode <= 0) return;
            V3 d = anchor - node;
            double far = d.Length;
            double over = far - rest;
            if (over <= 0 || far < 1e-9) return;
            double alpha = soft / hh;
            double dl = (over - alpha * lambda) / (wNode + alpha);
            if (lambda + dl < 0) dl = -lambda;
            lambda += dl;
            node += d * (dl * wNode / far);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        public void UpdateBounds()
        {
            V3 lo = L[0], hi = L[0];
            for (int i = 0; i <= N; i++)
            {
                V3 p = L[i];
                if (p.X < lo.X) lo.X = p.X; if (p.Y < lo.Y) lo.Y = p.Y; if (p.Z < lo.Z) lo.Z = p.Z;
                if (p.X > hi.X) hi.X = p.X; if (p.Y > hi.Y) hi.Y = p.Y; if (p.Z > hi.Z) hi.Z = p.Z;
                if (!SingleCable)
                {
                    V3 q = R[i];
                    if (q.X < lo.X) lo.X = q.X; if (q.Y < lo.Y) lo.Y = q.Y; if (q.Z < lo.Z) lo.Z = q.Z;
                    if (q.X > hi.X) hi.X = q.X; if (q.Y > hi.Y) hi.Y = q.Y; if (q.Z > hi.Z) hi.Z = q.Z;
                }
            }
            Min = lo; Max = hi;
        }

        // ------------------------------------------------------------ Surface Queries & Collision

        /// <summary>Projects a world XZ point onto the walkable span ribbon. Returns false if outside the span, on a missing slat gap, or if the bridge is hanging/collapsed.</summary>
        public bool QueryFoot(double wx, double wy, double wz, double entityHalfW, out int segIndex, out double u, out double v, out V3 surfacePos, out V3 normal, out V3 vel, out bool gap)
        {
            segIndex = -1; u = 0; v = 0; surfacePos = default; normal = new V3(0, 1, 0); vel = default; gap = false;
            if (State is 3 or 4 or 5) return false;
            double pad = Width * 0.6 + entityHalfW + 0.5;
            if (wx < Min.X - pad || wx > Max.X + pad || wz < Min.Z - pad || wz > Max.Z + pad || wy < Min.Y - 2.5 || wy > Max.Y + 3.0) return false;

            double halfW = SingleCable ? System.Math.Max(0.28, Width * 0.5) : Width * 0.5;
            double bestDist2 = double.MaxValue;
            int bestSeg = -1;
            double bestT = 0, bestV = 0;

            for (int i = 0; i < N; i++)
            {
                V3 c0 = SingleCable ? L[i] : (L[i] + R[i]) * 0.5;
                V3 c1 = SingleCable ? L[i + 1] : (L[i + 1] + R[i + 1]) * 0.5;
                double dx = c1.X - c0.X, dz = c1.Z - c0.Z;
                double len2 = dx * dx + dz * dz;
                if (len2 < 1e-8) continue;
                double t = System.Math.Clamp(((wx - c0.X) * dx + (wz - c0.Z) * dz) / len2, 0, 1);
                double cx = c0.X + dx * t, cy = c0.Y + (c1.Y - c0.Y) * t, cz = c0.Z + dz * t;
                double ox = wx - cx, oz = wz - cz;
                double flatDist2 = ox * ox + oz * oz;
                double dy = wy - cy;
                if (dy < -1.2 || dy > 2.2) continue;

                // Measure lateral offset along right vector
                double lat;
                if (SingleCable)
                {
                    double len = System.Math.Sqrt(len2);
                    lat = (ox * (-dz) + oz * dx) / len;
                }
                else
                {
                    V3 pL = L[i] + (L[i + 1] - L[i]) * t;
                    V3 pR = R[i] + (R[i + 1] - R[i]) * t;
                    V3 across = pR - pL;
                    double aFlat = System.Math.Sqrt(across.X * across.X + across.Z * across.Z);
                    lat = aFlat > 1e-6 ? (ox * across.X + oz * across.Z) / aFlat : 0;
                }
                if (System.Math.Abs(lat) > halfW + entityHalfW * 0.7) continue;
                double score = flatDist2 + dy * dy * 0.25;
                if (score < bestDist2) { bestDist2 = score; bestSeg = i; bestT = t; bestV = System.Math.Clamp(lat / halfW, -1, 1); }
            }

            if (bestSeg < 0) return false;
            // Past its ends the deck reaches as far as past its sides: to whoever has a foot on it. Else it would stand in the way of everybody near it who wants to step up onto something lower.
            // Only its last piece is asked, and only once it is known to be the nearest: where a post is gone the end hangs askew, and its edge says nothing about the rest of the deck. On a piece as askew as
            // that the nearest may also be the wrong one of two.
            if (bestSeg == 0 && Beyond(0, 1, wx, wz) > entityHalfW * 0.7 && !On(0, wx, wz) && !On(1, wx, wz) || bestSeg == N - 1 && Beyond(N, N - 1, wx, wz) > entityHalfW * 0.7 && !On(N - 1, wx, wz) && !On(N - 2, wx, wz)) return false;
            segIndex = bestSeg;
            u = (bestSeg + bestT) / N;
            v = bestV;

            if (!SingleCable && !Planks[bestSeg]) { gap = true; return false; }

            Sample(bestSeg, bestT, bestV, out surfacePos, out normal, out vel);
            return true;
        }

        /// <summary>Is this place, seen from above, between the four corners of this piece of deck? However it is twisted.</summary>
        bool On(int i, double wx, double wz)
        {
            if (SingleCable || i < 0 || i >= N) return false; V3 a = L[i], b = R[i], c = R[i + 1], d = L[i + 1];
            return In(a, b, c) || In(a, c, d) || In(a, b, d) || In(b, c, d);
            bool In(V3 p, V3 q, V3 r) { double u = Side(p, q), v = Side(q, r), w = Side(r, p); return u >= 0 && v >= 0 && w >= 0 || u <= 0 && v <= 0 && w <= 0; }
            double Side(V3 p, V3 q) => (q.X - p.X) * (wz - p.Z) - (q.Z - p.Z) * (wx - p.X);
        }

        /// <summary>How far a place lies beyond an end of the deck, straight out from its last edge. That edge need not be square to the bridge, but where it lies almost along it, the way of the bridge counts. Less than nothing is on the deck.</summary>
        double Beyond(int end, int inner, double wx, double wz)
        {
            double outX = L[end].X - L[inner].X, outZ = L[end].Z - L[inner].Z, ax = outX, az = outZ;
            if (!SingleCable) { outX += R[end].X - R[inner].X; outZ += R[end].Z - R[inner].Z; ax = R[end].Z - L[end].Z; az = L[end].X - R[end].X; double cross = ax * outX + az * outZ; if (cross * cross < .1 * (ax * ax + az * az) * (outX * outX + outZ * outZ) || ax * ax + az * az < 1e-6) (ax, az) = (outX, outZ); }
            double far = System.Math.Sqrt(ax * ax + az * az); if (far < 1e-6) return 0; if (ax * outX + az * outZ < 0) far = -far;
            return ((wx - L[end].X) * ax + (wz - L[end].Z) * az) / far;
        }

        public void Sample(int seg, double t, double v, out V3 pos, out V3 normal, out V3 vel)
        {
            seg = System.Math.Clamp(seg, 0, N - 1);
            t = System.Math.Clamp(t, 0, 1);
            v = System.Math.Clamp(v, -1, 1);
            if (SingleCable)
            {
                pos = L[seg] + (L[seg + 1] - L[seg]) * t + new V3(0, SlatThick, 0);
                vel = VL[seg] + (VL[seg + 1] - VL[seg]) * t;
                V3 fwd = L[seg + 1] - L[seg];
                V3 side = new V3(-fwd.Z, 0, fwd.X);
                normal = side.Cross(fwd);
                double nl = normal.Length;
                normal = nl > 1e-6 ? normal * (1.0 / nl) : new V3(0, 1, 0);
                if (normal.Y < 0) normal *= -1;
                return;
            }
            V3 pL = L[seg] + (L[seg + 1] - L[seg]) * t;
            V3 pR = R[seg] + (R[seg + 1] - R[seg]) * t;
            V3 vL = VL[seg] + (VL[seg + 1] - VL[seg]) * t;
            V3 vR = VR[seg] + (VR[seg + 1] - VR[seg]) * t;
            double frac = (v + 1) * 0.5;
            pos = pL + (pR - pL) * frac;
            vel = vL + (vR - vL) * frac;

            V3 along = ((L[seg + 1] + R[seg + 1]) - (L[seg] + R[seg])) * 0.5;
            V3 across = pR - pL;
            normal = across.Cross(along);
            double len = normal.Length;
            normal = len > 1e-6 ? normal * (1.0 / len) : new V3(0, 1, 0);
            if (normal.Y < 0) normal *= -1;
            pos += normal * SlatThick;
        }

        public bool SampleSurface(double u, double v, out V3 pos, out V3 normal, out V3 vel)
        {
            double f = System.Math.Clamp(u, 0, 1) * N;
            int seg = System.Math.Clamp((int)f, 0, N - 1);
            Sample(seg, f - seg, v, out pos, out normal, out vel);
            return SingleCable || Planks[seg];
        }

        /// <summary>How far the rail takes somebody back who leans over it, almost half of the way at a time. Only across the deck, never along it: past the end the nearest place on the deck lies behind them, and whoever walked off beside the rail was held there.</summary>
        public (double X, double Z) RailPull(double u, double v, double x, double z)
        {
            SampleSurface(u, v, out var inside, out _, out _); double dx = (inside.X - x) * .45, dz = (inside.Z - z) * .45;
            int s = System.Math.Clamp((int)(System.Math.Clamp(u, 0, 1) * N), 0, N - 1); V3 along = L[s + 1] + R[s + 1] - L[s] - R[s]; double flat = along.X * along.X + along.Z * along.Z; if (flat < 1e-9) return (dx, dz);
            double k = (dx * along.X + dz * along.Z) / flat; return (dx - along.X * k, dz - along.Z * k);
        }

        /// <summary>Ray-ribbon intersection against intact slats (for player aiming with planks, axe, or repair tools).</summary>
        public bool Nearest(V3 eye, V3 look, double reach, out int slatIndex, out double along, out double away)
        {
            slatIndex = -1; along = 0; away = double.MaxValue;
            double dl = look.Length; if (dl < 1e-9) return false;
            V3 d = look * (1.0 / dl);
            for (int i = 0; i < N; i++)
            {
                if (SingleCable)
                {
                    V3 p = L[i], uVec = L[i + 1] - p, w = p - eye;
                    double uu = uVec.Dot(uVec), ud = uVec.Dot(d), uw = uVec.Dot(w), dw = d.Dot(w), den = uu - ud * ud;
                    double s = den > 1e-9 ? System.Math.Clamp((ud * dw - uw) / den, 0, 1) : 0;
                    double t = System.Math.Clamp(dw + s * ud, 0, reach);
                    double gap = (p + uVec * s - (eye + d * t)).Length;
                    if (gap < 0.25 && t < away) { away = t; slatIndex = i; along = (i + s) * SegLen; }
                }
                else
                {
                    V3 a = L[i], b = R[i], c = R[i + 1], e = L[i + 1];
                    double t1 = RayTri(eye, d, a, b, c), t2 = RayTri(eye, d, a, c, e);
                    double best = System.Math.Min(t1, t2);
                    if (best < away && best <= reach)
                    {
                        away = best;
                        slatIndex = i;
                        along = (i + 0.5) * SegLen;
                    }
                }
            }
            return slatIndex >= 0;

            static double RayTri(V3 o, V3 dir, V3 a, V3 b, V3 c)
            {
                V3 x = b - a, y = c - a, p = dir.Cross(y);
                double det = x.Dot(p);
                if (System.Math.Abs(det) < 1e-12) return double.MaxValue;
                V3 q = o - a;
                double u = q.Dot(p) / det; if (u < 0 || u > 1) return double.MaxValue;
                V3 r = q.Cross(x);
                double v = dir.Dot(r) / det; if (v < 0 || u + v > 1) return double.MaxValue;
                double t = y.Dot(r) / det;
                return t > 0 ? t : double.MaxValue;
            }
        }
    }
}
