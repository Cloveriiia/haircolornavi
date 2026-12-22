#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System.Collections.Generic;
using System.Linq;
using System.Text;
using net.rs64.TexTransTool.Decal;
using UnityEditor;
using UnityEngine;

namespace AtelierCloveria.CustomHairColorTool
{
    public static partial class HairColorCore
    {
        public const string ColorGlowNodeName = "_ColorGlow";
        public const float ColorGlowStrengthDefault = 1f;
        public const float ColorGlowFadeStartDefault = 0.3f;
        public const float ColorGlowFadeStartMax = 0.9f;
        const int GradientKeyMax = 8;

        public static GlowParts ColorGlowSource(ColoringProduct target, ColoringMode mode)
        {
            if (target == null || !target.IsValid || !target.Has(mode)) return null;
            return target.ModeParts[mode].Glow ?? target.ModeParts.Values.Select(p => p.Glow).FirstOrDefault(g => g != null);
        }

        public static GlowParts FindColorGlow(ColoringProduct target)
        {
            var node = FindChild(target.Custom.transform, ColorGlowNodeName);
            if (node == null) return null;
            var decals = CollectDecals(node);
            var g = new GlowParts(decals.Count) { Root = node.gameObject, Node = node.gameObject, Setting = node.GetComponent<HairGlowSetting>() };
            decals.CopyTo(g.Decals);
            return g;
        }

        public static bool IsColorGlowOn(ColoringProduct target)
        {
            if (target == null || !target.IsValid) return false;
            var node = FindChild(target.Custom.transform, ColorGlowNodeName);
            return node != null && node.gameObject.activeSelf;
        }

        public static void TurnOnColorGlow(ColoringProduct target, ColoringMode mode, IEnumerable<int> colors = null)
        {
            var from = ColorGlowSource(target, mode).Setting;
            var g = FindColorGlow(target) ?? CreateColorGlow(target, from);
            var list = ColorsIn(target, mode, colors);
            var perColor = PerColorGlow(target, mode);
            WriteSetting(g, so =>
            {
                if (perColor) WriteColors(so, list);
                if (g.Setting.FlowMask != null) return;
                so.FindProperty(nameof(HairGlowSetting.FlowMask)).objectReferenceValue = from.FlowMask;
                so.FindProperty(nameof(HairGlowSetting.FlowMaskTiling)).vector2Value = from.FlowMaskTiling;
                so.FindProperty(nameof(HairGlowSetting.PatternScale)).floatValue = from.PatternScale;
            });
            if (target.ModeParts[mode].Glow != null) SetGlowingColorIndex(target, mode, -1);
            SetActiveWithUndo(g.Node, true);
            SetColoringMode(target, mode);
        }

        static int ColorGlowIndexIn(ColoringProduct target, ColoringMode mode, int index)
        {
            var glow = target.ModeParts[mode].Glow;
            return glow != null && index < glow.Decals.Length ? index : -1;
        }

        static int[] ColorsIn(ColoringProduct target, ColoringMode mode, IEnumerable<int> colors)
        {
            var glow = target.ModeParts[mode].Glow;
            if (colors == null || glow == null) return new int[0];
            return colors.Where(c => c >= 0 && c < glow.Decals.Length).Distinct().OrderBy(c => c).ToArray();
        }

        static bool PerColorGlow(ColoringProduct target, ColoringMode mode) => target.ModeParts[mode].Glow != null && mode != ColoringMode.Default && !ColoringModes.Get(mode).IsGradient;

        static void WriteColors(SerializedObject so, int[] list)
        {
            var p = so.FindProperty(nameof(HairGlowSetting.ColorIndices));
            p.arraySize = list.Length;
            for (var i = 0; i < list.Length; i++) p.GetArrayElementAtIndex(i).intValue = list[i];
        }

        static HashSet<int> LitColorsIn(ColoringProduct target, ColoringMode mode, int[] stored)
        {
            var glow = target.ModeParts[mode].Glow;
            if (glow == null || stored == null) return null;
            var set = new HashSet<int>(stored.Where(c => c >= 0 && c < glow.Decals.Length));
            return set.Count > 0 ? set : null;
        }

