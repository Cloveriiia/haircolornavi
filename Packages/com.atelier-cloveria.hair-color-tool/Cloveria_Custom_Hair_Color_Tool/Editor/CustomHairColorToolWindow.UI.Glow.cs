#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace AtelierCloveria.CustomHairColorTool
{
    public sealed partial class CustomHairColorToolWindow
    {
        VisualElement _glowWarnPanel, _glowControls, _glowLit, _glowFlowBox, _glowPatternBox, _glowSpeedBox, _glowSmoothRow, _glowMenuRow;
        Label _glowSourceLabel, _glowFlowLabel;
        Label _glowIdleNote, _glowMenuNote;
        bool _glowGradSeen;
        VisualElement _glowHairBox, _glowFadeRow, _glowFadeBox, _glowFadeManual;
        readonly VisualElement[] _glowRangeEls = new VisualElement[3];
        Label _glowStrengthValue, _glowSpeedValue, _glowFadeValue, _glowFadeAutoWarn;
        ColorField _glowColorField;
        Slider _glowStrengthSlider, _glowSpeedSlider, _glowFadeSlider;
        readonly VisualElement[] _glowSourceEls = new VisualElement[2];
        readonly VisualElement[] _glowFlowEls = new VisualElement[3];
        readonly VisualElement[] _glowPatternEls = new VisualElement[HairColorCore.GlowPatterns.Length];

        VisualElement BuildGlowPanel()
        {
            var card = Card("光（光らせている色ぜんぶに効きます）");
            card.AddToClassList("chct-grad");
            _glowWarnPanel = AddImgui(card, DrawGlowWarningsIMGUI, "chct-glow-warnings");
            _glowIdleNote = Note("色の「発光させる」を押すと、髪が光ります。");
            card.Add(_glowIdleNote);

            _glowControls = new VisualElement();
            card.Add(_glowControls);
            _glowLit = new VisualElement();
            _glowControls.Add(_glowLit);
            _glowSourceLabel = GlowLabel("光の色");
            _glowLit.Add(_glowSourceLabel);
            var sources = Pills();
            for (var k = 0; k < 2; k++)
            {
                var own = k == 1;
                var pill = new Label(own ? "自分で選ぶ" : "髪の色のまま") { tooltip = own ? "2色以上を光らせているときは、髪の色のまま光ります。" : "" };
                pill.AddToClassList("chct-pill");
                pill.AddToClassList(HeadingClass);
                pill.AddManipulator(new Clickable(() => OnGlowSourceClicked(own)));
                sources.Q(className: "chct-pills").Add(pill);
                _glowSourceEls[k] = pill;
            }
            _glowLit.Add(sources);

            _glowHairBox = new VisualElement();
            _glowLit.Add(_glowHairBox);
            _glowHairBox.Add(GlowLabel("光らせる範囲"));
            var ranges = Pills();
            for (var k = 0; k < 3; k++)
            {
                var range = k;
                var pill = new Label(k == 0 ? "髪全体" : k == 1 ? "グラデの境目から" : "位置を決める");
                pill.AddToClassList("chct-pill");
                pill.style.flexBasis = StyleKeyword.Auto;
                pill.style.flexShrink = 0f;
                pill.AddToClassList(HeadingClass);
                pill.AddManipulator(new Clickable(() => OnGlowRangeClicked(range)));
                ranges.Q(className: "chct-pills").Add(pill);
                _glowRangeEls[k] = pill;
            }
            _glowFadeRow = ranges;
            _glowHairBox.Add(_glowFadeRow);
            _glowFadeBox = new VisualElement();
            _glowHairBox.Add(_glowFadeBox);
            _glowFadeAutoWarn = new Label("");
            _glowFadeAutoWarn.AddToClassList("chct-warn");
            _glowFadeAutoWarn.style.display = DisplayStyle.None;
            _glowFadeBox.Add(_glowFadeAutoWarn);
            _glowFadeManual = new VisualElement();
            _glowFadeBox.Add(_glowFadeManual);
            _glowFadeManual.Add(GlowLabel("光り始める位置（左が根元・右が毛先）"));
            _glowFadeSlider = new Slider(0f, HairColorCore.ColorGlowFadeStartMax);
            _glowFadeValue = new Label();
            _glowFadeSlider.RegisterValueChangedCallback(e =>
            {
                SetColorGlowFadeStart(e.newValue);
                _glowFadeValue.text = e.newValue.ToString("0.00");
            });
            _glowFadeManual.Add(SliderRow(_glowFadeSlider, _glowFadeValue));

            _glowColorField = new ColorField { showAlpha = false, hdr = false, showEyeDropper = true };
            _glowColorField.RegisterValueChangedCallback(e =>
            {
                SetGlowColor(e.newValue);
                RequestUiSync();
            });
            _glowLit.Add(_glowColorField);

            _glowLit.Add(GlowLabel("光の強さ"));
            _glowStrengthSlider = new Slider(0f, GlowStrengthMax);
            _glowStrengthValue = new Label();
            _glowStrengthSlider.RegisterValueChangedCallback(e =>
            {
                if (_colorGlowOn) SetColorGlowStrength(e.newValue);
                else SetGlowStrength(e.newValue);
                _glowStrengthValue.text = e.newValue.ToString("0.00");
            });
            _glowLit.Add(SliderRow(_glowStrengthSlider, _glowStrengthValue));

            _glowFlowBox = new VisualElement();
            _glowLit.Add(_glowFlowBox);
            _glowFlowLabel = GlowLabel("光を流す");
            _glowFlowBox.Add(_glowFlowLabel);
            var flows = Pills();
            for (var k = 0; k < 3; k++)
            {
                var dir = k;
                var pill = new Label(k == 0 ? "流さない" : k == 1 ? "上から下" : "下から上");
                pill.AddToClassList("chct-pill");
                pill.AddToClassList(HeadingClass);
                pill.AddManipulator(new Clickable(() => OnGlowFlowClicked(dir)));
                flows.Q(className: "chct-pills").Add(pill);
                _glowFlowEls[k] = pill;
            }
            _glowFlowBox.Add(flows);

            _glowPatternBox = new VisualElement();
            _glowPatternBox.Add(GlowLabel("模様"));
            _glowLit.Add(_glowPatternBox);
            var patterns = Pills();
            var patternRow = patterns.Q(className: "chct-pills");
            patternRow.AddToClassList("chct-pills--wrap");
            for (var k = 0; k < HairColorCore.GlowPatterns.Length; k++)
            {
                var index = k;
                var pill = new Label(HairColorCore.GlowPatterns[k].Label);
                pill.AddToClassList("chct-pill");
                pill.AddToClassList("chct-pill--pattern");
                pill.AddToClassList(HeadingClass);
                pill.AddManipulator(new Clickable(() => OnGlowPatternClicked(index)));
                patternRow.Add(pill);
                _glowPatternEls[k] = pill;
                if (k == 0) patternRow.Add(BuildWavePill());
            }
            _glowPatternBox.Add(patterns);
            _glowLit.Add(BuildWaveBox());
            _glowSpeedBox = new VisualElement();
            _glowLit.Add(_glowSpeedBox);
            _glowSpeedBox.Add(GlowLabel("流れる速さ"));
            _glowSpeedSlider = new Slider(FlowSpeedMin, FlowSpeedMax);
            _glowSpeedValue = new Label();
            _glowSpeedSlider.RegisterValueChangedCallback(e =>
            {
                SetGlowSpeed(e.newValue);
                _glowSpeedValue.text = e.newValue.ToString("0.00");
            });
            _glowSpeedBox.Add(SliderRow(_glowSpeedSlider, _glowSpeedValue));
            _glowSmoothRow = SwitchRow("シーン上でなめらかに見る", OnFlowSmoothClicked);
            _glowSmoothRow.AddToClassList("chct-switch-row--loud");
            _glowLit.Add(_glowSmoothRow);
            _glowSmoothRow.tooltip = "オンの間シーン上の描き直しが増えて重くなるため、確認完了後はオフ推奨です。";
            _glowMenuRow = SwitchRow("VRChat のメニューで光をオン・オフ", OnGlowMenuClicked);
            _glowLit.Add(_glowMenuRow);
            _glowMenuNote = Note("");
            _glowLit.Add(_glowMenuNote);
            return card;
        }

        static Label GlowLabel(string text)
        {
            var l = new Label(text);
            l.AddToClassList("chct-glow-label");
            return l;
        }

        static VisualElement Pills()
        {
            var box = new VisualElement();
            box.AddToClassList("chct-pills-box");
            var row = new VisualElement();
            row.AddToClassList("chct-pills");
            box.Add(row);
            return box;
        }

        static VisualElement SwitchRow(string text, Action onClick)
        {
            var row = Row("chct-switch-row");
            var label = new Label(text);
            label.AddToClassList("chct-switch-row__text");
            row.Add(label);
            var sw = new VisualElement();
            sw.AddToClassList("chct-switch");
            var knob = new VisualElement();
            knob.AddToClassList("chct-switch__knob");
            sw.Add(knob);
            row.Add(sw);
            row.AddManipulator(new Clickable(onClick));
            return row;
        }

        static VisualElement SliderRow(Slider slider, Label value)
        {
            var row = Row("chct-slider-row");
            slider.AddToClassList("chct-slider");
            row.Add(slider);
            value.AddToClassList("chct-slider-row__value");
            row.Add(value);
            return row;
        }

        void SyncGlowPanel()
        {
            SyncGlowExtras();
            var ready = ColorGlowSource != null && ColorGlowReady;
            var lit = GlowLit;
            var paused = GlowPaused;
            var hair = GlowUsesHairColor;
            Show(_glowWarnPanel, !ready);
            Show(_glowControls, ready && (lit || paused));
            Show(_glowIdleNote, ready && !lit && !paused);
            if (!ready) return;
            Show(_glowLit, lit);
            if (!lit) return;

            _glowSourceLabel.text = _glowWave ? "光の色（ウェーブの色は下で選びます）" : "光の色";
            _glowSourceEls[0].SetEnabled(!_glowWave);
            _glowSourceEls[0].EnableInClassList("is-selected", hair && !_glowWave);
            _glowSourceEls[1].EnableInClassList("is-selected", !hair && !_glowWave);

            Show(_glowHairBox, hair);
            if (GlowCardInView && _dragUndoGroup < 0) _glowGradSeen = GlowHasGradient;
            var range = !_colorGlowFade ? 0 : _colorGlowFadeAuto && _glowGradSeen ? 1 : 2;
            for (var k = 0; k < 3; k++) _glowRangeEls[k].EnableInClassList("is-selected", range == k);
            Show(_glowRangeEls[1], _glowGradSeen);
            Show(_glowFadeManual, range == 2);
            _glowFadeSlider.SetValueWithoutNotify(_colorGlowFadeStart);
            _glowFadeValue.text = _colorGlowFadeStart.ToString("0.00");

            Show(_glowColorField, !hair && !_glowWave);
            _glowColorField.SetValueWithoutNotify(_glowColor);

            var strength = hair ? _colorGlowStrength : _glowStrength;
            _glowStrengthSlider.SetValueWithoutNotify(strength);
            _glowStrengthValue.text = strength.ToString("0.00");

            Show(_glowFlowBox, _glowHasFlow);
            _glowFlowLabel.text = _glowWave ? "光を流す（ウェーブでは使いません）" : "光を流す";
            var dir = !_glowFlowOn ? 0 : _glowFlowReverse ? 2 : 1;
            for (var k = 0; k < 3; k++)
            {
                _glowFlowEls[k].EnableInClassList("is-selected", dir == k && !_glowWave);
                _glowFlowEls[k].SetEnabled(!_glowWave);
            }
            Show(_glowPatternBox, _glowHasFlow || _waveReady || _glowWave);
            for (var k = 0; k < _glowPatternEls.Length; k++)
            {
                Show(_glowPatternEls[k], _glowHasFlow || k == 0);
                _glowPatternEls[k].EnableInClassList("is-selected", !_glowWave && (_glowHasFlow ? _glowPattern == k : k == 0));
                _glowPatternEls[k].SetEnabled(_glowWave || _glowFlowOn);
            }
            SyncWave();
            Show(_glowSpeedBox, _glowHasFlow && !_glowWave);
            _glowSpeedBox.SetEnabled(_glowFlowOn);
            Show(_glowSmoothRow, _glowHasFlow || _glowWave);
            _glowSmoothRow.SetEnabled(_glowFlowOn || _glowWave);
            var speed = HairColorCore.FlowSpeedOrDefault(_glowFlowSpeed);
            _glowSpeedSlider.SetValueWithoutNotify(speed);
            _glowSpeedValue.text = speed.ToString("0.00");
            _glowSmoothRow.EnableInClassList("is-on", _flowSmooth);
            SyncGlowMenu();
        }

        bool GlowMenuUsable => HairColorCore.GlowMenuReady && _glowMenuBlocked.blocked < _glowMenuBlocked.all;

        void SyncGlowMenu()
        {
            var on = _glowMenuOn && HairColorCore.GlowMenuReady;
            _glowMenuRow.SetEnabled(GlowMenuUsable || on);
            _glowMenuRow.EnableInClassList("is-on", on);
            _glowMenuNote.text = !HairColorCore.GlowMenuReady ? "使うには Modular Avatar（1.18.7 以上・2.0 未満）が必要です。"
                : !GlowMenuUsable ? "マテリアルを切り替えるアニメーションがある髪なので、メニューでは消せません。"
                : _glowMenuBlocked.blocked > 0 ? "マテリアルを切り替えるアニメーションがある髪は、メニューでは消えません。" : "";
            Show(_glowMenuNote, _glowMenuNote.text != "");
        }

        bool GlowCardInView => _topTab == TopTab.Custom && _uiScroll != null && _panelGlow != null && _panelGlow.resolvedStyle.display == DisplayStyle.Flex && _panelGlow.worldBound.Overlaps(_uiScroll.worldBound);

        bool GlowPaused => _picking && _pickGlowSide >= 0 && _pickGlowMode == (int)_mode;

        bool GlowTagsOn => ColorGlowSource != null && ColorGlowReady;

        bool GlowPerColor => CurrentGlow != null && !IsGradientMode;

        bool GlowTagShown(int color) => GlowTagsOn && (!GlowPerColor || color < CurrentGlow.Decals.Length);

        bool GlowTagLit(int color)
        {
            if (!GlowPerColor) return GlowLit || GlowPaused;
            if (GlowPaused && _pickGlowSide == color) return true;
            return Array.IndexOf(GlowLitSet, color) >= 0;
        }

        void OnGlowTagClicked(int color)
        {
            if (_target == null || !_target.IsValid || !_customOn || !GlowTagShown(color)) return;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            var group = Undo.GetCurrentGroup();
            SelectRow(color);
            ToggleGlowFor(color);
            Undo.CollapseUndoOperations(group);
            SyncUI(false);
        }

        void ToggleGlowFor(int color)
        {
            if (!GlowPerColor)
            {
                if (GlowLit) TurnOffGlow();
                else TurnOnColorGlow(null);
                return;
            }
            if (GlowPaused)
            {
                ResumePickGlow();
                RefreshState();
            }
            var set = GlowLitSet.ToList();
            if (set.Contains(color)) set.Remove(color);
            else set.Add(color);
            if (set.Count == 0) TurnOffGlow();
            else if (!GlowLit && OwnColorPossible && GlowOwnColor(_mode)) SetGlowingColorIndex(color);
            else if (_colorGlowOn) SetColorGlowColors(set);
            else TurnOnColorGlow(set);
        }

        void OnGlowSourceClicked(bool own)
        {
            if (_target == null || !_target.IsValid || !_customOn || !GlowLit || GlowUsesHairColor != own) return;
            SetGlowOwnColor(own);
            SyncUI(false);
        }

        // 0＝髪全体、1＝グラデの境目から、2＝位置を決める
        void OnGlowRangeClicked(int range)
        {
            if (_target == null || !_target.IsValid || !_customOn || !_colorGlowOn) return;
            if (range == 1 && !GlowHasGradient) return;
            SetColorGlowFade(range != 0, range == 0 ? _colorGlowFadeAuto : range == 1);
            SyncUI(false);
        }

        void OnGlowFlowClicked(int dir)
        {
            if (_target == null || !_target.IsValid || !_customOn || !GlowLit) return;
            SetGlowFlow(dir);
            SyncUI(false);
        }

        void OnGlowPatternClicked(int index)
        {
            if (_target == null || !_target.IsValid || !_customOn || !GlowLit || (!_glowWave && (!_glowFlowOn || _glowPattern == index))) return;
            SetGlowPattern(index);
            SyncUI(false);
        }

        void OnGlowMenuClicked()
        {
            if (_target == null || !_target.IsValid || !_customOn || !GlowLit || !HairColorCore.GlowMenuReady || (!GlowMenuUsable && !_glowMenuOn)) return;
            SetGlowMenu(!_glowMenuOn);
            SyncUI(false);
        }

        void OnFlowSmoothClicked()
        {
            if ((!_glowFlowOn && !_glowWave) || !GlowLit) return;
            _flowSmooth = !_flowSmooth;
            TickFlowRepaint();
            SceneView.RepaintAll();
            SyncUI(false);
        }
    }
}
#endif
#endif
