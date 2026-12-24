using System;
using System.Collections.Generic;
using HarmonyLib;
using Studio;
using UnityEngine;

namespace KK_FreeHStudioSuite
{
    /// <summary>
    /// Studio lighting module: takes over H's character light with sceneInfo.charaLight and recreates
    /// every light object saved in the Studio scene (point / spot / directional) with the same
    /// Light_*.prefab the Studio uses. Light objects are aligned using the first Studio female anchor,
    /// just like the old FreeHStudioSceneLoader aligned its scene root to the H start.
    /// </summary>
    internal sealed class StudioLightsModule
    {
        private class CreatedLight
        {
            public GameObject Root;
            public Light Light;
            public StudioLightObjectData Data;
        }

        private class SavedNativeLight
        {
            public Light Light;
            public int CullingMask;
        }

        private class SavedReflectionProbe
        {
            public ReflectionProbe Probe;
            public bool Enabled;
            public float Intensity;
        }

        private HSceneProc _proc;
        private Light _charaLight;
        private bool _ready;
        private bool _active;
        private StudioLightsState _working = StudioLightsState.CreateDefault();
        private GameObject _root;
        private GameObject _customRoot;
        private Light _customSceneLight;
        private Light _customCameraLight;
        private string _builtSignature = "";
        private readonly List<CreatedLight> _created = new List<CreatedLight>();
        private readonly List<SavedNativeLight> _maskedNativeLights = new List<SavedNativeLight>();
        private bool _takeoverActive;
        private bool _ambientSaved;
        private UnityEngine.Rendering.AmbientMode _oldAmbientMode;
        private Light _oldSun;
        private UnityEngine.Rendering.SphericalHarmonicsL2 _oldAmbientProbe;
        private float _oldReflectionIntensity;
        private float _oldAmbientIntensity;
        private Color _oldAmbientSky;
        private Color _oldAmbientEquator;
        private Color _oldAmbientGround;
        private UnityEngine.Rendering.DefaultReflectionMode _oldDefaultReflectionMode;
        private Cubemap _oldCustomReflection;
        private int _oldReflectionBounces;
        private Material _oldSkybox;
        private readonly List<SavedReflectionProbe> _disabledReflectionProbes = new List<SavedReflectionProbe>();
        private bool _reflectionProbesSaved;
        private LightmapData[] _oldLightmaps;
        private UnityEngine.LightmapsMode _oldLightmapsMode;
        private bool _lightmapsSaved;

        private bool _originalCaptured;
        private Color _oldColor;
        private float _oldIntensity;
        private LightShadows _oldShadows;
        private Quaternion _oldLocalRotation;
        private bool _oldEnabled;

        public bool IsInH { get { return _proc != null; } }
        public bool IsReady { get { return _ready && _proc != null; } }
        public bool IsActive { get { return _active; } }
        public StudioLightsState Working { get { return _working; } }

        public void OnHEnter(HSceneProc proc)
        {
            if (proc == null || proc == _proc) return;
            if (_proc != null) OnHExit();
            _proc = proc;
            _ready = false;
            _active = false;
            _working = StudioLightsState.CreateDefault();
            _builtSignature = "";
            _created.Clear();
            FreeHStudioSuite.Logger.LogInfo("Studio lights module: HSceneProc.Start hooked; waiting for the H character light.");
        }

        public void Tick()
        {
            if (_proc == null) return;
            if (_proc == null) { OnHExit(); return; }
            if (!_ready)
            {
                if (!FreeHStudioSuite.ScreenEffects.IsReady) return;
                try
                {
                    _charaLight = _proc.lightCamera;
                    _ready = true;
                    if (_charaLight != null)
                        FreeHStudioSuite.Logger.LogInfo("Studio lights module ready: H lightCamera='" + _charaLight.name + "' parent='" + (_charaLight.transform.parent == null ? "(root)" : _charaLight.transform.parent.name) + "' color=" + _charaLight.color + " intensity=" + _charaLight.intensity + " mask=0x" + _charaLight.cullingMask.ToString("X"));
                    else
                        FreeHStudioSuite.Logger.LogWarning("Studio lights module: HSceneProc.lightCamera is null; only Studio scene Light objects can be applied.");
                }
                catch (Exception ex)
                {
                    FreeHStudioSuite.Logger.LogWarning("Studio lights module: waiting for H character light failed: " + ex.Message);
                    return;
                }
            }
            if (_active)
            {
                ApplyCharaEveryFrame();
                UpdateCameraFill();
            }
        }

        public void Enable()
        {
            if (!IsReady) return;
            if (_active) return;
            try
            {
                if (!_originalCaptured) CaptureOriginal();
                _active = true;
                ApplyState(_working, true);
                FreeHStudioSuite.Logger.LogInfo("Studio lights override enabled: " + _working.Summary());
            }
            catch (Exception ex)
            {
                FreeHStudioSuite.Logger.LogWarning("Studio lights module: enabling override failed: " + ex);
                RestoreOriginal();
                _active = false;
            }
        }

