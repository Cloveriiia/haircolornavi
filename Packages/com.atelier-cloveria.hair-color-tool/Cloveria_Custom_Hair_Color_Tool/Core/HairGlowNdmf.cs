#if UNITY_EDITOR
// versionDefines では「無いとき」のシンボルを作れないため、PRESENT の裏返しで作る
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT && AC_CHCT_NDMF_PRESENT
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using nadena.dev.ndmf.preview;
using net.rs64.TexTransTool;
using net.rs64.TexTransTool.Decal;
using net.rs64.TexTransTool.IslandSelector;
using UnityEditor;
using UnityEngine;

[assembly: ExportsPlugin(typeof(AtelierCloveria.CustomHairColorTool.HairGlowPlugin))]

namespace AtelierCloveria.CustomHairColorTool
{
    // TTT より前に、マテリアルの複製へ黒い下地と発光を設定（TTT は書き先の画像が空のマテリアルには描かないため）
    public sealed class HairGlowPlugin : Plugin<HairGlowPlugin>
    {
        public override string QualifiedName => "atelier-cloveria.custom-hair-color-tool";
        public override string DisplayName => ToolInfo.ToolName;

        protected override void Configure()
        {
#if AC_CHCT_MA_PRESENT
            InPhase(BuildPhase.Generating).Run(HairGlowTogglePass.Instance);
#endif

            InPhase(BuildPhase.Transforming)
                .BeforePlugin("net.rs64.tex-trans-tool")
                .Run(HairOverlaySlotPass.Instance)
                .PreviewingWith(new HairOverlaySlotFilter())
                .Then.Run(HairGlowPass.Instance)
                .PreviewingWith(new HairGlowFilter())
                .Then.Run(HairEmptyDecalPass.Instance)
                .Then.Run(HairShapeKeyZeroPass.Instance)
                .PreviewingWith(new HairShapeKeyZeroFilter())
                .Then.Run(HairSeamCutPass.Instance)
                .Then.Run(HairUvWrapPass.Instance)
                .PreviewingWith(new HairUvWrapFilter())
                .Then.Run(HairPatternFindPass.Instance);

            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .Run(HairShapeKeyRezeroPass.Instance);

            var optimizing = InPhase(BuildPhase.Optimizing)
                .AfterPlugin("net.rs64.tex-trans-tool")
                .BeforePlugin("com.anatawa12.avatar-optimizer");
            optimizing.WithRequiredExtension(typeof(AnimatorServicesContext), s => s.Run(HairPatternSweepPass.Instance));
            optimizing.Run(HairWavePass.Instance)
                .PreviewingWith(new HairGlowFilter(true))
                .Then.Run(HairUvWrapRestorePass.Instance)
                .PreviewingWith(new HairSeamCutPreviewFilter())
                .Then.Run(HairOverlaySlotRestorePass.Instance)
                .Then.Run(HairFlowUvPass.Instance)
                .PreviewingWith(new HairFlowBakedFilter())
                .Then.Run(HairShapeKeyRestorePass.Instance)
                .PreviewingWith(new HairShapeKeyRestoreFilter())
                .Then.Run(HairSeamCutCleanupPass.Instance);
#if AC_CHCT_MA_PRESENT
            optimizing.WithRequiredExtension(typeof(AnimatorServicesContext), s => s.Run(HairGlowSwapPass.Instance));
#endif
        }
    }

    sealed class HairShapeKeyState
    {
        public readonly Dictionary<SkinnedMeshRenderer, float[]> Weights = new Dictionary<SkinnedMeshRenderer, float[]>();
        public readonly Dictionary<SkinnedMeshRenderer, bool[]> Zeroed = new Dictionary<SkinnedMeshRenderer, bool[]>();
    }

    sealed class HairEmptyDecalPass : Pass<HairEmptyDecalPass>
    {
        public override string DisplayName => "塗る毛束の無い Decal を外す";

        protected override void Execute(BuildContext context) => HairColorCore.HideEmptyDecals(context.AvatarRootObject);
    }

    sealed class HairPatternState
    {
        public readonly List<Transform> Roots = new List<Transform>();
        public readonly HashSet<Transform> Made = new HashSet<Transform>();
    }

    sealed class HairPatternFindPass : Pass<HairPatternFindPass>
    {
        public override string DisplayName => "カラーパターンの根を控える";

        protected override void Execute(BuildContext context)
        {
            var s = context.GetState<HairPatternState>();
            foreach (var r in HairColorCore.PatternRoots(context.AvatarRootObject))
            {
                s.Roots.Add(r);
                foreach (var c in r.GetComponentsInChildren<ITexTransToolStableComponent>(true))
                    for (var t = ((Component)c).transform; t != null && t != r.parent; t = t.parent) s.Made.Add(t);
            }
        }
    }

    sealed class HairPatternSweepPass : Pass<HairPatternSweepPass>
    {
        public override string DisplayName => "空になったカラーパターンの GameObject を消す";

