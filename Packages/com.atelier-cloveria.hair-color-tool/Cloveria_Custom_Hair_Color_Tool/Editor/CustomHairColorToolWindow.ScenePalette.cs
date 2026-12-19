#if UNITY_EDITOR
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
    public sealed partial class CustomHairColorToolWindow
    {
        const string ScenePaletteName = "chct-scene-palette";
        const float ScenePaletteLeft = 48f;
        const float ScenePaletteBelowLines = 136f;
        const double ScenePaletteTick = 0.25;
        const float ScenePaletteWidth = 68f;
        const float ScenePaletteRow = 40f;
        const float ScenePaletteFixed = 112f;
        const float ScenePaletteScopeHeight = 44f;
        const float ScenePaletteGrid = 4f;

        sealed class ScenePaletteView
        {
            public SceneView View;
            public VisualElement Box, Items;
            public ScrollView Scroll;
            public int Count = -1, SelectedAt = -2;
            public bool ScopeOn;
            public float AreaHeight = -1f, ScrollHeight, Height;
            public Label Scope, UndoButton;
            public EventCallback<GeometryChangedEvent> OnResize;
            public string Built, State;
            public Vector2 Placed = new Vector2(float.NaN, float.NaN);
            public bool Hover, PlaceQueued;
        }

        readonly List<ScenePaletteView> _spViews = new List<ScenePaletteView>();
        readonly List<int> _spDone = new List<int>();
        readonly List<int> _spRedo = new List<int>();
        Vector2 _spPos = new Vector2(-1f, -1f);
        Vector2 _spDragFrom, _spDragPosFrom;
        bool _spOn, _spDirty, _spDragging;
        double _spTickAt;

        [InitializeOnLoadMethod]
        static void RemoveScenePalettesAfterReload() => EditorApplication.delayCall += RemoveScenePalettes;

        static void RemoveScenePalettes()
        {
            foreach (SceneView sv in SceneView.sceneViews)
            {
                if (sv == null) continue;
                foreach (var b in sv.rootVisualElement.Query(name: ScenePaletteName).ToList()) b.RemoveFromHierarchy();
            }
        }

        void ShowScenePalette()
        {
            _spDirty = true;
            if (_spOn) return;
            _spOn = true;
            _spDone.Clear();
            _spRedo.Clear();
            Undo.undoRedoEvent += OnScenePaletteUndoRedo;
            EditorApplication.update += TickScenePalette;
        }

        void HideScenePalette()
        {
            if (_spOn)
            {
                Undo.undoRedoEvent -= OnScenePaletteUndoRedo;
                EditorApplication.update -= TickScenePalette;
            }
            _spOn = false;
            _spDragging = false;
            var views = _spViews.ToList();
            _spViews.Clear();
            if (Event.current != null) EditorApplication.delayCall += () => RemoveScenePaletteViews(views);
            else RemoveScenePaletteViews(views);
        }

        static void RemoveScenePaletteViews(List<ScenePaletteView> views)
        {
            foreach (var v in views)
            {
                v.Hover = false;
                if (v.View != null) v.View.rootVisualElement.UnregisterCallback(v.OnResize);
                v.Box.RemoveFromHierarchy();
            }
        }

        void SyncScenePalette() => _spDirty = true;

        void ScenePaletteWrote(int group, bool changed)
        {
            if (!_spOn || !changed) return;
            _spDone.Add(group);
            _spRedo.Clear();
            _spDirty = true;
        }

        void OnScenePaletteUndoRedo(in UndoRedoInfo info)
        {
            if (info.isRedo)
            {
                if (_spRedo.Remove(info.undoGroup)) _spDone.Add(info.undoGroup);
            }
            else if (_spDone.Remove(info.undoGroup)) _spRedo.Add(info.undoGroup);
            _spDirty = true;
        }

        bool OverScenePalette(SceneView sv)
        {
            if (_spDragging || _spViews.Any(v => v.View == sv && v.Hover)) return true;
            if (Event.current == null) return false;
            var at = GUIUtility.GUIToScreenPoint(Event.current.mousePosition);
            foreach (var v in _spViews)
            {
                if (v.View != sv) continue;
                var b = v.Box.worldBound;
                var r = sv.rootVisualElement.worldBound;
                if (float.IsNaN(b.width) || b.width < 1f || float.IsNaN(r.x)) continue;
                if (new Rect(sv.position.x + b.x - r.x, sv.position.y + b.y - r.y, b.width, b.height).Contains(at)) return true;
            }
            return false;
        }

        void TickScenePalette()
        {
            if (!_spOn) return;
            var now = EditorApplication.timeSinceStartup;
            if (!_spDirty && now - _spTickAt < ScenePaletteTick) return;
            _spDirty = false;
            _spTickAt = now;
            _spViews.RemoveAll(v => v.View == null || !SceneView.sceneViews.Contains(v.View));
            foreach (SceneView sv in SceneView.sceneViews)
                if (sv != null && _spViews.All(v => v.View != sv)) _spViews.Add(MakeScenePalette(sv));

            var rows = ScenePaletteRows();
            var plus = _partsHost != null && _partsHost.Q(className: "chct-color--add") != null;
            var scope = ScenePaletteScopeShown;
            var built = new StringBuilder().Append((int)_mode).Append(plus ? "+" : "-").Append(scope ? "s" : "-");
            foreach (var kv in rows) built.Append(';').Append(kv.Key).Append(':').Append(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(kv.Value));
            var state = new StringBuilder().Append(_paintWholePart ? "w" : "-").Append(_spDone.Count > 0 ? "u" : "-");
            foreach (var kv in rows)
            {
                var dot = kv.Value.Q(className: "chct-dot");
                state.Append(';').Append(kv.Value.ClassListContains("is-selected") ? "s" : "-")
                     .Append(dot != null && dot.ClassListContains("chct-dot--clear") ? "c" : "-")
                     .Append(RowName(kv.Value)).Append(PainterSignature(kv.Value.Q<PaintBox>()));
            }
            var b = built.ToString();
            var s = state.ToString();
            foreach (var v in _spViews)
            {
                if (v.Built != b)
                {
                    BuildScenePaletteItems(v, rows, plus);
                    v.Built = b;
                    v.State = null;
                }
                if (v.State != s)
                {
                    v.State = s;
                    ApplyScenePaletteState(v, scope);
                }
                if (SizeScenePalette(v)) QueuePlaceScenePalette(v);
                ScrollToSelected(v);
            }
        }

        bool ScenePaletteScopeShown => _paletteStrandBox != null && _paletteStrandBox.style.display == DisplayStyle.Flex;

        List<KeyValuePair<int, VisualElement>> ScenePaletteRows()
        {
            var rows = _partEls.ToList();
            if (_noneRow != null) rows.Add(new KeyValuePair<int, VisualElement>(-1, _noneRow));
            return rows;
        }

        static string RowName(VisualElement row) => row.Q<Label>(className: "chct-color__name")?.text ?? "";

        static string PainterSignature(PaintBox p)
        {
            if (p == null || p.Painter == null) return "";
            var sb = new StringBuilder();
            p.Painter(new Rect(0f, 0f, 24f, 24f), (r, c) => sb.Append(ColorUtility.ToHtmlStringRGB(c)));
            return sb.ToString();
        }

        ScenePaletteView MakeScenePalette(SceneView sv)
        {
            var v = new ScenePaletteView { View = sv };
            var box = new VisualElement { name = ScenePaletteName };
            var sheet = LoadStyleSheet();
            if (sheet != null) box.styleSheets.Add(sheet);
            box.AddToClassList("chct-scene-palette");

            var grip = new VisualElement();
            grip.AddToClassList("chct-sp-grip");
            var bar = new VisualElement();
            bar.AddToClassList("chct-sp-grip__bar");
            grip.Add(bar);
            RegisterScenePaletteDrag(grip, v);
            box.Add(grip);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            scroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            v.Scroll = scroll;
            scroll.AddToClassList("chct-sp-scroll");
            v.Items = scroll.contentContainer;
            box.Add(scroll);

            var line = new VisualElement();
            line.AddToClassList("chct-sp-line");
            box.Add(line);
            v.Scope = MakeButton("", "chct-sp-btn", () => OnPaintScopeClicked(!_paintWholePart));
            v.Scope.tooltip = "塗る広さ";
            box.Add(v.Scope);
            v.UndoButton = MakeButton("1つ\n戻す", "chct-sp-btn", OnScenePaletteUndoClicked);
            box.Add(v.UndoButton);
            box.Add(MakeButton("終わる", "chct-sp-end", () => EditorApplication.delayCall += OnScenePaletteEndClicked));

            box.RegisterCallback<PointerEnterEvent>(_ =>
            {
                v.Hover = true;
                ClearPickHover();
            });
            box.RegisterCallback<PointerLeaveEvent>(_ => v.Hover = false);
            box.RegisterCallback<GeometryChangedEvent>(_ => QueuePlaceScenePalette(v));
            v.OnResize = _ => QueuePlaceScenePalette(v);
            sv.rootVisualElement.RegisterCallback(v.OnResize);
            v.Box = box;
            sv.rootVisualElement.Add(box);
            return v;
        }

        void BuildScenePaletteItems(ScenePaletteView v, List<KeyValuePair<int, VisualElement>> rows, bool plus)
        {
            v.Items.Clear();
            foreach (var kv in rows)
            {
                var key = kv.Key;
                var item = new VisualElement { userData = kv.Value };
                item.AddToClassList("chct-sp-item");
                var dot = new VisualElement();
                dot.AddToClassList("chct-dot");
                var paint = new PaintBox { Painter = kv.Value.Q<PaintBox>()?.Painter };
                paint.AddToClassList("chct-fill");
                dot.Add(paint);
                item.Add(dot);
                item.AddManipulator(new Clickable(() => OnPartClicked(key)));
                v.Items.Add(item);
            }
            if (!plus) return;
            var add = new Label("＋") { tooltip = "色を足す" };
            add.AddToClassList("chct-sp-item");
            add.AddToClassList("chct-sp-add");
            add.AddToClassList(HeadingClass);
            add.AddManipulator(new Clickable(OnScenePaletteAddClicked));
            v.Items.Add(add);
        }

        void ApplyScenePaletteState(ScenePaletteView v, bool scope)
        {
            foreach (var item in v.Items.Children())
            {
                if (!(item.userData is VisualElement row)) continue;
                item.EnableInClassList("is-selected", row.ClassListContains("is-selected"));
                item.tooltip = RowName(row);
                var from = row.Q(className: "chct-dot");
                var dot = item.Q(className: "chct-dot");
                dot.EnableInClassList("chct-dot--clear", from != null && from.ClassListContains("chct-dot--clear"));
                item.Q<PaintBox>().MarkDirtyRepaint();
            }
            Show(v.Scope, scope);
            v.Scope.text = _paintWholePart ? "パーツ\n全部" : "毛束\n1本";
            v.UndoButton.SetEnabled(_spDone.Count > 0);
        }

        void OnScenePaletteAddClicked()
        {
            var before = _target != null && _target.IsValid ? PaletteColors : -1;
            OnPaletteAddClicked();
            if (before >= 0 && _target != null && _target.IsValid && PaletteColors > before) ScenePaletteWrote(Undo.GetCurrentGroup(), true);
        }

        void OnScenePaletteUndoClicked()
        {
            if (_spDone.Count == 0) return;
            Undo.PerformUndo();
        }

        void OnScenePaletteEndClicked()
        {
            if (_picking) OnStrandStartClicked();
        }

        void ClearPickHover()
        {
            if (_pickHover < 0) return;
            _pickHover = -1;
            SceneView.RepaintAll();
        }

        void RegisterScenePaletteDrag(VisualElement grip, ScenePaletteView v)
        {
            grip.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                _spDragging = true;
                _spDragFrom = e.position;
                _spDragPosFrom = new Vector2(v.Box.layout.x, v.Box.layout.y);
                grip.CapturePointer(e.pointerId);
                e.StopPropagation();
            });
            grip.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!_spDragging || !grip.HasPointerCapture(e.pointerId)) return;
                _spPos = Vector2.Max(Vector2.zero, _spDragPosFrom + (Vector2)e.position - _spDragFrom);
                PlaceScenePalette(v);
                _spPos = v.Placed;
                foreach (var o in _spViews) if (o != v) PlaceScenePalette(o);
                e.StopPropagation();
            });
            grip.RegisterCallback<PointerUpEvent>(e =>
            {
                if (!grip.HasPointerCapture(e.pointerId)) return;
                grip.ReleasePointer(e.pointerId);
                e.StopPropagation();
            });
            grip.RegisterCallback<PointerCaptureOutEvent>(_ => _spDragging = false);
        }

        void QueuePlaceScenePalette(ScenePaletteView v)
        {
            if (v.PlaceQueued) return;
            v.PlaceQueued = true;
            v.Box.schedule.Execute(() =>
            {
                v.PlaceQueued = false;
                if (v.Box.panel != null) PlaceScenePalette(v);
            });
        }

        static float OnGrid(float x) => Mathf.Round(x / ScenePaletteGrid) * ScenePaletteGrid;

        static float DownToGrid(float x) => Mathf.Floor(x / ScenePaletteGrid) * ScenePaletteGrid;

        bool SizeScenePalette(ScenePaletteView v)
        {
            var area = v.Box.parent?.layout ?? Rect.zero;
            if (float.IsNaN(area.height) || area.height < 1f) return false;
            var count = v.Items.childCount;
            var scope = v.Scope.style.display != DisplayStyle.None;
            if (count == v.Count && scope == v.ScopeOn && area.height == v.AreaHeight) return false;
            v.Count = count;
            v.ScopeOn = scope;
            v.AreaHeight = area.height;
            var others = ScenePaletteFixed + (scope ? ScenePaletteScopeHeight : 0f);
            var cap = Mathf.Max(ScenePaletteRow, DownToGrid(area.height * 0.7f - others));
            var want = count * ScenePaletteRow;
            var h = Mathf.Min(want, cap);
            var height = others + h;
            var bar = want > cap ? ScrollerVisibility.AlwaysVisible : ScrollerVisibility.Hidden;
            if (h == v.ScrollHeight && height == v.Height && v.Scroll.verticalScrollerVisibility == bar) return false;
            v.ScrollHeight = h;
            v.Height = height;
            v.Scroll.style.height = h;
            v.Scroll.verticalScrollerVisibility = bar;
            v.Box.style.height = height;
            v.SelectedAt = -2;
            return true;
        }

        void ScrollToSelected(ScenePaletteView v)
        {
            var at = -1;
            var i = 0;
            foreach (var item in v.Items.Children())
            {
                if (item.ClassListContains("is-selected")) at = i;
                i++;
            }
            if (at == v.SelectedAt) return;
            v.SelectedAt = at;
            if (at < 0 || v.ScrollHeight <= 0f) return;
            ScrollStep(v, at, 3);
        }

        void ScrollStep(ScenePaletteView v, int at, int tries)
        {
            v.Scroll.schedule.Execute(() =>
            {
                if (v.SelectedAt != at || v.Box.panel == null || at >= v.Items.childCount) return;
                var item = v.Items.ElementAt(at).layout;
                var view = v.Scroll.contentViewport.layout.height;
                if (float.IsNaN(item.y) || float.IsNaN(view) || view < 1f)
                {
                    if (tries > 1) ScrollStep(v, at, tries - 1);
                    return;
                }
                var off = v.Scroll.scrollOffset.y;
                var next = item.y < off ? item.y : item.yMax > off + view ? item.yMax - view : off;
                if (Mathf.Abs(next - off) < 0.5f) return;
                v.Scroll.scrollOffset = new Vector2(0f, next);
                if (tries > 1 && Mathf.Abs(v.Scroll.scrollOffset.y - next) >= 0.5f) ScrollStep(v, at, tries - 1);
            });
        }

        void PlaceScenePalette(ScenePaletteView v)
        {
            if (SizeScenePalette(v)) ScrollToSelected(v);
            var area = v.Box.parent?.layout ?? Rect.zero;
            var h = v.Height;
            if (float.IsNaN(area.height) || area.height < 1f || h <= 0f) return;
            var pos = _spPos.x < 0f ? new Vector2(ScenePaletteLeft, Mathf.Max(ScenePaletteBelowLines, (area.height - h) * 0.5f)) : _spPos;
            pos.x = Mathf.Clamp(OnGrid(pos.x), 0f, Mathf.Max(0f, DownToGrid(area.width - ScenePaletteWidth)));
            pos.y = Mathf.Clamp(OnGrid(pos.y), 0f, Mathf.Max(0f, DownToGrid(area.height - h)));
            if (!float.IsNaN(v.Placed.x) && Mathf.Abs(pos.x - v.Placed.x) < 1f && Mathf.Abs(pos.y - v.Placed.y) < 1f) return;
            v.Placed = pos;
            v.Box.style.left = pos.x;
            v.Box.style.top = pos.y;
        }
    }
}
#endif
#endif
