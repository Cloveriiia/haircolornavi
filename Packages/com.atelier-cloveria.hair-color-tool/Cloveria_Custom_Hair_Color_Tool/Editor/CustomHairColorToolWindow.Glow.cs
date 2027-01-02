#if UNITY_EDITOR
// versionDefines では「無いとき」のシンボルを作れないため、PRESENT の裏返しで作る
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System;
using System.Collections.Generic;
using System.Linq;
using net.rs64.TexTransTool;
using net.rs64.TexTransTool.Decal;
using UnityEditor;
using UnityEngine;

namespace AtelierCloveria.CustomHairColorTool
{
    public sealed partial class CustomHairColorToolWindow
    {
        const float GlowStrengthMax = 6f;
        const float GlowStrengthDefault = 0.6f;
        const float FlowSpeedMin = 0.1f;
        const float FlowSpeedMax = 2f;
        const double GlowWriteInterval = 0.3; // ドラッグ中の書き込みの間引き（発光マップのプレビューの作り直しが重いため）

        [SerializeField] bool[] _glowOwnColor = new bool[ColoringModes.All.Length];

        int _glowingColorIndex = -1;
        Color _glowColor = Color.white;
        float _glowStrength = GlowStrengthDefault;
        bool _glowHasFlow;
        bool _glowFlowOn;
        int _glowPattern = -1;
        bool _glowFlowReverse;
        float _glowFlowSpeed;
        bool _glowMaterialHit;
        bool _glowPending;
        double _glowLastWrite;
        bool _glowMenuOn;
        (int blocked, int all) _glowMenuBlocked;

        GlowParts CurrentGlow => _target != null && _target.IsValid && _target.Has(_mode) ? _target.ModeParts[_mode].Glow : null;

        GlowParts FlowGlow => _colorGlowOn ? HairColorCore.FindColorGlow(_target) : CurrentGlow;

        bool GlowOwnColor(ColoringMode mode)
        {
            if (_glowOwnColor == null || _glowOwnColor.Length < ColoringModes.All.Length) Array.Resize(ref _glowOwnColor, ColoringModes.All.Length);
            return _glowOwnColor[(int)mode];
        }

        bool GlowLit => _colorGlowOn || _glowingColorIndex >= 0;

        int[] GlowLitSet => _colorGlowOn ? _colorGlowColors ?? VisibleParts(_mode).ToArray() : _glowingColorIndex >= 0 ? new[] { _glowingColorIndex } : new int[0];

        bool GlowUsesHairColor => GlowLit ? _colorGlowOn : CurrentGlow == null || !GlowOwnColor(_mode);

        void RefreshGlow()
        {
            RefreshColorGlow();
            var g = CurrentGlow;
            _glowingColorIndex = HairColorCore.GetGlowingColorIndex(g);
            if (g != null && (_glowingColorIndex >= 0 || _colorGlowOn))
            {
                GlowOwnColor(_mode);
                _glowOwnColor[(int)_mode] = !_colorGlowOn;
            }
            if (g != null)
            {
                _glowColor = HairColorCore.GetGlowColor(g);
                if (!_glowPending) _glowStrength = HairColorCore.GetGlowStrength(g); // 間引き中の値を、書く前の値で上書きしない
                _glowMaterialHit = HairColorCore.IsGlowMaterialOnAvatar(_target, g);
            }
            var f = FlowGlow;
            if (!_glowPending) _glowFlowSpeed = HairColorCore.GetGlowFlowSpeed(f);
            _glowHasFlow = HairColorCore.CanFlowGlow(_target, f);
            _glowFlowOn = _glowHasFlow && HairColorCore.IsGlowFlowOn(f);
            _glowFlowReverse = HairColorCore.IsGlowFlowReverse(f);
            _glowPattern = HairColorCore.GetGlowPattern(f);
            RefreshWave(f);
            _glowMenuOn = HairColorCore.IsGlowMenuOn(_target);
            _glowMenuBlocked = GlowLit ? HairColorCore.CountGlowMenuBlocked(_target, f) : (0, 0);
        }

