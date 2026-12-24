using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Manager;
using Studio;
using UnityEngine;

namespace KK_FreeHStudioSuite
{
    /// <summary>
    /// The first (and currently only) feature module: Studio's native System -> Screen Effects page.
    /// The module keeps its own original-H snapshot so it can always restore the game state.
    /// </summary>
    internal sealed class ScreenEffectsModule
    {
        private class SavedEffectState
        {
            public Behaviour Effect;
            public bool Enabled;
            public readonly Dictionary<string, object> Fields = new Dictionary<string, object>();
        }

        private readonly List<SavedEffectState> _savedEffects = new List<SavedEffectState>();
        private HSceneProc _proc;
        private Camera _camera;
        private CameraEffector _effector;
        private CameraEffectorConfig _config;
        private bool _ready;
        private bool _active;
        private bool _originalCaptured;
        private bool _lutRequested;
        private bool _lastLutReady;
        private string _lastColorLogKey = "";
        // Do not touch Manager.Config here: module construction happens in plugin Awake, before the
        // game's Config singleton is ready. OnHEnter replaces this with CreateDefault() at H time.
        private ScreenEffectsState _working = new ScreenEffectsState();

        private bool _savedConfig;
        private bool _oldUseDOF, _oldUseFog, _oldUseBloom, _oldUseVignette, _oldUseAmplifyOcclus, _oldUseSunShafts;
        private bool _savedFog;
        private bool _oldRenderFog;
        private Color _oldRenderFogColor;
        private float _oldRenderFogStart;
        private int _oldQuality = -1;
        private Color _oldAmbientShadow;
        private Color _oldLineColor;
        private float _oldLineWidth;
        private Texture _oldRamp;
        private readonly Dictionary<int, Texture2D> _ramps = new Dictionary<int, Texture2D>();
        private readonly HashSet<int> _failedRamps = new HashSet<int>();
        private AmplifyColorEffect _customLensFilter;
        private Texture2D _customLensLut;
        private string _customLensLutKey = "";
        private AmplifyColorEffect _customSceneFilter;
        private Texture2D _customSceneLut;
        private string _customSceneLutKey = "";
        private SceneFilterMaskRenderer _sceneFilterMask;
        private bool _customLensActive;
        private bool _customSceneActive;

        public bool IsInFreeH { get { return _proc != null; } }
        public bool IsReady { get { return _ready && _effector != null && _camera != null; } }
        public Transform HCameraTransform { get { return _camera == null ? null : _camera.transform; } }
        public int HCameraCullingMask { get { return _camera == null ? ~0 : _camera.cullingMask; } }
        public bool IsActive { get { return _active; } }
        public ScreenEffectsState Working { get { return _working; } }

        public void OnHEnter(HSceneProc proc)
        {
            if (proc == null || proc == _proc) return;
            if (_proc != null) OnHExit();

            // HSceneProc.Start is an iterator method. A Harmony postfix runs when Unity obtains the
            // IEnumerator, before its body (and possibly its flags/dataH fields) has been initialized.
            // Store the proc now and let Tick wait until flags/camera/lstFemale are ready.
            _proc = proc;
            _ready = false;
            _active = false;
            _originalCaptured = false;
            _lutRequested = false;
            _lastLutReady = false;
            _lastColorLogKey = "";
            _savedEffects.Clear();
            _working = ScreenEffectsState.CreateDefault();
            FreeHStudioSuite.Logger.LogInfo("Screen effects module: HSceneProc.Start hooked; waiting for H flags and the H camera.");
        }

