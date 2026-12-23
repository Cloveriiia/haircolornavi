#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT && AC_CHCT_NDMF_PRESENT
using System.Collections.Generic;
using System.Linq;
using nadena.dev.ndmf;
using net.rs64.TexTransTool.IslandSelector;
using UnityEditor;
using UnityEngine;

namespace AtelierCloveria.CustomHairColorTool
{
    sealed class HairWaveState
    {
        public readonly List<HairWaveLook> Looks = new List<HairWaveLook>();
    }

    struct HairWaveLook
    {
        public string Prefix;
        public float Strength, Seconds, Breath;
        public Texture Band;
    }

    // 発光の画像を TTT が描き終えた後に、明るさをアルファへ移す（通常の合成では、アルファが無いと光らない所が黒くなるため）
    sealed class HairWavePass : Pass<HairWavePass>
    {
        public override string DisplayName => "ウェーブの光の設定";

        protected override void Execute(BuildContext context)
        {
            var mats = context.AvatarRootObject.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToList();
            var maps = new Dictionary<Texture, Texture2D>();
            var looks = context.GetState<HairWaveState>().Looks;
            foreach (var m in mats)
            {
                var at = looks.FindIndex(l => HairWave.IsReserved(m, l));
                if (at < 0) continue;
                var source = m.GetTexture(looks[at].Prefix + "Map");
                if (!maps.TryGetValue(source, out var map))
                {
                    maps[source] = map = HairWave.BuildMap(source);
                    context.AssetSaver.SaveAsset(map);
                }
                HairWave.Apply(m, looks[at], map, false);
            }
        }
    }

    static class HairWave
    {
        static Material s_mapMat;

        public static HairWaveLook Look(HairGlowSetting s, Texture band) => new HairWaveLook
        {
            Prefix = s.EmissionPrefix,
            Strength = s.WaveStrength,
            Seconds = s.WaveSeconds,
            Breath = s.WaveBreath,
            Band = band,
        };

        // 帯の画像を目印にする（途中で材質を複製されても付いていくため）。後の処理が届かなくても白く光らないよう、発光の色は消しておく
        public static void Reserve(Material m, HairWaveLook look)
        {
            m.SetTexture(look.Prefix + "GradTex", look.Band);
            m.SetColor(look.Prefix + "Color", Color.clear);
        }

        public static bool IsReserved(Material m, HairWaveLook look) => m.HasProperty(look.Prefix + "GradTex") && m.GetTexture(look.Prefix + "GradTex") == look.Band && m.GetColor(look.Prefix + "Color") == Color.clear;

        public static void Apply(Material m, HairWaveLook look, Texture map, bool still)
        {
            var p = look.Prefix;
            var bright = Mathf.Max(1f, look.Strength);
            m.SetTexture(p + "Map", map);
            m.SetTexture(p + "BlendMask", null);
            m.SetColor(p + "Color", new Color(bright, bright, bright, WaveDefaults.Cover * Mathf.Min(1f, look.Strength)));
            m.SetFloat(p + "MainStrength", 0f);
            m.SetFloat(p + "BlendMode", 0f);
            m.SetFloat(p + "UseGrad", 1f);
            m.SetTexture(p + "GradTex", look.Band);
            m.SetFloat(p + "GradSpeed", still ? 0f : 1f / look.Seconds);
            if (!still) m.SetVector(p + "Blink", new Vector4(look.Breath, 0f, 2f * Mathf.PI / (look.Seconds * WaveDefaults.BreathCycle), 0f));
        }

        public static void MoveLightToAlpha(Texture source, RenderTexture rt)
        {
            if (s_mapMat == null) s_mapMat = new Material(Shader.Find("Hidden/AtelierCloveria/HairWaveMap")) { hideFlags = HideFlags.HideAndDontSave };
            s_mapMat.SetInt("_MapSRGB", source.isDataSRGB ? 1 : 0);
            Graphics.Blit(source, rt, s_mapMat);
        }

        public static Texture2D BuildMap(Texture source)
        {
            var rt = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            MoveLightToAlpha(source, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var map = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true) { name = source.name + "_Wave", wrapMode = source.wrapMode, filterMode = source.filterMode, anisoLevel = source.anisoLevel };
            map.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            map.Apply(true);
            var mobile = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android || EditorUserBuildSettings.activeBuildTarget == BuildTarget.iOS;
            EditorUtility.CompressTexture(map, mobile ? TextureFormat.ASTC_6x6 : TextureFormat.DXT5, TextureCompressionQuality.Normal);
            map.Apply(false, true);
            // VRChat はミップのある画像に Streaming Mipmaps を求める
            var so = new SerializedObject(map);
            so.FindProperty("m_StreamingMipmaps").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
            return map;
        }
    }

    public static partial class HairColorCore
    {
        const int HairSampleSize = 128;
        static readonly Dictionary<string, Color?> s_hairBase = new Dictionary<string, Color?>();

