#if UNITY_EDITOR
// versionDefines では「無いとき」のシンボルを作れないため、PRESENT の裏返しで作る
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System.Collections.Generic;
using System.Linq;
using net.rs64.TexTransTool;
using net.rs64.TexTransTool.Decal;
using net.rs64.TexTransTool.IslandSelector;
using UnityEditor;
using UnityEngine;

namespace AtelierCloveria.CustomHairColorTool
{
    public sealed partial class CustomHairColorToolWindow
    {
        [SerializeField] List<int> _pinOrigIds = new List<int>(); // Unpack した商品で「最初に戻す」に使う
        [SerializeField] List<bool> _pinOrigOn = new List<bool>();
        Dictionary<int, bool> _pinOrig;

        bool _picking;
        ColoringMode _pickMode;
        List<StrandIsland> _pickIslands;
        StrandColorPins _pickMatchedTo;
        int _pickSignature;
        double _pickCheckedAt;
        readonly Dictionary<SceneView, bool> _pickMouseMoveBefore = new Dictionary<SceneView, bool>();
        int _pickHover = -1;
        string _pickMessage;
        double _pickMessageAt;
        [SerializeField] bool _pickHidTools; // スクリプトの読み直し後も戻せるよう保存する
        int[] _pickCounts = new int[5];
        // 選んでいる間は光を止める（毛束を選ぶたびに光の画像を作り直して重いため）
        // 側とモードは保存する（スクリプトの読み直しで終わっても戻せるように）
        [SerializeField] int _pickGlowSide = -1;
        [SerializeField] int _pickGlowMode;
        [System.NonSerialized] ColoringProduct _pickGlowTarget;
        bool _pickDiffers;
        GUIStyle _sceneLabelStyle;
        static readonly Color SceneLabelBack = new Color32(31, 35, 38, 240);
        static readonly Color SceneLabelInk = new Color32(0xE8, 0xEE, 0xEC, 0xFF);

        const double PickMessageSeconds = 4.0;
        const double PickRecheckSeconds = 0.25;

        StrandColorPins CurrentPins => _target != null && _target.IsValid && _target.Has(_mode) ? _target.ModeParts[_mode].Pins : null;

        bool PaintPick => CurrentPins != null && CurrentPins.Kind == PinKind.Paint;

        bool PickAvailable => _picking && _target != null && _target.IsValid && _customOn && _mode == _pickMode && CurrentPins != null;

        Dictionary<int, bool> PinOriginals
        {
            get
            {
                if (_pinOrig != null) return _pinOrig;
                _pinOrig = new Dictionary<int, bool>();
                for (var i = 0; i < Mathf.Min(_pinOrigIds.Count, _pinOrigOn.Count); i++) _pinOrig[_pinOrigIds[i]] = _pinOrigOn[i];
                return _pinOrig;
            }
        }

        // つながりの無い目印は最初に見たときの値を覚える（ウィンドウの中だけ）
        void RefreshPick()
        {
            if (!_picking && _pickHidTools) { Tools.hidden = false; _pickHidTools = false; } // 選んでいる途中でスクリプトが読み直された
            if (!_picking && _pickGlowSide >= 0) ResumePickGlow();
            _pickCounts = new int[5];
            _pickDiffers = false;
            if (_target == null || !_target.IsValid) return;
            foreach (var mt in _target.ModeParts.Values)
            {
                if (mt.Pins == null) continue;
                foreach (var pin in mt.Pins.AllPins)
                {
                    if (pin == null || PrefabUtility.GetCorrespondingObjectFromSource(pin.gameObject) != null) continue;
                    var id = pin.gameObject.GetInstanceID();
                    if (PinOriginals.ContainsKey(id)) continue;
                    PinOriginals[id] = pin.gameObject.activeSelf;
                    _pinOrigIds.Add(id);
                    _pinOrigOn.Add(pin.gameObject.activeSelf);
                }
            }
            var ps = CurrentPins;
            if (ps == null) return;
            _pickCounts = HairColorCore.CountStrandsPerColor(ps);
            foreach (var pin in ps.AllPins)
            {
                var want = HairColorCore.GetOriginalStrandPinActive(pin, PinOriginals);
                if (want.HasValue && pin.gameObject.activeSelf != want.Value) { _pickDiffers = true; break; }
            }
            RefreshPalettePick(ps);
        }