        public void Tick()
        {
            if (_proc == null) return;
            if (_proc == null)
            {
                OnHExit();
                return;
            }
            try
            {
                if (_proc.flags == null) return;
                if (!_proc.flags.isFreeH) return;
            }
            catch { return; }
            if (!_ready)
            {
                try
                {
                    if (_proc.flags == null || _proc.flags.ctrlCamera == null) return;
                    List<ChaControl> females = Traverse.Create(_proc).Field("lstFemale").GetValue<List<ChaControl>>();
                    if (females == null || females.Count == 0) return;
                    Camera camera = _proc.flags.ctrlCamera.thisCmaera;
                    if (camera == null) return;
                    CameraEffector effector = camera.GetComponent<CameraEffector>();
                    if (effector == null) return;
                    _camera = camera;
                    _effector = effector;
                    _config = effector.config ?? camera.GetComponent<CameraEffectorConfig>();
                    _ready = true;
                    FreeHStudioSuite.Logger.LogInfo("Screen effects module: H camera ready (" + camera.name + "), module inactive until enabled or a preset is applied.");
                }
                catch (Exception ex)
                {
                    FreeHStudioSuite.Logger.LogWarning("Screen effects: waiting for the H camera failed once: " + ex.Message);
                }
                return;
            }

            if (!_lutRequested)
            {
                _lutRequested = true;
                LutLibrary.EnsureInitialized(FreeHStudioSuite.Instance);
            }

            bool lutReady = LutLibrary.InfoReady;
            if (lutReady)
            {
                LutLibrary.LogNativeFiltersOnce();
                if (!_lastLutReady && _active)
                {
                    // If the LUT table became ready after the first apply, reload the chosen filters.
                    ApplyState(_working, true);
                }
            }
            _lastLutReady = lutReady;
        }

        /// <summary>Enable the override, capturing the H original once.</summary>
        public void Enable()
        {
            if (!IsReady) return;
            if (_active) return;
            try
            {
                if (!_originalCaptured) CaptureOriginal();
                _active = true;
                ApplyState(_working, true);
                FreeHStudioSuite.Logger.LogInfo("Screen effects override enabled: " + _working.Summary());
            }
            catch (Exception ex)
            {
                FreeHStudioSuite.Logger.LogWarning("Screen effects: enabling override failed: " + ex);
                TryRestore();
                _active = false;
            }
        }

        public void Disable()
        {
            if (!_active && !_originalCaptured) return;
            TryRestore();
            DestroyCustomLensFilter();
            DestroyCustomSceneFilter();
            _active = false;
            FreeHStudioSuite.Logger.LogInfo("Screen effects override disabled; H original values restored.");
        }

        public void ApplyWorking()
        {
            if (!_ready || !_active) return;
            try { ApplyState(_working); }
            catch (Exception ex) { FreeHStudioSuite.Logger.LogWarning("Screen effects: apply failed: " + ex); }
        }

        public void LoadWorking(ScreenEffectsState state, bool enable)
        {
            if (state == null) return;
            _working = state.Clone();
            _working.Sanitize();
            FreeHStudioSuite.Logger.LogInfo("Screen effects: LoadWorking: " + _working.Summary());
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
            _working = ScreenEffectsState.CreateDefault();
            if (_active) ApplyWorking();
        }

        public void OnHExit()
        {
            if (_proc == null) return;
            TryRestore();
            DestroyCustomLensFilter();
            DestroyCustomSceneFilter();
            _active = false;
            _ready = false;
            _proc = null;
            _camera = null;
            _effector = null;
            _config = null;
            FreeHStudioSuite.Logger.LogInfo("Screen effects module: left Free H and released its camera references.");
        }

        private void TryRestore()
        {
            if (!_originalCaptured) return;
            try { RestoreOriginal(); }
            catch (Exception ex) { FreeHStudioSuite.Logger.LogWarning("Screen effects: restore failed: " + ex); }
        }

        private static FieldInfo FindField(Type type, string name)
        {
            for (Type t = type; t != null; t = t.BaseType)
            {
                FieldInfo field = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null) return field;
            }
            return null;
        }

        private SavedEffectState SaveEffect(Behaviour effect, params string[] fields)
        {
            if (effect == null) return null;
            SavedEffectState state = _savedEffects.FirstOrDefault(s => ReferenceEquals(s.Effect, effect));
            if (state == null)
            {
                state = new SavedEffectState { Effect = effect, Enabled = effect.enabled };
                _savedEffects.Add(state);
            }
            foreach (string name in fields)
            {
                if (state.Fields.ContainsKey(name)) continue;
                FieldInfo field = FindField(effect.GetType(), name);
                if (field != null) state.Fields[name] = field.GetValue(effect);
                else FreeHStudioSuite.Logger.LogWarning("Screen effects: field " + name + " not found on " + effect.GetType().Name);
            }
            return state;
        }

