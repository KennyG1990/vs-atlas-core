using System;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasDemoPropulsion
{
    public sealed class DemoThrusterProvider : IForceProvider
    {
        public string ProviderId => "atlasdemo.thruster";
        public double ThrustFactor { get; set; } = 0.0;

        public void ApplyForces(ISubGridBody body, double dt, ICoreServerAPI sapi)
        {
            if (body == null || body.IsAnchored || ThrustFactor <= 0.0) return;
            if (!body.Tags.TryGetValue("propulsion", out var mode) || mode != "demo") return;
            // Gently propel tagged crafts forward along +X (demonstrates cross-mod live code hot-reload).
            double targetSpeed = 3.5 * ThrustFactor;
            if (body.LinearVelocity.X < targetSpeed)
                body.AddForce(new Vec3d(body.Mass * 2.5 * ThrustFactor, 0.0, 0.0));
        }
    }

    public sealed class AtlasDemoSystem : ModSystem
    {
        readonly DemoThrusterProvider thruster = new();
        IAtlasPhysicsApi atlasApi;

        public override double ExecuteOrder() => 0.25;

        public override void StartServerSide(ICoreServerAPI api)
        {
            atlasApi = api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) ? raw as IAtlasPhysicsApi : null;
            atlasApi?.RegisterForceProvider(thruster);

            api.ChatCommands.Create("atlasdemo")
                .WithDescription("Inspect or tune Atlas Demo Propulsion thrust.")
                .RequiresPrivilege(Privilege.chat)
                .BeginSubCommand("status")
                    .HandleWith(_ =>
                    {
                        bool connected = atlasApi != null;
                        return TextCommandResult.Success($"[atlasdemo] connected={connected} thrust={thruster.ThrustFactor:0.00} bodies={atlasApi?.GetAllBodies().Count ?? 0}");
                    })
                .EndSubCommand()
                .BeginSubCommand("thrust")
                    .WithArgs(api.ChatCommands.Parsers.Word("factor"))
                    .HandleWith(args =>
                    {
                        if (!double.TryParse((string)args[0], out double f))
                            return TextCommandResult.Error("Give a numeric factor");
                        thruster.ThrustFactor = Math.Clamp(f, 0.0, 5.0);
                        return TextCommandResult.Success($"[atlasdemo] thrust={thruster.ThrustFactor:0.00}");
                    })
                .EndSubCommand();
        }

        public override void Dispose()
        {
            atlasApi?.UnregisterForceProvider(thruster.ProviderId);
            base.Dispose();
        }
    }
}
