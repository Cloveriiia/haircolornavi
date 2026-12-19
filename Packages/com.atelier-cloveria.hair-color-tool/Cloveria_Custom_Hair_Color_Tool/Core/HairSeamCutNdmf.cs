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
    using System.Linq;
    using nadena.dev.ndmf;
    using nadena.dev.ndmf.preview;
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

        internal static void Apply(BuildContext context)
        {
            var root = context.AvatarRootObject;
            var active = root.GetComponentsInChildren<SingleGradationDecal>(true)
                .Where(d => (d.name.EndsWith(CutSuffix) || d.name.EndsWith(CutSuffix + HairColorCore.GlowSuffix)) && d.IslandSelector is IslandSelectorOR
                            && HairGlow.ActiveUnder(d.transform, root.transform, ComputeContext.NullContext)).ToList();
            if (active.Count == 0) return;
            var selector = active[0].IslandSelector;
            var decals = active.Where(d => d.IslandSelector == selector).ToList();
            var origin = decals[0].transform.position;
            var right = decals[0].transform.up;
            bool IsRight(SingleGradationDecal d) => Vector3.Dot(d.transform.up, right) > 0f;
            if (decals.All(IsRight)) return;

            var targets = new HashSet<ObjectReference>(decals.SelectMany(d => d.RendererSelector.AutoSelectFilterMaterials).Where(m => m != null).Select(m => ObjectRegistry.GetReference(m)));
            bool IsTarget(Material m) => m != null && targets.Contains(ObjectRegistry.GetReference(m));
            IEnumerable<Material> SlotsOf(StrandIsland i)
            {
                var last = StrandPicker.GetMesh(i.Renderer).subMeshCount - 1;
                return i.Renderer.sharedMaterials.Where((m, s) => Mathf.Min(s, last) == i.SubMesh);
            }
            var renderers = root.GetComponentsInChildren<Renderer>(false).Where(r => r.enabled && r.GetComponent<Cloth>() == null && r.sharedMaterials.Any(IsTarget)).ToList();
            var islands = StrandPicker.BuildStrandIslands(renderers, null).Where(i => SlotsOf(i).Any(IsTarget)).ToList();
            var properties = decals.Select(d => (string)d.TargetPropertyName).Distinct().ToList();
            var baseMaterials = new HashSet<Material>(renderers.SelectMany(r => r.sharedMaterials.Take(StrandPicker.GetMesh(r)?.subMeshCount ?? 0)).Where(IsTarget));
            // 重ねて描く枠は、TTT が今まで塗っていた画像を共有するときだけ塗る（影用のマテリアルなどは塗らない）
            bool IsPainted(Material m, string property) => baseMaterials.Contains(m)
                || m.HasProperty(property) && m.GetTexture(property) != null && baseMaterials.Any(b => b.HasProperty(property) && b.GetTexture(property) == m.GetTexture(property));
            bool IsCut(Material m) => m != null && properties.Any(x => IsPainted(m, x));
            var pins = new List<PinIslandSelector>();
            StrandPicker.CollectStrandPins(selector.transform, pins);
            pins.RemoveAll(p => !HairGlow.ActiveUnder(p.transform, selector.transform, ComputeContext.NullContext));
            var rays = pins.Select(p => (ray: new Ray(p.transform.position, p.transform.forward), length: p.transform.lossyScale.z * p.IslandSelectorRange)).ToList();
            var cut = islands.Where(i => rays.Any(r => Hits(i, r.ray, r.length))).ToList();
            if (cut.Count == 0) return;

            // 左側の毛は切らない物も移す（同じ側の毛どうしの描く順番を保つため）。右側と画像の同じ場所を使う毛は残す
            bool OnRight(Vector3 p) => Vector3.Dot(p - origin, right) >= 0f;
            var rightUvs = new HashSet<Vector2>(islands.SelectMany(i => i.TriUv.Where((x, k) => OnRight(i.TriWorld[k]))));
            var moved = islands.Where(i => !i.TriWorld.Any(OnRight) && !i.TriUv.Any(rightUvs.Contains)).ToList();

            var state = context.GetState<HairSeamCutState>();
            var leftOf = new Dictionary<Material, Material>();
            Material LeftOf(Material m)
            {
                if (leftOf.TryGetValue(m, out var left)) return left;
                left = new Material(m) { name = m.name + "_Left" };
                foreach (var source in properties.Where(m.HasProperty).Select(m.GetTexture).OfType<Texture2D>().Distinct())
                {
                    var copy = state.OriginalOf.FirstOrDefault(x => x.Value == source).Key;
                    if (copy == null) state.OriginalOf[copy = CopyTexture(source)] = source;
                    foreach (var p in m.GetTexturePropertyNames()) if (m.GetTexture(p) == source) left.SetTexture(p, copy);
                }
                context.AssetSaver.SaveAsset(left);
                return leftOf[m] = left;
            }

            var overlays = cut.Select(i => i.Renderer).Distinct().SelectMany(r => r.sharedMaterials.Skip(StrandPicker.GetMesh(r).subMeshCount)).Where(m => IsTarget(m) && !baseMaterials.Contains(m)).Distinct().ToList();
            foreach (var d in root.GetComponentsInChildren<SingleGradationDecal>(true))
            {
                var unpainted = new HashSet<ObjectReference>(overlays.Where(m => !IsPainted(m, d.TargetPropertyName)).Select(m => ObjectRegistry.GetReference(m)));
                d.RendererSelector.AutoSelectFilterMaterials.RemoveAll(m => m != null && unpainted.Contains(ObjectRegistry.GetReference(m)));
            }

            var parts = (right: new List<Vector3[]>(), left: new List<Vector3[]>());
            foreach (var g in cut.GroupBy(i => i.Renderer))
            {
                var mesh = CutMesh(g.Key, g.ToList(), moved.Where(i => i.Renderer == g.Key), origin, right, IsCut, LeftOf, parts.right, parts.left, out var materials);
                context.AssetSaver.SaveAsset(mesh);
                ObjectRegistry.RegisterReplacedObject(StrandPicker.GetMesh(g.Key), mesh);
                SetMesh(g.Key, mesh);
                g.Key.sharedMaterials = materials;
                state.Renderers.Add(g.Key);
            }

            IslandSelectorOR PinsOf(string suffix, List<Vector3[]> sideParts)
            {
                var pinsOf = new GameObject(selector.name + suffix).AddComponent<IslandSelectorOR>();
                pinsOf.transform.SetParent(selector.transform.parent, false);
                foreach (var part in sideParts) AddPin(pinsOf.transform, part, islands, cut);
                return pinsOf;
            }
            var rightPins = PinsOf("_Right", parts.right);
            var leftPins = PinsOf("_Left", parts.left);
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

            foreach (var d in decals)
            {
                d.Padding = Mathf.Max(d.Padding, EdgePadding);
                if (IsRight(d)) d.IslandSelector = rightPins;
                else
                {
                    d.IslandSelector = leftPins;
                    d.RendererSelector.AutoSelectFilterMaterials = leftOf.Where(x => IsPainted(x.Key, d.TargetPropertyName)).Select(x => x.Value).ToList();
                }
                var length = d.transform.lossyScale.y;
                d.transform.position -= d.transform.up * Overlap;
                d.transform.localScale *= (length + Overlap) / length;
            }
            var others = root.GetComponentsInChildren<SingleGradationDecal>(true).Where(d => !decals.Contains(d)).Select(d => d.RendererSelector)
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

        static Mesh CutMesh(Renderer r, List<StrandIsland> strands, IEnumerable<StrandIsland> moved, Vector3 origin, Vector3 right, System.Func<Material, bool> isTarget, System.Func<Material, Material> leftOf, List<Vector3[]> rightParts, List<Vector3[]> leftParts, out Material[] materials)
        {
            var src = StrandPicker.GetMesh(r);
            var mats = r.sharedMaterials;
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

            var slots = new List<(List<int> triangles, Material material)>();
            var lefts = new List<(List<int> triangles, Material material)>();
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
                slots.Add((keep, mats[s]));
                if (left.Count > 0) lefts.Add((left, leftOf(mats[s])));
            }
            slots.AddRange(lefts);
            materials = slots.Select(s => s.material).ToArray();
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
}
#endif
#endif