        private static void SetField(Behaviour effect, string name, object value)
        {
            if (effect == null) return;
            FieldInfo field = FindField(effect.GetType(), name);
            if (field == null) return;
            if (value is string && field.FieldType.IsEnum) value = Enum.Parse(field.FieldType, (string)value);
            field.SetValue(effect, value);
        }

        private void CaptureOriginal()
        {
            if (_originalCaptured || _effector == null) return;
            _savedEffects.Clear();
            SaveEffect(_effector.amplifyOcclus, "Tint", "Radius", "SampleCount", "Intensity", "PowerExponent", "Bias", "Downsample", "FadeEnabled", "BlurEnabled", "BlurRadius", "BlurPasses", "BlurSharpness");
            SaveEffect(_effector.bloom, "bloomIntensity", "bloomThreshold", "sepBlurSpread");
            SaveEffect(_effector.fog, "height", "startDistance");
            SaveEffect(_effector.dof, "focalSize", "aperture", "focalTransform");
            SaveEffect(_effector.vignette, "intensity", "blur", "blurSpread");
            SaveEffect(_effector.sunShafts, "sunThreshold", "sunColor");
            SaveEffect(_effector.amplifyColor, "LutTexture", "LutBlendTexture", "BlendAmount", "Exposure");

            if (_config != null)
            {
                _oldUseDOF = _config.useDOF;
                _oldUseFog = _config.useFog;
                _oldUseBloom = _config.useBloom;
                _oldUseVignette = _config.useVignette;
                _oldUseAmplifyOcclus = _config.useAmplifyOcclus;
                _oldUseSunShafts = _config.useSunShafts;
                _savedConfig = true;
            }
            _oldRenderFog = RenderSettings.fog;
            _oldRenderFogColor = RenderSettings.fogColor;
            _oldRenderFogStart = RenderSettings.fogStartDistance;
            _savedFog = true;
            _oldQuality = QualitySettings.GetQualityLevel();
            _oldAmbientShadow = Shader.GetGlobalColor(ChaShader._ambientshadowG);
            _oldLineColor = Shader.GetGlobalColor(ChaShader._LineColorG);
            _oldLineWidth = Shader.GetGlobalFloat(ChaShader._linewidthG);
            _oldRamp = Shader.GetGlobalTexture(ChaShader._RampG);
            _originalCaptured = true;
        }

        private void RestoreOriginal()
        {
            if (!_originalCaptured) return;
            DeactivateCustomLensFilter();
            DeactivateCustomSceneFilter();
            foreach (SavedEffectState state in _savedEffects)
            {
                if (state.Effect == null) continue;
                foreach (KeyValuePair<string, object> kv in state.Fields) SetField(state.Effect, kv.Key, kv.Value);
                state.Effect.enabled = state.Enabled;
            }
            _savedEffects.Clear();
            if (_savedConfig && _config != null)
            {
                _config.useDOF = _oldUseDOF;
                _config.useFog = _oldUseFog;
                _config.useBloom = _oldUseBloom;
                _config.useVignette = _oldUseVignette;
                _config.useAmplifyOcclus = _oldUseAmplifyOcclus;
                _config.useSunShafts = _oldUseSunShafts;
            }
            _savedConfig = false;
            if (_savedFog)
            {
                RenderSettings.fog = _oldRenderFog;
                RenderSettings.fogColor = _oldRenderFogColor;
                RenderSettings.fogStartDistance = _oldRenderFogStart;
                _savedFog = false;
            }
            if (_oldQuality >= 0)
            {
                try { QualitySettings.SetQualityLevel(_oldQuality, true); }
                catch (Exception ex) { FreeHStudioSuite.Logger.LogWarning("Screen effects: restore quality failed: " + ex.Message); }
                _oldQuality = -1;
            }
            Shader.SetGlobalColor(ChaShader._ambientshadowG, _oldAmbientShadow);
            Shader.SetGlobalColor(ChaShader._LineColorG, _oldLineColor);
            Shader.SetGlobalFloat(ChaShader._linewidthG, _oldLineWidth);
            if (_oldRamp != null) Shader.SetGlobalTexture(ChaShader._RampG, _oldRamp);
            _originalCaptured = false;
        }