        public void Disable()
        {
            if (!_active && !_originalCaptured) return;
            RestoreOriginal();
            _active = false;
            FreeHStudioSuite.Logger.LogInfo("Studio lights override disabled; H character light restored and Studio light objects removed.");
        }

        public void ApplyWorking()
        {
            if (!_ready || !_active) return;
            try { ApplyState(_working, false); }
            catch (Exception ex) { FreeHStudioSuite.Logger.LogWarning("Studio lights module: apply failed: " + ex); }
        }

        public void LoadWorking(StudioLightsState state, bool enable)
        {
            if (state == null) return;
            _working = state.Clone();
            _working.Sanitize();
            if (!_ready) return;
            if (enable)
            {
                if (!_active) Enable();
                else ApplyWorking();
            }
            else if (_active) ApplyWorking();
        }

        public void ResetWorking()
        {
            _working = StudioLightsState.CreateDefault();
            if (_active) ApplyWorking();
        }

        public void OnHExit()
        {
            if (_proc == null && !_originalCaptured && _root == null && _customRoot == null) return;
            RestoreOriginal();
            _active = false;
            _ready = false;
            _proc = null;
            _charaLight = null;
            _builtSignature = "";
            FreeHStudioSuite.Logger.LogInfo("Studio lights module: left H and released its light references.");
        }

        private void CaptureOriginal()
        {
            if (_originalCaptured) return;
            if (_charaLight != null)
            {
                _oldColor = _charaLight.color;
                _oldIntensity = _charaLight.intensity;
                _oldShadows = _charaLight.shadows;
                _oldLocalRotation = _charaLight.transform.localRotation;
                _oldEnabled = _charaLight.enabled;
                _originalCaptured = true;
            }
        }

        private void RestoreOriginal()
        {
            EndTakeover();
            if (_originalCaptured && _charaLight != null)
            {
                try
                {
                    _charaLight.color = _oldColor;
                    _charaLight.intensity = _oldIntensity;
                    _charaLight.shadows = _oldShadows;
                    _charaLight.transform.localRotation = _oldLocalRotation;
                    _charaLight.enabled = _oldEnabled;
                }
                catch (Exception ex) { FreeHStudioSuite.Logger.LogWarning("Studio lights module: restoring H character light failed: " + ex.Message); }
            }
            _originalCaptured = false;
            DestroyRoot();
            DestroyCustomLights();
        }

        private void ApplyTakeover(bool wanted)
        {
            if (wanted && !_takeoverActive) BeginTakeover();
            else if (!wanted && _takeoverActive) EndTakeover();
        }

