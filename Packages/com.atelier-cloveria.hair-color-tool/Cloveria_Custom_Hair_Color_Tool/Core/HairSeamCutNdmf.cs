#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

namespace AtelierCloveria.CustomHairColorTool
{
    public static partial class HairSeamCut
    {
        // 焼き込みツールは枠ごとに画像1枚を書き出すため、左右で画像が分かれると片側の色が落ちる
        public static bool Skip;
    }
}

#if !TTT_ABSENT && AC_CHCT_NDMF_PRESENT
namespace AtelierCloveria.CustomHairColorTool
{
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.Linq;
    using System.Threading.Tasks;
    using nadena.dev.ndmf;
    using nadena.dev.ndmf.preview;
    using net.rs64.TexTransTool;
    using net.rs64.TexTransTool.Decal;
    using net.rs64.TexTransTool.IslandSelector;
    using Unity.Collections;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.Rendering;

    sealed class HairSeamCutState
    {
        public readonly Dictionary<Texture, Texture> OriginalOf = new Dictionary<Texture, Texture>();
        public readonly List<Renderer> Renderers = new List<Renderer>();
        public readonly Dictionary<ObjectReference, ObjectReference> RightOf = new Dictionary<ObjectReference, ObjectReference>();
    }

    sealed class HairSeamCutPass : Pass<HairSeamCutPass>
    {
        public override string DisplayName => "ツートンの境目で髪を切る";

        protected override void Execute(BuildContext context)
        {
            if (!HairSeamCut.Skip) HairSeamCut.Apply(context);
        }
    }

    sealed class HairSeamCutCleanupPass : Pass<HairSeamCutCleanupPass>
    {
        public override string DisplayName => "ツートンの境目の後始末";

        protected override void Execute(BuildContext context)
        {
            var state = context.GetState<HairSeamCutState>();
            foreach (var m in state.Renderers.Where(r => r != null).SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct())
                foreach (var p in m.GetTexturePropertyNames())
                    if (m.GetTexture(p) is Texture t && t != null && state.OriginalOf.TryGetValue(t, out var original)) m.SetTexture(p, original);
        }
    }

    public static partial class HairSeamCut
    {
        const string CutSuffix = "_Cut";
        const float Overlap = 0.005f;
        const float PinReach = 0.0001f;
        const float EdgePadding = 1.5f;
        const float SmallPart = 0.0001f;

        struct CutVertex
        {
            public int A, B;
            public float T;
        }

        internal sealed class SeamPlan
        {
            public List<SingleGradationDecal> Active;
            public List<SingleGradationDecal> Decals;
            public IslandSelectorOR Selector;
            public Vector3 Origin, Right;
            public HashSet<ObjectReference> Targets;
            public List<string> Properties;
            public List<PinIslandSelector> Pins;

            public bool IsRight(SingleGradationDecal d) => Vector3.Dot(d.transform.up, Right) > 0f;
            public bool IsTarget(Material m) => m != null && Targets.Contains(ObjectRegistry.GetReference(m));
        }

        internal sealed class SeamStrands
        {
            public List<StrandIsland> Islands, Cut, Moved;
            public HashSet<Material> BaseMaterials;
            public System.Func<Material, string, bool> IsPainted;
            public System.Func<Material, bool> IsCut;
        }

        internal static SeamPlan Plan(GameObject root, ComputeContext context)
        {
            var active = root.GetComponentsInChildren<SingleGradationDecal>(true)
                .Where(d => (d.name.EndsWith(CutSuffix) || d.name.EndsWith(CutSuffix + HairColorCore.GlowSuffix)) && d.IslandSelector is IslandSelectorOR
                            && HairGlow.ActiveUnder(d.transform, root.transform, context)).ToList();
            if (active.Count == 0) return null;
            var selector = (IslandSelectorOR)active[0].IslandSelector;
            var decals = active.Where(d => d.IslandSelector == selector).ToList();
            var plan = new SeamPlan { Active = active, Decals = decals, Selector = selector, Origin = decals[0].transform.position, Right = decals[0].transform.up };
            if (decals.All(plan.IsRight)) return null;
            plan.Targets = new HashSet<ObjectReference>(decals.SelectMany(d => d.RendererSelector.AutoSelectFilterMaterials).Where(m => m != null).Select(m => ObjectRegistry.GetReference(m)));
            plan.Properties = decals.Select(d => (string)d.TargetPropertyName).Distinct().ToList();
            plan.Pins = new List<PinIslandSelector>();
            StrandPicker.CollectStrandPins(selector.transform, plan.Pins);
            plan.Pins.RemoveAll(p => !HairGlow.ActiveUnder(p.transform, selector.transform, context));
            return plan;
        }

        internal static SeamStrands Strands(SeamPlan plan, List<Renderer> renderers, System.Func<Renderer, Material[]> materialsOf)
        {
            IEnumerable<Material> SlotsOf(StrandIsland i)
            {
                var last = StrandPicker.GetMesh(i.Renderer).subMeshCount - 1;
                return materialsOf(i.Renderer).Where((m, s) => Mathf.Min(s, last) == i.SubMesh);
            }
            var islands = StrandPicker.BuildStrandIslands(renderers, null).Where(i => SlotsOf(i).Any(plan.IsTarget)).ToList();
            var baseMaterials = new HashSet<Material>(renderers.SelectMany(r => materialsOf(r).Take(StrandPicker.GetMesh(r)?.subMeshCount ?? 0)).Where(plan.IsTarget));
            // 重ねて描く枠は、TTT が今まで塗っていた画像を共有するときだけ塗る（影用のマテリアルなどは塗らない）
            bool IsPainted(Material m, string property) => baseMaterials.Contains(m)
                || m.HasProperty(property) && m.GetTexture(property) != null && baseMaterials.Any(b => b.HasProperty(property) && b.GetTexture(property) == m.GetTexture(property));
            var rays = plan.Pins.Select(p => (ray: new Ray(p.transform.position, p.transform.forward), length: p.transform.lossyScale.z * p.IslandSelectorRange)).ToList();
            var cut = islands.Where(i => rays.Any(r => Hits(i, r.ray, r.length))).ToList();

            // 左側の毛は切らない物も移す（同じ側の毛どうしの描く順番を保つため）。右側と画像の同じ場所を使う毛は残す
            bool OnRight(Vector3 p) => Vector3.Dot(p - plan.Origin, plan.Right) >= 0f;
            var rightUvs = new HashSet<Vector2>(islands.SelectMany(i => i.TriUv.Where((x, k) => OnRight(i.TriWorld[k]))));
            var moved = islands.Where(i => !i.TriWorld.Any(OnRight) && !i.TriUv.Any(rightUvs.Contains)).ToList();
            return new SeamStrands
            {
                Islands = islands,
                Cut = cut,
                Moved = moved,
                BaseMaterials = baseMaterials,
                IsPainted = IsPainted,
                IsCut = m => m != null && plan.Properties.Any(x => IsPainted(m, x)),
            };
        }