        public static int[] GetColorGlowColors(ColoringProduct target)
        {
            var g = target != null && target.IsValid ? FindColorGlow(target) : null;
            var mode = g != null && g.Setting != null ? GetColoringMode(target) : null;
            if (!mode.HasValue || !target.Has(mode.Value) || target.ModeParts[mode.Value].Glow == null) return null;
            var set = LitColorsIn(target, mode.Value, g.Setting.ColorIndices);
            return set != null ? set.OrderBy(c => c).ToArray() : Enumerable.Range(0, target.ModeParts[mode.Value].Glow.Decals.Length).ToArray();
        }

        public static void SetColorGlowColors(ColoringProduct target, ColoringMode mode, IEnumerable<int> colors)
        {
            var g = FindColorGlow(target);
            if (g == null) return;
            if (PerColorGlow(target, mode))
            {
                var list = ColorsIn(target, mode, colors);
                WriteSetting(g, so => WriteColors(so, list));
            }
            if (g.Node.activeSelf) SyncColorGlow(target, mode, g);
        }

        public static bool ColorGlowHasGradient(ColoringProduct target, ColoringMode mode, int index)
        {
            index = ColorGlowIndexIn(target, mode, index);
            return ColorGlowSources(target, mode).Any(x => (index < 0 || x.color == index) && IsLiveGradient(GetDecalGradientRaw(x.hair)));
        }

        public static void SetColorGlowFade(ColoringProduct target, ColoringMode mode, bool on, float start, bool auto)
        {
            var g = FindColorGlow(target);
            if (g == null) return;
            WriteSetting(g, so =>
            {
                so.FindProperty(nameof(HairGlowSetting.TipFade)).boolValue = on;
                so.FindProperty(nameof(HairGlowSetting.TipFadeStart)).floatValue = start;
                so.FindProperty(nameof(HairGlowSetting.TipFadeAuto)).boolValue = auto;
            });
            if (g.Node.activeSelf) SyncColorGlow(target, mode, g);
        }

        // グラデの色が変わり始める所と終わる所（グラデでなければ null）
        static Vector2? GradientSpan(Gradient g)
        {
            var keys = FoldedColorKeys(g);
            bool Same(GradientColorKey a, GradientColorKey b) => a.color == b.color && g.Evaluate(a.time).a < 0.5f == g.Evaluate(b.time).a < 0.5f;
            var i = 0;
            while (i + 1 < keys.Length && Same(keys[i + 1], keys[0])) i++;
            var j = keys.Length - 1;
            while (j > 0 && Same(keys[j - 1], keys[keys.Length - 1])) j--;
            if (i >= j) return null;
            return new Vector2(keys[i].time, Mathf.Max(keys[j].time, keys[i].time + 0.01f));
        }

        // 「なし」でなく、色が変わるグラデ
        static bool IsLiveGradient(Gradient g) => g != null && g.alphaKeys.Any(a => a.alpha > 0f) && GradientSpan(g).HasValue;

        // 光り始め（x）と最大（y）。逆向きのときは x > y。丸める前の値で向きと外側を決める
        static Vector2 FadeSpan(Gradient hair, HairGlowSetting s, bool autoOk, Vector2? span)
        {
            var fallback = new Vector2(Mathf.Clamp(s.TipFadeStart, 0f, ColorGlowFadeStartMax), 1f);
            if (!s.TipFadeAuto || !autoOk) return fallback;
            var own = span ?? GradientSpan(hair);
            if (!own.HasValue || Mathf.Abs(own.Value.y - own.Value.x) < 0.001f) return fallback;
            return own.Value;
        }

        static float FadeAt(float t, Vector2 span) => Mathf.Clamp01((t - span.x) / (span.y - span.x));

        // 髪のキーと光り始め・最大を先に入れ、空きがあれば 0 と 1（Gradient のキーは 8 まで）
        static IEnumerable<float> FadeTimes(Vector2 span, IEnumerable<float> more)
        {
            var times = more.Concat(new[] { span.x, span.y }.Where(t => t >= 0f && t <= 1f)).Distinct().Take(GradientKeyMax).ToList();
            foreach (var edge in new[] { 0f, 1f }) if (times.Count < GradientKeyMax && !times.Contains(edge)) times.Add(edge);
            return times.OrderBy(t => t);
        }

