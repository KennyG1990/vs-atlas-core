using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.MathTools;

public sealed partial class FieldChecks
{
    // Closed 12 x 16 patch only. Keep tracing entirely outside the production tick.
    sealed class SnowLedger
    {
        readonly record struct Cell(int X,int Y,int Z);
        readonly Dictionary<Cell,int> depth=new(),minimum=new();
        readonly BlockPos origin;
        public readonly List<object> Steps=new();
        int hops,drop;

        public SnowLedger(BlockPos o)
        {
            origin=o;
            for(int x=0;x<12;x++)
            for(int z=-29;z<=-14;z++)
                depth[new(x,13-x,z)]=minimum[new(x,13-x,z)]=3;
        }

        public void Record(object step)
        {
            int Read(string name)=>(int)step.GetType().GetField(name).GetValue(step);
            var a=new Cell(Read("X")-origin.X,Read("Y")-origin.Y,Read("Z")-origin.Z);
            var b=new Cell(a.X+Read("Dx"),a.Y+Read("Dy"),a.Z+Read("Dz"));
            int amount=Read("Amount"),from=Read("Depth"),bed=Read("Bed");
            if(depth.GetValueOrDefault(a)!=from || depth.GetValueOrDefault(b)!=bed)
                throw new Exception("Snow journal disagrees with previous deposits");
            depth[a]=from-amount;
            depth[b]=bed+amount;
            if(minimum.ContainsKey(a)) minimum[a]=Math.Min(minimum[a],depth[a]);
            hops+=amount;
            drop+=amount*(8*(a.Y-b.Y)+from-amount-bed);
            Steps.Add(step);
        }

        public void Verify(FieldChecks field)
        {
            // The minimum remaining depth bounds fresh excavation even if layers mix.
            int fresh=576-minimum.Values.Sum();
            int initial=minimum.Keys.Sum(c=>3*(16*c.Y+3));
            int final=depth.Sum(p=>p.Value*(16*p.Key.Y+p.Value));
            field.Log($"snow fresh>={fresh} eighths, travel={hops} eighth-cell crossings, potential drop={drop}/64");
            field.Check(depth.Values.Sum()==576 &&
                depth.All(p=>field.Units(p.Key.X,p.Key.Y,p.Key.Z)==p.Value),
                "every deposit matches the journal and conserves mass");
            field.Check(fresh>16*2*3 && hops>fresh && drop>0 && initial-final==2*drop,
                "snow beyond the disturbed rows joins the flow and loses potential energy");
        }
    }
}
