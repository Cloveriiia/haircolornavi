#if UNITY_EDITOR
#if !AC_CHCT_TTT_PRESENT
#define TTT_ABSENT
#endif

#if !TTT_ABSENT
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AtelierCloveria.CustomHairColorTool
{
    public sealed partial class CustomHairColorToolWindow
    {
        const float SceneDarkScale = 0.2f;
        static readonly Color SceneDarkSkyColor = new Color(0.05f, 0.05f, 0.07f, 1f);

        [NonSerialized] bool _sceneDark;
        SceneDarkening _sceneDarkening;
        CommandBuffer _sceneDarkSky;
        static Action s_sceneDarkTestHook;

        sealed class SceneDarkening
        {
            public Camera Camera;
            public Color AmbientLight, AmbientSky, AmbientEquator, AmbientGround, FogColor;
            public SphericalHarmonicsL2 AmbientProbe;
            public float ReflectionIntensity;
            public readonly List<(Light light, float intensity, Vector4 sphere)> Lights = new List<(Light, float, Vector4)>();
            public readonly List<(ReflectionProbe probe, float intensity)> Probes = new List<(ReflectionProbe, float)>();
            public readonly List<(Renderer renderer, LightProbeUsage usage)> Renderers = new List<(Renderer, LightProbeUsage)>();
        }

        bool SceneDarkWanted => _sceneDark && !EditorApplication.isPlayingOrWillChangePlaymode && _topTab == TopTab.Custom && _target != null && _target.IsValid && _customOn;

        void OnSceneDarkClicked()
        {
            SetSceneDark(!_sceneDark);
            SyncUI(false);
        }

        void SetSceneDark(bool on)
        {
            Camera.onPreCull -= DarkenSceneView;
            Camera.onPostRender -= OnSceneViewRendered;
            EditorSceneManager.sceneSaving -= OnSceneDarkSaving;
            EditorSceneManager.sceneClosing -= OnSceneDarkClosing;
            EditorApplication.playModeStateChanged -= OnSceneDarkPlayMode;
            EditorApplication.update -= RestoreSceneView;
            RestoreSceneView();
            if (!on && _sceneDarkSky != null)
            {
                _sceneDarkSky.Release();
                _sceneDarkSky = null;
            }
            _sceneDark = on;
            if (on)
            {
                Camera.onPreCull += DarkenSceneView;
                Camera.onPostRender += OnSceneViewRendered;
                EditorSceneManager.sceneSaving += OnSceneDarkSaving;
                EditorSceneManager.sceneClosing += OnSceneDarkClosing;
                EditorApplication.playModeStateChanged += OnSceneDarkPlayMode;
                EditorApplication.update += RestoreSceneView;
            }
            SceneView.RepaintAll();
        }

        void OnSceneDarkSaving(UnityEngine.SceneManagement.Scene scene, string path) => RestoreSceneView();

        void OnSceneDarkClosing(UnityEngine.SceneManagement.Scene scene, bool removing)
        {
            SetSceneDark(false);
            RequestUiSync();
        }

        void OnSceneDarkPlayMode(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.ExitingEditMode) return;
            SetSceneDark(false);
            RequestUiSync();
        }

        void DarkenSceneView(Camera cam)
        {
            if (cam.cameraType != CameraType.SceneView) return;
            RestoreSceneView();
            if (!SceneDarkWanted || !SceneLightingOn(cam)) return;
            if (_sceneDarkSky == null)
            {
                _sceneDarkSky = new CommandBuffer { name = "CHCT_SceneDark" };
                _sceneDarkSky.ClearRenderTarget(false, true, SceneDarkSkyColor.linear);
            }
            var d = new SceneDarkening
            {
                Camera = cam,
                AmbientLight = RenderSettings.ambientLight,
                AmbientSky = RenderSettings.ambientSkyColor,
                AmbientEquator = RenderSettings.ambientEquatorColor,
                AmbientGround = RenderSettings.ambientGroundColor,
                AmbientProbe = RenderSettings.ambientProbe,
                ReflectionIntensity = RenderSettings.reflectionIntensity,
                FogColor = RenderSettings.fogColor,
            };
            _sceneDarkening = d;
            foreach (var l in Object.FindObjectsOfType<Light>())
            {
                d.Lights.Add((l, l.intensity, l.boundingSphereOverride));
                l.intensity *= SceneDarkScale;
            }
            foreach (var p in Object.FindObjectsOfType<ReflectionProbe>())
            {
                d.Probes.Add((p, p.intensity));
                p.intensity *= SceneDarkScale;
            }
            var baked = LightmapSettings.lightProbes;
            if (baked != null && baked.count > 0)
            {
                foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
                {
                    if (!r.gameObject.scene.IsValid() || r.lightProbeUsage == LightProbeUsage.Off) continue;
                    d.Renderers.Add((r, r.lightProbeUsage));
                    r.lightProbeUsage = LightProbeUsage.Off;
                }
            }
            RenderSettings.ambientLight = d.AmbientLight * SceneDarkScale;
            RenderSettings.ambientSkyColor = d.AmbientSky * SceneDarkScale;
            RenderSettings.ambientEquatorColor = d.AmbientEquator * SceneDarkScale;
            RenderSettings.ambientGroundColor = d.AmbientGround * SceneDarkScale;
            RenderSettings.ambientProbe = d.AmbientProbe * SceneDarkScale;
            RenderSettings.reflectionIntensity = d.ReflectionIntensity * SceneDarkScale;
            RenderSettings.fogColor = d.FogColor * SceneDarkScale;
            cam.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, _sceneDarkSky);
            s_sceneDarkTestHook?.Invoke();
        }

        static bool SceneLightingOn(Camera cam)
        {
            foreach (SceneView v in SceneView.sceneViews)
                if (v != null && v.camera == cam) return v.sceneLighting;
            return false;
        }

        void OnSceneViewRendered(Camera cam)
        {
            if (_sceneDarkening != null && _sceneDarkening.Camera == cam) RestoreSceneView();
        }

        void RestoreSceneView()
        {
            var d = _sceneDarkening;
            if (d == null) return;
            _sceneDarkening = null;
            foreach (var (l, i, sphere) in d.Lights)
            {
                if (l == null) continue;
                l.intensity = i;
                l.boundingSphereOverride = sphere;
            }
            foreach (var (p, i) in d.Probes) if (p != null) p.intensity = i;
            foreach (var (r, u) in d.Renderers) if (r != null) r.lightProbeUsage = u;
            RenderSettings.ambientLight = d.AmbientLight;
            RenderSettings.ambientSkyColor = d.AmbientSky;
            RenderSettings.ambientEquatorColor = d.AmbientEquator;
            RenderSettings.ambientGroundColor = d.AmbientGround;
            RenderSettings.ambientProbe = d.AmbientProbe;
            RenderSettings.reflectionIntensity = d.ReflectionIntensity;
            RenderSettings.fogColor = d.FogColor;
            if (d.Camera != null) d.Camera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, _sceneDarkSky);
        }
    }
}
#endif
#endif