        // 光らない所も不透明の黒（毛束の指定は色どうしで重なり、透明だと下の色の光が透けるため）
        // span：境目から光らせるときの、光り始め（x）と最大（y）。幅が 0 ならつまみの位置
        static Gradient ColorGlowGradient(Gradient hair, HairGlowSetting s, bool lit, bool autoOk, Vector2? span = null)
        {
            var unlit = new Gradient { mode = hair.mode, colorKeys = hair.colorKeys.Select(k => new GradientColorKey(Color.black, k.time)).ToArray(), alphaKeys = hair.alphaKeys };
            if (!lit) return unlit;
            var wave = s != null && IsWave(s);
            if (s == null || !s.TipFade) return wave ? WhiteGradient(hair) : hair;
            var fade = FadeSpan(hair, s, autoOk, span);
            return new Gradient
            {
                mode = hair.mode,
                colorKeys = FadeTimes(fade, hair.colorKeys.Select(k => k.time)).Select(t =>
                {
                    var c = wave ? Color.white : hair.Evaluate(t);
                    var r = FadeAt(t, fade);
                    return new GradientColorKey(new Color(c.r * r, c.g * r, c.b * r), t);
                }).ToArray(),
                alphaKeys = hair.alphaKeys,
            };
        }

        // 真ん中で切る毛束の光の上に重ねる、縦の黒いぼかし（光り始めより根元側は黒、最大より毛先側は透明）
        static Gradient ShadeGradient(Vector2 fade)
        {
            var times = FadeTimes(fade, new float[0]).ToArray();
            return new Gradient
            {
                mode = GradientMode.Blend,
                colorKeys = new[] { new GradientColorKey(Color.black, 0f), new GradientColorKey(Color.black, 1f) },
                alphaKeys = times.Select(t => new GradientAlphaKey(1f - FadeAt(t, fade), t)).ToArray(),
            };
        }

        public static void TurnOffColorGlow(ColoringProduct target)
        {
            var node = FindChild(target.Custom.transform, ColorGlowNodeName);
            if (node != null) SetActiveWithUndo(node.gameObject, false);
        }

        static GlowParts CreateColorGlow(ColoringProduct target, HairGlowSetting from)
        {
            var node = new GameObject(ColorGlowNodeName);
            node.transform.SetParent(target.Custom.transform, false);
            node.transform.SetAsLastSibling();
            node.SetActive(false);
            var s = node.AddComponent<HairGlowSetting>();
            s.TargetMaterials = from.TargetMaterials.ToArray();
            s.EmissionPrefix = from.EmissionPrefix;
            s.BlackMaps = from.BlackMaps.ToArray();
            s.Strength = ColorGlowStrengthDefault;
            s.TipFade = true;
            s.TipFadeStart = ColorGlowFadeStartDefault;
            s.TipFadeAuto = true;
            s.MenuToggle = target.Custom.GetComponentsInChildren<HairGlowSetting>(true).Any(x => x.MenuToggle);
            Undo.RegisterCreatedObjectUndo(node, UndoLabel);
            return new GlowParts(0) { Root = node, Node = node, Setting = s };
        }

        sealed class GlowSrc
        {
            public SingleGradationDecal Hair;
            public int Color;
            public SingleGradationDecal Shape;
            public SingleGradationDecal Reference;
            public bool Cut;
            public bool Shade;
            public net.rs64.TexTransTool.IslandSelector.AbstractIslandSelector Selector;
            public string Name;
            public Vector2 Fade;
        }

