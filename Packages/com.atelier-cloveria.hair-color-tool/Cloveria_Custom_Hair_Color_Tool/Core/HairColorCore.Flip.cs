#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using net.rs64.TexTransTool.Decal;
using UnityEditor;
using UnityEngine;

namespace AtelierCloveria.CustomHairColorTool
{
    public static partial class HairColorCore
    {
        public static bool IsDecalFlipped(SingleGradationDecal decal, GameObject avatar)
            => decal != null && avatar != null && Vector3.Dot(decal.transform.up, avatar.transform.up) > 0.5f;

        public static void FlipDecal(SingleGradationDecal decal)
        {
            var t = decal.transform;
            Undo.RecordObject(t, UndoLabel);
            t.SetPositionAndRotation(t.TransformPoint(Vector3.up), t.rotation * Quaternion.AngleAxis(180f, Vector3.right));
            if (PrefabUtility.IsPartOfPrefabInstance(t)) PrefabUtility.RecordPrefabInstancePropertyModifications(t);
            FollowColorGlow(new[] { decal });
        }
    }
}
#endif
#endif
