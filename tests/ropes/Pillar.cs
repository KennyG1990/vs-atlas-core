// What a pillar bears (no game required): run with -- pillar
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using AtlasCore.Physics;
using Vintagestory.API.MathTools;
using Block = Vintagestory.API.Common.Block;
using EnumBlockMaterial = Vintagestory.API.Common.EnumBlockMaterial;
using IBlockAccessor = Vintagestory.API.Common.IBlockAccessor;

static class PillarBench
{
    static int bad;
    static void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }

    static readonly PillarBlock Oak = new(360e3, 25e6, 755, false), Brick = new(70e3, 5e6, 2300, false), Hay = new(.04e6 / 6, .1e6, 110, false), Soil = new(13e3, .2e6, 1500, true), Light = new(70e3, 5e6, 0, false), Steel = new(1.4e6, 100e6, 7800, false), Snow = new(1e3, .05e6, 100, false);

    /// <summary>Ground below zero, and pillars of a block from zero up.</summary>
    static Func<int, int, int, PillarBlock?> World(PillarBlock of, int tall, int wideX = 1, int wideZ = 1, int from = 0) =>
        (x, y, z) => y < 0 ? Soil : y >= from && y < tall && x >= 0 && x < wideX && z >= 0 && z < wideZ ? of : null;
    static PillarPull At(double y, double x, double down, double z = 0, bool stay = false) => new(new V3(.5, y, .5), new V3(x, -down, z), stay);
    static double Used(Pillar p, params PillarPull[] pulls) => p.Used(pulls, out _);

    public static int All()
    {
        bad = 0;
        // The case of the card: 1500 kg on a bridge of 20 blocks, two cables on one pillar of ten blocks pull 12.4 kN to the middle and press down with 9.
        double Card(PillarBlock of) => Used(Pillar.Under(0, 9, 0, World(of, 10)), At(10, 12400, 9000));
        // Earth is a block of a tower where somebody has piled it up, and the ground where it is a hill. It is told by how much of it there is, so nobody has to know who put it there.
        { PillarBlock Earth = new(13e3, .96e6, 1500, false, 1, true), Rock = new(0, 0, 0, true); PillarBlock? Land(int x, int y, int z, Func<int, int> top) => y > top(x) ? null : y < -4 ? Rock : Earth;
          double On(Func<int, int, int, PillarBlock?> world, int y, double height = 0) { var p = Pillar.Under(0, y, 0, world); return Used(p, At(y + 1, 12400, 9000)); }
          double post = On((x, y, z) => y < 0 ? Rock : y < 6 && x == 0 && z == 0 ? Earth : null, 5), air = On((x, y, z) => y == 5 && x == 0 && z == 0 ? Earth : null, 5), four = On((x, y, z) => y < 0 ? Rock : y < 6 && x is 0 or 1 && z is 0 or 1 ? Earth : null, 5), flat = On((x, y, z) => Land(x, y, z, _ => 0), 0), slope = On((x, y, z) => Land(x, y, z, a => -a), 0), edge = On((x, y, z) => Land(x, y, z, a => a > 0 ? -5 : 0), 0);
          double tower = On((x, y, z) => y is > 0 and < 11 && x == 0 && z == 0 ? Oak : Land(x, y, z, _ => 0), 10);
          Check("a post of earth gives way, a hill does not", post > 1 && double.IsInfinity(air) && four > .1 && flat < .2 && slope < .3 && edge < .5 && tower > .25 && tower < .4, $"one post of six {post:0.0}, one block in the air {air:0}, two by two {four:0.00}, flat land {flat:0.00}, a slope {slope:0.00}, the edge of a cliff {edge:0.00}, ten of oak on flat land {tower:0.00}");
          // Somebody digs beside the foot of a tower, and a stay is tied down in the ground there.
          PillarBlock? Yard(int x, int y, int z) => y is > 0 and < 11 && x == 0 && z == 0 ? Oak : Land(x, y, z, _ => 0); var sound = Pillar.Under(0, 10, 0, Yard); var dug = Pillar.Under(0, 10, 0, (x, y, z) => (x, y, z) == (2, 0, 1) ? null : Yard(x, y, z)); var pile = Pillar.Under(0, 5, 0, (x, y, z) => y < 0 ? Rock : y < 6 && x == 0 && z == 0 ? Earth : null); var less = Pillar.Under(0, 10, 0, (x, y, z) => (x, y, z) == (0, 4, 0) ? null : Yard(x, y, z));
          Check("the earth a tower stands on is land, the earth it is made of is not", !sound.Has(3, 0, 0) && !sound.Has(0, 0, 0) && sound.Has(0, 1, 0) && sound.Mark == dug.Mark && sound.Mark != less.Mark && !pile.Has(0, 0, 0) && pile.Has(0, 1, 0) && pile.Has(0, 5, 0), $"in the ground {sound.Has(3, 0, 0)}, its foot {sound.Has(0, 1, 0)}, noticed when somebody digs beside it {sound.Mark != dug.Mark}, a post of earth from its second block on {pile.Has(0, 1, 0)}");
          // The same where the rock lies close under the grass, on flat land and on a slope.
          foreach (var (what, top) in new (string, Func<int, int>)[] { ("flat land", _ => 0), ("a slope", a => -a / 2), ("a steep slope", a => -a) }) foreach (int thick in new[] { 1, 2 })
          {
              PillarBlock? Thin(int x, int y, int z) => y is > 0 and < 11 && x == 0 && z == 0 ? Oak : y > top(x) ? null : y > top(x) - thick ? Earth : Rock; var a = Pillar.Under(0, 10, 0, Thin); var b = Pillar.Under(0, 10, 0, (x, y, z) => (x, y, z) == (2, top(2), 1) ? null : Thin(x, y, z)); var c = Pillar.Under(0, 10, 0, (x, y, z) => (x, y, z) == (0, 4, 0) ? null : Thin(x, y, z));
              Check($"and so is a layer of {thick} over rock, {what}", a.Stands && !a.Has(2, top(2), 0) && !a.Has(0, 0, 0) && a.Has(0, 1, 0) && a.Mark == b.Mark && a.Mark != c.Mark, $"in the ground {a.Has(2, top(2), 0)}, its foot {a.Has(0, 1, 0)}, noticed when somebody digs beside it {a.Mark != b.Mark}");
          }
          // Wherever a tower stands on land that nobody made, it bears what it does on rock: the land is not what gives way.
          foreach (var (what, ground) in new (string, Func<int, int, int, PillarBlock?>)[]
          {
              ("one block of soil in the rock", (x, y, z) => y > 0 ? null : (x, y, z) == (0, 0, 0) ? Earth : Rock), ("a hole of soil in the rock, three deep", (x, y, z) => y > 0 ? null : x == 0 && z == 0 && y > -3 ? Earth : Rock), ("one block higher than the land", (x, y, z) => (x, y, z) == (0, 0, 0) ? Earth : y > -1 ? null : y > -5 ? Earth : Rock), ("one block of soil on rock", (x, y, z) => (x, y, z) == (0, 0, 0) ? Earth : y > -1 ? null : Rock),
              ("a steep slope, one of soil", (x, y, z) => y > -x ? null : y > -x - 1 ? Earth : Rock), ("a steep slope, two of soil", (x, y, z) => y > -x ? null : y > -x - 2 ? Earth : Rock), ("a slope, one of soil", (x, y, z) => y > -(x >> 1) ? null : y > -(x >> 1) - 1 ? Earth : Rock), ("over a cave, one of soil", (x, y, z) => y == 0 ? Earth : null), ("over a cave on a steep slope, one of soil", (x, y, z) => y == -x - z ? Earth : null), ("over a cave, two of soil", (x, y, z) => y is 0 or -1 ? Earth : null),
              ("a spit three wide", (x, y, z) => y > 0 || y > -12 && Math.Abs(z) > 1 ? null : y > -12 ? Earth : Rock), ("the tip of a spit three wide", (x, y, z) => y > 0 || y > -4 && (Math.Abs(z) > 1 || x > 0) ? null : y > -4 ? Earth : Rock), ("the top of a hill", (x, y, z) => y > 0 || Math.Max(Math.Abs(x), Math.Abs(z)) > -y ? null : Earth), ("a ridge", (x, y, z) => y > 0 || Math.Abs(z) > -y ? null : Earth), ("the edge of a cliff", (x, y, z) => y > (x > 0 ? -8 : 0) ? null : y > -12 ? Earth : Rock),
              ("half on a knoll", (x, y, z) => y == 0 && x is 0 or 1 && z is 0 or 1 && y <= 0 ? Earth : y > -1 ? null : y > -5 ? Earth : Rock), ("on the corner of a step", (x, y, z) => y > (x >= 0 && z >= 0 && x < 4 && z < 4 ? 0 : -1) ? null : y > -5 ? Earth : Rock), ("one block over a ruin in the ground", (x, y, z) => (x, y, z) == (0, 0, 0) ? Earth : y > -1 ? null : (x, y, z) == (0, -1, 0) ? Brick : y > -5 ? Earth : Rock),
              ("one block at the edge of rock", (x, y, z) => (x, y, z) == (0, 0, 0) || (x, y, z) == (0, -1, 0) ? Earth : y > -1 || x > 0 && y > -6 ? null : Rock), ("the tip of an overhang two wide", (x, y, z) => y == 0 && x <= 0 && z is 0 or 1 && y == 0 ? Earth : null)
          })
          {
              double more = 0; string of = ""; bool all = true;
              foreach (var (name, block, tall, broad, side, down) in new[] { ("nine of brick", Brick, 9, 1, 8000.0, 9000.0), ("ten of oak", Oak, 10, 1, 16000, 9000), ("twenty of oak, two by two", Oak, 20, 2, 85000, 30000) }) foreach (var (wx, wz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
              {
                  PillarBlock? Stood(Func<int, int, int, PillarBlock?> g, int x, int y, int z) => y > 0 && y <= tall && x <= 0 && x > -broad && z >= 0 && z < broad ? block : g(x, y, z);
                  var here = Pillar.Under(0, tall, 0, (x, y, z) => Stood(ground, x, y, z)); var firm = Pillar.Under(0, tall, 0, (x, y, z) => Stood((_, h, _) => h > 0 ? null : Rock, x, y, z)); all &= here.Stands; double a = Used(here, At(tall + 1, side * wx, down, side * wz)), b = Used(firm, At(tall + 1, side * wx, down, side * wz)); if (a - b > more || double.IsInfinity(a)) (more, of) = (a - b, FormattableString.Invariant($", {name} uses {a:0.00} in place of {b:0.00}"));
              }
              Check($"a tower bears what it does on rock: {what}", all && more < .001, $"{more:0.00} more of its strength at most{of}");
          }
          // What is only beside a tower does not hold it up, and what is let into the ground does not belong to it.
          { double Hang(Func<int, int, int, PillarBlock?> w) => Used(Pillar.Under(0, 9, 0, w), At(10, 5000, 3000)); double Tied(Func<int, int, int, PillarBlock?> w, V3 stay, bool held) { var p = Pillar.Under(0, 10, 0, w); return p.Has((int)Math.Floor(stay.X), (int)Math.Floor(stay.Y), (int)Math.Floor(stay.Z)) == held ? 0 : 1; }
            double hung = Hang((x, y, z) => x == 0 && z == 0 && y is > 0 and < 10 ? Oak : (x, y, z) == (1, 1, 0) ? Earth : y == 0 && x == 1 ? Rock : null), beam = Used(Pillar.Under(0, 5, 0, (x, y, z) => y == 5 && z == 0 && x is >= 0 and < 4 ? Oak : x > 3 && y < 7 && y > -6 ? Earth : null), At(6, 0, 9000)), hay = Hang((x, y, z) => x == 0 && z == 0 && y is >= 0 and < 6 ? Hay : x == 0 && z == 0 && y is > 5 and < 10 ? Oak : y < 0 ? Rock : x > 0 && y < 5 ? Rock : x > 0 && y == 5 ? Earth : null);
            Check("earth beside a tower does not hold it up", double.IsInfinity(hung) && double.IsInfinity(beam) && hay > 1, $"nine of oak in the air beside a block of soil {hung:0.0}, a beam out of a bank {beam:0.0}, oak on six of hay beside a bank {hay:0.0}");
            PillarBlock? Meadow(int x, int y, int z) => y is > 0 and < 11 && x == 0 && z == 0 ? Oak : (x, y, z) == (3, 0, 0) ? Brick : y > 0 ? null : y > -4 ? Earth : Rock; PillarBlock? Knoll(int x, int y, int z) => y is > 1 and < 11 && x == 0 && z == 0 ? Oak : y == 1 && x is >= 0 and < 4 && z is >= 0 and < 4 ? Earth : y > 0 ? null : y > -4 ? Earth : Rock;
            double taken = Tied(Meadow, new V3(3.5, .5, .5), false) + Tied(Knoll, new V3(2.5, 1.5, .5), false); long bank(bool log) => Pillar.Under(0, 9, 0, (x, y, z) => x == 0 && z == 0 && y is >= 0 and < 10 ? Brick : y == 0 && z == 0 && x is 1 or 2 && y == 0 ? Earth : log && (x, y, z) == (3, 0, 0) ? Oak : y < 0 ? Rock : null).Mark;
            Check("a stone in the meadow and the earth of a knoll are no part of a tower beside them, and a log behind a bank is not either", taken == 0 && bank(true) == bank(false), $"{taken:0} taken for the tower, the log {(bank(true) == bank(false) ? "is not noticed" : "changes it")}"); }
          // The same on land by chance: hills of all sizes, one to four of soil over rock, with a cave here and there below three to six blocks, and towers one and two wide. In 0.3.0-rc.12 all earth was ground.
          { var dice = new Random(7); int weaker = 0, falls = 0; string first = ""; for (int n = 0; n < 4000; n++)
            {
                double a1 = dice.NextDouble() * 6, a2 = dice.NextDouble() * 3, p1 = dice.NextDouble() * 6.3, p2 = dice.NextDouble() * 6.3, w1 = 4 + dice.NextDouble() * 16, w2 = 3 + dice.NextDouble() * 6, d1 = dice.NextDouble() * 6.3, d2 = dice.NextDouble() * 6.3; int thick = 1 + dice.Next(4), broad = 1 + dice.Next(2), cave = dice.Next(4) == 0 ? 2 + dice.Next(4) : 99;
                int High(int x, int z) => (int)Math.Floor(a1 * Math.Sin((x * Math.Cos(d1) + z * Math.Sin(d1)) / w1 * 3 + p1) + a2 * Math.Sin((x * Math.Cos(d2) + z * Math.Sin(d2)) / w2 * 3 + p2)); int foot = High(0, 0);
                PillarBlock? Wildly(int x, int y, int z, bool old) { int h = High(x, z); if (y > foot && y <= foot + 9 && x == 0 && z == 0 || broad == 2 && y > h && y <= foot + 9 && x is 0 or 1 && z is 0 or 1 && y > h && y <= foot + 9) return n % 2 == 0 ? Brick : Oak; if (y > h || y < h - cave && y > h - cave - 6) return null; return y > h - thick && !old ? Earth : Rock; }
                double way = dice.NextDouble() * 6.3; double hard = broad == 1 ? 9000 : 40000; var pull = At(foot + 10, hard * Math.Cos(way), 9000, hard * Math.Sin(way)); double now = Used(Pillar.Under(0, foot + 9, 0, (x, y, z) => Wildly(x, y, z, false)), pull), then = Used(Pillar.Under(0, foot + 9, 0, (x, y, z) => Wildly(x, y, z, true)), pull);
                if (now > then + .001) { weaker++; if (now >= 1 && then < 1) falls++; if (first == "") first = FormattableString.Invariant($", the first is number {n}: {now:0.00} in place of {then:0.00}, {thick} of soil, cave below {cave}"); }
            }
            Check("on 4000 pieces of land by chance towers bear what they did when all earth was ground, but for a point of earth one wide and two high, which is like a heap", weaker <= 2, $"{weaker} bear less, {falls} of them fall{first}"); }
          // A layer of soil on top of something weak is no land: what is below it still has to bear.
          double roof = Used(Pillar.Under(0, 9, 0, (x, y, z) => y < 0 ? Rock : y < 6 ? x == 0 && z == 0 ? Hay : null : y == 6 ? Math.Abs(x) < 2 && Math.Abs(z) < 2 ? Earth : null : y < 10 && x == 0 && z == 0 ? Oak : null), At(10, 12400, 9000)); Check("three by three of soil on a post of hay is no land", roof > 1, $"{roof:0.0}");
          double three = On((x, y, z) => y < 0 ? Rock : y < 3 && x == 0 && z == 0 ? Earth : null, 2), onPile = Used(Pillar.Under(0, 9, 0, (x, y, z) => y < 0 ? Rock : y < 4 && x == 0 && z == 0 ? Earth : y < 10 && x == 0 && z == 0 ? Oak : null), At(10, 12400, 9000)); Check("a post of three of earth still gives way, and so does a tower on one of four", three > 1 && onPile > 1, $"three {three:0.0}, oak on four {onPile:0.0}");
        }
        Check("ten blocks of hay fold under a bridge, oak stands", Card(Hay) > 5 && Card(Oak) > .25 && Card(Oak) < .4, $"hay {Card(Hay):0.0}, brick {Card(Brick):0.00}, oak {Card(Oak):0.00} of what they bear");
        var one = Pillar.Under(0, 9, 0, World(Light, 10)); one.Used(new[] { At(10, 5000, 0) }, out int weakest);
        Check("the moment is pull times height, and the foot is the weakest", Math.Abs(Used(one, At(10, 5000, 0)) - 50e3 / 70e3) < .001 && weakest == 0, $"{Used(one, At(10, 5000, 0)):0.000}, by hand {50e3 / 70e3:0.000}, weakest at {weakest}");
        double two = Used(Pillar.Under(0, 9, 0, World(Light, 10, 2)), new PillarPull(new V3(1, 10, .5), new V3(5000, 0, 0))), across = Used(Pillar.Under(0, 9, 0, World(Light, 10, 1, 2)), new PillarPull(new V3(.5, 10, 1), new V3(5000, 0, 0)));
        Check("twice as thick along the pull bears four times as much, across it twice", Math.Abs(two * 4 / Used(one, At(10, 5000, 0)) - 1) < .001 && Math.Abs(across * 2 / Used(one, At(10, 5000, 0)) - 1) < .001, $"{two:0.000} and {across:0.000} instead of {Used(one, At(10, 5000, 0)):0.000}");
        double slant = Used(Pillar.Under(0, 9, 0, World(Light, 10, 2, 2)), new PillarPull(new V3(1, 10, 1), new V3(3000, 0, 4000))), straight = Used(Pillar.Under(0, 9, 0, World(Light, 10, 2, 2)), new PillarPull(new V3(1, 10, 1), new V3(5000, 0, 0)));
        Check("a slanting pull bends the corners a little harder", slant > straight && slant < straight * 1.25, $"{slant:0.000}, straight {straight:0.000}");
        double bare = Used(Pillar.Under(0, 9, 0, World(Brick, 10)), At(10, 6000, 0)), loaded = Used(Pillar.Under(0, 9, 0, World(Brick, 10)), At(10, 6000, 60000));
        Check("weight on top steadies a brick pillar", bare > loaded + .1, $"{bare:0.00} without, {loaded:0.00} with 6 tons on it");
        double stayed = Used(Pillar.Under(0, 9, 0, World(Hay, 10)), At(10, 12400, 9000), At(10, -28000, 28000, 0, true)), weak = Used(Pillar.Under(0, 9, 0, World(Brick, 10)), At(10, 12400, 9000), At(10, -3000, 3000, 0, true)), wrong = Used(Pillar.Under(0, 9, 0, World(Brick, 10)), At(10, 12400, 9000), At(10, 28000, 28000, 0, true));
        Check("a pillar of hay is crushed by what brick does not feel", Used(Pillar.Under(0, 9, 0, World(Hay, 10)), At(10, 0, 150e3)) > 1 && Used(Pillar.Under(0, 9, 0, World(Brick, 10)), At(10, 0, 150e3)) < .1, $"15 tons on hay {Used(Pillar.Under(0, 9, 0, World(Hay, 10)), At(10, 0, 150e3)):0.00}, on brick {Used(Pillar.Under(0, 9, 0, World(Brick, 10)), At(10, 0, 150e3)):0.00}");
        Check("a stay to the ground takes the sideways pull, as far as its rope is strong and points the right way", stayed < 1 && weak > stayed && weak < Card(Brick) && Math.Abs(wrong - Card(Brick)) < 1e-9, $"hay with a stay {stayed:0.00}. Brick with a weak one {weak:0.00}, with one on the wrong side {wrong:0.00}, without {Card(Brick):0.00}");
        double between = Used(Pillar.Under(0, 9, 0, World(Brick, 10)), At(10, 12400, 9000), At(10, -12400, 9000));
        Check("a pillar between two bridges is pulled from both sides", between < .15, $"{between:0.00}, with one bridge {Card(Brick):0.00}");
        Check("what ends in the air bears nothing, a post on the ground needs no pillar", double.IsInfinity(Used(Pillar.Under(0, 9, 0, World(Oak, 10, from: 3)), At(10, 1, 0))) && Used(Pillar.Under(0, -1, 0, World(Oak, 0)), At(0, 9e9, 0)) == 0, $"air under it: {Used(Pillar.Under(0, 9, 0, World(Oak, 10, from: 3)), At(10, 1, 0))}");
        // A post as thin as a fence, a quarter of a block on each side: a sixteenth of the area, a sixty-fourth of what a joint bears when it is bent.
        var thin = Light with { Area = 1 / 16.0 }; double fence = Used(Pillar.Under(0, 9, 0, World(thin, 10)), At(10, 500, 0)), full = Used(Pillar.Under(0, 9, 0, World(Light, 10)), At(10, 500, 0)), laid = Used(Pillar.Under(0, 9, 0, World(thin, 10)), At(10, 0, 9000)), lies = Used(Pillar.Under(0, 9, 0, World(Light, 10)), At(10, 0, 9000));
        Check("a tower as thin as a fence bears far less than one of full blocks", Math.Abs(fence / full - 64) < .1 && Math.Abs(laid / lies - 16) < .1, $"{fence / full:0.0} times as much used by a pull to the side, {laid / lies:0.0} times by a weight");
        double Bears(PillarBlock of, int tall = 3) => Pillar.Under(0, tall - 1, 0, World(of, tall)).Bears() / 9810;
        Check("pressed from above oak bears 2500 tons and hay ten", Math.Abs(Bears(Oak) - 25e6 / 9810 + 3 * .755) < .1 && Math.Abs(Bears(Hay) - .1e6 / 9810 + 3 * .11) < .01, $"oak {Bears(Oak):0} t, brick {Bears(Brick):0} t, hay {Bears(Hay):0.0} t, hay ten high {Bears(Hay, 10):0.0} t, a fence of oak {Bears(Oak with { Area = 1 / 16.0 }):0} t");
        var hollow = World(Oak, 5); double mixed = Pillar.Under(0, 4, 0, (x, y, z) => y == 2 && x == 0 && z == 0 ? Hay : hollow(x, y, z)).Bears();
        Check("one bale in a post of oak is what gives way", Math.Abs(mixed - (.1e6 - (2 * 755 + 110) * 9.81)) < 1, $"{mixed / 9810:0.0} t");
        Check("a post that ends in the air bears nothing, the ground everything", Pillar.Under(0, 9, 0, World(Oak, 10, from: 3)).Bears() == 0 && Pillar.Under(0, 9, 0, World(Oak, 3)).Bears() == 0 && double.IsPositiveInfinity(Pillar.Under(0, -1, 0, World(Oak, 0)).Bears()), $"in the air {Pillar.Under(0, 9, 0, World(Oak, 10, from: 3)).Bears():0}");
        // The same question answered by the towers' sum: what it bears, laid on, uses all of it.
        double worst = 0; var rnd = new Random(5); for (int i = 0; i < 400; i++) { int tall = 1 + rnd.Next(8); var made = new Dictionary<(int, int, int), PillarBlock>(); for (int y = 0; y < tall; y++) for (int x = -1; x <= 1; x++) for (int z = -1; z <= 1; z++) if (x == 0 && z == 0 || rnd.Next(3) == 0) made[(x, y, z)] = new[] { Oak, Brick, Hay }[rnd.Next(3)] with { Area = new[] { 1, .25, 1 / 16.0 }[rnd.Next(3)] }; var post = Pillar.Under(0, tall - 1, 0, (x, y, z) => y < 0 ? Soil : made.TryGetValue((x, y, z), out var b) ? b : null, 1); double bears = post.Bears(); worst = Math.Max(worst, bears > 0 ? Math.Abs(Used(post, At(tall, 0, bears)) - 1) : Used(post, At(tall, 0, 0)) >= 1 ? 0 : 9); }
        Check("what it is said to bear is where the sum for the towers says it gives way", worst < 1e-6, $"off by {worst:0.0000000} at most over 400 posts");
        var wall = World(Oak, 4, 60, 60); int asked = 0; Pillar.Under(30, 3, 30, (x, y, z) => { asked++; return wall(x, y, z); }, 1); Check("a post in a wall of planks does not follow the wall", asked <= 1 + 5 * 9, $"{asked} blocks asked");
        Cuboidf Box(double x0, double y0, double z0, double x1, double y1, double z1) => new((float)x0, (float)y0, (float)z0, (float)x1, (float)y1, (float)z1);
        double cube = Weights.Bears(new[] { Box(0, 0, 0, 1, 1, 1) }), slab = Weights.Bears(new[] { Box(0, .5, 0, 1, 1, 1) }), rail = Weights.Bears(new[] { Box(.375, 0, .375, .625, 1.5, .625), Box(0, .4, .45, .375, .6, .55), Box(.625, .4, .45, 1, .6, .55) }), waist = Weights.Bears(new[] { Box(0, 0, 0, 1, .25, 1), Box(.25, .25, .25, .75, .75, .75), Box(0, .75, 0, 1, 1, 1) }), twice = Weights.Bears(new[] { Box(0, 0, 0, 1, 1, 1), Box(0, 0, 0, 1, 1, 1) });
        Check("a block bears where it is thinnest", cube == 1 && slab == 1 && Math.Abs(rail - 1 / 16.0) < 1e-6 && Math.Abs(waist - .25) < 1e-6 && twice == 1, $"cube {cube:0.000}, slab {slab:0.000}, fence {rail:0.000}, a waist of half a block {waist:0.000}");
        long whole = Pillar.Under(0, 9, 0, World(Oak, 10)).Mark, other = Pillar.Under(0, 9, 0, (x, y, z) => y == 4 && x == 0 && z == 0 ? Brick : World(Oak, 10)(x, y, z)).Mark;
        Check("a changed block is noticed", whole != other && whole == Pillar.Under(0, 9, 0, World(Oak, 10)).Mark, $"{whole} and {other}");
        // What somebody puts down beside a pillar, or what falls on it, takes nothing away from it.
        PillarPull[] Load(double kg) => new[] { At(10, 12400 * kg / 1500, 9000 * kg / 1500) }; Func<int, int, int, PillarBlock?> And(Func<int, int, int, PillarBlock?> w, PillarBlock b, params (int X, int Y, int Z)[] at) => (x, y, z) => Array.IndexOf(at, (x, y, z)) >= 0 ? b : w(x, y, z);
        Func<int, int, int, PillarBlock?> Legs(PillarBlock of) => (x, y, z) => y < 0 ? Soil : y < 10 && x == 0 && z is 0 or 3 || y is 5 or 9 && x == 0 && z is 1 or 2 ? of : null; string worse = "", marks = "";
        foreach (var (what, of, kg, beside, places) in new[] { ("oak, a hay bale at the foot", Oak, 1500.0, Hay, new[] { (1, 0, 0) }), ("oak, a hay bale behind it", Oak, 1500, Hay, new[] { (-1, 0, 0) }), ("oak, a cobblestone across the pull", Oak, 3000, Brick, new[] { (0, 0, 1) }), ("steel, a cobblestone", Steel, 8000, Brick, new[] { (0, 0, 1) }) })
        {
            double alone = Used(Pillar.Under(0, 9, 0, World(of, 10)), Load(kg)), with = Used(Pillar.Under(0, 9, 0, And(World(of, 10), beside, places)), Load(kg)); if (with > alone * 1.001) worse += FormattableString.Invariant($" {what}: {alone:0.00} alone, {with:0.00} with it."); if (Pillar.Under(0, 9, 0, World(of, 10)).Mark != Pillar.Under(0, 9, 0, And(World(of, 10), beside, places)).Mark) marks += " " + what + ".";
        }
        foreach (var (what, of, kg) in new[] { ("two legs of oak, snow on their beam", Oak, 3000.0), ("two legs of steel, snow on their beam", Steel, 8000) })
        {
            double alone = Used(Pillar.Under(0, 9, 0, Legs(of)), Load(kg)), with = Used(Pillar.Under(0, 9, 0, And(Legs(of), Snow, (0, 6, 1), (0, 6, 2))), Load(kg)); if (with > alone * 1.001) worse += FormattableString.Invariant($" {what}: {alone:0.00} alone, {with:0.00} with it.");
        }
        Check("nothing weak beside a pillar makes it weaker", worse == "", $"{(worse == "" ? "six cases" : worse)}"); Check("nor does that count as a change of the pillar", marks == "", $"{(marks == "" ? "four cases" : marks)}");
        double inside = Used(Pillar.Under(0, 9, 0, And(World(Oak, 10), Hay, (0, 4, 0))), Load(1500)); Check("a layer of hay in the middle of it still folds", inside > 1, $"{inside:0.0}");
        int looked = 0; var rockBelow = Pillar.Under(0, 109, 0, (x, y, z) => { looked++; return y < 0 ? Soil : y < 100 || y < 110 && x == 0 && z == 0 ? Brick : null; }); Check("a tower on a great building asks for little more than itself", rockBelow.Stands && looked < 500, $"{looked} blocks for ten of tower on a hundred of building, it stands {rockBelow.Stands}");
        int storey = 0; var house = Pillar.Under(0, 14, 0, (x, y, z) => { storey++; return y < 0 ? Soil : y == 10 ? Hay : y is > 10 and < 15 && x == 0 && z == 0 || y is >= 0 and < 10 && x == 0 && z == 0 ? Brick : null; }); Check("but a floor of a single layer is not the ground", house.Height > 10, $"{house.Height} heights are looked at");
        var wide = World(Brick, 40, 3, 3); for (int i = 0; i < 300; i++) Used(Pillar.Under(1, 39, 1, wide), At(40, 1000, 0)); var sw = Stopwatch.StartNew(); for (int i = 0; i < 300; i++) Used(Pillar.Under(1, 39, 1, wide), At(40, 1000, 0));
        Check("cheap enough to ask now and then", sw.Elapsed.TotalMilliseconds / 300 < .5, $"{sw.Elapsed.TotalMilliseconds / 300:0.000} ms for a tower of 40 by 3 by 3 blocks");
        // The towers of a bridge as they are built: over its post, .48 thick, and with a saddle on top. They bear what they always did, however thin those two are. Asked by the code that asks in the game.
        {
            HungBench.Yard.Known.Clear(); HungBench.Yard.At.Clear(); HungBench.Yard.Blocks = DispatchProxy.Create<IBlockAccessor, HungBench.Yard>(); int id = 0; Block Of(string code, EnumBlockMaterial of, float side = 0, float high = 1) { var b = HungBench.Make(++id, code, 0, of, false); b.CollisionBoxes = new[] { new Cuboidf(side, 0, side, 1 - side, high, 1 - side) }; return b; }
            var rock = Of("rock-granite", EnumBlockMaterial.Stone); var brick = Of("stonebricks-granite", EnumBlockMaterial.Stone); var wood = Of("planks-oak-ud", EnumBlockMaterial.Wood); var post = Of("anchor-east", EnumBlockMaterial.Wood, .26f, .8f); var saddle = Of("saddle-east", EnumBlockMaterial.Wood, .1f, .85f); var earth = Of("soil-medium-none", EnumBlockMaterial.Soil);
            var part = typeof(AtlasCore.Runtime.SpanYard).GetMethod("Part", BindingFlags.NonPublic | BindingFlags.Instance, new[] { typeof(IBlockAccessor), typeof(BlockPos) }); var yard = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(AtlasCore.Runtime.SpanYard)); var at = new BlockPos(0);
            Pillar Stands(Block foot, Block body, Block top, Block land) { HungBench.Yard.At.Clear(); for (int x = 0; x < 13; x++) for (int z = 0; z < 13; z++) for (int y = 0; y < 5; y++) HungBench.Yard.At[(x, y, z)] = y == 0 ? rock : land; HungBench.Yard.At[(6, 5, 6)] = foot; for (int y = 6; y < 15; y++) HungBench.Yard.At[(6, y, 6)] = body; HungBench.Yard.At[(6, 15, 6)] = top; return Pillar.Under(6, 15, 6, (x, y, z) => (PillarBlock?)part.Invoke(yard, new object[] { HungBench.Yard.Blocks, at.Set(x, y, z) })); }
            double Pulled(Pillar p) => p.Used(new[] { new PillarPull(new V3(6.5, 15.9, 6.5), new V3(8000, -9000, 0)) }, out _); double solid = Pulled(Stands(wood, brick, wood, rock)), built = Pulled(Stands(post, brick, saddle, rock)), grown = Pulled(Stands(post, brick, saddle, earth)), oak = Pulled(Stands(post, wood, saddle, earth)), oakFull = Pulled(Stands(wood, wood, wood, rock));
            Check("a tower over the post of its bridge bears what it always did", solid > .3 && solid < .9 && Math.Abs(built - solid) < .02 && Math.Abs(oak - oakFull) < .02, $"nine of brick use {100 * solid:0} % with full blocks at both ends and {100 * built:0} % as they are built, of oak {100 * oakFull:0} and {100 * oak:0} %"); Check("and no less on four of earth than on rock", Math.Abs(grown - built) < .01, $"{100 * grown:0} % on earth");
        }
        Console.WriteLine(bad == 0 ? "PILLAR_BENCH ALL PASS" : $"PILLAR_BENCH {bad} FAILED"); return bad;
    }
}