        // 光の元。並びは「真ん中で切る毛束（全体を光らせる）→ 縦の黒いぼかし → ほかの光」
        // Hair＝色・透明度・オンオフを取る Decal、Shape＝位置・大きさ・塗る所を取る Decal、Reference＝境目を借りるグラデ
        static List<GlowSrc> ColorGlowSourcesFor(ColoringProduct target, ColoringMode mode, HairGlowSetting s)
        {
            var mt = target.ModeParts[mode];
            var baseList = ColorGlowSources(target, mode);
            var cuts = new HashSet<SingleGradationDecal>(mt.Followers.Values.SelectMany(f => f).Where(d => d != null));
            var autoOk = baseList.Any(x => IsLiveGradient(GetDecalGradientRaw(x.hair)));
            var split = s != null && s.TipFade && mt.Grad != null;
            var first = new List<GlowSrc>();
            var rest = new List<GlowSrc>();
            foreach (var (hair, color) in baseList)
            {
                if (cuts.Contains(hair))
                {
                    first.Add(new GlowSrc { Hair = hair, Color = color, Shape = hair, Cut = true, Selector = hair.IslandSelector, Name = hair.name + GlowSuffix });
                    continue;
                }
                var lead = color >= 0 && color < mt.Decals.Count && mt.Decals[color] == hair;
                if (!split || !lead || color >= mt.Grad.ColorCount || IsPerColorGradientOn(mt.Grad, color) || mt.Grad.Decals[color].Count == 0)
                {
                    rest.Add(new GlowSrc { Hair = hair, Color = color, Shape = hair, Selector = hair.IslandSelector, Name = hair.name + GlowSuffix });
                    continue;
                }
                foreach (var part in mt.Grad.Decals[color])
                    if (part != null) rest.Add(new GlowSrc { Hair = hair, Color = color, Shape = part, Reference = GlowReference(mt, part), Selector = part.IslandSelector, Name = part.name + GlowSuffix });
            }
            if (first.Count > 0 && s != null && s.TipFade && target.Has(ColoringMode.Gradation))
            {
                var allGrad = mt.Grad != null && Enumerable.Range(0, mt.Decals.Count).All(c => IsPerColorGradientOn(mt.Grad, c));
                var preset = PresetGradationDecals(target);
                foreach (var gp in target.ModeParts[ColoringMode.Gradation].Decals)
                {
                    if (gp == null) continue;
                    var at = split || allGrad ? mt.Grad.Decals[0].FirstOrDefault(d => d != null && NameIs(d.transform, gp.name)) : null;
                    var shape = at ?? mt.Decals[0];
                    if (shape == null) continue;
                    var fade = new Vector2(Mathf.Clamp(s.TipFadeStart, 0f, ColorGlowFadeStartMax), 1f);
                    if (split && at != null && s.TipFadeAuto && autoOk)
                    {
                        var span = SpanIn(GlowReference(mt, at), at.transform);
                        if (span.HasValue && Mathf.Abs(span.Value.y - span.Value.x) >= 0.001f) fade = span.Value;
                    }
                    var selector = preset.FirstOrDefault(d => NameIs(d.transform, gp.name) && d.IslandSelector != null)?.IslandSelector ?? gp.IslandSelector;
                    first.Add(new GlowSrc { Hair = first[0].Hair, Color = -1, Shape = shape, Shade = true, Selector = selector, Name = gp.name + ShadeSuffix + GlowSuffix, Fade = fade });
                }
            }
            first.AddRange(rest);
            return first;
        }

        const string ShadeSuffix = "_Shade";

        // 商品のグラデーションのプリセット（どれか1つ）の Decal。毛束の目印はカスタムの毛束選びで変わらない
        static List<SingleGradationDecal> PresetGradationDecals(ColoringProduct target)
        {
            var group = FindPresetColorGroups(target).FirstOrDefault(g => ColoringModeOfPresetGroup(target, g.name) == ColoringMode.Gradation);
            if (group == null) return new List<SingleGradationDecal>();
            foreach (Transform tile in group.transform)
            {
                var decals = tile.GetComponentsInChildren<SingleGradationDecal>(true).ToList();
                if (decals.Count > 0) return decals;
            }
            return new List<SingleGradationDecal>();
        }

        internal static bool IsShadeGlow(SingleGradationDecal d) => d != null && d.name.EndsWith(ShadeSuffix + GlowSuffix, System.StringComparison.Ordinal);

        // 同じパーツで番号がいちばん小さい、オンで「なし」でないグラデの色
        static SingleGradationDecal GlowReference(ColoringModeParts mt, SingleGradationDecal part)
        {
            for (var k = 0; k < mt.Grad.ColorCount; k++)
            {
                if (!IsPerColorGradientOn(mt.Grad, k)) continue;
                var q = mt.Grad.Decals[k].FirstOrDefault(d => d != null && NameIs(d.transform, part.name));
                if (q == null || !q.gameObject.activeSelf) continue;
                var g = GetDecalGradientRaw(q);
                if (!IsLiveGradient(g)) continue;
                return q;
            }
            return null;
        }