        /// <summary>
        /// "Use the scene's lighting instead of H's" mode. H's native map sun/map lamps are masked off
        /// Map/MapNoShadow and ambient settings are switched to Studio's neutral ambient. H's character
        /// light is not masked (it is overridden directly via charaLight), nor is anything under a
        /// ChaControl or under our Studio light root.
        /// </summary>
        private void BeginTakeover()
        {
            _maskedNativeLights.Clear();
            int count = 0;
            int scanned = 0;
            int keptCharaControl = 0;
            int keptCharaMain = 0;
            int keptOther = 0;
            int itemLayers = LayerMask.GetMask("Map", "MapNoShadow");
            try
            {
                foreach (Light l in UnityEngine.Object.FindObjectsOfType<Light>())
                {
                    if (l == null) continue;
                    scanned++;
                    bool ours = (_root != null && l.transform.IsChildOf(_root.transform)) || (_customRoot != null && l.transform.IsChildOf(_customRoot.transform));
                    bool mainChara = l == _charaLight;
                    bool underChara = l.GetComponentInParent<ChaControl>() != null;
                    bool affectsMap = (l.cullingMask & itemLayers) != 0;
                    Transform lp = l.transform.parent;
                    string diag = "Studio lights takeover diag: light='" + l.name + "' type=" + l.type + " int=" + l.intensity.ToString("F2") + " mask=0x" + l.cullingMask.ToString("X") + " layer=" + LayerMask.LayerToName(l.gameObject.layer) + " parent='" + (lp == null ? "(root)" : lp.name) + "' ours=" + ours + " mainChara=" + mainChara + " underChaControl=" + underChara + " affectsMap=" + affectsMap;
                    if (ours) { FreeHStudioSuite.Logger.LogInfo(diag + " -> KEEP (our light)"); continue; }
                    if (mainChara) { FreeHStudioSuite.Logger.LogInfo(diag + " -> KEEP (overridden as Studio charaLight)"); keptCharaMain++; continue; }
                    if (underChara) { FreeHStudioSuite.Logger.LogInfo(diag + " -> KEEP (under ChaControl)"); keptCharaControl++; continue; }
                    if (!affectsMap) { FreeHStudioSuite.Logger.LogInfo(diag + " -> KEEP (does not touch Map layers; possible H default residual)"); keptOther++; continue; }
                    FreeHStudioSuite.Logger.LogInfo(diag + " -> MASK Map/MapNoShadow");
                    _maskedNativeLights.Add(new SavedNativeLight { Light = l, CullingMask = l.cullingMask });
                    l.cullingMask &= ~itemLayers;
                    count++;
                }
                if (!_ambientSaved)
                {
                    _oldAmbientMode = RenderSettings.ambientMode;
                    _oldSun = RenderSettings.sun;
                    _oldAmbientProbe = RenderSettings.ambientProbe;
                    _oldReflectionIntensity = RenderSettings.reflectionIntensity;
                    _oldAmbientIntensity = RenderSettings.ambientIntensity;
                    _oldAmbientSky = RenderSettings.ambientSkyColor;
                    _oldAmbientEquator = RenderSettings.ambientEquatorColor;
                    _oldAmbientGround = RenderSettings.ambientGroundColor;
                    _oldDefaultReflectionMode = RenderSettings.defaultReflectionMode;
                    _oldCustomReflection = RenderSettings.customReflection;
                    _oldReflectionBounces = RenderSettings.reflectionBounces;
                    _oldSkybox = RenderSettings.skybox;
                    _ambientSaved = true;
                }
                FreeHStudioSuite.Logger.LogInfo("Studio lights takeover diag before: " + AmbientDiag());
                // Isolate the H map environment as well: its skybox, default reflection, reflection
                // probes and baked lightmaps all contribute lighting without being Light components.
                if (!_reflectionProbesSaved)
                {
                    _disabledReflectionProbes.Clear();
                    foreach (ReflectionProbe probe in UnityEngine.Object.FindObjectsOfType<ReflectionProbe>())
                    {
                        if (probe == null) continue;
                        _disabledReflectionProbes.Add(new SavedReflectionProbe { Probe = probe, Enabled = probe.enabled, Intensity = probe.intensity });
                        probe.intensity = 0f;
                        probe.enabled = false;
                    }
                    _reflectionProbesSaved = true;
                }
                if (!_lightmapsSaved)
                {
                    _oldLightmaps = LightmapSettings.lightmaps;
                    _oldLightmapsMode = LightmapSettings.lightmapsMode;
                    _lightmapsSaved = true;
                }
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
                RenderSettings.sun = null;
                RenderSettings.skybox = null;
                RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Custom;
                RenderSettings.customReflection = null;
                RenderSettings.reflectionBounces = 0;
                RenderSettings.ambientProbe = new UnityEngine.Rendering.SphericalHarmonicsL2();
                RenderSettings.reflectionIntensity = 0.7f;
                ApplySceneAmbientTint(null);
                RenderSettings.ambientIntensity = 1.5f;
                try { LightmapSettings.lightmaps = new LightmapData[0]; }
                catch (Exception ex) { FreeHStudioSuite.Logger.LogWarning("Studio lights takeover: clearing H baked lightmaps failed: " + ex.Message); }
                _takeoverActive = true;
                FreeHStudioSuite.Logger.LogInfo("Studio lights takeover: using scene lighting instead of H native lights; scanned " + scanned + " Light(s), masked " + count + " H native map Light(s) off Map/MapNoShadow, kept mainChara=" + keptCharaMain + " underChaControl=" + keptCharaControl + " other=" + keptOther + "; isolated H map environment (skybox/default reflection/" + _disabledReflectionProbes.Count + " ReflectionProbe(s)/" + (_oldLightmaps == null ? 0 : _oldLightmaps.Length) + " lightmap(s)) and switched ambientMode/sun/ambient to Studio values. after: " + AmbientDiag());
            }
            catch (Exception ex)
            {
                _takeoverActive = true;
                FreeHStudioSuite.Logger.LogWarning("Studio lights takeover: some H native lights could not be masked: " + ex);
            }
        }

        private void EndTakeover()
        {
            if (!_takeoverActive && !_ambientSaved && _maskedNativeLights.Count == 0) return;
            foreach (SavedNativeLight saved in _maskedNativeLights)
                if (saved.Light != null) saved.Light.cullingMask = saved.CullingMask;
            _maskedNativeLights.Clear();
            if (_ambientSaved)
            {
                RenderSettings.ambientMode = _oldAmbientMode;
                RenderSettings.sun = _oldSun;
                RenderSettings.skybox = _oldSkybox;
                RenderSettings.defaultReflectionMode = _oldDefaultReflectionMode;
                RenderSettings.customReflection = _oldCustomReflection;
                RenderSettings.reflectionBounces = _oldReflectionBounces;
                RenderSettings.ambientProbe = _oldAmbientProbe;
                RenderSettings.reflectionIntensity = _oldReflectionIntensity;
                RenderSettings.ambientIntensity = _oldAmbientIntensity;
                RenderSettings.ambientSkyColor = _oldAmbientSky;
                RenderSettings.ambientEquatorColor = _oldAmbientEquator;
                RenderSettings.ambientGroundColor = _oldAmbientGround;
                _ambientSaved = false;
            }
            if (_reflectionProbesSaved)
            {
                foreach (SavedReflectionProbe saved in _disabledReflectionProbes)
                {
                    if (saved.Probe == null) continue;
                    saved.Probe.enabled = saved.Enabled;
                    saved.Probe.intensity = saved.Intensity;
                }
                _disabledReflectionProbes.Clear();
                _reflectionProbesSaved = false;
            }
            if (_lightmapsSaved)
            {
                try
                {
                    LightmapSettings.lightmaps = _oldLightmaps;
                    LightmapSettings.lightmapsMode = _oldLightmapsMode;
                }
                catch (Exception ex) { FreeHStudioSuite.Logger.LogWarning("Studio lights takeover: restoring H lightmaps failed: " + ex.Message); }
                _oldLightmaps = null;
                _lightmapsSaved = false;
            }
            bool was = _takeoverActive;
            _takeoverActive = false;
            if (was) FreeHStudioSuite.Logger.LogInfo("Studio lights takeover ended; H native map light masks and ambient settings restored.");
        }