        internal static HashSet<SingleGradationDecal> Grouped(SeamPlan plan)
            => new HashSet<SingleGradationDecal>(plan.Decals.GroupBy(d => (plan.IsRight(d), (string)d.TargetPropertyName)).Where(g => g.Count() > 1).SelectMany(g => g));

        internal static System.Func<Material, bool> OwnPainted(SeamStrands strands, SingleGradationDecal d)
        {
            var own = new HashSet<ObjectReference>(d.RendererSelector.AutoSelectFilterMaterials.Where(m => m != null).Select(m => ObjectRegistry.GetReference(m)));
            var bases = strands.BaseMaterials.Where(b => own.Contains(ObjectRegistry.GetReference(b))).ToList();
            string p = d.TargetPropertyName;
            return m => m != null && (bases.Contains(m) || !strands.BaseMaterials.Contains(m) && m.HasProperty(p) && m.GetTexture(p) != null && bases.Any(b => b.HasProperty(p) && b.GetTexture(p) == m.GetTexture(p)));
        }

        internal static void Apply(BuildContext context)
        {
            var root = context.AvatarRootObject;
            var plan = Plan(root, ComputeContext.NullContext);
            if (plan == null) return;
            var renderers = root.GetComponentsInChildren<Renderer>(false).Where(r => r.enabled && r.GetComponent<Cloth>() == null && r.sharedMaterials.Any(plan.IsTarget)).ToList();
            var strands = Strands(plan, renderers, r => r.sharedMaterials);
            var cut = strands.Cut;
            if (cut.Count == 0) return;

            var state = context.GetState<HairSeamCutState>();
            var leftOf = new Dictionary<Material, Material>();
            Material LeftOf(Material m)
            {
                if (leftOf.TryGetValue(m, out var left)) return left;
                left = new Material(m) { name = m.name + "_Left" };
                foreach (var source in plan.Properties.Where(m.HasProperty).Select(m.GetTexture).OfType<Texture2D>().Distinct())
                {
                    var copy = state.OriginalOf.FirstOrDefault(x => x.Value == source).Key;
                    if (copy == null) state.OriginalOf[copy = CopyTexture(source)] = source;
                    foreach (var p in m.GetTexturePropertyNames()) if (m.GetTexture(p) == source) left.SetTexture(p, copy);
                }
                context.AssetSaver.SaveAsset(left);
                state.RightOf[ObjectRegistry.GetReference(left)] = ObjectRegistry.GetReference(m);
                return leftOf[m] = left;
            }

            var overlays = cut.Select(i => i.Renderer).Distinct().SelectMany(r => r.sharedMaterials.Skip(StrandPicker.GetMesh(r).subMeshCount)).Where(m => plan.IsTarget(m) && !strands.BaseMaterials.Contains(m)).Distinct().ToList();
            foreach (var d in root.GetComponentsInChildren<SingleGradationDecal>(true))
            {
                var unpainted = new HashSet<ObjectReference>(overlays.Where(m => !strands.IsPainted(m, d.TargetPropertyName)).Select(m => ObjectRegistry.GetReference(m)));
                d.RendererSelector.AutoSelectFilterMaterials.RemoveAll(m => m != null && unpainted.Contains(ObjectRegistry.GetReference(m)));
            }

            var parts = (right: new List<Vector3[]>(), left: new List<Vector3[]>());
            foreach (var g in cut.GroupBy(i => i.Renderer))
            {
                var mats = g.Key.sharedMaterials;
                var mesh = CutMesh(g.Key, mats, g.ToList(), strands.Moved.Where(i => i.Renderer == g.Key), plan.Origin, plan.Right, strands.IsCut, parts.right, parts.left, out var layout);
                context.AssetSaver.SaveAsset(mesh);
                ObjectRegistry.RegisterReplacedObject(StrandPicker.GetMesh(g.Key), mesh);
                SetMesh(g.Key, mesh);
                g.Key.sharedMaterials = layout.Select(x => x.left ? LeftOf(mats[x.slot]) : mats[x.slot]).ToArray();
                state.Renderers.Add(g.Key);
            }
            RewriteDecals(root, plan, strands, parts.right, parts.left, leftOf);
        }

