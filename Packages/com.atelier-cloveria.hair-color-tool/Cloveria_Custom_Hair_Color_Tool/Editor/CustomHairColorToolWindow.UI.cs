#if UNITY_EDITOR
// versionDefines では「無いとき」のシンボルを作れないため、PRESENT の裏返しで作る
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AtelierCloveria.CustomHairColorTool
{
    // 画面の言葉（変えるのはここだけ）
    static class UiText
    {
        public const string TabPickHead = "テンプレートから";
        public const string TabPickTail = "色を選ぶ";
        public const string TabPick = TabPickHead + TabPickTail;
        public const string TabCustom = "カスタムする";
        public const string ResetSplits = "境目を初期位置に戻す";
        public const string SameColors = "全パーツを同じ色にする";
        public const string FlipGrad = "根元と毛先を逆にする";
        public const string ModesLocked = "ほかの塗り方にするときは「" + TabPick + "」に戻って選び直します。";
        public const string GateStartFrom = "をベースにする";
        public const string GateStartDefault = "デフォルトの髪をベースにする";
        public const string GateContinue = "前回の続きから編集";
        public const string GateContinueNone = "（まだありません）";
        public const string InfoMissing = "この髪の色のセットが見つかりません。BOOTH で買った商品の unitypackage を入れてください。";
        public const string InfoShop = "BOOTH のショップを開く";
        public static string InfoToolTooOld(string need) => "この商品にはツール " + need + " 以上が必要です。VCC（ALCOM）で Cloveria Custom Hair Color Tool を更新してください。";
    }

    // 注意・色・光の注意は IMGUIContainer のまま、ほかは UI Toolkit
    // タブや絞り込みは EditorPrefs の見るだけの状態。Hierarchy に書くのはボタン・タイル・つまみを押したときだけ
    public sealed partial class CustomHairColorToolWindow
    {
        // どちらでも見つからなければ Unity 標準の見た目（文字は読める）
        const string StyleSheetGuid = "2d429471e9d34a6ea07f301542dfed95";
        const string StyleSheetPath = "Assets/Atelier_Cloveria/Tools/Cloveria_Custom_Hair_Color_Tool/Editor/CustomHairColorTool.uss";

        // フォントは USS の .chct-heading で指定
        const string HeadingClass = "chct-heading";

        const string DisplayName = ToolInfo.ToolName;

        static readonly Color HeaderMint = new Color32(0x8F, 0xE3, 0xCF, 0xFF);
        static readonly Color HeaderInk = new Color32(0x1F, 0x23, 0x26, 0xFF);

        bool _uiBuilt; // バッチの CreateInstance では false のまま（UI Toolkit の側を触らない）
        ScrollView _uiScroll;
        Label _headerTarget;
        float _imguiWidth;

        // 列の数・リングの大きさは position.width でなく IMGUIContainer の中の幅で決める
        float ImguiWidth => _imguiWidth > 1f ? _imguiWidth : 300f;

        static StyleSheet LoadStyleSheet()
        {
            var path = AssetDatabase.GUIDToAssetPath(StyleSheetGuid);
            var sheet = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<StyleSheet>(path);
            if (sheet == null) sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(StyleSheetPath);
            return sheet;
        }

        VisualElement BuildFrame()
        {
            var root = rootVisualElement;
            root.Clear();
            var sheet = LoadStyleSheet();
            if (sheet != null && !root.styleSheets.Contains(sheet)) root.styleSheets.Add(sheet);
            root.AddToClassList("chct-root");

            _uiScroll = new ScrollView(ScrollViewMode.Vertical);
            _uiScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _uiScroll.AddToClassList("chct-scroll");
            root.Add(_uiScroll);
            AddGlyphWarmup(root);
            var body = _uiScroll.contentContainer;
            body.AddToClassList("chct-body");
            body.Add(BuildHeaderBand());
            return body;
        }

        const string HeadingFontGuid = "589ee0acbf9df95468f23f11ed9e0149";
        static string s_headingGlyphs;

        static string HeadingGlyphs()
        {
            if (s_headingGlyphs != null) return s_headingGlyphs;
            var path = AssetDatabase.GUIDToAssetPath(HeadingFontGuid);
            s_headingGlyphs = string.IsNullOrEmpty(path) || !System.IO.File.Exists(path) ? "" : CmapCharacters(System.IO.File.ReadAllBytes(path));
            return s_headingGlyphs;
        }

        static void KeepHeadingAtlases()
        {
            var font = AssetDatabase.LoadAssetAtPath<Font>(AssetDatabase.GUIDToAssetPath(HeadingFontGuid));
            if (font == null) return;
            foreach (var asset in Resources.FindObjectsOfTypeAll<ScriptableObject>())
            {
                if (asset == null || asset.GetType().Name != "FontAsset" || EditorUtility.IsPersistent(asset)) continue;
                var made = new List<UnityEngine.Object>();
                var fromFont = false;
                var it = new SerializedObject(asset).GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue == null) continue;
                    if (it.objectReferenceValue == font) fromFont = true;
                    else if (!EditorUtility.IsPersistent(it.objectReferenceValue)) made.Add(it.objectReferenceValue);
                }
                if (!fromFont) continue;
                foreach (var o in made) o.hideFlags |= HideFlags.DontSave;
            }
        }

        static string CmapCharacters(byte[] b)
        {
            int U16(int o) => (b[o] << 8) | b[o + 1];
            int U32(int o) => (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];
            int cmap = -1;
            for (int i = 0, n = U16(4); i < n; i++)
            {
                var rec = 12 + i * 16;
                if (b[rec] == 'c' && b[rec + 1] == 'm' && b[rec + 2] == 'a' && b[rec + 3] == 'p') cmap = U32(rec + 8);
            }
            if (cmap < 0) return "";
            int sub = -1;
            for (int i = 0, n = U16(cmap + 2); i < n; i++)
            {
                var rec = cmap + 4 + i * 8;
                if (U16(rec) == 3 && U16(rec + 2) == 1) sub = cmap + U32(rec + 4);
            }
            if (sub < 0 || U16(sub) != 4) return "";
            int segs = U16(sub + 6) / 2;
            int ends = sub + 14, starts = ends + segs * 2 + 2, deltas = starts + segs * 2, ranges = deltas + segs * 2;
            var sb = new System.Text.StringBuilder();
            for (int s = 0; s < segs; s++)
            {
                int start = U16(starts + s * 2), end = U16(ends + s * 2), delta = U16(deltas + s * 2), range = U16(ranges + s * 2);
                for (int c = start; c <= end && c < 0xFFFF; c++)
                {
                    int g;
                    if (range == 0) g = (c + delta) & 0xFFFF;
                    else
                    {
                        var at = ranges + s * 2 + range + (c - start) * 2;
                        g = U16(at);
                        if (g != 0) g = (g + delta) & 0xFFFF;
                    }
                    if (g != 0 && c >= 0x20) sb.Append((char)c);
                }
            }
            return sb.ToString();
        }

        static void AddGlyphWarmup(VisualElement root)
        {
            var glyphs = HeadingGlyphs();
            if (glyphs.Length == 0) return;
            var warm = new Label(glyphs);
            warm.name = "chct-glyph-warmup";
            warm.AddToClassList(HeadingClass);
            warm.pickingMode = PickingMode.Ignore;
            warm.style.position = Position.Absolute;
            warm.style.left = 0;
            warm.style.top = 0;
            warm.style.width = 1;
            warm.style.height = 1;
            warm.style.overflow = Overflow.Hidden;
            warm.style.whiteSpace = WhiteSpace.NoWrap;
            warm.style.color = Color.clear;
            root.Add(warm);
            root.schedule.Execute(() =>
            {
                warm.RemoveFromHierarchy();
                KeepHeadingAtlases();
                root.MarkDirtyRepaint();
            }).ExecuteLater(150);
            root.schedule.Execute(root.MarkDirtyRepaint).ExecuteLater(500);
        }

        VisualElement BuildHeaderBand()
        {
            var band = new VisualElement();
            band.AddToClassList("chct-header");
            band.style.backgroundColor = HeaderMint; // USS が読めないときの予備
            var text = new VisualElement();
            text.AddToClassList("chct-header__text");
            var title = new Label(DisplayName) { tooltip = ToolInfo.ToolName };
            title.AddToClassList("chct-header__title");
            title.AddToClassList(HeadingClass);
            title.style.color = HeaderInk;
            _headerTarget = new Label("");
            _headerTarget.AddToClassList("chct-header__target");
            _headerTarget.style.color = HeaderInk;
            text.Add(title);
            text.Add(_headerTarget);
            var badge = new Label("v" + ToolInfo.Version);
            badge.AddToClassList("chct-badge");
            band.Add(text);
            band.Add(badge);
            return band;
        }

        IMGUIContainer MakeImgui(Action draw, string name)
        {
            IMGUIContainer c = null;
            c = new IMGUIContainer(() =>
            {
                var w = c.contentRect.width;
                if (!float.IsNaN(w) && w > 1f) _imguiWidth = w;
#if !TTT_ABSENT
                if (Event.current.rawType == EventType.MouseUp) OnMouseReleased();
                if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape && _picking && GUIUtility.keyboardControl == 0)
                {
                    StopPicking();
                    Event.current.Use();
                }
#endif
                draw();
#if !TTT_ABSENT
                if (Event.current.type == EventType.Used) RequestUiSync(); // IMGUI で押したら UI Toolkit の側を合わせる
#endif
            });
            c.name = name;
            c.AddToClassList("chct-imgui");
            return c;
        }

        static VisualElement WrapImgui(IMGUIContainer c)
        {
            var panel = new VisualElement();
            panel.AddToClassList("chct-imgui-panel");
            panel.Add(c);
            return panel;
        }

        static void Show(VisualElement e, bool on)
        {
            if (e == null) return;
            var d = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (e.style.display != d) e.style.display = d;
        }

