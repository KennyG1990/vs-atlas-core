using AtlasCore.Flight;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using M=System.Math;

namespace AtlasCore.Impact;

// Material response is evaluated at the contact, using the relative normal
// speed and effective mass. See docs/contact-physics.md for data and limits.
internal static class ImpactResponse
{
    // Fraction of normal energy returned by an undamaged solid. For speeds
    // beyond an anchor, e ~ speed^(-1/4), hence e² ~ speed^(-1/2).
    static double Recovery(EnumBlockMaterial material,double speed)
    {
        static double Curve(double e,double reference,double u)=>
            e*e*(u<=reference?1:M.Sqrt(reference/u));
        return material switch
        {
            EnumBlockMaterial.Stone or EnumBlockMaterial.Ore => Curve(.83,1,speed),
            EnumBlockMaterial.Wood => Curve(.55-.13*M.Clamp((speed-1)/3,0,1),4,speed),
            EnumBlockMaterial.Metal => Curve(.95,.3,speed),
            _ => Curve(.1,1,speed)
        };
    }

    // Same resistance partition as the wear calculation. The more easily
    // deformed partner takes a greater share of the compression work.
    internal static double Returned(Block a,Block b,double speed,double costA,double costB)
    {
        var first=a.BlockMaterial;
        var second=b.BlockMaterial;
        if(SurfaceMotion.Loose(first) || SurfaceMotion.Loose(second) ||
           first==EnumBlockMaterial.Snow || second==EnumBlockMaterial.Snow)return 0;
        double ea=Recovery(first,speed);
        if(first==second)return ea;
        return (costB*ea+costA*Recovery(second,speed))/(costA+costB);
    }

    internal static double Friction(Block a,Block b)=>
        a.BlockMaterial==EnumBlockMaterial.Wood && b.BlockMaterial==EnumBlockMaterial.Wood
            ? .17 : M.Max(SurfaceMotion.Friction(a.BlockMaterial),SurfaceMotion.Friction(b.BlockMaterial));

    // Depth work of one intersected voxel. The inertial and depth terms
    // already include displacement of the grains. Gravity runs in the stepper.
    internal static double BedLoss(Block source,Block bed,double mass,double radius,
        double thickness,double energy)
    {
        double mu=SurfaceMotion.Repose(bed.BlockMaterial);
        double density=Matter.Density(bed);
        double area=M.PI*radius*radius;
        double drag=2.7*mu*density*area;
        double stiffness=8*mu*M.Sqrt(Matter.Density(source)*density)*Air.Gravity*area;
        return energy-Residual(energy,mass,drag,stiffness,thickness);
    }

    // Integrate dK/dz = -2bK/m - kz from the entry face. Series at small
    // dimensionless depth prevents cancellation for heavy bodies on thin layers.
    internal static double Residual(double energy,double mass,double drag,double stiffness,double depth)
    {
        double x=2*drag*depth/mass;
        if(double.IsPositiveInfinity(x))return 0;
        double retained=M.Exp(-x);
        double depthFactor=x<1e-3 ? .5-x/6+x*x/24 : (1-(1-retained)/x)/x;
        return M.Max(0,energy*retained-stiffness*depth*depth*depthFactor);
    }
}
