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
using UnityEngine;

namespace AtelierCloveria.CustomHairColorTool
{
    sealed class HairUvWrapState
    {
        public readonly Dictionary<Renderer, Vector2[]> Offsets = new Dictionary<Renderer, Vector2[]>();
    }

    sealed class HairUvWrapPass : Pass<HairUvWrapPass>
    {
        public override string DisplayName => "タイルの外の UV を 0〜1 に寄せる";

        protected override void Execute(BuildContext context)
        {
            var state = context.GetState<HairUvWrapState>();
            var slots = HairUvWrap.TargetSlots(context.AvatarRootObject, ComputeContext.NullContext);
            foreach (var r in HairUvWrap.Targets(context.AvatarRootObject, ComputeContext.NullContext))
            {
                var source = StrandPicker.GetMesh(r);
                var mesh = HairUvWrap.Wrap(source, slots(r), out var offsets);
                if (mesh == null) continue;
                state.Offsets[r] = offsets;
                context.AssetSaver.SaveAsset(mesh);
                ObjectRegistry.RegisterReplacedObject(source, mesh);
                HairSeamCut.SetMesh(r, mesh);
            }
        }
    }

    sealed class HairUvWrapRestorePass : Pass<HairUvWrapRestorePass>
    {
        public override string DisplayName => "寄せた UV を元のタイルに戻す";

        protected override void Execute(BuildContext context)
        {
            foreach (var kv in context.GetState<HairUvWrapState>().Offsets)
            {
                var source = kv.Key != null ? StrandPicker.GetMesh(kv.Key) : null;
                if (source == null) continue;
                if (source.vertexCount != kv.Value.Length)
                {
                    Debug.LogWarning("[" + ToolInfo.ToolName + "] " + kv.Key.name + " の頂点の数がほかのツールで変わったため、髪の UV を元のタイルに戻せませんでした（UV のタイルで髪を消す設定が効かなくなります）");
                    continue;
                }
                var mesh = Object.Instantiate(source);
                mesh.name = source.name;
                HairUvWrap.Shift(mesh, kv.Value, 1f);
                context.AssetSaver.SaveAsset(mesh);
                ObjectRegistry.RegisterReplacedObject(source, mesh);
                HairSeamCut.SetMesh(kv.Key, mesh);
            }
        }
    }

    sealed class HairUvWrapFilter : IRenderFilter
    {
        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            foreach (var avatar in context.GetAvatarRoots())
            {
                var renderers = HairUvWrap.Targets(avatar, context);
                if (renderers.Count > 0) groups.Add(RenderGroup.For(renderers));
            }
            return groups.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var slots = HairUvWrap.TargetSlots(context.GetAvatarRoot(group.Renderers[0].gameObject), context);
            var node = new HairUvWrapNode();
            foreach (var (original, proxy) in proxyPairs)
            {
                context.Observe((SkinnedMeshRenderer)original, x => x.sharedMesh);
                var mesh = HairUvWrap.Wrap(((SkinnedMeshRenderer)proxy).sharedMesh, slots(original), out _);
                if (mesh == null) continue;
                mesh.hideFlags = HideFlags.HideAndDontSave;
                node.Meshes[original] = mesh;
            }
            return Task.FromResult<IRenderFilterNode>(node);
        }
    }

    sealed class HairUvWrapNode : IRenderFilterNode
    {
        public readonly Dictionary<Renderer, Mesh> Meshes = new Dictionary<Renderer, Mesh>();

        public RenderAspects WhatChanged => RenderAspects.Mesh;

        public void OnFrame(Renderer original, Renderer proxy)
        {
            if (Meshes.TryGetValue(original, out var mesh) && ((SkinnedMeshRenderer)proxy).sharedMesh != mesh) HairSeamCut.SetMesh(proxy, mesh);
        }

        public void Dispose()
        {
            foreach (var m in Meshes.Values) Object.DestroyImmediate(m);
            Meshes.Clear();
        }
    }

    static class HairUvWrap
    {
        internal static List<SkinnedMeshRenderer> Targets(GameObject avatar, ComputeContext context)
            => HairColorCore.FindDecalTargetRenderers(avatar, context).Where(r => r.sharedMesh != null).ToList();

        internal static System.Func<Renderer, bool[]> TargetSlots(GameObject avatar, ComputeContext context)
        {
            HairColorCore.FindDecalTargetRenderers(avatar, context, out var materials, out var manual, out _);
            return r => r.sharedMaterials.Select(m => m != null && (manual.Contains(r) || materials.Contains(ObjectRegistry.GetReference(m)))).ToArray();
        }

        internal static Vector2 TileOf(Vector2[] triUv, int i)
        {
            var k = i - i % 3;
            var c = (triUv[k] + triUv[k + 1] + triUv[k + 2]) / 3f;
            return new Vector2(Mathf.Floor(c.x), Mathf.Floor(c.y));
        }

        internal static Mesh Wrap(Mesh source, bool[] targetSlots, out Vector2[] offsets)
        {
            offsets = null;
            var uv = source.uv;
            if (uv.Length == 0) return null;
            var shift = new Vector2[uv.Length];
            var seen = new bool[uv.Length];
            for (var s = 0; s < targetSlots.Length; s++)
            {
                if (!targetSlots[s]) continue;
                var triangles = source.GetTriangles(Mathf.Min(s, source.subMeshCount - 1));
                for (var k = 0; k + 2 < triangles.Length; k += 3)
                {
                    Vector2 a = uv[triangles[k]], b = uv[triangles[k + 1]], c = uv[triangles[k + 2]];
                    if (Mathf.Abs((b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y)) < 1e-12f) continue;
                    var tile = TileOf(new[] { a, b, c }, 0);
                    for (var i = 0; i < 3; i++)
                    {
                        var v = triangles[k + i];
                        if (seen[v] && shift[v] != tile)
                        {
                            Debug.Log("[" + ToolInfo.ToolName + "] " + source.name + " は UV のタイルをまたぐ毛束があるため、0〜1 の外の毛束を塗りません");
                            return null;
                        }
                        seen[v] = true;
                        shift[v] = tile;
                    }
                }
            }
            if (shift.All(x => x == Vector2.zero)) return null;
            var mesh = Object.Instantiate(source);
            mesh.name = source.name;
            Shift(mesh, shift, -1f);
            offsets = shift;
            return mesh;
        }

        internal static void Shift(Mesh mesh, Vector2[] offsets, float sign)
        {
            var uv = new List<Vector4>();
            mesh.GetUVs(0, uv);
            for (var i = 0; i < uv.Count; i++) uv[i] += (Vector4)(offsets[i] * sign);
            var size = mesh.GetVertexAttributeDimension(UnityEngine.Rendering.VertexAttribute.TexCoord0);
            if (size <= 2) mesh.SetUVs(0, uv.Select(v => (Vector2)v).ToList());
            else if (size == 3) mesh.SetUVs(0, uv.Select(v => (Vector3)v).ToList());
            else mesh.SetUVs(0, uv);
        }
    }
}
#endif
#endif
