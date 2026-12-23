#if UNITY_EDITOR
// versionDefines では「無いとき」のシンボルを作れないため、PRESENT の裏返しで作る
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System;
using System.Collections.Generic;
using System.Linq;
using net.rs64.TexTransTool;
using net.rs64.TexTransTool.Decal;
using UnityEditor;
using UnityEngine;

namespace AtelierCloveria.CustomHairColorTool
{
    // Prefab：Custom/_Glow/<モード> に HairGlowSetting、その下に発光の Decal「<色の Decal の名前>_Glow」を色の数だけ（Padding 0・オフで出荷）
    // 発光の設定をマテリアルに入れるのは自前の NDMF プラグイン（TTT より先に動く）
    public sealed class GlowParts
    {
        public GameObject Root;
        public GameObject Node;
        public readonly SingleGradationDecal[] Decals;
        public HairGlowSetting Setting;
        public string Prefix => Setting.EmissionPrefix; // "_Emission" か "_Emission2nd"

        public GlowParts(int colorCount) => Decals = new SingleGradationDecal[colorCount];
    }

    public static partial class HairColorCore
    {
        public const string GlowNodeName = "_Glow";
        public const string GlowSuffix = "_Glow";

        static GlowParts DetectGlow(Transform custom, ColoringModeParts mt)
        {
            if (mt.Decals.Count < 2) return null;
            var root = FindChild(custom, GlowNodeName);
            if (root == null) return null;
            var node = FindChild(root, mt.Node.name);
            if (node == null) return null;
            var t = new GlowParts(mt.Decals.Count) { Root = root.gameObject, Node = node.gameObject };
            var decals = CollectDecals(node);
            for (var c = 0; c < t.Decals.Length; c++)
            {
                var lead = mt.Decals[c];
                t.Decals[c] = lead != null ? decals.FirstOrDefault(d => NameIs(d.transform, lead.name + GlowSuffix)) : null;
                if (t.Decals[c] == null) return null;
            }
            t.Setting = node.GetComponent<HairGlowSetting>();
            if (t.Setting == null) return null;
            return t;
        }

        // 光らせるときも全部オンにし、光らせない色の側に黒を書く
        // 色と同じく後ろの Decal が上に乗るため、色の境をまたぐ毛束でも色と光がずれない（Padding 0 だけでははみ出した）
        static bool IsBlack(Color c) => Mathf.Max(c.r, Mathf.Max(c.g, c.b)) < 0.5f / 255f;

        // 色の番号（0＝1色目）。-1＝光らせない
        public static int GetGlowingColorIndex(GlowParts g)
        {
            if (g == null) return -1;
            var on = Enumerable.Range(0, g.Decals.Length).Where(c => g.Decals[c] != null && g.Decals[c].gameObject.activeSelf).ToList();
            if (on.Count == 0) return -1;
            foreach (var c in on)
                if (!IsBlack(GetDecalColor(g.Decals[c]))) return c;
            return on[0];
        }

        // 光らせないときも全部に光の色を残す（次に同じ色で光らせるため）
        public static void SetGlowingColorIndex(ColoringProduct target, ColoringMode mode, int colorIndex)
        {
            if (target == null || !target.Has(mode)) return;
            var g = target.ModeParts[mode].Glow;
            if (g == null) return;
            var light = GetGlowColor(g);
            for (var c = 0; c < g.Decals.Length; c++)
            {
                if (g.Decals[c] == null) continue;
                SetActiveWithUndo(g.Decals[c].gameObject, colorIndex >= 0);
                SetDecalColor(g.Decals[c], colorIndex < 0 || c == colorIndex ? light : Color.black);
            }
            if (colorIndex >= 0) TurnOffColorGlow(target);
            SetColoringMode(target, mode);
        }

        public static Color GetGlowColor(GlowParts g)
        {
            if (g == null) return Color.white;
            var glowing = GetGlowingColorIndex(g);
            if (glowing >= 0) return GetDecalColor(g.Decals[glowing]);
            foreach (var d in g.Decals)
                if (!IsBlack(GetDecalColor(d))) return GetDecalColor(d);
            return GetDecalColor(g.Decals[g.Decals.Length - 1]);
        }