        private static string AmbientDiag()
        {
            int probes = 0, probesEnabled = 0;
            foreach (ReflectionProbe p in UnityEngine.Object.FindObjectsOfType<ReflectionProbe>()) { if (p == null) continue; probes++; if (p.enabled) probesEnabled++; }
            LightmapData[] maps = LightmapSettings.lightmaps;
            return "ambientMode=" + RenderSettings.ambientMode + " ambientProbe00=" + RenderSettings.ambientProbe[0, 0].ToString("F3") + " ambientIntensity=" + RenderSettings.ambientIntensity.ToString("F2") + " reflectionIntensity=" + RenderSettings.reflectionIntensity.ToString("F2") + " skybox=" + (RenderSettings.skybox == null ? "(null)" : RenderSettings.skybox.name) + " sun=" + (RenderSettings.sun == null ? "(null)" : RenderSettings.sun.name) + " defaultReflectionMode=" + RenderSettings.defaultReflectionMode + " defaultReflection=" + (RenderSettings.defaultReflectionMode == UnityEngine.Rendering.DefaultReflectionMode.Custom ? (RenderSettings.customReflection == null ? "(null)" : RenderSettings.customReflection.name) : "(skybox)") + " reflectionBounces=" + RenderSettings.reflectionBounces + " fog=" + RenderSettings.fog + " reflectionProbes=" + probes + " enabled=" + probesEnabled + " lightmaps=" + (maps == null ? 0 : maps.Length);
        }

        private void DestroyRoot()
        {
            if (_root != null){ UnityEngine.Object.Destroy(_root); _root = null; }
            _created.Clear();
            _builtSignature = "";
        }

        private void DestroyCustomLights()
        {
            if (_customRoot != null) { UnityEngine.Object.Destroy(_customRoot); _customRoot = null; }
            _customSceneLight = null;
            _customCameraLight = null;
        }

        /// <summary>
        /// Two additive directional fills: one only for map layers (world-fixed) and one only for
        /// character layers whose direction is relative to the H camera. They are independent of the
        /// imported scene lights and are applied on top of them (or on top of H's normal lighting when
        /// the module is manually enabled without scene takeover).
        /// </summary>
        private void EnsureCustomLights(StudioLightsState s, SceneColorFilterData sceneFilter)
        {
            if (s == null) return;
            if (s.customSceneLight == null) s.customSceneLight = new StudioCustomFillLightData();
            if (s.customCameraLight == null) s.customCameraLight = new StudioCustomFillLightData();
            bool want = s.customSceneLight.enabled || s.customCameraLight.enabled;
            if (_customRoot == null)
            {
                if (!want) return;
                int sceneMask = LayerMask.GetMask("Map", "MapNoShadow");
                int cameraMask = FreeHStudioSuite.ScreenEffects == null ? ~0 : FreeHStudioSuite.ScreenEffects.HCameraCullingMask;
                if (cameraMask == 0) cameraMask = ~0;
                _customRoot = new GameObject("FreeHStudioSuite_CustomFillLights");
                _customRoot.transform.SetParent(FreeHStudioSuite.Instance.transform, false);
                _customSceneLight = CreateCustomLight(_customRoot.transform, "CustomSceneFill", sceneMask);
                _customCameraLight = CreateCustomLight(_customRoot.transform, "CustomLensFill", cameraMask);
                FreeHStudioSuite.Logger.LogInfo("Studio lights: custom additive fill lights created; scene mask=0x" + sceneMask.ToString("X") + " (Map/MapNoShadow, world-fixed), lens fill mask=0x" + cameraMask.ToString("X") + " (H camera.cullingMask, everything visible to the lens, camera-relative).");
            }
            if (_customCameraLight != null)
            {
                int cameraMask = FreeHStudioSuite.ScreenEffects == null ? ~0 : FreeHStudioSuite.ScreenEffects.HCameraCullingMask;
                if (cameraMask != 0) _customCameraLight.cullingMask = cameraMask;
            }
            ApplyCustomFill(_customSceneLight, s.customSceneLight, false);
            ApplySceneColorToLight(_customSceneLight, sceneFilter);
            ApplyCustomFill(_customCameraLight, s.customCameraLight, true);
        }

