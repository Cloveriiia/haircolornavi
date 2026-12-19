#if UNITY_EDITOR
// versionDefines では「無いとき」のシンボルを作れないため、PRESENT の裏返しで作る
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System.Collections.Generic;
using System.Linq;
using net.rs64.TexTransTool.Decal;
using net.rs64.TexTransTool.IslandSelector;
using UnityEditor;
using UnityEngine;

namespace AtelierCloveria.CustomHairColorTool
{
    public sealed partial class CustomHairColorToolWindow
    {
        PerColorGradientParts CurrentGrad => _target != null && _target.IsValid && _target.Has(_mode) ? _target.ModeParts[_mode].Grad : null;

        bool ColorGradOn => !IsGradientMode && HairColorCore.IsPerColorGradientOn(CurrentGrad, _partIndex);

        bool IsColorGradOnFor(ColoringMode mode, int color)
            => _target != null && _target.Has(mode) && HairColorCore.IsPerColorGradientOn(_target.ModeParts[mode].Grad, color);

        static string StopLabel(int stop) => stop == 0 ? "根元" : stop == 1 ? "真ん中" : "毛先";

        void SyncColorGrad(ColoringMode mode, int color)
        {
            var g = _target.ModeParts[mode].Grad;
            if (!HairColorCore.IsPerColorGradientOn(g, color)) return;
            SyncGradientFrom(g.Decals[color], mode, color);
            var root = GradStop(mode, color, 0);
            var st = State(mode, color);
            st.Color = root.Color;
            st.Hue = root.Hue;
            st.BlendKey = root.BlendKey;
            st.Clear = root.Clear;
        }

        // ---- パーツごとの色が変わる位置 ----
        // 位置はウィンドウに保存せず Refresh で Decal ごとに読む（Undo のあとは読み直すため）
        // GradState の Split 系は先頭の Decal の値
        readonly Dictionary<SingleGradationDecal, GradientShape> _partShapes = new Dictionary<SingleGradationDecal, GradientShape>();
        int _gradPartIndex = -1;   // −1＝全部
        string _gradPartKey;

        const float SplitSame = 0.005f;

        void RefreshPartShapes()
        {
            _partShapes.Clear();
            foreach (var kv in _target.ModeParts)
            {
                var mt = kv.Value;
                if (ColoringModes.Get(kv.Key).IsGradient) foreach (var d in mt.Decals) ReadPartShape(d);
                if (mt.Grad == null) continue;
                foreach (var list in mt.Grad.Decals) foreach (var d in list) ReadPartShape(d);
            }
            var key = _target.Custom.GetInstanceID() + ":" + (int)_mode + ":" + GradColor;
            if (key != _gradPartKey) { _gradPartKey = key; _gradPartIndex = -1; }
            if (_gradPartIndex >= GradDecals.Count) _gradPartIndex = -1;
        }

        void ReadPartShape(SingleGradationDecal d)
        {
            if (d != null) _partShapes[d] = HairColorCore.GetDecalGradient(d);
        }

        List<SingleGradationDecal> GradDecalsOf(ColoringMode mode, int color)
        {
            if (_target == null || !_target.IsValid || !_target.Has(mode)) return new List<SingleGradationDecal>();
            var mt = _target.ModeParts[mode];
            if (ColoringModes.Get(mode).IsGradient) return mt.Decals;
            return mt.Grad != null && color >= 0 && color < mt.Grad.ColorCount ? mt.Grad.Decals[color] : new List<SingleGradationDecal>();
        }

        List<SingleGradationDecal> GradDecals => GradDecalsOf(_mode, GradColor);

        GradientShape PartShape(SingleGradationDecal d, GradState g)
        {
            if (d != null && _partShapes.TryGetValue(d, out var s) && s != null) return s;
            s = new GradientShape { ThreeColors = g.Three, Split = g.Split, Split1 = g.Split1, Split2 = g.Split2 };
            if (d != null) _partShapes[d] = s;
            return s;
        }

        SingleGradationDecal SelectedGradDecal
        {
            get
            {
                var decals = GradDecals;
                return _gradPartIndex >= 0 && _gradPartIndex < decals.Count ? decals[_gradPartIndex] : null;
            }
        }

        GradientShape ShownSplits()
        {
            var g = Grad(_mode, GradColor);
            var sel = SelectedGradDecal;
            if (sel != null) return PartShape(sel, g);
            var decals = GradDecals;
            return decals.Count > 0 ? PartShape(decals[0], g) : PartShape(null, g);
        }

