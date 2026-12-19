#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AtelierCloveria.CustomHairColorTool
{
    public static partial class HairColorCore
    {
        static ColoringProduct FindProductAbove(GameObject selection)
        {
            var avatar = AvatarLookup.FindAvatarRoot(selection);
            for (var t = selection.transform; t != null; t = t.parent)
            {
                var custom = NameIs(t, CustomNodeName) ? t : FindChild(t, CustomNodeName);
                if (custom != null)
                {
                    var p = BuildColoringProduct(avatar, custom.gameObject);
                    if (p != null) { p.FoundInSelection = true; return p; }
                }
                if (avatar != null && t.gameObject == avatar) break;
            }
            return null;
        }

        public static int CountProducts(GameObject avatar)
        {
            if (avatar == null) return 0;
            var customs = avatar.GetComponentsInChildren<Transform>(true).Where(t => NameIs(t, CustomNodeName)).ToList();
            if (customs.Count < 2) return customs.Count;
            return customs.Count(t => BuildColoringProduct(avatar, t.gameObject) != null);
        }

        public static string PinNames(StrandColorPins ps)
        {
            if (ps == null) return "";
            var h = 2166136261u;
            foreach (var ch in string.Join(",", ps.AllPins.Select(p => p != null ? p.gameObject.name : "-")))
                unchecked { h = (h ^ ch) * 16777619u; }
            return ps.AllPins.Count + ":" + h.ToString("x8");
        }

        public static string PinBits(StrandColorPins ps) => ps == null ? "" : new string(ps.AllPins.Select(p => p != null && p.gameObject.activeSelf ? '1' : '0').ToArray());

        internal static string PinBitsAfter(StrandColorPins ps, List<(GameObject go, bool on)> writes)
        {
            var on = writes.GroupBy(w => w.go).ToDictionary(g => g.Key, g => g.Last().on);
            return new string(ps.AllPins.Select(p => p != null && (on.TryGetValue(p.gameObject, out var v) ? v : p.gameObject.activeSelf) ? '1' : '0').ToArray());
        }

        internal static int SetPinBits(StrandColorPins ps, string bits)
        {
            if (ps == null || bits == null || bits.Length != ps.AllPins.Count) return 0;
            var writes = new List<(GameObject go, bool on)>();
            for (var i = 0; i < bits.Length; i++)
            {
                var pin = ps.AllPins[i];
                var on = bits[i] == '1';
                if (pin != null && pin.gameObject.activeSelf != on) writes.Add((pin.gameObject, on));
            }
            var removed = RemoveAddedPins(ps);
            if (writes.Count == 0) return removed;
            Undo.RecordObjects(writes.Select(w => (Object)w.go).ToArray(), UndoLabel);
            foreach (var w in writes)
            {
                w.go.SetActive(w.on);
                RecordInstanceChange(w.go);
            }
            return writes.Count + removed;
        }
    }
}
#endif
#endif