        protected override void Execute(BuildContext context)
        {
            var s = context.GetState<HairPatternState>();
            var roots = s.Roots.Where(t => t != null).ToList();
            if (roots.Count == 0) return;
            var anim = context.Extension<AnimatorServicesContext>();
            var referenced = HairColorCore.ReferencedObjects(context.AvatarRootObject);
            bool Keep(Transform t) => !s.Made.Contains(t) || t.GetComponents<Component>().Length > 1 || referenced.Contains(t.gameObject)
                || anim.AnimationIndex.GetClipsForObjectPath(anim.ObjectPathRemapper.GetVirtualPathForObject(t)).Any();
            foreach (var t in roots) HairColorCore.RemoveEmptyObjects(t, Keep);
        }
    }

    sealed class HairShapeKeyZeroPass : Pass<HairShapeKeyZeroPass>
    {
        public override string DisplayName => "髪のシェイプキーを 0 にする";

        protected override void Execute(BuildContext context)
        {
            var state = context.GetState<HairShapeKeyState>();
            var pairs = HairColorCore.ProductPinPairs(context.AvatarRootObject);
            foreach (var smr in HairColorCore.FindDecalTargetRenderers(context.AvatarRootObject, ComputeContext.NullContext))
            {
                if (smr.sharedMesh == null || state.Weights.ContainsKey(smr)) continue;
                var zero = HairColorCore.ShapeKeysToZero(smr, pairs);
                if (zero == null) continue;
                var n = smr.sharedMesh.blendShapeCount;
                var w = new float[n];
                for (var i = 0; i < n; i++) { w[i] = smr.GetBlendShapeWeight(i); if (zero[i]) smr.SetBlendShapeWeight(i, 0f); }
                state.Weights[smr] = w;
                if (!zero.All(x => x)) state.Zeroed[smr] = zero;
            }
        }
    }

    sealed class HairShapeKeyRezeroPass : Pass<HairShapeKeyRezeroPass>
    {
        public override string DisplayName => "髪のシェイプキーを 0 にし直す";

        protected override void Execute(BuildContext context)
        {
            var state = context.GetState<HairShapeKeyState>();
            foreach (var kv in state.Weights)
            {
                if (kv.Key == null || kv.Key.sharedMesh == null) continue;
                state.Zeroed.TryGetValue(kv.Key, out var zero);
                var n = Mathf.Min(kv.Value.Length, kv.Key.sharedMesh.blendShapeCount);
                for (var i = 0; i < n; i++)
                    if (zero != null ? zero[i] : kv.Value[i] != 0f) kv.Key.SetBlendShapeWeight(i, 0f);
            }
        }
    }

    public static partial class HairColorCore
    {
        internal static int HideEmptyDecals(GameObject root)
        {
            var n = 0;
            foreach (var d in root.GetComponentsInChildren<SingleGradationDecal>(true))
            {
                if (d == null || !d.gameObject.activeInHierarchy) continue;
                var sel = d.IslandSelector;
                if (!(sel is IslandSelectorOR || sel is IslandSelectorAND) || !sel.gameObject.activeInHierarchy || !UnderSelectorsNode(sel.transform)) continue;
                if (!SelectsNothing(sel)) continue;
                d.gameObject.SetActive(false);
                n++;
            }
            return n;
        }

        static bool UnderSelectorsNode(Transform t)
        {
            for (var p = t; p != null; p = p.parent) if (NameIs(p, SelectorsNodeName)) return true;
            return false;
        }

        internal static IEnumerable<Transform> PatternRoots(GameObject root) =>
            root.GetComponentsInChildren<Transform>(true)
                .Where(t => NameIs(t, CustomNodeName) && BuildColoringProduct(root, t.gameObject) != null)
                .Select(t => t.parent);

        internal static HashSet<GameObject> ReferencedObjects(GameObject root)
        {
            var result = new HashSet<GameObject>();
            foreach (var c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null || c is Transform) continue;
                var p = new SerializedObject(c).GetIterator();
                var enter = true;
                while (p.Next(enter))
                {
                    enter = p.propertyType != SerializedPropertyType.String;
                    if (p.propertyType != SerializedPropertyType.ObjectReference) continue;
                    if (p.objectReferenceValue is GameObject g) result.Add(g);
                    else if (p.objectReferenceValue is Component k && k != c) result.Add(k.gameObject);
                }
            }
            return result;
        }

        internal static void RemoveEmptyObjects(Transform t, System.Func<Transform, bool> keep)
        {
            if (keep(t)) return;
            if (t.GetComponentsInChildren<Transform>(true).All(x => !keep(x)))
            {
                Object.DestroyImmediate(t.gameObject);
                return;
            }
            foreach (var c in t.Cast<Transform>().ToList()) RemoveEmptyObjects(c, keep);
        }

        static bool SelectsNothing(AbstractIslandSelector s)
        {
            var or = s is IslandSelectorOR;
            if (!or && !(s is IslandSelectorAND)) return false;
            var any = false;
            for (var i = 0; i < s.transform.childCount; i++)
            {
                var c = s.transform.GetChild(i);
                var child = c.GetComponent<AbstractIslandSelector>();
                if (child == null || !c.gameObject.activeInHierarchy) continue;
                any = true;
                var empty = SelectsNothing(child);
                if (or && !empty) return false;
                if (!or && empty) return true;
            }
            return or || !any;
        }

        internal static List<SkinnedMeshRenderer> FindDecalTargetRenderers(GameObject avatar, ComputeContext context)
            => FindDecalTargetRenderers(avatar, context, out _, out _, out _);

