using Vintagestory.API.Common;

#if FIELD_STANDALONE
namespace Trebuchet.Flight;
#else
namespace AtlasCore.Flight;
#endif

internal static class SurfaceMotion
{
    // Existing terrain slopes as tan(angle of repose). Internal friction
    // sets the bed resistance and approximates drag during a surface skid.
    internal static double Repose(EnumBlockMaterial m)=>m switch
    {
        EnumBlockMaterial.Sand => 2d/3,
        EnumBlockMaterial.Gravel => 4d/5,
        EnumBlockMaterial.Soil => 1,
        _ => 0
    };
    internal static bool Loose(EnumBlockMaterial m)=>Repose(m)>0;
    internal static double Friction(EnumBlockMaterial m)=>Loose(m)?Repose(m):.5;
}