        static void RewriteDecals(GameObject root, SeamPlan plan, SeamStrands strands, List<Vector3[]> rightParts, List<Vector3[]> leftParts, Dictionary<Material, Material> leftOf)
        {
            var selector = plan.Selector;
            var islands = strands.Islands;
            var cut = strands.Cut;
            IslandSelectorOR PinsOf(string suffix, List<Vector3[]> sideParts)
            {
                var pinsOf = new GameObject(selector.name + suffix).AddComponent<IslandSelectorOR>();
                pinsOf.transform.SetParent(selector.transform.parent, false);
                foreach (var part in sideParts) AddPin(pinsOf.transform, part, islands, cut);
                return pinsOf;
            }
            var rightPins = PinsOf("_Right", rightParts);
            var leftPins = PinsOf("_Left", leftParts);
            bool PinHits(StrandIsland i, PinIslandSelector p) => Hits(i, new Ray(p.transform.position, p.transform.forward), p.transform.lossyScale.z * p.IslandSelectorRange);
            var seamPins = rightPins.GetComponentsInChildren<PinIslandSelector>().Concat(leftPins.GetComponentsInChildren<PinIslandSelector>()).ToList();
            foreach (var d in root.GetComponentsInChildren<SingleGradationDecal>(true).Where(d => HairColorCore.IsShadeGlow(d) && d.IslandSelector != null))
            {
                var own = new List<PinIslandSelector>();
                StrandPicker.CollectStrandPins(d.IslandSelector.transform, own);
                own.RemoveAll(p => !HairGlow.ActiveUnder(p.transform, d.IslandSelector.transform, ComputeContext.NullContext));
                var hit = cut.Where(i => own.Any(p => PinHits(i, p))).ToList();
                if (hit.Count == 0) continue;
                var shade = new GameObject(d.IslandSelector.name + "_Seam").AddComponent<IslandSelectorOR>();
                shade.transform.SetParent(selector.transform.parent, false);
                Object.Instantiate(d.IslandSelector.gameObject, shade.transform, true);
                foreach (var p in seamPins.Where(p => hit.Any(i => PinHits(i, p)))) Object.Instantiate(p.gameObject, shade.transform, true);
                d.IslandSelector = shade;
            }

            var grouped = Grouped(plan);
            foreach (var d in plan.Decals)
            {
                d.Padding = Mathf.Max(d.Padding, EdgePadding);
                if (plan.IsRight(d)) d.IslandSelector = rightPins;
                else
                {
                    d.IslandSelector = leftPins;
                    var paints = grouped.Contains(d) ? OwnPainted(strands, d) : m => strands.IsPainted(m, d.TargetPropertyName);
                    d.RendererSelector.AutoSelectFilterMaterials = leftOf.Where(x => paints(x.Key)).Select(x => x.Value).ToList();
                }
                var length = d.transform.lossyScale.y;
                d.transform.position -= d.transform.up * Overlap;
                d.transform.localScale *= (length + Overlap) / length;
            }
            var others = root.GetComponentsInChildren<SingleGradationDecal>(true).Where(d => !plan.Decals.Contains(d)).Select(d => d.RendererSelector)
                .Concat(root.GetComponentsInChildren<SimpleDecal>(true).Select(d => d.RendererSelector));
            foreach (var filter in others.Select(o => o.AutoSelectFilterMaterials))
            {
                var listed = new HashSet<ObjectReference>(filter.Where(m => m != null).Select(m => ObjectRegistry.GetReference(m)));
                filter.AddRange(leftOf.Where(x => listed.Contains(ObjectRegistry.GetReference(x.Key))).Select(x => x.Value));
            }
        }

        static Texture2D CopyTexture(Texture2D source)
        {
            var copy = new Texture2D(1, 1);
            EditorUtility.CopySerialized(source, copy);
            copy.name = source.name + "_Left";
            return copy;
        }

        internal static void SetMesh(Renderer r, Mesh mesh)
        {
            if (!(r is SkinnedMeshRenderer smr)) { r.GetComponent<MeshFilter>().sharedMesh = mesh; return; }
            var bounds = smr.localBounds;
            var weights = Enumerable.Range(0, mesh.blendShapeCount).Select(smr.GetBlendShapeWeight).ToArray();
            smr.sharedMesh = mesh;
            smr.localBounds = bounds;
            for (var i = 0; i < weights.Length; i++) smr.SetBlendShapeWeight(i, weights[i]);
        }

        internal static Mesh CutMesh(Renderer r, Material[] mats, List<StrandIsland> strands, IEnumerable<StrandIsland> moved, Vector3 origin, Vector3 right, System.Func<Material, bool> isTarget, List<Vector3[]> rightParts, List<Vector3[]> leftParts, out List<(int slot, bool left)> layout)
        {
            var src = StrandPicker.GetMesh(r);
            var world = StrandPicker.BakeWorldVertices(r, src);
            var side = world.Select(v => Vector3.Dot(v - origin, right)).ToArray();
            var uvs = src.uv;
            var added = new List<CutVertex>();
            var edges = new Dictionary<(int, int), int>();
            int OnSeam(int a, int b)
            {
                if (a > b) (a, b) = (b, a);
                if (edges.TryGetValue((a, b), out var v)) return v;
                added.Add(new CutVertex { A = a, B = b, T = side[a] / (side[a] - side[b]) });
                return edges[(a, b)] = src.vertexCount + added.Count - 1;
            }

            var slots = new List<(List<int> triangles, int slot, bool left)>();
            var lefts = new List<(List<int> triangles, int slot, bool left)>();
            var pinned = new HashSet<int>();
            for (var s = 0; s < mats.Length; s++)
            {
                // 枠がサブメッシュより多いとき、余りの枠は最後のサブメッシュを重ねて描く（目を透かす髪など）
                var sub = Mathf.Min(s, src.subMeshCount - 1);
                var triangles = src.GetTriangles(sub);
                var strandOf = new Dictionary<(int, int, int), int>();
                if (isTarget(mats[s]))
                    for (var i = 0; i < strands.Count; i++)
                        if (strands[i].SubMesh == sub)
                            for (var k = 0; k < strands[i].TriVertex.Length; k += 3) strandOf[(strands[i].TriVertex[k], strands[i].TriVertex[k + 1], strands[i].TriVertex[k + 2])] = i;
                var whole = new HashSet<(int, int, int)>();
                if (strandOf.Count > 0)
                    foreach (var i in moved.Where(i => i.SubMesh == sub))
                        for (var k = 0; k < i.TriVertex.Length; k += 3) whole.Add((i.TriVertex[k], i.TriVertex[k + 1], i.TriVertex[k + 2]));
                var keep = new List<int>();
                var left = new List<int>();
                var halves = new Dictionary<int, (List<int> right, List<int> left)>();
                for (var k = 0; k < triangles.Length; k += 3)
                {
                    var v = new[] { triangles[k], triangles[k + 1], triangles[k + 2] };
                    if (!strandOf.TryGetValue((v[0], v[1], v[2]), out var strand)) { (whole.Contains((v[0], v[1], v[2])) ? left : keep).AddRange(v); continue; }
                    if (!halves.TryGetValue(strand, out var half)) halves[strand] = half = (new List<int>(), new List<int>());
                    Clip(v, side, true, OnSeam, half.right, keep);
                    Clip(v, side, false, OnSeam, half.left, left);
                }
                if (halves.Count > 0 && pinned.Add(sub))
                    foreach (var half in halves.Values)
                    {
                        SplitByUv(half.right, world, uvs, src.vertexCount, added, rightParts);
                        SplitByUv(half.left, world, uvs, src.vertexCount, added, leftParts);
                    }
                slots.Add((keep, s, false));
                if (left.Count > 0) lefts.Add((left, s, true));
            }
            slots.AddRange(lefts);
            layout = slots.Select(s => (s.slot, s.left)).ToList();
            return Build(src, added, slots.Select(s => s.triangles).ToList());
        }