        internal static List<SkinnedMeshRenderer> FindDecalTargetRenderers(GameObject avatar, ComputeContext context, out HashSet<ObjectReference> materials, out HashSet<Renderer> manual, out HashSet<string> properties)
        {
            var result = new List<SkinnedMeshRenderer>();
            var decals = context.GetComponentsInChildren<SingleGradationDecal>(avatar, true);
            var targets = materials = new HashSet<ObjectReference>();
            manual = new HashSet<Renderer>();
            properties = new HashSet<string>();
            var productRoot = GetProductRoot(FindProductUnder(avatar));
            if (productRoot == null || !HairGlow.ActiveUnder(productRoot.transform, avatar.transform, context)) return result;
            foreach (var d in decals)
            {
                if (!d.transform.IsChildOf(productRoot.transform)) continue;
                properties.Add(context.Observe(d, x => (string)x.TargetPropertyName));
                if (context.Observe(d, x => x.RendererSelector.Mode) == net.rs64.TexTransTool.RendererSelectMode.Manual)
                    manual.UnionWith(context.Observe(d, x => x.RendererSelector.ManualSelections.ToArray(), (a, b) => a.SequenceEqual(b)).Where(r => r != null));
                else if (context.Observe(d, x => x.RendererSelector.UseMaterialFilteringForAutoSelect))
                    foreach (var m in context.Observe(d, x => x.RendererSelector.AutoSelectFilterMaterials.ToArray(), (a, b) => a.SequenceEqual(b))) if (m != null) materials.Add(ObjectRegistry.GetReference(m));
            }
            foreach (var smr in context.GetComponentsInChildren<SkinnedMeshRenderer>(avatar, true))
                if (manual.Contains(smr) || context.Observe(smr, x => x.sharedMaterials, (a, b) => a.SequenceEqual(b)).Any(m => m != null && targets.Contains(ObjectRegistry.GetReference(m))))
                    result.Add(smr);
            return result;
        }

        internal static List<PinPair> ProductPinPairs(GameObject avatar)
        {
            var root = GetProductRoot(FindProductUnder(avatar));
            var pins = root != null ? root.GetComponentsInChildren<PinIslandSelector>(true).ToList() : new List<PinIslandSelector>();
            return StrandPicker.PairStrandPins(pins, new List<PinIslandSelector>(), null);
        }

        internal static bool[] ShapeKeysToZero(SkinnedMeshRenderer smr, List<PinPair> pairs)
        {
            var n = smr.sharedMesh.blendShapeCount;
            var w = new float[n];
            for (var i = 0; i < n; i++) w[i] = smr.GetBlendShapeWeight(i);
            if (pairs.Count == 0 || w.All(x => x == 0f)) return null;
            var now = PinsOnStrands(smr, pairs);
            for (var i = 0; i < n; i++) smr.SetBlendShapeWeight(i, 0f);
            var best = PinsOnStrands(smr, pairs);
            bool[] zero = null;
            if (best > now) zero = Enumerable.Repeat(true, n).ToArray();
            else
            {
                var mask = w.Select(x => x != 0f).ToArray();
                for (var i = 0; i < n; i++)
                {
                    if (!mask[i]) continue;
                    smr.SetBlendShapeWeight(i, w[i]);
                    var count = PinsOnStrands(smr, pairs);
                    if (count > best) { best = count; mask[i] = false; }
                    else smr.SetBlendShapeWeight(i, 0f);
                }
                if (best > now) zero = mask;
            }
            for (var i = 0; i < n; i++) smr.SetBlendShapeWeight(i, w[i]);
            return zero;
        }

        static int PinsOnStrands(SkinnedMeshRenderer smr, List<PinPair> pairs)
        {
            var islands = StrandPicker.BuildStrandIslands(new Renderer[] { smr }, null);
            StrandPicker.MatchIslandsToPairs(islands, pairs);
            return islands.SelectMany(i => i.Pairs).Distinct().Count();
        }