        // 光らせている色のうち番号がいちばん小さい色の、毛先側（「なし」なら根元側）の見た目の色
        static Color? LitHairColor(ColoringProduct target, ColoringMode mode, GlowParts g)
        {
            var lit = IsColorGlowSetting(g.Setting) ? LitColorsIn(target, mode, g.Setting.ColorIndices) : new HashSet<int> { GetGlowingColorIndex(g) };
            var src = ColorGlowSources(target, mode).Where(x => x.hair.gameObject.activeSelf && (lit == null || lit.Contains(x.color))).ToList();
            if (src.Count == 0) return null;
            var first = src.Min(x => x.color);
            var decals = src.Where(x => x.color == first || ColoringModes.Get(mode).IsGradient).Select(x => x.hair).ToList();
            var hair = PickGradientSampleDecal(decals);
            var grad = GetDecalGradientRaw(hair);
            foreach (var t in new[] { 1f, 0f })
            {
                var c = grad.Evaluate(t);
                if (c.a < 0.5f) continue;
                var pins = new List<PinIslandSelector>();
                foreach (var d in decals) if (d.IslandSelector != null) StrandPicker.CollectStrandPins(d.IslandSelector.transform, pins);
                var under = HairBaseColor(target.Avatar, g.Setting, pins.Where(p => p.gameObject.activeSelf).Distinct().ToList());
                return under.HasValue ? BlendedColor(under.Value, c, SeamBlendMode(GetDecalBlendMode(hair))) : c;
            }
            return null;
        }

        // 光らせている毛束の、置き換える割合の平均（毛束の途中から光らせると、短い毛束ではほとんど光らないため）
        static float WaveCover(ColoringProduct target, GlowParts g)
        {
            var mats = new HashSet<Material>(g.Setting.TargetMaterials.Where(m => m != null));
            var islands = StrandPicker.BuildStrandIslands(target.Avatar.GetComponentsInChildren<Renderer>(true).Where(r => r.sharedMaterials.Any(m => m != null && mats.Contains(m))), mats);
            float sum = 0f, count = 0f;
            foreach (var d in g.Decals.Where(d => d.gameObject.activeSelf && d.IslandSelector != null && !IsShadeGlow(d)))
            {
                var grad = GetDecalGradientRaw(d);
                if (grad.colorKeys.All(k => IsBlack(k.color))) continue;
                var pins = new List<PinIslandSelector>();
                StrandPicker.CollectStrandPins(d.IslandSelector.transform, pins);
                StrandPicker.MatchIslandsToPairs(islands, StrandPicker.PairStrandPins(pins.Where(p => p.gameObject.activeSelf).ToList(), new List<PinIslandSelector>(), null));
                var toLocal = d.transform.worldToLocalMatrix;
                foreach (var isl in islands.Where(i => i.Pairs.Count > 0))
                {
                    sum += isl.TriWorld.Average(v => Mathf.Clamp01(2f * grad.Evaluate(Mathf.Clamp01(toLocal.MultiplyPoint3x4(v).y)).maxColorComponent));
                    count++;
                }
            }
            return count > 0f ? sum / count : 1f;
        }

        static Color? HairBaseColor(GameObject avatar, HairGlowSetting s, List<PinIslandSelector> pins)
        {
            var mats = new HashSet<Material>(s.TargetMaterials.Where(m => m != null && m.mainTexture != null));
            var key = string.Join(",", mats.Select(m => m.mainTexture.GetInstanceID())) + "|" + string.Join(",", pins.Select(p => p.GetInstanceID()));
            if (s_hairBase.TryGetValue(key, out var known)) return known;
            var renderers = avatar.GetComponentsInChildren<Renderer>(true).Where(r => r.sharedMaterials.Any(m => m != null && mats.Contains(m)));
            var islands = StrandPicker.BuildStrandIslands(renderers, mats);
            StrandPicker.MatchIslandsToPairs(islands, StrandPicker.PairStrandPins(pins, new List<PinIslandSelector>(), null));
            var sum = Color.clear;
            foreach (var group in islands.Where(i => i.Pairs.Count > 0).GroupBy(i => i.Renderer.sharedMaterials[i.SubMesh].mainTexture))
            {
                var px = SmallPixels(group.Key);
                foreach (var uv in group.SelectMany(i => i.TriUv))
                    sum += px[Mathf.FloorToInt(Mathf.Repeat(uv.y, 1f) * HairSampleSize) * HairSampleSize + Mathf.FloorToInt(Mathf.Repeat(uv.x, 1f) * HairSampleSize)];
            }
            var result = sum.a > 0f ? new Color(sum.r / sum.a, sum.g / sum.a, sum.b / sum.a, 1f) : (Color?)null;
            s_hairBase[key] = result;
            return result;
        }

        static Color[] SmallPixels(Texture tex)
        {
            var rt = RenderTexture.GetTemporary(HairSampleSize, HairSampleSize, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            CopyLinear(tex, rt);
            var px = ReadBack(rt);
            RenderTexture.ReleaseTemporary(rt);
            return px.Select(c => new Color(c.r * c.a, c.g * c.a, c.b * c.a, c.a)).ToArray();
        }

        static Color[] ReadBack(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            RenderTexture.active = prev;
            var px = tex.GetPixels();
            Object.DestroyImmediate(tex);
            return px;
        }

        static Color BlendedColor(Color under, Color over, int mode)
        {
            if (mode < 0) return over;
            var baseTex = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            baseTex.SetPixel(0, 0, under);
            baseTex.Apply();
            var rt = RenderTexture.GetTemporary(1, 1, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var mat = SeamBlendMaterial;
            mat.SetTexture("_BaseTex", baseTex);
            mat.SetInt("_Mode", mode);
            mat.SetInt("_BaseSRGB", 0);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.PushMatrix();
            GL.LoadOrtho();
            mat.SetPass(0);
            GL.Begin(GL.QUADS);
            foreach (var v in new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) })
            {
                GL.Color(over);
                GL.MultiTexCoord2(0, v.x, v.y);
                GL.Vertex3(v.x, v.y, 0f);
            }
            GL.End();
            GL.PopMatrix();
            RenderTexture.active = prev;
            var c = ReadBack(rt)[0];
            RenderTexture.ReleaseTemporary(rt);
            Object.DestroyImmediate(baseTex);
            return c;
        }
    }
}
#endif
#endif