        // オフだと TTT はその Decal で何も塗らない（単色も目印で塗る毛束を決めるため単色にも効く）
        GameObject SelectorOffNode()
        {
            if (_target == null || !_target.IsValid || !_customOn || !_target.Has(_mode)) return null;
            var product = HairColorCore.GetProductRoot(_target);
            if (product == null || !product.activeInHierarchy) return null; // 商品ごとオフのときは別の注意（_inactiveNode）
            foreach (var d in _target.ModeParts[_mode].Decals)
            {
                var sel = d != null ? d.IslandSelector : null;
                if (sel == null || sel.gameObject.activeInHierarchy) continue;
                GameObject top = null;
                for (var t = sel.transform; t != null && t != product.transform; t = t.parent) if (!t.gameObject.activeSelf) top = t.gameObject;
                if (top != null) return top;
            }
            return null;
        }

        string FreshPickMessage => !string.IsNullOrEmpty(_pickMessage) && EditorApplication.timeSinceStartup - _pickMessageAt < PickMessageSeconds ? _pickMessage : null;

        void StartPicking()
        {
            var ps = CurrentPins;
            if (ps == null) return;
            _pickMode = _mode;
            _pickIslands = null;
            _pickMatchedTo = null;
            _pickHover = -1;
            if (!EnsurePickIslands() || _pickIslands.Count == 0)
            {
                SetPickMessage("Scene でクリックできる髪が見つかりません（髪の Renderer がオフになっていないか確かめてください）。");
                return;
            }
            if (!_picking)
            {
                SceneView.duringSceneGui -= OnPickSceneGUI;
                SceneView.duringSceneGui += OnPickSceneGUI;
                EditorApplication.playModeStateChanged -= OnPickPlayModeChanged;
                EditorApplication.playModeStateChanged += OnPickPlayModeChanged; // ドメインを読み直さない設定でも Play に入ったら終える
                if (!Tools.hidden) { Tools.hidden = true; _pickHidTools = true; } // ハンドルにクリックを取られないため（終えたら戻す）
                PausePickGlow();
            }
            _picking = true;
            ShowScenePalette();
            GUIUtility.keyboardControl = 0;
            rootVisualElement.focusable = true;
            rootVisualElement.Focus();
            SetPickMessage(null);
            SceneView.RepaintAll();
            Repaint();
        }

        void StopPicking()
        {
            if (_picking)
            {
                SceneView.duringSceneGui -= OnPickSceneGUI;
                EditorApplication.playModeStateChanged -= OnPickPlayModeChanged;
                if (_pickHidTools) { Tools.hidden = false; _pickHidTools = false; }
            }
            ResumePickGlow();
            foreach (var kv in _pickMouseMoveBefore) if (kv.Key != null) kv.Key.wantsMouseMove = kv.Value;
            _pickMouseMoveBefore.Clear();
            _picking = false;
            HideScenePalette();
            _pickHover = -1;
            _pickIslands = null;
            _pickMatchedTo = null;
            SceneView.RepaintAll();
            Repaint();
        }

        void PausePickGlow()
        {
            if (_target == null || !_target.IsValid || !_target.Has(_mode)) return;
            var side = HairColorCore.GetGlowingColorIndex(_target.ModeParts[_mode].Glow);
            if (side < 0) return;
            _pickGlowSide = side;
            _pickGlowMode = (int)_mode;
            _pickGlowTarget = _target;
            HairColorCore.SetGlowPaused(_target.ModeParts[_mode].Glow, true, side);
            WatchPickSaving(true);
            KeepRepaintingScenes();
            QueueRefresh(); // Refresh の中から呼ばれることがあるため
        }