        static void Clip(int[] v, float[] side, bool right, System.Func<int, int, int> onSeam, List<int> result, List<int> also)
        {
            var poly = new List<int>(4);
            for (var i = 0; i < 3; i++)
            {
                int a = v[i], b = v[(i + 1) % 3];
                if (side[a] >= 0f == right) poly.Add(a);
                if (side[a] >= 0f != side[b] >= 0f) poly.Add(onSeam(a, b));
            }
            for (var i = 1; i + 1 < poly.Count; i++)
            {
                var t = new[] { poly[0], poly[i], poly[i + 1] };
                result.AddRange(t);
                also.AddRange(t);
            }
        }

        static void SplitByUv(List<int> triangles, Vector3[] world, Vector2[] uvs, int sourceCount, List<CutVertex> added, List<Vector3[]> result)
        {
            if (triangles.Count == 0) return;
            T At<T>(T[] x, int i, System.Func<T, T, float, T> lerp) => i < sourceCount ? x[i] : lerp(x[added[i - sourceCount].A], x[added[i - sourceCount].B], added[i - sourceCount].T);
            var parent = new Dictionary<Vector2, Vector2>();
            Vector2 Find(Vector2 x)
            {
                if (!parent.ContainsKey(x)) parent[x] = x;
                while (parent[x] != x) x = parent[x] = parent[parent[x]];
                return x;
            }
            var uv = triangles.Select(i => At(uvs, i, Vector2.Lerp)).ToList();
            for (var k = 0; k < uv.Count; k += 3)
            {
                parent[Find(uv[k])] = Find(uv[k + 1]);
                parent[Find(uv[k + 1])] = Find(uv[k + 2]);
            }
            foreach (var part in Enumerable.Range(0, triangles.Count / 3).GroupBy(k => Find(uv[k * 3])))
                result.Add(part.SelectMany(k => Enumerable.Range(k * 3, 3)).Select(i => At(world, triangles[i], Vector3.Lerp)).ToArray());
        }

        static void AddPin(Transform parent, Vector3[] part, List<StrandIsland> islands, List<StrandIsland> cut)
        {
            var best = int.MaxValue;
            var point = Vector3.zero;
            var normal = Vector3.up;
            var order = Enumerable.Range(0, part.Length / 3).Select(k => (k: k * 3, cross: Vector3.Cross(part[k * 3 + 1] - part[k * 3], part[k * 3 + 2] - part[k * 3])))
                .Where(x => x.cross.sqrMagnitude > 0f).OrderByDescending(x => x.cross.sqrMagnitude).Take(30);
            foreach (var (k, cross) in order)
            {
                var c = (part[k] + part[k + 1] + part[k + 2]) / 3f;
                var n = cross / Mathf.Max(cross.magnitude, 1e-20f);
                var ray = new Ray(c + n * PinReach, -n);
                var hits = islands.Count(i => Hits(i, ray, PinReach * 2f));
                if (hits >= best) continue;
                best = hits;
                point = c;
                normal = n;
                if (hits <= 1) break;
            }
            if (best == int.MaxValue) return;
            var area = Enumerable.Range(0, part.Length / 3).Sum(k => Vector3.Cross(part[k * 3 + 1] - part[k * 3], part[k * 3 + 2] - part[k * 3]).magnitude) / 2f;
            // 切らない毛に重なる小さな切れ端には目印を付けない（その毛まで選ばれて二重塗りになるため）
            if (area < SmallPart && islands.Except(cut).Any(i => Hits(i, new Ray(point + normal * PinReach, -normal), PinReach * 2f))) return;
            var pin = new GameObject("Seam").AddComponent<PinIslandSelector>();
            pin.transform.SetParent(parent, false);
            pin.transform.SetPositionAndRotation(point + normal * PinReach, Quaternion.LookRotation(-normal));
            pin.IslandSelectorRange = PinReach * 2f / pin.transform.lossyScale.z;
        }

        static bool Hits(StrandIsland island, Ray ray, float length)
        {
            var b = island.Bounds;
            b.Expand(length * 2f);
            if (!b.Contains(ray.origin)) return false;
            var t = island.TriWorld;
            for (var k = 0; k + 2 < t.Length; k += 3)
                if (StrandPicker.RayTriangle(ray, t[k], t[k + 1], t[k + 2], out var d) && d <= length) return true;
            return false;
        }