        // 真っ黒は光らせない側の印のため、ほんの少し明るくする
        public static void SetGlowColor(GlowParts g, Color c)
        {
            if (g == null) return;
            c.a = 1f;
            if (IsBlack(c)) c = new Color(1f / 255f, 1f / 255f, 1f / 255f, 1f);
            var glowing = GetGlowingColorIndex(g);
            for (var i = 0; i < g.Decals.Length; i++)
                if (g.Decals[i] != null && (glowing < 0 || i == glowing)) SetDecalColor(g.Decals[i], c);
        }

        // lilToon の発光は「発光の画像 × 色」のため、色の明るさが強さになる
        public static float GetGlowStrength(GlowParts g) => g == null ? 0.6f : g.Setting.WaveOn ? g.Setting.WaveStrength : g.Setting.Strength;

        public static void SetGlowStrength(GlowParts g, float s)
        {
            if (g == null) return;
            WriteSetting(g, so => so.FindProperty(g.Setting.WaveOn ? nameof(HairGlowSetting.WaveStrength) : nameof(HairGlowSetting.Strength)).floatValue = s);
        }

#if AC_CHCT_MA_PRESENT
        public static readonly bool GlowMenuReady = true;
#else
        public static readonly bool GlowMenuReady = false;
#endif

        static bool AnyMenuToggle(Transform custom) => custom.GetComponentsInChildren<HairGlowSetting>(true).Any(s => s.MenuToggle);

        public static bool IsGlowMenuOn(ColoringProduct target) => target != null && target.IsValid && AnyMenuToggle(target.Custom.transform);

        public static void SetGlowMenu(ColoringProduct target, bool on)
        {
            foreach (var s in target.Custom.GetComponentsInChildren<HairGlowSetting>(true))
                WriteSetting(s, so => so.FindProperty(nameof(HairGlowSetting.MenuToggle)).boolValue = on);
        }

        public static (int blocked, int all) CountGlowMenuBlocked(ColoringProduct target, GlowParts g)
        {
            if (target == null || !target.IsValid || g == null) return (0, 0);
            var hair = new HashSet<Material>(g.Setting.TargetMaterials.Where(m => m != null));
            var lit = target.Avatar.GetComponentsInChildren<Renderer>(true).Where(r => r.sharedMaterials.Any(m => m != null && hair.Contains(m))).ToList();
            var shared = lit.Where(r => SharesEmission(r.sharedMaterials.Where(m => m != null), hair.Contains, g.Prefix)).ToList();
            IEnumerable<int> HairSlots(Renderer r) => r.sharedMaterials.Select((m, i) => (m, i)).Where(x => x.m != null && hair.Contains(x.m)).Select(x => x.i);
            var all = lit.Sum(r => HairSlots(r).Count());
            if (shared.Count == 0) return (0, all);
            var isSwapped = SlotSwapCheck(target.Avatar);
            return (shared.Sum(r => HairSlots(r).Count(i => isSwapped(r, i))), all);
        }

        internal static Func<Renderer, int, bool> SlotSwapCheck(GameObject avatar)
        {
            var animated = EditorUtility.CollectDependencies(new UnityEngine.Object[] { avatar }).OfType<AnimationClip>().SelectMany(AnimationUtility.GetObjectReferenceCurveBindings).Where(b => b.propertyName.StartsWith(SlotPrefix, StringComparison.Ordinal)).ToList();
            return (r, slot) =>
            {
                var path = PathUnder(r.transform, avatar.transform);
                return animated.Any(b => IsSlotCurve(b, slot) && (path == b.path || path.EndsWith("/" + b.path, StringComparison.Ordinal))) || IsSwappedByModularAvatar(avatar, r, slot);
            };
        }

        const string SlotPrefix = "m_Materials.Array.data[";

        internal static string SlotProperty(int slot) => SlotPrefix + slot + "]";

        internal static bool IsSlotCurve(EditorCurveBinding b, int slot) => b.propertyName == SlotProperty(slot);

#if !AC_CHCT_NDMF_PRESENT || !AC_CHCT_MA_PRESENT
        static bool IsSwappedByModularAvatar(GameObject avatar, Renderer r, int slot) => false;
#endif

        internal static bool SharesEmission(IEnumerable<Material> mats, Func<Material, bool> isHair, string prefix)
        {
            var use = "_Use" + prefix.Substring(1);
            return mats.Any(m => !isHair(m) && m.HasProperty(use) && m.GetFloat(use) != 0f);
        }

        // ---- 流れる光 ----
        // マスクは髪の画像のサンプラーで読むため、髪の画像が Repeat でないと流れない
        public const float FlowSpeedDefault = 0.2f;