        private Texture2D GetRamp(int id)
        {
            Texture2D cached;
            if (_ramps.TryGetValue(id, out cached)) return cached;
            if (_failedRamps.Contains(id)) return null;
            try
            {
                ListInfoBase listInfo = Singleton<Character>.Instance.chaListCtrl.GetListInfo(ChaListDefine.CategoryNo.mt_ramp, id);
                if (listInfo == null)
                {
                    _failedRamps.Add(id);
                    FreeHStudioSuite.Logger.LogWarning("Screen effects: shadow ramp id " + id + " was not found.");
                    return null;
                }
                string bundle = listInfo.GetInfo(ChaListDefine.KeyType.MainTexAB);
                string file = listInfo.GetInfo(ChaListDefine.KeyType.MainTex);
                if (string.IsNullOrEmpty(bundle) || bundle == "0" || string.IsNullOrEmpty(file) || file == "0") return null;
                Texture2D tex = CommonLib.LoadAsset<Texture2D>(bundle, file, false, string.Empty);
                if (tex != null) _ramps[id] = tex;
                else _failedRamps.Add(id);
                return tex;
            }
            catch (Exception ex)
            {
                _failedRamps.Add(id);
                FreeHStudioSuite.Logger.LogWarning("Screen effects: could not load shadow ramp " + id + ": " + ex.Message);
                return null;
            }
        }

        private static void SafeApply(string name, Action apply)
        {
            try { apply(); }
            catch (Exception ex)
            {
                FreeHStudioSuite.Logger.LogWarning("Screen effects: " + name + " failed (other effects may still apply): " + ex);
            }
        }