        // 「全部」でパーツごとに位置が違う（印の%は「—」）
        bool GradMixed
        {
            get
            {
                if (SelectedGradDecal != null) return false;
                var g = Grad(_mode, GradColor);
                var decals = GradDecals;
                if (decals.Count < 2) return false;
                var a = PartShape(decals[0], g);
                foreach (var d in decals)
                {
                    var s = PartShape(d, g);
                    if (g.Three ? Mathf.Abs(s.Split1 - a.Split1) > SplitSame || Mathf.Abs(s.Split2 - a.Split2) > SplitSame : Mathf.Abs(s.Split - a.Split) > SplitSame) return true;
                }
                return false;
            }
        }

        bool GradEditing => IsGradientMode || ColorGradOn;

        bool GradHeadAvailable => _target != null && _target.IsValid && (IsGradientMode || (CurrentGrad != null && _partIndex < CurrentGrad.ColorCount));

        void SelectGradPart(int index)
        {
            var n = GradDecals.Count;
            _gradPartIndex = index >= 0 && index < n ? index : -1;
            if (GradEditing) SyncShownGradStops();
        }

        void SyncShownGradStops()
        {
            var d = SelectedGradDecal ?? GradDecals.FirstOrDefault(x => x != null);
            if (d != null) SyncGradStops(_mode, GradColor, HairColorCore.GetDecalGradient(d), HairColorCore.GetDecalBlendMode(d));
        }

        void FlipGradPart(SingleGradationDecal sel)
        {
            if (_target == null || !_target.IsValid || !_customOn || !GradEditing || sel == null) return;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            var list = IsGradientMode ? new List<SingleGradationDecal> { sel } : CurrentGrad.Decals.SelectMany(l => l).Where(d => d != null && d.name == sel.name).ToList();
            var flip = !HairColorCore.IsDecalFlipped(sel, _target.Avatar);
            foreach (var d in list) if (HairColorCore.IsDecalFlipped(d, _target.Avatar) != flip) HairColorCore.FlipDecal(d);
            SceneView.RepaintAll();
            Refresh();
        }

        IEnumerable<SingleGradationDecal> AllGradDecals()
        {
            foreach (var kv in _target.ModeParts)
            {
                if (ColoringModes.Get(kv.Key).IsGradient) foreach (var d in kv.Value.Decals) if (d != null) yield return d;
                if (kv.Value.Grad == null) continue;
                foreach (var list in kv.Value.Grad.Decals) foreach (var d in list) if (d != null) yield return d;
            }
        }

        void ResetGradDirections(ColoringMode mode)
        {
            if (!_target.Has(mode)) return;
            var mt = _target.ModeParts[mode];
            var decals = ColoringModes.Get(mode).IsGradient ? mt.Decals.ToList() : mt.Grad != null ? mt.Grad.Decals.SelectMany(l => l).ToList() : new List<SingleGradationDecal>();
            foreach (var d in decals) if (HairColorCore.IsDecalFlipped(d, _target.Avatar)) HairColorCore.FlipDecal(d);
        }

        string ColorHeading => GradEditing && SelectedGradDecal != null ? "色：" + SelectedGradDecal.name : null;

        bool GradColorsMixed
        {
            get
            {
                var decals = GradDecals;
                if (decals.Count < 2) return false;
                var g = Grad(_mode, GradColor);
                var a = PartShape(decals[0], g);
                foreach (var d in decals)
                {
                    var s = PartShape(d, g);
                    if (!ColorEquals(s.Root, a.Root) || s.RootClear != a.RootClear || !ColorEquals(s.Tip, a.Tip) || s.TipClear != a.TipClear) return true;
                    if (g.Three && (!ColorEquals(s.Middle, a.Middle) || s.MiddleClear != a.MiddleClear)) return true;
                }
                return false;
            }
        }

        static void CopyGradColors(GradientShape to, GradientShape from)
        {
            to.ThreeColors = from.ThreeColors;
            to.Root = from.Root;
            to.Middle = from.Middle;
            to.Tip = from.Tip;
            to.RootClear = from.RootClear;
            to.MiddleClear = from.MiddleClear;
            to.TipClear = from.TipClear;
        }

        static void SetGradStopColor(GradientShape s, int stop, PartState st)
        {
            if (stop == 0) { s.Root = st.Color; s.RootClear = st.Clear; }
            else if (stop == 1) { s.Middle = st.Color; s.MiddleClear = st.Clear; }
            else { s.Tip = st.Color; s.TipClear = st.Clear; }
        }

