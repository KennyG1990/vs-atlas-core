// What a pillar bears (no game required): run with -- pillar
using System;
using System.Collections.Generic;
using System.Diagnostics;
using AtlasCore.Physics;

static class PillarBench
{
    static int bad;
    static void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }

    static readonly PillarBlock Oak = new(360e3, 25e6, 755, false), Brick = new(70e3, 5e6, 2300, false), Hay = new(.04e6 / 6, .1e6, 110, false), Soil = new(13e3, .2e6, 1500, true), Light = new(70e3, 5e6, 0, false);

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
        long whole = Pillar.Under(0, 9, 0, World(Oak, 10)).Mark, other = Pillar.Under(0, 9, 0, (x, y, z) => y == 4 && x == 0 && z == 0 ? Brick : World(Oak, 10)(x, y, z)).Mark;
        Check("a changed block is noticed", whole != other && whole == Pillar.Under(0, 9, 0, World(Oak, 10)).Mark, $"{whole} and {other}");
        var wide = World(Brick, 40, 3, 3); for (int i = 0; i < 300; i++) Used(Pillar.Under(1, 39, 1, wide), At(40, 1000, 0)); var sw = Stopwatch.StartNew(); for (int i = 0; i < 300; i++) Used(Pillar.Under(1, 39, 1, wide), At(40, 1000, 0));
        Check("cheap enough to ask now and then", sw.Elapsed.TotalMilliseconds / 300 < .5, $"{sw.Elapsed.TotalMilliseconds / 300:0.000} ms for a tower of 40 by 3 by 3 blocks");
        Console.WriteLine(bad == 0 ? "PILLAR_BENCH ALL PASS" : $"PILLAR_BENCH {bad} FAILED"); return bad;
    }
}
