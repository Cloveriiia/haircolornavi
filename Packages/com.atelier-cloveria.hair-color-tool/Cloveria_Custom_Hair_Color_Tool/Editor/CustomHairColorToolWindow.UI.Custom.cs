#if UNITY_EDITOR
// versionDefines では「無いとき」のシンボルを作れないため、PRESENT の裏返しで作る
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AtelierCloveria.CustomHairColorTool
{
    // Custom がオフの間は最初の画面だけ（タブを見ただけでは何も書かない）
    public sealed partial class CustomHairColorToolWindow
    {
        VisualElement _gateCard, _customContent;
        Label _gateStart, _gateDefault, _gateContinue;
        VisualElement _modesHost, _partsHost;
        readonly List<KeyValuePair<ColoringMode, VisualElement>> _modeEls = new List<KeyValuePair<ColoringMode, VisualElement>>();
        readonly List<KeyValuePair<int, VisualElement>> _partEls = new List<KeyValuePair<int, VisualElement>>();
        readonly List<VisualElement> _partDots = new List<VisualElement>();
        readonly List<KeyValuePair<int, Label>> _partCounts = new List<KeyValuePair<int, Label>>();
        readonly List<KeyValuePair<int, Label[]>> _partTags = new List<KeyValuePair<int, Label[]>>();
        readonly List<KeyValuePair<int, Label>> _partArrows = new List<KeyValuePair<int, Label>>();
        readonly List<KeyValuePair<int, Label>> _glowListButtons = new List<KeyValuePair<int, Label>>();
        VisualElement _customTabsRow, _modeCard, _glowListCard, _glowListRows, _sceneDarkRow;
        Label _customTabPaint, _customTabGlow, _glowAllButton;
        bool _glowTab, _rowFolded;
        string _sigGlowList;
        VisualElement _colorCard, _panelColor, _panelGlow, _strandPanel, _strandFoot, _openBox, _openColor, _noneRow;
        Label _noneRowNote;
        VisualElement _gradHead, _gradPartsBox;
        VisualElement _gradBody, _gradBarFrame, _gradBar, _gradPartsRow, _gradPickBar;
        Label _gradPickSame, _gradPickApply;
        bool _gradPickMode;
        readonly HashSet<net.rs64.TexTransTool.Decal.SingleGradationDecal> _gradPicked = new HashSet<net.rs64.TexTransTool.Decal.SingleGradationDecal>();
        Label _gradCount2, _gradCount3, _gradPartsFold, _gradCopy, _gradEven, _gradSameColors;
        bool _gradPartsOpen;
        readonly VisualElement[] _gradMarks = new VisualElement[2];
        readonly Label[] _gradMarkPcts = new Label[2];
        int _dragMark = -1; // −1＝なし
        int _lastMark = 1; // 3色で印が近いとき、こちらの%だけ出す
        readonly VisualElement[] _gradStops = new VisualElement[3];
        readonly PaintBox[] _gradStopPaints = new PaintBox[3];
        readonly List<KeyValuePair<int, VisualElement>> _gradPartEls = new List<KeyValuePair<int, VisualElement>>();
        Label _strandStart, _strandMessage, _strandReset;
        string _sigGate, _sigModes, _sigModeState, _sigParts, _sigPartState, _sigStrips, _sigGradParts, _sigGradBar;

        void ResetCustomSignatures()
        {
            _sigGate = _sigModes = _sigModeState = _sigParts = _sigPartState = _sigStrips = _sigGradParts = _sigGradBar = null;
        }

        VisualElement BuildCustomTab()
        {
            var root = new VisualElement();
            root.AddToClassList("chct-custom");

            _gateCard = Card(null);
            _gateCard.AddToClassList("chct-gate");
            _gateContinue = MakeButton(UiText.GateContinue, null, OnGateContinueClicked);
            _gateCard.Add(_gateContinue);
            _gateStart = MakeButton("", "chct-btn--big", OnGateStartClicked);
            _gateCard.Add(_gateStart);
            _gateDefault = MakeButton(UiText.GateStartDefault, null, OnGateDefaultClicked);
            _gateCard.Add(_gateDefault);
            root.Add(_gateCard);

            _customContent = new VisualElement();
            root.Add(_customContent);

            _customTabsRow = new VisualElement();
            _customTabsRow.AddToClassList("chct-subtabs");
            _customTabPaint = new Label("色を塗る");
            _customTabGlow = new Label("発光させる");
            foreach (var t in new[] { _customTabPaint, _customTabGlow })
            {
                var glow = t == _customTabGlow;
                t.AddToClassList("chct-subtab");
                t.AddToClassList(HeadingClass);
                t.AddManipulator(new Clickable(() => OnCustomTabClicked(glow)));
                _customTabsRow.Add(t);
            }
            _sceneDarkRow = SwitchRow("Scene を暗くする", OnSceneDarkClicked);
            _sceneDarkRow.AddToClassList("chct-switch-row--loud");
            _sceneDarkRow.tooltip = "Scene の見た目だけ暗くします。シーンのファイル・Game・アップロードには影響しません。";
            _customContent.Add(_sceneDarkRow);
            _customContent.Add(_customTabsRow);

            _modeCard = Card(null);
            _modesHost = new VisualElement();
            _modeCard.Add(_modesHost);
            _customContent.Add(_modeCard);

            // 根元の色を押してすぐ下のリングで決められるよう、グラデの頭と色を1枚のカードに
            _colorCard = Card(null);
            _colorCard.AddToClassList("chct-grad");
            _strandPanel = BuildStrandPanel();
            _colorCard.Add(_strandPanel);
            _partsHost = new VisualElement();
            _partsHost.AddToClassList("chct-colors");
            _colorCard.Add(_partsHost);
            _openBox = new VisualElement();
            _openBox.AddToClassList("chct-open");
            _openColor = new VisualElement();
            _openBox.Add(_openColor);
            _gradHead = BuildGradHead();
            _openColor.Add(_gradHead);
            _panelColor = AddImgui(_openColor, DrawColorDecideIMGUI, "chct-color");
            _paletteRemove = MakeButton("この色を消す", null, OnPaletteRemoveClicked);
            _openColor.Add(_paletteRemove);
            _removeNote = Note("");
            _openColor.Add(_removeNote);
            _unpaintedNote = Note("まだ塗っていません。「髪をクリックして塗る」で塗れます。");
            _openColor.Add(_unpaintedNote);
            _noneRowNote = Note("髪をクリックすると、その毛束をデフォルトの髪に戻します。");
            _openBox.Add(_noneRowNote);
            _partsHost.Add(_openBox);
            _colorCard.Add(BuildFromSingle());
            _strandFoot = BuildStrandFoot();
            _colorCard.Add(_strandFoot);
            _customContent.Add(_colorCard);
            _glowListCard = BuildGlowList();
            _customContent.Add(_glowListCard);
            _panelGlow = BuildGlowPanel();
            _customContent.Add(_panelGlow);

            var back = MakeButton("「" + UiText.TabPick + "」に戻る", "chct-btn--warm", OnBackClicked);
            BreakWhenNarrow(back, "「" + UiText.TabPickHead, UiText.TabPickTail + "」に戻る");
            _customContent.Add(back);
            return root;
        }

        bool SyncCustomTab()
        {
            var gate = !_customOn;
            var changed = false;
            if (_gateCard.style.display != (gate ? DisplayStyle.Flex : DisplayStyle.None)) changed = true;
            Show(_gateCard, gate);
            Show(_customContent, !gate);
            if (gate) return SyncGate() | changed;

            var glow = CurrentGlow != null || ColorGlowSource != null;
            if (!glow) _glowTab = false;
            if (!glow && _sceneDark) SetSceneDark(false);
            Show(_sceneDarkRow, glow);
            _sceneDarkRow.EnableInClassList("is-on", _sceneDark);
            Show(_customTabsRow, glow);
            _customTabPaint.EnableInClassList("is-selected", !_glowTab);
            _customTabGlow.EnableInClassList("is-selected", _glowTab);
            if (_colorCard.style.display != (_glowTab ? DisplayStyle.None : DisplayStyle.Flex)) changed = true;
            Show(_modeCard, !_glowTab);
            Show(_colorCard, !_glowTab);
            Show(_glowListCard, _glowTab);
            Show(_panelGlow, _glowTab);
            if (_glowTab)
            {
                SyncGlowList();
                SyncGlowPanel();
                return changed;
            }
            changed |= SyncModes();
            var pins = CurrentPins != null;
            if (_strandPanel.style.display != (pins ? DisplayStyle.Flex : DisplayStyle.None)) changed = true;
            Show(_strandPanel, pins);
            Show(_strandFoot, pins);
            if (pins) SyncStrandPanel();
            changed |= SyncParts();
            changed |= SyncGradPanel();
            return changed;
        }

        // ---- 最初の画面 ----
        // デフォルトの髪・2つ以上オンは null
        PresetColor GateTile()
        {
            var selected = _tiles.Where(t => t.Selected).ToList();
            return selected.Count == 1 ? selected[0] : null;
        }

        bool SyncGate()
        {
            var tile = GateTile();
            var copyable = tile != null && HairColorCore.ColoringModeOfPresetGroup(_target, tile.GroupName).HasValue;
            var baseText = copyable ? GroupShortLabel(tile.GroupName) + "「" + tile.Label + "」" + UiText.GateStartFrom : "";
            var sig = baseText + "|" + _customDiffers + "|" + (tile != null ? tile.RelPath : "");
            if (sig == _sigGate) return false;
            _sigGate = sig;
            _gateContinue.text = _customDiffers ? UiText.GateContinue : UiText.GateContinue + UiText.GateContinueNone;
            _gateContinue.SetEnabled(_customDiffers);
            _gateContinue.EnableInClassList("chct-btn--cont", _customDiffers);
            _gateStart.text = baseText;
            Show(_gateStart, copyable);
            _gateDefault.EnableInClassList("chct-btn--big", !copyable);
            SyncGateExtras(tile, copyable);
            return true;
        }

        void OnGateStartClicked()
        {
            if (_target == null || !_target.IsValid || _customOn) return;
            StartCustomFrom(GateTile());
            SyncUI(false);
        }

        void OnGateDefaultClicked()
        {
            if (_target == null || !_target.IsValid || _customOn) return;
            StartCustomFromDefault();
            SyncUI(false);
        }

        void OnGateContinueClicked()
        {
            if (_target == null || !_target.IsValid || _customOn) return;
            ChooseCustom();
            SyncUI(false);
        }

        // ---- モード ----
        bool SyncModes()
        {
            var changed = false;
            var modes = _target.AvailableModes.ToList();
            var ms = string.Join(",", modes.Select(m => ((int)m).ToString())) + (_modesLocked ? "|" + (int)_mode : "");
            if (ms != _sigModes)
            {
                _sigModes = ms;
                _sigModeState = null;
                if (_modesLocked) BuildLockedMode();
                else BuildModes(modes);
                changed = true;
            }
            var mstate = ((int)_mode).ToString();
            if (mstate != _sigModeState)
            {
                _sigModeState = mstate;
                foreach (var kv in _modeEls) kv.Value.EnableInClassList("is-selected", kv.Key == _mode);
                changed = true;
            }
            return changed;
        }

        void BuildModes(List<ColoringMode> modes)
        {
            _modesHost.Clear();
            _modeEls.Clear();
            if (modes.Count == 0) return;
            var perRow = modes.Count >= 4 ? (modes.Count + 1) / 2 : modes.Count; // 最小幅でも文字が切れないよう4つ以上は2段
            var box = new VisualElement();
            box.AddToClassList("chct-pills-box");
            for (var start = 0; start < modes.Count; start += perRow)
            {
                var row = new VisualElement();
                row.AddToClassList("chct-pills");
                for (var k = start; k < Mathf.Min(modes.Count, start + perRow); k++)
                {
                    var m = modes[k];
                    var pill = new Label(ColoringModes.Get(m).Label);
                    pill.AddToClassList("chct-pill");
                    pill.AddToClassList(HeadingClass);
                    pill.AddManipulator(new Clickable(() => OnModeClicked(m)));
                    row.Add(pill);
                    _modeEls.Add(new KeyValuePair<ColoringMode, VisualElement>(m, pill));
                }
                box.Add(row);
            }
            _modesHost.Add(box);
        }

        void BuildLockedMode()
        {
            _modesHost.Clear();
            _modeEls.Clear();
            var name = Strong(ColoringModes.Get(_mode).Label);
            name.tooltip = UiText.ModesLocked;
            _modesHost.Add(name);
        }

        void OnModeClicked(ColoringMode m)
        {
            if (_target == null || !_target.IsValid || !_customOn || _mode == m) return;
            SetMode(m);
            SyncUI(false);
        }

        // ---- 1色目／2色目 ----
        bool SyncParts()
        {
            var changed = false;
            var parts = IsGradientMode ? new List<int> { 0 } : VisibleParts(_mode);
            var pins = CurrentPins != null;
            var ps = ((int)_mode) + ":" + string.Join(",", parts.Select(p => p.ToString())) + (PaletteOn ? ":p" : "") + (pins ? ":d" : "");
            if (ps != _sigParts)
            {
                _sigParts = ps;
                _sigPartState = null;
                _sigStrips = null;
                BuildParts(parts);
                changed = true;
            }
            var noneSel = pins && _paintDefault;
            var sel = IsGradientMode ? 0 : _partIndex;
            var pstate = sel + (noneSel ? "n" : "") + (_rowFolded ? "f" : "");
            if (pstate != _sigPartState)
            {
                _sigPartState = pstate;
                foreach (var kv in _partEls) kv.Value.EnableInClassList("is-selected", !noneSel && kv.Key == sel);
                _noneRow?.EnableInClassList("is-selected", noneSel);
                var open = noneSel ? _noneRow : _partEls.FirstOrDefault(kv => kv.Key == sel).Value;
                foreach (var kv in _partEls) kv.Value.EnableInClassList("is-open", !_rowFolded && kv.Value == open);
                _noneRow?.EnableInClassList("is-open", !_rowFolded && _noneRow == open);
                var selKey = noneSel ? -1 : sel;
                foreach (var kv in _partArrows) kv.Value.text = kv.Key == selKey && !_rowFolded ? "▾" : "▸";
                PlaceOpenBox(open);
                Show(_openBox, !_rowFolded);
                Show(_openColor, !noneSel);
                Show(_noneRowNote, noneSel);
                changed = true;
            }
            // 色が変わったときだけ描き直す（リングをドラッグしている間も追いつく）
            var cs = IsGradientMode ? StripSignature(VisibleParts(_mode)) + Grad(_mode, 0).Split.ToString("F3") + Grad(_mode, 0).Split1.ToString("F3") + Grad(_mode, 0).Split2.ToString("F3") : StripSignature(parts);
            if (cs != _sigStrips)
            {
                _sigStrips = cs;
                foreach (var d in _partDots) d.MarkDirtyRepaint();
                foreach (var kv in _partEls)
                {
                    var clear = IsGradientMode ? ModeAllNone : PartClear(_mode, kv.Key);
                    var dot = kv.Value.Q<VisualElement>(className: "chct-dot");
                    dot?.EnableInClassList("chct-dot--clear", clear);
                    kv.Value.tooltip = clear ? NoneSwatch.Label + "（" + NoneSwatch.Hint + "）" : "";
                }
            }
            SyncPartCounts(pins);
            SyncPartTags();
            SyncPaletteParts();
            return changed;
        }

        void BuildParts(List<int> parts)
        {
            foreach (var c in _partsHost.Children().ToList()) if (c != _openBox) c.RemoveFromHierarchy();
            _partEls.Clear();
            _partDots.Clear();
            _partCounts.Clear();
            _partTags.Clear();
            _partArrows.Clear();
            _rowFolded = false;
            _noneRow = null;
            var mode = _mode;
            foreach (var i in parts)
            {
                var idx = i;
                var item = IsGradientMode
                    ? PartRow(PaintLabel(idx), (r, add) => PaintGradientRow(mode, r, add), idx)
                    : PartRow(PaintLabel(idx), (r, add) => PaintPart(mode, idx, r, add), idx);
                _partEls.Add(new KeyValuePair<int, VisualElement>(idx, item));
                _partsHost.Add(item);
            }
            if (CurrentPins != null)
            {
                _noneRow = PartRow(NoneLabel, (r, add) => add(r, OriginalHairColor), -1);
                _partsHost.Add(_noneRow);
            }
            if (PaletteOn)
            {
                var plus = new VisualElement { tooltip = "色を足す" };
                plus.AddToClassList("chct-color");
                plus.AddToClassList("chct-color--add");
                var mark = new Label("＋ 色を足す");
                mark.AddToClassList("chct-color__name");
                mark.AddToClassList(HeadingClass);
                plus.Add(mark);
                plus.AddManipulator(new Clickable(OnPaletteAddClicked));
                _partsHost.Add(plus);
            }
        }

        VisualElement PartRow(string label, System.Action<Rect, System.Action<Rect, Color>> painter, int index)
        {
            var item = new VisualElement();
            item.AddToClassList("chct-color");
            var dot = new VisualElement();
            dot.AddToClassList("chct-dot");
            var paint = new PaintBox { Painter = painter };
            paint.AddToClassList("chct-fill");
            dot.Add(paint);
            item.Add(dot);
            _partDots.Add(paint);
            var name = new Label(label);
            name.AddToClassList("chct-color__name");
            name.AddToClassList(HeadingClass);
            item.Add(name);
            var count = new Label("");
            count.AddToClassList("chct-color__count");
            item.Add(count);
            _partCounts.Add(new KeyValuePair<int, Label>(index, count));
            if (index >= 0)
            {
                var grad = Tag("グラデ", () => OnGradTagClicked(index));
                item.Add(grad);
                _partTags.Add(new KeyValuePair<int, Label[]>(index, new[] { grad }));
            }
            var arrow = new Label("▸");
            arrow.AddToClassList("chct-color__arrow");
            item.Add(arrow);
            _partArrows.Add(new KeyValuePair<int, Label>(index, arrow));
            item.AddManipulator(new Clickable(() => OnPartRowClicked(index)));
            return item;
        }

        static Label Tag(string text, System.Action onClick)
        {
            var t = new Label(text);
            t.AddToClassList("chct-tag");
            t.AddToClassList(HeadingClass);
            t.AddManipulator(new Clickable(onClick));
            return t;
        }

        void PaintGradientRow(ColoringMode mode, Rect r, System.Action<Rect, Color> add)
        {
            var g = PreviewGradient(ShapeOf(mode, 0));
            Slices(r, 24, i => OverHair(g.Evaluate((i + 0.5f) / 24f)), add);
        }

        void PlaceOpenBox(VisualElement row)
        {
            if (row == null || row.parent != _partsHost) return;
            if (_partsHost.IndexOf(_openBox) == _partsHost.IndexOf(row) + 1) return;
            _openBox.PlaceInFront(row);
        }

        int RowCount(int color)
        {
            if (PaletteOn && _paletteCounts != null && _paletteCounts.Length > 0)
            {
                var at = color < 0 ? PaletteColors : color;
                return at < _paletteCounts.Length ? _paletteCounts[at] : 0;
            }
            var c = _pickCounts ?? new int[5];
            if (color < 0) return c[2];
            if (PaintPick) return c[0];
            return color == 2 ? c[4] : color < 2 ? c[color] : 0;
        }

        void SyncPartCounts(bool pins)
        {
            foreach (var kv in _partCounts)
            {
                var on = pins && RowPaintable(kv.Key);
                kv.Value.text = on ? RowCount(kv.Key) + " 本" : "";
                Show(kv.Value, on);
            }
        }

        bool GradTagShown(int color) => !IsGradientMode && CurrentGrad != null && color < CurrentGrad.ColorCount;

        void SyncPartTags()
        {
            foreach (var kv in _partTags)
            {
                var grad = GradTagShown(kv.Key);
                Show(kv.Value[0], grad);
                kv.Value[0].EnableInClassList("is-on", grad && IsColorGradOnFor(_mode, kv.Key));
            }
        }

        void SelectRow(int index)
        {
            if (index < 0)
            {
                if (CurrentPins == null || _paintDefault) return;
                if (!_picking) Undo.RecordObject(this, HairColorCore.UndoLabel);
                _paintDefault = true;
                return;
            }
            if (_paintDefault)
            {
                if (!_picking) Undo.RecordObject(this, HairColorCore.UndoLabel);
                _paintDefault = false;
            }
            if (IsGradientMode || _partIndex == index) return;
            _codeText = null;
            GUIUtility.keyboardControl = 0;
            if (!_picking)
            {
                SetPart(index);
                return;
            }
            _partIndex = index;
            _stopIndex = 0;
            Refresh();
        }

        void OnPartRowClicked(int index)
        {
            if (_target == null || !_target.IsValid || !_customOn) return;
            var noneSel = CurrentPins != null && _paintDefault;
            var selected = index < 0 ? noneSel : !noneSel && (IsGradientMode ? index == 0 : index == _partIndex);
            if (selected)
            {
                _rowFolded = !_rowFolded;
                SyncUI(false);
                return;
            }
            _rowFolded = false;
            OnPartClicked(index);
        }

        void OnCustomTabClicked(bool glow)
        {
            if (_glowTab == glow) return;
            if (glow && _picking) StopPicking();
            _glowTab = glow;
            SyncUI(false);
        }

        VisualElement BuildGlowList()
        {
            var card = Card(null);
            _glowAllButton = MakeButton("全部発光させる", null, OnGlowAllClicked);
            card.Add(_glowAllButton);
            _glowListRows = new VisualElement();
            _glowListRows.AddToClassList("chct-colors");
            card.Add(_glowListRows);
            return card;
        }

        List<int> GlowListParts => IsGradientMode ? new List<int> { 0 } : VisibleParts(_mode);

        void SyncGlowList()
        {
            var parts = GlowListParts;
            var sig = (int)_mode + ":" + string.Join(",", parts.Select(p => p.ToString()));
            if (sig != _sigGlowList)
            {
                _sigGlowList = sig;
                _glowListRows.Clear();
                _glowListButtons.Clear();
                var mode = _mode;
                foreach (var i in parts)
                {
                    var idx = i;
                    var row = new VisualElement();
                    row.AddToClassList("chct-color");
                    row.AddToClassList("chct-glow-row");
                    var dot = new VisualElement();
                    dot.AddToClassList("chct-dot");
                    var paint = new PaintBox { Painter = IsGradientMode ? (System.Action<Rect, System.Action<Rect, Color>>)((r, add) => PaintGradientRow(mode, r, add)) : (r, add) => PaintPart(mode, idx, r, add) };
                    paint.AddToClassList("chct-fill");
                    dot.Add(paint);
                    row.Add(dot);
                    var name = new Label(PaintLabel(idx));
                    name.AddToClassList("chct-color__name");
                    name.AddToClassList(HeadingClass);
                    row.Add(name);
                    var button = MakeButton("発光させる", "chct-glow-btn", () => OnGlowTagClicked(idx));
                    row.Add(button);
                    _glowListButtons.Add(new KeyValuePair<int, Label>(idx, button));
                    _glowListRows.Add(row);
                }
            }
            var shown = 0;
            var lit = 0;
            foreach (var kv in _glowListButtons)
            {
                var on = GlowTagShown(kv.Key);
                Show(kv.Value.parent, on);
                if (!on) continue;
                shown++;
                var l = GlowTagLit(kv.Key);
                if (l) lit++;
                kv.Value.EnableInClassList("is-on", l);
                kv.Value.parent.Q<PaintBox>().MarkDirtyRepaint();
            }
            _glowAllButton.text = shown > 0 && lit == shown ? "全部の発光をやめる" : "全部発光させる";
            Show(_glowAllButton, shown >= 2);
        }

        void OnGlowAllClicked()
        {
            if (_target == null || !_target.IsValid || !_customOn) return;
            var parts = GlowListParts.Where(GlowTagShown).ToList();
            if (parts.Count == 0) return;
            if (parts.All(GlowTagLit)) TurnOffGlow();
            else if (!GlowPerColor) TurnOnColorGlow(null);
            else if (_colorGlowOn) SetColorGlowColors(parts);
            else TurnOnColorGlow(parts);
            SyncUI(false);
        }

        void OnPartClicked(int index)
        {
            if (_target == null || !_target.IsValid || !_customOn) return;
            SelectRow(index);
            SyncUI(false);
            SceneView.RepaintAll();
        }

        void OnGradTagClicked(int color)
        {
            if (_target == null || !_target.IsValid || !_customOn || !GradTagShown(color)) return;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            var group = Undo.GetCurrentGroup();
            SelectRow(color);
            _rowFolded = false;
            ToggleColorGrad(!IsColorGradOnFor(_mode, color));
            Undo.CollapseUndoOperations(group);
            SyncUI(false);
            MarkImguiDirty();
        }

        // 「デフォルトの髪」の行の丸の色
        static readonly Color OriginalHairColor = new Color32(0xC9, 0xA2, 0x7A, 0xFF);

        // PaintBox は a を 1 にして描くため、ここで混ぜる
        static Color OverHair(Color c)
        {
            var o = Color.Lerp(OriginalHairColor, c, c.a);
            o.a = 1f;
            return o;
        }

        static Gradient PreviewGradient(GradientShape s) => new Gradient
        {
            colorKeys = HairColorCore.BuildGradientColorKeys(s),
            alphaKeys = HairColorCore.BuildGradientAlphaKeys(s),
        };

        // 色ごとのグラデなら、出している所が全部無色
        bool PartClear(ColoringMode mode, int index)
        {
            if (!ColoringModes.Get(mode).IsGradient && IsColorGradOnFor(mode, index))
            {
                var s = ShapeOf(mode, index);
                return s.RootClear && s.TipClear && (!s.ThreeColors || s.MiddleClear);
            }
            return State(mode, index).Clear;
        }

        void PaintStop(int stop, Rect r, System.Action<Rect, Color> add)
        {
            var s = GradStop(_mode, GradColor, stop);
            if (s.Clear) NoneSwatch.Paint(r, add);
            else add(r, s.Color);
        }

        void PaintPart(ColoringMode mode, int index, Rect r, System.Action<Rect, Color> add)
        {
            if (!ColoringModes.Get(mode).IsGradient && IsColorGradOnFor(mode, index))
            {
                var g = PreviewGradient(DotShape(mode, index));
                Slices(r, 24, i => OverHair(g.Evaluate((i + 0.5f) / 24f)), add);
                return;
            }
            var st = State(mode, index);
            if (st.Clear) NoneSwatch.Paint(r, add);
            else add(r, st.Color);
        }

        // 位置は「色が変わる位置」で選んでいるパーツ（全部なら先頭の Decal）
        GradientShape DotShape(ColoringMode mode, int color)
        {
            var s = ShapeOf(mode, color);
            var g = Grad(mode, color);
            var decals = GradDecalsOf(mode, color);
            var sel = mode == _mode && color == GradColor ? SelectedGradDecal : null;
            var d = sel ?? decals.FirstOrDefault(x => x != null);
            if (d == null) return s;
            var p = PartShape(d, g);
            s.Split = p.Split;
            s.Split1 = p.Split1;
            s.Split2 = p.Split2;
            return s;
        }

        string StripSignature(List<int> parts)
        {
            var sb = new StringBuilder();
            foreach (var p in parts)
            {
                sb.Append(ColorUtility.ToHtmlStringRGB(State(_mode, p).Color)).Append(State(_mode, p).Clear ? "c" : "");
                if (!IsGradientMode && IsColorGradOnFor(_mode, p))
                {
                    var s = DotShape(_mode, p);
                    sb.Append('g').Append(s.ThreeColors).Append(ColorUtility.ToHtmlStringRGB(s.Root)).Append(ColorUtility.ToHtmlStringRGB(s.Middle))
                      .Append(ColorUtility.ToHtmlStringRGB(s.Tip)).Append(s.Split.ToString("F3")).Append(s.Split1.ToString("F3")).Append(s.Split2.ToString("F3"))
                      .Append(s.RootClear ? 'r' : '-').Append(s.MiddleClear ? 'm' : '-').Append(s.TipClear ? 't' : '-');
                }
                sb.Append(';');
            }
            return sb.ToString();
        }

        // ---- グラデ ----
        VisualElement BuildGradHead()
        {
            var head = new VisualElement();
            head.AddToClassList("chct-grad-head");

            _gradBody = new VisualElement();
            head.Add(_gradBody);

            // 「2色／3色」の並びと理由がつながるよう「根元から毛先へ」を添える
            var count = Row("chct-row--wrap");
            var lab = _gradCountLabel = new Label("色の数");
            lab.AddToClassList("chct-lab");
            lab.AddToClassList("chct-lab--auto");
            count.Add(lab);
            _gradCount2 = Chip("2色", () => OnGradCountClicked(false));
            _gradCount3 = Chip("3色", () => OnGradCountClicked(true));
            count.Add(_gradCount2);
            count.Add(_gradCount3);
            _gradBody.Add(count);

            // 帯を見る前にどちらが根元か読めるよう上に置く
            var ends = Row("chct-bar-ends");
            ends.Add(Note("根元"));
            ends.Add(Note("毛先"));
            _gradBody.Add(ends);

            // 帯の中には線を引かない（位置は帯の下の印で見せて、印で動かす）
            var barFrame = new VisualElement();
            barFrame.AddToClassList("chct-bar");
            var bar = new PaintBox { Painter = PaintGradBar };
            bar.AddToClassList("chct-fill");
            barFrame.Add(bar);
            barFrame.RegisterCallback<PointerDownEvent>(OnGradBarPointerDown);
            _gradBarFrame = barFrame;
            _gradBar = bar;
            _gradBody.Add(barFrame);

            // 帯の枠は角丸のため中を切り取る。印は別の行に置く
            var marks = new VisualElement();
            marks.AddToClassList("chct-marks");
            for (var i = 0; i < 2; i++)
            {
                var mark = new VisualElement();
                mark.AddToClassList("chct-mark");
                var markKnob = new VisualElement();
                markKnob.AddToClassList("chct-mark__knob");
                markKnob.pickingMode = PickingMode.Ignore;
                mark.Add(markKnob);
                var pct = new Label("");
                pct.AddToClassList("chct-mark__pct");
                pct.pickingMode = PickingMode.Ignore;
                mark.Add(pct);
                RegisterMarkDrag(mark, i);
                _gradMarks[i] = mark;
                _gradMarkPcts[i] = pct;
                marks.Add(mark);
            }
            _gradBody.Add(marks);

            // 印と同じ行で印より下に重ねる（端まで印を動かしたときは印のドラッグが勝つ）
            for (var i = 0; i < 3; i++)
            {
                var stop = i;
                var swatch = new VisualElement();
                swatch.AddToClassList("chct-stop-swatch");
                var paint = new PaintBox { Painter = (r, add) => PaintStop(stop, r, add) };
                paint.AddToClassList("chct-fill");
                swatch.Add(paint);
                swatch.AddManipulator(new Clickable(() => OnStopClicked(stop)));
                swatch.AddToClassList(i == 0 ? "chct-stop-swatch--root" : i == 1 ? "chct-stop-swatch--middle" : "chct-stop-swatch--tip");
                _gradStops[i] = swatch;
                _gradStopPaints[i] = paint;
                marks.Insert(i, swatch);
            }
            _gradPartsFold = new Label("");
            _gradPartsFold.AddToClassList("chct-parts-fold");
            _gradPartsFold.AddToClassList(HeadingClass);
            _gradPartsFold.AddManipulator(new Clickable(OnGradPartsFoldClicked));
            _gradBody.Add(_gradPartsFold);
            _gradPartsBox = BuildGradParts();
            _gradBody.Add(_gradPartsBox);
            _gradCopy = MakeButton("このグラデをほかの色へ ▾", null, OnCopyGradClicked);
            _gradBody.Add(_gradCopy);


            var sep = new VisualElement();
            sep.AddToClassList("chct-sep");
            head.Add(sep);
            return head;
        }

        VisualElement BuildGradParts()
        {
            var box = new VisualElement();
            box.AddToClassList("chct-grad-parts");
            _gradPartsRow = new VisualElement();
            _gradPartsRow.AddToClassList("chct-part-rows");
            box.Add(_gradPartsRow);
            _gradSameColors = MakeButton(UiText.SameColors, null, OnSameColorsClicked);
            box.Add(_gradSameColors);
            _gradPickSame = MakeButton("", null, OnGradPickStartClicked);
            box.Add(_gradPickSame);
            _gradPickBar = Row("chct-row--buttons");
            _gradPickApply = MakeButton("", null, OnGradPickApplyClicked);
            _gradPickBar.Add(_gradPickApply);
            _gradPickBar.Add(MakeButton("やめる", null, OnGradPickCancelClicked));
            box.Add(_gradPickBar);
            _gradEven = MakeButton(UiText.ResetSplits, null, OnEvenSplitsClicked);
            box.Add(_gradEven);
            return box;
        }

        VisualElement GradPartRow(int index, string label)
        {
            var row = new VisualElement();
            row.AddToClassList("chct-part-row");
            var check = new VisualElement();
            check.AddToClassList("chct-part-check");
            check.style.display = DisplayStyle.None;
            row.Add(check);
            var mark = new VisualElement();
            mark.AddToClassList("chct-part-mark");
            row.Add(mark);
            var name = new Label(label);
            name.AddToClassList("chct-part-row__name");
            name.tooltip = label;
            name.AddToClassList(HeadingClass);
            row.Add(name);
            if (index >= 0)
            {
                var bar = new VisualElement();
                bar.AddToClassList("chct-part-bar");
                var paint = new PaintBox { Painter = (r, add) => PaintPartBar(index, r, add) };
                paint.AddToClassList("chct-fill");
                bar.Add(paint);
                row.Add(bar);
                var flip = new Label("⇄") { tooltip = UiText.FlipGrad };
                flip.AddToClassList("chct-part-flip");
                flip.AddManipulator(new Clickable(() => OnPartFlipClicked(index)));
                row.Add(flip);
                row.RegisterCallback<PointerEnterEvent>(_ => HoverGradPart(index, true));
                row.RegisterCallback<PointerLeaveEvent>(_ => HoverGradPart(index, false));
            }
            row.AddManipulator(new Clickable(() => OnGradPartRowClicked(index)));
            _gradPartEls.Add(new KeyValuePair<int, VisualElement>(index, row));
            return row;
        }

        void PaintPartBar(int index, Rect r, System.Action<Rect, Color> add)
        {
            if (_target == null || !_target.IsValid || !GradEditing) return;
            var decals = GradDecals;
            var d = index >= 0 && index < decals.Count ? decals[index] : null;
            if (d == null) return;
            var g = PreviewGradient(PartShape(d, Grad(_mode, GradColor)));
            var flipped = HairColorCore.IsDecalFlipped(d, _target.Avatar);
            Slices(r, 24, i =>
            {
                var t = (i + 0.5f) / 24f;
                return OverHair(g.Evaluate(flipped ? 1f - t : t));
            }, add);
        }

        void OnGradPartRowClicked(int index)
        {
            if (_target == null || !_target.IsValid || !_customOn) return;
            var decals = GradDecals;
            var d = index >= 0 && index < decals.Count ? decals[index] : null;
            if (_gradPickMode)
            {
                if (d == null || d == SelectedGradDecal) return;
                if (!_gradPicked.Remove(d)) _gradPicked.Add(d);
                SyncUI(false);
                return;
            }
            OnGradPartClicked(index);
        }

        void OnPartFlipClicked(int index)
        {
            var decals = GradDecals;
            var d = index >= 0 && index < decals.Count ? decals[index] : null;
            if (_target == null || !_target.IsValid || !_customOn || d == null) return;
            FlipGradPart(d);
            SyncUI(false);
        }

        void OnGradPickStartClicked()
        {
            if (SelectedGradDecal == null) return;
            _gradPickMode = true;
            _gradPicked.Clear();
            SyncUI(false);
        }

        void OnGradPickApplyClicked()
        {
            if (_target == null || !_target.IsValid || !_customOn || _gradPicked.Count == 0) return;
            MatchGradColors(_gradPicked.ToList());
            _gradPickMode = false;
            _gradPicked.Clear();
            SyncUI(false);
            MarkImguiDirty();
        }

        void OnGradPickCancelClicked()
        {
            _gradPickMode = false;
            _gradPicked.Clear();
            SyncUI(false);
        }

        bool SyncGradPanel()
        {
            var changed = false;
            var editing = GradEditing;
            var headOn = GradHeadAvailable && editing;
            if (_gradHead.style.display != (headOn ? DisplayStyle.Flex : DisplayStyle.None)) changed = true;
            Show(_gradHead, headOn);
            if (!headOn) return changed;


            var g = Grad(_mode, GradColor);
            _gradCount2.EnableInClassList("is-selected", !g.Three);
            _gradCount3.EnableInClassList("is-selected", g.Three);
            Show(_gradStops[1], g.Three);
            for (var i = 0; i < 3; i++)
            {
                _gradStops[i].EnableInClassList("is-selected", CurrentStop == i);
                _gradStops[i].tooltip = StopLabel(i) + (GradStop(_mode, GradColor, i).Clear ? "：" + NoneSwatch.Label : "の色");
                _gradStopPaints[i].MarkDirtyRepaint();
            }

            var decals = GradDecals;
            var names = string.Join(",", decals.Select(d => d != null ? d.name : ""));
            if (names != _sigGradParts)
            {
                _sigGradParts = names;
                _gradPartsRow.Clear();
                _gradPartEls.Clear();
                _gradPicked.Clear();
                _gradPickMode = false;
                _gradPartsRow.Add(GradPartRow(-1, "全パーツ"));
                // Hierarchy の名前のまま（言い換えると辞書に無い名前で日本語とまざる）
                for (var i = 0; i < decals.Count; i++) _gradPartsRow.Add(GradPartRow(i, decals[i] != null ? decals[i].name : ""));
                changed = true;
            }
            Show(_gradPartsRow, decals.Count >= 2);
            var several = decals.Count >= 2;
            var sel = SelectedGradDecal;
            var foldText = sel != null ? "パーツ：" + sel.name : "パーツごとに変える";
            if (sel == null && (GradMixed || GradColorsMixed)) foldText += "（パーツごとに違います）";
            _gradPartsFold.text = foldText + (_gradPartsOpen ? " ▾" : " ▸");
            var boxOn = !several || _gradPartsOpen;
            if (_gradPartsFold.style.display != (several ? DisplayStyle.Flex : DisplayStyle.None) || _gradPartsBox.style.display != (boxOn ? DisplayStyle.Flex : DisplayStyle.None)) changed = true;
            Show(_gradPartsFold, several);
            Show(_gradPartsBox, boxOn);
            var copyOn = GradCopyAvailable;
            if (_gradCopy.style.display != (copyOn ? DisplayStyle.Flex : DisplayStyle.None)) changed = true;
            Show(_gradCopy, copyOn);
            if (sel == null) _gradPickMode = false;
            if (!_gradPickMode) _gradPicked.Clear();
            foreach (var kv in _gradPartEls)
            {
                var row = kv.Value;
                var d = kv.Key >= 0 && kv.Key < decals.Count ? decals[kv.Key] : null;
                row.EnableInClassList("is-selected", kv.Key == _gradPartIndex);
                var check = row.Q(className: "chct-part-check");
                Show(check, _gradPickMode && d != null && d != sel);
                check.EnableInClassList("is-on", d != null && _gradPicked.Contains(d));
                var flip = row.Q<Label>(className: "chct-part-flip");
                flip?.EnableInClassList("is-on", d != null && HairColorCore.IsDecalFlipped(d, _target.Avatar));
                row.Q<PaintBox>()?.MarkDirtyRepaint();
            }
            var pickOn = sel != null && several;
            _gradPickSame.text = sel != null ? "選んだパーツを" + sel.name + "と同じ色にする" : "";
            _gradPickApply.text = sel != null ? sel.name + "と同じ色にする" : "";
            _gradPickApply.SetEnabled(_gradPicked.Count > 0);
            Show(_gradPickSame, pickOn && !_gradPickMode);
            Show(_gradPickBar, pickOn && _gradPickMode);
            _gradEven.SetEnabled(!SplitsAtDefault);
            var colorsMixed = GradColorsMixed;
            if (_gradSameColors.style.display != (colorsMixed ? DisplayStyle.Flex : DisplayStyle.None)) changed = true;
            Show(_gradSameColors, colorsMixed);
            SyncGradExtras();

            var bs = GradBarSignature();
            if (bs != _sigGradBar)
            {
                _sigGradBar = bs;
                _gradBar.MarkDirtyRepaint();
                changed |= SyncGradMarks(g.Three);
            }
            return changed;
        }

        string GradBarSignature()
        {
            var c = CurrentGradientShape();
            var s = ShownSplits();
            return c.ThreeColors + (GradMixed ? "x" : "-") + _lastMark + ColorUtility.ToHtmlStringRGB(c.Root) + ColorUtility.ToHtmlStringRGB(c.Middle) + ColorUtility.ToHtmlStringRGB(c.Tip)
                   + s.Split.ToString("F3") + s.Split1.ToString("F3") + s.Split2.ToString("F3")
                   + (c.RootClear ? "r" : "-") + (c.MiddleClear ? "m" : "-") + (c.TipClear ? "t" : "-");
        }

        void PaintGradBar(Rect r, System.Action<Rect, Color> add)
        {
            if (_target == null || !_target.IsValid || !_customOn || !GradEditing) return;
            var c = CurrentGradientShape();
            var s = ShownSplits();
            var shape = new GradientShape
            {
                ThreeColors = c.ThreeColors, Root = c.Root, Middle = c.Middle, Tip = c.Tip, Split = s.Split, Split1 = s.Split1, Split2 = s.Split2,
                RootClear = c.RootClear, MiddleClear = c.MiddleClear, TipClear = c.TipClear,
            };
            var g = PreviewGradient(shape);
            Slices(r, 64, i => OverHair(g.Evaluate((i + 0.5f) / 64f)), add);
        }

        // 位置はポインタでなく書いたあとの値から置く（Undo やほかの欄の変更でも追う）
        bool SyncGradMarks(bool three)
        {
            var mixed = GradMixed;
            var changed = false;
            var near = three && Mathf.Abs(SplitMark(1) - SplitMark(0)) < 0.14f;
            for (var i = 0; i < 2; i++)
            {
                var on = i == 0 || three;
                if (_gradMarks[i].style.display != (on ? DisplayStyle.Flex : DisplayStyle.None)) changed = true;
                Show(_gradMarks[i], on);
                if (!on) continue;
                var t = SplitMark(three ? i : 0);
                _gradMarks[i].style.left = Length.Percent(t * 100f);
                _gradMarks[i].EnableInClassList("is-mixed", mixed);
                _gradMarkPcts[i].text = mixed ? "—" : Mathf.RoundToInt(t * 100f) + "%";
                // 狭い幅で枠の外に出ないよう、端では%の字を内側へ寄せる
                _gradMarkPcts[i].EnableInClassList("is-left", t < 0.1f);
                _gradMarkPcts[i].EnableInClassList("is-right", t > 0.9f);
                Show(_gradMarkPcts[i], !near || i == _lastMark);
            }
            if (three) _gradStops[1].style.left = Length.Percent((SplitMark(0) + SplitMark(1)) * 50f);
            return changed;
        }

        void RegisterMarkDrag(VisualElement mark, int index)
        {
            mark.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                EndSplitDrag(); // 前のドラッグの Undo が閉じていなければ閉じる
                _dragMark = index;
                _lastMark = index;
                mark.AddToClassList("is-dragging");
                mark.CapturePointer(e.pointerId);
                e.StopPropagation();
            });
            mark.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (_dragMark != index || !mark.HasPointerCapture(e.pointerId)) return;
                var w = _gradBarFrame.worldBound;
                if (w.width < 1f) return;
                DragSplitTo(Grad(_mode, GradColor).Three ? index : 0, (e.position.x - w.x) / w.width);
                SyncUI(false);
            });
            mark.RegisterCallback<PointerUpEvent>(e =>
            {
                if (_dragMark != index) return;
                if (mark.HasPointerCapture(e.pointerId)) mark.ReleasePointer(e.pointerId);
                FinishMarkDrag(mark);
            });
            // Alt+Tab などで離す合図が来ないままポインタを失う。同じ終わり方にしないと次のドラッグまで Undo がまとまる
            mark.RegisterCallback<PointerCaptureOutEvent>(e => { if (_dragMark == index) FinishMarkDrag(mark); });
            mark.RegisterCallback<PointerCancelEvent>(e => { if (_dragMark == index) FinishMarkDrag(mark); });
        }

        void FinishMarkDrag(VisualElement mark)
        {
            _dragMark = -1;
            mark.RemoveFromClassList("is-dragging");
            EndSplitDrag();
            SyncUI(false);
        }

        void OnGradBarPointerDown(PointerDownEvent e)
        {
            if (e.button != 0 || _target == null || !_target.IsValid || !_customOn || !GradEditing) return;
            var w = _gradBarFrame.worldBound;
            if (w.width < 1f) return;
            var t = (e.position.x - w.x) / w.width;
            var stop = Grad(_mode, GradColor).Three ? (t < SplitMark(0) ? 0 : t < SplitMark(1) ? 1 : 2) : (t < SplitMark(0) ? 0 : 2);
            OnStopClicked(stop);
        }

        void OnGradPartsFoldClicked()
        {
            _gradPartsOpen = !_gradPartsOpen;
            SyncUI(false);
        }

        void OnGradCountClicked(bool three)
        {
            if (_target == null || !_target.IsValid || !_customOn || !GradEditing) return;
            if (Grad(_mode, GradColor).Three == three) return;
            SetGradientThree(_mode, GradColor, three);
            SyncUI(false);
        }

        void OnStopClicked(int stop)
        {
            if (_target == null || !_target.IsValid || !_customOn || !GradEditing || CurrentStop == stop) return;
            if (stop == 1 && !Grad(_mode, GradColor).Three) return;
            if (IsGradientMode) SetPart(stop);
            else
            {
                UnityEditor.Undo.RecordObject(this, HairColorCore.UndoLabel);
                _stopIndex = stop;
            }
            SyncUI(false);
            MarkImguiDirty();
        }

        void OnGradPartClicked(int index)
        {
            if (_target == null || !_target.IsValid || !_customOn) return;
            SelectGradPart(index);
            FlashGradPart(index);
            SyncUI(false);
            MarkImguiDirty();
        }

        void OnEvenSplitsClicked()
        {
            ResetSplits();
            SyncUI(false);
        }

        void OnSameColorsClicked()
        {
            MatchGradColors();
            SyncUI(false);
            MarkImguiDirty();
        }

        VisualElement BuildStrandPanel()
        {
            var card = new VisualElement();
            card.AddToClassList("chct-strand");
            _strandStart = MakeButton("髪をクリックして塗る", "chct-btn--big", OnStrandStartClicked);
            card.Add(_strandStart);
            _strandMessage = new Label("");
            _strandMessage.AddToClassList("chct-info");
            _strandMessage.style.display = DisplayStyle.None;
            card.Add(_strandMessage);

            card.Add(BuildPaletteStrand());
            return card;
        }

        VisualElement BuildStrandFoot()
        {
            var foot = new VisualElement();
            _strandReset = MakeButton("", null, OnStrandResetClicked);
            foot.Add(_strandReset);
            return foot;
        }

        void SyncStrandPanel()
        {
            _strandStart.text = _picking ? "塗り終わる（Esc）" : "髪をクリックして塗る";
            _strandStart.EnableInClassList("chct-btn--big", !_picking);
            _strandStart.EnableInClassList("chct-btn--soft", _picking);
            var msg = FreshPickMessage;
            _strandMessage.text = msg ?? "";
            Show(_strandMessage, msg != null);
            _strandReset.SetEnabled(_pickDiffers);
            SyncPaletteStrand();
            SyncStrandExtras();
        }

        void OnStrandStartClicked()
        {
            if (_picking) StopPicking();
            else StartPicking();
            SyncUI(false);
        }

        void OnStrandResetClicked()
        {
            ResetPick();
            SyncUI(false);
        }

        void OnBackClicked()
        {
            if (_target == null || !_target.IsValid || !_customOn) return;
            StopPicking();
            _topTab = TopTab.Pick;
            _topTabDecided = true;
            SaveUiPrefs();
            SyncUI(false);
        }
    }
}
#endif
#endif