        private static Color ApplySceneColor(Color source, SceneColorFilterData filter)
        {
            if (filter == null || !filter.enabled || filter.tint == null) return source;
            float r = source.r;
            float g = source.g;
            float b = source.b;
            float lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
            r = lum + (r - lum) * filter.saturation;
            g = lum + (g - lum) * filter.saturation;
            b = lum + (b - lum) * filter.saturation;
            r = (r - 0.5f) * filter.contrast + 0.5f;
            g = (g - 0.5f) * filter.contrast + 0.5f;
            b = (b - 0.5f) * filter.contrast + 0.5f;
            float k = Mathf.Clamp01(filter.strength);
            float tr = Mathf.Lerp(1f, Mathf.Clamp01(filter.tint.r), k);
            float tg = Mathf.Lerp(1f, Mathf.Clamp01(filter.tint.g), k);
            float tb = Mathf.Lerp(1f, Mathf.Clamp01(filter.tint.b), k);
            return new Color(Mathf.Clamp01(r * tr), Mathf.Clamp01(g * tg), Mathf.Clamp01(b * tb), source.a);
        }

        private static void ApplySceneColorToLight(Light light, SceneColorFilterData filter)
        {
            if (light == null || filter == null || !filter.enabled) return;
            light.color = ApplySceneColor(light.color, filter);
            light.intensity *= filter.brightness;
        }

        /// <summary>
        /// Tint only the Studio environment ambient used by takeover and lights that target Map
        /// layers. The character light and the camera lens LUTs are not touched.
        /// </summary>
        private static void ApplySceneAmbientTint(SceneColorFilterData filter)
        {
            RenderSettings.ambientSkyColor = ApplySceneColor(new Color(0.318f, 0.3405f, 0.3885f, 1.5f), filter);
            RenderSettings.ambientEquatorColor = ApplySceneColor(new Color(0.171f, 0.1875f, 0.1995f, 1.5f), filter);
            RenderSettings.ambientGroundColor = ApplySceneColor(new Color(0.0705f, 0.0645f, 0.0525f, 1.5f), filter);
            RenderSettings.ambientIntensity = 1.5f * (filter != null && filter.enabled ? filter.brightness : 1f);
        }

