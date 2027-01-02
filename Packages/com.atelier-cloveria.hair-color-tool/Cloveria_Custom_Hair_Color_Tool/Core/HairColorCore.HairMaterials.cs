#if UNITY_EDITOR
#if AC_CHCT_TTT_PRESENT
using System.Collections.Generic;
using System.Linq;
using net.rs64.TexTransTool;
using net.rs64.TexTransTool.Decal;
using UnityEditor;
using UnityEngine;

namespace AtelierCloveria.CustomHairColorTool
{
    public static partial class HairColorCore
    {
        static IEnumerable<SingleGradationDecal> MaterialFilteredDecals(ColoringProduct target)
            => GetProductRoot(target).GetComponentsInChildren<SingleGradationDecal>(true).Where(d => d.RendererSelector != null && d.RendererSelector.Mode == RendererSelectMode.Auto && d.RendererSelector.UseMaterialFilteringForAutoSelect);

        static bool IsCopyOf(Material m, Material original)
            => m != original && m.HasProperty("_MainTex") && original.HasProperty("_MainTex") && m.mainTexture != null && m.mainTexture == original.mainTexture && m.name == original.name;

        static List<Material> MissingCopies(IReadOnlyCollection<Material> painted, IEnumerable<Material> used)
            => used.Where(u => !painted.Contains(u) && painted.Any(p => p != null && IsCopyOf(u, p))).ToList();

        static List<Material> MaterialsOnAvatar(ColoringProduct target)
            => target.Avatar.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToList();

        public static bool HasCopiedHairMaterial(ColoringProduct target)
        {
            if (target == null || !target.IsValid || target.Avatar == null) return false;
            var painted = new HashSet<Material>(MaterialFilteredDecals(target).SelectMany(d => d.RendererSelector.AutoSelectFilterMaterials));
            return MissingCopies(painted, MaterialsOnAvatar(target)).Count > 0;
        }

        public static void PaintCopiedHairMaterials(ColoringProduct target)
        {
            if (!HasCopiedHairMaterial(target)) return;
            var used = MaterialsOnAvatar(target);
            foreach (var d in MaterialFilteredDecals(target))
            {
                var add = MissingCopies(d.RendererSelector.AutoSelectFilterMaterials, used);
                if (add.Count == 0) continue;
                Undo.RecordObject(d, UndoLabel);
                d.RendererSelector.AutoSelectFilterMaterials.AddRange(add);
                PrefabUtility.RecordPrefabInstancePropertyModifications(d);
            }
            foreach (var s in GetProductRoot(target).GetComponentsInChildren<HairGlowSetting>(true))
            {
                var add = MissingCopies(s.TargetMaterials, used.Where(m => m.HasProperty(s.EmissionPrefix + "GradTex")));
                if (add.Count == 0 || s.BlackMaps.Length != s.TargetMaterials.Length) continue;
                var blacks = add.Select(m => s.BlackMaps[System.Array.FindIndex(s.TargetMaterials, p => p != null && IsCopyOf(m, p))]).ToList();
                Undo.RecordObject(s, UndoLabel);
                s.TargetMaterials = s.TargetMaterials.Concat(add).ToArray();
                s.BlackMaps = s.BlackMaps.Concat(blacks).ToArray();
                PrefabUtility.RecordPrefabInstancePropertyModifications(s);
            }
        }
    }
}
#endif
#endif