        static Mesh Build(Mesh src, List<CutVertex> added, List<List<int>> triangles)
        {
            var count = src.vertexCount;
            T[] Extend<T>(T[] x, System.Func<T, T, float, T> lerp) => x.Length == 0 ? x : x.Concat(added.Select(e => lerp(x[e.A], x[e.B], e.T))).ToArray();
            var dst = new Mesh { name = src.name + "_Seam", indexFormat = count + added.Count > 65535 ? IndexFormat.UInt32 : src.indexFormat };
            dst.vertices = Extend(src.vertices, Vector3.Lerp);
            dst.normals = Extend(src.normals, (a, b, t) => Vector3.Lerp(a, b, t).normalized);
            dst.tangents = Extend(src.tangents, (a, b, t) => { var n = Vector3.Lerp(a, b, t).normalized; return new Vector4(n.x, n.y, n.z, a.w); });
            dst.colors = Extend(src.colors, Color.Lerp);
            for (var c = 0; c < 8; c++)
            {
                var attribute = VertexAttribute.TexCoord0 + c;
                if (!src.HasVertexAttribute(attribute)) continue;
                var uv = new List<Vector4>();
                src.GetUVs(c, uv);
                var all = Extend(uv.ToArray(), Vector4.Lerp);
                var size = src.GetVertexAttributeDimension(attribute);
                if (size <= 2) dst.SetUVs(c, all.Select(v => (Vector2)v).ToArray());
                else if (size == 3) dst.SetUVs(c, all.Select(v => (Vector3)v).ToArray());
                else dst.SetUVs(c, all);
            }
            var per = src.GetBonesPerVertex().ToArray();
            if (per.Length > 0)
            {
                var weights = src.GetAllBoneWeights().ToArray();
                var start = new int[count];
                for (var i = 1; i < count; i++) start[i] = start[i - 1] + per[i - 1];
                var newPer = per.ToList();
                var newWeights = weights.ToList();
                foreach (var e in added)
                {
                    var merged = Enumerable.Range(start[e.A], per[e.A]).Select(i => (weights[i].boneIndex, w: weights[i].weight * (1f - e.T)))
                        .Concat(Enumerable.Range(start[e.B], per[e.B]).Select(i => (weights[i].boneIndex, w: weights[i].weight * e.T)))
                        .GroupBy(x => x.boneIndex).Select(g => (bone: g.Key, w: g.Sum(x => x.w))).OrderByDescending(x => x.w).Take(4).Where(x => x.w > 0f).ToList();
                    var sum = merged.Sum(x => x.w);
                    newPer.Add((byte)merged.Count);
                    newWeights.AddRange(merged.Select(x => new BoneWeight1 { boneIndex = x.bone, weight = x.w / sum }));
                }
                using (var p = new NativeArray<byte>(newPer.ToArray(), Allocator.Temp))
                using (var w = new NativeArray<BoneWeight1>(newWeights.ToArray(), Allocator.Temp)) dst.SetBoneWeights(p, w);
                dst.bindposes = src.bindposes;
            }
            for (var b = 0; b < src.blendShapeCount; b++)
                for (var f = 0; f < src.GetBlendShapeFrameCount(b); f++)
                {
                    Vector3[] v = new Vector3[count], n = new Vector3[count], t = new Vector3[count];
                    src.GetBlendShapeFrameVertices(b, f, v, n, t);
                    dst.AddBlendShapeFrame(src.GetBlendShapeName(b), src.GetBlendShapeFrameWeight(b, f), Extend(v, Vector3.Lerp), Extend(n, Vector3.Lerp), Extend(t, Vector3.Lerp));
                }
            dst.subMeshCount = triangles.Count;
            for (var s = 0; s < triangles.Count; s++) dst.SetTriangles(triangles[s], s, false);
            dst.bounds = src.bounds;
            return dst;
        }
    }

    public static partial class HairSeamCut
    {
        internal static SeamPlan PreviewPlan(GameObject root, ComputeContext context, bool observeColors)
        {
            foreach (var d in context.GetComponentsInChildren<SingleGradationDecal>(root, true))
            {
                if (!d.name.EndsWith(CutSuffix) && !d.name.EndsWith(CutSuffix + HairColorCore.GlowSuffix)) continue;
                context.Observe(d, x => (x.IslandSelector, x.BlendTypeKey, x.Alpha, x.GradientClamp, (string)x.TargetPropertyName));
                context.Observe(d, x => x.RendererSelector.AutoSelectFilterMaterials.ToArray(), (a, b) => a.SequenceEqual(b));
                context.ObserveTransformPosition(d.transform);
            }
            var plan = Plan(root, context);
            if (plan == null) return null;
            context.GetComponentsInChildren<PinIslandSelector>(plan.Selector.gameObject, true);
            foreach (var p in plan.Pins)
            {
                context.ObserveTransformPosition(p.transform);
                context.Observe(p, x => x.IslandSelectorRange);
            }
            if (plan.Active.Any(d => d.IslandSelector != plan.Selector) || !plan.Decals.Any(plan.IsRight)) return null;
            foreach (var d in plan.Decals)
            {
                if (observeColors) context.Observe(d, x => HairColorCore.GetDecalGradientRaw(x), HairColorCore.SameKeys);
                var clear = context.Observe(d, x => HairColorCore.GetDecalGradientRaw(x).alphaKeys.Any(a => a.alpha < 1f));
                if (d.name.EndsWith(HairColorCore.GlowSuffix) || HairColorCore.SeamBlendMode(d.BlendTypeKey) < 0 || d.Alpha < 1f || !d.GradientClamp || clear) return null;
            }
            if (plan.Decals.Any(d => d.BlendTypeKey != BlendKeys.Normal) && plan.Decals.GroupBy(d => (plan.IsRight(d), (string)d.TargetPropertyName))
                    .Any(g => g.SelectMany(d => d.RendererSelector.AutoSelectFilterMaterials.Where(m => m != null).Select(m => ObjectRegistry.GetReference(m)).Distinct()).GroupBy(r => r).Any(r => r.Count() > 1))) return null;
            return plan;
        }

        internal static List<Renderer> PreviewRenderers(GameObject root, SeamPlan plan, ComputeContext context)
            => context.GetComponentsInChildren<Renderer>(root, true)
                .Where(r => (r is SkinnedMeshRenderer || r is MeshRenderer) && r.GetComponent<Cloth>() == null
                            && context.ActiveInHierarchy(r.gameObject) && context.Observe(r, x => x.enabled)
                            && context.Observe(r, x => x.sharedMaterials, (a, b) => a.SequenceEqual(b)).Any(plan.IsTarget))
                .ToList();

