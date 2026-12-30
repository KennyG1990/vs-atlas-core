// Who hangs on which rope, also when it is cut (no game required): run with -- hands
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using AtlasCore.Api;
using AtlasCore.Client;
using AtlasCore.Net;
using AtlasCore.Runtime;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

static class HandsBench
{
    /// <summary>Stands in for any part of the game: another stand-in for every part asked of it, except for what is told here.</summary>
    public class Any : DispatchProxy
    {
        internal static readonly Dictionary<string, System.Func<object[], object>> Tells = new(); static readonly Dictionary<Type, object> made = new();
        internal static object Of(Type t) { if (!made.TryGetValue(t, out var one)) made[t] = one = typeof(DispatchProxy).GetMethods().First(m => m.Name == "Create" && m.GetGenericArguments().Length == 2).MakeGenericMethod(t, typeof(Any)).Invoke(null, null); return one; }
        protected override object Invoke(MethodInfo m, object[] a) => Tells.TryGetValue(m.Name, out var tell) ? tell(a) : m.ReturnType == typeof(void) ? null : m.ReturnType.IsValueType ? Activator.CreateInstance(m.ReturnType) : m.ReturnType.IsInterface && !m.ReturnType.IsGenericType ? Of(m.ReturnType) : null;
    }

    /// <summary>The player as the game itself has them: this one part cannot be stood in for.</summary>
    static object Mine(Entity e)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public; object Bare(Type t) => RuntimeHelpers.GetUninitializedObject(t); var type = typeof(Vintagestory.Client.NoObf.ClientMain).Assembly.GetType("Vintagestory.Client.NoObf.ClientPlayer"); var p = Bare(type);
        foreach (var f in type.GetFields(all).Where(f => f.FieldType.IsClass && f.FieldType.GetFields(all).Any(g => g.FieldType == typeof(EntityPlayer)))) { var data = Bare(f.FieldType); foreach (var g in f.FieldType.GetFields(all).Where(g => g.FieldType == typeof(EntityPlayer))) g.SetValue(data, e); f.SetValue(p, data); }
        foreach (var f in type.GetFields(all).Where(f => f.FieldType == typeof(EntityPlayer))) f.SetValue(p, e); return p;
    }

    public static int All()
    {
        int bad = 0; void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }
        const long me = 7, mate = 8; long now = 1000; EntityPlayer Body(long id) { var e = (EntityPlayer)RuntimeHelpers.GetUninitializedObject(typeof(EntityPlayer)); e.EntityId = id; foreach (var f in typeof(Entity).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).Where(f => f.FieldType == typeof(EntityPos))) f.SetValue(e, new EntityPos(.5, 12, .5)); foreach (var f in typeof(Entity).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).Where(f => f.FieldType == typeof(bool) && f.Name.Contains("alive", StringComparison.OrdinalIgnoreCase))) f.SetValue(e, true); e.PositionBeforeFalling = new Vec3d(); return e; }
        var people = new Dictionary<long, Entity> { [me] = Body(me), [mate] = Body(mate) }; Any.Tells["GetEntityById"] = a => people.GetValueOrDefault((long)a[0]); Any.Tells["get_ElapsedMilliseconds"] = _ => now; Any.Tells["get_Player"] = _ => Mine(people[me]);
        var there = new SideRegistry(EnumAppSide.Server); var yard = new RopeYard((ICoreServerAPI)Any.Of(typeof(ICoreServerAPI)), there); var view = new RopeView((ICoreClientAPI)Any.Of(typeof(ICoreClientAPI)), (IClientNetworkChannel)Any.Of(typeof(IClientNetworkChannel)));
        var here = AtlasGridRegistry.ForSide(EnumAppSide.Client); if (here == null) { foreach (var f in typeof(AtlasGridRegistry).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).Where(f => f.FieldType == typeof(SideRegistry) && f.Name.Contains("lient"))) f.SetValue(null, new SideRegistry(EnumAppSide.Client)); here = AtlasGridRegistry.ForSide(EnumAppSide.Client); }
        yard.News += p => view.Receive(p); double time = 1; void Tell() { yard.Tell(time += .05); now += 50; }
        // What the game of a player says twenty times a second, and what it holds.
        const BindingFlags inside = BindingFlags.NonPublic | BindingFlags.Instance; var at = typeof(RopeView).GetField("along", inside); void Holds(AtlasCore.Physics.Rope r, double along) { typeof(RopeView).GetProperty("Held").SetValue(view, r); at.SetValue(view, along); if (r != null) RopeHands.Client[me] = r.Id; }
        AtlasGripPacket Says(Guid id, double along) => new() { RopeId = id.ToString("N"), Along = (float)along }; string Which(Guid? id, params (string Name, Guid Id)[] of) => id == null ? "none" : of.FirstOrDefault(o => o.Id == id).Name ?? "another";
        AtlasCore.Physics.Rope Hang(double x) => yard.Add(new RopeSpec(), RopeEnd.ToWorld(new Vec3d(x, 20, .5), new BlockPos((int)x, 20, 0, 0)), RopeEnd.Loose(), 12, 12, new[] { new Vec3d(x, 20, .5), new Vec3d(x, 8, .5) });

        // Two ropes one block apart, one of them with two people on it.
        AtlasCore.Physics.Rope one = Hang(.5), two = Hang(1.5); Tell(); Check("both ropes are known on both sides", here.Ropes.Count == 2 && there.Ropes.Count == 2, $"{here.Ropes.Count} and {there.Ropes.Count}");
        yard.Grip(me, Says(one.Id, 8)); yard.Grip(mate, Says(one.Id, 2)); Holds(here.Ropes[one.Id], 8); yard.CarryClimbers(); Tell();
        Check("the one they hold is the answer, not the one beside it", RopeHands.On(EnumAppSide.Server, me) == one.Id && RopeHands.On(EnumAppSide.Server, mate) == one.Id && RopeHands.On(EnumAppSide.Client, me) == one.Id && RopeHands.On(EnumAppSide.Server, 99) == null, $"{Which(RopeHands.On(EnumAppSide.Server, me), ("the first", one.Id), ("the second", two.Id))}, somebody else {Which(RopeHands.On(EnumAppSide.Server, 99))}");

        // Cut between the two. The lower one goes down with what they hold, also while their own game does not know of the cut yet.
        var low = (AtlasCore.Physics.Rope)yard.Part(one.Id, 5)[1]; string On(EnumAppSide side, long who) => Which(RopeHands.On(side, who), ("the upper piece", one.Id), ("the lower piece", low.Id), ("the second", two.Id)); string before = On(EnumAppSide.Server, me);
        yard.Grip(me, Says(one.Id, 8)); yard.CarryClimbers(); double hands = people[me].Pos.Y + 1.1;
        Check("whoever hangs below a cut stays on the lower piece", before == "the lower piece" && On(EnumAppSide.Server, me) == "the lower piece" && Math.Abs(hands - 12) < .3, $"{before} after the cut, {On(EnumAppSide.Server, me)} after the next word from their game, hands at {hands:0.0}, they were at 12.0"); Check("and whoever hangs above it on the upper one", On(EnumAppSide.Server, mate) == "the upper piece", $"{On(EnumAppSide.Server, mate)}");
        Tell(); double along = (double)at.GetValue(view); Check("their own game goes along", view.Held?.Id == low.Id && Math.Abs(along - 3) < .1 && On(EnumAppSide.Client, me) == "the lower piece", $"holds {Which(view.Held?.Id, ("the upper piece", one.Id), ("the lower piece", low.Id))}, {along:0.0} from its top, should be 3.0");

        // Letting go, and taking hold of the piece above right after the cut.
        yard.LetGo(me); Check("nobody after letting go", RopeHands.On(EnumAppSide.Server, me) == null, $"{On(EnumAppSide.Server, me)}"); people[me].Pos.SetPos(.5, 15, .5); yard.Grip(me, Says(one.Id, 4)); Check("and the upper piece can be taken again at once", On(EnumAppSide.Server, me) == "the upper piece", $"{On(EnumAppSide.Server, me)}");
        yard.LetGo(me); yard.LetGo(mate); Holds(null, 0); Console.WriteLine(bad == 0 ? "HANDS_BENCH ALL PASS" : $"HANDS_BENCH {bad} FAILED"); return bad;
    }
}
