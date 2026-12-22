#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AtelierCloveria.CustomHairColorTool
{
    public sealed partial class CustomHairColorToolWindow
    {
        [SerializeField] List<PartState> _palettePartStates = new List<PartState>();
        [SerializeField] List<GradState> _paletteGradStates = new List<GradState>();
        [SerializeField] bool _paintDefault;
        [System.NonSerialized] bool _paintWholePart;
        const string PaintWholePartKey = ToolInfo.ToolName + ".PaintWholePart";
        int[] _paletteCounts = new int[0];
        VisualElement _paletteStrandBox;
        Label _paletteRemove;
        Label _paletteScopeStrand, _paletteScopePart;
        Label _paletteFromSingle, _paletteFromTwoTone, _paletteFromGradient;
        readonly List<int> _paletteHoverIslands = new List<int>();
        object _paletteHoverOf;
        int _paletteHoverAt = -1;
        bool _paletteHoverWhole;

        PartState ExtraState(int index)
        {
            var i = index - PartsPerMode;
            if (_palettePartStates == null) _palettePartStates = new List<PartState>();
            while (_palettePartStates.Count <= i) _palettePartStates.Add(new PartState());
            if (_palettePartStates[i] == null) _palettePartStates[i] = new PartState();
            return _palettePartStates[i];
        }

        GradState ExtraGrad(int color)
        {
            var i = color - PartsPerMode;
            if (_paletteGradStates == null) _paletteGradStates = new List<GradState>();
            while (_paletteGradStates.Count <= i) _paletteGradStates.Add(new GradState());
            if (_paletteGradStates[i] == null) _paletteGradStates[i] = new GradState();
            return _paletteGradStates[i];
        }

        void PutState(int index, PartState st)
        {
            State(ColoringMode.Mesh, index);
            if (index >= PartsPerMode) _palettePartStates[index - PartsPerMode] = st;
            else _partStates[(int)ColoringMode.Mesh * PartsPerMode + index] = st;
        }

        void PutGrad(int color, GradState g)
        {
            Grad(ColoringMode.Mesh, color);
            if (color >= PartsPerMode) _paletteGradStates[color - PartsPerMode] = g;
            else _gradStates[(int)ColoringMode.Mesh * PartsPerMode + color] = g;
        }

        internal static System.Func<string, string, string, string, bool> ConfirmDialog = EditorUtility.DisplayDialog;

        int ColorSlots(ColoringMode mode) => mode == ColoringMode.Mesh && HairColorCore.CanAddMeshColors(_target) ? _target.DecalCount(mode) : Mathf.Min(_target.DecalCount(mode), PartsPerMode);

        bool PaletteOn => _target != null && _target.IsValid && _customOn && _mode == ColoringMode.Mesh && HairColorCore.CanAddMeshColors(_target);

        bool PalettePaint => PaletteOn && CurrentPins != null;

        int PaletteColors => _target.DecalCount(ColoringMode.Mesh);

        bool IsAddedIndex(int index) => CurrentPins != null && CurrentPins.Added.Any(a => a.Index == index);

        bool WholePart => _paintWholePart && PalettePaint;

        int PaintColor => _paintDefault ? -1 : PaintPick ? 0 : _partIndex;

        string PaintLabel(int color) => color < 0 ? NoneLabel : IsGradientMode ? ColoringModes.Get(_mode).Label : PartLabel(_mode, color);

        void RefreshPalettePick(StrandColorPins ps)
        {
            _paletteCounts = _mode == ColoringMode.Mesh && HairColorCore.CanAddMeshColors(_target) ? HairColorCore.CountPaletteStrands(ps, PaletteColors) : new int[0];
            if (_pickGlowTarget != null && _pickGlowTarget.Custom == _target.Custom) _pickGlowTarget = _target;
            if (!_pickDiffers && HairColorCore.AnyAddedPinOn(ps)) _pickDiffers = true;
            RefreshBaselinePick(ps);
        }

        static Color ShiftedColor(PartState from)
        {
            Color.RGBToHSV(from.Color, out _, out var s, out var v);
            if (s < 0.1f)
            {
                s = 0.45f;
                v = Mathf.Clamp(v, 0.35f, 0.9f);
            }
            var c = Color.HSVToRGB(Mathf.Repeat(from.Hue + 0.1f, 1f), s, v);
            c.a = 1f;
            return c;
        }

        void AddPaletteColor()
        {
            if (!PaletteOn) return;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            var group = Undo.GetCurrentGroup();
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            var from = State(_mode, _partIndex);
            var color = ShiftedColor(from);
            var blend = HairColorCore.GetDecalBlendMode(_target.Decal(ColoringMode.Mesh, 0));
            var index = HairColorCore.AddMeshColor(_target, color, blend);
            if (index >= 0)
            {
                var st = new PartState { Color = color, BlendKey = blend };
                Color.RGBToHSV(color, out st.Hue, out _, out _);
                PutState(index, st);
                PutGrad(index, new GradState());
                _partIndex = index;
                _stopIndex = 0;
                _paintDefault = false;
                _freshAdded.Add(index);
            }
            Undo.CollapseUndoOperations(group);
            SceneView.RepaintAll();
            Refresh();
        }

        void RemovePaletteColor()
        {
            var index = _partIndex;
            if (!PaletteOn || !IsAddedIndex(index)) return;
            _freshAdded.Clear();
            var count = PaletteColors;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            var group = Undo.GetCurrentGroup();
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            if (_pickGlowSide == index && _pickGlowMode == (int)ColoringMode.Mesh) ResumePickGlow();
            else if (_pickGlowSide > index && _pickGlowMode == (int)ColoringMode.Mesh) _pickGlowSide--;
            HairColorCore.RemoveMeshColor(_target, index);
            if (_pickGlowSide >= 0 && _pickGlowMode == (int)ColoringMode.Mesh)
            {
                var fresh = HairColorCore.FindColoringProduct(_target.Custom);
                HairColorCore.ForgetAllGlowPauses();
                if (fresh != null && fresh.Has(ColoringMode.Mesh)) HairColorCore.SetGlowPaused(fresh.ModeParts[ColoringMode.Mesh].Glow, true, _pickGlowSide);
            }
            for (var i = index; i < count - 1; i++)
            {
                PutState(i, State(ColoringMode.Mesh, i + 1));
                PutGrad(i, Grad(ColoringMode.Mesh, i + 1));
            }
            PutState(count - 1, new PartState());
            PutGrad(count - 1, new GradState());
            _partIndex = index - 1;
            _stopIndex = 0;
            Undo.CollapseUndoOperations(group);
            SceneView.RepaintAll();
            Refresh();
        }

        void RemovePaletteColors()
        {
            if (!HairColorCore.CanAddMeshColors(_target)) return;
            if (_target.ModeParts[ColoringMode.Mesh].Pins.Added.Count > 0)
            {
                HairColorCore.RemoveAllMeshColors(_target);
                _palettePartStates.Clear();
                _paletteGradStates.Clear();
                _target = HairColorCore.FindColoringProduct(_target.Custom) ?? _target;
            }
            var ps = _target.ModeParts[ColoringMode.Mesh].Pins;
            if (ps.ColorCount < 3) HairColorCore.ResetStrandColors(ps, PinOriginals);
        }

        bool FromSingleAvailable => _target != null && _target.IsValid && _customOn && _mode == ColoringMode.Default && HairColorCore.CanAddMeshColors(_target) && !_target.ModeParts[ColoringMode.Mesh].Pins.PresetsShare;

        void MoveSingleToMesh()
        {
            if (!FromSingleAvailable) return;
            if (!ConfirmOverwrite(ColoringMode.Mesh)) return;
            var singleName = Baseline(ColoringMode.Default)?.BaseName;
            Undo.IncrementCurrentGroup();
            var fromDefault = InDefaultSession;
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            var group = Undo.GetCurrentGroup();
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            StopPicking();
            RemovePaletteColors();
            var src = State(ColoringMode.Default, 0);
            var mt = _target.ModeParts[ColoringMode.Mesh];
            if (HairColorCore.IsPerColorGradientOn(mt.Grad, 0)) SetColorGradNodes(ColoringMode.Mesh, 0, false);
            foreach (var d in WithFollowers(ColoringMode.Mesh, mt.Decals[0]))
            {
                HairColorCore.SetDecalColor(d, src.Color, src.Clear);
                HairColorCore.SetDecalBlendMode(d, src.BlendKey);
            }
            var st = State(ColoringMode.Mesh, 0);
            st.Color = src.Color;
            st.Hue = src.Hue;
            st.BlendKey = src.BlendKey;
            st.Clear = src.Clear;
            HairColorCore.PaintAllStrandsFromSingle(mt.Pins, _target.Has(ColoringMode.Default) ? _target.ModeParts[ColoringMode.Default].Pins : null);
            var lit = HairColorCore.IsColorGlowOn(_target);
            if (mt.Glow != null) HairColorCore.SetGlowingColorIndex(_target, ColoringMode.Mesh, -1);
            if (lit) HairColorCore.SetColorGlowColors(_target, ColoringMode.Mesh, null);
            if (mt.Decals.Count > 1 && mt.Decals[1] != null && (HairColorCore.IsDecalColorless(mt.Decals[1]) || ColorEquals(HairColorCore.GetDecalColor(mt.Decals[1]), src.Color)))
            {
                var c2 = ShiftedColor(src);
                if (HairColorCore.IsPerColorGradientOn(mt.Grad, 1)) SetColorGradNodes(ColoringMode.Mesh, 1, false);
                foreach (var d in WithFollowers(ColoringMode.Mesh, mt.Decals[1])) HairColorCore.SetDecalColor(d, c2, false);
                var st2 = State(ColoringMode.Mesh, 1);
                st2.Color = c2;
                Color.RGBToHSV(c2, out st2.Hue, out _, out _);
                st2.Clear = false;
            }
            _mode = ColoringMode.Mesh;
            _partIndex = mt.Decals.Count > 1 ? 1 : 0;
            _stopIndex = 0;
            _paintDefault = false;
            _paintWholePart = true;
            SessionState.SetBool(PaintWholePartKey, true);
            HairColorCore.SetColoringMode(_target, ColoringMode.Mesh);
            if (fromDefault && !_defaultStarted.Contains((int)ColoringMode.Mesh)) _defaultStarted.Add((int)ColoringMode.Mesh);
            RecordBaseline(ColoringMode.Mesh, singleName);
            Undo.CollapseUndoOperations(group);
            SceneView.RepaintAll();
            Refresh();
        }

        bool FromTwoToneAvailable => _target != null && _target.IsValid && _customOn && _mode == ColoringMode.TwoTone && _target.Has(ColoringMode.TwoTone) && HairColorCore.CanAddMeshColors(_target)
                                     && (_target.ModeParts[ColoringMode.TwoTone].Pins == null || _target.ModeParts[ColoringMode.TwoTone].Pins.ColorCount <= 2);

        bool FromGradientAvailable
        {
            get
            {
                if (_target == null || !_target.IsValid || !_customOn || _mode != ColoringMode.Gradation || !_target.Has(ColoringMode.Gradation) || !HairColorCore.CanAddMeshColors(_target)) return false;
                var mg = _target.ModeParts[ColoringMode.Mesh].Grad;
                if (mg == null || mg.ColorCount == 0) return false;
                var names = new HashSet<string>(_target.ModeParts[ColoringMode.Gradation].Decals.Where(d => d != null).Select(d => d.name));
                return mg.Decals[0].Any(d => d != null && names.Contains(d.name));
            }
        }

        void MoveGradientToMesh()
        {
            if (!FromGradientAvailable) return;
            if (!ConfirmOverwrite(ColoringMode.Mesh)) return;
            var gradName = Baseline(ColoringMode.Gradation)?.BaseName;
            Undo.IncrementCurrentGroup();
            var fromDefault = InDefaultSession;
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            var group = Undo.GetCurrentGroup();
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            StopPicking();
            RemovePaletteColors();
            var gm = _target.ModeParts[ColoringMode.Gradation];
            var mt = _target.ModeParts[ColoringMode.Mesh];
            var gs = Grad(ColoringMode.Gradation, 0);
            var gd = Grad(ColoringMode.Mesh, 0);
            gd.Three = gs.Three;
            gd.Split = gs.Split;
            gd.Split1 = gs.Split1;
            gd.Split2 = gs.Split2;
            gd.MiddleKnown = true;
            for (var i = 0; i < 3; i++)
            {
                var a = State(ColoringMode.Gradation, i);
                var b = gd.Stop(i);
                b.Color = a.Color;
                b.Hue = a.Hue;
                b.BlendKey = a.BlendKey;
                b.Clear = a.Clear;
            }
            if (!HairColorCore.IsPerColorGradientOn(mt.Grad, 0)) SetColorGradNodes(ColoringMode.Mesh, 0, true);
            var missed = 0;
            foreach (var d in mt.Grad.Decals[0])
            {
                if (d == null) continue;
                var s = gm.Decals.FirstOrDefault(x => x != null && x.name == d.name);
                if (s == null)
                {
                    missed++;
                    continue;
                }
                if (HairColorCore.IsDecalFlipped(d, _target.Avatar) != HairColorCore.IsDecalFlipped(s, _target.Avatar)) HairColorCore.FlipDecal(d);
                HairColorCore.SetDecalGradientRaw(d, HairColorCore.GetDecalGradientRaw(s));
                HairColorCore.SetDecalBlendMode(d, HairColorCore.GetDecalBlendMode(s));
            }
            var root = gd.Stop(0);
            var st = State(ColoringMode.Mesh, 0);
            st.Color = root.Color;
            st.Hue = root.Hue;
            st.BlendKey = root.BlendKey;
            st.Clear = root.Clear;
            foreach (var d in WithFollowers(ColoringMode.Mesh, mt.Decals[0]))
            {
                HairColorCore.SetDecalColor(d, root.Color, root.Clear);
                HairColorCore.SetDecalBlendMode(d, root.BlendKey);
            }
            if (mt.Decals.Count > 1 && mt.Decals[1] != null && (HairColorCore.IsDecalColorless(mt.Decals[1]) || ColorEquals(HairColorCore.GetDecalColor(mt.Decals[1]), root.Color)))
            {
                var c2 = ShiftedColor(root);
                if (HairColorCore.IsPerColorGradientOn(mt.Grad, 1)) SetColorGradNodes(ColoringMode.Mesh, 1, false);
                foreach (var d in WithFollowers(ColoringMode.Mesh, mt.Decals[1])) HairColorCore.SetDecalColor(d, c2, false);
                var st2 = State(ColoringMode.Mesh, 1);
                st2.Color = c2;
                Color.RGBToHSV(c2, out st2.Hue, out _, out _);
                st2.Clear = false;
            }
            HairColorCore.PaintAllStrandsFromSingle(mt.Pins, gm.Pins);
            var lit = HairColorCore.IsColorGlowOn(_target);
            if (mt.Glow != null) HairColorCore.SetGlowingColorIndex(_target, ColoringMode.Mesh, -1);
            if (lit) HairColorCore.SetColorGlowColors(_target, ColoringMode.Mesh, new[] { 0 });
            _mode = ColoringMode.Mesh;
            _partIndex = 0;
            _stopIndex = 0;
            _paintDefault = false;
            _rowFolded = false;
            HairColorCore.SetColoringMode(_target, ColoringMode.Mesh);
            if (fromDefault && !_defaultStarted.Contains((int)ColoringMode.Mesh)) _defaultStarted.Add((int)ColoringMode.Mesh);
            RecordBaseline(ColoringMode.Mesh, gradName);
            Undo.CollapseUndoOperations(group);
            if (missed > 0) SetPickMessage("名前の合わないパーツ " + missed + " 個は、グラデーションを写せませんでした。");
            SceneView.RepaintAll();
            Refresh();
        }

        void MoveTwoToneToMesh()
        {
            if (!FromTwoToneAvailable) return;
            if (!ConfirmOverwrite(ColoringMode.Mesh)) return;
            var twoName = Baseline(ColoringMode.TwoTone)?.BaseName;
            Undo.IncrementCurrentGroup();
            var fromDefault = InDefaultSession;
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            var group = Undo.GetCurrentGroup();
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            StopPicking();
            RemovePaletteColors();
            var two = _target.ModeParts[ColoringMode.TwoTone];
            var mt = _target.ModeParts[ColoringMode.Mesh];
            for (var c = 0; c < 2 && c < mt.Decals.Count && c < two.Decals.Count; c++) CopyColorAcross(ColoringMode.TwoTone, ColoringMode.Mesh, c);
            var cut = HairColorCore.PaintStrandsFromTwoTone(mt.Pins, two.Pins, out var missed);
            var k = two.Glow != null && !HairColorCore.IsColorGlowOn(_target) ? HairColorCore.GetGlowingColorIndex(two.Glow) : -1;
            if (mt.Glow != null)
            {
                if (k >= 0 && k < mt.Glow.Decals.Length)
                {
                    var light = HairColorCore.GetGlowColor(two.Glow);
                    HairColorCore.SetGlowingColorIndex(_target, ColoringMode.Mesh, k);
                    HairColorCore.SetGlowColor(mt.Glow, light);
                    CopyGlowSetting(two.Glow, mt.Glow);
                }
                else if (!HairColorCore.IsColorGlowOn(_target)) HairColorCore.SetGlowingColorIndex(_target, ColoringMode.Mesh, -1);
            }
            GlowOwnColor(ColoringMode.Mesh);
            _glowOwnColor[(int)ColoringMode.Mesh] = GlowOwnColor(ColoringMode.TwoTone);
            _mode = ColoringMode.Mesh;
            _partIndex = 0;
            _stopIndex = 0;
            _paintDefault = false;
            HairColorCore.SetColoringMode(_target, ColoringMode.Mesh);
            if (fromDefault && !_defaultStarted.Contains((int)ColoringMode.Mesh)) _defaultStarted.Add((int)ColoringMode.Mesh);
            RecordBaseline(ColoringMode.Mesh, twoName);
            Undo.CollapseUndoOperations(group);
            var moved = new List<string>();
            if (cut > 0) moved.Add("真ん中で分かれる毛束 " + cut + " 本");
            if (missed > 0) moved.Add("位置の合わない毛束 " + missed + " 本");
            if (moved.Count > 0) SetPickMessage(string.Join("と、", moved) + "は1色目になりました。");
            SceneView.RepaintAll();
            Refresh();
        }

        void CopyColorAcross(ColoringMode from, ColoringMode to, int c)
        {
            var fm = _target.ModeParts[from];
            var tm = _target.ModeParts[to];
            var src = State(from, c);
            var st = State(to, c);
            st.Color = src.Color;
            st.Hue = src.Hue;
            st.BlendKey = src.BlendKey;
            st.Clear = src.Clear;
            var gs = Grad(from, c);
            var gd = Grad(to, c);
            gd.Three = gs.Three;
            gd.Split = gs.Split;
            gd.Split1 = gs.Split1;
            gd.Split2 = gs.Split2;
            gd.MiddleKnown = gs.MiddleKnown;
            for (var i = 0; i < 3; i++)
            {
                var a = gs.Stop(i);
                var b = gd.Stop(i);
                b.Color = a.Color;
                b.Hue = a.Hue;
                b.BlendKey = a.BlendKey;
                b.Clear = a.Clear;
            }
            var on = HairColorCore.IsPerColorGradientOn(fm.Grad, c) && tm.Grad != null && c < tm.Grad.ColorCount;
            if (on)
            {
                if (!HairColorCore.IsPerColorGradientOn(tm.Grad, c)) SetColorGradNodes(to, c, true);
                var srcDecals = fm.Grad.Decals[c];
                var dstDecals = tm.Grad.Decals[c];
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
                var root = gd.Stop(0);
                st.Color = root.Color;
                st.Hue = root.Hue;
                st.BlendKey = root.BlendKey;
                st.Clear = root.Clear;
            }
            else if (HairColorCore.IsPerColorGradientOn(tm.Grad, c)) SetColorGradNodes(to, c, false);
            foreach (var d in WithFollowers(to, tm.Decals[c]))
            {
                HairColorCore.SetDecalColor(d, st.Color, st.Clear);
                HairColorCore.SetDecalBlendMode(d, st.BlendKey);
            }
        }

        static void CopyGlowSetting(GlowParts from, GlowParts to)
        {
            if (from == null || to == null || from.Setting == null || to.Setting == null) return;
            Undo.RecordObject(to.Setting, HairColorCore.UndoLabel);
            to.Setting.Strength = from.Setting.Strength;
            to.Setting.FlowOn = from.Setting.FlowOn;
            to.Setting.FlowReverse = from.Setting.FlowReverse;
            to.Setting.FlowSpeed = from.Setting.FlowSpeed;
            if (from.Setting.FlowMask != null)
            {
                to.Setting.FlowMask = from.Setting.FlowMask;
                to.Setting.FlowMaskTiling = from.Setting.FlowMaskTiling;
                to.Setting.PatternScale = from.Setting.PatternScale;
            }
            EditorUtility.SetDirty(to.Setting);
            PrefabUtility.RecordPrefabInstancePropertyModifications(to.Setting);
            HairColorCore.CopyWave(from, to);
        }

        void SetPaintScope(bool wholePart)
        {
            if (_paintWholePart == wholePart) return;
            _paintWholePart = wholePart;
            SessionState.SetBool(PaintWholePartKey, wholePart);
            _paletteHoverOf = null;
            SceneView.RepaintAll();
        }

        PickResult PaintAt(Ray ray)
        {
            if (!EnsurePickIslands()) return PickResult.NoPin;
            var i = StrandPicker.RaycastStrand(_pickIslands, ray, out _);
            if (i < 0) return PickResult.NoChange;
            return PaintIslandAt(i);
        }

        string PartNameAt(int islandIndex)
        {
            var ps = _pickMatchedTo;
            var isl = _pickIslands[islandIndex];
            var part = isl.Pairs.Count > 0 ? HairColorCore.PartOf(ps, ps.Pairs[isl.Pairs[0]]) : null;
            if (part != null) return part.Substring("Part_".Length);
            return isl.Renderer != null ? isl.Renderer.name : "";
        }

        List<int> PaintPairs(int islandIndex)
        {
            var isl = _pickIslands[islandIndex];
            if (WholePart && isl.Pairs.Count > 0)
            {
                var ps = _pickMatchedTo;
                var part = HairColorCore.PartOf(ps, ps.Pairs[isl.Pairs[0]]);
                if (part != null) return Enumerable.Range(0, ps.Pairs.Count).Where(k => HairColorCore.PartOf(ps, ps.Pairs[k]) == part).ToList();
                var r = isl.Renderer;
                return _pickIslands.Where(x => x.Renderer == r).SelectMany(x => x.Pairs).Distinct().ToList();
            }
            return isl.Pairs.ToList();
        }

        PickResult PaintIslandAt(int islandIndex)
        {
            var ps = _pickMatchedTo;
            if (ps == null || ps != CurrentPins || _pickIslands == null || islandIndex < 0 || islandIndex >= _pickIslands.Count) return PickResult.NoPin;
            var isl = _pickIslands[islandIndex];
            var name = isl.Pairs.Count > 0 ? ps.Pairs[isl.Pairs[0]].Name : isl.Renderer != null ? isl.Renderer.name : "";
            var pairs = PaintPairs(islandIndex);
            var where = name;
            if (WholePart && isl.Pairs.Count > 0) where = PartNameAt(islandIndex) + " の毛束 " + pairs.Count(k => !ps.Pairs[k].IsCut) + " 本";
            var color = PaintColor;
            if (!RowPaintable(color))
            {
                SetPickMessage("この商品では、この色は塗り分けに使えません。");
                SceneView.RepaintAll();
                Repaint();
                return PickResult.NoPin;
            }
            if (!WholePart && pairs.Any(k => ps.Pairs[k].IsCut))
            {
                SetPickMessage(name + "：この毛束は真ん中で分かれる毛束なので、ここでは変えられません。");
                SceneView.RepaintAll();
                Repaint();
                return PickResult.Cut;
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            var group = Undo.GetCurrentGroup();
            var skipped = 0;
            var result = ps.Kind == PinKind.Paint ? PaintOnOff(ps, pairs, color >= 0) : HairColorCore.PaintStrandColor(ps, pairs, color, out skipped);
            Undo.CollapseUndoOperations(group);
            ScenePaletteWrote(group, result == PickResult.Changed);

            var skipText = "";
            if (skipped > 0 && WholePart) skipText = "（真ん中で分かれる毛束 " + skipped + " 本はそのまま）";
            switch (result)
            {
                case PickResult.Cut:
                    SetPickMessage(name + "：この毛束は真ん中で分かれる毛束なので、ここでは変えられません。");
                    break;
                case PickResult.NoPin:
                    SetPickMessage("この毛束の目印が見つかりません（ポーズ・シェイプキーを初期に戻してから、もう一度「髪をクリックして塗る」を押してください）。");
                    break;
                case PickResult.NoChange:
                    SetPickMessage(where + "：" + (ps.Kind == PinKind.Paint && color >= 0 ? "もう塗ってあります" : "もう" + PaintLabel(color) + "になっています") + skipText + "。");
                    break;
                default:
                    SetPickMessage(where + "：" + (ps.Kind == PinKind.Paint && color >= 0 ? "塗りました" : PaintLabel(color) + "にしました") + skipText + "（Ctrl+Z で戻せます）。");
                    _strandNoticePending = ColoringModes.Get(_mode).Label + "の塗り分け";
                    break;
            }
            SceneView.RepaintAll();
            Refresh();
            Repaint();
            return result;
        }

        bool RowPaintable(int color)
        {
            var ps = CurrentPins;
            return ps == null || color < 0 || ps.Kind == PinKind.Paint || color < ps.ColorCount || ps.Added.Any(a => a.Index == color);
        }

        PickResult PaintOnOff(StrandColorPins ps, List<int> pairs, bool on)
        {
            var first = pairs.Select(k => ps.Pairs[k]).FirstOrDefault(p => p.A.Count > 0);
            if (first == null) return PickResult.NoPin;
            if (first.OnA == on) return PickResult.NoChange;
            return HairColorCore.ToggleStrandColor(ps, pairs, false, out _, PinOriginals);
        }

        string PaletteHoverText()
        {
            var ps = _pickMatchedTo;
            if (ps == null || ps != CurrentPins || _pickIslands == null || _pickHover < 0 || _pickHover >= _pickIslands.Count) return null;
            var isl = _pickIslands[_pickHover];
            if (isl.Pairs.Count == 0) return (isl.Renderer != null ? isl.Renderer.name : "") + "（この毛束の目印が見つかりません。ポーズ・シェイプキーを初期に戻してください）";
            var p = ps.Pairs[isl.Pairs[0]];
            if (WholePart)
            {
                var pairs = PaintPairs(_pickHover);
                return PartNameAt(_pickHover) + " の毛束 " + pairs.Count(k => !ps.Pairs[k].IsCut) + " 本（クリックで " + PaintLabel(PaintColor) + "）";
            }
            if (isl.Pairs.Any(i => ps.Pairs[i].IsCut)) return p.Name + "（真ん中で分かれる毛束。変えられません）";
            if (ps.Kind == PinKind.Paint) return p.Name + (p.OnA ? "（いま 塗ってあります" : "（いま " + NoneLabel) + (PaintColor >= 0 ? " → クリックすると塗ります）" : " → クリックで" + NoneLabel + "）");
            return p.Name + "（いま " + PaintLabel(HairColorCore.PaletteColorOf(ps, p)) + " → クリックで " + PaintLabel(PaintColor) + "）";
        }

        void PaletteSceneLines(System.Action<string> line)
        {
            line(_paintDefault
                ? NoneLabel + "に戻しています。髪をクリック（Esc で完了）"
                : PaintPick ? "塗っています。髪をクリック（Esc で完了）" : PaintLabel(PaintColor) + "で塗っています。髪をクリック（Esc で完了）");
            if (PalettePaint) line("広さ：" + (_paintWholePart ? "パーツ全部" : "毛束1本"));
        }

        void DrawPickHover(SceneView sv)
        {
            if (_pickIslands == null || _pickHover < 0 || _pickHover >= _pickIslands.Count) return;
            var c = new Color(1f, 0.9f, 0f, PalettePaint ? 0.5f : 0.8f);
            var cam = sv.camera.transform.position;
            if (PalettePaint && _paintWholePart)
            {
                DrawPartHover(c, cam);
                return;
            }
            StrandPicker.DrawStrandOutline(_pickIslands[_pickHover], c, cam);
        }

        void DrawPartHover(Color c, Vector3 cam)
        {
            if (_paletteHoverOf != _pickIslands || _paletteHoverAt != _pickHover || _paletteHoverWhole != _paintWholePart)
            {
                _paletteHoverOf = _pickIslands;
                _paletteHoverAt = _pickHover;
                _paletteHoverWhole = _paintWholePart;
                _paletteHoverIslands.Clear();
                var isl = _pickIslands[_pickHover];
                if (isl.Pairs.Count == 0) _paletteHoverIslands.Add(_pickHover);
                else
                {
                    var pairs = new HashSet<int>(PaintPairs(_pickHover));
                    for (var i = 0; i < _pickIslands.Count; i++) if (_pickIslands[i].Pairs.Any(pairs.Contains)) _paletteHoverIslands.Add(i);
                }
            }
            foreach (var i in _paletteHoverIslands) if (i < _pickIslands.Count) StrandPicker.DrawStrandOutline(_pickIslands[i], c, cam);
        }

        void SyncPaletteParts()
        {
            Show(_paletteRemove, PaletteOn && IsAddedIndex(_partIndex));
            Show(_paletteFromSingle, FromSingleAvailable);
            Show(_paletteFromTwoTone, FromTwoToneAvailable);
            Show(_paletteFromGradient, FromGradientAvailable);
            SyncColorExtras();
        }

        VisualElement BuildFromSingle()
        {
            _fromSingleBox = new VisualElement();
            _paletteFromSingle = MakeButton("一部だけ色を変える", null, OnFromSingleClicked);
            _paletteFromSingle.style.display = DisplayStyle.None;
            _fromSingleBox.Add(_paletteFromSingle);
            _paletteFromTwoTone = MakeButton("メッシュに移して色を足す", null, OnFromTwoToneClicked);
            _paletteFromGradient = MakeButton("メッシュに移して色を足す", null, OnFromGradientClicked);
            _paletteFromGradient.style.display = DisplayStyle.None;
            _fromSingleBox.Add(_paletteFromGradient);
            _paletteFromTwoTone.style.display = DisplayStyle.None;
            _fromSingleBox.Add(_paletteFromTwoTone);
            return _fromSingleBox;
        }

        VisualElement BuildPaletteStrand()
        {
            var box = new VisualElement();
            box.Add(GlowLabel("塗る広さ"));
            var scope = Pills();
            var pills = scope.Q(className: "chct-pills");
            _paletteScopeStrand = new Label("毛束1本");
            _paletteScopePart = new Label("パーツ全部");
            foreach (var p in new[] { _paletteScopeStrand, _paletteScopePart })
            {
                var whole = p == _paletteScopePart;
                p.AddToClassList("chct-pill");
                p.AddToClassList(HeadingClass);
                p.AddManipulator(new Clickable(() => OnPaintScopeClicked(whole)));
                pills.Add(p);
            }
            box.Add(scope);
            box.style.display = DisplayStyle.None;
            _paletteStrandBox = box;
            return box;
        }

        void SyncPaletteStrand()
        {
            var on = PalettePaint;
            Show(_paletteStrandBox, on);
            if (!on) return;
            _paletteScopeStrand.EnableInClassList("is-selected", !_paintWholePart);
            _paletteScopePart.EnableInClassList("is-selected", _paintWholePart);
        }

        void OnPaletteAddClicked()
        {
            if (_target == null || !_target.IsValid || !_customOn) return;
            AddPaletteColor();
            SyncUI(false);
            MarkImguiDirty();
        }

        void OnPaletteRemoveClicked()
        {
            if (_target == null || !_target.IsValid || !_customOn) return;
            RemovePaletteColor();
            SyncUI(false);
            MarkImguiDirty();
        }

        void OnFromGradientClicked()
        {
            if (_target == null || !_target.IsValid || !_customOn) return;
            MoveGradientToMesh();
            SyncUI(false);
            MarkImguiDirty();
        }

        void OnFromTwoToneClicked()
        {
            if (_target == null || !_target.IsValid || !_customOn) return;
            MoveTwoToneToMesh();
            SyncUI(false);
            MarkImguiDirty();
        }

        void OnFromSingleClicked()
        {
            if (_target == null || !_target.IsValid || !_customOn) return;
            MoveSingleToMesh();
            SyncUI(false);
            MarkImguiDirty();
        }

        void OnPaintScopeClicked(bool wholePart)
        {
            if (_target == null || !_target.IsValid || !_customOn) return;
            SetPaintScope(wholePart);
            SyncUI(false);
        }
    }
}
#endif
#endif
