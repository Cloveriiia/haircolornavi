#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT && AC_CHCT_NDMF_PRESENT
using System.Collections.Generic;
using System.Linq;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace AtelierCloveria.CustomHairColorTool
{
    sealed class HairStrandGlowState
    {
        public readonly List<HairStrandGlowPlan> Plans = new List<HairStrandGlowPlan>();
    }

    sealed class HairStrandGlowPlan
    {
        public string Prefix;
        public Texture2D Black;
        public Texture HairMap;
        public List<StrandIsland> Islands;
        public HashSet<ObjectReference> Maps;
    }

    sealed class HairStrandGlowFindPass : Pass<HairStrandGlowFindPass>
    {
        public override string DisplayName => "毛の筋を残す発光マップを控える";

        protected override void Execute(BuildContext context)
        {
            var leftCopies = context.GetState<HairSeamCutState>().OriginalOf;
            foreach (var plan in context.GetState<HairStrandGlowState>().Plans)
                plan.Maps = new HashSet<ObjectReference>(leftCopies.Where(x => x.Value == plan.Black).Select(x => x.Key).Append(plan.Black).Select(t => ObjectRegistry.GetReference(t)));
        }
    }

    sealed class HairStrandGlowPass : Pass<HairStrandGlowPass>
    {
        public override string DisplayName => "光に毛の筋を残す";

        protected override void Execute(BuildContext context)
        {
            var plans = context.GetState<HairStrandGlowState>().Plans;
            if (plans.Count == 0) return;
            var leftCopies = context.GetState<HairSeamCutState>().OriginalOf;
            var materials = context.AvatarRootObject.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToList();
            foreach (var plan in plans)
            {
                var maps = materials.Where(m => m.HasProperty(plan.Prefix + "Map")).Select(m => m.GetTexture(plan.Prefix + "Map")).OfType<Texture2D>()
                    .Distinct().Where(t => t != plan.Black && !leftCopies.ContainsKey(t) && plan.Maps.Contains(ObjectRegistry.GetReference(t))).ToList();
                if (maps.Count == 0) continue;
                var strands = HairStrandGlow.PaintStrands(plan.HairMap, plan.Islands, plan.Black.width);
                foreach (var map in maps)
                {
                    var baked = HairStrandGlow.Bake(map, strands);
                    context.AssetSaver.SaveAsset(baked);
                    ObjectRegistry.RegisterReplacedObject(map, baked);
                    foreach (var m in materials)
                        foreach (var p in m.GetTexturePropertyNames())
                            if (m.GetTexture(p) == map) m.SetTexture(p, baked);
                }
                strands.Release();
                Object.DestroyImmediate(strands);
            }
        }
    }

    static class HairStrandGlow
    {
        public const float MainStrength = 0.6f;
        public const float BrightnessGain = 1.15f;
        const float NoiseSigma = 1f / 2048f;
        const float AlongSigma = 4f / 2048f;
        const float AcrossSigma = 6f / 2048f;
        const float LongIsland = 2f;
        const int DirectionPass = 0, LumaPass = 1, BlurPass = 2, StrandPass = 3, ApplyPass = 4;

        static Material s_mat;

        static Material Mat
        {
            get
            {
                if (s_mat == null) s_mat = new Material(Shader.Find("Hidden/AtelierCloveria/HairStrandGlow")) { hideFlags = HideFlags.HideAndDontSave };
                return s_mat;
            }
        }

        public static void Keep(BuildContext context, HairGlowSetting s, IEnumerable<Renderer> renderers, Dictionary<Texture2D, HashSet<Material>> materialsOf)
        {
            foreach (var kv in materialsOf)
            {
                var hairMap = HairMapOf(kv.Value.First());
                if (hairMap == null) continue;
                context.GetState<HairStrandGlowState>().Plans.Add(new HairStrandGlowPlan
                {
                    Prefix = s.EmissionPrefix,
                    Black = kv.Key,
                    HairMap = hairMap,
                    Islands = StrandPicker.BuildStrandIslands(renderers, kv.Value),
                });
            }
        }

        public static Texture HairMapOf(Material m) => m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;

        public static RenderTexture PaintStrands(Texture hairMap, List<StrandIsland> islands, int size)
        {
            RenderTexture Temporary(RenderTextureFormat format)
            {
                var rt = RenderTexture.GetTemporary(size, size, 0, format, RenderTextureReadWrite.Linear);
                rt.wrapMode = TextureWrapMode.Repeat;
                rt.filterMode = format == RenderTextureFormat.RGHalf ? FilterMode.Point : FilterMode.Bilinear;
                return rt;
            }
            var dir = Temporary(RenderTextureFormat.RGHalf);
            var luma = Temporary(RenderTextureFormat.RFloat);
            var smooth = Temporary(RenderTextureFormat.RFloat);
            var strands = new RenderTexture(size, size, 0, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear) { name = "HairStrands", hideFlags = HideFlags.HideAndDontSave };
            var prev = RenderTexture.active;
            PaintDirections(dir, islands);
            Mat.SetTexture("_DirTex", dir);
            Mat.SetInt("_SourceSRGB", hairMap.isDataSRGB ? 1 : 0);
            Graphics.Blit(hairMap, luma, Mat, LumaPass);
            void Blur(RenderTexture from, RenderTexture to, float sigma, int along, int pass)
            {
                Mat.SetFloat("_Sigma", sigma * size);
                Mat.SetInt("_Along", along);
                Graphics.Blit(from, to, Mat, pass);
            }
            Blur(luma, smooth, NoiseSigma, 0, BlurPass);
            Blur(smooth, luma, AlongSigma, 1, BlurPass);
            Blur(luma, strands, AcrossSigma, 0, StrandPass);
            RenderTexture.active = prev;
            foreach (var rt in new[] { dir, luma, smooth })
            {
                rt.wrapMode = TextureWrapMode.Clamp;
                rt.filterMode = FilterMode.Bilinear;
                RenderTexture.ReleaseTemporary(rt);
            }
            return strands;
        }

        static void PaintDirections(RenderTexture rt, List<StrandIsland> islands)
        {
            RenderTexture.active = rt;
            GL.Clear(false, true, new Color(0f, 1f, 0f, 1f));
            GL.PushMatrix();
            GL.LoadOrtho();
            Mat.SetPass(DirectionPass);
            var turned = islands.Select(i => (uv: i.TriUv, dir: Direction(i.TriUv))).Where(x => x.dir != Vector2.up).ToList();
            foreach (var shift in HairColorCore.GlowEdgeShifts(rt.width, rt.height).Reverse())
            {
                GL.Begin(GL.TRIANGLES);
                foreach (var (uv, dir) in turned)
                    for (var i = 0; i < uv.Length; i++)
                    {
                        var p = uv[i] - HairUvWrap.TileOf(uv, i) + shift;
                        GL.MultiTexCoord2(0, dir.x, dir.y);
                        GL.Vertex3(p.x, p.y, 0f);
                    }
                GL.End();
            }
            GL.PopMatrix();
        }

        static Vector2 Direction(Vector2[] uv)
        {
            var total = 0f;
            var center = Vector2.zero;
            var tris = new List<(Vector2 mid, float area)>(uv.Length / 3);
            for (var i = 0; i + 2 < uv.Length; i += 3)
            {
                Vector2 a = uv[i + 1] - uv[i], b = uv[i + 2] - uv[i];
                var t = (mid: (uv[i] + uv[i + 1] + uv[i + 2]) / 3f, area: Mathf.Abs(a.x * b.y - a.y * b.x) / 2f);
                tris.Add(t);
                center += t.mid * t.area;
                total += t.area;
            }
            if (total <= 0f) return Vector2.up;
            center /= total;
            float xx = 0f, yy = 0f, xy = 0f;
            foreach (var (mid, area) in tris)
            {
                var d = mid - center;
                xx += d.x * d.x * area;
                yy += d.y * d.y * area;
                xy += d.x * d.y * area;
            }
            float half = (xx + yy) / 2f, spread = Mathf.Sqrt((xx - yy) * (xx - yy) / 4f + xy * xy);
            if (half + spread < LongIsland * LongIsland * (half - spread)) return Vector2.up;
            var angle = Mathf.Atan2(2f * xy, xx - yy) / 2f;
            return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }

        static void Draw(Texture map, Texture strands, RenderTexture to)
        {
            var prev = RenderTexture.active;
            var prevSrgb = GL.sRGBWrite;
            GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear;
            Mat.SetTexture("_StrandTex", strands);
            Graphics.Blit(map, to, Mat, ApplyPass);
            GL.sRGBWrite = prevSrgb;
            RenderTexture.active = prev;
        }

        public static void Overlay(RenderTexture map, RenderTexture strands)
        {
            var rt = RenderTexture.GetTemporary(map.width, map.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Draw(map, strands, rt);
            Graphics.CopyTexture(rt, map);
            RenderTexture.ReleaseTemporary(rt);
        }

        public static Texture2D Bake(Texture2D map, RenderTexture strands)
        {
            var rt = RenderTexture.GetTemporary(map.width, map.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Draw(map, strands, rt);
            var baked = new Texture2D(map.width, map.height, TextureFormat.RGBA32, map.mipmapCount > 1, false)
            {
                name = map.name, wrapModeU = map.wrapModeU, wrapModeV = map.wrapModeV, filterMode = map.filterMode, anisoLevel = map.anisoLevel, mipMapBias = map.mipMapBias,
            };
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            baked.ReadPixels(new Rect(0, 0, map.width, map.height), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            baked.Apply(true);
            if (GraphicsFormatUtility.IsCompressedFormat(map.format)) EditorUtility.CompressTexture(baked, map.format, TextureCompressionQuality.Normal);
            baked.Apply(false, true);
            var so = new SerializedObject(baked);
            so.FindProperty("m_StreamingMipmaps").boolValue = map.streamingMipmaps;
            so.ApplyModifiedPropertiesWithoutUndo();
            return baked;
        }
    }
}
#endif
#endif
