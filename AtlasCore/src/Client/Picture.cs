using System;
using System.Collections.Generic;
using AtlasCore.Api;
using AtlasCore.Physics;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace AtlasCore.Client
{
    /// <summary>
    /// A picture of one or more bodies for a window, painted off screen the way the game paints items into its atlas. It takes the pieces that are drawn in the world anyway. A model that nobody has drawn yet it draws once and keeps.
    /// Painting is for when the view changes. Showing the picture costs one rectangle.
    /// </summary>
    public sealed class Picture : IDisposable
    {
        /// <summary>The pieces of a body as they are drawn in the world, or null.</summary>
        internal static System.Func<Guid, GridMesher> Drawn;

        readonly ICoreClientAPI capi;
        readonly Dictionary<Guid, GridMesher> own = new();
        FrameBufferRef into;

        public Picture(ICoreClientAPI capi) => this.capi = capi;

        /// <summary>The texture with the picture in it, 0 before the first one. The picture is <see cref="Wide"/> by <see cref="High"/>, its upper left corner first.</summary>
        public int TextureId => into?.ColorTextureIds[0] ?? 0;
        public int Wide => into?.Width ?? 0;
        public int High => into?.Height ?? 0;

        const double FrameBudgetMs = 9;

        GridMesher Of(SubGridBody body, System.Diagnostics.Stopwatch frame, ref bool builtAny)
        {
            if (Drawn?.Invoke(body.Id) is { } there && there.Of == body)
            {
                if (own.Remove(body.Id, out var stale)) stale.Dispose();
                return there;
            }
            if (!own.TryGetValue(body.Id, out var made) || made.Of != body)
            {
                made?.Dispose();
                own[body.Id] = made = new GridMesher(capi, body);
            }
            double left = System.Math.Max(0, FrameBudgetMs - frame.Elapsed.TotalMilliseconds);
            if (!builtAny || left > 0)
            {
                if (made.Refresh(.35f, left, builtAny)) builtAny = true;
            }
            foreach (var p in made.Parts) { made.Renew(p); p.Update?.Invoke(p, body, .05f); }          // nobody else turns its wheels
            return made;
        }

        /// <summary>
        /// Paints it. Only while windows are being drawn (EnumRenderStage.Ortho, a dialog's OnRenderGUI), on the main thread.
        /// </summary>
        /// <param name="what">The bodies, each with the way from its own space into the common one.</param>
        /// <param name="view">From the common space to the picture: right in pixels, down in pixels, and towards the eye.</param>
        /// <param name="deep">Nothing is further than this before or behind the middle of the picture, in the measure of <paramref name="view"/>.</param>
        /// <param name="light">Where the light comes from, in the common space.</param>
        /// <param name="balloons">Without them whatever hangs in the open air, such as a balloon, is left out.</param>
        /// <param name="bright">Above one: lighter than it stands in the world, for a deck that lies in the shade of a balloon that is left out.</param>
        /// <returns>Everything there is to see is in it. If not, ask again next frame.</returns>
        public bool Paint(int wide, int high, IReadOnlyList<(ISubGridBody Body, float[] Place)> what, float[] view, float deep, Vec3f light, bool balloons = true, float bright = 1)
        {
            var r = capi.Render; var prog = r.CurrentActiveShader; if (prog == null || wide < 1 || high < 1) return false;
            var before = r.CurrentFrameBuffer; bool whole = true, builtAny = false; var frame = System.Diagnostics.Stopwatch.StartNew(); var meshes = new List<(GridMesher Mesher, float[] Place)>();
            foreach (var (b, place) in what) if (b is SubGridBody body && body.BlockCount > 0) { var m = Of(body, frame, ref builtAny); whole &= m.UpToDate; meshes.Add((m, place)); }        // before the picture is begun: drawing a model takes the graphics card's attention
            if (into == null || into.Width != wide || into.Height != high) { Drop(); int depth = GL.GetInteger(GetPName.DepthFunc); into = r.CreateFrameBuffer(Paper(wide, high)); GL.DepthFunc((DepthFunction)depth); }          // making one changes how depths are compared, and every other window of this frame would lose its words
            r.CurrentFrameBuffer = into; r.ClearFrameBuffer(into, new float[] { 0, 0, 0, 0 });
            r.GLDepthMask(true); r.GLEnableDepthTest(); r.GlDisableCullFace(); r.GlToggleBlend(false);

            // The first line of a texture is the lowest of the screen: so the picture is painted upside down, and shown it stands upright.
            var lens = Mat4f.Create(); lens[0] = 2f / wide; lens[5] = 2f / high; lens[10] = -1f / deep; lens[12] = -1; lens[13] = -1;
            prog.UniformMatrix("projectionMatrix", lens); prog.Uniform("rgbaIn", new Vec4f(bright, bright, bright, 1)); prog.Uniform("applyColor", 1); prog.Uniform("noTexture", 0f); prog.Uniform("alphaTest", .1f); prog.Uniform("overlayOpacity", 0f);
            prog.Uniform("normalShaded", 1); prog.Uniform("applyModelMat", 1); prog.Uniform("extraGlow", 0); prog.Uniform("tempGlowMode", 0); prog.Uniform("rgbaGlowIn", new Vec4f(0, 0, 0, 0)); prog.Uniform("lightPosition", light.X, light.Y, light.Z);
            var at = Mat4f.Create(); var own = Mat4f.Create();
            foreach (var (m, place) in meshes)
            {
                Mat4f.Mul(at, view, place); prog.UniformMatrix("modelViewMatrix", at); prog.UniformMatrix("modelMatrix", place);
                foreach (var mesh in m.Meshes) if (mesh is { Disposed: false, Initialized: true }) r.RenderMultiTextureMesh(mesh, "tex2d");
                foreach (var mesh in m.NoCullMeshes) if (mesh is { Disposed: false, Initialized: true }) r.RenderMultiTextureMesh(mesh, "tex2d");
                foreach (var p in m.Parts)
                {
                    if (p.Hidden || p.OpenAir && !balloons || p.Ref is not { Disposed: false, Initialized: true }) continue;
                    Mat4f.Mul(own, place, p.Matrix); prog.UniformMatrix("modelMatrix", own); Mat4f.Mul(own, view, own); prog.UniformMatrix("modelViewMatrix", own); r.RenderMultiTextureMesh(p.Ref, "tex2d");
                }
            }

            // Everything back the way the game's windows expect it.
            prog.Uniform("normalShaded", 0); prog.Uniform("applyModelMat", 0); prog.Uniform("alphaTest", 0f); prog.Uniform("applyColor", 0); prog.Uniform("lightPosition", .7071068f, -.7071068f, 0f);
            r.GlToggleBlend(true); r.CurrentFrameBuffer = before; if (before == null) r.GlViewport(0, 0, r.FrameWidth, r.FrameHeight);
            return whole;
        }

        static FramebufferAttrs Paper(int wide, int high) => new("atlasphysics-picture", wide, high)
        {
            Attachments = new[]
            {
                new FramebufferAttrsAttachment { AttachmentType = EnumFramebufferAttachment.ColorAttachment0, Texture = new RawTexture { Width = wide, Height = high, PixelFormat = EnumTexturePixelFormat.Rgba, PixelInternalFormat = EnumTextureInternalFormat.Rgba8 } },
                new FramebufferAttrsAttachment { AttachmentType = EnumFramebufferAttachment.DepthAttachment, Texture = new RawTexture { Width = wide, Height = high, PixelFormat = EnumTexturePixelFormat.DepthComponent, PixelInternalFormat = EnumTextureInternalFormat.DepthComponent32 } }
            }
        };

        void Drop() { if (into != null) capi.Render.DestroyFrameBuffer(into); into = null; }

        /// <summary>The window closed: gives back the picture and the models that were drawn for it.</summary>
        public void Dispose() { Drop(); foreach (var m in own.Values) m.Dispose(); own.Clear(); }
    }
}