        bool AnyGlowPending => _glowPending || _colorGlowPending;

        void FlushGlowPending()
        {
            if (!AnyGlowPending) return;
            if (_glowPending)
            {
                _glowPending = false;
                var g = CurrentGlow;
                if (g != null) HairColorCore.SetGlowStrength(g, _glowStrength);
                if (_glowHasFlow) HairColorCore.SetGlowFlowSpeed(FlowGlow, _glowFlowSpeed);
                if (_glowWave) HairColorCore.SetWaveMotion(FlowGlow, _waveSeconds, _waveBreath);
                if (_glowWave && _waveColorMoved) HairColorCore.SetWaveColors(FlowGlow, _waveColorA, _waveColorB);
                _waveColorMoved = false;
            }
            FlushColorGlowPending();
            _glowLastWrite = EditorApplication.timeSinceStartup;
            SceneView.RepaintAll();
        }

        void QueueGlowWrite()
        {
            _glowPending = true;
            if (EditorApplication.timeSinceStartup - _glowLastWrite >= GlowWriteInterval) FlushGlowPending();
        }

        // ---- 光らせる ----
        // 確かめた範囲の NDMF が無いとアップロードしても光らない（発光の設定を入れるのが NDMF のプラグインのため）
#if AC_CHCT_NDMF_PRESENT
        static readonly bool NdmfReady = true;
#else
        static readonly bool NdmfReady = false;
#endif

        void DrawGlowWarningsIMGUI()
        {
            if (_target == null || !_target.IsValid || !_customOn || (CurrentGlow == null && ColorGlowSource == null)) return;
            if (!NdmfReady) GUILayout.Label("光らせる機能には NDMF（1.7 以上・2.0 未満）が必要です。いまの環境では、アップロードしても光りません。", ImguiSkin.Warn);
            else if (_copiedHair && _materialMismatch) GUILayout.Label("髪のマテリアルが、同じ名前の複製に替わっているため、光りません。上の「複製のマテリアルにも色を付ける」を押してください。", ImguiSkin.Warn);
            else if (_materialMismatch) GUILayout.Label("髪のマテリアルが商品の想定と違うため、光らせられません。", ImguiSkin.Warn);
            else if (CurrentGlow != null ? !_glowMaterialHit : !_colorGlowHit) GUILayout.Label("髪のマテリアルが商品の想定と違うので光らせられません（髪のマテリアルを差し替えているときなど）。", ImguiSkin.Warn);
        }

        void SetGlowColor(Color c)
        {
            var g = CurrentGlow;
            if (g == null) return;
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            _glowColor = c;
            HairColorCore.SetGlowColor(g, c);
            SceneView.RepaintAll();
        }

        void SetGlowStrength(float s)
        {
            BeginDragUndo();
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            _glowStrength = s;
            QueueGlowWrite();
        }

        void SetGlowSpeed(float speed)
        {
            BeginDragUndo();
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            _glowFlowSpeed = speed;
            QueueGlowWrite();
        }

        void SetGlowingColorIndex(int side)
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            FlushGlowPending();
            if (NeverLit) StartGlowMenu(CurrentGlow);
            HairColorCore.SetGlowingColorIndex(_target, _mode, side);
            SmoothForWave(CurrentGlow);
            SceneView.RepaintAll();
            Refresh();
        }