        public static bool CanFlowGlow(ColoringProduct target, GlowParts g)
        {
            if (g == null || g.Setting.FlowMask == null) return false;
            foreach (var m in g.Setting.TargetMaterials)
            {
                var tex = m != null ? m.mainTexture : null;
                if (tex != null && tex.wrapMode != TextureWrapMode.Repeat) return false;
            }
            return true;
        }

        public static bool IsGlowFlowOn(GlowParts g) => g != null && g.Setting.FlowOn;

        public static bool IsGlowFlowReverse(GlowParts g) => g != null && g.Setting.FlowReverse;

        public static float GetGlowFlowSpeed(GlowParts g) => g != null ? g.Setting.FlowSpeed : 0f;

        public static float FlowSpeedOrDefault(float speed) => speed > 0f ? speed : FlowSpeedDefault;

        public static void SetGlowFlow(GlowParts g, bool on, bool reverse)
        {
            if (g == null) return;
            WriteSetting(g, so =>
            {
                so.FindProperty(nameof(HairGlowSetting.FlowOn)).boolValue = on;
                so.FindProperty(nameof(HairGlowSetting.FlowReverse)).boolValue = reverse;
            });
        }

        public static void SetGlowFlowSpeed(GlowParts g, float speed)
        {
            if (g == null) return;
            WriteSetting(g, so => so.FindProperty(nameof(HairGlowSetting.FlowSpeed)).floatValue = speed);
        }

        public sealed class GlowPattern
        {
            public string Label;
            public string Guid;
            public Vector2 Tiling;
            public bool Scales;
        }

        public static readonly GlowPattern[] GlowPatterns =
        {
            new GlowPattern { Label = "ノーマル", Guid = "de5f6251a0f24ac0badb75067888b4c4", Tiling = new Vector2(1f, 3f) },
            new GlowPattern { Label = "ハート", Guid = "cd60a3c6a97c4d1a8686d7da21caf008", Tiling = new Vector2(5f, 5f), Scales = true },
            new GlowPattern { Label = "星", Guid = "c37ecd2bf1c04889b8984d345838554f", Tiling = new Vector2(5f, 5f), Scales = true },
            new GlowPattern { Label = "きらきら", Guid = "7d25a6f2afca4d2abc0c795dce3ac9ff", Tiling = new Vector2(5f, 5f), Scales = true },
            new GlowPattern { Label = "十字", Guid = "c581e76561eb482abb048ad55c4a75e6", Tiling = new Vector2(5f, 5f), Scales = true },
            new GlowPattern { Label = "花びら", Guid = "4088fe71c6de41198a917ddea0f592f1", Tiling = new Vector2(5f, 5f), Scales = true },
            new GlowPattern { Label = "しずく", Guid = "03209049c9cd4c6e9ffff9e79c3bcd3c", Tiling = new Vector2(5f, 5f), Scales = true },
            new GlowPattern { Label = "葉っぱ", Guid = "3d25a7b2289c45d7848edb993df2ef39", Tiling = new Vector2(5f, 5f), Scales = true },
            new GlowPattern { Label = "雪", Guid = "f817b48df36440d2b70503b8ca9a95e1", Tiling = new Vector2(5f, 5f), Scales = true },
            new GlowPattern { Label = "稲妻", Guid = "37b5038984154b8cb49566fa2a09cd30", Tiling = new Vector2(5f, 5f), Scales = true },
        };

        public static int GetGlowPattern(GlowParts g)
        {
            if (g == null || g.Setting.FlowMask == null) return -1;
            var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(g.Setting.FlowMask));
            return Array.FindIndex(GlowPatterns, p => p.Guid == guid);
        }