        private void ApplyState(ScreenEffectsState s, bool verbose = false)
        {
            if (_effector == null) return;
            if (_config != null)
            {
                _config.useDOF = false;
                _config.useFog = false;
                _config.useBloom = false;
                _config.useVignette = false;
                _config.useAmplifyOcclus = false;
                _config.useSunShafts = false;
            }

            SafeApply("AO", delegate
            {
                Behaviour ao = _effector.amplifyOcclus;
                if (ao == null) return;
                SetField(ao, "SampleCount", "High");
                SetField(ao, "Intensity", 1f);
                SetField(ao, "PowerExponent", 1f);
                SetField(ao, "Bias", 0.1f);
                SetField(ao, "Downsample", false);
                SetField(ao, "FadeEnabled", false);
                SetField(ao, "BlurEnabled", true);
                SetField(ao, "BlurRadius", 4);
                SetField(ao, "BlurPasses", 4);
                SetField(ao, "BlurSharpness", 20f);
                SetField(ao, "Tint", s.aoeColor.ToColor());
                SetField(ao, "Radius", s.aoeRadius);
                ao.enabled = s.enableAOE;
            });

            SafeApply("Bloom", delegate
            {
                Behaviour bloom = _effector.bloom;
                if (bloom == null) return;
                SetField(bloom, "bloomIntensity", s.bloomIntensity);
                SetField(bloom, "bloomThreshold", s.bloomThreshold);
                SetField(bloom, "sepBlurSpread", s.bloomBlur);
                bloom.enabled = s.enableBloom;
            });

            SafeApply("depth of field", delegate
            {
                Behaviour dof = _effector.dof;
                if (dof == null) return;
                SetField(dof, "focalSize", s.depthFocalSize);
                SetField(dof, "aperture", s.depthAperture);
                if (s.enableDepth)
                {
                    CameraControl_Ver2 control = _camera.GetComponent<CameraControl_Ver2>();
                    if (control != null && control.targetTex != null) SetField(dof, "focalTransform", control.targetTex);
                }
                dof.enabled = s.enableDepth;
            });

            SafeApply("fog", delegate
            {
                Behaviour fog = _effector.fog;
                if (fog != null)
                {
                    SetField(fog, "height", s.fogHeight);
                    SetField(fog, "startDistance", s.fogStartDistance);
                    fog.enabled = s.enableFog;
                }
                RenderSettings.fog = s.enableFog;
                if (s.enableFog)
                {
                    RenderSettings.fogColor = s.fogColor.ToColor();
                    RenderSettings.fogStartDistance = s.fogStartDistance;
                }
            });

            SafeApply("vignette", delegate
            {
                Behaviour vignette = _effector.vignette;
                if (vignette == null) return;
                SetField(vignette, "intensity", 0.1f);
                SetField(vignette, "blur", 0.2f);
                SetField(vignette, "blurSpread", 0.75f);
                vignette.enabled = s.enableVignette;
            });

            SafeApply("sun shafts", delegate
            {
                Behaviour shafts = _effector.sunShafts;
                if (shafts == null) return;
                SetField(shafts, "sunThreshold", s.sunThresholdColor.ToColor());
                SetField(shafts, "sunColor", s.sunColor.ToColor());
                shafts.enabled = s.enableSunShafts;
            });

            SafeApply("color flavors", delegate
            {
                var ace = _effector.amplifyColor;
                if (ace == null)
                {
                    FreeHStudioSuite.Logger.LogWarning("Screen effects: H camera has no AmplifyColorEffect; color flavor skipped.");
                    return;
                }
                Texture neutral = ace.DefaultLut;
                Texture lut1 = s.colorFlavor1 == LutLibrary.NeutralLut ? neutral : LutLibrary.GetTexture(s.colorFlavor1);
                Texture lut2 = s.colorFlavor2 == LutLibrary.NeutralLut ? neutral : LutLibrary.GetTexture(s.colorFlavor2);
                if (lut1 == null) lut1 = neutral;
                if (lut2 == null) lut2 = neutral;
                ace.LutTexture = lut1;
                ace.LutBlendTexture = lut2;
                ace.BlendAmount = s.colorFlavorBlend;
                bool anyColour = s.colorFlavor1 != LutLibrary.NeutralLut || s.colorFlavor2 != LutLibrary.NeutralLut;
                ace.enabled = s.colorFlavorEnabled && anyColour && (lut1 != null || lut2 != null);
                int blendBand = s.colorFlavorBlend <= 0.01f ? 0 : (s.colorFlavorBlend >= 0.99f ? 2 : 1);
                string colorKey = s.colorFlavor1 + "|" + s.colorFlavor2 + "|" + s.colorFlavorEnabled + "|" + blendBand;
                if (verbose || colorKey != _lastColorLogKey)
                {
                    _lastColorLogKey = colorKey;
                    FreeHStudioSuite.Logger.LogInfo("Screen effects: color flavors applied: " + LutLibrary.NameFor(s.colorFlavor1) + " -> " + LutLibrary.NameFor(s.colorFlavor2) + " blend " + s.colorFlavorBlend.ToString("F2") + ", effect enabled " + ace.enabled + ", lut1 " + (lut1 == null ? "(null)" : lut1.name) + ", lut2 " + (lut2 == null ? "(null)" : lut2.name));
                }
            });

            SafeApply("shadow and outline settings", delegate
            {
                int level = QualitySettings.GetQualityLevel();
                int wanted = level / 2 * 2 + (s.enableShadow ? 0 : 1);
                if (wanted != level && wanted >= 0 && wanted < QualitySettings.names.Length)
                    QualitySettings.SetQualityLevel(wanted, true);

                Color ambient = s.ambientShadow.ToColor();
                ambient.a = 1f - s.ambientShadowG;
                Shader.SetGlobalColor(ChaShader._ambientshadowG, ambient);
                Shader.SetGlobalColor(ChaShader._LineColorG, new Color(0.5f, 0.5f, 0.5f, 1f - s.lineColorG));
                Shader.SetGlobalFloat(ChaShader._linewidthG, s.lineWidthG);
                Texture2D ramp = GetRamp(s.rampG);
                if (ramp != null) Shader.SetGlobalTexture(ChaShader._RampG, ramp);
            });

            ApplyCustomLensFilter(s);
            ApplyCustomSceneFilter(s);
        }