        internal static void Preview(HairSeamCutPreviewNode node, GameObject root, SeamPlan plan, List<(Renderer original, Renderer proxy)> pairs, ComputeContext context)
        {
            var originalOf = pairs.ToDictionary(p => p.proxy, p => p.original);
            foreach (var (original, _) in pairs)
                if (original is SkinnedMeshRenderer smr)
                    context.Observe(smr, x => x.sharedMesh != null ? Enumerable.Range(0, x.sharedMesh.blendShapeCount).Select(x.GetBlendShapeWeight).ToArray() : new float[0], (a, b) => a.SequenceEqual(b));
            foreach (var m in pairs.SelectMany(p => p.original.sharedMaterials).Where(m => m != null).Distinct())
                foreach (var p in plan.Properties)
                    context.Observe(m, x => x.HasProperty(p) ? x.GetTexture(p) : null);
            var proxies = pairs.Select(p => p.proxy).Where(p => StrandPicker.GetMesh(p) != null).ToList();
            node.Meshes = HairSeamMeshes.Get(MeshKey(root, plan, pairs), () => Strands(plan, proxies, p => originalOf[p].sharedMaterials), (strands, meshes) =>
            {
                if (strands.Cut.Count == 0) return;
                foreach (var g in strands.Cut.GroupBy(i => i.Renderer))
                {
                    var original = originalOf[g.Key];
                    var mesh = CutMesh(g.Key, original.sharedMaterials, g.ToList(), strands.Moved.Where(i => i.Renderer == g.Key), plan.Origin, plan.Right, strands.IsCut, new List<Vector3[]>(), new List<Vector3[]>(), out var layout);
                    mesh.hideFlags = HideFlags.HideAndDontSave;
                    meshes[original] = (mesh, layout);
                }
            });
            var strands = node.Meshes.Strands;
            if (strands.Cut.Count == 0 || PaintedOver(root, plan, strands, context)) return;

            IEnumerable<Material> SlotsOf(StrandIsland i)
            {
                var last = StrandPicker.GetMesh(i.Renderer).subMeshCount - 1;
                return originalOf[i.Renderer].sharedMaterials.Where((m, s) => Mathf.Min(s, last) == i.SubMesh);
            }
            bool Shows(StrandIsland i, Texture source, string property)
            {
                var last = StrandPicker.GetMesh(i.Renderer).subMeshCount - 1;
                return i.Renderer.sharedMaterials.Where((m, s) => Mathf.Min(s, last) == i.SubMesh).Any(m => m != null && m.HasProperty(property) && m.GetTexture(property) == source);
            }
            Texture BaseOf(StrandIsland i, string property)
            {
                var last = StrandPicker.GetMesh(i.Renderer).subMeshCount - 1;
                return originalOf[i.Renderer].sharedMaterials.Where((m, s) => Mathf.Min(s, last) == i.SubMesh && m != null && m.HasProperty(property)).Select(m => m.GetTexture(property)).FirstOrDefault(t => t != null);
            }
            var maps = new Dictionary<(Texture, string, bool), RenderTexture>();
            RenderTexture SideMap(Texture source, string property, bool left)
            {
                if (maps.TryGetValue((source, property, left), out var rt)) return rt;
                rt = new RenderTexture(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                {
                    name = source.name + (left ? "_Left" : "_Right"),
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = source.wrapMode,
                    filterMode = source.filterMode,
                    anisoLevel = source.anisoLevel,
                };
                rt.Create();
                HairColorCore.CopyLinear(source, rt);
                var sign = left ? -1f : 1f;
                System.Func<Vector3, float> side = w => sign * Vector3.Dot(w - plan.Origin, plan.Right);
                var all = strands.Cut.Where(i => Shows(i, source, property)).ToList();
                var grouped = Grouped(plan);
                foreach (var d in plan.Decals.Where(d => plan.IsRight(d) != left && (string)d.TargetPropertyName == property))
                {
                    var paints = grouped.Contains(d) ? OwnPainted(strands, d) : null;
                    var islands = paints == null ? all : all.Where(i => SlotsOf(i).Any(paints)).ToList();
                    var mode = HairColorCore.SeamBlendMode(d.BlendTypeKey);
                    var grad = HairColorCore.GetDecalGradientRaw(d);
                    if (mode == 0) HairColorCore.PaintSeamSide(rt, grad, YOf(d), islands, side, null, 0);
                    else
                        foreach (var g in islands.GroupBy(i => BaseOf(i, property)).Where(g => g.Key != null))
                            HairColorCore.PaintSeamSide(rt, grad, YOf(d), g.ToList(), side, g.Key, mode);
                }
                node.Maps.Add(rt);
                return maps[(source, property, left)] = rt;
            }
            var copies = new Dictionary<(Material, bool), Material>();
            Material SideMaterial(Material m, Material source, bool left)
            {
                if (copies.TryGetValue((m, left), out var copy)) return copy;
                copy = new Material(m) { name = m.name + (left ? "_Left" : ""), hideFlags = HideFlags.HideAndDontSave };
                foreach (var p in plan.Properties)
                    if (copy.HasProperty(p) && copy.GetTexture(p) is Texture t && t != null) copy.SetTexture(p, SideMap(t, p, left));
                ObjectRegistry.RegisterReplacedObject(m, copy);
                node.Materials.Add(copy);
                HairSeamCutPreviewNode.SourceOf[copy] = source;
                return copies[(m, left)] = copy;
            }
            foreach (var (original, proxy) in pairs)
            {
                if (!node.Meshes.Meshes.TryGetValue(original, out var cut)) continue;
                var om = original.sharedMaterials;
                var pm = proxy.sharedMaterials;
                node.ByOriginal[original] = (cut.mesh, cut.layout.Select(x => pm[x.slot] != null && strands.IsCut(om[x.slot]) ? SideMaterial(pm[x.slot], om[x.slot], x.left) : pm[x.slot]).ToArray());
            }
        }

        static System.Func<Vector3, float> YOf(SingleGradationDecal d)
        {
            var toLocal = d.transform.worldToLocalMatrix;
            var length = d.transform.lossyScale.y;
            return w => (toLocal.MultiplyPoint3x4(w).y * length + Overlap) / (length + Overlap);
        }

        static bool PaintedOver(GameObject root, SeamPlan plan, SeamStrands strands, ComputeContext context)
        {
            if (context.GetComponentsInChildren<SimpleDecal>(root, true).Any(d => context.ActiveInHierarchy(d.gameObject))) return true;
            var all = context.GetComponentsInChildren<SingleGradationDecal>(root, true);
            var first = plan.Decals.Any(d => d.BlendTypeKey != BlendKeys.Normal) ? -1 : plan.Decals.Min(d => System.Array.IndexOf(all, d));
            for (var k = first + 1; k < all.Length; k++)
            {
                var d = all[k];
                if (plan.Decals.Contains(d) || !context.ActiveInHierarchy(d.gameObject)) continue;
                var (selector, property, alpha, mode, filtered) = context.Observe(d, x => (x.IslandSelector, (string)x.TargetPropertyName, x.Alpha, x.RendererSelector.Mode, x.RendererSelector.UseMaterialFilteringForAutoSelect));
                if (!plan.Properties.Contains(property) || alpha <= 0f) continue;
                if (mode == RendererSelectMode.Auto && filtered
                    && !context.Observe(d, x => x.RendererSelector.AutoSelectFilterMaterials.ToArray(), (a, b) => a.SequenceEqual(b)).Any(plan.IsTarget)) continue;
                if (selector == null) return true;
                var pins = new List<PinIslandSelector>();
                StrandPicker.CollectStrandPins(selector.transform, pins);
                context.GetComponentsInChildren<PinIslandSelector>(selector.gameObject, true);
                pins.RemoveAll(p => !HairGlow.ActiveUnder(p.transform, selector.transform, context));
                foreach (var p in pins)
                {
                    context.ObserveTransformPosition(p.transform);
                    context.Observe(p, x => x.IslandSelectorRange);
                }
                if (pins.Count == 0)
                {
                    if (selector is IslandSelectorOR) continue;
                    return true;
                }
                if (strands.Cut.Any(i => pins.Any(p => Hits(i, new Ray(p.transform.position, p.transform.forward), p.transform.lossyScale.z * p.IslandSelectorRange)))) return true;
            }
            return false;
        }

        static string MeshKey(GameObject root, SeamPlan plan, List<(Renderer original, Renderer proxy)> pairs)
        {
            var toRoot = root.transform.worldToLocalMatrix;
            var sb = new System.Text.StringBuilder();
            sb.Append(root.GetInstanceID()).Append('|').Append(toRoot.MultiplyPoint3x4(plan.Origin).ToString("F5")).Append(toRoot.MultiplyVector(plan.Right).ToString("F5"));
            sb.Append('|').Append(string.Join(",", plan.Properties));
            foreach (var m in plan.Decals.SelectMany(d => d.RendererSelector.AutoSelectFilterMaterials)) sb.Append(',').Append(m != null ? m.GetInstanceID() : 0);
            foreach (var p in plan.Pins) sb.Append('|').Append(p.GetInstanceID()).Append(':').Append(toRoot * p.transform.localToWorldMatrix).Append(':').Append(p.IslandSelectorRange);
            foreach (var (original, proxy) in pairs)
            {
                sb.Append('|').Append(original.GetInstanceID()).Append(':').Append(proxy.GetInstanceID()).Append(':').Append(StrandPicker.GetMesh(proxy)?.GetInstanceID()).Append(':').Append(toRoot * original.transform.localToWorldMatrix);
                foreach (var m in original.sharedMaterials)
                {
                    sb.Append(',').Append(m != null ? m.GetInstanceID() : 0);
                    foreach (var p in plan.Properties) sb.Append('/').Append(m != null && m.HasProperty(p) && m.GetTexture(p) != null ? m.GetTexture(p).GetInstanceID() : 0);
                }
                if (proxy is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                    for (var i = 0; i < smr.sharedMesh.blendShapeCount; i++) sb.Append(';').Append(smr.GetBlendShapeWeight(i));
            }
            return sb.ToString();
        }
    }

    public static partial class HairColorCore
    {
        static readonly string[] SeamBlendKeys = { BlendKeys.Normal, BlendKeys.HardLight, BlendKeys.LinearLight, BlendKeys.Overlay, BlendKeys.Screen, BlendKeys.SoftLight, BlendKeys.Color, BlendKeys.Hue, BlendKeys.Mul, BlendKeys.PinLight };
        static Material s_seamBlendMat;
        static Material SeamBlendMaterial => s_seamBlendMat != null ? s_seamBlendMat : s_seamBlendMat = new Material(Shader.Find("Hidden/AtelierCloveria/HairSeamBlend")) { hideFlags = HideFlags.HideAndDontSave };

        internal static int SeamBlendMode(string key) => System.Array.IndexOf(SeamBlendKeys, key);

        internal static void CopyLinear(Texture source, RenderTexture rt)
        {
            var prevSrgb = GL.sRGBWrite;
            GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear;
            Graphics.Blit(source, rt);
            GL.sRGBWrite = prevSrgb;
        }

        internal static void PaintSeamSide(RenderTexture rt, Gradient grad, System.Func<Vector3, float> y, List<StrandIsland> islands, System.Func<Vector3, float> side, Texture baseMap, int mode)
        {
            if (s_glowPaintMat == null) s_glowPaintMat = GlowPaintMaterial(BlendMode.Zero, CompareFunction.Always);
            var linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            var mat = baseMap == null ? s_glowPaintMat : SeamBlendMaterial;
            if (baseMap != null)
            {
                mat.SetTexture("_BaseTex", baseMap);
                mat.SetInt("_Mode", mode);
                mat.SetInt("_BaseSRGB", baseMap.isDataSRGB ? 1 : 0);
            }
            var uvs = new List<Vector2>();
            var colors = new List<Color>();
            foreach (var isl in islands)
                for (var i = 0; i + 2 < isl.TriUv.Length; i += 3)
                {
                    var tile = HairUvWrap.TileOf(isl.TriUv, i);
                    var poly = new List<(Vector2 uv, Vector3 w)>(6);
                    for (var k = 0; k < 3; k++) poly.Add((isl.TriUv[i + k] - tile, isl.TriWorld[i + k]));
                    poly = ClipWorld(ClipWorld(ClipWorld(poly, side), y), w => 1f - y(w));
                    for (var k = 1; k + 1 < poly.Count; k++)
                        foreach (var v in new[] { poly[0], poly[k], poly[k + 1] })
                        {
                            var c = grad.Evaluate(Mathf.Clamp01(y(v.w)));
                            colors.Add(linear && baseMap == null ? c.linear : c);
                            uvs.Add(v.uv);
                        }
                }
            var prev = RenderTexture.active;
            var prevSrgb = GL.sRGBWrite;
            GL.sRGBWrite = linear;
            RenderTexture.active = rt;
            GL.PushMatrix();
            GL.LoadOrtho();
            mat.SetPass(0);
            foreach (var shift in GlowEdgeShifts(rt.width, rt.height).Reverse())
            {
                GL.Begin(GL.TRIANGLES);
                for (var i = 0; i < uvs.Count; i++)
                {
                    GL.Color(colors[i]);
                    GL.MultiTexCoord2(0, uvs[i].x, uvs[i].y);
                    GL.Vertex3(uvs[i].x + shift.x, uvs[i].y + shift.y, 0f);
                }
                GL.End();
            }
            GL.PopMatrix();
            RenderTexture.active = prev;
            GL.sRGBWrite = prevSrgb;
        }

        static List<(Vector2 uv, Vector3 w)> ClipWorld(List<(Vector2 uv, Vector3 w)> poly, System.Func<Vector3, float> keep)
        {
            var result = new List<(Vector2 uv, Vector3 w)>(poly.Count + 1);
            for (var i = 0; i < poly.Count; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % poly.Count];
                float da = keep(a.w), db = keep(b.w);
                if (da >= 0f) result.Add(a);
                if ((da >= 0f) != (db >= 0f))
                {
                    var t = da / (da - db);
                    result.Add((Vector2.Lerp(a.uv, b.uv, t), Vector3.Lerp(a.w, b.w, t)));
                }
            }
            return result;
        }
    }