#if TTT_ABSENT
        public void CreateGUI()
        {
            var body = BuildFrame();
#if AC_CHCT_TTT_INSTALLED
            if (_headerTarget != null) _headerTarget.text = "未確認の TexTransTool の版です";
#else
            if (_headerTarget != null) _headerTarget.text = "TexTransTool が必要です";
#endif
            body.Add(WrapImgui(MakeImgui(DrawTttMissingIMGUI, "chct-ttt-missing")));
        }
#else
        // ---- 見るだけの状態（[SerializeField] にしない。Undo.RecordObject(this) の巻き戻しでタブが戻るため）----
        enum TopTab { Pick = 0, Custom = 1 }

        const string PrefTopTab = ToolInfo.ToolName + ".UI.TopTab";
        const string PrefPickFilter = ToolInfo.ToolName + ".UI.PickFilter";

        TopTab _topTab = TopTab.Pick;
        bool _topTabDecided; // 覚えた値が無ければ最初の Refresh で Custom のオン・オフから決める
        string _pickFilter = FilterAll;

        void LoadUiPrefs()
        {
            _topTabDecided = EditorPrefs.HasKey(PrefTopTab);
            _topTab = EditorPrefs.GetInt(PrefTopTab, 0) == 1 ? TopTab.Custom : TopTab.Pick;
            _pickFilter = EditorPrefs.GetString(PrefPickFilter, FilterAll);
            if (string.IsNullOrEmpty(_pickFilter)) _pickFilter = FilterAll;
        }

        void SaveUiPrefs()
        {
            EditorPrefs.SetInt(PrefTopTab, (int)_topTab);
            EditorPrefs.SetString(PrefPickFilter, _pickFilter ?? FilterAll);
        }

        // 初回は Custom がオンなら「カスタムする」。2回目からは覚えた方（Refresh では切り替えない）
        void DecideFirstTopTab()
        {
            if (_topTabDecided || _target == null || !_target.IsValid) return;
            _topTab = _customOn ? TopTab.Custom : TopTab.Pick;
            _topTabDecided = true;
        }

        // 一度だけ組む（描いている途中の IMGUIContainer を消さないため）
        VisualElement _detailHost, _notFoundHost, _tabsRow, _pickRoot, _customRoot, _bakeCard, _panelWarnings;
        readonly List<IMGUIContainer> _imguis = new List<IMGUIContainer>();
        readonly List<KeyValuePair<TopTab, VisualElement>> _topTabEls = new List<KeyValuePair<TopTab, VisualElement>>();
        string _sigTarget;
        bool _syncQueued;

        public void CreateGUI()
        {
            _imguis.Clear();
            ResetExtraLabels();
            var body = BuildFrame();

            _detailHost = new VisualElement();
            body.Add(_detailHost);
            _notFoundHost = new VisualElement();
            _notFoundHost.AddToClassList("chct-card");
            body.Add(_notFoundHost);

            _panelWarnings = AddImgui(body, DrawWarningsIMGUI, "chct-warnings");

            _tabsRow = BuildTopTabs();
            body.Add(_tabsRow);

            _pickRoot = BuildPickTab();
            body.Add(_pickRoot);
            _customRoot = BuildCustomTab();
            body.Add(_customRoot);

            _bakeCard = BuildBakeCard();
            body.Add(_bakeCard);

            // 画面のどこで手を離しても後始末する（IMGUIContainer の先頭でも呼ぶ。2回目は何もしない）
            rootVisualElement.RegisterCallback<MouseUpEvent>(_ => OnMouseReleased(), TrickleDown.TrickleDown);
            rootVisualElement.RegisterCallback<GeometryChangedEvent>(_ => { foreach (var g in _tileGrids) LayoutGrid(g); });

            var restore = _scroll.y;
            _uiScroll.verticalScroller.valueChanged += v => _scroll.y = v;
            _uiScroll.schedule.Execute(() => { if (_uiScroll != null) _uiScroll.scrollOffset = new Vector2(0f, restore); }).StartingIn(30);

            // 保険の見比べ（読むだけ）。塗ったときのメッセージを消すのもここ
            rootVisualElement.schedule.Execute(() => SyncUI(false)).Every(500);

            _uiBuilt = true;
            _sigTarget = null;
            ResetPickSignatures();
            ResetCustomSignatures();
            SyncUI(true);
        }

        // IMGUIContainer の中から呼ばれることがあるため、木はその場で触らず次のフレームで合わせる
        void RequestUiSync()
        {
            if (!_uiBuilt || _syncQueued) return;
            _syncQueued = true;
            rootVisualElement.schedule.Execute(() =>
            {
                if (!_syncQueued) return;
                _syncQueued = false;
                SyncUI(false);
            });
        }

        bool _refreshedSinceSync;

        // 読むだけ（Hierarchy にも Prefab にも書かない）。IMGUI の欄の並べ直しは変化があったときだけ
        void SyncUI(bool force)
        {
            if (!_uiBuilt || _detailHost == null) return;
            _syncQueued = false;
            var valid = _target != null && _target.IsValid;
            var changed = SyncTarget(valid);
            Show(_panelWarnings, valid && (_bakedMaterialFound || _materialMismatch || _copiedHair || _inactiveNode != null || SelectorOffNode() != null));
            Show(_tabsRow, valid);
            var pick = valid && _topTab == TopTab.Pick;
            var custom = valid && _topTab == TopTab.Custom;
            if (_pickRoot.style.display != (pick ? DisplayStyle.Flex : DisplayStyle.None) || _customRoot.style.display != (custom ? DisplayStyle.Flex : DisplayStyle.None)) changed = true;
            Show(_pickRoot, pick);
            Show(_customRoot, custom);
            foreach (var kv in _topTabEls) kv.Value.EnableInClassList("is-selected", kv.Key == _topTab);
            if (pick) changed |= SyncPickTab();
            if (custom) changed |= SyncCustomTab();
            Show(_bakeCard, custom && BakedToolPresent);
            if (changed || force || _refreshedSinceSync) MarkImguiDirty();
            _refreshedSinceSync = false;
            SyncScenePalette();
        }

        void MarkImguiDirty()
        {
            foreach (var c in _imguis)
            {
                c.MarkDirtyLayout();
                c.MarkDirtyRepaint();
            }
        }

        VisualElement AddImgui(VisualElement parent, Action draw, string name)
        {
            var c = MakeImgui(draw, name);
            _imguis.Add(c);
            var panel = WrapImgui(c);
            parent.Add(panel);
            return panel;
        }

        void DrawWarningsIMGUI()
        {
            if (_target == null || !_target.IsValid) return;
            DrawStateWarnings();
        }

        // ---- 帯の対象・詳細 ----
        bool SyncTarget(bool valid)
        {
            var sig = valid
                ? "ok|" + AvatarName() + "|" + _productName + "|" + AutoFoundMessage() + "|" + GetHierarchyPath(_target.Custom.transform) + "|" + _productCount
                : "nf|" + _infoState + "|" + _infoNeed + "|" + BuildNotFoundMessage();
            if (sig == _sigTarget) return false;
            _sigTarget = sig;
            _detailHost.Clear();
            _notFoundHost.Clear();
            Show(_notFoundHost, !valid);
            Show(_detailHost, valid);

            if (!valid && _infoState != InfoState.Ok)
            {
                _headerTarget.text = "対象：見つかりません";
                var text = new Label(_infoState == InfoState.ToolTooOld ? UiText.InfoToolTooOld(_infoNeed) : UiText.InfoMissing);
                text.AddToClassList("chct-info");
                _notFoundHost.Add(text);
                if (_infoState == InfoState.Missing) _notFoundHost.Add(MakeButton(UiText.InfoShop, null, () => Application.OpenURL(ToolInfo.ShopUrl)));
                return true;
            }

            if (!valid)
            {
                _headerTarget.text = "対象：見つかりません";
                var info = new Label(BuildNotFoundMessage());
                info.AddToClassList("chct-info");
                _notFoundHost.Add(info);
                _notFoundHost.Add(MakeButton("もう一度さがす", null, () => { Refresh(); SyncUI(false); }));
                return true;
            }

            _headerTarget.text = "対象：" + AvatarName();
            var fold = new Foldout { text = "詳細", value = _showDetail };
            fold.AddToClassList("chct-detail");
            fold.RegisterValueChangedCallback(e => { if (e.target == fold) _showDetail = e.newValue; });
            var auto = AutoFoundMessage();
            if (auto != null) fold.Add(Note(auto));
            if (!string.IsNullOrEmpty(_productName)) fold.Add(Note("商品：" + _productName));
            fold.Add(Note("Hierarchy の場所：" + GetHierarchyPath(_target.Custom.transform)));
            fold.Add(Note("色を選んでも見た目が変わらないときは、メニューの Tools > NDM Framework > Configure Previews でプレビューがオフになっていないか確認してください。"));
            fold.Add(MakeButton("Hierarchy で「Custom」を選択", "chct-btn--small", () =>
            {
                if (_target != null && _target.IsValid) Selection.activeGameObject = _target.Custom;
            }));
            _detailHost.Add(fold);
            SyncTargetExtras();
            return true;
        }

        string AvatarName() => _target != null && _target.Avatar != null ? _target.Avatar.name : "(名前なし)";

        // ---- 上のタブ ----
        VisualElement BuildTopTabs()
        {
            var row = new VisualElement();
            row.AddToClassList("chct-tabs");
            _topTabEls.Clear();
            foreach (var t in new[] { TopTab.Pick, TopTab.Custom })
            {
                var tab = t;
                var el = new Label(t == TopTab.Pick ? UiText.TabPick : UiText.TabCustom);
                if (t == TopTab.Pick) BreakWhenNarrow(el, UiText.TabPickHead, UiText.TabPickTail);
                el.AddToClassList("chct-tab");
                el.AddToClassList(HeadingClass);
                el.AddManipulator(new Clickable(() => OnTopTabClicked((int)tab)));
                row.Add(el);
                _topTabEls.Add(new KeyValuePair<TopTab, VisualElement>(t, el));
            }
            return row;
        }

        void OnTopTabClicked(int tab)
        {
            var t = tab == 1 ? TopTab.Custom : TopTab.Pick;
            _topTabDecided = true;
            if (_topTab == t) return;
            if (t == TopTab.Pick) StopPicking();
            _topTab = t;
            Show(_strandNoticeBox, false);
            SaveUiPrefs();
            SyncUI(false);
        }

        // ---- 焼き込み ----
        VisualElement BuildBakeCard()
        {
            var card = Card(null);
            var fold = new Foldout { text = "※シェイプキーにより色がずれる方用", value = false };
            fold.AddToClassList("chct-fold");
            fold.Add(MakeButton("焼き込みツールを開く", null, OpenBakedTool));
            card.Add(fold);
            return card;
        }

        // ---- 部品 ----
        static VisualElement Card(string title)
        {
            var card = new VisualElement();
            card.AddToClassList("chct-card");
            if (string.IsNullOrEmpty(title)) return card;
            var h = new Label(title);
            h.AddToClassList("chct-card__title");
            h.AddToClassList(HeadingClass);
            card.Add(h);
            return card;
        }

        static Label Note(string text)
        {
            var l = new Label(text);
            l.AddToClassList("chct-note");
            return l;
        }

        static Label Strong(string text)
        {
            var l = new Label(text);
            l.AddToClassList("chct-strong");
            l.AddToClassList(HeadingClass);
            return l;
        }

        static Label GroupTitle(string text)
        {
            var l = new Label(text);
            l.AddToClassList("chct-group-title");
            l.AddToClassList(HeadingClass);
            return l;
        }

        static Label MakeButton(string text, string extraClass, Action onClick)
        {
            var b = new Label(text);
            b.AddToClassList("chct-btn");
            b.AddToClassList(HeadingClass);
            if (!string.IsNullOrEmpty(extraClass)) b.AddToClassList(extraClass);
            b.AddManipulator(new Clickable(onClick));
            return b;
        }

        static void BreakWhenNarrow(Label label, string head, string tail)
        {
            label.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                var width = label.contentRect.width;
                if (float.IsNaN(width) || width < 1f) return;
                var need = label.MeasureTextSize(head + tail, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                var text = need > width + 0.5f ? head + "\n" + tail : head + tail;
                if (label.text != text) label.text = text;
            });
        }

        static Label Chip(string text, Action onClick)
        {
            var c = new Label(text);
            c.AddToClassList("chct-chip");
            c.AddToClassList(HeadingClass);
            c.AddManipulator(new Clickable(onClick));
            return c;
        }

        static VisualElement Row(string extraClass = null)
        {
            var r = new VisualElement();
            r.AddToClassList("chct-row");
            if (!string.IsNullOrEmpty(extraClass)) r.AddToClassList(extraClass);
            return r;
        }

        static void Slices(Rect r, int n, Func<int, Color> colorAt, Action<Rect, Color> add)
        {
            var w = r.width / n;
            for (var i = 0; i < n; i++) add(new Rect(r.x + i * w, r.y, w + 0.5f, r.height), colorAt(i));
        }
