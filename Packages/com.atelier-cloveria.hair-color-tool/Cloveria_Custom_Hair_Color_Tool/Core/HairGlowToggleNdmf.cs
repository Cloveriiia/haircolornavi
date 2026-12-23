#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT && AC_CHCT_NDMF_PRESENT && AC_CHCT_MA_PRESENT
using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using nadena.dev.ndmf.preview;
using net.rs64.TexTransTool.Decal;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace AtelierCloveria.CustomHairColorTool
{
    sealed class HairGlowSwapState
    {
        public readonly List<HairGlowSwapTarget> Targets = new List<HairGlowSwapTarget>();
        public readonly string OnClip = "HairGlow_On_" + System.Guid.NewGuid().ToString("N");
        public readonly string OffClip = "HairGlow_Off_" + System.Guid.NewGuid().ToString("N");
    }

    struct HairGlowSwapTarget
    {
        public Renderer Renderer;
        public string Prefix;
        public HashSet<ObjectReference> Hair;
    }

    sealed class HairGlowSwapPass : Pass<HairGlowSwapPass>
    {
        public override string DisplayName => "髪の発光の ON/OFF で替えるマテリアルを作る";

        protected override void Execute(BuildContext context)
        {
            var state = context.GetState<HairGlowSwapState>();
            var targets = state.Targets;
            if (targets.Count == 0) return;
            var anim = context.Extension<AnimatorServicesContext>();
            var clips = anim.ControllerContext.GetAllControllers().SelectMany(c => c.AllReachableNodes()).OfType<VirtualClip>().ToList();
            var on = clips.FirstOrDefault(c => c.Name == state.OnClip);
            var off = clips.FirstOrDefault(c => c.Name == state.OffClip);
            if (on == null || off == null) return;
            var animated = anim.AnimationIndex.ClipsWithObjectCurves.SelectMany(c => c.GetObjectCurveBindings()).ToList();
            var rightOf = context.GetState<HairSeamCutState>().RightOf;
            var darkOf = new Dictionary<Material, Material>();
            foreach (var t in targets.Where(t => t.Renderer != null))
            {
                var paths = new HashSet<string>(anim.ObjectPathRemapper.GetAllPathsForObject(t.Renderer.gameObject));
                var path = anim.ObjectPathRemapper.GetVirtualPathForObject(t.Renderer.gameObject);
                var mats = t.Renderer.sharedMaterials;
                for (var i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null || !m.HasProperty(t.Prefix + "Blend")) continue;
                    var source = ObjectRegistry.GetReference(m);
                    if (!t.Hair.Contains(rightOf.TryGetValue(source, out var right) ? right : source)) continue;
                    if (animated.Any(b => HairColorCore.IsSlotCurve(b, i) && (b.path == path || paths.Contains(b.path))))
                    {
                        Debug.LogWarning("[" + ToolInfo.ToolName + "] " + t.Renderer.name + " の髪はマテリアルを切り替えるアニメーションがあるため、" + HairGlowTogglePass.MenuName + " のメニューで光を消せません");
                        continue;
                    }
                    if (!darkOf.TryGetValue(m, out var dark))
                    {
                        dark = new Material(m) { name = m.name + "_Off" };
                        dark.SetFloat(t.Prefix + "Blend", 0f);
                        context.AssetSaver.SaveAsset(dark);
                        darkOf[m] = dark;
                    }
                    var binding = EditorCurveBinding.PPtrCurve(path, t.Renderer.GetType(), HairColorCore.SlotProperty(i));
                    on.SetObjectCurve(binding, new[] { new ObjectReferenceKeyframe { time = 0f, value = m } });
                    off.SetObjectCurve(binding, new[] { new ObjectReferenceKeyframe { time = 0f, value = dark } });
                }
            }
        }
    }

    sealed class HairGlowTogglePass : Pass<HairGlowTogglePass>
    {
        internal const string MenuName = "ヘアカラナビ発光";
        const string Parameter = "AtelierCloveria/HairGlow";

        public override string DisplayName => "髪の発光の ON/OFF メニューを付ける";

        protected override void Execute(BuildContext context)
        {
            var root = context.AvatarRootObject;
            HairColorCore.WakePausedGlows(root);
            bool Active(Component c) => HairGlow.ActiveUnder(c.transform, root.transform, ComputeContext.NullContext);
            var settings = root.GetComponentsInChildren<HairGlowSetting>(true)
                .Where(s => HairColorCore.MenuToggleOf(s) && Active(s) && HairGlow.IsUsable(s) && s.GetComponentsInChildren<SingleGradationDecal>(true).Any(Active))
                .ToList();
            if (settings.Count == 0) return;

            var state = context.GetState<HairGlowSwapState>();
            var on = new AnimationClip { name = state.OnClip };
            var off = new AnimationClip { name = state.OffClip };
            var swaps = state.Targets;
            foreach (var group in settings.GroupBy(s => s.EmissionPrefix))
            {
                var prefix = group.Key;
                var targets = new HashSet<ObjectReference>(group.SelectMany(s => s.TargetMaterials).Where(m => m != null).Select(ObjectRegistry.GetReference));
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials.Where(m => m != null).ToList();
                    if (!mats.Any(m => targets.Contains(ObjectRegistry.GetReference(m)))) continue;
                    if (HairColorCore.SharesEmission(mats, m => targets.Contains(ObjectRegistry.GetReference(m)), prefix))
                    {
                        swaps.Add(new HairGlowSwapTarget { Renderer = r, Prefix = prefix, Hair = targets });
                        continue;
                    }
                    var binding = EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(r.transform, root.transform), r.GetType(), "material." + prefix + "Blend");
                    AnimationUtility.SetEditorCurve(on, binding, AnimationCurve.Constant(0f, 0f, 1f));
                    AnimationUtility.SetEditorCurve(off, binding, AnimationCurve.Constant(0f, 0f, 0f));
                }
            }
            if (AnimationUtility.GetCurveBindings(on).Length == 0 && !AnySwappable(root, swaps))
            {
                if (swaps.Count > 0) Debug.LogWarning("[" + ToolInfo.ToolName + "] 光る髪の全部にマテリアルを切り替えるアニメーションがあるため、" + MenuName + " のメニューを付けません");
                swaps.Clear();
                return;
            }

            var controller = new AnimatorController { name = "HairGlow" };
            controller.AddParameter(new AnimatorControllerParameter { name = Parameter, type = AnimatorControllerParameterType.Bool, defaultBool = true });
            var machine = new AnimatorStateMachine { name = MenuName };
            controller.AddLayer(new AnimatorControllerLayer { name = MenuName, defaultWeight = 1f, stateMachine = machine });
            var onState = machine.AddState("On");
            onState.motion = on;
            var offState = machine.AddState("Off");
            offState.motion = off;
            machine.defaultState = onState;
            var toOff = Link(onState, offState, AnimatorConditionMode.IfNot);
            var toOn = Link(offState, onState, AnimatorConditionMode.If);
            foreach (var o in new Object[] { controller, machine, onState, offState, toOff, toOn, on, off }) context.AssetSaver.SaveAsset(o);

            var go = new GameObject(MenuName);
            go.transform.SetParent(root.transform, false);
            var merge = go.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = controller;
            merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
            merge.pathMode = MergeAnimatorPathMode.Absolute;
            merge.matchAvatarWriteDefaults = true;
            merge.deleteAttachedAnimator = false;
            var item = go.AddComponent<ModularAvatarMenuItem>();
            item.Control = new VRCExpressionsMenu.Control
            {
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = Parameter },
                value = 1f,
            };
            item.isSynced = true;
            item.isSaved = true;
            item.isDefault = true;
            item.automaticValue = false;
            go.AddComponent<ModularAvatarMenuInstaller>();
        }

        static bool AnySwappable(GameObject root, List<HairGlowSwapTarget> swaps)
        {
            if (swaps.Count == 0) return false;
            var isSwapped = HairColorCore.SlotSwapCheck(root);
            return swaps.Any(t => t.Renderer.sharedMaterials.Select((m, i) => (m, i)).Any(x => x.m != null && t.Hair.Contains(ObjectRegistry.GetReference(x.m)) && !isSwapped(t.Renderer, x.i)));
        }

        static AnimatorStateTransition Link(AnimatorState from, AnimatorState to, AnimatorConditionMode mode)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = false;
            t.duration = 0f;
            t.AddCondition(mode, 0f, Parameter);
            return t;
        }
    }

    public static partial class HairColorCore
    {
        internal static bool MenuToggleOf(HairGlowSetting s)
        {
            var custom = s.transform;
            while (custom != null && !NameIs(custom, CustomNodeName)) custom = custom.parent;
            return custom != null ? AnyMenuToggle(custom) : s.MenuToggle;
        }

        static bool IsSwappedByModularAvatar(GameObject avatar, Renderer r, int slot)
        {
            var m = r.sharedMaterials[slot];
            return avatar.GetComponentsInChildren<ModularAvatarMaterialSetter>(true).Any(s => s.Objects.Any(o => o.MaterialIndex == slot && o.Object.Get(s) == r.gameObject))
                || avatar.GetComponentsInChildren<ModularAvatarMaterialSwap>(true).Any(s => s.Swaps.Any(x => x.From == m) && (s.Root.Get(s) == null || r.transform.IsChildOf(s.Root.Get(s).transform)));
        }
    }
}
#endif
#endif