    sealed class HairSeamMeshes : System.IDisposable
    {
        sealed class Entry
        {
            public string Key;
            public HairSeamCut.SeamStrands Strands;
            public readonly Dictionary<Renderer, (Mesh mesh, List<(int slot, bool left)> layout)> Meshes = new Dictionary<Renderer, (Mesh mesh, List<(int slot, bool left)> layout)>();
            public int Refs;
        }

        static readonly Dictionary<string, Entry> s_entries = new Dictionary<string, Entry>();

        readonly Entry _entry;

        HairSeamMeshes(Entry entry) => _entry = entry;

        public Dictionary<Renderer, (Mesh mesh, List<(int slot, bool left)> layout)> Meshes => _entry.Meshes;
        public HairSeamCut.SeamStrands Strands => _entry.Strands;

        public static HairSeamMeshes Get(string key, System.Func<HairSeamCut.SeamStrands> strands, System.Action<HairSeamCut.SeamStrands, Dictionary<Renderer, (Mesh mesh, List<(int slot, bool left)> layout)>> build)
        {
            if (!s_entries.TryGetValue(key, out var entry))
            {
                entry = new Entry { Key = key, Strands = strands() };
                build(entry.Strands, entry.Meshes);
                s_entries[key] = entry;
            }
            entry.Refs++;
            return new HairSeamMeshes(entry);
        }