#endif

        sealed class PaintBox : VisualElement
        {
            public Action<Rect, Action<Rect, Color>> Painter;
            readonly List<KeyValuePair<Rect, Color>> _quads = new List<KeyValuePair<Rect, Color>>();

            public PaintBox()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            void Draw(MeshGenerationContext ctx)
            {
                var r = new Rect(0f, 0f, layout.width, layout.height);
                if (Painter == null || float.IsNaN(r.width) || r.width < 1f || r.height < 1f) return;
                _quads.Clear();
                Painter(r, (q, c) => _quads.Add(new KeyValuePair<Rect, Color>(q, c)));
                if (_quads.Count == 0) return;
                var mesh = ctx.Allocate(_quads.Count * 4, _quads.Count * 6);
                for (var i = 0; i < _quads.Count; i++)
                {
                    var q = _quads[i].Key;
                    var c = _quads[i].Value;
                    c.a = 1f;
                    mesh.SetNextVertex(new Vertex { position = new Vector3(q.xMin, q.yMin, Vertex.nearZ), tint = c });
                    mesh.SetNextVertex(new Vertex { position = new Vector3(q.xMax, q.yMin, Vertex.nearZ), tint = c });
                    mesh.SetNextVertex(new Vertex { position = new Vector3(q.xMax, q.yMax, Vertex.nearZ), tint = c });
                    mesh.SetNextVertex(new Vertex { position = new Vector3(q.xMin, q.yMax, Vertex.nearZ), tint = c });
                    var b = (ushort)(i * 4);
                    mesh.SetNextIndex(b);
                    mesh.SetNextIndex((ushort)(b + 1));
                    mesh.SetNextIndex((ushort)(b + 2));
                    mesh.SetNextIndex(b);
                    mesh.SetNextIndex((ushort)(b + 2));
                    mesh.SetNextIndex((ushort)(b + 3));
                }
            }
        }
    }
}
#endif