        // 基準のグラデの境目を、光の Decal の 0〜1 に直す（位置・大きさ・向きが違えばワールドの高さで）
        static Vector2? SpanIn(SingleGradationDecal reference, Transform shape)
        {
            if (reference == null) return null;
            var span = GradientSpan(GetDecalGradientRaw(reference));
            if (!span.HasValue) return null;
            var rt = reference.transform;
            if ((rt.position - shape.position).sqrMagnitude < 1e-8f && Quaternion.Angle(rt.rotation, shape.rotation) < 0.01f && (rt.lossyScale - shape.lossyScale).sqrMagnitude < 1e-8f) return span;
            float To(float t) => shape.InverseTransformPoint(rt.TransformPoint(new Vector3(0f, t, 0f))).y;
            return new Vector2(To(span.Value.x), To(span.Value.y));
        }

        static List<(SingleGradationDecal hair, int color)> ColorGlowSources(ColoringProduct target, ColoringMode mode)
        {
            var mt = target.ModeParts[mode];
            int ColorOf(SingleGradationDecal d)
            {
                var c = mt.Decals.IndexOf(d);
                return c >= 0 ? c : mt.Decals.FindIndex(lead => mt.Followers.TryGetValue(lead, out var f) && f.Contains(d));
            }
            var list = CollectDecals(mt.Node.transform)
                .Where(d => !IsPerColorGradientOn(mt.Grad, mt.Decals.IndexOf(d)))
                .Select(d => (hair: d, color: ColorOf(d))).ToList();
            if (mt.Grad != null)
                for (var c = 0; c < mt.Grad.ColorCount; c++)
                    if (IsPerColorGradientOn(mt.Grad, c)) list.AddRange(mt.Grad.Decals[c].Select(d => (hair: d, color: c)));
            return list;
        }

        static void SyncColorGlow(ColoringProduct target, ColoringMode mode, GlowParts g)
        {
            var src = ColorGlowSourcesFor(target, mode, g.Setting);
            if (g.Decals.Length != src.Count || src.Where((x, i) => !IsColorGlowOf(g.Decals[i], x)).Any())
            {
                RebuildColorGlow(g, src, ColorGlowSource(target, mode).Decals[0]);
                g = FindColorGlow(target);
            }
            var lit = LitColorsIn(target, mode, g.Setting.ColorIndices);
            var autoOk = ColorGlowHasGradient(target, mode, -1);
            var cutOn = src.Any(x => x.Cut && x.Hair.gameObject.activeSelf);
            for (var i = 0; i < src.Count; i++) CopyToColorGlow(src[i], g.Decals[i], lit == null || lit.Contains(src[i].Color), autoOk, cutOn);
            FitWaveColors(target, mode, g);
        }

        static void RebuildColorGlow(GlowParts g, List<GlowSrc> src, SingleGradationDecal look)
        {
            foreach (var d in g.Decals) Undo.DestroyObjectImmediate(d.gameObject);
            foreach (var x in src)
            {
                var go = new GameObject(x.Name);
                go.transform.SetParent(x.Shape.transform, false);
                go.transform.SetParent(g.Node.transform, true);
                var d = go.AddComponent<SingleGradationDecal>();
                EditorUtility.CopySerialized(x.Shape, d);
                d.IslandSelector = x.Selector;
                d.TargetPropertyName = look.TargetPropertyName;
                d.BlendTypeKey = look.BlendTypeKey;
                d.Padding = look.Padding;
                go.SetActive(x.Hair.gameObject.activeSelf);
                Undo.RegisterCreatedObjectUndo(go, UndoLabel);
            }
        }

        static bool IsColorGlowOf(SingleGradationDecal glow, GlowSrc x)
            => NameIs(glow.transform, x.Name) && glow.IslandSelector == x.Selector && (glow.transform.lossyScale - x.Shape.transform.lossyScale).sqrMagnitude < 1e-8f;

        static Gradient ColorGlowGradientOf(GlowSrc x, HairGlowSetting setting, bool lit, bool autoOk)
        {
            if (x.Shade) return ShadeGradient(x.Fade);
            var raw = GetDecalGradientRaw(x.Hair);
            if (x.Cut) return !lit ? ColorGlowGradient(raw, setting, false, autoOk) : IsWave(setting) ? WhiteGradient(raw) : raw;
            return ColorGlowGradient(raw, setting, lit, autoOk, x.Shape != x.Hair ? SpanIn(x.Reference, x.Shape.transform) ?? Vector2.zero : (Vector2?)null);
        }