        public void Dispose()
        {
            if (--_entry.Refs > 0) return;
            foreach (var m in _entry.Meshes.Values) Object.DestroyImmediate(m.mesh);
            _entry.Meshes.Clear();
            s_entries.Remove(_entry.Key);
        }
    }

    sealed class HairSeamCutPreviewFilter : IRenderFilter
    {
        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var node = new HairSeamCutPreviewNode();
            var root = context.GetAvatarRoot(group.Renderers[0].gameObject);
            var plan = root != null ? HairSeamCut.PreviewPlan(root, context, true) : null;
            if (plan != null) HairSeamCut.Preview(node, root, plan, proxyPairs.ToList(), context);
            return Task.FromResult<IRenderFilterNode>(node);
        }

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            foreach (var root in context.GetAvatarRoots())
            {
                var plan = HairSeamCut.PreviewPlan(root, context, false);
                if (plan == null) continue;
                var renderers = HairSeamCut.PreviewRenderers(root, plan, context);
                if (renderers.Count > 0) groups.Add(RenderGroup.For(renderers));
            }
            return groups.ToImmutable();
        }
    }

    sealed class HairSeamCutPreviewNode : IRenderFilterNode
    {
        public readonly Dictionary<Renderer, (Mesh mesh, Material[] materials)> ByOriginal = new Dictionary<Renderer, (Mesh mesh, Material[] materials)>();
        public readonly List<Material> Materials = new List<Material>();
        public readonly List<RenderTexture> Maps = new List<RenderTexture>();
        public HairSeamMeshes Meshes;
        internal static readonly Dictionary<Material, Material> SourceOf = new Dictionary<Material, Material>();
        static readonly HashSet<HairSeamCutPreviewNode> s_live = new HashSet<HairSeamCutPreviewNode>();

        public HairSeamCutPreviewNode() => s_live.Add(this);

        [InitializeOnLoadMethod]
        static void DisposeBeforeReload() => AssemblyReloadEvents.beforeAssemblyReload += () => { foreach (var n in s_live.ToList()) n.Dispose(); };

        public RenderAspects WhatChanged => RenderAspects.Mesh | RenderAspects.Material | RenderAspects.Texture;

        public void OnFrame(Renderer original, Renderer proxy)
        {
            if (!ByOriginal.TryGetValue(original, out var x)) return;
            if (StrandPicker.GetMesh(proxy) != x.mesh) HairSeamCut.SetMesh(proxy, x.mesh);
            proxy.sharedMaterials = x.materials;
        }

        public void Dispose()
        {
            s_live.Remove(this);
            Meshes?.Dispose();
            Meshes = null;
            foreach (var m in Materials) { SourceOf.Remove(m); Object.DestroyImmediate(m); }
            Materials.Clear();
            foreach (var map in Maps) { map.Release(); Object.DestroyImmediate(map); }
            Maps.Clear();
        }
    }
}
#endif
#endif