        void MatchGradColors(List<SingleGradationDecal> only = null)
        {
            if (_target == null || !_target.IsValid || !_customOn || !GradEditing) return;
            var decals = only != null ? GradDecals.Where(only.Contains).ToList() : GradDecals;
            var from = SelectedGradDecal ?? decals.FirstOrDefault(d => d != null);
            if (from == null) return;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            var g = Grad(_mode, GradColor);
            var src = PartShape(from, g);
            foreach (var d in decals) if (d != null && d != from) CopyGradColors(PartShape(d, g), src);
            var blend = HairColorCore.GetDecalBlendMode(from);
            foreach (var d in decals) if (d != null) HairColorCore.SetDecalBlendMode(d, blend);
            if (only != null) HairColorCore.SetDecalBlendMode(from, blend);
            for (var i = 0; i < PartsPerMode; i++) GradStop(_mode, GradColor, i).BlendKey = blend;
            PushGradient();
            Refresh();
        }

        const float SplitGap = 0.02f;
        const float SplitMin2 = 0.05f, SplitMax2 = 0.95f;
        const float SplitMin3 = 0.02f, SplitMax3 = 0.98f;

        float SplitMark(int mark)
        {
            var s = ShownSplits();
            if (!Grad(_mode, GradColor).Three) return s.Split;
            return mark == 0 ? s.Split1 : s.Split2;
        }

        // 位置が変わらなければ書かない（押して離しただけで Undo を作らないため）
        void DragSplitTo(int mark, float t)
        {
            if (_target == null || !_target.IsValid || !_customOn || !GradEditing) return;
            var g = Grad(_mode, GradColor);
            var s = ShownSplits();
            var mixed = GradMixed;
            if (g.Three)
            {
                float a = s.Split1, b = s.Split2;
                if (mark == 0) a = Mathf.Min(Mathf.Clamp(t, SplitMin3, SplitMax3 - SplitGap), b - SplitGap);
                else b = Mathf.Max(Mathf.Clamp(t, SplitMin3 + SplitGap, SplitMax3), a + SplitGap);
                if (!mixed && Mathf.Abs(a - s.Split1) < 0.001f && Mathf.Abs(b - s.Split2) < 0.001f) return;
                WriteSplits(0f, a, b);
            }
            else
            {
                var v = Mathf.Clamp(t, SplitMin2, SplitMax2);
                if (!mixed && Mathf.Abs(v - s.Split) < 0.001f) return;
                WriteSplits(v, 0f, 0f);
            }
        }

        // 離す合図が来ずにポインタを失ったときも呼ぶ
        void EndSplitDrag() => OnMouseReleased();

        void WriteSplits(float split, float split1, float split2)
        {
            BeginDragUndo();
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            var g = Grad(_mode, GradColor);
            var decals = GradDecals;
            var sel = SelectedGradDecal;
            void Set(GradientShape s)
            {
                s.ThreeColors = g.Three;
                if (g.Three) { s.Split1 = split1; s.Split2 = split2; }
                else s.Split = split;
            }
            if (sel != null)
            {
                Set(PartShape(sel, g));
                if (decals.Count > 0 && decals[0] == sel) { if (g.Three) { g.Split1 = split1; g.Split2 = split2; } else g.Split = split; }
                PushGradient(sel);
                return;
            }
            foreach (var d in decals) Set(PartShape(d, g));
            if (g.Three) { g.Split1 = split1; g.Split2 = split2; }
            else g.Split = split;
            PushGradient();
        }

        static readonly GradientShape EvenSplits = new GradientShape(); // 共有のため書き換えない

        GradientShape DefaultSplits(ColoringMode mode, int color, SingleGradationDecal d)
        {
            var g = ColoringModes.Get(mode).IsGradient || !_target.Has(mode) ? null : _target.ModeParts[mode].Grad;
            var s = g != null && d != null && g.Suggested.TryGetValue(d.name, out var found) ? found : EvenSplits;
            if (!HairColorCore.IsDecalFlipped(d, _target.Avatar)) return s;
            return new GradientShape { ThreeColors = s.ThreeColors, Split = 1f - s.Split, Split1 = 1f - s.Split2, Split2 = 1f - s.Split1 };
        }

        void SetDefaultSplits(ColoringMode mode, int color, GradState g)
        {
            var decals = GradDecalsOf(mode, color);
            foreach (var d in decals)
            {
                var s = PartShape(d, g);
                var def = DefaultSplits(mode, color, d);
                s.ThreeColors = g.Three;
                s.Split = def.Split;
                s.Split1 = def.Split1;
                s.Split2 = def.Split2;
            }
            var first = decals.Count > 0 ? DefaultSplits(mode, color, decals[0]) : EvenSplits;
            g.Split = first.Split;
            g.Split1 = first.Split1;
            g.Split2 = first.Split2;
        }

