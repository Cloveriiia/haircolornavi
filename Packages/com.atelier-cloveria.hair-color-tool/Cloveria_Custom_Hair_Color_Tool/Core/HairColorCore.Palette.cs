#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System;
using System.Collections.Generic;
using System.Linq;
using net.rs64.TexTransTool.Decal;
using net.rs64.TexTransTool.IslandSelector;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AtelierCloveria.CustomHairColorTool
{
    public sealed class AddedStrandColor
    {
        public int Index;
        public SingleGradationDecal Decal;
        public IslandSelectorOR Side;
        public readonly Dictionary<PinPair, List<PinIslandSelector>> Pins = new Dictionary<PinPair, List<PinIslandSelector>>();
        public readonly List<PinIslandSelector> Loose = new List<PinIslandSelector>();

        public bool On(PinPair p) => Pins.TryGetValue(p, out var list) && list.Any(x => x != null && x.gameObject.activeSelf);
    }

    public static partial class HairColorCore
    {
        public const string AddedColorPrefix = "Hair_Color";
        public const string AddedSidePrefix = "MeshColor";
        const string PartSelectorPrefix = "Part_";

        public static bool IsAddedColor(SingleGradationDecal d) => d != null && NumberAfter(d.name, AddedColorPrefix) > 0;

        static int NumberAfter(string name, string prefix)
        {
            if (name == null || !name.StartsWith(prefix, StringComparison.Ordinal) || name.Length == prefix.Length) return 0;
            var rest = name.Substring(prefix.Length);
            return rest.All(char.IsDigit) && int.TryParse(rest, out var n) ? n : 0;
        }

        public static bool CanAddMeshColors(ColoringProduct target)
        {
            if (target == null || !target.IsValid || !target.Has(ColoringMode.Mesh)) return false;
            var ps = target.ModeParts[ColoringMode.Mesh].Pins;
            return ps != null && ps.Kind == PinKind.TwoSides && !ps.PresetsShare;
        }

        static void DetectAddedSides(StrandColorPins ps, ColoringModeParts mt, Transform product)
        {
            var cells = new Dictionary<Vector3Int, List<(PinPair pair, string name, Vector3 at)>>();
            Vector3Int Key(Vector3 v) => new Vector3Int(Mathf.FloorToInt(v.x * 1000f), Mathf.FloorToInt(v.y * 1000f), Mathf.FloorToInt(v.z * 1000f));
            foreach (var p in ps.Pairs)
            {
                foreach (var pin in p.A)
                {
                    if (pin == null) continue;
                    var at = StrandPicker.PinMidpoint(pin);
                    var k = Key(at);
                    if (!cells.TryGetValue(k, out var list)) cells[k] = list = new List<(PinPair, string, Vector3)>();
                    list.Add((p, pin.gameObject.name, at));
                }
            }
            PinPair Find(PinIslandSelector pin)
            {
                var at = StrandPicker.PinMidpoint(pin);
                var k = Key(at);
                var near = StrandPicker.MatchDistance * StrandPicker.MatchDistance;
                PinPair best = null;
                var bestD = float.MaxValue;
                var bestSame = false;
                for (var x = -1; x <= 1; x++)
                    for (var y = -1; y <= 1; y++)
                        for (var z = -1; z <= 1; z++)
                        {
                            if (!cells.TryGetValue(new Vector3Int(k.x + x, k.y + y, k.z + z), out var list)) continue;
                            foreach (var c in list)
                            {
                                var d = (c.at - at).sqrMagnitude;
                                if (d > near) continue;
                                var same = c.name == pin.gameObject.name;
                                if (bestSame && !same) continue;
                                if (same == bestSame && d >= bestD) continue;
                                best = c.pair;
                                bestD = d;
                                bestSame = same;
                            }
                        }
                return best;
            }
            for (var c = 0; c < mt.Decals.Count; c++)
            {
                var d = mt.Decals[c];
                if (!IsAddedColor(d)) continue;
                var or = d.IslandSelector as IslandSelectorOR;
                if (or == null || !UnderSelectors(or.transform, product)) continue;
                var side = new AddedStrandColor { Index = c, Decal = d, Side = or };
                var pins = new List<PinIslandSelector>();
                StrandPicker.CollectStrandPins(or.transform, pins);
                foreach (var pin in pins)
                {
                    var pair = Find(pin);
                    if (pair == null) { side.Loose.Add(pin); continue; }
                    if (!side.Pins.TryGetValue(pair, out var list)) side.Pins[pair] = list = new List<PinIslandSelector>();
                    list.Add(pin);
                }
                ps.Added.Add(side);
            }
        }

        public static int PaletteColorOf(StrandColorPins ps, PinPair p)
        {
            for (var k = ps.Added.Count - 1; k >= 0; k--) if (ps.Added[k].On(p)) return ps.Added[k].Index;
            return ps.ColorCount > 2 && p.OnC ? 2 : p.OnB ? 1 : p.OnA ? 0 : -1;
        }

        public static int[] CountPaletteStrands(StrandColorPins ps, int colors)
        {
            var n = new int[colors + 2];
            if (ps == null) return n;
            foreach (var p in ps.Pairs)
            {
                if (p.IsCut) { n[colors + 1]++; continue; }
                if (!Usable(ps, p)) continue;
                var c = PaletteColorOf(ps, p);
                n[c >= 0 && c < colors ? c : colors]++;
            }
            return n;
        }

        internal static bool AnyAddedPinOn(StrandColorPins ps)
            => ps != null && ps.Added.Any(a => a.Loose.Any(x => x != null) || a.Pins.Values.Any(list => list.Any(x => x != null && x.gameObject.activeSelf)));

        static int RemoveAddedPins(StrandColorPins ps)
        {
            var n = 0;
            foreach (var a in ps.Added)
            {
                foreach (var list in a.Pins.Values) n += RemovePins(list);
                a.Pins.Clear();
                n += RemovePins(a.Loose);
                a.Loose.Clear();
            }
            return n;
        }

        static void KeepAddedPainted(StrandColorPins ps, List<(GameObject go, bool on)> writes)
        {
            var planned = new Dictionary<GameObject, bool>();
            foreach (var w in writes) planned[w.go] = w.on;
            bool OnAfter(PinIslandSelector pin) => pin != null && (planned.TryGetValue(pin.gameObject, out var v) ? v : pin.gameObject.activeSelf);
            foreach (var a in ps.Added)
            {
                foreach (var p in a.Pins.Keys)
                {
                    if (!a.On(p) || p.IsCut || !Usable(ps, p) || p.A.Concat(p.B).Concat(p.C).Any(OnAfter)) continue;
                    foreach (var pin in p.A)
                    {
                        if (pin == null) continue;
                        writes.RemoveAll(w => w.go == pin.gameObject);
                        if (!pin.gameObject.activeSelf) writes.Add((pin.gameObject, true));
                        planned[pin.gameObject] = true;
                    }
                }
            }
        }

        static int RemovePins(List<PinIslandSelector> list)
        {
            var n = 0;
            foreach (var pin in list)
            {
                if (pin == null) continue;
                Undo.DestroyObjectImmediate(pin.gameObject);
                n++;
            }
            return n;
        }

        public static string PartOf(StrandColorPins ps, PinPair p)
        {
            var pin = p.A.FirstOrDefault(x => x != null && !StrandPicker.IsExtraPin(x)) ?? p.A.FirstOrDefault(x => x != null);
            var parent = pin != null ? pin.transform.parent : null;
            if (parent == null || parent == ps.Sides[0].transform || !parent.name.StartsWith(PartSelectorPrefix, StringComparison.Ordinal)) return null;
            return parent.name;
        }

        public static PickResult PaintStrandColor(StrandColorPins ps, IEnumerable<int> pairIndices, int color, out int skippedCut)
        {
            skippedCut = 0;
            if (ps == null || pairIndices == null) return PickResult.NoPin;
            var pairs = pairIndices.Where(i => i >= 0 && i < ps.Pairs.Count).Distinct().Select(i => ps.Pairs[i]).ToList();
            if (pairs.Count == 0) return PickResult.NoPin;
            skippedCut = pairs.Count(p => p.IsCut);
            var usable = pairs.Where(p => !p.IsCut && Usable(ps, p)).ToList();
            if (usable.Count == 0) return skippedCut > 0 ? PickResult.Cut : PickResult.NoPin;
            var added = color >= ps.ColorCount ? ps.Added.FirstOrDefault(a => a.Index == color) : null;
            if (color >= ps.ColorCount && added == null) return PickResult.NoPin;

            var writes = new List<(GameObject go, bool on)>();
            var created = false;
            var removed = 0;
            foreach (var p in usable)
            {
                for (var s = 0; s < ps.ColorCount; s++)
                {
                    var on = s == color;
                    foreach (var pin in SidePins(p, s)) if (pin != null && pin.gameObject.activeSelf != on) writes.Add((pin.gameObject, on));
                }
                foreach (var a in ps.Added)
                {
                    if (a == added && !a.Pins.ContainsKey(p)) { a.Pins[p] = CopyPins(ps, p, a); created = true; continue; }
                    if (!a.Pins.TryGetValue(p, out var list)) continue;
                    if (a != added)
                    {
                        removed += RemovePins(list);
                        a.Pins.Remove(p);
                        continue;
                    }
                    foreach (var pin in list) if (pin != null && !pin.gameObject.activeSelf) writes.Add((pin.gameObject, true));
                }
            }
            var result = WritePins(writes);
            return created || removed > 0 ? PickResult.Changed : result;
        }

        static List<PinIslandSelector> CopyPins(StrandColorPins ps, PinPair p, AddedStrandColor a)
        {
            var list = new List<PinIslandSelector>();
            foreach (var src in p.A)
            {
                if (src == null) continue;
                var parent = SameSelectorIn(ps.Sides[0].transform, src.transform.parent, a.Side.transform);
                var go = Object.Instantiate(src.gameObject, parent);
                go.name = src.gameObject.name;
                go.transform.SetPositionAndRotation(src.transform.position, src.transform.rotation);
                go.transform.localScale = src.transform.localScale;
                go.SetActive(true);
                Undo.RegisterCreatedObjectUndo(go, UndoLabel);
                list.Add(go.GetComponent<PinIslandSelector>());
            }
            return list;
        }

        static Transform SameSelectorIn(Transform from, Transform at, Transform to)
        {
            var names = new List<string>();
            for (var t = at; t != null && t != from; t = t.parent) names.Add(t.name);
            names.Reverse();
            var r = to;
            foreach (var n in names)
            {
                var next = FindChild(r, n);
                if (next == null) return to;
                r = next;
            }
            return r;
        }

        public static int AddMeshColor(ColoringProduct target, Color color, string blendKey)
        {
            if (!CanAddMeshColors(target)) return -1;
            var mt = target.ModeParts[ColoringMode.Mesh];
            var lastIndex = mt.Decals.Count - 1;
            var last = mt.Decals[lastIndex];
            var lastOr = (IslandSelectorOR)last.IslandSelector;
            var n = mt.Decals.Count + 1;
            var glowing = mt.Glow != null ? GetGlowingColorIndex(mt.Glow) : -1;
            var cg = FindColorGlow(target);
            var cgLit = cg != null && cg.Setting != null ? LitColorsIn(target, ColoringMode.Mesh, cg.Setting.ColorIndices) : null;
            var cgAll = cgLit != null && mt.Glow != null && cgLit.Count == mt.Glow.Decals.Length;

            var orGo = Object.Instantiate(lastOr.gameObject, lastOr.transform.parent);
            orGo.name = AddedSidePrefix + n;
            KeepSelectorsOnly(orGo.transform);
            orGo.transform.SetSiblingIndex(lastOr.transform.GetSiblingIndex() + 1);
            orGo.SetActive(true);
            Undo.RegisterCreatedObjectUndo(orGo, UndoLabel);
            var or = orGo.GetComponent<IslandSelectorOR>();
            var map = SelectorMap(lastOr.transform, orGo.transform);

            var decalGo = Object.Instantiate(last.gameObject, last.transform.parent);
            decalGo.name = AddedColorPrefix + n;
            decalGo.transform.SetAsLastSibling();
            decalGo.SetActive(true);
            var decal = decalGo.GetComponent<SingleGradationDecal>();
            decal.IslandSelector = or;
            Undo.RegisterCreatedObjectUndo(decalGo, UndoLabel);

            if (mt.Grad != null)
            {
                var wrapper = mt.Grad.Wrappers[lastIndex];
                var w = Object.Instantiate(wrapper, wrapper.transform.parent);
                w.name = decalGo.name;
                w.transform.SetAsLastSibling();
                w.SetActive(false);
                foreach (var d in w.GetComponentsInChildren<SingleGradationDecal>(true)) Repoint(d, map);
                Undo.RegisterCreatedObjectUndo(w, UndoLabel);
            }
            if (mt.Glow != null)
            {
                var g = Object.Instantiate(mt.Glow.Decals[lastIndex].gameObject, mt.Glow.Decals[lastIndex].transform.parent);
                g.name = decalGo.name + GlowSuffix;
                g.transform.SetAsLastSibling();
                g.SetActive(glowing >= 0);
                var gd = g.GetComponent<SingleGradationDecal>();
                Repoint(gd, map);
                Undo.RegisterCreatedObjectUndo(g, UndoLabel);
                SetDecalColor(gd, glowing >= 0 ? Color.black : GetGlowColor(mt.Glow));
            }
            SetDecalBlendMode(decal, blendKey);
            SetDecalColor(decal, color);
            if (cgAll) WriteSetting(cg, so => WriteColors(so, cgLit.Concat(new[] { n - 1 }).OrderBy(c => c).ToArray()));
            SyncColorGlowOf(BuildColoringProduct(target.Avatar, target.Custom));
            return n - 1;
        }

        static void KeepSelectorsOnly(Transform t)
        {
            for (var i = t.childCount - 1; i >= 0; i--)
            {
                var c = t.GetChild(i);
                if (c.GetComponent<IslandSelectorOR>() == null) Object.DestroyImmediate(c.gameObject);
                else KeepSelectorsOnly(c);
            }
        }

        static Dictionary<Transform, IslandSelectorOR> SelectorMap(Transform from, Transform to)
        {
            var map = new Dictionary<Transform, IslandSelectorOR>();
            void Walk(Transform a, Transform b)
            {
                var or = b.GetComponent<IslandSelectorOR>();
                if (or != null) map[a] = or;
                for (var i = 0; i < a.childCount; i++)
                {
                    var bc = FindChild(b, a.GetChild(i).name);
                    if (bc != null) Walk(a.GetChild(i), bc);
                }
            }
            Walk(from, to);
            return map;
        }

        static void Repoint(SingleGradationDecal d, Dictionary<Transform, IslandSelectorOR> map)
        {
            if (d != null && d.IslandSelector != null && map.TryGetValue(d.IslandSelector.transform, out var or)) d.IslandSelector = or;
        }

        public static void RemoveMeshColor(ColoringProduct target, int index)
        {
            if (!CanAddMeshColors(target)) return;
            var mt = target.ModeParts[ColoringMode.Mesh];
            var ps = mt.Pins;
            var a = ps.Added.FirstOrDefault(x => x.Index == index);
            if (a == null) return;
            var writes = new List<(GameObject go, bool on)>();
            foreach (var p in a.Pins.Keys)
            {
                if (PaletteColorOf(ps, p) != index) continue;
                foreach (var pin in p.A) if (pin != null && !pin.gameObject.activeSelf) writes.Add((pin.gameObject, true));
            }
            WritePins(writes);
            var glowing = mt.Glow != null ? GetGlowingColorIndex(mt.Glow) : -1;
            var light = mt.Glow != null ? GetGlowColor(mt.Glow) : Color.white;
            var cg = FindColorGlow(target);
            var cgColors = cg != null && cg.Setting != null && mt.Glow != null ? cg.Setting.ColorIndices.Where(c => c >= 0 && c < mt.Glow.Decals.Length).Distinct().ToArray() : null;
            DestroyColorParts(mt, a);
            foreach (var later in ps.Added.Where(x => x.Index > index)) RenumberColorParts(mt, later, later.Index);
            if (cgColors != null && cgColors.Any(c => c >= index))
            {
                var next = cgColors.Where(c => c != index).Select(c => c > index ? c - 1 : c).ToArray();
                if (next.Length == 0) TurnOffColorGlow(target);
                WriteSetting(cg, so => WriteColors(so, next));
            }
            var fresh = BuildColoringProduct(target.Avatar, target.Custom);
            if (glowing == index && fresh != null) GlowOffKeepColor(fresh, light);
            SyncColorGlowOf(fresh);
        }

        public static void RemoveAllMeshColors(ColoringProduct target)
        {
            if (!CanAddMeshColors(target)) return;
            var mt = target.ModeParts[ColoringMode.Mesh];
            var ps = mt.Pins;
            if (ps.Added.Count == 0) return;
            var writes = new List<(GameObject go, bool on)>();
            foreach (var p in ps.Pairs)
            {
                if (PaletteColorOf(ps, p) < ps.ColorCount) continue;
                foreach (var pin in p.A) if (pin != null && !pin.gameObject.activeSelf) writes.Add((pin.gameObject, true));
            }
            WritePins(writes);
            var glowing = mt.Glow != null ? GetGlowingColorIndex(mt.Glow) : -1;
            var light = mt.Glow != null ? GetGlowColor(mt.Glow) : Color.white;
            var cg = FindColorGlow(target);
            var cgColors = cg != null && cg.Setting != null && mt.Glow != null ? cg.Setting.ColorIndices.Where(c => c >= 0 && c < mt.Glow.Decals.Length).Distinct().ToArray() : null;
            foreach (var a in ps.Added) DestroyColorParts(mt, a);
            if (cgColors != null && cgColors.Any(c => c >= ps.ColorCount))
            {
                var next = cgColors.Where(c => c < ps.ColorCount).ToArray();
                if (next.Length == 0 && GetColoringMode(target) == ColoringMode.Mesh) TurnOffColorGlow(target);
                WriteSetting(cg, so => WriteColors(so, next));
            }
            var fresh = BuildColoringProduct(target.Avatar, target.Custom);
            if (glowing >= ps.ColorCount && fresh != null) GlowOffKeepColor(fresh, light);
            SyncColorGlowOf(fresh);
        }

        static void GlowOffKeepColor(ColoringProduct target, Color light)
        {
            SetGlowingColorIndex(target, ColoringMode.Mesh, -1);
            SetGlowColor(target.ModeParts[ColoringMode.Mesh].Glow, light);
        }

        static void DestroyColorParts(ColoringModeParts mt, AddedStrandColor a)
        {
            var parts = new List<GameObject> { a.Decal.gameObject };
            if (mt.Grad != null && a.Index < mt.Grad.ColorCount && mt.Grad.Wrappers[a.Index] != null) parts.Add(mt.Grad.Wrappers[a.Index]);
            if (mt.Glow != null && a.Index < mt.Glow.Decals.Length && mt.Glow.Decals[a.Index] != null) parts.Add(mt.Glow.Decals[a.Index].gameObject);
            foreach (var d in mt.Node.transform.parent.GetComponentsInChildren<SingleGradationDecal>(true))
                if (d.IslandSelector != null && d.IslandSelector.transform.IsChildOf(a.Side.transform) && !parts.Any(x => d.transform.IsChildOf(x.transform))) parts.Add(d.gameObject);
            parts.Add(a.Side.gameObject);
            foreach (var go in parts) Undo.DestroyObjectImmediate(go);
        }

        static void RenumberColorParts(ColoringModeParts mt, AddedStrandColor a, int number)
        {
            Rename(a.Decal.gameObject, AddedColorPrefix + number);
            Rename(a.Side.gameObject, AddedSidePrefix + number);
            if (mt.Grad != null && a.Index < mt.Grad.ColorCount && mt.Grad.Wrappers[a.Index] != null) Rename(mt.Grad.Wrappers[a.Index], AddedColorPrefix + number);
            if (mt.Glow != null && a.Index < mt.Glow.Decals.Length && mt.Glow.Decals[a.Index] != null) Rename(mt.Glow.Decals[a.Index].gameObject, AddedColorPrefix + number + GlowSuffix);
        }

        static void Rename(GameObject go, string name)
        {
            if (go.name == name) return;
            Undo.RecordObject(go, UndoLabel);
            go.name = name;
        }

        static void SyncColorGlowOf(ColoringProduct target)
        {
            if (target == null) return;
            var g = FindColorGlow(target);
            var mode = GetColoringMode(target);
            if (g != null && g.Node.activeSelf && mode.HasValue && g.Setting != null) SyncColorGlow(target, mode.Value, g);
        }

        public static int PaintStrandsFromTwoTone(StrandColorPins mesh, StrandColorPins two, out int missed)
        {
            missed = 0;
            if (mesh == null || (two != null && two.ColorCount > 2)) return 0;
            var near = StrandPicker.MatchDistance * StrandPicker.MatchDistance;
            var cut = 0;
            var writes = new List<(GameObject go, bool on)>();
            foreach (var p in mesh.Pairs)
            {
                if (p.IsCut || !Usable(mesh, p)) continue;
                var q = two != null ? two.Pairs.Where(x => (x.Point - p.Point).sqrMagnitude <= near).OrderBy(x => (x.Point - p.Point).sqrMagnitude).FirstOrDefault() : null;
                var color = 0;
                if (q == null) missed++;
                else if (q.IsCut) cut++;
                else color = q.OnB ? 1 : q.OnA ? 0 : -1;
                for (var s = 0; s < mesh.ColorCount; s++)
                {
                    var on = s == color;
                    foreach (var pin in SidePins(p, s)) if (pin != null && pin.gameObject.activeSelf != on) writes.Add((pin.gameObject, on));
                }
            }
            WritePins(writes);
            RemoveAddedPins(mesh);
            return cut;
        }

        public static void PaintAllStrandsFromSingle(StrandColorPins mesh, StrandColorPins single)
        {
            if (mesh == null) return;
            var near = StrandPicker.MatchDistance * StrandPicker.MatchDistance;
            var off = single != null ? single.Pairs.Where(p => p.A.Count > 0 && !p.OnA).Select(p => p.Point).ToList() : new List<Vector3>();
            var writes = new List<(GameObject go, bool on)>();
            foreach (var p in mesh.Pairs)
            {
                if (p.IsCut || !Usable(mesh, p)) continue;
                var color = off.Any(q => (q - p.Point).sqrMagnitude <= near) ? -1 : 0;
                for (var s = 0; s < mesh.ColorCount; s++)
                {
                    var on = s == color;
                    foreach (var pin in SidePins(p, s)) if (pin != null && pin.gameObject.activeSelf != on) writes.Add((pin.gameObject, on));
                }
            }
            WritePins(writes);
            RemoveAddedPins(mesh);
        }
    }
}
#endif
#endif
