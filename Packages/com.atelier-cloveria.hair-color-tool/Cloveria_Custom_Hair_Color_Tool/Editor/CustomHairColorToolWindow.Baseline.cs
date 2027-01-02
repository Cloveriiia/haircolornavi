#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using net.rs64.TexTransTool.Decal;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AtelierCloveria.CustomHairColorTool
{
    public sealed partial class CustomHairColorToolWindow
    {
        [Serializable]
        sealed class LookDecal
        {
            public string Path;
            public Gradient Gradient;
            public string Blend;
            public bool Active;
            public Quaternion Rotation;
        }

        [Serializable]
        sealed class TargetRef
        {
            public int Id;
            public int Session;
            public string Key = "";
        }

        [Serializable]
        sealed class ModeLook
        {
            public TargetRef Target = new TargetRef();
            public int Mode;
            public List<LookDecal> Decals = new List<LookDecal>();
            public string Pins = "";
            public string PinNames = "";
            public string Added = "";
            public string Glow = "";
            public string BaseName = "";
        }

        [SerializeField] List<ModeLook> _baselines = new List<ModeLook>();
        [SerializeField] TargetRef _defaultSession;
        [SerializeField] List<int> _defaultStarted = new List<int>();
        readonly Dictionary<long, ModeLook> _initialLooks = new Dictionary<long, ModeLook>();
        readonly HashSet<int> _freshAdded = new HashSet<int>();
        int _productCount;
        int _keyId;
        string _key;
        string _keyScene;
        int _cleanedFor;
        Label _removeNote, _unpaintedNote, _gateNoBase, _strandShareNote, _looseNote, _gradCountLabel;
        VisualElement _fromSingleBox;

        const string NoSceneGuid = "00000000000000000000000000000000";

        // 保存していないシーン・保存のあとに置いた物の鍵は、ほかの物と同じになるので使わない
        static bool KeyUsable(string key) => !string.IsNullOrEmpty(key) && !key.Contains(NoSceneGuid) && GlobalObjectId.TryParse(key, out var gid) && gid.targetObjectId != 0;

        static int SessionMark
        {
            get
            {
                var s = SessionState.GetInt("Cloveria_Custom_Hair_Color_Tool.Session", 0);
                if (s != 0) return s;
                s = Environment.TickCount | 1;
                SessionState.SetInt("Cloveria_Custom_Hair_Color_Tool.Session", s);
                return s;
            }
        }

        string TargetKey
        {
            get
            {
                var id = _target.Custom.GetInstanceID();
                var scene = _target.Custom.scene.path;
                if (_key == null || _keyId != id || _keyScene != scene)
                {
                    _keyId = id;
                    _keyScene = scene;
                    _key = GlobalObjectId.GetGlobalObjectIdSlow(_target.Custom).ToString();
                }
                return _key;
            }
        }

        TargetRef CurrentRef() => new TargetRef { Id = _target.Custom.GetInstanceID(), Session = SessionMark, Key = TargetKey };

        bool IsCurrent(TargetRef r)
        {
            if (r == null || _target == null || !_target.IsValid) return false;
            var s = SessionMark;
            if (r.Session == s && r.Id == _target.Custom.GetInstanceID())
            {
                r.Key = TargetKey;
                return true;
            }
            if (!KeyUsable(r.Key) || r.Key != TargetKey) return false;
            if (r.Session == s && EditorUtility.InstanceIDToObject(r.Id) != null) return false;
            r.Session = s;
            r.Id = _target.Custom.GetInstanceID();
            return true;
        }

        void OnSceneSavedKeys(UnityEngine.SceneManagement.Scene scene)
        {
            _key = null;
            var s = SessionMark;
            foreach (var r in _baselines.Select(x => x.Target).Concat(new[] { _defaultSession }))
            {
                if (r == null || r.Session != s) continue;
                var go = EditorUtility.InstanceIDToObject(r.Id) as GameObject;
                if (go != null && go.scene == scene) r.Key = GlobalObjectId.GetGlobalObjectIdSlow(go).ToString();
            }
        }

        static string RelPath(Transform t, Transform root)
        {
            var names = new List<string>();
            for (; t != null && t != root; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names);
        }

        IEnumerable<(SingleGradationDecal d, bool active)> LookDecals(ColoringMode m)
        {
            var mt = _target.ModeParts[m];
            foreach (var d in mt.Decals)
            {
                if (d == null) continue;
                yield return (d, d.gameObject.activeSelf);
                if (mt.Followers.TryGetValue(d, out var list)) foreach (var f in list) if (f != null) yield return (f, f.gameObject.activeSelf);
            }
            if (mt.Grad == null) yield break;
            for (var c = 0; c < mt.Grad.ColorCount; c++)
                foreach (var d in mt.Grad.Decals[c]) if (d != null) yield return (d, mt.Grad.Wrappers[c] != null && mt.Grad.Wrappers[c].activeSelf && d.gameObject.activeSelf);
        }

        string GlowLook(ColoringMode m)
        {
            var g = _target.ModeParts[m].Glow;
            var i = HairColorCore.GetGlowingColorIndex(g);
            return i < 0 ? "-" : i + "#" + ColorUtility.ToHtmlStringRGB(HairColorCore.GetGlowColor(g));
        }

        string AddedLook(ColoringMode m)
        {
            var ps = _target.ModeParts[m].Pins;
            if (m != ColoringMode.Mesh || ps == null || ps.Added.Count == 0) return "";
            return string.Join("|", ps.Added.Select(a => a.Index + ":" + string.Join(",", a.Pins.Where(kv => a.On(kv.Key)).Select(kv => kv.Key.Name).OrderBy(x => x))));
        }

        ModeLook CurrentLook(ColoringMode m)
        {
            var custom = _target.Custom.transform;
            var look = new ModeLook { Target = CurrentRef(), Mode = (int)m };
            foreach (var (d, active) in LookDecals(m))
                look.Decals.Add(new LookDecal { Path = RelPath(d.transform, custom), Gradient = HairColorCore.GetDecalGradientRaw(d), Blend = HairColorCore.GetDecalBlendMode(d), Active = active, Rotation = d.transform.localRotation });
            look.Pins = HairColorCore.PinBits(_target.ModeParts[m].Pins);
            look.PinNames = HairColorCore.PinNames(_target.ModeParts[m].Pins);
            look.Added = AddedLook(m);
            look.Glow = GlowLook(m);
            return look;
        }

        bool Unlinked => PrefabUtility.GetCorrespondingObjectFromOriginalSource(_target.Custom) == null;

        // Prefab とつながっていないとき（Unpack）は商品の初期が分からないので null
        ModeLook InitialLook(ColoringMode m)
        {
            if (Unlinked) return null;
            var id = _target.Custom.GetInstanceID();
            var key = ((long)id << 8) | (long)m;
            if (!_initialLooks.TryGetValue(key, out var look))
            {
                var custom = _target.Custom.transform;
                look = new ModeLook { Mode = (int)m, Glow = "-" };
                var mt = _target.ModeParts[m];
                foreach (var (d, _) in LookDecals(m))
                {
                    var src = PrefabUtility.GetCorrespondingObjectFromOriginalSource(d);
                    if (src == null) continue;
                    var wrapperOn = true;
                    if (mt.Grad != null)
                        for (var c = 0; c < mt.Grad.ColorCount; c++)
                            if (mt.Grad.Decals[c].Contains(d))
                            {
                                var ws = PrefabUtility.GetCorrespondingObjectFromOriginalSource(mt.Grad.Wrappers[c]);
                                wrapperOn = ws != null && ws.activeSelf;
                            }
                    look.Decals.Add(new LookDecal { Path = RelPath(d.transform, custom), Gradient = HairColorCore.GetDecalGradientRaw(src), Blend = HairColorCore.GetDecalBlendMode(src), Active = wrapperOn && src.gameObject.activeSelf, Rotation = src.transform.localRotation });
                }
                _initialLooks[key] = look;
            }
            var ps = _target.ModeParts[m].Pins;
            var pins = ps == null ? "" : new string(ps.AllPins.Select(p => (HairColorCore.GetOriginalStrandPinActive(p, PinOriginals) ?? p.gameObject.activeSelf) ? '1' : '0').ToArray());
            return new ModeLook { Mode = (int)m, Decals = look.Decals, Pins = pins, PinNames = HairColorCore.PinNames(ps), Added = "", Glow = "-" };
        }

        ModeLook Baseline(ColoringMode m)
        {
            if (_target == null || !_target.IsValid || !_target.Has(m)) return null;
            var r = _baselines.FirstOrDefault(x => x.Mode == (int)m && IsCurrent(x.Target));
            if (r == null || r.PinNames != HairColorCore.PinNames(_target.ModeParts[m].Pins)) return null;
            return r;
        }

        ModeLook BaselineOrInitial(ColoringMode m) => Baseline(m) ?? InitialLook(m);

        void RecordBaseline(ColoringMode m, string baseName)
        {
            if (!_target.Has(m)) return;
            var me = CurrentRef();
            _baselines.RemoveAll(x => x.Mode == (int)m && x.Target != null && (x.Target.Session == me.Session ? x.Target.Id == me.Id : x.Target.Key == me.Key && KeyUsable(me.Key)));
            var look = CurrentLook(m);
            look.BaseName = baseName ?? "";
            _baselines.Add(look);
        }

        static bool SameDecals(ModeLook a, ModeLook b)
        {
            if (a.Decals.Count != b.Decals.Count) return false;
            var map = b.Decals.GroupBy(x => x.Path).ToDictionary(g => g.Key, g => g.First());
            foreach (var x in a.Decals)
            {
                if (!map.TryGetValue(x.Path, out var y)) return false;
                if (x.Active != y.Active) return false;
                if (!x.Active) continue; // オフの側（グラデーションをオフにした色など）の値は数えない
                if (x.Blend != y.Blend || !SameGradient(x.Gradient, y.Gradient) || Quaternion.Angle(x.Rotation, y.Rotation) > 1f) return false;
            }
            return true;
        }

        struct Made
        {
            public bool Colors, Pins, Glow;
            public bool Any => Colors || Pins || Glow;
        }

        Made MadeOf(ColoringMode m, bool deep)
        {
            var made = new Made();
            if (_target == null || !_target.IsValid || !_target.Has(m)) return made;
            var b = BaselineOrInitial(m);
            var now = CurrentLook(m);
            made.Glow = now.Glow != (b != null ? b.Glow : "-");
            if (b == null)
            {
                made.Colors = true;
                made.Pins = PinsWouldChange(m);
            }
            else
            {
                made.Colors = !SameDecals(now, b) || now.Added != b.Added;
                made.Pins = now.Pins != b.Pins;
            }
            if (deep && (made.Colors || made.Pins) && (b == null || Baseline(m) == null) && TileMatch(m, now)) made.Colors = made.Pins = false;
            return made;
        }

        bool HasMade(ColoringMode m) => MadeOf(m, false).Any;

        bool PinsMade(ColoringMode m)
        {
            if (!_target.Has(m)) return false;
            var b = BaselineOrInitial(m);
            return b == null ? PinsWouldChange(m) : HairColorCore.PinBits(_target.ModeParts[m].Pins) != b.Pins;
        }

        // 記録も初期も無いとき：商品の最初の塗り分けに戻すと、実際に目印が変わるか
        bool PinsWouldChange(ColoringMode m)
        {
            var ps = _target.ModeParts[m].Pins;
            if (ps == null) return false;
            if (ps.Added.Count > 0) return true;
            return ps.AllPins.Any(p => p != null && (HairColorCore.GetOriginalStrandPinActive(p, PinOriginals) ?? p.gameObject.activeSelf) != p.gameObject.activeSelf);
        }

        // 記録が無いとき、どれかのタイルをベースにしただけの見た目なら「作っていない」。書かずに、ベースにしたときの見た目を組み立てて比べる
        bool TileMatch(ColoringMode m, ModeLook now)
        {
            if (now.Added != "") return false;
            var mt = _target.ModeParts[m];
            var flippable = ColoringModes.Get(m).IsGradient ? mt.Decals.ToList() : mt.Grad != null ? mt.Grad.Decals.SelectMany(l => l).ToList() : new List<SingleGradationDecal>();
            if (flippable.Any(d => d != null && HairColorCore.IsDecalFlipped(d, _target.Avatar))) return false;
            foreach (var tile in _tiles.Where(t => HairColorCore.ColoringModeOfPresetGroup(_target, t.GroupName) == m))
            {
                var look = TileLook(tile, m, now);
                if (look != null && SameDecals(look, now) && look.Pins == now.Pins) return true;
            }
            return false;
        }

        static Gradient FlatGradient(Color color, bool clear)
        {
            var a = clear ? 0f : 1f;
            return new Gradient
            {
                mode = GradientMode.Blend,
                colorKeys = new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
                alphaKeys = new[] { new GradientAlphaKey(a, 0f), new GradientAlphaKey(a, 1f) },
            };
        }

        // CopyPresetToCustom・ResetGradDirections・PinsAfterBase のあとの見た目（書かない）
        ModeLook TileLook(PresetColor tile, ColoringMode m, ModeLook now)
        {
            var src = HairColorCore.GetPresetColorDecals(tile);
            if (src.Count == 0) return null;
            var custom = _target.Custom.transform;
            var mt = _target.ModeParts[m];
            var look = new ModeLook { Mode = (int)m, Pins = now.Pins, Added = "" };
            var map = new Dictionary<string, LookDecal>();
            foreach (var x in now.Decals)
            {
                var y = new LookDecal { Path = x.Path, Gradient = x.Gradient, Blend = x.Blend, Active = x.Active, Rotation = x.Rotation };
                look.Decals.Add(y);
                if (!map.ContainsKey(x.Path)) map[x.Path] = y;
            }
            LookDecal At(SingleGradationDecal d) => d != null && map.TryGetValue(RelPath(d.transform, custom), out var y) ? y : null;
            if (ColoringModes.Get(m).IsGradient)
            {
                var sample = HairColorCore.PickGradientSampleDecal(src);
                foreach (var d in mt.Decals)
                {
                    var y = At(d);
                    if (y == null) continue;
                    var same = src.FirstOrDefault(x => string.Equals(x.name, d.name, StringComparison.OrdinalIgnoreCase)) ?? sample;
                    var g = HairColorCore.GetDecalGradientRaw(same);
                    if (g != null) y.Gradient = g;
                    y.Blend = HairColorCore.GetDecalBlendMode(same);
                }
            }
            else
            {
                SingleGradationDecal[] from;
                if (ColoringModes.Get(m).PartLabels.Length >= 2 && HairColorCore.OrderPresetColorDecals(tile, src, out var first, out var second, out var third)) from = third != null ? new[] { first, second, third } : new[] { first, second };
                else from = new[] { src[0] };
                for (var c = 0; c < mt.Decals.Count; c++)
                {
                    var lead = mt.Decals[c];
                    if (lead == null) continue;
                    var s = from[Mathf.Min(c, from.Length - 1)];
                    var color = HairColorCore.GetDecalColor(s);
                    color.a = 1f;
                    var key = HairColorCore.GetDecalBlendMode(s);
                    var gradName = c >= from.Length && from.Length == 2 ? mt.Decals[1].name : lead.name;
                    var hasGrad = mt.Grad != null && c < mt.Grad.ColorCount;
                    var grad = hasGrad ? HairColorCore.GetPresetPerColorGradientDecals(tile, s, gradName) : new List<SingleGradationDecal>();
                    var gradOn = grad.Count > 0 && mt.Grad.Decals[c].Count > 0;
                    if (hasGrad)
                    {
                        foreach (var d in mt.Grad.Decals[c])
                        {
                            var y = At(d);
                            if (y == null) continue;
                            y.Active = gradOn && d.gameObject.activeSelf;
                            if (!gradOn) continue;
                            var same = grad.FirstOrDefault(x => string.Equals(x.name, d.name, StringComparison.OrdinalIgnoreCase)) ?? grad[0];
                            var g = HairColorCore.GetDecalGradientRaw(same);
                            if (g != null) y.Gradient = g;
                            y.Blend = HairColorCore.GetDecalBlendMode(same);
                        }
                    }
                    var clear = HairColorCore.GetDecalGradient(s).RootClear;
                    foreach (var d in WithFollowers(m, lead))
                    {
                        var y = At(d);
                        if (y == null) continue;
                        y.Gradient = FlatGradient(color, clear);
                        y.Blend = key;
                        if (hasGrad && d == lead) y.Active = !gradOn;
                    }
                }
                var ps = mt.Pins;
                if (ps != null && !ps.PresetsShare && ps.ColorCount >= 3 && from.Length >= 2)
                    look.Pins = HairColorCore.PinBitsAfter(ps, HairColorCore.PresetStrandWrites(ps, tile, src, from[0], from[1], from.Length > 2 ? from[2] : null));
            }
            var pins = mt.Pins;
            if (pins != null && !pins.PresetsShare && pins.ColorCount < 3)
                look.Pins = new string(pins.AllPins.Select(p => (HairColorCore.GetOriginalStrandPinActive(p, PinOriginals) ?? p.gameObject.activeSelf) ? '1' : '0').ToArray());
            return look;
        }

        ColoringMode? SharedPaintMode(ColoringMode m)
        {
            if (m != ColoringMode.Default && m != ColoringMode.Gradation) return null;
            var other = m == ColoringMode.Default ? ColoringMode.Gradation : ColoringMode.Default;
            var ps = _target.Has(m) ? _target.ModeParts[m].Pins : null;
            return ps != null && ps.ModesShare && !ps.PresetsShare && _target.Has(other) ? other : (ColoringMode?)null;
        }

        bool ConfirmOverwrite(ColoringMode m, bool keepPins = false, bool cutsGlow = false)
        {
            var lines = new List<string>();
            var made = MadeOf(m, true);
            if (made.Colors || (made.Pins && !keepPins) || made.Glow) lines.Add(ReplaceLine(m));
            var shared = SharedPaintMode(m);
            if (!keepPins && shared.HasValue && PinsMade(shared.Value)) lines.Add(ColoringModes.Get(shared.Value).Label + "の塗り分けも変わります。");
            if (cutsGlow && HairColorCore.IsColorGlowOn(_target)) lines.Add("「髪の色のまま」の光も消えます。");
            if (lines.Count == 0) return true;
            lines.Add("Ctrl+Z で戻せます。");
            return ConfirmDialog("カスタムカラーの置き換え", string.Join("\n", lines), "置き換える", "やめる");
        }

        string ReplaceLine(ColoringMode m)
        {
            var name = Baseline(m)?.BaseName;
            var label = ColoringModes.Get(m).Label;
            return string.IsNullOrEmpty(name)
                ? "以前作成した、「" + label + "」のカスタムカラーが置き換わりますがよろしいですか？"
                : "以前作成した、「" + label + "」の「" + name + "」をベースにしたカスタムカラーが置き換わりますがよろしいですか？";
        }

        bool AnyMade()
        {
            if (Unlinked && !_target.AvailableModes.All(m => Baseline(m) != null)) return true;
            if (HairColorCore.IsColorGlowOn(_target)) return true;
            foreach (var m in _target.AvailableModes)
            {
                var b = InitialLook(m) ?? Baseline(m);
                if (b == null) return true;
                var now = CurrentLook(m);
                if (!SameDecals(now, b) || now.Pins != b.Pins || now.Added != b.Added || now.Glow != b.Glow) return true;
            }
            return false;
        }

        bool _materialMismatch;
        bool _copiedHair;

        void RefreshBaselineState()
        {
            _productCount = HairColorCore.CountProducts(_target.Avatar);
            CleanBaselines();
            _materialMismatch = false;
            _copiedHair = false;
            if (_bakedMaterialFound) return;
            _copiedHair = HairColorCore.HasCopiedHairMaterial(_target);
            var wanted = new HashSet<Material>();
            foreach (var mt in _target.ModeParts.Values)
                foreach (var d in mt.Decals)
                    if (d != null && d.RendererSelector != null && d.RendererSelector.Mode == net.rs64.TexTransTool.RendererSelectMode.Auto && d.RendererSelector.UseMaterialFilteringForAutoSelect)
                        foreach (var m in d.RendererSelector.AutoSelectFilterMaterials) if (m != null) wanted.Add(m);
            if (wanted.Count == 0) return;
            _materialMismatch = !_target.Avatar.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Any(m => m != null && wanted.Contains(m));
        }

        // 無くなったアバターの記録を消す（対象が替わったときだけ）
        void CleanBaselines()
        {
            var id = _target.Custom.GetInstanceID();
            if (_cleanedFor == id) return;
            _cleanedFor = id;
            var s = SessionMark;
            var loaded = new HashSet<string>();
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var sc = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (sc.isLoaded && !string.IsNullOrEmpty(sc.path)) loaded.Add(AssetDatabase.AssetPathToGUID(sc.path));
            }
            _baselines.RemoveAll(x =>
            {
                if (x.Target == null) return true;
                if (x.Target.Session == s && EditorUtility.InstanceIDToObject(x.Target.Id) != null) return false;
                if (!KeyUsable(x.Target.Key) || !GlobalObjectId.TryParse(x.Target.Key, out var gid)) return x.Target.Session == s;
                return loaded.Contains(gid.assetGUID.ToString()) && GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid) == null;
            });
        }

        void PinsAfterBase(ColoringMode m)
        {
            var ps = _target.Has(m) ? _target.ModeParts[m].Pins : null;
            if (ps != null && !ps.PresetsShare && ps.ColorCount < 3) HairColorCore.ResetStrandColors(ps, PinOriginals);
        }

        void AfterBase(ColoringMode m, string baseName)
        {
            PinsAfterBase(m);
            _defaultSession = null;
            _defaultStarted.Clear();
            RecordBaseline(m, baseName);
        }

        bool InDefaultSession => IsCurrent(_defaultSession);

        void AfterDefaultStart()
        {
            HairColorCore.TurnOffColorGlow(_target);
            _glowRangeFresh = true;
            if (_target.ModeParts[ColoringMode.Default].Glow != null) HairColorCore.SetGlowingColorIndex(_target, ColoringMode.Default, -1);
            var ps = _target.ModeParts[ColoringMode.Default].Pins;
            if (ps != null && !ps.PresetsShare) HairColorCore.ResetStrandColors(ps, PinOriginals);
            HairColorCore.SetColoringMode(_target, ColoringMode.Default);
            _defaultSession = CurrentRef();
            _defaultStarted.Clear();
            _defaultStarted.Add((int)ColoringMode.Default);
            RecordBaseline(ColoringMode.Default, NoneLabel);
        }

        bool NeedsDefaultPrep(ColoringMode m) => InDefaultSession && !_defaultStarted.Contains((int)m) && _target.Has(m);

        // 単色とグラデーションが目印を共有する商品で、同じ流れの中でもう片方を始めているときは、目印を戻さない
        bool KeepPinsFor(ColoringMode m)
        {
            var shared = SharedPaintMode(m);
            return shared.HasValue && _defaultStarted.Contains((int)shared.Value);
        }

        void PrepareModeFromDefault(ColoringMode m)
        {
            if (!NeedsDefaultPrep(m)) return;
            if (m == ColoringMode.Mesh) RemovePaletteColors();
            var mt = _target.ModeParts[m];
            if (ColoringModes.Get(m).IsGradient)
            {
                HairColorCore.SetDecalsGradientEach(mt.Decals, d =>
                {
                    var s = HairColorCore.GetDecalGradient(d);
                    s.RootClear = s.MiddleClear = s.TipClear = true;
                    return s;
                });
            }
            else
            {
                for (var c = 0; c < mt.Decals.Count; c++)
                {
                    var lead = mt.Decals[c];
                    if (lead == null) continue;
                    if (HairColorCore.IsPerColorGradientOn(mt.Grad, c)) SetColorGradNodes(m, c, false);
                    foreach (var d in WithFollowers(m, lead)) HairColorCore.SetDecalColor(d, HairColorCore.GetDecalColor(d), true);
                    State(m, c).Clear = true;
                }
            }
            if (mt.Glow != null) HairColorCore.SetGlowingColorIndex(_target, m, -1);
            if (mt.Pins != null && !mt.Pins.PresetsShare && !KeepPinsFor(m)) HairColorCore.ResetStrandColors(mt.Pins, PinOriginals);
            ResetGradDirections(m);
            _defaultStarted.Add((int)m);
            RecordBaseline(m, NoneLabel);
        }

        int ResetPinsToBaseline(StrandColorPins ps)
        {
            var b = Baseline(_mode);
            if (b != null && b.Pins.Length == ps.AllPins.Count) return HairColorCore.SetPinBits(ps, b.Pins);
            return HairColorCore.ResetStrandColors(ps, PinOriginals);
        }

        void RefreshBaselinePick(StrandColorPins ps)
        {
            var b = Baseline(_mode);
            if (b == null || b.Pins.Length != ps.AllPins.Count) return;
            _pickDiffers = HairColorCore.PinBits(ps) != b.Pins || HairColorCore.AnyAddedPinOn(ps);
        }

        string StrandResetLabel => Baseline(_mode) != null ? "塗り分けを最初に戻す" : "商品の最初の塗り分けに戻す";

        bool AllNone
        {
            get
            {
                if (!ClearAvailable) return false;
                if (IsGradientMode || ColorGradOn)
                {
                    var stops = Grad(_mode, GradColor).Three ? new[] { 0, 1, 2 } : new[] { 0, 2 };
                    return stops.All(s => GradStop(_mode, GradColor, s).Clear);
                }
                return Current.Clear;
            }
        }

        bool ModeAllNone => _target != null && _target.IsValid && _target.Has(_mode) && (IsGradientMode
            ? (Grad(_mode, 0).Three ? new[] { 0, 1, 2 } : new[] { 0, 2 }).All(s => State(_mode, s).Clear)
            : VisibleParts(_mode).All(p => PartClear(_mode, p)));

        // グラデーションで3色にするとき：初期の位置にそろえる。2色で境目を動かしていたら、その位置を真ん中にする
        GradientShape ThreeSplits(ColoringMode mode, int color, SingleGradationDecal d, GradientShape now)
        {
            if (!ColoringModes.Get(mode).IsGradient || mode != _mode) return DefaultSplits(mode, color, d);
            var t = SplitTarget(d, true);
            var two = SplitTarget(d, false);
            if (Mathf.Abs(now.Split - two.Split) <= SplitSame) return t;
            var half = Mathf.Max(0.02f, (t.Split2 - t.Split1) / 2f);
            var c = Mathf.Clamp(now.Split, half + 0.01f, 1f - half - 0.01f);
            return new GradientShape { ThreeColors = true, Split1 = c - half, Split2 = c + half };
        }

        static GradientShape Flipped(GradientShape s) => new GradientShape { ThreeColors = s.ThreeColors, Split = 1f - s.Split, Split1 = 1f - s.Split2, Split2 = 1f - s.Split1 };

        GradientShape SplitTarget(SingleGradationDecal d, GradState g) => SplitTarget(d, g.Three);

        GradientShape SplitTarget(SingleGradationDecal d, bool three)
        {
            var b = Baseline(_mode);
            var custom = _target.Custom.transform;
            var x = b?.Decals.FirstOrDefault(y => y.Path == RelPath(d.transform, custom));
            if (x != null && x.Active && x.Gradient != null)
            {
                var s = HairColorCore.GradientShapeOf(x.Gradient);
                if (s.ThreeColors == three) return Quaternion.Angle(x.Rotation, d.transform.localRotation) > 90f ? Flipped(s) : s;
            }
            if (IsGradientMode)
            {
                var t = GradTileSplits(d, three);
                if (t != null) return t;
            }
            return DefaultSplits(_mode, GradColor, d);
        }

        // 商品のグラデーションのタイル（同じ色の数の先頭）の、同じパーツの位置
        GradientShape GradTileSplits(SingleGradationDecal d, bool three)
        {
            foreach (var tile in _tiles.Where(t => HairColorCore.ColoringModeOfPresetGroup(_target, t.GroupName) == _mode))
            {
                var src = HairColorCore.GetPresetColorDecals(tile);
                if (src.Count == 0) continue;
                var same = src.FirstOrDefault(s => string.Equals(s.name, d.name, StringComparison.OrdinalIgnoreCase)) ?? HairColorCore.PickGradientSampleDecal(src);
                var shape = HairColorCore.GetDecalGradient(same);
                if (shape.ThreeColors != three) continue;
                return HairColorCore.IsDecalFlipped(d, _target.Avatar) != HairColorCore.IsDecalFlipped(same, _target.Avatar) ? Flipped(shape) : shape;
            }
            return null;
        }

        IEnumerable<SingleGradationDecal> SplitResetTargets => SelectedGradDecal != null ? new[] { SelectedGradDecal } : GradDecals.Where(d => d != null);

        bool SplitsAtDefault
        {
            get
            {
                var g = Grad(_mode, GradColor);
                foreach (var d in SplitResetTargets)
                {
                    var s = PartShape(d, g);
                    var t = SplitTarget(d, g);
                    if (g.Three ? Mathf.Abs(s.Split1 - t.Split1) > SplitSame || Mathf.Abs(s.Split2 - t.Split2) > SplitSame : Mathf.Abs(s.Split - t.Split) > SplitSame) return false;
                }
                return true;
            }
        }

        void ResetSplits()
        {
            if (_target == null || !_target.IsValid || !_customOn || !GradEditing) return;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(HairColorCore.UndoLabel);
            Undo.RecordObject(this, HairColorCore.UndoLabel);
            var g = Grad(_mode, GradColor);
            var targets = SplitResetTargets.ToList();
            foreach (var d in targets)
            {
                var s = PartShape(d, g);
                var t = SplitTarget(d, g);
                s.ThreeColors = g.Three;
                s.Split = t.Split;
                s.Split1 = t.Split1;
                s.Split2 = t.Split2;
            }
            var first = GradDecals.FirstOrDefault(x => x != null);
            if (first != null && targets.Contains(first))
            {
                var t = SplitTarget(first, g);
                g.Split = t.Split;
                g.Split1 = t.Split1;
                g.Split2 = t.Split2;
            }
            if (SelectedGradDecal != null) PushGradient(SelectedGradDecal);
            else PushGradient();
            Refresh();
        }

        bool KeepPreviousGrad(int color, PartState st)
        {
            var g = CurrentGrad;
            if (_mode == ColoringMode.Mesh && _freshAdded.Contains(color)) return false;
            if (g == null || color >= g.ColorCount || g.Decals[color].Count == 0) return false;
            if (g.Decals[color].All(d =>
            {
                var src = PrefabUtility.GetCorrespondingObjectFromOriginalSource(d);
                return src != null && SameGradient(HairColorCore.GetDecalGradientRaw(d), HairColorCore.GetDecalGradientRaw(src));
            })) return false;
            return g.Decals[color].All(d =>
            {
                var s = HairColorCore.GetDecalGradient(d);
                return s.RootClear == st.Clear && (st.Clear || ColorEquals(s.Root, st.Color)) && HairColorCore.GetDecalBlendMode(d) == st.BlendKey;
            });
        }

        // 光の Decal で、透明度を掛けたいちばん明るい所の、髪の色の明るさに対する割合（真ん中で切る毛束とぼかしは除く）
        float ColorGlowLitShare()
        {
            var cg = HairColorCore.FindColorGlow(_target);
            if (cg == null || !cg.Node.activeSelf || !_target.Has(_mode)) return 0f;
            var mt = _target.ModeParts[_mode];
            var cuts = new HashSet<string>(mt.Followers.Values.SelectMany(f => f).Where(d => d != null).Select(d => d.name + HairColorCore.GlowSuffix));
            float Peak(Gradient g)
            {
                var best = 0f;
                for (var i = 0; i <= 40; i++)
                {
                    var c = g.Evaluate(i / 40f);
                    best = Mathf.Max(best, c.maxColorComponent * c.a);
                }
                return best;
            }
            var glow = cg.Decals.Where(d => d != null && d.gameObject.activeSelf && !cuts.Contains(d.name) && !HairColorCore.IsShadeGlow(d)).Select(d => Peak(HairColorCore.GetDecalGradientRaw(d))).DefaultIfEmpty(0f).Max();
            var hair = LookDecals(_mode).Where(x => x.active).Select(x => Peak(HairColorCore.GetDecalGradientRaw(x.d))).DefaultIfEmpty(0f).Max();
            return hair <= 0f ? 0f : glow / hair;
        }

        const float GlowLitEnough = 0.15f;

        bool GlowHasGradient => _target != null && _target.IsValid && HairColorCore.ColorGlowHasGradient(_target, _mode, -1);

        // グラデが1つも無いときは、保存された値が「境目から」でも「位置を決める」と同じに扱う
        int GlowRange => !_colorGlowFade ? 0 : _colorGlowFadeAuto && GlowHasGradient ? 1 : 2;

        // 新しく光らせたとき：グラデがあれば「グラデの境目から」、無ければ「髪全体」。それでも光る所がほとんど無ければ「髪全体」
        void StartColorGlowRange()
        {
            var cg = HairColorCore.FindColorGlow(_target);
            var mode = HairColorCore.GetColoringMode(_target);
            if (cg == null || cg.Setting == null || !cg.Node.activeSelf || !mode.HasValue) return;
            var grad = HairColorCore.ColorGlowHasGradient(_target, mode.Value, -1);
            HairColorCore.SetColorGlowFade(_target, mode.Value, grad, cg.Setting.TipFadeStart, grad || cg.Setting.TipFadeAuto);
            if (grad && ColorGlowLitShare() < GlowLitEnough) HairColorCore.SetColorGlowFade(_target, mode.Value, false, cg.Setting.TipFadeStart, true);
        }

        string _codeText;

        void CarryGlowLook(bool toOwn)
        {
            var cg = HairColorCore.FindColorGlow(_target);
            var own = CurrentGlow;
            if (cg == null || cg.Setting == null || own == null) return;
            var from = toOwn ? cg.Setting : own.Setting;
            var to = toOwn ? own.Setting : cg.Setting;
            Undo.RecordObject(to, HairColorCore.UndoLabel);
            to.Strength = from.Strength;
            to.FlowOn = from.FlowOn;
            to.FlowReverse = from.FlowReverse;
            to.FlowSpeed = from.FlowSpeed;
            if (from.FlowMask != null)
            {
                to.FlowMask = from.FlowMask;
                to.FlowMaskTiling = from.FlowMaskTiling;
                to.PatternScale = from.PatternScale;
            }
            EditorUtility.SetDirty(to);
            PrefabUtility.RecordPrefabInstancePropertyModifications(to);
            HairColorCore.CopyWave(toOwn ? cg : own, toOwn ? own : cg);
        }

        bool ColorClearFor(int k) => !ColoringModes.Get(_mode).IsGradient && PartClear(_mode, k);

        List<int> GlowLitColors => GlowUsesHairColor && GlowLit && !ColoringModes.Get(_mode).IsGradient ? GlowLitSet.ToList() : new List<int>();

        bool OwnColorPossible => _mode != ColoringMode.Default && _mode != ColoringMode.Gradation;

        // 「なし」と「光らない色」は1つの文にまとめる
        string GlowNoteText()
        {
            if (!GlowUsesHairColor || !GlowLit) return null;
            if (ColoringModes.Get(_mode).IsGradient) return ModeAllNone ? "色が「なし」なので光りません。" : DimGlowText();
            var lit = GlowLitColors;
            var none = lit.Where(ColorClearFor).ToList();
            if (none.Count == 0) return DimGlowText();
            if (_mode == ColoringMode.Default || none.Count == lit.Count) return "色が「なし」なので光りません。";
            return string.Join("・", none.Select(k => PartLabel(_mode, k))) + "は「なし」なので光りません。";
        }

        string DimGlowText() => _colorGlowFade && ColorGlowLitShare() < GlowLitEnough ? "光る所がほとんどありません。「髪全体」にすると光ります。" : null;

        void SyncGlowExtras()
        {
            var ready = ColorGlowSource != null && ColorGlowReady;
            if (_glowSourceEls[1] == null) return;
            if (_glowFadeAutoWarn.parent != _glowLit)
            {
                var text0 = _glowFadeAutoWarn;
                text0.parent.Remove(text0);
                _glowLit.Insert(_glowLit.IndexOf(_glowHairBox), text0);
            }
            var many = GlowLitSet.Length >= 2;
            var own = OwnColorPossible;
            Show(_glowSourceEls[1], own);
            _glowSourceEls[1].SetEnabled(!many && !_glowWave);
            if (ready && (!GlowCardInView || _dragUndoGroup >= 0)) return;
            var text = ready ? GlowNoteText() : null;
            _glowFadeAutoWarn.text = text ?? "";
            Show(_glowFadeAutoWarn, text != null);
        }

        bool GradBlendMixed => GradDecals.Count >= 2 && GradDecals.Where(d => d != null).Select(HairColorCore.GetDecalBlendMode).Distinct().Count() > 1;

        void ResetExtraLabels()
        {
            _removeNote = _unpaintedNote = _gateNoBase = _strandShareNote = _looseNote = _gradCountLabel = null;
            _fromSingleBox = null;
            rootVisualElement.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode != KeyCode.Escape || !_picking) return;
                var ve = e.target as VisualElement;
                if (ve is IMGUIContainer || ve is TextField || ve?.GetFirstAncestorOfType<TextField>() != null) return;
                StopPicking();
                SyncUI(false);
                e.StopPropagation();
            }, TrickleDown.TrickleDown);
        }

        void SyncGradExtras()
        {
            if (_gradCountLabel != null) _gradCountLabel.text = GradDecals.Count >= 2 ? "色の数（全パーツ共通）" : "色の数";
            var sel = SelectedGradDecal;
            _gradSameColors.text = sel != null ? "全パーツを" + sel.name + "の色にする" : UiText.SameColors;
            if (!GradColorsMixed && GradBlendMixed) Show(_gradSameColors, true);
        }

        void SyncGateExtras(PresetColor tile, bool copyable)
        {
            if (_gateNoBase == null)
            {
                _gateNoBase = Note("この色はベースにできません。");
                _gateCard.Add(_gateNoBase);
            }
            Show(_gateNoBase, tile != null && !copyable);
            if (copyable) _gateStart.SendToBack();
            else _gateContinue.SendToBack();
        }

        void SyncStrandExtras()
        {
            var ps = CurrentPins;
            if (_strandShareNote == null)
            {
                _strandShareNote = Note("この商品では、「" + UiText.TabPick + "」の色の塗り分けも一緒に変わります。");
                _strandReset.parent.Add(_strandShareNote);
                _looseNote = new Label("");
                _looseNote.AddToClassList("chct-warn");
                _strandReset.parent.Insert(_strandReset.parent.IndexOf(_strandReset), _looseNote);
            }
            Show(_strandShareNote, ps != null && ps.PresetsShare);
            _strandReset.text = StrandResetLabel;
            var loose = ps != null ? ps.Added.Sum(a => a.Loose.Count) : 0;
            _looseNote.text = loose > 0 ? "位置の合わない塗りが " + loose + " か所あります。「" + StrandResetLabel + "」で外せます。" : "";
            Show(_looseNote, loose > 0);
        }

        void SyncColorExtras()
        {
            var noneOn = _customOn && ModeAllNone;
            if (_removeNote != null)
            {
                var n = PaletteOn && _paletteCounts != null && _partIndex < _paletteCounts.Length ? _paletteCounts[_partIndex] : -1;
                _removeNote.text = "この色で塗った " + n + " 本は1色目になります。";
                Show(_removeNote, IsAddedIndex(_partIndex) && n > 0);
                Show(_unpaintedNote, n == 0 && !noneOn && !PartClear(_mode, _partIndex));
            }
        }

        void SyncTargetExtras()
        {
            if (_productCount < 2 || _target == null || !_target.IsValid) return;
            _headerTarget.text = "対象：" + AvatarName() + "（" + _target.Custom.transform.parent.name + "）";
            var note = Note("商品が2つあります。別の商品を使うときは、Hierarchy でその商品を選んでください。");
            note.AddToClassList("chct-info");
            _detailHost.Insert(0, note);
        }
    }
}
#endif
#endif