        private void ApplyCustomLensFilter(ScreenEffectsState s)
        {
            LensColorFilterData d = s == null ? null : s.lensColorFilter;
            // Opacity zero is completely transparent: deactivate the effect and stop its work.
            if (d == null || !d.enabled || d.strength <= 0.0001f || _camera == null)
            {
                DeactivateCustomLensFilter();
                return;
            }
            try
            {
                if (_customLensFilter == null)
                {
                    AmplifyColorEffect f = _camera.gameObject.AddComponent<AmplifyColorEffect>();
                    if (f == null)
                    {
                        FreeHStudioSuite.Logger.LogWarning("Screen effects: could not add custom lens AmplifyColorEffect; custom filter skipped.");
                        return;
                    }
                    f.enabled = false;
                    f.UseVolumes = false;
                    f.UseDepthMask = false;
                    f.MaskTexture = null;
                    f.Tonemapper = AmplifyColor.Tonemapping.Disabled;
                    f.Exposure = 1f;
                    f.ApplyDithering = false;
                    f.BlendAmount = 0f;
                    f.LutBlendTexture = null;
                    _customLensFilter = f;
                    FreeHStudioSuite.Logger.LogInfo("Screen effects: added independent custom lens filter (second AmplifyColorEffect on H camera).");
                }
                string key = d.tint.r.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," + d.tint.g.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," + d.tint.b.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                if (_customLensLut == null || key != _customLensLutKey)
                {
                    Texture2D old = _customLensLut;
                    _customLensLut = BuildCustomLensLut(d);
                    // Null LutTexture = Amplify's neutral default LUT; the constant tint goes in
                    // LutBlendTexture and Amplify's own BlendAmount cross-fades neutral -> tint.
                    _customLensLutKey = key;
                    if (old != null) UnityEngine.Object.Destroy(old);
                    FreeHStudioSuite.Logger.LogInfo("Screen effects: custom lens solid-color LUT rebuilt: tint=(" + d.tint.r.ToString("F3") + "," + d.tint.g.ToString("F3") + "," + d.tint.b.ToString("F3") + ")");
                }
                // Let Amplify blend the neutral image with the solid LUT. Unlike baking opacity
                // into the LUT grid this gives a clean linear cross-fade at every intermediate value.
                _customLensFilter.LutTexture = null;
                _customLensFilter.LutBlendTexture = _customLensLut;
                _customLensFilter.BlendAmount = Mathf.Clamp01(d.strength);
                _customLensFilter.enabled = true;
                if (!_customLensActive)
                {
                    _customLensActive = true;
                    FreeHStudioSuite.Logger.LogInfo("Screen effects: custom lens filter active (opacity=" + d.strength.ToString("F3") + ").");
                }
            }
            catch (Exception ex)
            {
                DeactivateCustomLensFilter();
                FreeHStudioSuite.Logger.LogWarning("Screen effects: custom lens color filter failed: " + ex.Message);
            }
        }

        private void DeactivateCustomLensFilter()
        {
            bool wasActive = _customLensActive;
            _customLensActive = false;
            if (_customLensFilter != null)
            {
                _customLensFilter.enabled = false;
                _customLensFilter.BlendAmount = 0f;
                _customLensFilter.LutTexture = null;
                _customLensFilter.LutBlendTexture = null;
            }
            if (wasActive) FreeHStudioSuite.Logger.LogInfo("Screen effects: custom lens filter deactivated (disabled or opacity=0).");
        }

