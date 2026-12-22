#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT && AC_CHCT_NDMF_PRESENT
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using nadena.dev.ndmf;
using nadena.dev.ndmf.preview;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace AtelierCloveria.CustomHairColorTool
{
    sealed class HairFlowState
    {
        public readonly List<HairFlowPlan> Plans = new List<HairFlowPlan>();
    }

    sealed class HairFlowPlan
    {
        public HashSet<ObjectReference> Targets;
        public HairFlowLook Look;
    }

    struct HairFlowLook
    {
        public string Prefix;
        public Texture Mask;
        public float Scroll;
        public Vector2 Tiles;
    }

    sealed class HairFlowUvPass : Pass<HairFlowUvPass>
    {
        public override string DisplayName => "光を体の上から下へ流す";

        protected override void Execute(BuildContext context)
        {
            var root = context.AvatarRootObject;
            if (root.GetComponentsInChildren<Renderer>(true).Any(r => r.name.Contains(HairFlowUv.BakeMarker))) return;
            var all = root.GetComponentsInChildren<Renderer>(true).Where(r => (r is SkinnedMeshRenderer || r is MeshRenderer) && HairFlowUv.MeshOf(r) != null).ToList();
            var claimed = new HashSet<Material>();
            foreach (var plan in context.GetState<HairFlowState>().Plans)
            {
                var before = new HashSet<Material>(claimed);
                bool Hit(Material m) => m != null && !before.Contains(m) && plan.Targets.Contains(ObjectRegistry.GetReference(m));
                var mats = all.SelectMany(r => r.sharedMaterials).Where(Hit).Distinct().ToList();
                claimed.UnionWith(mats);
                if (mats.Count == 0) continue;
                if (!mats.All(m => HairFlowUv.CanSwap(m, plan.Look.Prefix))) { Fallback(); continue; }
                Flow(context, all, Hit, mats.ToDictionary(m => m, m => plan.Look), false);
            }
            var baked = new Dictionary<Material, HairFlowLook>();
            foreach (var m in all.SelectMany(r => r.sharedMaterials).Where(m => m != null && !claimed.Contains(m)).Distinct())
            {
                var look = HairFlowUv.BakedLook(m);
                if (look.HasValue) baked[m] = look.Value;
            }
            if (baked.Count > 0) Flow(context, all, m => m != null && baked.ContainsKey(m), baked, true);
        }

        static void Fallback() => Debug.Log("[" + ToolInfo.ToolName + "] 光を体に沿って流せないため（空いている UV が無い・対応していないマテリアル）、今までの流し方にしました");

        static void Flow(BuildContext context, List<Renderer> all, System.Func<Material, bool> hit, Dictionary<Material, HairFlowLook> looks, bool copy)
        {
            var renderers = all.Where(r => r.sharedMaterials.Any(hit)).ToList();
            var channel = HairFlowUv.FreeChannel(renderers.Select(HairFlowUv.MeshOf));
            var uv = channel > 0 ? HairFlowUv.BodyUv(renderers.Select(r => (r, r, HairFlowUv.MeshOf(r))), hit, context.AvatarRootTransform, m => m != null && looks.TryGetValue(m, out var l) && l.Tiles.x > 0f) : null;
            if (uv == null) { Fallback(); return; }
            foreach (var r in renderers)
            {
                var mesh = HairFlowUv.WithUv(HairFlowUv.MeshOf(r), channel, uv[r]);
                context.AssetSaver.SaveAsset(mesh);
                HairFlowUv.SetMesh(r, mesh);
            }
            var copies = new Dictionary<Material, Material>();
            foreach (var kv in looks)
            {
                var m = kv.Key;
                if (copy)
                {
                    m = new Material(kv.Key) { name = kv.Key.name };
                    ObjectRegistry.RegisterReplacedObject(kv.Key, m);
                    context.AssetSaver.SaveAsset(m);
                    copies[kv.Key] = m;
                }
                HairFlowUv.Swap(m, kv.Value, channel);
            }
            if (!copy) return;
            foreach (var r in renderers)
            {
                var mats = r.sharedMaterials;
                for (var i = 0; i < mats.Length; i++)
                    if (mats[i] != null && copies.TryGetValue(mats[i], out var c)) mats[i] = c;
                r.sharedMaterials = mats;
            }
        }
    }

    sealed class HairFlowMeshes : System.IDisposable
    {
        sealed class Entry
        {
            public string Key;
            public readonly Dictionary<Renderer, Mesh> Meshes = new Dictionary<Renderer, Mesh>();
            public int Refs;
        }

        static readonly Dictionary<string, Entry> s_entries = new Dictionary<string, Entry>();

        readonly Entry _entry;
        readonly Dictionary<Material, HairFlowLook> _looks;
        public readonly int Channel;

        HairFlowMeshes(Entry entry, Dictionary<Material, HairFlowLook> looks, int channel)
        {
            _entry = entry;
            _looks = looks;
            Channel = channel;
        }

        public static HairFlowMeshes Create(ComputeContext context, GameObject root, HairGlowSetting s, IEnumerable<(Renderer, Renderer)> proxyPairs)
        {
            var look = HairFlowUv.Look(s);
            if (!look.HasValue) return null;
            var looks = s.TargetMaterials.Where(m => m != null).Distinct().ToDictionary(m => m, m => look.Value);
            foreach (var (original, _) in proxyPairs)
                if (original is SkinnedMeshRenderer smr && original.sharedMaterials.Any(m => m != null && looks.ContainsKey(m)))
                    context.Observe(smr, x => x.sharedMesh != null ? Enumerable.Range(0, x.sharedMesh.blendShapeCount).Select(x.GetBlendShapeWeight).ToArray() : new float[0], (a, b) => a.SequenceEqual(b));
            return Create(root, looks, proxyPairs);
        }

        public static HairFlowMeshes Create(GameObject root, Dictionary<Material, HairFlowLook> looks, IEnumerable<(Renderer, Renderer)> proxyPairs)
        {
            var pairs = proxyPairs.Where(p => p.Item1.sharedMaterials.Any(m => m != null && looks.ContainsKey(m)) && HairFlowUv.MeshOf(p.Item2) != null).ToList();
            foreach (var (original, proxy) in pairs)
            {
                var om = original.sharedMaterials;
                var pm = proxy.sharedMaterials;
                for (var i = 0; i < om.Length && i < pm.Length; i++)
                    if (om[i] != null && looks.TryGetValue(om[i], out var l) && (pm[i] == null || !HairFlowUv.CanSwap(pm[i], l.Prefix))) return null;
            }
            var proxyOf = pairs.ToDictionary(p => p.Item1, p => p.Item2);
            var items = root.GetComponentsInChildren<Renderer>(true)
                .Where(r => (r is SkinnedMeshRenderer || r is MeshRenderer) && HairFlowUv.MeshOf(r) != null && r.sharedMaterials.Any(m => m != null && looks.ContainsKey(m)))
                .Select(r => (r, proxyOf.TryGetValue(r, out var p) ? p : r)).ToList();
            var channel = HairFlowUv.FreeChannel(items.Select(p => HairFlowUv.MeshOf(p.Item2)));
            if (pairs.Count == 0 || channel < 0) return null;

            var key = Key(root.transform, items, channel) + "|" + string.Join(",", looks.Where(kv => kv.Value.Tiles.x > 0f).Select(kv => kv.Key.GetInstanceID()).OrderBy(x => x));
            if (s_entries.TryGetValue(key, out var hit))
            {
                hit.Refs++;
                return new HairFlowMeshes(hit, looks, channel);
            }
            var uv = PreviewUv(root, items, looks);
            if (uv == null) return null;
            var entry = new Entry { Key = key, Refs = 1 };
            foreach (var (original, proxy) in pairs)
            {
                var mesh = HairFlowUv.WithUv(HairFlowUv.MeshOf(proxy), channel, uv[original]);
                mesh.hideFlags = HideFlags.HideAndDontSave;
                entry.Meshes[original] = mesh;
            }
            s_entries[key] = entry;
            return new HairFlowMeshes(entry, looks, channel);
        }

        static string Key(Transform root, List<(Renderer, Renderer)> items, int channel)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(channel).Append('|').Append(root.GetInstanceID());
            foreach (var (original, proxy) in items)
            {
                sb.Append('|').Append(original.GetInstanceID()).Append(':').Append(HairFlowUv.MeshOf(proxy).GetInstanceID()).Append(':')
                  .Append(root.worldToLocalMatrix * original.transform.localToWorldMatrix);
                if (proxy is SkinnedMeshRenderer smr)
                    for (var i = 0; i < smr.sharedMesh.blendShapeCount; i++) sb.Append(',').Append(smr.GetBlendShapeWeight(i));
            }
            return sb.ToString();
        }

        static Dictionary<Renderer, Vector2[]> PreviewUv(GameObject root, List<(Renderer, Renderer)> items, Dictionary<Material, HairFlowLook> looks)
        {
            var pins = HairColorCore.ProductPinPairs(root);
            var zeroed = new HashSet<Renderer>(HairColorCore.FindDecalTargetRenderers(root, ComputeContext.NullContext));
            var saved = new List<(SkinnedMeshRenderer, float[])>();
            try
            {
                foreach (var (original, proxy) in items)
                {
                    if (proxy == original || !zeroed.Contains(original) || !(proxy is SkinnedMeshRenderer smr)) continue;
                    var zero = HairColorCore.ShapeKeysToZero(smr, pins);
                    if (zero == null) continue;
                    var w = new float[smr.sharedMesh.blendShapeCount];
                    for (var i = 0; i < w.Length; i++) { w[i] = smr.GetBlendShapeWeight(i); if (zero[i]) smr.SetBlendShapeWeight(i, 0f); }
                    saved.Add((smr, w));
                }
                return HairFlowUv.BodyUv(items.Select(p => (p.Item1, p.Item2 is SkinnedMeshRenderer ? p.Item2 : p.Item1, HairFlowUv.MeshOf(p.Item2))),
                    m => m != null && looks.ContainsKey(m), root.transform, m => m != null && looks.TryGetValue(m, out var l) && l.Tiles.x > 0f);
            }
            finally
            {
                foreach (var (smr, w) in saved)
                    for (var i = 0; i < w.Length; i++) smr.SetBlendShapeWeight(i, w[i]);
            }
        }

        public void Swap(Material original, Material copy)
        {
            if (original != null && _looks.TryGetValue(original, out var look)) HairFlowUv.Swap(copy, look, Channel);
        }

        public bool Has(Material original) => original != null && _looks.ContainsKey(original);

        public void OnFrame(Renderer original, Renderer proxy)
        {
            if (_entry.Meshes.TryGetValue(original, out var mesh)) HairFlowUv.SetMesh(proxy, mesh);
        }

        public void Dispose()
        {
            if (--_entry.Refs > 0) return;
            foreach (var m in _entry.Meshes.Values) Object.DestroyImmediate(m);
            _entry.Meshes.Clear();
            s_entries.Remove(_entry.Key);
        }
    }

    sealed class HairFlowBakedFilter : IRenderFilter
    {
        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var node = new HairFlowBakedNode();
            var root = context.GetAvatarRoot(group.Renderers[0].gameObject);
            if (root == null) return Task.FromResult<IRenderFilterNode>(node);
            var looks = new Dictionary<Material, HairFlowLook>();
            foreach (var m in group.Renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct())
            {
                context.Observe(m);
                var look = HairFlowUv.BakedLook(m);
                if (look.HasValue) looks[m] = look.Value;
            }
            node.Flow = HairFlowMeshes.Create(root, looks, proxyPairs);
            if (node.Flow == null) return Task.FromResult<IRenderFilterNode>(node);
            foreach (var (original, proxy) in proxyPairs)
            {
                var om = original.sharedMaterials;
                var pm = proxy.sharedMaterials;
                for (var i = 0; i < pm.Length; i++)
                {
                    var source = i < om.Length ? om[i] : pm[i] != null && HairSeamCutPreviewNode.SourceOf.TryGetValue(pm[i], out var s) ? s : null;
                    if (pm[i] == null || source == null || !node.Flow.Has(source)) continue;
                    var copy = new Material(pm[i]) { name = pm[i].name };
                    node.Flow.Swap(source, copy);
                    ObjectRegistry.RegisterReplacedObject(pm[i], copy);
                    node.Materials.Add(copy);
                    pm[i] = copy;
                }
                proxy.sharedMaterials = pm;
                node.ByOriginal[original] = pm;
            }
            return Task.FromResult<IRenderFilterNode>(node);
        }

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            foreach (var root in context.GetAvatarRoots())
            {
                var renderers = context.GetComponentsInChildren<Renderer>(root, true)
                    .Where(r => r is SkinnedMeshRenderer || r is MeshRenderer)
                    .Where(r => context.Observe(r, x => x.sharedMaterials, (a, b) => a.SequenceEqual(b)).Any(m => m != null && HairFlowUv.BakedLook(m).HasValue))
                    .ToList();
                if (renderers.Count > 0) groups.Add(RenderGroup.For(renderers));
            }
            return groups.ToImmutable();
        }
    }

    sealed class HairFlowBakedNode : IRenderFilterNode
    {
        public readonly List<Material> Materials = new List<Material>();
        public readonly Dictionary<Renderer, Material[]> ByOriginal = new Dictionary<Renderer, Material[]>();
        public HairFlowMeshes Flow;

        public RenderAspects WhatChanged => RenderAspects.Material | RenderAspects.Mesh;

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
        }
    }

    static class HairFlowUv
    {
        public const string BakeMarker = "__ACHBT";
        const float Stripes = 2f;
        const float PatternSize = 0.14f;
        const float StripeSpeed = 0.46f;
        const float PatternSpeed = 0.32f;
        const float WeakSlope = 0.2f;

        static readonly Dictionary<Texture, int> s_patternOf = new Dictionary<Texture, int>();

        public static int PatternIndex(Texture t)
        {
            if (t == null) return -1;
            if (s_patternOf.TryGetValue(t, out var i)) return i;
            i = AssetDatabase.TryGetGUIDAndLocalFileIdentifier(t, out var guid, out long _)
                ? System.Array.FindIndex(HairColorCore.GlowPatterns, p => p.Guid == guid)
                : -1;
            s_patternOf[t] = i;
            return i;
        }

        static Vector2 Tiles(int pattern)
            => HairColorCore.GlowPatterns[pattern].Scales ? Vector2.one / PatternSize : new Vector2(0f, Stripes);

        static float Scroll(int pattern, float speed)
            => HairColorCore.GlowPatterns[pattern].Scales ? speed * PatternSpeed / PatternSize : speed * StripeSpeed * Stripes;

        public static HairFlowLook? Look(HairGlowSetting s)
        {
            if (!s.FlowOn || HairColorCore.IsWave(s)) return null;
            var pattern = PatternIndex(s.FlowMask);
            if (pattern < 0) return null;
            var speed = HairColorCore.FlowSpeedOrDefault(s.FlowSpeed);
            return new HairFlowLook { Prefix = s.EmissionPrefix, Mask = s.FlowMask, Tiles = Tiles(pattern), Scroll = Scroll(pattern, s.FlowReverse ? -speed : speed) };
        }

        public static HairFlowLook? BakedLook(Material m)
        {
            foreach (var p in new[] { "_Emission", "_Emission2nd" })
            {
                if (!m.HasProperty(p + "BlendMask") || !m.HasProperty(p + "Map_UVMode") || !m.HasProperty(p + "BlendMask_ScrollRotate") || !m.HasProperty("_Use" + p.Substring(1))) continue;
                if (m.GetFloat("_Use" + p.Substring(1)) < 0.5f || m.GetFloat(p + "Map_UVMode") != 0f || m.GetTexture(p + "Map") == null) continue;
                var mask = m.GetTexture(p + "BlendMask");
                var pattern = PatternIndex(mask);
                var speed = m.GetVector(p + "BlendMask_ScrollRotate").y;
                if (pattern < 0 || speed == 0f || !CanSwap(m, p)) continue;
                return new HairFlowLook { Prefix = p, Mask = mask, Tiles = Tiles(pattern), Scroll = Scroll(pattern, speed) };
            }
            return null;
        }

        public static void Keep(BuildContext context, HairGlowSetting s)
        {
            var look = Look(s);
            if (!look.HasValue) return;
            context.GetState<HairFlowState>().Plans.Add(new HairFlowPlan
            {
                Targets = new HashSet<ObjectReference>(s.TargetMaterials.Where(m => m != null).Select(m => ObjectRegistry.GetReference(m))),
                Look = look.Value,
            });
        }

        public static bool CanSwap(Material m, string p)
            => m.HasProperty(p + "Map") && m.HasProperty(p + "BlendMask") && m.HasProperty(p + "Map_UVMode")
               && (!m.HasProperty("_MainTex") || m.GetTextureScale("_MainTex") == Vector2.one && m.GetTextureOffset("_MainTex") == Vector2.zero)
               && (!m.HasProperty("_MainTex_ScrollRotate") || m.GetVector("_MainTex_ScrollRotate") == Vector4.zero);

        public static void Swap(Material m, HairFlowLook look, int channel)
        {
            var p = look.Prefix;
            var glow = m.GetTexture(p + "Map");
            m.SetTexture(p + "BlendMask", glow);
            m.SetTextureScale(p + "BlendMask", Vector2.one);
            m.SetTextureOffset(p + "BlendMask", Vector2.zero);
            if (m.HasProperty(p + "BlendMask_ScrollRotate")) m.SetVector(p + "BlendMask_ScrollRotate", Vector4.zero);
            m.SetTexture(p + "Map", look.Mask);
            m.SetTextureScale(p + "Map", look.Tiles);
            m.SetTextureOffset(p + "Map", Vector2.zero);
            m.SetFloat(p + "Map_UVMode", channel);
            if (m.HasProperty(p + "Map_ScrollRotate")) m.SetVector(p + "Map_ScrollRotate", new Vector4(0f, look.Scroll, 0f, 0f));
        }

        public static int FreeChannel(IEnumerable<Mesh> meshes)
        {
            var list = meshes.ToList();
            foreach (var c in new[] { 3, 2, 1 })
                if (list.All(m => !m.HasVertexAttribute(VertexAttribute.TexCoord0 + c))) return c;
            return -1;
        }

        public static Mesh MeshOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer smr) return smr.sharedMesh;
            var mf = r.GetComponent<MeshFilter>();
            return mf != null ? mf.sharedMesh : null;
        }

        public static void SetMesh(Renderer r, Mesh mesh)
        {
            if (r is SkinnedMeshRenderer smr) smr.sharedMesh = mesh;
            else r.GetComponent<MeshFilter>().sharedMesh = mesh;
        }

        public static Mesh WithUv(Mesh source, int channel, Vector2[] uv)
        {
            var mesh = Object.Instantiate(source);
            mesh.name = source.name;
            mesh.SetUVs(channel, uv);
            return mesh;
        }

        public static Dictionary<Renderer, Vector2[]> BodyUv(IEnumerable<(Renderer key, Renderer pose, Mesh mesh)> items, System.Func<Material, bool> target, Transform root, System.Func<Material, bool> strands)
        {
            var toRoot = root.worldToLocalMatrix;
            var list = items.ToList();
            var pos = new Dictionary<Renderer, Vector3[]>();
            var used = new List<Vector3>();
            foreach (var (key, pose, mesh) in list)
            {
                var p = StrandPicker.BakeWorldVertices(pose, mesh).Select(v => toRoot.MultiplyPoint3x4(v)).ToArray();
                pos[key] = p;
                var mats = key.sharedMaterials;
                for (var sub = 0; sub < mesh.subMeshCount && sub < mats.Length; sub++)
                    if (target(mats[sub]))
                        foreach (var i in mesh.GetIndices(sub)) if (i < p.Length) used.Add(p[i]);
            }
            if (used.Count == 0) return null;
            float min = used.Min(v => v.y), max = used.Max(v => v.y);
            var h = Mathf.Max(max - min, 1e-4f);
            var center = Head(root, used);
            var upper = used.Where(v => v.y > center.y - 0.1f).ToList();
            if (upper.Count == 0) upper = used;
            var radius = Mathf.Max(upper.Average(v => new Vector2(v.x - center.x, v.z - center.z).magnitude), 0.01f);

            var result = new Dictionary<Renderer, Vector2[]>();
            foreach (var (key, _, mesh) in list)
            {
                var p = pos[key];
                var uv = p.Select(v => new Vector2(0f, (v.y - min) / h)).ToArray();
                var mats = key.sharedMaterials;
                var meshUv = mesh.uv;
                for (var sub = 0; sub < mesh.subMeshCount && sub < mats.Length; sub++)
                {
                    if (!target(mats[sub]) || !strands(mats[sub]) || meshUv.Length != p.Length) continue;
                    foreach (var island in StrandPicker.SplitIslands(mesh.vertexCount, meshUv, mesh.GetTriangles(sub)))
                        AlongStrand(island, p, meshUv, uv, center, radius);
                }
                result[key] = uv;
            }
            return result;
        }

        static Vector3 Head(Transform root, List<Vector3> used)
        {
            var animator = root.GetComponent<Animator>();
            var head = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
            if (head != null) return root.InverseTransformPoint(head.position);
            return new Vector3(used.Average(v => v.x), used.Max(v => v.y), used.Average(v => v.z));
        }

        static void AlongStrand(List<int> tris, Vector3[] p, Vector2[] src, Vector2[] uv, Vector3 center, float radius)
        {
            var gu = Vector3.zero;
            var gv = Vector3.zero;
            var grad = Vector2.zero;
            var cUv = Vector2.zero;
            var cPos = Vector3.zero;
            var total = 0f;
            var jac = new List<(Vector3 du, Vector3 dv, float w)>();
            for (var k = 0; k + 2 < tris.Count; k += 3)
            {
                int a = tris[k], b = tris[k + 1], c = tris[k + 2];
                var e1 = p[b] - p[a];
                var e2 = p[c] - p[a];
                var d1 = src[b] - src[a];
                var d2 = src[c] - src[a];
                var det = d1.x * d2.y - d1.y * d2.x;
                var w = Vector3.Cross(e1, e2).magnitude * 0.5f;
                if (Mathf.Abs(det) < 1e-12f || w < 1e-12f) continue;
                var du = (e1 * d2.y - e2 * d1.y) / det;
                var dv = (e2 * d1.x - e1 * d2.x) / det;
                jac.Add((du, dv, w));
                grad += new Vector2(du.y, dv.y) * w;
                gu += du * w;
                gv += dv * w;
                cUv += (src[a] + src[b] + src[c]) / 3f * w;
                cPos += (p[a] + p[b] + p[c]) / 3f * w;
                total += w;
            }
            var verts = tris.Distinct().ToList();
            if (total <= 0f)
            {
                var mid = verts.Aggregate(Vector3.zero, (s, i) => s + p[i]) / Mathf.Max(1, verts.Count);
                foreach (var i in verts) uv[i] = new Vector2(Mathf.Atan2(mid.x - center.x, mid.z - center.z) * radius, p[i].y);
                return;
            }
            grad /= total;
            gu /= total;
            gv /= total;
            cUv /= total;
            cPos /= total;
            var scale = jac.Sum(j => (j.du.magnitude + j.dv.magnitude) * j.w) / (2f * total);
            var d = grad.magnitude > WeakSlope * scale ? grad.normalized : new Vector2(0f, 1f);
            var e = new Vector2(d.y, -d.x);
            var outward = new Vector3(cPos.x - center.x, 0f, cPos.z - center.z);
            var right = Vector3.Cross(Vector3.up, -outward);
            if (Vector3.Dot(gu * e.x + gv * e.y, right) < 0f) e = -e;
            var sV = jac.Sum(j => (j.du * d.x + j.dv * d.y).magnitude * j.w) / total;
            var sU = jac.Sum(j => (j.du * e.x + j.dv * e.y).magnitude * j.w) / total;
            var v0 = cPos.y;
            var u0 = Mathf.Atan2(cPos.x - center.x, cPos.z - center.z) * radius;
            foreach (var i in verts)
            {
                var r = src[i] - cUv;
                uv[i] = new Vector2(Vector2.Dot(r, e) * sU + u0, Vector2.Dot(r, d) * sV + v0);
            }
        }
    }
}
#endif
#endif