        public static void SetGlowPattern(GlowParts g, int index)
        {
            if (g == null || index < 0 || index >= GlowPatterns.Length) return;
            TurnOffGlowWave(g);
            var p = GlowPatterns[index];
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(p.Guid));
            if (tex == null) return;
            var tiling = p.Scales ? p.Tiling * g.Setting.PatternScale : p.Tiling;
            WriteSetting(g, so =>
            {
                so.FindProperty(nameof(HairGlowSetting.FlowMask)).objectReferenceValue = tex;
                so.FindProperty(nameof(HairGlowSetting.FlowMaskTiling)).vector2Value = tiling;
            });
        }

        static readonly HashSet<GameObject> s_pausedGlows = new HashSet<GameObject>();
        static readonly List<KeyValuePair<string, string>> s_pausedPaths = new List<KeyValuePair<string, string>>();

        public static bool IsGlowPaused(GlowParts g) => g != null && s_pausedGlows.Contains(g.Node);

        public static void SetGlowPaused(GlowParts g, bool paused, int side)
        {
            if (g == null) return;
            if (paused)
            {
                s_pausedGlows.Add(g.Node);
                var avatar = AvatarLookup.FindAvatarRoot(g.Node);
                foreach (var d in g.Decals)
                    if (d != null && avatar != null) s_pausedPaths.Add(new KeyValuePair<string, string>(avatar.name, PathUnder(d.transform, avatar.transform)));
            }
            else
            {
                ForgetGlowPause(g);
                var light = side >= 0 && side < g.Decals.Length && g.Decals[side] != null ? GetDecalColor(g.Decals[side]) : Color.white;
                for (var c = 0; c < g.Decals.Length; c++)
                {
                    var d = g.Decals[c];
                    if (d == null) continue;
                    var lit = c == side;
                    if (side >= 0 && IsBlack(GetDecalColor(d)) == lit) SetDecalColorQuiet(d, lit ? light : Color.black);
                }
            }
            foreach (var d in g.Decals)
            {
                if (d == null || d.gameObject.activeSelf == !paused) continue;
                d.gameObject.SetActive(!paused);
                NotifyGlowChanged(d.gameObject);
            }
        }

        public static void ForgetGlowPause(GlowParts g)
        {
            if (g == null) return;
            s_pausedGlows.Remove(g.Node);
            var avatar = AvatarLookup.FindAvatarRoot(g.Node);
            if (avatar == null) return;
            var mine = new HashSet<string>(g.Decals.Where(d => d != null).Select(d => PathUnder(d.transform, avatar.transform)));
            s_pausedPaths.RemoveAll(kv => kv.Key == avatar.name && mine.Contains(kv.Value));
        }

        public static void ForgetAllGlowPauses()
        {
            s_pausedGlows.Clear();
            s_pausedPaths.Clear();
        }

        public static int PausedGlowSide(GlowParts g)
        {
            if (g == null) return -1;
            var lit = Enumerable.Range(0, g.Decals.Length).Where(c => g.Decals[c] != null && !IsBlack(GetDecalColor(g.Decals[c]))).ToList();
            return lit.Count == 1 ? lit[0] : -1;
        }

        internal static void WakePausedGlows(GameObject root)
        {
            var name = root.name.Replace("(Clone)", "").Trim();
            foreach (var kv in s_pausedPaths)
            {
                if (kv.Key != name) continue;
                var t = root.transform.Find(kv.Value);
                if (t != null && !t.gameObject.activeSelf) t.gameObject.SetActive(true);
            }
        }

        static string PathUnder(Transform t, Transform root)
        {
            var names = new List<string>();
            for (; t != null && t != root; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names);
        }

        static void SetDecalColorQuiet(SingleGradationDecal d, Color c)
        {
            var so = new SerializedObject(d);
            so.FindProperty(GradientProperty).gradientValue = new Gradient
            {
                mode = GradientMode.Blend,
                colorKeys = new[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) },
                alphaKeys = new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) },
            };
            so.ApplyModifiedPropertiesWithoutUndo();
            NotifyGlowChanged(d.gameObject);
            NotifyGlowChanged(d);
        }

        static void NotifyGlowChanged(UnityEngine.Object obj)
        {
#if AC_CHCT_NDMF_PRESENT
            nadena.dev.ndmf.preview.ChangeNotifier.NotifyObjectUpdate(obj);
#endif
        }

        // SerializedObject で書く（Prefab のインスタンスでは上書きとして残すため）
        static void WriteSetting(GlowParts g, Action<SerializedObject> write) => WriteSetting(g.Setting, write);

        static void WriteSetting(HairGlowSetting s, Action<SerializedObject> write)
        {
            Undo.RecordObject(s, UndoLabel);
            var so = new SerializedObject(s);
            write(so);
            so.ApplyModifiedProperties();
        }

        public static bool IsGlowMaterialOnAvatar(ColoringProduct target, GlowParts g)
        {
            if (target == null || target.Avatar == null || g == null) return false;
            var mats = new HashSet<Material>(g.Setting.TargetMaterials.Where(m => m != null));
            if (mats.Count == 0) return false;
            foreach (var r in target.Avatar.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                    if (m != null && mats.Contains(m)) return true;
            return false;
        }
    }
}
#endif
#endif