        // ビルドの複製で、ウェーブ用に白くした Decal の色だけを髪の色へ戻す（Undo と Decal の作り直しは使わない）
        internal static void RepaintColorGlow(GameObject avatar, HairGlowSetting s)
        {
            if (!IsColorGlowSetting(s)) return;
            var target = BuildColoringProduct(avatar, s.transform.parent.gameObject);
            var mode = target != null ? GetColoringMode(target) : null;
            if (!mode.HasValue) return;
            var g = FindColorGlow(target);
            var src = ColorGlowSourcesFor(target, mode.Value, s);
            var lit = LitColorsIn(target, mode.Value, s.ColorIndices);
            var autoOk = ColorGlowHasGradient(target, mode.Value, -1);
            for (var i = 0; i < src.Count && i < g.Decals.Length; i++)
                if (IsColorGlowOf(g.Decals[i], src[i])) g.Decals[i].Gradient = ColorGlowGradientOf(src[i], s, lit == null || lit.Contains(src[i].Color), autoOk);
        }

        static void CopyToColorGlow(GlowSrc x, SingleGradationDecal glow, bool lit, bool autoOk, bool cutOn)
        {
            var hair = x.Hair;
            var shape = x.Shape;
            var g = ColorGlowGradientOf(x, glow.GetComponentInParent<HairGlowSetting>(true), lit, autoOk);
            if (!SameKeys(g, GetDecalGradientRaw(glow)))
            {
                Undo.RecordObject(glow, UndoLabel);
                var so = new SerializedObject(glow);
                so.FindProperty(GradientProperty).gradientValue = g;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            var ht = shape.transform;
            if (glow.transform.position != ht.position || glow.transform.rotation != ht.rotation)
            {
                Undo.RecordObject(glow.transform, UndoLabel);
                glow.transform.SetPositionAndRotation(ht.position, ht.rotation);
            }
            SetActiveWithUndo(glow.gameObject, x.Shade ? cutOn : hair.gameObject.activeSelf && shape.gameObject.activeSelf);
        }

        internal static bool SameKeys(Gradient a, Gradient b)
            => a.mode == b.mode && a.colorKeys.SequenceEqual(b.colorKeys) && a.alphaKeys.SequenceEqual(b.alphaKeys);

        static void FollowColorGlow(IEnumerable<SingleGradationDecal> written)
        {
            var first = written.FirstOrDefault();
            if (first == null) return;
            var custom = first.transform;
            while (custom != null && !NameIs(custom, CustomNodeName)) custom = custom.parent;
            var node = custom != null ? FindChild(custom, ColorGlowNodeName) : null;
            var lit = node != null && node.gameObject.activeSelf;
            if (!lit && (custom == null || !custom.GetComponentsInChildren<HairGlowSetting>(true).Any(s => s.gameObject.activeSelf && s.WaveOn && s.WaveAuto))) return;
            var target = BuildColoringProduct(AvatarLookup.FindAvatarRoot(custom.gameObject), custom.gameObject);
            var mode = target != null ? GetColoringMode(target) : null;
            if (!mode.HasValue) return;
            if (lit) SyncColorGlow(target, mode.Value, FindColorGlow(target));
            else FitWaveColors(target, mode.Value, target.ModeParts[mode.Value].Glow);
        }

        internal static string ColorGlowSignature(GlowParts g)
        {
            var sb = new StringBuilder();
            foreach (var d in g.Decals)
            {
                var grad = GetDecalGradientRaw(d);
                sb.Append(d.gameObject.activeSelf ? '1' : '0').Append((int)grad.mode).Append(d.transform.position.ToString("F4")).Append(d.transform.up.ToString("F3"));
                foreach (var k in grad.colorKeys) sb.Append(ColorUtility.ToHtmlStringRGB(k.color)).Append(k.time.ToString("F3"));
                foreach (var k in grad.alphaKeys) sb.Append(k.alpha.ToString("F2")).Append(k.time.ToString("F3"));
                sb.Append(';');
            }
            return sb.ToString();
        }

        internal static bool IsColorGlowSetting(HairGlowSetting s) => NameIs(s.transform, ColorGlowNodeName);
    }
}
#endif
#endif