        // 選んでいる間に光らせる側を自分で選んだら戻さない
        void ResumePickGlow()
        {
            if (_pickGlowSide < 0) return;
            var side = _pickGlowSide;
            var mode = (ColoringMode)_pickGlowMode;
            var target = _pickGlowTarget != null && _pickGlowTarget.IsValid ? _pickGlowTarget : _target;
            _pickGlowSide = -1;
            _pickGlowTarget = null;
            WatchPickSaving(false);
            if (target == null || !target.IsValid || !target.Has(mode))
            {
                HairColorCore.ForgetAllGlowPauses();
                return;
            }
            var g = target.ModeParts[mode].Glow;
            if (g == null)
            {
                HairColorCore.ForgetAllGlowPauses();
                return;
            }
            if (HairColorCore.GetGlowingColorIndex(g) >= 0) HairColorCore.ForgetGlowPause(g);
            else HairColorCore.SetGlowPaused(g, false, side);
            KeepRepaintingScenes();
            QueueRefresh();
        }

        void KeepPickGlowAfterUndo()
        {
            if (!_picking) return;
            if (_target == null || !_target.IsValid || !_target.Has(_mode)) return;
            var g = _target.ModeParts[_mode].Glow;
            if (g == null) return;
            if (HairColorCore.GetGlowingColorIndex(g) >= 0)
            {
                HairColorCore.ForgetGlowPause(g);
                _pickGlowSide = -1;
                _pickGlowTarget = null;
                WatchPickSaving(false);
                return;
            }
            if (!HairColorCore.IsGlowPaused(g))
            {
                var was = _pickGlowSide;
                if (was >= 0 && _pickGlowMode == (int)_mode && was < g.Decals.Length && g.Decals[was] != null && HairColorCore.PausedGlowSide(g) == was)
                {
                    _pickGlowTarget = _target;
                    HairColorCore.SetGlowPaused(g, true, was);
                    WatchPickSaving(true);
                    return;
                }
                _pickGlowSide = -1;
                return;
            }
            var side = HairColorCore.PausedGlowSide(g);
            if (side < 0) HairColorCore.ForgetGlowPause(g);
            _pickGlowSide = side;
            _pickGlowMode = (int)_mode;
            _pickGlowTarget = side >= 0 ? _target : null;
        }

        bool _pickSavingWatched;
        bool _pickGlowWokeForSave;

        void WatchPickSaving(bool on)
        {
            if (_pickSavingWatched == on) return;
            _pickSavingWatched = on;
            if (on)
            {
                UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnPickSceneSaving;
                UnityEditor.SceneManagement.EditorSceneManager.sceneSaved += OnPickSceneSaved;
            }
            else
            {
                UnityEditor.SceneManagement.EditorSceneManager.sceneSaving -= OnPickSceneSaving;
                UnityEditor.SceneManagement.EditorSceneManager.sceneSaved -= OnPickSceneSaved;
            }
        }

        GlowParts PausedGlow
        {
            get
            {
                if (_pickGlowSide < 0) return null;
                var target = _pickGlowTarget != null && _pickGlowTarget.IsValid ? _pickGlowTarget : _target;
                var mode = (ColoringMode)_pickGlowMode;
                return target != null && target.IsValid && target.Has(mode) ? target.ModeParts[mode].Glow : null;
            }
        }

        void OnPickSceneSaving(UnityEngine.SceneManagement.Scene scene, string path)
        {
            var g = PausedGlow;
            if (g == null || g.Node == null || g.Node.scene != scene || !HairColorCore.IsGlowPaused(g)) return;
            HairColorCore.SetGlowPaused(g, false, _pickGlowSide);
            _pickGlowWokeForSave = true;
        }

