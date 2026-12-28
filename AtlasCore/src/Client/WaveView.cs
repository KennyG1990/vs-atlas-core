using System;
using System.Collections.Generic;
using System.Reflection;
using AtlasCore.Net;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using HarmonyLib;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Client
{
    /// <summary>
    /// Client-side ocean wave renderer synchronized 1:1 with the server's <see cref="Waves"/> formula.
    /// Injects camera-relative 64-bit pre-folded wave displacement and analytic slope normals into Vintage Story's
    /// native <c>Chunkliquid</c> and <c>Chunkliquiddepth</c> vertex shaders alongside a bilinearly filtered 64x64
    /// exposure texture (<c>atlasWaveMask</c>) computed from the same <see cref="Waves.Exposure"/> depth/fetch logic,
    /// achieving zero extra draw calls, zero shore cracks, smooth distant feathering, and sub-millimeter parity at X = 512,000.
    /// </summary>
    internal sealed class WaveView : IRenderer
    {
        const int MaskSize = 64;
        const int MaskStride = 4;                  // 64 * 4 = 256 blocks coverage centered on camera
        internal const int MaskTexUnit = 14;       // dedicated unit for atlasWaveMask so vanilla sampler units 0..N are never shifted
        const int UploadTexUnit = 15;              // dedicated unit for texture creation/upload so Texture0 is never clobbered
        const string Marker = "atlasWaveData";

        readonly ICoreClientAPI capi;
        readonly Motion motion;
        readonly float[] gpuWaveData = new float[24];
        readonly byte[] maskPixels = new byte[MaskSize * MaskSize];
        readonly byte[] maskScratch = new byte[MaskSize * MaskSize];
        readonly Vec4f maskOriginUniform = new(0, 0, 1f / (MaskSize * MaskStride), 0f);

        Land clientLand;
        Harmony harmony;
        IShaderProgram liquidProg, liquidDepthProg;
        string origLiquidVsh, origLiquidDepthVsh;
        bool shadersPatched, shaderWarned, bindWarned;
        int maskTexId;
        int maskOriginX = int.MinValue, maskOriginZ = int.MinValue;
        int scanRow, warmupRows;
        double windX, windZ, waveScale = 1.0;
        bool hasServerSea;
        WaveFrame currentFrame;

        static WaveView active;
        static readonly FieldInfo uniformLocationsField = AccessTools.Field("Vintagestory.Client.NoObf.ShaderProgramBase:uniformLocations");
        static readonly FieldInfo textureLocationsField = AccessTools.Field("Vintagestory.Client.NoObf.ShaderProgramBase:textureLocations");
        static readonly FieldInfo programIdField = AccessTools.Field("Vintagestory.Client.NoObf.ShaderProgramBase:ProgramId");

        public double RenderOrder => -0.2;
        public int RenderRange => 9999;

        public WaveFrame CurrentFrame => currentFrame;
        public Land ClientLand => clientLand ??= (capi.World != null ? new Land(capi.World) : null);
        internal bool ShadersPatched => shadersPatched;
        internal int LastBindCount { get; private set; }
        internal string LastBindError { get; private set; }

        public WaveView(ICoreClientAPI capi, Motion motion)
        {
            this.capi = capi;
            this.motion = motion;
            active = this;
            capi.Event.RegisterRenderer(this, EnumRenderStage.Before, "atlasphysics-waves");
            capi.Event.LevelFinalize += OnLevelReady;
            capi.Event.ReloadShader += OnReloadShader;
            InstallHook();
        }

        void InstallHook()
        {
            try
            {
                var spType = Type.GetType("Vintagestory.Client.NoObf.ShaderProgramBase, VintagestoryLib");
                var useMethod = spType?.GetMethod("Use", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (useMethod == null) return;
                harmony = new Harmony("atlasphysics.waves");
                harmony.Patch(useMethod, postfix: new HarmonyMethod(typeof(WaveView), nameof(AfterShaderUse)));
            }
            catch (Exception ex)
            {
                capi.Logger.Warning("[atlasphysics] WaveView could not hook ShaderProgramBase.Use: " + ex.Message);
            }
        }

        static void AfterShaderUse(object __instance)
        {
            var self = active;
            if (self == null || !self.shadersPatched || self.maskTexId == 0) return;
            if (!ReferenceEquals(__instance, self.liquidProg) && !ReferenceEquals(__instance, self.liquidDepthProg)) return;
            if (__instance is not IShaderProgram prog) return;
            try
            {
                // Recompute camera-relative folded phases and mask origin against the live current-frame CameraPos
                // so waves never lag behind Chunkliquid's own current-frame origin uniform by 1 frame.
                var cam = self.capi.World?.Player?.Entity?.CameraPos;
                if (cam != null && self.currentFrame.Active && self.maskOriginX != int.MinValue)
                {
                    Waves.FillGpuData(in self.currentFrame, cam.X, cam.Z, self.gpuWaveData);
                    self.maskOriginUniform.X = (float)(self.maskOriginX - cam.X);
                    self.maskOriginUniform.Y = (float)(self.maskOriginZ - cam.Z);
                    self.maskOriginUniform.Z = 1f / (MaskSize * MaskStride);
                    self.maskOriginUniform.W = 1f;
                }
                if (prog.HasUniform("atlasWaveData")) prog.Uniforms4("atlasWaveData", Waves.Count, self.gpuWaveData);
                if (prog.HasUniform("atlasWaveMaskOrigin")) prog.Uniform("atlasWaveMaskOrigin", self.maskOriginUniform);
                if (prog.HasUniform("atlasWaveMask"))
                {
                    prog.BindTexture2D("atlasWaveMask", self.maskTexId, MaskTexUnit);
                    GL.ActiveTexture(TextureUnit.Texture0);
                }
                self.LastBindCount++;
            }
            catch (Exception ex)
            {
                self.LastBindError = ex.Message;
                if (!self.bindWarned)
                {
                    self.bindWarned = true;
                    self.capi.Logger.Warning("[atlasphysics] WaveView uniform bind error: " + ex.Message);
                }
            }
        }

        public void Receive(AtlasSeaPacket pkt)
        {
            if (pkt == null) return;
            motion?.HearTime(pkt.Time);
            windX = double.IsFinite(pkt.WindX) ? pkt.WindX : 0.0;
            windZ = double.IsFinite(pkt.WindZ) ? pkt.WindZ : 0.0;
            waveScale = double.IsFinite(pkt.Scale) ? System.Math.Clamp(pkt.Scale, 0.0, 2.5) : 1.0;
            hasServerSea = true;
        }

        void OnLevelReady() => PatchShaders();
        bool OnReloadShader() { PatchShaders(); return true; }

        internal void PatchShaders()
        {
            shadersPatched = false;
            try
            {
                liquidProg = capi.Shader.GetProgram((int)EnumShaderProgram.Chunkliquid);
                liquidDepthProg = capi.Shader.GetProgram((int)EnumShaderProgram.Chunkliquiddepth);
                if (liquidProg?.VertexShader == null || liquidDepthProg?.VertexShader == null) return;

                bool okMain = InjectShader(liquidProg, isDepthOnly: false, ref origLiquidVsh);
                bool okDepth = InjectShader(liquidDepthProg, isDepthOnly: true, ref origLiquidDepthVsh);
                shadersPatched = okMain && okDepth;
                if (!shadersPatched && !shaderWarned)
                {
                    shaderWarned = true;
                    capi.Logger.Warning("[atlasphysics] WaveView fell back to vanilla water shader (non-standard liquid shader code).");
                }
            }
            catch (Exception ex)
            {
                if (!shaderWarned)
                {
                    shaderWarned = true;
                    capi.Logger.Warning("[atlasphysics] WaveView shader patch skipped: " + ex.Message);
                }
                shadersPatched = false;
            }
        }

        internal static string PatchShaderSource(string code, bool isDepthOnly)
        {
            if (string.IsNullOrEmpty(code)) return null;
            if (code.Contains(Marker, StringComparison.Ordinal)) return code;

            int mainIdx = code.IndexOf("void main", StringComparison.Ordinal);
            if (mainIdx < 0) return null;
            int warpIdx = code.IndexOf("applyLiquidWarping", mainIdx, StringComparison.Ordinal);
            if (warpIdx < 0) return null;
            int warpEnd = code.IndexOf('\n', warpIdx);
            if (warpEnd < 0) return null;
            // Walk past the closing brace of the applyLiquidWarping if/else block.
            int closeBrace = code.IndexOf('}', warpEnd);
            if (closeBrace < 0) return null;
            if (!isDepthOnly)
            {
                int elseCheck = code.IndexOf("else if", closeBrace, System.Math.Min(40, code.Length - closeBrace), StringComparison.Ordinal);
                if (elseCheck >= 0)
                {
                    int elseClose = code.IndexOf('}', elseCheck);
                    if (elseClose >= 0) closeBrace = elseClose;
                }
            }

            const string uniforms = "\nuniform vec4 atlasWaveData[6];\nuniform vec4 atlasWaveMaskOrigin;\nuniform sampler2D atlasWaveMask;\n";
            const string displace = @"
	float atlasDhDx = 0.0;
	float atlasDhDz = 0.0;
	bool atlasWaved = false;
	if (atlasWaveMaskOrigin.w > 0.5 && (waterFlagsIn & 1) == 1 && (waterFlagsIn & LiquidIsLavaBitMask) == 0 && (waterFlagsIn & LiquidWeakWaveBitMask) == 0 && dot(flowVector, flowVector) < 0.0001 && unpackNormal(renderFlags).y > 0.5) {
		vec2 atlasRelXz = xyz.xz + origin.xz;
		vec2 atlasMuv = (atlasRelXz - atlasWaveMaskOrigin.xy) * atlasWaveMaskOrigin.z;
		if (atlasMuv.x > 0.0 && atlasMuv.x < 1.0 && atlasMuv.y > 0.0 && atlasMuv.y < 1.0) {
			float atlasEdge = min(min(atlasMuv.x, 1.0 - atlasMuv.x), min(atlasMuv.y, 1.0 - atlasMuv.y));
			float atlasMask = texture(atlasWaveMask, atlasMuv).r * smoothstep(0.0, 0.08, atlasEdge);
			if (atlasMask > 0.002) {
				float atlasWh = 0.0;
				for (int wi = 0; wi < 6; wi++) {
					vec4 wd = atlasWaveData[wi];
					float ph = wd.x * atlasRelXz.x + wd.y * atlasRelXz.y + wd.w;
					float a = wd.z * atlasMask;
					atlasWh += a * sin(ph);
					float c = a * cos(ph);
					atlasDhDx += c * wd.x;
					atlasDhDz += c * wd.y;
				}
				// Crossfade out vanilla liquid warp as exposure rises so open-sea vertices match server Waves.Height 1:1.
				worldPos.y = mix(worldPos.y, xyz.y + origin.y, atlasMask) + atlasWh;
				atlasWaved = true;
			}
		}
	}
";
            string patched = code.Insert(closeBrace + 1, displace);
            patched = patched.Insert(mainIdx, uniforms);

            if (!isDepthOnly)
            {
                const string normTarget = "fragNormal = unpackNormal(renderFlags);";
                int normIdx = patched.IndexOf(normTarget, StringComparison.Ordinal);
                if (normIdx >= 0)
                {
                    patched = patched.Insert(normIdx + normTarget.Length,
                        "\n\tif (atlasWaved) { fragNormal = normalize(vec3(-atlasDhDx, 1.0, -atlasDhDz)); }\n");
                }
            }
            return patched;
        }

        static void ResetProgramLocationsBeforeRecompile(IShaderProgram prog)
        {
            // ShaderProgram.Compile() does not clear textureLocations before collectUniformNames();
            // clearing both dictionaries guarantees clean uniform/sampler re-discovery before we restore exact vanilla units.
            if (uniformLocationsField?.GetValue(prog) is Dictionary<string, int> uLoc) uLoc.Clear();
            if (textureLocationsField?.GetValue(prog) is Dictionary<string, int> tLoc) tLoc.Clear();
        }

        internal static void RestoreVanillaTextureUnits(Dictionary<string, int> tLoc, Dictionary<string, int> origTexLocs)
        {
            if (tLoc == null) return;
            var used = new HashSet<int>();
            if (origTexLocs != null && origTexLocs.Count > 0)
            {
                foreach (var kv in origTexLocs)
                {
                    if (kv.Key == "atlasWaveMask") continue;
                    if (tLoc.ContainsKey(kv.Key)) { tLoc[kv.Key] = kv.Value; used.Add(kv.Value); }
                }
            }
            int next = 0;
            var keys = new List<string>(tLoc.Keys);
            foreach (var k in keys)
            {
                if (k == "atlasWaveMask" || (origTexLocs != null && origTexLocs.ContainsKey(k))) continue;
                while (used.Contains(next) || next == MaskTexUnit) next++;
                tLoc[k] = next++;
            }
            if (tLoc.ContainsKey("atlasWaveMask")) tLoc["atlasWaveMask"] = MaskTexUnit;
        }

        bool InjectShader(IShaderProgram prog, bool isDepthOnly, ref string backup)
        {
            string code = prog.VertexShader.Code;
            if (string.IsNullOrEmpty(code)) return false;
            if (code.Contains(Marker, StringComparison.Ordinal)) return true;

            string patched = PatchShaderSource(code, isDepthOnly);
            if (string.IsNullOrEmpty(patched)) return false;

            backup = code;
            int oldProgId = programIdField?.GetValue(prog) is int pid ? pid : 0;
            Dictionary<string, int> origTexLocs = null;
            if (textureLocationsField?.GetValue(prog) is Dictionary<string, int> preTexLocs && preTexLocs.Count > 0)
                origTexLocs = new Dictionary<string, int>(preTexLocs);

            prog.VertexShader.Code = patched;
            ResetProgramLocationsBeforeRecompile(prog);
            if (!prog.Compile())
            {
                prog.VertexShader.Code = backup;
                ResetProgramLocationsBeforeRecompile(prog);
                prog.Compile();
                if (origTexLocs != null && textureLocationsField?.GetValue(prog) is Dictionary<string, int> rbLoc)
                    RestoreVanillaTextureUnits(rbLoc, origTexLocs);
                return false;
            }
            if (textureLocationsField?.GetValue(prog) is Dictionary<string, int> postTexLocs)
                RestoreVanillaTextureUnits(postTexLocs, origTexLocs);
            int newProgId = programIdField?.GetValue(prog) is int npid ? npid : 0;
            if (oldProgId != 0 && oldProgId != newProgId)
            {
                try { GL.DeleteProgram(oldProgId); } catch { }
            }
            return true;
        }

        void EnsureMaskTexture()
        {
            if (maskTexId != 0) return;
            maskTexId = GL.GenTexture();
            GL.ActiveTexture(TextureUnit.Texture0 + UploadTexUnit);
            GL.BindTexture(TextureTarget.Texture2D, maskTexId);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            // MaskSize=64 is 4-byte aligned so default UnpackAlignment=4 works with zero GL state mutation.
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.R8, MaskSize, MaskSize, 0, PixelFormat.Red, PixelType.UnsignedByte, maskPixels);
            GL.BindTexture(TextureTarget.Texture2D, 0);
            GL.ActiveTexture(TextureUnit.Texture0);
        }

        public void OnRenderFrame(float dt, EnumRenderStage stage)
        {
            var me = capi.World?.Player?.Entity;
            if (me == null) return;
            var cam = me.CameraPos;
            if (!hasServerSea)
            {
                int rx = (int)System.Math.Floor(cam.X), rz = (int)System.Math.Floor(cam.Z);
                int rainY = capi.World.BlockAccessor.GetRainMapHeightAt(rx, rz);
                double skyY = System.Math.Min(capi.World.BlockAccessor.MapSizeY - 2, System.Math.Max(cam.Y, rainY + 2));
                var w = capi.World.BlockAccessor.GetWindSpeedAt(new Vec3d(cam.X, skyY, cam.Z));
                windX = w.X * Air.StiffWind;
                windZ = w.Z * Air.StiffWind;
            }

            double t = motion != null && hasServerSea ? motion.PlayTime : capi.World.ElapsedMilliseconds * 0.001;
            currentFrame = Waves.BuildFrame(t, windX, windZ, waveScale);
            Waves.FillGpuData(in currentFrame, cam.X, cam.Z, gpuWaveData);

            if (currentFrame.Active)
            {
                clientLand ??= new Land(capi.World);
                clientLand.Begin(dt);
                RideLocalSwimmer(me, dt);
            }

            if (!shadersPatched) return;
            EnsureMaskTexture();
            if (!currentFrame.Active)
            {
                maskOriginUniform.W = 0f;
                return;
            }

            int halfSpan = (MaskSize * MaskStride) / 2;
            int wantOx = ((int)System.Math.Floor(cam.X) - halfSpan) & ~(MaskStride - 1);
            int wantOz = ((int)System.Math.Floor(cam.Z) - halfSpan) & ~(MaskStride - 1);
            int seaLvl = capi.World.SeaLevel;
            int seaHi = System.Math.Min(capi.World.BlockAccessor.MapSizeY - 2, System.Math.Max((int)System.Math.Floor(cam.Y) + 32, seaLvl + 24));
            int seaLo = System.Math.Max(1, System.Math.Min((int)System.Math.Floor(cam.Y) - 48, seaLvl - 16));

            byte SampleCell(int gx, int gz)
            {
                int wx = maskOriginX + gx * MaskStride + MaskStride / 2;
                int wz = maskOriginZ + gz * MaskStride + MaskStride / 2;
                int sy = clientLand.Wettest(wx, wz, seaHi, seaLo);
                if (sy < 2) return 0;
                double exp = Waves.Exposure(clientLand, wx, sy, wz, currentFrame.WindDirX, currentFrame.WindDirZ);
                return (byte)System.Math.Clamp((int)System.Math.Round(exp * 255.0), 0, 255);
            }

            bool moved = maskOriginX != wantOx || maskOriginZ != wantOz;
            if (moved)
            {
                int shiftX = maskOriginX == int.MinValue ? MaskSize : (wantOx - maskOriginX) / MaskStride;
                int shiftZ = maskOriginZ == int.MinValue ? MaskSize : (wantOz - maskOriginZ) / MaskStride;
                maskOriginX = wantOx;
                maskOriginZ = wantOz;
                if (System.Math.Abs(shiftX) >= MaskSize || System.Math.Abs(shiftZ) >= MaskSize)
                {
                    // Spread initial / post-teleport fill over 8 frames (8 rows/frame) to avoid a 4,096-cell synchronous frame hitch.
                    Array.Clear(maskPixels, 0, maskPixels.Length);
                    scanRow = 0;
                    warmupRows = MaskSize;
                }
                else
                {
                    // Shift existing texels in place with zero spatial swim and recompute only newly exposed edge strips.
                    Array.Copy(maskPixels, maskScratch, maskPixels.Length);
                    for (int gz = 0; gz < MaskSize; gz++)
                    {
                        int srcZ = gz + shiftZ;
                        int dstRow = gz * MaskSize;
                        bool zIn = srcZ >= 0 && srcZ < MaskSize;
                        int srcRow = srcZ * MaskSize;
                        for (int gx = 0; gx < MaskSize; gx++)
                        {
                            int srcX = gx + shiftX;
                            maskPixels[dstRow + gx] = (zIn && srcX >= 0 && srcX < MaskSize) ? maskScratch[srcRow + srcX] : SampleCell(gx, gz);
                        }
                    }
                }
            }

            int rowsThisFrame = warmupRows > 0 ? 8 : (moved ? 0 : 4);
            for (int r = 0; r < rowsThisFrame; r++)
            {
                int gz = scanRow;
                scanRow = (scanRow + 1) & (MaskSize - 1);
                if (warmupRows > 0) warmupRows--;
                int rowBase = gz * MaskSize;
                for (int gx = 0; gx < MaskSize; gx++)
                    maskPixels[rowBase + gx] = SampleCell(gx, gz);
            }

            GL.ActiveTexture(TextureUnit.Texture0 + UploadTexUnit);
            GL.BindTexture(TextureTarget.Texture2D, maskTexId);
            GL.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, MaskSize, MaskSize, PixelFormat.Red, PixelType.UnsignedByte, maskPixels);
            GL.BindTexture(TextureTarget.Texture2D, 0);
            GL.ActiveTexture(TextureUnit.Texture0);

            maskOriginUniform.X = (float)(maskOriginX - cam.X);
            maskOriginUniform.Y = (float)(maskOriginZ - cam.Z);
            maskOriginUniform.Z = 1f / (MaskSize * MaskStride);
            maskOriginUniform.W = 1f;
        }

        void RideLocalSwimmer(EntityPlayer me, float dt)
        {
            if (capi.IsGamePaused || dt <= 0 || dt > 0.1f || !me.Alive || me.MountedOn != null || me.Pos.Dimension != 0) return;
            if (!me.Swimming && !me.FeetInLiquid) return;
            var wd = capi.World.Player?.WorldData;
            if (wd != null && (wd.CurrentGameMode == EnumGameMode.Spectator || wd.FreeMove)) return;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg != null && (reg.EntityCarriers.ContainsKey(me.EntityId) || reg.SpanCarriers.ContainsKey(me.EntityId))) return;
            if (RopeHands.Client.ContainsKey(me.EntityId)) return;

            int ix = (int)System.Math.Floor(me.Pos.X), iy = (int)System.Math.Floor(me.Pos.Y), iz = (int)System.Math.Floor(me.Pos.Z);
            int sy = clientLand.Wettest(ix, iz, iy + 2, iy - 2);
            if (sy < 2 || me.Pos.Y < sy - 0.65 || me.Pos.Y > sy + 1.65) return;
            double headY = me.Pos.Y + System.Math.Clamp(me.SelectionBox?.Y2 ?? 1.7, 0.5, 2.0);
            if (clientLand.Wet(ix, (int)System.Math.Floor(headY + 0.35), iz)) return;

            double exp = Waves.Exposure(clientLand, ix, sy, iz, currentFrame.WindDirX, currentFrame.WindDirZ);
            if (exp <= 0.05) return;
            Waves.Sample(in currentFrame, me.Pos.X, me.Pos.Z, exp, out double wh, out double wvy, out double wvx, out double wvz);
            double targetY = sy + 0.55 + wh;
            double wantVy = System.Math.Clamp((targetY - me.Pos.Y) * 2.0 + wvy * 0.60, -2.2, 2.2);
            double curVy = me.Pos.Motion.Y * 60.0;
            double dvY = System.Math.Clamp((wantVy - curVy) * System.Math.Min(1.0, dt * 5.0), -1.4, 1.4);
            double dvX = System.Math.Clamp(wvx * 0.10 * dt, -0.25, 0.25);
            double dvZ = System.Math.Clamp(wvz * 0.10 * dt, -0.25, 0.25);
            if (!double.IsFinite(dvX) || !double.IsFinite(dvY) || !double.IsFinite(dvZ)) return;
            me.Pos.Motion.Add(dvX / 60.0, dvY / 60.0, dvZ / 60.0);
        }

        public void Dispose()
        {
            if (ReferenceEquals(active, this)) active = null;
            capi.Event.UnregisterRenderer(this, EnumRenderStage.Before);
            capi.Event.LevelFinalize -= OnLevelReady;
            capi.Event.ReloadShader -= OnReloadShader;
            try { harmony?.UnpatchAll("atlasphysics.waves"); } catch { }
            if (maskTexId != 0)
            {
                try { GL.DeleteTexture(maskTexId); } catch { }
                maskTexId = 0;
            }
            if (shadersPatched)
            {
                try
                {
                    if (liquidProg?.VertexShader != null && !string.IsNullOrEmpty(origLiquidVsh))
                    {
                        liquidProg.VertexShader.Code = origLiquidVsh;
                        ResetProgramLocationsBeforeRecompile(liquidProg);
                        liquidProg.Compile();
                    }
                    if (liquidDepthProg?.VertexShader != null && !string.IsNullOrEmpty(origLiquidDepthVsh))
                    {
                        liquidDepthProg.VertexShader.Code = origLiquidDepthVsh;
                        ResetProgramLocationsBeforeRecompile(liquidDepthProg);
                        liquidDepthProg.Compile();
                    }
                }
                catch { }
            }
        }
    }
}
