#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT && AC_CHCT_NDMF_PRESENT && AC_CHCT_MA_PRESENT
using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using nadena.dev.ndmf.preview;
using net.rs64.TexTransTool.Decal;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace AtelierCloveria.CustomHairColorTool
{
    sealed class HairGlowTogglePass : Pass<HairGlowTogglePass>
    {
        const string MenuName = "Hair Glow";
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

            var on = new AnimationClip { name = "HairGlow_On" };
            var off = new AnimationClip { name = "HairGlow_Off" };
            foreach (var group in settings.GroupBy(s => s.EmissionPrefix))
            {
                var prefix = group.Key;
                var targets = new HashSet<ObjectReference>(group.SelectMany(s => s.TargetMaterials).Where(m => m != null).Select(ObjectRegistry.GetReference));
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials.Where(m => m != null).ToList();
                    if (!mats.Any(m => targets.Contains(ObjectRegistry.GetReference(m)))) continue;
                    if (mats.Any(m => !targets.Contains(ObjectRegistry.GetReference(m)) && UsesEmission(m, prefix)))
                    {
                        Debug.LogWarning("[" + ToolInfo.ToolName + "] " + r.name + " は髪以外のマテリアルも同じ発光を使っているため、" + MenuName + " のメニューで光を消せません");
                        continue;
                    }
                    var binding = EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(r.transform, root.transform), r.GetType(), "material." + prefix + "Blend");
                    AnimationUtility.SetEditorCurve(on, binding, AnimationCurve.Constant(0f, 0f, 1f));
                    AnimationUtility.SetEditorCurve(off, binding, AnimationCurve.Constant(0f, 0f, 0f));
                }
            }
            if (AnimationUtility.GetCurveBindings(on).Length == 0) return;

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

        static bool UsesEmission(Material m, string prefix)
        {
            var use = "_Use" + prefix.Substring(1);
            return m.HasProperty(use) && m.GetFloat(use) != 0f;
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
            return custom != null ? custom.GetComponentsInChildren<HairGlowSetting>(true).Any(x => x.MenuToggle) : s.MenuToggle;
        }
    }
}
#endif
#endif