        private static Texture2D BuildCustomLensLut(LensColorFilterData d)
        {
            return BuildSolidColorLut(d.tint, "FHSuiteCustomLensLut");
        }

        private static Texture2D BuildCustomSceneLut(SceneColorFilterData d)
        {
            return BuildSolidColorLut(d.tint, "FHSuiteCustomSceneLut");
        }

        private static Texture2D BuildSolidColorLut(ColorValue tintValue, string name)
        {
            // Amplify Color's 2D-packed LUT layout (same as AmplifyColorBase.CreateDefaultLut):
            // 32 slices of blue, each 32 rows of green x 32 columns of red.
            Texture2D tex = new Texture2D(1024, 32, TextureFormat.RGB24, false, true);
            tex.name = name;
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            Color32[] px = new Color32[1024 * 32];
            Color32 solid = new Color32((byte)Mathf.RoundToInt(Mathf.Clamp01(tintValue.r) * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01(tintValue.g) * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01(tintValue.b) * 255f), 255);
            for (int i = 0; i < px.Length; i++) px[i] = solid;
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private void DestroyCustomLensFilter()
        {
            DeactivateCustomLensFilter();
            if (_customLensFilter != null)
            {
                _customLensFilter.enabled = false;
                UnityEngine.Object.Destroy(_customLensFilter);
                _customLensFilter = null;
            }
            if (_customLensLut != null)
            {
                UnityEngine.Object.Destroy(_customLensLut);
                _customLensLut = null;
            }
            _customLensLutKey = "";
        }

        private void ApplyCustomSceneFilter(ScreenEffectsState s)
        {
            SceneColorFilterData d = s == null ? null : s.sceneColorFilter;
            // Opacity zero is completely transparent: stop both Amplify grading and the mask camera.
            if (d == null || !d.enabled || d.strength <= 0.0001f || _camera == null)
            {
                DeactivateCustomSceneFilter();
                return;
            }
            try
            {
                if (_customSceneFilter == null)
                {
                    AmplifyColorEffect f = _camera.gameObject.AddComponent<AmplifyColorEffect>();
                    if (f == null)
                    {
                        FreeHStudioSuite.Logger.LogWarning("Screen effects: could not add custom scene AmplifyColorEffect; custom scene filter skipped.");
                        return;
                    }
                    f.enabled = false;
                    f.UseVolumes = false;
                    f.UseDepthMask = false;
                    f.MaskTexture = null;
                    f.Tonemapper = AmplifyColor.Tonemapping.Disabled;
                    f.Exposure = 1f;
                    f.ApplyDithering = false;
                    f.BlendAmount = 0f;
                    f.LutBlendTexture = null;
                    _customSceneFilter = f;
                    FreeHStudioSuite.Logger.LogInfo("Screen effects: added independent custom scene filter (masked AmplifyColorEffect on H camera).");
                }
                if (_sceneFilterMask == null)
                {
                    int lightMask = 0;
                    try { if (_proc != null && _proc.lightCamera != null) lightMask = _proc.lightCamera.cullingMask; }
                    catch { }
                    // Only the dedicated character layer. The real ChaControl hierarchy also
                    // contains renderers on Map/Default/Metaball layers; unioning those would
                    // render the scene into the mask and invert the mask polarity.
                    int charaMask = LayerMask.GetMask("Chara");
                    if (charaMask == 0) charaMask = lightMask;
                    if (charaMask == 0) charaMask = 0x400;
                    FreeHStudioSuite.Logger.LogInfo("Screen effects: scene mask layer choose=0x" + charaMask.ToString("X") + " (H lightCameraMask=0x" + lightMask.ToString("X") + "); using CPU silhouette threshold from normal character render.");
                    GameObject maskGo = new GameObject("FreeHStudioSuite_SceneFilterMask");
                    maskGo.transform.SetParent(_camera.transform, false);
                    SceneFilterMaskRenderer renderer = maskGo.AddComponent<SceneFilterMaskRenderer>();
                    renderer.Initialize(_camera, charaMask);
                    _sceneFilterMask = renderer;
                }
                if (_customSceneFilter.MaskTexture != _sceneFilterMask.MaskTexture)
                    _customSceneFilter.MaskTexture = _sceneFilterMask.MaskTexture;
                string key = d.tint.r.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," + d.tint.g.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," + d.tint.b.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                if (_customSceneLut == null || key != _customSceneLutKey)
                {
                    Texture2D old = _customSceneLut;
                    _customSceneLut = BuildCustomSceneLut(d);
                    _customSceneLutKey = key;
                    if (old != null) UnityEngine.Object.Destroy(old);
                    FreeHStudioSuite.Logger.LogInfo("Screen effects: custom scene solid-color LUT rebuilt (character-masked): tint=(" + d.tint.r.ToString("F3") + "," + d.tint.g.ToString("F3") + "," + d.tint.b.ToString("F3") + ")");
                }
                _customSceneFilter.LutTexture = null;
                _customSceneFilter.LutBlendTexture = _customSceneLut;
                _customSceneFilter.BlendAmount = Mathf.Clamp01(d.strength);
                _sceneFilterMask.SetActive(true);
                _customSceneFilter.enabled = true;
                if (!_customSceneActive)
                {
                    _customSceneActive = true;
                    FreeHStudioSuite.Logger.LogInfo("Screen effects: custom scene filter active (opacity=" + d.strength.ToString("F3") + ").");
                }
            }
            catch (Exception ex)
            {
                DeactivateCustomSceneFilter();
                FreeHStudioSuite.Logger.LogWarning("Screen effects: custom scene color filter failed: " + ex.Message);
            }
        }

        private void DeactivateCustomSceneFilter()
        {
            bool wasActive = _customSceneActive;
            _customSceneActive = false;
            if (_customSceneFilter != null)
            {
                _customSceneFilter.enabled = false;
                _customSceneFilter.BlendAmount = 0f;
                _customSceneFilter.MaskTexture = null;
                _customSceneFilter.LutTexture = null;
                _customSceneFilter.LutBlendTexture = null;
            }
            if (_sceneFilterMask != null) _sceneFilterMask.SetActive(false);
            if (wasActive) FreeHStudioSuite.Logger.LogInfo("Screen effects: custom scene filter deactivated (disabled or opacity=0); mask camera stopped.");
        }

        private void DestroyCustomSceneFilter()
        {
            DeactivateCustomSceneFilter();
            if (_customSceneFilter != null)
            {
                _customSceneFilter.enabled = false;
                UnityEngine.Object.Destroy(_customSceneFilter);
                _customSceneFilter = null;
            }
            if (_sceneFilterMask != null)
            {
                _sceneFilterMask.SetActive(false);
                UnityEngine.Object.Destroy(_sceneFilterMask.gameObject);
                _sceneFilterMask = null;
            }
            if (_customSceneLut != null)
            {
                UnityEngine.Object.Destroy(_customSceneLut);
                _customSceneLut = null;
            }
            _customSceneLutKey = "";
        }

        /// <summary>
        /// Called after CameraEffectorConfig.Update. The game's config normally turns effect flags back on;
        /// while our override is enabled, reassert the scene's flags after that update.
        /// </summary>
        public void OnGameConfigUpdate(CameraEffectorConfig config)
        {
            if (!_active || !_ready || config == null || !ReferenceEquals(config, _config) || _effector == null) return;
            if (config.useDOF) { config.useDOF = false; _effector.useDOF = _working.enableDepth; }
            if (config.useFog) { config.useFog = false; _effector.useFog = _working.enableFog; }
            if (config.useBloom) { config.useBloom = false; _effector.useBloom = _working.enableBloom; }
            if (config.useVignette) { config.useVignette = false; _effector.useVignette = _working.enableVignette; }
            if (config.useAmplifyOcclus) { config.useAmplifyOcclus = false; _effector.useAmplifyOcclus = _working.enableAOE; }
            if (config.useSunShafts) { config.useSunShafts = false; _effector.useSunShafts = _working.enableSunShafts; }
        }
    }
}