        void TurnOffGlow()
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            FlushGlowPending();
            HairColorCore.TurnOffColorGlow(_target);
            HairColorCore.SetGlowingColorIndex(_target, _mode, -1);
            SceneView.RepaintAll();
            Refresh();
        }

        void SetGlowOwnColor(bool own)
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            FlushGlowPending();
            GlowOwnColor(_mode);
            _glowOwnColor[(int)_mode] = own;
            var fresh = !own && FreshColorGlow;
            if (own) HairColorCore.SetGlowingColorIndex(_target, _mode, GlowLitSet.DefaultIfEmpty(0).First());
            else HairColorCore.TurnOnColorGlow(_target, _mode, new[] { _glowingColorIndex });
            CarryGlowLook(own);
            if (fresh) StartColorGlowRange();
            SceneView.RepaintAll();
            Refresh();
        }

        void StartGlowMenu(GlowParts g)
        {
            var (blocked, all) = HairColorCore.CountGlowMenuBlocked(_target, g);
            if (blocked < all) HairColorCore.SetGlowMenu(_target, true);
        }

        void SetGlowMenu(bool on)
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            FlushGlowPending();
            HairColorCore.SetGlowMenu(_target, on);
            Refresh();
        }

        // 編集中の Scene は何か変わったときしか描き直さないため、流れる光が止まって見える
        // スイッチがオンで流している間だけ Scene の Always Refresh をオンにし、終わったら Scene ごとに元へ戻す（もとからオンの Scene は触らない）
        const string FlowRefreshKey = ToolInfo.ToolName + ".FlowRefreshViews";
        [NonSerialized] bool _flowSmooth;

        bool FlowRefreshWanted => !EditorApplication.isPlayingOrWillChangePlaymode && _topTab == TopTab.Custom && _glowTab && _target != null && _target.IsValid && _customOn
                                  && _flowSmooth && GlowLit && (_glowWave || (_glowHasFlow && _glowFlowOn));

        HashSet<int> FlowForcedViews()
        {
            var text = SessionState.GetString(FlowRefreshKey, "");
            return new HashSet<int>(text.Split(',').Where(s => s.Length > 0).Select(int.Parse));
        }

        void SaveFlowForcedViews(HashSet<int> ids) => SessionState.SetString(FlowRefreshKey, string.Join(",", ids));

        void TickFlowRepaint()
        {
            EndWaveColorDrag();
            if (!FlowRefreshWanted)
            {
                RestoreFlowRefresh();
                return;
            }
            HairColorCore.SetWavePreview(HoldWaveColor ? _waveStill : -1);
            var forced = FlowForcedViews();
            var changed = forced.RemoveWhere(id => !(EditorUtility.InstanceIDToObject(id) is SceneView)) > 0;
            foreach (SceneView sv in SceneView.sceneViews)
            {
                if (sv == null || forced.Contains(sv.GetInstanceID()) || sv.sceneViewState.alwaysRefresh) continue;
                sv.sceneViewState.alwaysRefresh = true;
                forced.Add(sv.GetInstanceID());
                sv.Repaint();
                changed = true;
            }
            if (changed) SaveFlowForcedViews(forced);
        }

        void RestoreFlowRefresh()
        {
            HairColorCore.SetWavePreview(_waveStill);
            var forced = FlowForcedViews();
            if (forced.Count == 0) return;
            foreach (var id in forced)
            {
                if (!(EditorUtility.InstanceIDToObject(id) is SceneView sv)) continue;
                sv.sceneViewState.alwaysRefresh = false;
                sv.Repaint();
            }
            SaveFlowForcedViews(new HashSet<int>());
        }

        // 0＝流さない、1＝上から下、2＝下から上
        void SetGlowFlow(int dir)
        {
            var g = FlowGlow;
            if (g == null) return;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            FlushGlowPending();
            _glowFlowOn = dir != 0;
            if (dir != 0) _glowFlowReverse = dir == 2;
            HairColorCore.SetGlowFlow(g, _glowFlowOn, _glowFlowReverse);
            SceneView.RepaintAll();
            Refresh();
        }

        void SetGlowPattern(int index)
        {
            var g = FlowGlow;
            if (g == null) return;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            FlushGlowPending();
            if (_glowWave && _glowHasFlow && index > 0 && !_glowFlowOn) HairColorCore.SetGlowFlow(g, true, _glowFlowReverse);
            if (_glowHasFlow) HairColorCore.SetGlowPattern(g, index);
            else HairColorCore.TurnOffGlowWave(g);
            SceneView.RepaintAll();
            Refresh();
        }
    }
}
#endif
#endif
