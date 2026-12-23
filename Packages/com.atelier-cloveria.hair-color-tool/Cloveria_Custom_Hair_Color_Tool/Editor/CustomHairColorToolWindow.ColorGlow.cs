#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AtelierCloveria.CustomHairColorTool
{
    public sealed partial class CustomHairColorToolWindow
    {
        bool _colorGlowOn;
        int[] _colorGlowColors;
        bool _colorGlowHit;
        float _colorGlowStrength = HairColorCore.ColorGlowStrengthDefault;
        bool _colorGlowPending;
        bool _colorGlowFade;
        bool _colorGlowFadeAuto;
        [SerializeField] bool _glowRangeFresh;
        float _colorGlowFadeStart = HairColorCore.ColorGlowFadeStartDefault;

        GlowParts ColorGlowSource => HairColorCore.ColorGlowSource(_target, _mode);

        bool ColorGlowReady => NdmfReady && _colorGlowHit;

        void RefreshColorGlow()
        {
            var src = ColorGlowSource;
            _colorGlowOn = HairColorCore.IsColorGlowOn(_target);
            _colorGlowColors = HairColorCore.GetColorGlowColors(_target);
            _colorGlowHit = src != null && HairColorCore.IsGlowMaterialOnAvatar(_target, src);
            if (_colorGlowPending) return;
            var g = src != null ? HairColorCore.FindColorGlow(_target) : null;
            _colorGlowStrength = g != null ? HairColorCore.GetGlowStrength(g) : HairColorCore.ColorGlowStrengthDefault;
            _colorGlowFade = g != null && g.Setting.TipFade;
            _colorGlowFadeAuto = g != null && g.Setting.TipFadeAuto;
            _colorGlowFadeStart = g != null ? g.Setting.TipFadeStart : HairColorCore.ColorGlowFadeStartDefault;
        }

        void TurnOnColorGlow(IEnumerable<int> colors)
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            FlushGlowPending();
            var fromOwn = !_colorGlowOn && _glowingColorIndex >= 0;
            var first = NeverLit;
            var fresh = FreshColorGlow;
            var relit = !GlowLit;
            HairColorCore.TurnOnColorGlow(_target, _mode, colors);
            if (fromOwn) CarryGlowLook(false);
            if (relit) SmoothForWave(HairColorCore.FindColorGlow(_target));
            if (first) StartGlowMenu(HairColorCore.FindColorGlow(_target));
            if (first) StartWave(HairColorCore.FindColorGlow(_target));
            if (first && !GlowHasGradient && HairColorCore.IsGlowWaveOn(HairColorCore.FindColorGlow(_target)))
            {
                if (_mode == ColoringMode.Mesh && colors != null && !GlowListParts.Where(GlowTagShown).All(colors.Contains)) HairColorCore.SetColorGlowFade(_target, _mode, false, HairColorCore.ColorGlowFadeStartDefault, false);
                else HairColorCore.StartWaveRange(_target, _mode);
            }
            else if (fresh) StartColorGlowRange();
            SceneView.RepaintAll();
            Refresh();
        }

        bool NeverLit => !GlowLit && HairColorCore.FindColorGlow(_target) == null && !HairColorCore.HasOwnGlowTrace(_target);

        bool FreshColorGlow
        {
            get
            {
                var fresh = _glowRangeFresh || HairColorCore.FindColorGlow(_target) == null;
                _glowRangeFresh = false;
                return fresh;
            }
        }

        void SetColorGlowColors(IEnumerable<int> colors)
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            FlushGlowPending();
            HairColorCore.SetColorGlowColors(_target, _mode, colors);
            SceneView.RepaintAll();
            Refresh();
        }

        void SetColorGlowStrength(float s)
        {
            BeginDragUndo();
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            _colorGlowStrength = s;
            _colorGlowPending = true;
            if (EditorApplication.timeSinceStartup - _glowLastWrite >= GlowWriteInterval) FlushGlowPending();
        }

        void SetColorGlowFade(bool on, bool auto)
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            FlushGlowPending();
            HairColorCore.SetColorGlowFade(_target, _mode, on, _colorGlowFadeStart, auto);
            SceneView.RepaintAll();
            Refresh();
        }

        void SetColorGlowFadeStart(float start)
        {
            BeginDragUndo();
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            _colorGlowFadeStart = start;
            _colorGlowPending = true;
            _fadeStartMoved = true;
            if (EditorApplication.timeSinceStartup - _glowLastWrite >= GlowWriteInterval) FlushGlowPending();
        }

        void FlushColorGlowPending()
        {
            if (!_colorGlowPending) return;
            _colorGlowPending = false;
            var g = _target != null && _target.IsValid ? HairColorCore.FindColorGlow(_target) : null;
            if (g == null) return;
            HairColorCore.SetGlowStrength(g, _colorGlowStrength);
            HairColorCore.SetColorGlowFade(_target, _mode, _colorGlowFade, _colorGlowFadeStart, _colorGlowFadeAuto && !_fadeStartMoved);
            if (_fadeStartMoved) _colorGlowFadeAuto = false;
            _fadeStartMoved = false;
        }

        bool _fadeStartMoved;
    }
}
#endif
#endif