        void ToggleColorGrad(bool on)
        {
            var g = CurrentGrad;
            var lead = CurrentDecal;
            if (g == null || lead == null) return;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            var c = _partIndex;
            var st = State(_mode, c);
            if (on)
            {
                var keep = KeepPreviousGrad(c, st);
                _freshAdded.Remove(c);
                var gs = Grad(_mode, c);
                if (!keep)
                {
                    gs.Three = false;
                    SetDefaultSplits(_mode, c, gs);
                    gs.MiddleKnown = false;
                    for (var i = 0; i < 3; i++)
                    {
                        var s = gs.Stop(i);
                        s.Color = st.Color;
                        s.Hue = st.Hue;
                        s.BlendKey = st.BlendKey;
                        s.Clear = st.Clear;
                    }
                }
                _stopIndex = 2;
                SetColorGradNodes(_mode, c, true);
                if (!keep)
                {
                    foreach (var d in g.Decals[c]) HairColorCore.SetDecalBlendMode(d, st.BlendKey);
                    HairColorCore.SetDecalsGradientKeepSplits(g.Decals[c], ShapeOf(_mode, c), d => PartShape(d, gs));
                }
            }
            else
            {
                SelectGradPart(-1);
                var root = GradStop(_mode, c, 0);
                st.Color = root.Color;
                st.Hue = root.Hue;
                st.BlendKey = root.BlendKey;
                st.Clear = root.Clear;
                _stopIndex = 0;
                SetColorGradNodes(_mode, c, false);
                foreach (var d in WithFollowers(lead))
                {
                    HairColorCore.SetDecalColor(d, st.Color, st.Clear);
                    HairColorCore.SetDecalBlendMode(d, st.BlendKey);
                }
            }
            SceneView.RepaintAll();
            Refresh();
        }

        sealed class PartOutline
        {
            public int Signature;
            public List<StrandIsland> Islands;
        }

        const double PartFlashSeconds = 1.5;
        readonly Dictionary<SingleGradationDecal, PartOutline> _partOutlines = new Dictionary<SingleGradationDecal, PartOutline>();
        int _partOutlineOwner;
        List<StrandIsland> _partFlash, _partHover;
        double _partFlashUntil;
        bool _partOutlineHooked;

        List<StrandIsland> PartIslands(int index)
        {
            var decals = GradDecals;
            var d = index >= 0 && index < decals.Count ? decals[index] : null;
            if (d == null || _target == null || !_target.IsValid) return null;
            var owner = _target.Custom.GetInstanceID() * 31 + (int)_mode;
            if (owner != _partOutlineOwner)
            {
                _partOutlines.Clear();
                _partOutlineOwner = owner;
            }
            var renderers = HairColorCore.FindDecalRenderers(_target, new[] { d }, out var materials);
            var sig = PickSignature(renderers, null);
            if (_partOutlines.TryGetValue(d, out var o) && o.Signature == sig) return o.Islands;
            var islands = StrandPicker.BuildStrandIslands(renderers, materials);
            var pins = new List<PinIslandSelector>();
            if (d.IslandSelector is IslandSelectorOR or) StrandPicker.CollectStrandPins(or.transform, pins);
            if (pins.Count > 0)
            {
                StrandPicker.MatchIslandsToPairs(islands, StrandPicker.PairStrandPins(pins, new List<PinIslandSelector>(), null));
                islands = islands.Where(i => i.Pairs.Count > 0).ToList();
            }
            _partOutlines[d] = new PartOutline { Signature = sig, Islands = islands };
            return islands;
        }

        void FlashGradPart(int index)
        {
            _partFlash = index >= 0 ? PartIslands(index) : null;
            _partFlashUntil = EditorApplication.timeSinceStartup + PartFlashSeconds;
            HookPartOutline();
        }

        void HoverGradPart(int index, bool on)
        {
            _partHover = on ? PartIslands(index) : null;
            HookPartOutline();
        }

        void TickPartOutline()
        {
            if (_partFlash == null || EditorApplication.timeSinceStartup < _partFlashUntil) return;
            _partFlash = null;
            HookPartOutline();
        }

        void StopPartOutline()
        {
            _partFlash = _partHover = null;
            HookPartOutline();
        }