        internal static ImmutableList<RenderGroup> ShapeKeyPreviewGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            foreach (var avatar in context.GetAvatarRoots())
            {
                var renderers = FindDecalTargetRenderers(avatar, context);
                if (renderers.Count > 0) groups.Add(RenderGroup.For(renderers));
            }
            return groups.ToImmutable();
        }
    }

    sealed class HairShapeKeyRestorePass : Pass<HairShapeKeyRestorePass>
    {
        public override string DisplayName => "髪のシェイプキーを戻す";

        protected override void Execute(BuildContext context)
        {
            var state = context.GetState<HairShapeKeyState>();
            foreach (var kv in state.Weights)
            {
                if (kv.Key == null || kv.Key.sharedMesh == null) continue;
                state.Zeroed.TryGetValue(kv.Key, out var zero);
                var n = Mathf.Min(kv.Value.Length, kv.Key.sharedMesh.blendShapeCount);
                for (var i = 0; i < n; i++)
                    if (zero == null || zero[i]) kv.Key.SetBlendShapeWeight(i, kv.Value[i]);
            }
        }
    }

    sealed class HairShapeKeyZeroFilter : IRenderFilter
    {
        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context) => HairColorCore.ShapeKeyPreviewGroups(context);

        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var root = context.GetAvatarRoot(group.Renderers[0].gameObject);
            var node = new HairShapeKeyZeroNode(root != null ? HairColorCore.ProductPinPairs(root) : new List<PinPair>());
            foreach (var (original, _) in proxyPairs)
            {
                var smr = (SkinnedMeshRenderer)original;
                if (smr.sharedMesh == null) continue;
                context.Observe(smr, x => Enumerable.Range(0, x.sharedMesh.blendShapeCount).Select(x.GetBlendShapeWeight).ToArray(), (a, b) => a.SequenceEqual(b));
            }
            return Task.FromResult<IRenderFilterNode>(node);
        }
    }

    sealed class HairShapeKeyZeroNode : IRenderFilterNode
    {
        internal static readonly Dictionary<Renderer, float[]> Saved = new Dictionary<Renderer, float[]>();
        readonly List<PinPair> _pairs;
        readonly Dictionary<Renderer, bool[]> _zero = new Dictionary<Renderer, bool[]>();

        public HairShapeKeyZeroNode(List<PinPair> pairs) => _pairs = pairs;

        public RenderAspects WhatChanged => RenderAspects.Shapes;

        public void OnFrame(Renderer original, Renderer proxy)
        {
            var smr = (SkinnedMeshRenderer)proxy;
            if (smr.sharedMesh == null) return;
            if (!_zero.TryGetValue(original, out var zero)) _zero[original] = zero = HairColorCore.ShapeKeysToZero(smr, _pairs);
            if (zero == null) return;
            var w = new float[smr.sharedMesh.blendShapeCount];
            for (var i = 0; i < w.Length; i++) { w[i] = smr.GetBlendShapeWeight(i); if (zero[i]) smr.SetBlendShapeWeight(i, 0f); }
            Saved[proxy] = w;
        }
    }

    sealed class HairShapeKeyRestoreFilter : IRenderFilter
    {
        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context) => HairColorCore.ShapeKeyPreviewGroups(context);

        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
            => Task.FromResult<IRenderFilterNode>(new HairShapeKeyRestoreNode());
    }

    sealed class HairShapeKeyRestoreNode : IRenderFilterNode
    {
        public RenderAspects WhatChanged => RenderAspects.Shapes;

        public void OnFrame(Renderer original, Renderer proxy)
        {
            if (!HairShapeKeyZeroNode.Saved.TryGetValue(proxy, out var w)) return;
            HairShapeKeyZeroNode.Saved.Remove(proxy);
            var smr = (SkinnedMeshRenderer)proxy;
            if (smr.sharedMesh == null) return;
            var n = Mathf.Min(w.Length, smr.sharedMesh.blendShapeCount);
            for (var i = 0; i < n; i++) smr.SetBlendShapeWeight(i, w[i]);
        }
    }

    sealed class HairGlowPass : Pass<HairGlowPass>
    {
        public override string DisplayName => "髪の発光の設定";

        protected override void Execute(BuildContext context)
        {
            var root = context.AvatarRootObject;
            HairColorCore.WakePausedGlows(root);
            var settings = root.GetComponentsInChildren<HairGlowSetting>(true);
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var copies = new Dictionary<Material, Material>();
            foreach (var s in settings)
            {
                if (!HairGlow.ActiveUnder(s.transform, root.transform, ComputeContext.NullContext) || !HairGlow.IsUsable(s)) continue;
                var pads = HairColorCore.GlowPaddings(root, s, HairColorCore.AddCutGlowDecals(root, s));
                foreach (var d in s.GetComponentsInChildren<SingleGradationDecal>(true)) d.Padding = Mathf.Max(pads.TryGetValue(d, out var p) ? p : d.Padding, HairGlow.EdgePadding);
                var wave = HairColorCore.IsWave(s);
                var look = wave ? HairWave.Look(s, HairColorCore.WaveBandOf(s)) : default;
                if (wave)
                {
                    foreach (var d in s.GetComponentsInChildren<SingleGradationDecal>(true)) d.Gradient = HairColorCore.PaintedGlow(s, d.Gradient);
                    context.GetState<HairWaveState>().Looks.Add(look);
                }
                else if (s.WaveOn) HairColorCore.RepaintColorGlow(root, s);
                HairFlowUv.Keep(context, s);
                // 元が同じかで見る（先に動いた別のプラグインが複製に差し替えていても当てるため）
                var blackOf = new Dictionary<ObjectReference, Texture2D>();
                for (var i = 0; i < s.TargetMaterials.Length; i++)
                    if (s.TargetMaterials[i] != null) blackOf[ObjectRegistry.GetReference(s.TargetMaterials[i])] = s.BlackMaps[i];
                foreach (var r in renderers)
                {
                    var mats = r.sharedMaterials;
                    var changed = false;
                    for (var i = 0; i < mats.Length; i++)
                    {
                        var m = mats[i];
                        if (m == null || !blackOf.TryGetValue(ObjectRegistry.GetReference(m), out var black)) continue;
                        if (!copies.TryGetValue(m, out var copy))
                        {
                            // 焼き込みツールは元の名前で始まるかで探す
                            copy = new Material(m) { name = m.name + "_Glow" };
                            HairGlow.Apply(copy, s, black);
                            if (wave) HairWave.Reserve(copy, look);
                            context.AssetSaver.SaveAsset(copy);
                            // 登録しないと色の Decal まで当たらなくなる（TTT は対象のマテリアルかをこの台帳で見るため）
                            ObjectRegistry.RegisterReplacedObject(m, copy);
                            copies[m] = copy;
                        }
                        mats[i] = copy;
                        changed = true;
                    }
                    if (changed) r.sharedMaterials = mats;
                }
            }
            foreach (var s in settings) Object.DestroyImmediate(s);
        }
    }

    static class HairGlow
    {
        public const float EdgePadding = 1f;
        const float HairColorMainStrength = 0.3f;
        const float HairColorBrightnessGain = 1.08f;

        // TTT のオン・オフの判定に合わせる（アバター自身のオン・オフは見ない）
        public static bool ActiveUnder(Transform t, Transform avatar, ComputeContext context)
        {
            for (; t != null && t != avatar; t = t.parent)
                if (!context.Observe(t.gameObject, g => g.activeSelf)) return false;
            return true;
        }

        public static bool IsUsable(HairGlowSetting s)
            => s.BlackMaps.Length == s.TargetMaterials.Length && s.BlackMaps.All(b => b != null)
               && (s.EmissionPrefix == "_Emission" || s.EmissionPrefix == "_Emission2nd");

        public static void Apply(Material m, HairGlowSetting s, Texture map)
        {
            var p = s.EmissionPrefix;
            var hairColor = HairColorCore.IsColorGlowSetting(s);
            var strength = hairColor ? s.Strength * HairColorBrightnessGain : s.Strength;
            if (m.HasProperty(p + "Map")) m.SetTexture(p + "Map", map);
            SetFloat(m, "_Use" + p.Substring(1), 1f);
            if (m.HasProperty(p + "Color")) m.SetColor(p + "Color", new Color(strength, strength, strength, 1f));
            SetFloat(m, p + "Blend", 1f);
            SetFloat(m, p + "MainStrength", hairColor ? HairColorMainStrength : 0f);
            SetVector(m, p + "Blink", new Vector4(0f, 0f, Mathf.PI, 0f));
            SetVector(m, p + "Map_ScrollRotate", Vector4.zero);
            SetFloat(m, p + "Map_UVMode", 0f);
            if (m.HasProperty(p + "BlendMask"))
            {
                // 流さないときはマスクを空に（lilToon は空のマスクを白とみなし全部光る）
                m.SetTexture(p + "BlendMask", s.FlowOn ? s.FlowMask : null);
                m.SetTextureScale(p + "BlendMask", s.FlowMaskTiling);
            }
            var speed = HairColorCore.FlowSpeedOrDefault(s.FlowSpeed);
            SetVector(m, p + "BlendMask_ScrollRotate", new Vector4(0f, s.FlowReverse ? -speed : speed, 0f, 0f));
        }

        static void SetFloat(Material m, string name, float v) { if (m.HasProperty(name)) m.SetFloat(name, v); }
        static void SetVector(Material m, string name, Vector4 v) { if (m.HasProperty(name)) m.SetVector(name, v); }
    }

    // TTT のプレビューは元のマテリアル（発光の画像が空）で当て先を決めるため、光る毛束は自前で塗る
    // 塗り方は TTT の Decal に合わせる（並び順に塗り、後ろの Decal が上に乗る）
    // ウェーブは TTT の後に置く（TTT のプレビューも同じ Decal を発光の画像へ塗り、先に置くとアルファが不透明に戻るため）
    sealed class HairGlowFilter : IRenderFilter
    {
        readonly bool _wave;

        public HairGlowFilter(bool wave = false) => _wave = wave;

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            foreach (var root in context.GetAvatarRoots())
            {
                var s = ActiveSetting(context, root);
                if (s == null || context.Observe(s, HairColorCore.IsWave) != _wave) continue;
                var targets = context.Observe(s, x => x.TargetMaterials.Where(m => m != null).ToArray(), (a, b) => a.SequenceEqual(b));
                var renderers = context.GetComponentsInChildren<Renderer>(root, true)
                    .Where(r => r is SkinnedMeshRenderer || r is MeshRenderer)
                    .Where(r => context.Observe(r, x => x.sharedMaterials, (a, b) => a.SequenceEqual(b)).Any(m => m != null && targets.Contains(m)))
                    .ToList();
                if (renderers.Count > 0) groups.Add(RenderGroup.For(renderers));
            }
            return groups.ToImmutable();
        }

        static HairGlowSetting ActiveSetting(ComputeContext context, GameObject root)
        {
            foreach (var s in context.GetComponentsInChildren<HairGlowSetting>(root, true))
                if (context.ActiveInHierarchy(s.gameObject) && HairGlow.IsUsable(s)) return s;
            return null;
        }

        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var root = context.GetAvatarRoot(group.Renderers[0].gameObject);
            var s = root != null ? ActiveSetting(context, root) : null;
            if (s == null) return Task.FromResult<IRenderFilterNode>(new HairGlowNode()); // NDMF は返したノードの OnFrame・Dispose を呼ぶため、空でも返す
            context.Observe(s, x => (x.EmissionPrefix, x.Strength, x.FlowMask, x.FlowMaskTiling, x.FlowOn, x.FlowReverse, x.FlowSpeed));
            context.Observe(s, x => x.BlackMaps.ToArray(), (a, b) => a.SequenceEqual(b));
            context.Observe(s, x => (x.WaveOn, x.WaveColorA, x.WaveColorB, x.WaveSeconds, x.WaveBreath, x.WaveStrength));

            // 下地ごとに1枚（アップロード時に TTT が下地ごとに1枚描くのに合わせる）
            var node = new HairGlowNode();
            var still = _wave ? context.Observe(HairColorCore.WavePreview) : 0;
            var (colorA, colorB) = HairColorCore.WaveBandColors(s);
            if (_wave) node.Band = still == 1 ? HairColorCore.DrawWaveBand(colorB, colorA) : HairColorCore.DrawWaveBand(colorA, colorB);
            var look = HairWave.Look(s, node.Band);
            var mapOf = new Dictionary<Material, RenderTexture>();
            for (var i = 0; i < s.TargetMaterials.Length; i++)
            {
                var m = s.TargetMaterials[i];
                if (m == null || mapOf.ContainsKey(m)) continue;
                var black = s.BlackMaps[i];
                var sameBlack = new HashSet<Material>(s.TargetMaterials.Where((t, j) => t != null && s.BlackMaps[j] == black));
                var map = HairColorCore.PaintGlowMap(context, s, black.width, group.Renderers, sameBlack);
                node.Maps.Add(map);
                if (_wave)
                {
                    var painted = map;
                    map = new RenderTexture(painted.width, painted.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = painted.name, hideFlags = HideFlags.HideAndDontSave };
                    HairWave.MoveLightToAlpha(painted, map);
                    node.Maps.Add(map);
                }
                foreach (var t in sameBlack) mapOf[t] = map;
            }
            node.Flow = HairFlowMeshes.Create(context, root, s, proxyPairs);
            foreach (var (original, proxy) in proxyPairs)
            {
                var om = original.sharedMaterials;
                var pm = proxy.sharedMaterials;
                for (var i = 0; i < pm.Length && i < om.Length; i++)
                {
                    if (om[i] == null || pm[i] == null || !mapOf.TryGetValue(om[i], out var map)) continue;
                    var copy = new Material(pm[i]) { name = pm[i].name + "_Glow" };
                    HairGlow.Apply(copy, s, map);
                    if (_wave) HairWave.Apply(copy, look, map, still >= 0);
                    node.Flow?.Swap(om[i], copy);
                    ObjectRegistry.RegisterReplacedObject(pm[i], copy);
                    node.Materials.Add(copy);
                    pm[i] = copy;
                }
                proxy.sharedMaterials = pm;
                node.ByOriginal[original] = pm;
            }
            return Task.FromResult<IRenderFilterNode>(node);
        }
    }

    sealed class HairGlowNode : IRenderFilterNode
    {
        public readonly List<RenderTexture> Maps = new List<RenderTexture>();
        public readonly List<Material> Materials = new List<Material>();
        public readonly Dictionary<Renderer, Material[]> ByOriginal = new Dictionary<Renderer, Material[]>();
        public HairFlowMeshes Flow;
        public Texture2D Band;

        public RenderAspects WhatChanged => RenderAspects.Material | RenderAspects.Texture | RenderAspects.Mesh;

        // プレビューの複製は毎フレーム元の Renderer の値で上書きされるため、入れ直す
        public void OnFrame(Renderer original, Renderer proxy)
        {
            if (ByOriginal.TryGetValue(original, out var mats)) proxy.sharedMaterials = mats;
            Flow?.OnFrame(original, proxy);
        }

        public void Dispose()
        {
            Flow?.Dispose();
            Flow = null;
            foreach (var m in Materials) Object.DestroyImmediate(m);
            Materials.Clear();
            foreach (var map in Maps) { map.Release(); Object.DestroyImmediate(map); }
            Maps.Clear();
            if (Band != null) Object.DestroyImmediate(Band);
        }
    }

    public static partial class HairColorCore
    {
        static Material s_glowPaintMat, s_glowBlendMat;

        static Material GlowPaintMaterial(UnityEngine.Rendering.BlendMode dst, UnityEngine.Rendering.CompareFunction zTest)
        {
            var m = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
            m.SetInt("_DstBlend", (int)dst);
            m.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            m.SetInt("_ZWrite", zTest == UnityEngine.Rendering.CompareFunction.Always ? 0 : 1);
            m.SetInt("_ZTest", (int)zTest);
            return m;
        }

        internal static RenderTexture PaintGlowMap(ComputeContext context, HairGlowSetting s, int size, IEnumerable<Renderer> renderers, ICollection<Material> targets)
        {
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "HairGlowPreview", hideFlags = HideFlags.HideAndDontSave };
            rt.Create();

            List<PinIslandSelector> ActivePins(Transform selector)
            {
                var pins = new List<PinIslandSelector>();
                StrandPicker.CollectStrandPins(selector, pins);
                return pins.Where(p => context.ActiveInHierarchy(p.gameObject)).ToList();
            }

            var clipAll = IsColorGlowSetting(s);
            var layers = new List<(Gradient grad, Matrix4x4 toLocal, List<PinIslandSelector> pins, bool clip)>();
            foreach (var d in context.GetComponentsInChildren<SingleGradationDecal>(s.gameObject, true))
            {
                if (!context.ActiveInHierarchy(d.gameObject)) continue;
                var grad = PaintedGlow(s, context.Observe(d, x => GetDecalGradientRaw(x), SameKeys));
                var selector = context.Observe(d, x => x.IslandSelector);
                if (selector == null) continue;
                layers.Add((grad, context.ObserveTransformPosition(d.transform).worldToLocalMatrix, ActivePins(selector.transform), clipAll));
            }
            foreach (var (glow, cut) in CutGlowPairs(AvatarLookup.FindAvatarRoot(s.gameObject), s))
            {
                if (!context.ActiveInHierarchy(glow.gameObject)) continue;
                var grad = PaintedGlow(s, context.Observe(glow, x => GetDecalGradientRaw(x), SameKeys));
                var selector = context.Observe(cut, x => x.IslandSelector);
                layers.Add((grad, context.ObserveTransformPosition(cut.transform).worldToLocalMatrix, ActivePins(selector.transform), true));
            }

            var islands = StrandPicker.BuildStrandIslands(renderers, new HashSet<Material>(s.TargetMaterials.Where(m => m != null)));
            if (s_glowPaintMat == null) s_glowPaintMat = GlowPaintMaterial(UnityEngine.Rendering.BlendMode.Zero, UnityEngine.Rendering.CompareFunction.Always);
            if (s_glowBlendMat == null) s_glowBlendMat = GlowPaintMaterial(UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha, UnityEngine.Rendering.CompareFunction.Less);
            var linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            var prev = RenderTexture.active;
            var prevSrgb = GL.sRGBWrite;
            GL.sRGBWrite = linear; // カメラの描画の外では sRGB の変換が効かないことがあるため明示
            RenderTexture.active = rt;
            GL.Clear(false, true, Color.black);
            GL.PushMatrix();
            GL.LoadOrtho();
            foreach (var (grad, toLocal, pins, clip) in layers)
            {
                StrandPicker.MatchIslandsToPairs(islands, StrandPicker.PairStrandPins(pins, new List<PinIslandSelector>(), null));
                var keys = grad.colorKeys;
                var solid = keys.All(k => k.color == keys[0].color) && grad.alphaKeys.All(k => k.alpha >= 1f);
                var shade = !solid && keys.All(k => k.color.maxColorComponent <= 0f);
                if (!solid) GL.Clear(true, false, Color.black);
                (solid ? s_glowPaintMat : s_glowBlendMat).SetPass(0);
                var uvs = new List<Vector2>();
                var colors = new List<Color>();
                void Vertex(Vector2 uv, float y)
                {
                    // TTT が書く画素と同じ値にするため、リニアのときは色をリニアに直す
                    if (solid) colors.Add(linear ? keys[0].color.linear : keys[0].color);
                    else
                    {
                        var c = grad.Evaluate(Mathf.Clamp01(y));
                        var p = new Color(c.r * c.a, c.g * c.a, c.b * c.a, c.a);
                        // 黒いぼかしは、ビルドと同じく見た目の明るさのまま混ぜる
                        if (shade && linear) colors.Add(new Color(0f, 0f, 0f, 1f - Mathf.GammaToLinearSpace(1f - c.a)));
                        else colors.Add(linear ? p.linear : p);
                    }
                    uvs.Add(uv);
                }
                foreach (var isl in islands)
                {
                    if (isl.Pairs.Count == 0 || !targets.Contains(isl.Renderer.sharedMaterials[isl.SubMesh])) continue;
                    if (clip) DrawInsideY01(isl, toLocal, Vertex);
                    else for (var i = 0; i < isl.TriUv.Length; i++) Vertex(isl.TriUv[i] - HairUvWrap.TileOf(isl.TriUv, i), toLocal.MultiplyPoint3x4(isl.TriWorld[i]).y);
                }
                foreach (var shift in GlowEdgeShifts(size, size))
                {
                    GL.Begin(GL.TRIANGLES);
                    for (var i = 0; i < uvs.Count; i++)
                    {
                        GL.Color(colors[i]);
                        GL.Vertex3(uvs[i].x + shift.x, uvs[i].y + shift.y, 0f);
                    }
                    GL.End();
                }
            }
            GL.PopMatrix();
            RenderTexture.active = prev;
            GL.sRGBWrite = prevSrgb;
            return rt;
        }

        static Vector2[] GlowEdgeShifts(int width, int height)
        {
            float x = 1f / width, y = 1f / height;
            return new[] { Vector2.zero, new Vector2(x, y), new Vector2(-x, y), new Vector2(x, -y), new Vector2(-x, -y) };
        }

        internal static List<(SingleGradationDecal glow, SingleGradationDecal cut)> CutGlowPairs(GameObject avatar, HairGlowSetting s)
        {
            var pairs = new List<(SingleGradationDecal glow, SingleGradationDecal cut)>();
            var target = FindProductUnder(avatar);
            if (target == null) return pairs;
            foreach (var mt in target.ModeParts.Values)
            {
                if (mt.Glow == null || mt.Glow.Node != s.gameObject) continue;
                for (var c = 0; c < mt.Glow.Decals.Length; c++)
                    if (mt.Followers.TryGetValue(mt.Decals[c], out var cuts))
                        foreach (var cut in cuts) pairs.Add((mt.Glow.Decals[c], cut));
            }
            return pairs;
        }

        internal static List<(SingleGradationDecal glow, SingleGradationDecal cut)> AddCutGlowDecals(GameObject avatar, HairGlowSetting s)
        {
            var added = new List<(SingleGradationDecal glow, SingleGradationDecal cut)>();
            foreach (var (glow, cut) in CutGlowPairs(avatar, s))
            {
                var go = new GameObject(cut.name + GlowSuffix);
                go.transform.SetParent(cut.transform, false);
                go.transform.SetParent(s.transform, true);
                go.SetActive(glow.gameObject.activeSelf);
                var d = go.AddComponent<SingleGradationDecal>();
                EditorUtility.CopySerialized(glow, d);
                d.IslandSelector = cut.IslandSelector;
                added.Add((d, cut));
            }
            return added;
        }

        internal static Dictionary<SingleGradationDecal, float> GlowPaddings(GameObject avatar, HairGlowSetting s, List<(SingleGradationDecal glow, SingleGradationDecal cut)> cutGlows)
        {
            var pads = new Dictionary<SingleGradationDecal, float>();
            var custom = s.transform;
            while (custom != null && !NameIs(custom, CustomNodeName)) custom = custom.parent;
            var target = custom != null ? BuildColoringProduct(avatar, custom.gameObject) : null;
            if (target == null) return pads;
            bool Paints(SingleGradationDecal d) => d != null && d.gameObject.activeSelf && GetDecalGradientRaw(d).alphaKeys.Any(a => a.alpha > 0f);
            float? ColorPadding(ColoringModeParts mt, int c)
            {
                var painting = IsPerColorGradientOn(mt.Grad, c) ? mt.Grad.Decals[c].Where(Paints).ToList() : new[] { mt.Decals[c] }.Where(Paints).ToList();
                return painting.Count > 0 ? painting.Max(d => d.Padding) : (float?)null;
            }
            foreach (var mt in target.ModeParts.Values)
            {
                if (mt.Glow == null || mt.Glow.Node != s.gameObject) continue;
                for (var c = 0; c < mt.Glow.Decals.Length; c++)
                    if (ColorPadding(mt, c) is float p) pads[mt.Glow.Decals[c]] = p;
            }
            foreach (var (glow, cut) in cutGlows)
                if (Paints(cut)) pads[glow] = cut.Padding;
            var mode = IsColorGlowSetting(s) ? GetColoringMode(target) : null;
            if (!mode.HasValue) return pads;
            var g = FindColorGlow(target);
            if (g == null || g.Node != s.gameObject) return pads;
            var src = ColorGlowSourcesFor(target, mode.Value, s);
            var parts = target.ModeParts[mode.Value];
            var widest = parts.Decals.Concat(parts.Followers.Values.SelectMany(f => f))
                .Concat(parts.Grad != null ? Enumerable.Range(0, parts.Grad.ColorCount).Where(c => IsPerColorGradientOn(parts.Grad, c)).SelectMany(c => parts.Grad.Decals[c]) : Enumerable.Empty<SingleGradationDecal>())
                .Where(d => d != null).Select(d => d.Padding).DefaultIfEmpty(0f).Max();
            for (var i = 0; i < g.Decals.Length; i++)
                pads[g.Decals[i]] = i < src.Count && IsColorGlowOf(g.Decals[i], src[i]) ? src[i].Hair.Padding : widest;
            return pads;
        }

        static void DrawInsideY01(StrandIsland isl, Matrix4x4 toLocal, System.Action<Vector2, float> vertex)
        {
            for (var i = 0; i + 2 < isl.TriUv.Length; i += 3)
            {
                var poly = new List<(Vector2 uv, float y)>(5);
                var tile = HairUvWrap.TileOf(isl.TriUv, i);
                for (var k = 0; k < 3; k++) poly.Add((isl.TriUv[i + k] - tile, toLocal.MultiplyPoint3x4(isl.TriWorld[i + k]).y));
                poly = ClipY(ClipY(poly, 0f, 1f), 1f, -1f);
                for (var k = 1; k + 1 < poly.Count; k++)
                {
                    vertex(poly[0].uv, poly[0].y);
                    vertex(poly[k].uv, poly[k].y);
                    vertex(poly[k + 1].uv, poly[k + 1].y);
                }
            }
        }

        static List<(Vector2 uv, float y)> ClipY(List<(Vector2 uv, float y)> poly, float bound, float side)
        {
            var result = new List<(Vector2 uv, float y)>(poly.Count + 1);
            for (var i = 0; i < poly.Count; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % poly.Count];
                float da = side * (a.y - bound), db = side * (b.y - bound);
                if (da >= 0f) result.Add(a);
                if ((da >= 0f) != (db >= 0f)) result.Add((Vector2.Lerp(a.uv, b.uv, da / (da - db)), bound));
            }
            return result;
        }
    }
}
#endif
#endif
