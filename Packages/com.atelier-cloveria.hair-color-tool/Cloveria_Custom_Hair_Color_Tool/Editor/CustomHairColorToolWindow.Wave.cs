#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace AtelierCloveria.CustomHairColorTool
{
    public sealed partial class CustomHairColorToolWindow
    {
        const double WaveHoldSeconds = 0.6;

        bool _glowWave;
        bool _waveReady;
        bool _waveAuto;
        Color _waveColorA = Color.white, _waveColorB = Color.white;
        float _waveSeconds = WaveDefaults.Seconds;
        float _waveBreath = WaveDefaults.Breath;
        int _waveStill;
        bool _waveColorMoved, _waveColorDrag;
        double _waveColorMovedAt = -WaveHoldSeconds;
        [NonSerialized] bool? _smoothBeforeWave;

        VisualElement _wavePill, _waveBox;
        Label _waveStillNote, _waveAutoText, _waveAutoButton, _waveSecondsValue, _waveBreathValue;
        ColorField _waveFieldA, _waveFieldB;
        Slider _waveSecondsSlider, _waveBreathSlider;

        void RefreshWave(GlowParts g)
        {
            _waveReady = HairColorCore.CanWave(g);
            _glowWave = GlowLit && HairColorCore.IsGlowWaveOn(g);
            if (_glowWave)
            {
                if (!_glowPending)
                {
                    _waveAuto = g.Setting.WaveAuto;
                    _waveColorA = g.Setting.WaveColorA;
                    _waveColorB = g.Setting.WaveColorB;
                    _waveSeconds = g.Setting.WaveSeconds;
                    _waveBreath = g.Setting.WaveBreath;
                }
            }
            else if (_smoothBeforeWave.HasValue && !GlowPaused)
            {
                _flowSmooth = _smoothBeforeWave.Value;
                _smoothBeforeWave = null;
            }
        }

        void StartWave(GlowParts g)
        {
            HairColorCore.TurnOnGlowWave(_target, _mode, g);
            SmoothForWave(g);
        }

        void SmoothForWave(GlowParts g)
        {
            if (!HairColorCore.IsGlowWaveOn(g)) return;
            if (!_smoothBeforeWave.HasValue) _smoothBeforeWave = _flowSmooth;
            _flowSmooth = true;
        }

        void TurnOnWave()
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            FlushGlowPending();
            StartWave(FlowGlow);
            SceneView.RepaintAll();
            Refresh();
        }

        void SetWaveColors(Color a, Color b, int still)
        {
            BeginDragUndo();
            _waveColorDrag = true;
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            _waveAuto = false;
            _waveColorA = a;
            _waveColorB = b;
            _waveStill = still;
            _waveColorMoved = true;
            _waveColorMovedAt = EditorApplication.timeSinceStartup;
            QueueGlowWrite();
            RequestUiSync();
        }

        // 色の窓は別の窓で、手を離したことが届かないため、変わらなくなってからの時間で見る
        bool HoldWaveColor => _waveColorDrag && (GUIUtility.hotControl != 0 || EditorApplication.timeSinceStartup - _waveColorMovedAt < WaveHoldSeconds);

        void EndWaveColorDrag()
        {
            if (!_waveColorDrag || HoldWaveColor) return;
            _waveColorDrag = false;
            OnMouseReleased();
        }

        void SetWaveAuto()
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            FlushGlowPending();
            HairColorCore.SetWaveAuto(_target, _mode, FlowGlow);
            SceneView.RepaintAll();
            Refresh();
        }

        void SetWaveMotion(float seconds, float breath)
        {
            BeginDragUndo();
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            _waveSeconds = seconds;
            _waveBreath = breath;
            QueueGlowWrite();
        }

        static string WaveSecondsText(float s) => "約" + s.ToString("0.#") + "秒";

        static string WaveBreathText(float b) => b < 0.005f ? "なし" : Mathf.RoundToInt(b * 100f) + "%";

        VisualElement BuildWavePill()
        {
            _wavePill = new Label("ウェーブ");
            _wavePill.AddToClassList("chct-pill");
            _wavePill.AddToClassList("chct-pill--pattern");
            _wavePill.AddToClassList(HeadingClass);
            _wavePill.AddManipulator(new Clickable(OnWaveClicked));
            return _wavePill;
        }

        VisualElement BuildWaveBox()
        {
            _waveBox = new VisualElement();
            _waveBox.Add(GlowLabel("ウェーブの色"));
            var colors = Row();
            _waveFieldA = WaveColorField(colors, "色1", c => SetWaveColors(c, _waveColorB, 0));
            _waveFieldB = WaveColorField(colors, "色2", c => SetWaveColors(_waveColorA, c, 1));
            _waveBox.Add(colors);
            var auto = Row();
            _waveAutoText = Note("");
            _waveAutoText.style.flexGrow = 1f;
            _waveAutoText.style.flexShrink = 1f;
            auto.Add(_waveAutoText);
            _waveAutoButton = MakeButton("おまかせに戻す", "chct-btn--small", OnWaveAutoClicked);
            _waveAutoButton.style.flexShrink = 0f;
            auto.Add(_waveAutoButton);
            _waveBox.Add(auto);

            _waveBox.Add(GlowLabel("変わる速さ（左がゆっくり・右が速め）"));
            _waveSecondsSlider = new Slider(-WaveDefaults.SecondsMax, -WaveDefaults.SecondsMin);
            _waveSecondsValue = new Label();
            _waveSecondsSlider.RegisterValueChangedCallback(e =>
            {
                var s = Mathf.Round(-e.newValue * 2f) / 2f;
                SetWaveMotion(s, _waveBreath);
                _waveSecondsValue.text = WaveSecondsText(s);
            });
            var seconds = SliderRow(_waveSecondsSlider, _waveSecondsValue);
            _waveSecondsValue.style.width = 52f;
            _waveBox.Add(seconds);

            var more = new Foldout { text = "くわしく", value = false };
            more.AddToClassList("chct-detail");
            more.Add(GlowLabel("呼吸の強さ（左がなし・右がしっかり）"));
            _waveBreathSlider = new Slider(0f, 1f);
            _waveBreathValue = new Label();
            _waveBreathSlider.RegisterValueChangedCallback(e =>
            {
                SetWaveMotion(_waveSeconds, e.newValue);
                _waveBreathValue.text = WaveBreathText(e.newValue);
            });
            more.Add(SliderRow(_waveBreathSlider, _waveBreathValue));
            _waveBox.Add(more);
            _waveStillNote = Note("止めて表示中（VRChat では動きます）");
            _waveBox.Add(_waveStillNote);
            return _waveBox;
        }

        static ColorField WaveColorField(VisualElement row, string text, Action<Color> onChange)
        {
            var box = new VisualElement();
            box.style.flexGrow = 1f;
            box.style.flexBasis = 0f;
            box.Add(GlowLabel(text));
            var field = new ColorField { showAlpha = false, hdr = false, showEyeDropper = true };
            field.RegisterValueChangedCallback(e => onChange(e.newValue));
            box.Add(field);
            row.Add(box);
            return field;
        }

        void SyncWave()
        {
            Show(_wavePill, _waveReady || _glowWave);
            _wavePill.EnableInClassList("is-selected", _glowWave);
            Show(_waveBox, _glowWave);
            Show(_waveStillNote, _glowWave && !_flowSmooth);
            if (!_glowWave) return;
            _waveFieldA.SetValueWithoutNotify(_waveColorA);
            _waveFieldB.SetValueWithoutNotify(_waveColorB);
            _waveAutoText.text = _waveAuto ? "髪の色に合わせた おまかせの2色です" : "自分で選んだ色です";
            _waveAutoButton.SetEnabled(!_waveAuto);
            _waveSecondsSlider.SetValueWithoutNotify(-_waveSeconds);
            _waveSecondsValue.text = WaveSecondsText(_waveSeconds);
            _waveBreathSlider.SetValueWithoutNotify(_waveBreath);
            _waveBreathValue.text = WaveBreathText(_waveBreath);
        }

        void OnWaveClicked()
        {
            if (_target == null || !_target.IsValid || !_customOn || !GlowLit || !_waveReady || _glowWave) return;
            TurnOnWave();
            SyncUI(false);
        }

        void OnWaveAutoClicked()
        {
            if (_target == null || !_target.IsValid || !_customOn || !_glowWave) return;
            SetWaveAuto();
            SyncUI(false);
        }
    }
}
#endif
#endif
