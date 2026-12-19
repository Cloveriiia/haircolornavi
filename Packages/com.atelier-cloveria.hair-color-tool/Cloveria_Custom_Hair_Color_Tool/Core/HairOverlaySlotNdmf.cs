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
    sealed class HairOverlaySlotState
    {
        public readonly Dictionary<SkinnedMeshRenderer, int> SubMeshCounts = new Dictionary<SkinnedMeshRenderer, int>();
    }

    sealed class HairOverlaySlotPass : Pass<HairOverlaySlotPass>
    {
        public override string DisplayName => "重ねて描く枠にも面を持たせる";

        protected override void Execute(BuildContext context)
        {
            var state = context.GetState<HairOverlaySlotState>();
            foreach (var smr in HairOverlaySlot.Targets(context.AvatarRootObject, ComputeContext.NullContext))
            {
                state.SubMeshCounts[smr] = smr.sharedMesh.subMeshCount;
                var mesh = HairOverlaySlot.Split(smr.sharedMesh, smr.sharedMaterials.Length);
                context.AssetSaver.SaveAsset(mesh);
                ObjectRegistry.RegisterReplacedObject(smr.sharedMesh, mesh);
                HairSeamCut.SetMesh(smr, mesh);
            }
        }
    }

    sealed class HairOverlaySlotRestorePass : Pass<HairOverlaySlotRestorePass>
    {
        public override string DisplayName => "重ねて描く枠に持たせた面を外す";

        protected override void Execute(BuildContext context)
        {
            foreach (var kv in context.GetState<HairOverlaySlotState>().SubMeshCounts)
            {
                var source = kv.Key != null ? kv.Key.sharedMesh : null;
                if (source == null || source.subMeshCount <= kv.Value) continue;
                var mesh = Object.Instantiate(source);
                mesh.name = source.name;
                mesh.subMeshCount = kv.Value;
                context.AssetSaver.SaveAsset(mesh);
                ObjectRegistry.RegisterReplacedObject(source, mesh);
                HairSeamCut.SetMesh(kv.Key, mesh);
            }
        }
    }

    sealed class HairOverlaySlotFilter : IRenderFilter
    {
        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            foreach (var avatar in context.GetAvatarRoots())
            {
                var renderers = HairOverlaySlot.Targets(avatar, context);
                if (renderers.Count > 0) groups.Add(RenderGroup.For(renderers));
            }
            return groups.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var node = new HairOverlaySlotNode();
            foreach (var (original, proxy) in proxyPairs)
            {
                var smr = (SkinnedMeshRenderer)proxy;
                context.Observe((SkinnedMeshRenderer)original, x => x.sharedMesh);
                var mesh = HairOverlaySlot.Split(smr.sharedMesh, proxy.sharedMaterials.Length);
                mesh.hideFlags = HideFlags.HideAndDontSave;
                node.Meshes[original] = mesh;
            }
            return Task.FromResult<IRenderFilterNode>(node);
        }
    }

    sealed class HairOverlaySlotNode : IRenderFilterNode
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

    static class HairOverlaySlot
    {
        internal static List<SkinnedMeshRenderer> Targets(GameObject avatar, ComputeContext context)
        {
            var renderers = HairColorCore.FindDecalTargetRenderers(avatar, context, out var materials, out var manual, out var properties);
            bool IsTarget(Renderer r, Material m) => m != null && (manual.Contains(r) || materials.Contains(ObjectRegistry.GetReference(m)));
            IEnumerable<Texture> Painted(Renderer r, IEnumerable<Material> slots) => slots.Where(m => IsTarget(r, m))
                .SelectMany(m => properties.Where(p => m.HasProperty(p)).Select(p => m.GetTexture(p))).Where(t => t != null);
            var painted = new HashSet<Texture>(renderers.Where(r => r.sharedMesh != null).SelectMany(r => Painted(r, r.sharedMaterials.Take(r.sharedMesh.subMeshCount))));
            return renderers.Where(r =>
            {
                var sub = r.sharedMesh != null ? r.sharedMesh.subMeshCount : 0;
                var mats = r.sharedMaterials;
                if (sub == 0 || mats.Length <= sub) return false;
                var own = new HashSet<Texture>(Painted(r, new[] { mats[sub - 1] }));
                return Painted(r, mats.Skip(sub)).Any(t => painted.Contains(t) && !own.Contains(t));
            }).ToList();
        }

        internal static Mesh Split(Mesh source, int slots)
        {
            var mesh = Object.Instantiate(source);
            mesh.name = source.name;
            var last = source.subMeshCount - 1;
            var indices = source.GetIndices(last);
            var topology = source.GetTopology(last);
            mesh.subMeshCount = slots;
            for (var s = last + 1; s < slots; s++) mesh.SetIndices(indices, topology, s);
            return mesh;
        }
    }
}
#endif
#endif