        void HookPartOutline()
        {
            var want = _partHover != null || _partFlash != null;
            if (want && !_partOutlineHooked) SceneView.duringSceneGui += OnPartOutlineGUI;
            if (!want && _partOutlineHooked) SceneView.duringSceneGui -= OnPartOutlineGUI;
            _partOutlineHooked = want;
            SceneView.RepaintAll();
        }

        void OnPartOutlineGUI(SceneView sv)
        {
            if (this == null) { SceneView.duringSceneGui -= OnPartOutlineGUI; return; }
            if (Event.current.type != EventType.Repaint) return;
            var list = _partHover ?? _partFlash;
            if (list == null) return;
            var c = new Color(1f, 0.9f, 0f, 0.5f);
            var cam = sv.camera.transform.position;
            foreach (var isl in list) StrandPicker.DrawStrandOutline(isl, c, cam);
        }

        bool GradCopyAvailable => GradEditing && !IsGradientMode && (_mode == ColoringMode.Mesh || _mode == ColoringMode.TwoTone) && CurrentGrad != null && GradCopyTargets.Count > 0;

        List<int> GradCopyTargets => VisibleParts(_mode).Where(p => p != _partIndex && CurrentGrad != null && p < CurrentGrad.ColorCount).ToList();

        void OnCopyGradClicked()
        {
            if (_target == null || !_target.IsValid || !_customOn || !GradCopyAvailable) return;
            var menu = new GenericMenu();
            foreach (var p in GradCopyTargets)
            {
                var to = p;
                menu.AddItem(new GUIContent(PartLabel(_mode, to)), false, () =>
                {
                    CopyGradTo(to);
                    SyncUI(false);
                    MarkImguiDirty();
                });
            }
            menu.ShowAsContext();
        }

        void CopyGradTo(int to)
        {
            var g = CurrentGrad;
            var from = _partIndex;
            if (g == null || to == from || to < 0 || to >= g.ColorCount || from >= g.ColorCount || !IsColorGradOnFor(_mode, from)) return;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            var group = Undo.GetCurrentGroup();
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            var src = Grad(_mode, from);
            var dst = Grad(_mode, to);
            dst.Three = src.Three;
            dst.Split = src.Split;
            dst.Split1 = src.Split1;
            dst.Split2 = src.Split2;
            dst.MiddleKnown = src.MiddleKnown;
            for (var i = 0; i < 3; i++)
            {
                var a = src.Stop(i);
                var b = dst.Stop(i);
                b.Color = a.Color;
                b.Hue = a.Hue;
                b.BlendKey = a.BlendKey;
                b.Clear = a.Clear;
            }
            _freshAdded.Remove(to);
            if (!IsColorGradOnFor(_mode, to)) SetColorGradNodes(_mode, to, true);
            var srcDecals = g.Decals[from];
            var dstDecals = g.Decals[to];
            for (var i = 0; i < dstDecals.Count; i++)
            {
                var d = dstDecals[i];
                if (d == null) continue;
                var s = srcDecals.FirstOrDefault(x => x != null && x.name == d.name) ?? (i < srcDecals.Count ? srcDecals[i] : null);
                if (s == null) continue;
                if (HairColorCore.IsDecalFlipped(d, _target.Avatar) != HairColorCore.IsDecalFlipped(s, _target.Avatar)) HairColorCore.FlipDecal(d);
                HairColorCore.SetDecalGradientRaw(d, HairColorCore.GetDecalGradientRaw(s));
                HairColorCore.SetDecalBlendMode(d, HairColorCore.GetDecalBlendMode(s));
            }
            var root = dst.Stop(0);
            var st = State(_mode, to);
            st.Color = root.Color;
            st.Hue = root.Hue;
            st.BlendKey = root.BlendKey;
            st.Clear = root.Clear;
            var lead = _target.Decal(_mode, to);
            if (lead != null)
                foreach (var d in WithFollowers(_mode, lead))
                {
                    HairColorCore.SetDecalColor(d, root.Color, root.Clear);
                    HairColorCore.SetDecalBlendMode(d, root.BlendKey);
                }
            Undo.CollapseUndoOperations(group);
            SceneView.RepaintAll();
            Refresh();
        }

        void SetColorGradNodes(ColoringMode mode, int color, bool on)
        {
            var g = _target.ModeParts[mode].Grad;
            var lead = _target.Decal(mode, color);
            if (g == null || lead == null) return;
            HairColorCore.SetActiveWithUndo(lead.gameObject, !on);
            HairColorCore.SetActiveWithUndo(g.Wrappers[color], on);
            HairColorCore.SetColoringMode(_target, mode); // _Grad の親のオン・オフもそろえるため
        }
    }
}
#endif
#endif