        void OnPickSceneSaved(UnityEngine.SceneManagement.Scene scene)
        {
            if (!_pickGlowWokeForSave) return;
            _pickGlowWokeForSave = false;
            var g = PausedGlow;
            if (g != null && _picking) HairColorCore.SetGlowPaused(g, true, _pickGlowSide);
        }

        void SetPickMessage(string msg)
        {
            _pickMessage = msg;
            _pickMessageAt = EditorApplication.timeSinceStartup;
        }

        bool EnsurePickIslands()
        {
            var ps = CurrentPins;
            if (ps == null) return false;
            var renderers = HairColorCore.FindStrandPickRenderers(_target, ps, out var materials);
            var sig = PickSignature(renderers, _pickIslands);
            if (_pickIslands == null || sig != _pickSignature)
            {
                _pickIslands = StrandPicker.BuildStrandIslands(renderers, materials);
                _pickMatchedTo = null;
                _pickHover = -1;
                sig = PickSignature(renderers, _pickIslands);
            }
            _pickSignature = sig;
            _pickCheckedAt = EditorApplication.timeSinceStartup;
            if (_pickMatchedTo != ps)
            {
                StrandPicker.RefreshPairPoints(ps.Pairs); // 組の位置は Refresh 時点の値のため、毛束と同じ時点で取り直す
                if (!SamePairPoints(_pickMatchedTo, ps)) StrandPicker.MatchIslandsToPairs(_pickIslands, ps.Pairs);
                _pickMatchedTo = ps;
            }
            return true;
        }

        bool EnsurePickIslandsOnMove()
        {
            if (_pickIslands != null && _pickMatchedTo != null && _pickMatchedTo == CurrentPins && EditorApplication.timeSinceStartup - _pickCheckedAt < PickRecheckSeconds) return true;
            return EnsurePickIslands();
        }

        static bool SamePairPoints(StrandColorPins before, StrandColorPins now)
        {
            if (before == null || before.Pairs.Count != now.Pairs.Count) return false;
            for (var i = 0; i < now.Pairs.Count; i++)
            {
                var a = before.Pairs[i];
                var b = now.Pairs[i];
                if (a.Name != b.Name || a.Point != b.Point || a.Alt.Count != b.Alt.Count) return false;
                for (var k = 0; k < a.Alt.Count; k++) if (a.Alt[k] != b.Alt[k]) return false;
            }
            return true;
        }

        static int PickSignature(List<Renderer> renderers, List<StrandIsland> islands)
        {
            unchecked
            {
                var h = 17;
                foreach (var r in renderers)
                {
                    if (r == null) continue;
                    h = h * 31 + r.GetInstanceID();
                    var mf = r.GetComponent<MeshFilter>();
                    var mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : mf != null ? mf.sharedMesh : null;
                    h = h * 31 + (mesh != null ? mesh.GetInstanceID() : 0);
                    foreach (var m in r.sharedMaterials) h = h * 31 + (m != null ? m.GetInstanceID() : 0);
                }
                if (islands == null) return h;
                foreach (var r in islands.Select(i => i.Renderer).Distinct())
                {
                    if (r == null) continue;
                    h = h * 31 + r.transform.localToWorldMatrix.GetHashCode();
                    if (!(r is SkinnedMeshRenderer s)) continue;
                    if (s.rootBone != null) h = h * 31 + s.rootBone.localToWorldMatrix.GetHashCode();
                    foreach (var b in s.bones) if (b != null) h = h * 31 + b.localToWorldMatrix.GetHashCode();
                    var n = s.sharedMesh != null ? s.sharedMesh.blendShapeCount : 0;
                    for (var i = 0; i < n; i++) h = h * 31 + s.GetBlendShapeWeight(i).GetHashCode();
                }
                return h;
            }
        }

