using System;
using System.Linq;
using AtlasCore.Net;
using AtlasCore.Runtime;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace AtlasCore.Client
{
    /// <summary>
    /// Interactive client-side physics inspector & action window (Alt+G or .atlasclient ui).
    /// Drives real AtlasClientActionPacket round-trips to dedicated or single-player servers.
    /// </summary>
    internal sealed class AtlasInspectorDialog : GuiDialog
    {
        readonly SubGridRenderer renderer;
        readonly Func<IClientNetworkChannel> netProvider;
        readonly Func<int> lagProvider;
        string lastRenderedText = "";

        public override string ToggleKeyCombinationCode => "atlasphysics-inspector";

        public AtlasInspectorDialog(
            ICoreClientAPI capi,
            SubGridRenderer renderer,
            Func<IClientNetworkChannel> netProvider,
            Func<int> lagProvider) : base(capi)
        {
            this.renderer = renderer;
            this.netProvider = netProvider;
            this.lagProvider = lagProvider;
        }

        public override void OnGuiOpened()
        {
            Compose();
            base.OnGuiOpened();
            capi.Gui.RequestFocus(this);
        }

        public override bool OnEscapePressed() => TryClose();

        public void Refresh()
        {
            if (!IsOpened() || SingleComposer == null) return;
            var text = BuildSummaryText();
            if (text == lastRenderedText) return;
            lastRenderedText = text;
            SingleComposer.GetDynamicText("summary")?.SetNewText(text);
        }

        void Compose()
        {
            ClearComposers();
            ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
            ElementBounds bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bgBounds.BothSizing = ElementSizing.FitToChildren;

            double top = GuiStyle.TitleBarHeight + 8;
            ElementBounds textBounds = ElementBounds.Fixed(0, top, 420, 128);
            ElementBounds btnWireBounds = ElementBounds.Fixed(0, top + 140, 204, 34);
            ElementBounds btnAnchorBounds = ElementBounds.Fixed(216, top + 140, 204, 34);
            ElementBounds btnNudgeBounds = ElementBounds.Fixed(0, top + 182, 204, 34);
            ElementBounds btnCloseBounds = ElementBounds.Fixed(216, top + 182, 204, 34);

            lastRenderedText = BuildSummaryText();

            SingleComposer = capi.Gui
                .CreateCompo("atlasphysics-inspector", dialogBounds)
                .AddShadedDialogBG(bgBounds)
                .AddDialogTitleBar("Atlas Core Physics", () => TryClose())
                .BeginChildElements(bgBounds)
                    .AddDynamicText(lastRenderedText, CairoFont.WhiteSmallText(), textBounds, "summary")
                    .AddSmallButton("Toggle Wireframes", OnToggleWireframes, btnWireBounds, EnumButtonStyle.Normal, "btn-wireframe")
                    .AddSmallButton("Toggle Anchor", OnToggleAnchor, btnAnchorBounds, EnumButtonStyle.Normal, "btn-anchor")
                    .AddSmallButton("Nudge +X", OnNudgeX, btnNudgeBounds, EnumButtonStyle.Normal, "btn-nudge")
                    .AddSmallButton("Close", () => TryClose(), btnCloseBounds, EnumButtonStyle.Normal, "btn-close")
                .EndChildElements()
                .Compose();
        }

        string BuildSummaryText()
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            int bodies = reg?.Bodies.Count ?? 0;
            int joints = reg?.Joints.GetAllHandles().Count ?? 0;
            int lag = lagProvider?.Invoke() ?? 0;
            var target = reg?.Bodies.Values.OrderBy(b => b.Id).LastOrDefault();
            string targetLine = target == null
                ? "Active grid: none synced"
                : $"Active grid: {target.Name} [{target.Id.ToString("N")[..8]}] blocks={target.BlockCount} anch={target.IsAnchored} sleep={target.IsSleeping} v=({target.LinearVelocity.X:0.00},{target.LinearVelocity.Y:0.00},{target.LinearVelocity.Z:0.00})";
            return $"Atlas Core v0.2.0 ({capi.World.Player?.PlayerName ?? "client"})\n" +
                   $"Synced bodies: {bodies} | Joints: {joints} | Simulated lag: {lag} ms\n" +
                   $"Wireframes: {(renderer.ClientDebugDraw ? "ON" : "OFF")}\n" +
                   targetLine;
        }

        bool OnToggleWireframes()
        {
            renderer.ClientDebugDraw = !renderer.ClientDebugDraw;
            capi.Logger.Notification($"[atlasclient] ui toggle wireframes={renderer.ClientDebugDraw}");
            Refresh();
            return true;
        }

        bool OnToggleAnchor() => SendTargetAction("anchor");

        bool OnNudgeX() => SendTargetAction("nudge");

        bool SendTargetAction(string action)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            var target = reg?.Bodies.Values.OrderBy(b => b.Id).LastOrDefault();
            var net = netProvider?.Invoke();
            if (target == null || net == null)
            {
                capi.Logger.Notification($"[atlasclient] ui action={action} skipped (no target or channel)");
                Refresh();
                return true;
            }
            net.SendPacket(new AtlasClientActionPacket
            {
                Action = action,
                BodyId = target.Id.ToString("N"),
            });
            capi.Logger.Notification($"[atlasclient] ui sent {action} body={target.Id:N}");
            Refresh();
            return true;
        }
    }
}
