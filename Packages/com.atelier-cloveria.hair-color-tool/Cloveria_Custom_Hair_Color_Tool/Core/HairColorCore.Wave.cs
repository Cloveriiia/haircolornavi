#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AtelierCloveria.CustomHairColorTool
{
    public static class WaveDefaults
    {
        public const float Strength = 0.8f;
        public const float Cover = 0.8f; // 強さ 1 のときに髪の色を置き換える割合
        public const float CoverEnough = 0.51f;
        public const float Seconds = 6f;
        public const float SecondsMin = 3f;
        public const float SecondsMax = 12f;
        public const float Breath = 0.45f;
        public const float BreathCycle = 0.75f;
        public static readonly (Color a, Color b) Sky = (new Color32(0x4F, 0xE8, 0xFF, 0xFF), new Color32(0x5A, 0x3C, 0xFF, 0xFF));
        public static readonly (Color a, Color b) Purple = (new Color32(0x9A, 0x3C, 0xFF, 0xFF), new Color32(0xFF, 0x4A, 0xC8, 0xFF));
        public static readonly (Color a, Color b) Pink = (new Color32(0xFF, 0x52, 0xD5, 0xFF), new Color32(0xA6, 0x52, 0xFF, 0xFF));
        public const float Deepen = 0.87f;
        public const float SaturationA = 0.68f;
        public const float SaturationB = 0.765f;
    }

    public static partial class HairColorCore
    {
        public const string WaveFolder = "Assets/Atelier_Cloveria/" + ToolInfo.ToolName;
        const int WaveBandWidth = 64;

        static readonly string[] WaveValues =
        {
            nameof(HairGlowSetting.WaveAuto), nameof(HairGlowSetting.WaveColorA), nameof(HairGlowSetting.WaveColorB), nameof(HairGlowSetting.WaveSeconds),
            nameof(HairGlowSetting.WaveBreath), nameof(HairGlowSetting.WaveStrength),
        };

        public static bool CanWave(GlowParts g) => g != null && CanWave(g.Setting);

        static bool CanWave(HairGlowSetting s) => s.TargetMaterials.Where(m => m != null).All(m => m.HasProperty(s.EmissionPrefix + "GradTex"));

        // ウェーブにした後でシェーダーを替えると、発光グラデの項目が無くなることがある
        internal static bool IsWave(HairGlowSetting s) => s.WaveOn && CanWave(s);

        public static bool IsGlowWaveOn(GlowParts g) => g != null && g.Setting.WaveOn;

        public static void TurnOnGlowWave(ColoringProduct target, ColoringMode mode, GlowParts g)
        {
            if (g == null || g.Setting.WaveOn || !CanWave(g)) return;
            WriteSetting(g, so =>
            {
                so.FindProperty(nameof(HairGlowSetting.WaveOn)).boolValue = true;
                if (g.Setting.WaveSeconds > 0f) return;
                so.FindProperty(nameof(HairGlowSetting.WaveSeconds)).floatValue = WaveDefaults.Seconds;
                so.FindProperty(nameof(HairGlowSetting.WaveBreath)).floatValue = WaveDefaults.Breath;
                so.FindProperty(nameof(HairGlowSetting.WaveStrength)).floatValue = WaveDefaults.Strength;
            });
            if (IsColorGlowSetting(g.Setting) && g.Node.activeSelf) SyncColorGlow(target, mode, g);
            else FitWaveColors(target, mode, g);
        }

        // グラデの無い髪は、一様に光って平らに見えないよう毛束の途中から光らせる。短い毛束で光る所が少なすぎれば髪全体
        public static void StartWaveRange(ColoringProduct target, ColoringMode mode)
        {
            SetColorGlowFade(target, mode, true, ColorGlowFadeStartDefault, false);
            if (WaveCover(target, FindColorGlow(target)) < WaveDefaults.CoverEnough) SetColorGlowFade(target, mode, false, ColorGlowFadeStartDefault, false);
        }

        public static void TurnOffGlowWave(GlowParts g)
        {
            if (g == null || !g.Setting.WaveOn) return;
            WriteSetting(g, so => so.FindProperty(nameof(HairGlowSetting.WaveOn)).boolValue = false);
            FollowColorGlow(g.Decals);
        }

        public static void SetWaveColors(GlowParts g, Color a, Color b)
        {
            if (g == null) return;
            WriteSetting(g, so =>
            {
                so.FindProperty(nameof(HairGlowSetting.WaveAuto)).boolValue = false;
                WriteWaveColors(so, a, b);
            });
        }

        public static void SetWaveAuto(ColoringProduct target, ColoringMode mode, GlowParts g)
        {
            if (g == null) return;
            WriteSetting(g, so => so.FindProperty(nameof(HairGlowSetting.WaveAuto)).boolValue = true);
            FitWaveColors(target, mode, g);
        }

        public static void SetWaveMotion(GlowParts g, float seconds, float breath)
        {
            if (g == null) return;
            WriteSetting(g, so =>
            {
                so.FindProperty(nameof(HairGlowSetting.WaveSeconds)).floatValue = Mathf.Clamp(seconds, WaveDefaults.SecondsMin, WaveDefaults.SecondsMax);
                so.FindProperty(nameof(HairGlowSetting.WaveBreath)).floatValue = Mathf.Clamp01(breath);
            });
        }

        public static void CopyWave(GlowParts from, GlowParts to)
        {
            if (from == null || to == null || (from.Setting.WaveSeconds <= 0f && !to.Setting.WaveOn)) return;
            var src = new SerializedObject(from.Setting);
            WriteSetting(to, so =>
            {
                so.FindProperty(nameof(HairGlowSetting.WaveOn)).boolValue = from.Setting.WaveOn;
                if (from.Setting.WaveSeconds <= 0f) return;
                foreach (var name in WaveValues) so.CopyFromSerializedProperty(src.FindProperty(name));
            });
            FollowColorGlow(to.Decals);
        }

        static void WriteWaveColors(SerializedObject so, Color a, Color b)
        {
            so.FindProperty(nameof(HairGlowSetting.WaveColorA)).colorValue = new Color(a.r, a.g, a.b, 1f);
            so.FindProperty(nameof(HairGlowSetting.WaveColorB)).colorValue = new Color(b.r, b.g, b.b, 1f);
        }

        static void FitWaveColors(ColoringProduct target, ColoringMode mode, GlowParts g)
        {
            if (g == null || !g.Node.activeSelf || !g.Setting.WaveOn || !g.Setting.WaveAuto) return;
            var (a, b) = AutoWaveColors(LitHairColor(target, mode, g));
            if (g.Setting.WaveColorA == a && g.Setting.WaveColorB == b) return;
            WriteSetting(g, so => WriteWaveColors(so, a, b));
        }

#if !AC_CHCT_NDMF_PRESENT
        static Color? LitHairColor(ColoringProduct target, ColoringMode mode, GlowParts g) => null;
        static float WaveCover(ColoringProduct target, GlowParts g) => 1f;
#endif

        static (Color a, Color b) AutoWaveColors(Color? hair)
        {
            if (!hair.HasValue) return WaveDefaults.Sky;
            Color.RGBToHSV(hair.Value, out var h, out var s, out var v);
            if (s < 0.18f || s * v < 0.1f) return WaveDefaults.Sky;
            h *= 360f;
            if (h >= 345f || h < 20f) return Hues(h, h - 45f);
            if (h < 70f) return Hues(Mathf.Max(h, 45f), 20f);
            if (h < 170f) return Hues(h, h + 50f);
            if (h < 220f) return WaveDefaults.Sky;
            if (h < 243f) return (WaveDefaults.Sky.b, WaveDefaults.Sky.a);
            return h < 300f ? WaveDefaults.Purple : WaveDefaults.Pink;
        }

        static (Color a, Color b) Hues(float a, float b)
        {
            return (Color.HSVToRGB(Mathf.Repeat(a / 360f, 1f), WaveDefaults.SaturationA, 1f), Color.HSVToRGB(Mathf.Repeat(b / 360f, 1f), WaveDefaults.SaturationB, 1f));
        }

        // 焼き込んだマテリアルも同じ画像を指すため、名前は2色から決め、作った画像は書き換えない
        static string WaveBandName(HairGlowSetting s)
        {
            var (a, b) = WaveBandColors(s);
            return "Wave_" + ColorUtility.ToHtmlStringRGB(a) + "_" + ColorUtility.ToHtmlStringRGB(b);
        }

        internal static (Color a, Color b) WaveBandColors(HairGlowSetting s) => (DeepenForStrength(s.WaveColorA, s.WaveStrength), DeepenForStrength(s.WaveColorB, s.WaveStrength));

        // 強さが 1 を超えると全部の色が画面の上限に当たり白く寄るため、その分だけ弱い方の色を下げる
        internal static Color DeepenForStrength(Color c, float strength)
        {
            var max = c.maxColorComponent;
            if (strength <= 1f || max <= 0f) return c;
            var power = 1f + WaveDefaults.Deepen * Mathf.Log(strength);
            var top = Mathf.GammaToLinearSpace(max);
            float Channel(float v) => Mathf.LinearToGammaSpace(Mathf.Pow(Mathf.GammaToLinearSpace(v) / top, power) * top);
            return new Color(Channel(c.r), Channel(c.g), Channel(c.b), 1f);
        }

        // 前に自分の色で光らせたことがあるか（光を消しても、選んだ色・強さ・流し方は残る）
        public static bool HasOwnGlowTrace(ColoringProduct target) => target.ModeParts.Values.Any(p => p.Glow != null && HasOwnGlowTrace(p.Glow));

        static bool HasOwnGlowTrace(GlowParts g)
        {
            var s = g.Setting;
            var was = PrefabUtility.GetCorrespondingObjectFromOriginalSource(s);
            if (was == null) return false;
            if (s.Strength != was.Strength || s.FlowOn != was.FlowOn || s.FlowReverse != was.FlowReverse || s.FlowSpeed != was.FlowSpeed) return true;
            var shipped = new GlowParts(g.Decals.Length);
            for (var i = 0; i < g.Decals.Length; i++) shipped.Decals[i] = PrefabUtility.GetCorrespondingObjectFromOriginalSource(g.Decals[i]);
            Color32 now = GetGlowColor(g), first = GetGlowColor(shipped);
            return now.r != first.r || now.g != first.g || now.b != first.b;
        }

        // ビルドのときだけ呼ぶ（色を選ぶたびにファイルを増やさないため）
        internal static Texture2D WaveBandOf(HairGlowSetting s)
        {
            var path = WaveFolder + "/" + WaveBandName(s) + ".asset";
            var saved = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (saved != null) return saved;
            var parent = "Assets";
            foreach (var name in WaveFolder.Split('/').Skip(1))
            {
                if (!AssetDatabase.IsValidFolder(parent + "/" + name)) AssetDatabase.CreateFolder(parent, name);
                parent += "/" + name;
            }
            var (a, b) = WaveBandColors(s);
            var band = DrawWaveBand(a, b);
            AssetDatabase.CreateAsset(band, path);
            return band;
        }

        internal static Texture2D DrawWaveBand(Color a, Color b)
        {
            var tex = new Texture2D(WaveBandWidth, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat };
            tex.SetPixels(Enumerable.Range(0, WaveBandWidth).Select(i => Color.Lerp(a, b, 0.5f - 0.5f * Mathf.Cos((i + 0.5f) / WaveBandWidth * 2f * Mathf.PI))).ToArray());
            tex.Apply();
            return tex;
        }

        internal static Gradient WhiteGradient(Gradient g)
            => new Gradient { mode = g.mode, colorKeys = g.colorKeys.Select(k => new GradientColorKey(Color.white, k.time)).ToArray(), alphaKeys = g.alphaKeys };

        // 「髪の色のまま」の Decal は、書くときに明るさだけになっている
        internal static Gradient PaintedGlow(HairGlowSetting s, Gradient g)
            => IsWave(s) && !IsColorGlowSetting(s) && !IsBlack(g.colorKeys[0].color) ? WhiteGradient(g) : g;

        // -1＝動かす、0＝色1で止める、1＝色2で止める
        public static void SetWavePreview(int still)
        {
#if AC_CHCT_NDMF_PRESENT
            if (WavePreview.Value != still) WavePreview.Value = still;
#endif
        }

#if AC_CHCT_NDMF_PRESENT
        internal static readonly nadena.dev.ndmf.preview.PublishedValue<int> WavePreview = new nadena.dev.ndmf.preview.PublishedValue<int>(0, "HairGlowWave");
#endif
    }
}
#endif
#endif