        void OnPickPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.EnteredPlayMode) StopPicking();
        }

        // Alt＋クリックは何もしない（Scene の回転に譲る。Use もしない）
        bool TryPickClick(Event e, Ray ray)
        {
            if (e == null || e.type != EventType.MouseDown || e.button != 0) return false;
            if (e.alt) return false;
            PaintAt(ray);
            try { e.Use(); } catch (System.Exception) { } // バッチの確かめで作った Event でも落ちないように
            return true;
        }

        void ResetPick()
        {
            var ps = CurrentPins;
            if (ps == null) return;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            var group = Undo.GetCurrentGroup();
            var n = ResetPinsToBaseline(ps);
            Undo.CollapseUndoOperations(group);
            _strandNoticePending = null;
            var back = Baseline(_mode) != null ? "最初の塗り分け" : "商品の最初の塗り分け";
            SetPickMessage(n > 0 ? back + "に戻しました（" + n + " か所）。" : back + "のままです。");
            SceneView.RepaintAll();
            Refresh();
            Repaint();
        }

        GUIStyle SceneLabelStyle
        {
            get
            {
                if (_sceneLabelStyle != null && _sceneLabelStyle.normal.background != null) return _sceneLabelStyle;
                var back = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                back.SetPixel(0, 0, SceneLabelBack);
                back.Apply(false, true);
                _sceneLabelStyle = new GUIStyle(EditorStyles.label)
                {
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    wordWrap = false,
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(8, 8, 3, 3),
                    border = new RectOffset(),
                };
                foreach (var s in new[] { _sceneLabelStyle.normal, _sceneLabelStyle.hover, _sceneLabelStyle.active, _sceneLabelStyle.focused })
                {
                    s.background = back;
                    s.textColor = SceneLabelInk;
                }
                return _sceneLabelStyle;
            }
        }

        void OnPickSceneGUI(SceneView sv)
        {
            if (this == null) { SceneView.duringSceneGui -= OnPickSceneGUI; return; }
            if (!PickAvailable) { StopPicking(); RequestUiSync(); return; }
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { e.Use(); StopPicking(); RequestUiSync(); return; }

            if (!_pickMouseMoveBefore.ContainsKey(sv)) _pickMouseMoveBefore[sv] = sv.wantsMouseMove;
            sv.wantsMouseMove = true; // カーソルを動かすだけで MouseMove を届けるため（終えたら戻す）
            var controlId = GUIUtility.GetControlID(FocusType.Passive); // 毎イベント取る（イベントごとに数がずれないため）
            if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(controlId); // Scene の選択を取らせない

            if (e.type == EventType.MouseMove || e.type == EventType.MouseDrag)
            {
                if (EnsurePickIslandsOnMove())
                {
                    var over = StrandPicker.RaycastStrand(_pickIslands, HandleUtility.GUIPointToWorldRay(e.mousePosition), out _);
                    if (over != _pickHover) { _pickHover = over; sv.Repaint(); }
                }
            }

            if (e.type == EventType.MouseDown && e.button == 0 && !OverScenePalette(sv)) TryPickClick(e, HandleUtility.GUIPointToWorldRay(e.mousePosition));

            if (e.type == EventType.Repaint) DrawPickHover(sv);

            Handles.BeginGUI();
            var y = 10f;
            void Line(string s)
            {
                if (string.IsNullOrEmpty(s)) return;
                var size = SceneLabelStyle.CalcSize(new GUIContent(s));
                GUI.Label(new Rect(52f, y, Mathf.Min(size.x + 8f, sv.position.width - 62f), 24f), s, SceneLabelStyle);
                y += 28f;
            }
            PaletteSceneLines(Line);
            Line(PaletteHoverText());
            if (!string.IsNullOrEmpty(_pickMessage) && EditorApplication.timeSinceStartup - _pickMessageAt < PickMessageSeconds) Line(_pickMessage);
            Handles.EndGUI();
        }
    }
}
#endif
#endif