        private static Light CreateCustomLight(Transform parent, string name, int mask)
        {
            GameObject go = new GameObject("FreeHStudioSuite_" + name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            Light l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.cullingMask = mask;
            l.shadows = LightShadows.None;
            l.enabled = false;
            return l;
        }

        private static void ApplyCustomFill(Light light, StudioCustomFillLightData d, bool cameraRelative)
        {
            if (light == null || d == null) return;
            light.enabled = d.enabled;
            light.color = d.color == null ? Color.white : d.color.ToColor();
            light.intensity = d.intensity;
            light.shadows = d.shadow ? LightShadows.Soft : LightShadows.None;
            if (cameraRelative) ApplyCameraRelativeRotation(light.transform, d);
            else light.transform.rotation = Quaternion.Euler(d.rotX, d.rotY, 0f);
        }

        private static void ApplyCameraRelativeRotation(Transform light, StudioCustomFillLightData d)
        {
            Transform cam = FreeHStudioSuite.ScreenEffects == null ? null : FreeHStudioSuite.ScreenEffects.HCameraTransform;
            Quaternion baseRotation = cam != null ? cam.rotation : Quaternion.identity;
            light.rotation = baseRotation * Quaternion.Euler(d.rotX, d.rotY, 0f);
        }

        /// <summary>Lens fill must follow every camera rotation, including during normal H animation.</summary>
        private void UpdateCameraFill()
        {
            if (_customCameraLight == null || !_customCameraLight.enabled) return;
            StudioCustomFillLightData d = _working == null ? null : _working.customCameraLight;
            if (d == null || !d.enabled) return;
            try { ApplyCameraRelativeRotation(_customCameraLight.transform, d); }
            catch (Exception ex) { FreeHStudioSuite.Logger.LogWarning("Studio lights: camera fill rotation failed: " + ex.Message); }
        }

        private void ApplyCharaEveryFrame()
        {
            if (_charaLight == null || _working.charaLight == null) return;
            try
            {
                StudioCharaLightData c = _working.charaLight;
                _charaLight.color = c.color.ToColor();
                _charaLight.intensity = c.intensity;
                _charaLight.shadows = c.shadow ? LightShadows.Soft : LightShadows.None;
                _charaLight.enabled = true;
                // Studio uses an absolute Euler rotation for its character-light root. H's light is a
                // child of the camera, so set world rotation every frame to prevent camera rotation
                // from dragging the Studio light direction along.
                _charaLight.transform.rotation = Quaternion.Euler(c.rotX, c.rotY, 0f);
            }
            catch (Exception ex) { FreeHStudioSuite.Logger.LogWarning("Studio lights module: applying character light failed: " + ex.Message); }
        }

        private static string Signature(StudioLightsState s)
        {
            if (s == null || s.lights == null || s.lights.Count == 0) return "";
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            foreach (StudioLightObjectData l in s.lights)
            {
                if (l == null) continue;
                b.Append(l.no).Append(':').Append(l.name).Append('|');
            }
            return b.ToString();
        }

        private void ApplyState(StudioLightsState s, bool verbose)
        {
            if (!_ready) return;
            ApplyCharaEveryFrame();
            if (s == null) return;
            s.Sanitize();
            SceneColorFilterData sceneFilter = FreeHStudioSuite.ScreenEffects == null ? null : FreeHStudioSuite.ScreenEffects.Working.sceneColorFilter;
            ApplyTakeover(s.takeoverHLights);
            if (_takeoverActive) ApplySceneAmbientTint(sceneFilter);
            EnsureCustomLights(s, sceneFilter);
            string sig = Signature(s);
            if (_root == null || sig != _builtSignature)
            {
                DestroyRoot();
                BuildRoot(s);
            }
            if (_root != null)
            {
                Transform root = _root.transform;
                Vector3 hStart; Quaternion hStartRot;
                GetHStart(out hStart, out hStartRot);
                Vector3 anchor = s.anchorValid ? new Vector3(s.anchorX, s.anchorY, s.anchorZ) : Vector3.zero;
                float yaw = s.anchorValid ? s.anchorYaw : 0f;
                Quaternion rootRot = hStartRot * Quaternion.Inverse(Quaternion.Euler(0f, yaw, 0f));
                root.rotation = rootRot;
                root.position = hStart - rootRot * anchor;
            }
            foreach (CreatedLight created in _created)
            {
                if (created == null || created.Root == null || created.Light == null || created.Data == null) continue;
                UpdateLightObject(created);
                int mapMask = LayerMask.GetMask("Map", "MapNoShadow");
                int charaMask = _charaLight != null ? _charaLight.cullingMask : LayerMask.GetMask("Chara");
                bool sceneOnly = (created.Light.cullingMask & mapMask) != 0 && (created.Light.cullingMask & charaMask) == 0;
                if (sceneOnly) ApplySceneColorToLight(created.Light, sceneFilter);
            }
            if (verbose)
                FreeHStudioSuite.Logger.LogInfo("Studio lights: applied " + _created.Count + " scene Light object(s); anchor " + (s.anchorValid ? "(" + s.anchorX.ToString("F3") + "," + s.anchorY.ToString("F3") + "," + s.anchorZ.ToString("F3") + ") yaw " + s.anchorYaw.ToString("F2") : "(origin)") + " aligned to H start.");
        }

        private void GetHStart(out Vector3 pos, out Quaternion rot)
        {
            pos = Vector3.zero; rot = Quaternion.identity;
            try
            {
                Traverse tr = Traverse.Create(_proc);
                pos = tr.Field("initPos").GetValue<Vector3>();
                rot = tr.Field("initRot").GetValue<Quaternion>();
            }
            catch (Exception ex) { FreeHStudioSuite.Logger.LogWarning("Studio lights: could not read H initPos/initRot: " + ex.Message); }
        }

        private void BuildRoot(StudioLightsState s)
        {
            _builtSignature = Signature(s);
            if (s.lights == null || s.lights.Count == 0) return;
            _root = new GameObject("FreeHStudioSuite_StudioLights");
            _root.transform.SetParent(FreeHStudioSuite.Instance.transform, false);
            Studio.Info info = Studio.Info.Instance;
            if (info == null || !info.isLoadList)
            {
                FreeHStudioSuite.Logger.LogWarning("Studio lights: Studio.Info light table is not loaded; cannot create scene Light objects.");
                return;
            }
            for (int i = 0; i < s.lights.Count; i++)
            {
                StudioLightObjectData data = s.lights[i];
                Studio.Info.LightLoadInfo meta;
                if (!info.dicLightLoadInfo.TryGetValue(data.no, out meta) || meta == null)
                {
                    FreeHStudioSuite.Logger.LogWarning("Studio lights: light prefab no=" + data.no + " ('" + data.name + "') is not in dicLightLoadInfo; skipped.");
                    continue;
                }
                try
                {
                    GameObject go = Studio.Utility.LoadAsset<GameObject>(meta.bundlePath, meta.fileName, meta.manifest);
                    if (go == null)
                    {
                        FreeHStudioSuite.Logger.LogWarning("Studio lights: prefab for no=" + data.no + " returned null (" + meta.bundlePath + "/" + meta.fileName + ").");
                        continue;
                    }
                    go.name = "FHSuiteLight_" + data.no + "_" + i;
                    go.transform.SetParent(_root.transform, false);
                    Light light = go.GetComponentInChildren<Light>(true);
                    if (light == null)
                    {
                        FreeHStudioSuite.Logger.LogWarning("Studio lights: prefab '" + meta.name + "' no=" + data.no + " has no Light component; skipped.");
                        UnityEngine.Object.Destroy(go);
                        continue;
                    }
                    int mask = light.cullingMask;
                    if (meta.target == Studio.Info.LightLoadInfo.Target.Chara)
                        mask ^= LayerMask.GetMask("Map", "MapNoShadow");
                    else if (meta.target == Studio.Info.LightLoadInfo.Target.Map)
                        mask ^= LayerMask.GetMask("Chara");
                    light.cullingMask = mask;
                    CreatedLight cl = new CreatedLight { Root = go, Light = light, Data = data };
                    _created.Add(cl);
                    UpdateLightObject(cl);
                    FreeHStudioSuite.Logger.LogInfo("Studio lights: created prefab '" + meta.name + "' no=" + data.no + " type=" + light.type + " intensity=" + data.intensity.ToString("F3") + " range=" + data.range.ToString("F2") + " mask=0x" + mask.ToString("X"));
                }
                catch (Exception ex)
                {
                    FreeHStudioSuite.Logger.LogWarning("Studio lights: creating Light no=" + data.no + " ('" + data.name + "') failed: " + ex);
                }
            }
        }

        private static void UpdateLightObject(CreatedLight c)
        {
            StudioLightObjectData d = c.Data;
            Transform t = c.Root.transform;
            t.localPosition = new Vector3(d.posX, d.posY, d.posZ);
            t.localRotation = Quaternion.Euler(d.rotX, d.rotY, d.rotZ);
            t.localScale = new Vector3(d.scaleX == 0f ? 1f : d.scaleX, d.scaleY == 0f ? 1f : d.scaleY, d.scaleZ == 0f ? 1f : d.scaleZ);
            Light l = c.Light;
            l.color = d.color.ToColor();
            l.intensity = d.intensity;
            l.range = d.range;
            l.spotAngle = d.spotAngle;
            l.shadows = d.shadow ? LightShadows.Soft : LightShadows.None;
            l.enabled = d.enable;
        }

        public static StudioLightsState ExtractFromSceneInfo(SceneInfo info)
        {
            StudioLightsState s = StudioLightsState.CreateDefault();
            if (info == null) return s;
            if (info.charaLight != null)
            {
                s.charaLight.color = ColorValue.FromColor(info.charaLight.color);
                s.charaLight.intensity = info.charaLight.intensity;
                s.charaLight.rotX = info.charaLight.rot[0];
                s.charaLight.rotY = info.charaLight.rot[1];
                s.charaLight.shadow = info.charaLight.shadow;
            }
            if (info.mapLight != null)
            {
                s.mapLight.color = ColorValue.FromColor(info.mapLight.color);
                s.mapLight.intensity = info.mapLight.intensity;
                s.mapLight.rotX = info.mapLight.rot[0];
                s.mapLight.rotY = info.mapLight.rot[1];
                s.mapLight.shadow = info.mapLight.shadow;
                s.mapLight.type = (int)info.mapLight.type;
            }
            Vector3 anchor; float yaw; string anchorName;
            FindAnchor(info, out anchor, out yaw, out anchorName);
            s.anchorX = anchor.x; s.anchorY = anchor.y; s.anchorZ = anchor.z; s.anchorYaw = yaw;
            s.anchorValid = true;
            s.takeoverHLights = true;
            s.lights = new List<StudioLightObjectData>();
            CollectLights(info.dicObject.Values, Matrix4x4.identity, true, s.lights);
            ResolveLegacyLightIds(s.lights);
            s.Sanitize();
            FreeHStudioSuite.Logger.LogInfo("Studio lights extracted from scene: chara light intensity " + s.charaLight.intensity.ToString("F2") + " color " + s.charaLight.color.r.ToString("F2") + "," + s.charaLight.color.g.ToString("F2") + "," + s.charaLight.color.b.ToString("F2") + " rot (" + s.charaLight.rotX + "," + s.charaLight.rotY + ") shadow " + s.charaLight.shadow + "; " + s.lights.Count + " Light object(s); anchor " + anchorName + " pos " + anchor + " yaw " + yaw.ToString("F1"));
            return s;
        }

        /// <summary>
        /// Sideloader normally compatibility-resolves old scene light ids in ExtendedSave.SceneBeingLoaded.
        /// In our read-only main-game import that callback crashes because Studio.Studio is absent, so
        /// mirror its lookup: first LoadedStudioResolutionInfos with ResolveItem and old Slot == saved id.
        /// Reflection keeps Sideloader an optional dependency.
        /// </summary>
        private static void ResolveLegacyLightIds(List<StudioLightObjectData> lights)
        {
            if (lights == null || lights.Count == 0) return;
            try
            {
                Studio.Info info = Studio.Info.Instance;
                if (info == null || info.dicLightLoadInfo == null) return;
                bool need = false;
                foreach (StudioLightObjectData l in lights) if (l != null && !info.dicLightLoadInfo.ContainsKey(l.no)) { need = true; break; }
                if (!need) return;
                Type resolver = null;
                foreach (System.Reflection.Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    resolver = asm.GetType("Sideloader.AutoResolver.UniversalAutoResolver", false);
                    if (resolver != null) break;
                }
                if (resolver == null) return;
                System.Reflection.PropertyInfo listProp = resolver.GetProperty("LoadedStudioResolutionInfos", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (listProp == null) return;
                System.Collections.IEnumerable all = listProp.GetValue(null, null) as System.Collections.IEnumerable;
                if (all == null) return;
                foreach (StudioLightObjectData l in lights)
                {
                    if (l == null || info.dicLightLoadInfo.ContainsKey(l.no)) continue;
                    int oldNo = l.no;
                    foreach (object ri in all)
                    {
                        if (ri == null) continue;
                        Type rt = ri.GetType();
                        System.Reflection.PropertyInfo resolveProp = rt.GetProperty("ResolveItem");
                        System.Reflection.PropertyInfo slotProp = rt.GetProperty("Slot");
                        System.Reflection.PropertyInfo localProp = rt.GetProperty("LocalSlot");
                        if (resolveProp == null || slotProp == null || localProp == null) continue;
                        bool resolve = Convert.ToBoolean(resolveProp.GetValue(ri, null));
                        int slot = Convert.ToInt32(slotProp.GetValue(ri, null));
                        if (!resolve || slot != oldNo) continue;
                        int local = Convert.ToInt32(localProp.GetValue(ri, null));
                        if (local > 0)
                        {
                            l.no = local;
                            FreeHStudioSuite.Logger.LogInfo("Studio lights: Sideloader compatibility-resolved legacy light id " + oldNo + " -> local id " + local + " (loaded=" + info.dicLightLoadInfo.ContainsKey(local) + ").");
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                FreeHStudioSuite.Logger.LogWarning("Studio lights: Sideloader legacy light-id resolution failed: " + ex.Message);
            }
        }

        private static void CollectLights(IEnumerable<ObjectInfo> infos, Matrix4x4 parent, bool parentVisible, List<StudioLightObjectData> lights)
        {
            if (infos == null) return;
            foreach (ObjectInfo info in infos)
            {
                if (info == null) continue;
                ChangeAmount ca = info.changeAmount;
                Matrix4x4 m = parent * Matrix4x4.TRS(ca.pos, Quaternion.Euler(ca.rot), ca.scale);
                bool visible = parentVisible && info.visible;
                OILightInfo li = info as OILightInfo;
                if (li != null)
                {
                    if (!visible) continue;
                    StudioLightObjectData d = new StudioLightObjectData();
                    d.no = li.no;
                    d.color = ColorValue.FromColor(li.color);
                    d.intensity = li.intensity;
                    d.range = li.range;
                    d.spotAngle = li.spotAngle;
                    d.shadow = li.shadow;
                    d.enable = li.enable;
                    Vector3 p = m.GetColumn(3);
                    Vector3 ax = m.GetColumn(0), ay = m.GetColumn(1), az = m.GetColumn(2);
                    Quaternion rot = Quaternion.identity;
                    if (az.sqrMagnitude > 1e-10f && ay.sqrMagnitude > 1e-10f)
                        rot = Quaternion.LookRotation(az, ay);
                    Vector3 eu = rot.eulerAngles;
                    d.posX = p.x; d.posY = p.y; d.posZ = p.z;
                    d.rotX = eu.x; d.rotY = eu.y; d.rotZ = eu.z;
                    d.scaleX = ax.magnitude; d.scaleY = ay.magnitude; d.scaleZ = az.magnitude;
                    Studio.Info infoSingleton = Studio.Info.Instance;
                    Studio.Info.LightLoadInfo meta = null;
                    if (infoSingleton != null && infoSingleton.dicLightLoadInfo.TryGetValue(li.no, out meta) && meta != null)
                        d.name = meta.name;
                    else
                        d.name = "Light #" + li.no;
                    lights.Add(d);
                    continue;
                }
                OIFolderInfo folder = info as OIFolderInfo;
                if (folder != null) { CollectLights(folder.child, m, visible, lights); continue; }
                OIItemInfo item = info as OIItemInfo;
                if (item != null) CollectLights(item.child, m, visible, lights);
            }
        }

        private static void FindAnchor(SceneInfo sceneInfo, out Vector3 pos, out float yaw, out string name)
        {
            OICharInfo found = null;
            Matrix4x4 foundMatrix = Matrix4x4.identity;
            if (sceneInfo != null && sceneInfo.dicObject != null)
                VisitForAnchor(sceneInfo.dicObject.Values, Matrix4x4.identity, ref found, ref foundMatrix);
            if (found == null)
            {
                pos = Vector3.zero; yaw = 0f; name = "the scene origin (no characters)"; return;
            }
            pos = foundMatrix.MultiplyPoint3x4(Vector3.zero);
            Vector3 forward = foundMatrix.MultiplyVector(Vector3.forward);
            yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            name = found.sex == 1 ? "the female character" : "the character";
        }

        private static void VisitForAnchor(IEnumerable<ObjectInfo> infos, Matrix4x4 parent, ref OICharInfo found, ref Matrix4x4 foundMatrix)
        {
            if (infos == null) return;
            foreach (ObjectInfo info in infos)
            {
                if (info == null) continue;
                ChangeAmount ca = info.changeAmount;
                Matrix4x4 m = parent * Matrix4x4.TRS(ca.pos, Quaternion.Euler(ca.rot), ca.scale);
                OICharInfo chara = info as OICharInfo;
                if (chara != null)
                {
                    if (found == null || (found.sex != 1 && chara.sex == 1)) { found = chara; foundMatrix = m; }
                    continue;
                }
                OIFolderInfo folder = info as OIFolderInfo;
                if (folder != null) { VisitForAnchor(folder.child, m, ref found, ref foundMatrix); continue; }
                OIItemInfo item = info as OIItemInfo;
                if (item != null) VisitForAnchor(item.child, m, ref found, ref foundMatrix);
            }
        }
    }
}
