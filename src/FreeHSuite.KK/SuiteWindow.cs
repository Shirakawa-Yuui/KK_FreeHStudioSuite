using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace KK_FreeHStudioSuite
{
    /// <summary>IMGUI host for the modules. It currently shows only the StudioScreenEffects module.</summary>
    internal sealed class SuiteWindow : MonoBehaviour
    {
        private static bool _visible;
        private static Rect _rect = new Rect(80, 60, 680, 820);
        private static Vector2 _scroll;
        private static Vector2 _sceneScroll;
        private static int _tab;
        private static string _presetName = "我的画面效果";
        private static string _sceneFilter = "";
        private static string _status = "";
        private static List<string> _presetFiles = new List<string>();
        private static List<string> _sceneFiles = new List<string>();
        private static bool _listsLoaded;
        private static Font _font;
        private static bool _effectsChanged;
        private static bool _lightsChanged;
        private static bool _timeStateSaved;
        private static float _oldTimeScale;
        private static bool _oldCursorVisible;
        private static CursorLockMode _oldCursorLock;

        public static bool IsVisible { get { return _visible; } }

        public static void Toggle()
        {
            if (!_visible) Open();
            else CloseIfOpen();
        }

        public static void Open()
        {
            ScreenEffectsModule fx = FreeHStudioSuite.ScreenEffects;
            if (fx == null || !fx.IsReady) return;
            if (!_visible)
            {
                _timeStateSaved = true;
                _oldTimeScale = Time.timeScale;
                _oldCursorVisible = Cursor.visible;
                _oldCursorLock = Cursor.lockState;
                Time.timeScale = 0f;
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
                FreeHStudioSuite.Logger.LogInfo("Screen effects panel opened: screen " + Screen.width + "x" + Screen.height + ", focused=" + Application.isFocused + "; H animation paused while adjusting.");
            }
            _visible = true;
            _rect.x = Mathf.Max(5, (Screen.width - _rect.width) * 0.5f);
            _rect.y = Mathf.Max(5, (Screen.height - _rect.height) * 0.5f);
            RefreshLists();
            _status = fx.IsActive ? "画面效果：已启用" : "调整任意参数即可实时预览";
        }

        public static void CloseIfOpen()
        {
            if (!_visible) return;
            _visible = false;
            if (_timeStateSaved)
            {
                Time.timeScale = _oldTimeScale;
                Cursor.visible = _oldCursorVisible;
                Cursor.lockState = _oldCursorLock;
                _timeStateSaved = false;
            }
            FreeHStudioSuite.Logger.LogInfo("Screen effects panel closed; H animation resumed.");
        }

        private void LateUpdate()
        {
            if (!_visible) return;
            // The game changes timeScale/cursor every frame. Keep the preview frozen and the mouse
            // available while the user is adjusting values; CloseIfOpen restores the saved state.
            if (Time.timeScale != 0f) Time.timeScale = 0f;
            if (!Cursor.visible) Cursor.visible = true;
            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
        }

        private void Awake()
        {
            try
            {
                _font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "微软雅黑", "SimHei", "Arial" }, 14);
            }
            catch { _font = null; }
        }

        private void OnGUI()
        {
            ScreenEffectsModule fx = FreeHStudioSuite.ScreenEffects;
            if (!_visible || fx == null || !fx.IsInFreeH) return;
            if (_font != null) GUI.skin.font = _font;

            float w = Mathf.Max(340f, Mathf.Min(680f, Screen.width - 24f));
            float h = Mathf.Max(340f, Mathf.Min(680f, Screen.height - 40f));
            _rect.width = w;
            _rect.height = h;
            _rect.x = Mathf.Clamp(_rect.x, 0f, Mathf.Max(0f, Screen.width - w));
            _rect.y = Mathf.Clamp(_rect.y, 0f, Mathf.Max(0f, Screen.height - h));
            GUI.Window(0x46534853, _rect, DrawWindow, "FreeH Studio Suite  " + FreeHStudioSuite.Version);
            if (_effectsChanged)
            {
                _effectsChanged = false;
                if (!fx.IsActive && fx.IsReady)
                {
                    fx.Enable();
                    if (fx.IsActive) _status = "已自动启用画面效果";
                }
                fx.ApplyWorking();
            }
            if (_lightsChanged)
            {
                _lightsChanged = false;
                StudioLightsModule lights = FreeHStudioSuite.Lights;
                if (lights != null && lights.IsReady)
                {
                    if (!lights.IsActive)
                    {
                        lights.Enable();
                        if (lights.IsActive) _status = "已自动启用灯光";
                    }
                    lights.ApplyWorking();
                }
            }
        }

        private static void DrawWindow(int id)
        {
            ScreenEffectsModule fx = FreeHStudioSuite.ScreenEffects;
            if (fx == null) { GUILayout.Label("模块不可用"); return; }
            GUILayout.Space(2f);
            if (!fx.IsReady)
            {
                GUILayout.Label("正在等待自由 H 相机就绪……");
                return;
            }

            GUILayout.BeginHorizontal();
            bool newActive = GUILayout.Toggle(fx.IsActive, " 启用画面效果", GUILayout.Width(190f));
            if (newActive != fx.IsActive)
            {
                if (newActive) { fx.Enable(); _status = "已启用画面效果"; }
                else { fx.Disable(); _status = "已恢复游戏原始画面效果"; }
            }
            if (GUILayout.Button("恢复 Studio 默认值", GUILayout.Width(180f)))
            {
                fx.ResetWorking();
                if (!fx.IsActive && fx.IsReady) fx.Enable();
                if (FreeHStudioSuite.Lights != null && FreeHStudioSuite.Lights.IsActive) FreeHStudioSuite.Lights.ApplyWorking();
                _status = "画面效果已恢复为 Studio 默认值";
            }
            GUILayout.FlexibleSpace();
            GUILayout.Label(fx.IsActive ? "状态：预览中" : "状态：游戏原值", GUILayout.Width(140f));
            GUILayout.EndHorizontal();
            GUILayout.Label(FreeHStudioSuite.HotkeyLabel + " 显示/隐藏", GUILayout.Width(640f));
            _tab = GUILayout.Toolbar(_tab, new[] { "画面效果", "灯光", "预设与场景" }, GUILayout.Width(430f));
            GUILayout.Space(4f);

            if (_tab == 0)
            {
                GUI.changed = false;
                _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));
                DrawEffects(fx.Working);
                GUILayout.EndScrollView();
                _effectsChanged = GUI.changed;
                _lightsChanged = _sceneFilterEdited;
                _sceneFilterEdited = false;
                GUI.changed = false;
            }
            else if (_tab == 1)
            {
                GUI.changed = false;
                _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));
                DrawLights(FreeHStudioSuite.Lights);
                GUILayout.EndScrollView();
                _lightsChanged = GUI.changed;
                _effectsChanged = false;
                _sceneFilterEdited = false;
                GUI.changed = false;
            }
            else
            {
                _effectsChanged = false;
                _lightsChanged = false;
                _sceneFilterEdited = false;
                DrawPresets(fx);
            }

            GUILayout.Space(3f);
            GUILayout.Label("状态：" + (_status ?? ""), GUILayout.Width(660f));
            if (GUILayout.Button("关闭窗口", GUILayout.Width(160f))) CloseIfOpen();
            GUI.DragWindow(new Rect(0f, 0f, 10000f, 24f));
        }

        private static int CycleFlavor(string label, int id)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(110f));
            if (GUILayout.Button("<", GUILayout.Width(32f))) id = LutLibrary.Next(id, -1);
            GUILayout.Label(LutLibrary.NameFor(id), GUILayout.Width(250f));
            if (GUILayout.Button(">", GUILayout.Width(32f))) id = LutLibrary.Next(id, 1);
            GUILayout.EndHorizontal();
            return id;
        }

        private static void ColorRow(string label, ColorValue c)
        {
            if (c == null) return;
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(118f));
            GUILayout.Label("R", GUILayout.Width(14f));
            c.r = GUILayout.HorizontalSlider(c.r * 255f, 0f, 255f, GUILayout.Width(82f)) / 255f;
            GUILayout.Label(((int)Mathf.Round(c.r * 255f)).ToString(), GUILayout.Width(28f));
            GUILayout.Label("G", GUILayout.Width(14f));
            c.g = GUILayout.HorizontalSlider(c.g * 255f, 0f, 255f, GUILayout.Width(82f)) / 255f;
            GUILayout.Label(((int)Mathf.Round(c.g * 255f)).ToString(), GUILayout.Width(28f));
            GUILayout.Label("B", GUILayout.Width(14f));
            c.b = GUILayout.HorizontalSlider(c.b * 255f, 0f, 255f, GUILayout.Width(82f)) / 255f;
            GUILayout.Label(((int)Mathf.Round(c.b * 255f)).ToString(), GUILayout.Width(28f));
            GUILayout.EndHorizontal();
        }

        private static float SliderRow(string label, float value, float min, float max, string format)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(155f));
            value = GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(300f));
            GUILayout.Label(value.ToString(format), GUILayout.Width(100f));
            GUILayout.EndHorizontal();
            return value;
        }

        private static void Section(string title)
        {
            GUILayout.Space(5f);
            GUILayout.BeginVertical("box");
            GUILayout.Label(title);
        }

        private static void EndSection()
        {
            GUILayout.EndVertical();
        }

        private static void DrawEffects(ScreenEffectsState s)
        {
            Section("颜色调整");
            s.colorFlavorEnabled = GUILayout.Toggle(s.colorFlavorEnabled, " 启用颜色调整");
            int oldFlavor1 = s.colorFlavor1;
            s.colorFlavor1 = CycleFlavor("色味", s.colorFlavor1);
            if (oldFlavor1 != s.colorFlavor1 && s.colorFlavorBlend > 0.95f) s.colorFlavorBlend = 0f;
            int oldFlavor2 = s.colorFlavor2;
            s.colorFlavor2 = CycleFlavor("色味2", s.colorFlavor2);
            if (oldFlavor2 != s.colorFlavor2 && s.colorFlavorBlend < 0.05f) s.colorFlavorBlend = 1f;
            s.colorFlavorBlend = SliderRow("画面色味调整", s.colorFlavorBlend, 0f, 1f, "F3");
            EndSection();

            Section("环境遮挡（AO）");
            s.enableAOE = GUILayout.Toggle(s.enableAOE, " 启用");
            ColorRow("颜色", s.aoeColor);
            s.aoeRadius = SliderRow("范围", s.aoeRadius, 0f, 2f, "F3");
            EndSection();

            Section("光晕（Bloom）");
            s.enableBloom = GUILayout.Toggle(s.enableBloom, " 启用");
            s.bloomIntensity = SliderRow("强度", s.bloomIntensity, 0f, 5f, "F3");
            s.bloomThreshold = SliderRow("阈值", s.bloomThreshold, 0.5f, 1f, "F3");
            s.bloomBlur = SliderRow("光模糊", s.bloomBlur, 0f, 20f, "F3");
            EndSection();

            Section("景深");
            s.enableDepth = GUILayout.Toggle(s.enableDepth, " 启用");
            s.depthFocalSize = SliderRow("焦点幅度（focal size）", s.depthFocalSize, 0.01f, 5f, "F3");
            s.depthAperture = SliderRow("光圈（aperture）", s.depthAperture, 0.01f, 2f, "F3");
            EndSection();

            Section("晕影");
            s.enableVignette = GUILayout.Toggle(s.enableVignette, " 启用");
            EndSection();

            Section("雾化");
            s.enableFog = GUILayout.Toggle(s.enableFog, " 启用");
            ColorRow("颜色", s.fogColor);
            s.fogHeight = SliderRow("高度", s.fogHeight, 0f, 30f, "F2");
            s.fogStartDistance = SliderRow("开始距离", s.fogStartDistance, 0f, 200f, "F2");
            EndSection();

            Section("阳光（Sun Shafts）");
            s.enableSunShafts = GUILayout.Toggle(s.enableSunShafts, " 启用");
            ColorRow("颜色（阈值色）", s.sunThresholdColor);
            ColorRow("光色", s.sunColor);
            GUILayout.Label("光源：" + (s.sunCaster < 0 ? "无" : "场景对象 #" + s.sunCaster), GUILayout.Width(620f));
            EndSection();

            Section("自我阴影");
            s.enableShadow = GUILayout.Toggle(s.enableShadow, " 自我阴影");
            EndSection();

            Section("其他（阴影表现、轮廓与阴影色）");
            GUILayout.BeginHorizontal();
            GUILayout.Label("阴影表现（ramp ID）", GUILayout.Width(180f));
            string rampText = GUILayout.TextField(s.rampG.ToString(), GUILayout.Width(80f));
            int parsedRamp;
            if (int.TryParse(rampText, out parsedRamp)) s.rampG = Mathf.Max(0, parsedRamp);
            GUILayout.EndHorizontal();
            s.ambientShadowG = SliderRow("阴影密度", s.ambientShadowG, 0f, 1f, "F3");
            s.lineColorG = SliderRow("轮廓密度", s.lineColorG, 0f, 1f, "F3");
            s.lineWidthG = SliderRow("轮廓宽度", s.lineWidthG, 0f, 2f, "F3");
            ColorRow("全体阴影颜色", s.ambientShadow);
            EndSection();

            Section("自定义镜头颜色滤镜（额外叠加）");
            if (s.lensColorFilter == null) s.lensColorFilter = new LensColorFilterData();
            LensColorFilterData lf = s.lensColorFilter;
            lf.enabled = GUILayout.Toggle(lf.enabled, " 启用自定义镜头颜色滤镜");
            if (lf.tint == null) lf.tint = new ColorValue(1f, 1f, 1f, 1f);
            ColorRow("滤镜颜色", lf.tint);
            lf.strength = SliderRow("滤镜不透明度（0–1）", lf.strength, 0f, 1f, "F3");
            lf.saturation = SliderRow("饱和度（0–2）", lf.saturation, 0f, 2f, "F2");
            lf.contrast = SliderRow("对比度（0.5–2）", lf.contrast, 0.5f, 2f, "F2");
            lf.brightness = SliderRow("亮度（0.5–2）", lf.brightness, 0.5f, 2f, "F2");
            GUILayout.Label("Studio 的色味与色味2之后叠加一层单色滤镜；不透明度 100% 时画面被所选颜色完全覆盖。", GUILayout.Width(640f));
            EndSection();

            Section("自定义场景颜色滤镜");
            if (s.sceneColorFilter == null) s.sceneColorFilter = new SceneColorFilterData();
            DrawSceneColorFilter(s.sceneColorFilter);
            EndSection();
        }

        private static bool _sceneFilterEdited;

        private static void DrawSceneColorFilter(SceneColorFilterData f)
        {
            if (f == null) return;
            bool oldEnabled = f.enabled;
            ColorValue oldTint = f.tint == null ? null : f.tint.Clone();
            float oldStrength = f.strength, oldSaturation = f.saturation, oldContrast = f.contrast, oldBrightness = f.brightness;
            f.enabled = GUILayout.Toggle(f.enabled, " 启用自定义场景颜色滤镜");
            if (f.tint == null) f.tint = new ColorValue(1f, 1f, 1f, 1f);
            ColorRow("滤镜颜色", f.tint);
            f.strength = SliderRow("滤镜不透明度（0–1）", f.strength, 0f, 1f, "F3");
            f.saturation = SliderRow("饱和度（0–2）", f.saturation, 0f, 2f, "F2");
            f.contrast = SliderRow("对比度（0.5–2）", f.contrast, 0.5f, 2f, "F2");
            f.brightness = SliderRow("亮度（0.5–2）", f.brightness, 0.5f, 2f, "F2");
            GUILayout.Label("在 Studio 的色味与色味2之后叠加一层场景单色滤镜，角色不受影响；不透明度 100% 时场景被所选颜色完全覆盖。", GUILayout.Width(640f));
            bool tintChanged = oldTint == null || f.tint.r != oldTint.r || f.tint.g != oldTint.g || f.tint.b != oldTint.b;
            if (f.enabled != oldEnabled || tintChanged || f.strength != oldStrength || f.saturation != oldSaturation || f.contrast != oldContrast || f.brightness != oldBrightness)
                _sceneFilterEdited = true;
        }

        private static void DrawLights(StudioLightsModule lights)
        {
            if (lights == null) return;
            if (!lights.IsReady)
            {
                GUILayout.Label("正在等待 H 的灯光对象就绪……");
                return;
            }
            StudioLightsState s = lights.Working;
            GUILayout.BeginHorizontal();
            bool newActive = GUILayout.Toggle(lights.IsActive, " 启用灯光接管", GUILayout.Width(200f));
            if (newActive != lights.IsActive)
            {
                if (newActive) { lights.Enable(); _status = "已启用灯光接管"; }
                else { lights.Disable(); _status = "已恢复游戏原始灯光"; }
            }
            if (GUILayout.Button("恢复默认灯光", GUILayout.Width(185f)))
            {
                lights.ResetWorking();
                if (!lights.IsActive && lights.IsReady) lights.Enable();
                _status = "灯光参数已恢复 Studio 默认值";
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("使用自由 H 的原生光照。", GUILayout.Width(640f));
            s.takeoverHLights = GUILayout.Toggle(s.takeoverHLights, " 使用 Studio 场景灯光。");

            Section("角色灯光（Studio charaLight）");
            if (s.charaLight == null) s.charaLight = new StudioCharaLightData();
            StudioCharaLightData c = s.charaLight;
            ColorRow("颜色", c.color);
            c.intensity = SliderRow("强度（0.1–2）", c.intensity, 0.1f, 2f, "F3");
            c.rotX = SliderRow("X 轴角度（0–359）", c.rotX, 0f, 359f, "F1");
            c.rotY = SliderRow("Y 轴角度（0–359）", c.rotY, 0f, 359f, "F1");
            c.shadow = GUILayout.Toggle(c.shadow, " 阴影（Soft shadows）");
            EndSection();

            Section("自定义光照");
            DrawCustomFill("自定义场景补光", s.customSceneLight, false);
            GUILayout.Space(5f);
            DrawCustomFill("自定义镜头补光", s.customCameraLight, true);
            EndSection();

            Section("场景 Light 对象（" + (s.lights == null ? 0 : s.lights.Count) + " 个）");
            if (s.lights == null || s.lights.Count == 0)
            {
                GUILayout.Label("未读取到独立的场景 Light 对象。");
            }
            else
            {
                for (int i = 0; i < s.lights.Count; i++)
                {
                    StudioLightObjectData l = s.lights[i];
                    if (l == null) continue;
                    GUILayout.Space(6f);
                    GUILayout.Label("[" + (i + 1) + "] " + (string.IsNullOrEmpty(l.name) ? ("Light #" + l.no) : l.name) + "   (#" + l.no + ")");
                    l.enable = GUILayout.Toggle(l.enable, " 启用该 Light");
                    ColorRow("颜色", l.color);
                    l.intensity = SliderRow("强度", l.intensity, 0f, 5f, "F3");
                    l.range = SliderRow("范围", l.range, 0f, 50f, "F2");
                    l.spotAngle = SliderRow("聚光角度", l.spotAngle, 1f, 179f, "F1");
                    l.shadow = GUILayout.Toggle(l.shadow, " 阴影");
                    l.posX = SliderRow("位置 X", l.posX, -20f, 20f, "F3");
                    l.posY = SliderRow("位置 Y", l.posY, -20f, 20f, "F3");
                    l.posZ = SliderRow("位置 Z", l.posZ, -20f, 20f, "F3");
                    l.rotX = SliderRow("旋转 X", l.rotX, -180f, 180f, "F1");
                    l.rotY = SliderRow("旋转 Y", l.rotY, -180f, 180f, "F1");
                    l.rotZ = SliderRow("旋转 Z", l.rotZ, -180f, 180f, "F1");
                }
            }
            EndSection();
        }

        private static void DrawCustomFill(string label, StudioCustomFillLightData f, bool cameraRelative)
        {
            if (f == null) return;
            f.enabled = GUILayout.Toggle(f.enabled, " 启用 " + label);
            if (f.color == null) f.color = new ColorValue(1f, 1f, 1f, 1f);
            ColorRow("颜色", f.color);
            f.intensity = SliderRow("强度（0–5，叠加）", f.intensity, 0f, 5f, "F3");
            if (cameraRelative)
            {
                f.rotX = SliderRow("相对镜头 X 轴角度（0–359）", f.rotX, 0f, 359f, "F1");
                f.rotY = SliderRow("相对镜头 Y 轴角度（0–359）", f.rotY, 0f, 359f, "F1");
            }
            else
            {
                f.rotX = SliderRow("世界 X 轴角度（0–359）", f.rotX, 0f, 359f, "F1");
                f.rotY = SliderRow("世界 Y 轴角度（0–359）", f.rotY, 0f, 359f, "F1");
            }
            f.shadow = GUILayout.Toggle(f.shadow, " 阴影（Soft shadows）");
        }

        private static void RefreshLists()
        {
            _presetFiles = PresetStore.ListPresetFiles();
            _sceneFiles = PresetStore.ListStudioSceneFiles();
            _listsLoaded = true;
        }

        private static void DrawPresets(ScreenEffectsModule fx)
        {
            if (!_listsLoaded) RefreshLists();
            GUILayout.Label("预设文件夹：" + PresetStore.PresetDirectory, GUILayout.Width(660f));
            GUILayout.BeginHorizontal();
            GUILayout.Label("预设名", GUILayout.Width(60f));
            _presetName = GUILayout.TextField(_presetName, GUILayout.Width(300f));
            if (GUILayout.Button("保存当前设置", GUILayout.Width(220f)))
            {
                try
                {
                    ScreenEffectsPreset p = PresetStore.Save(_presetName, fx.Working, FreeHStudioSuite.Lights.Working);
                    _status = "已保存预设：" + p.name;
                    RefreshLists();
                }
                catch (Exception ex)
                {
                    _status = "保存失败：" + ex.Message;
                    FreeHStudioSuite.Logger.LogWarning("Screen effects preset save failed: " + ex);
                }
            }
            GUILayout.EndHorizontal();
            if (GUILayout.Button("刷新文件列表", GUILayout.Width(150f))) { RefreshLists(); _status = "已刷新预设和场景列表"; }

            GUILayout.Space(4f);
            GUILayout.Label("导入 / 导出单个 JSON 预设");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("导出到 Exports 文件夹", GUILayout.Width(180f)))
            {
                try
                {
                    string exported = PresetStore.ExportToFile(_presetName, fx.Working, FreeHStudioSuite.Lights.Working);
                    _status = "已导出预设：" + exported;
                }
                catch (Exception ex) { _status = "导出失败：" + ex.Message; }
            }
            if (GUILayout.Button("复制当前预设 JSON", GUILayout.Width(160f)))
            {
                try
                {
                    GUIUtility.systemCopyBuffer = PresetStore.BuildExportJson(_presetName, fx.Working, FreeHStudioSuite.Lights.Working);
                    _status = "当前画面效果与灯光的预设 JSON 已复制到剪贴板";
                }
                catch (Exception ex) { _status = "复制失败：" + ex.Message; }
            }
            if (GUILayout.Button("从剪贴板导入", GUILayout.Width(135f)))
            {
                try
                {
                    string importedName;
                    PresetStore.ImportText(GUIUtility.systemCopyBuffer, out importedName);
                    _presetName = importedName;
                    RefreshLists();
                    _status = "已从剪贴板导入预设：" + importedName;
                }
                catch (Exception ex) { _status = "剪贴板导入失败：" + ex.Message; }
            }
            if (GUILayout.Button("导入 Imports 文件夹", GUILayout.Width(170f)))
            {
                int imported, failed; string firstError;
                PresetStore.ImportInbox(out imported, out failed, out firstError);
                RefreshLists();
                _status = "导入完成：" + imported + " 个成功" + (failed > 0 ? "，" + failed + " 个失败（" + firstError + "）" : "");
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("导出 → " + PresetStore.ExportDirectory, GUILayout.Width(660f));
            GUILayout.Label("导入：把分享的 .json 放入 " + PresetStore.ImportDirectory + " 后点“导入 Imports 文件夹”；成功后文件会移到 Imported 子目录。也可以直接复制 JSON 文本后用“从剪贴板导入”。", GUILayout.Width(660f));

            GUILayout.Space(4f);
            GUILayout.Label("已保存的画面效果预设（JSON）");
            if (_presetFiles.Count == 0) GUILayout.Label("（还没有预设）");
            for (int i = 0; i < _presetFiles.Count; i++)
            {
                string path = _presetFiles[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label(Path.GetFileNameWithoutExtension(path), GUILayout.Width(300f));
                if (GUILayout.Button("加载并启用", GUILayout.Width(110f)))
                {
                    try
                    {
                        ScreenEffectsPreset p = PresetStore.Load(path);
                        fx.LoadWorking(p.screenEffects, true);
                        if (p.studioLights != null && FreeHStudioSuite.Lights != null)
                            FreeHStudioSuite.Lights.LoadWorking(p.studioLights, true);
                        else if (FreeHStudioSuite.Lights != null)
                        {
                            if (FreeHStudioSuite.Lights.IsActive) FreeHStudioSuite.Lights.ApplyWorking();
                            else if (p.screenEffects.sceneColorFilter != null && p.screenEffects.sceneColorFilter.enabled && FreeHStudioSuite.Lights.IsReady)
                                FreeHStudioSuite.Lights.Enable();
                        }
                        _presetName = p.name;
                        _status = "已加载并启用：" + p.name + (p.studioLights == null ? "（未包含灯光设置）" : "");
                    }
                    catch (Exception ex)
                    {
                        _status = "加载失败：" + ex.Message;
                        FreeHStudioSuite.Logger.LogWarning("Screen effects preset load failed: " + ex);
                    }
                }
                if (GUILayout.Button("导出", GUILayout.Width(55f)))
                {
                    try
                    {
                        ScreenEffectsPreset p = PresetStore.Load(path);
                        string exported = PresetStore.ExportToFile(p.name, p.screenEffects, p.studioLights);
                        _status = "已导出预设：" + exported;
                    }
                    catch (Exception ex) { _status = "导出失败：" + ex.Message; }
                }
                if (GUILayout.Button("删除", GUILayout.Width(55f)))
                {
                    try
                    {
                        File.Delete(path);
                        _status = "已删除预设：" + Path.GetFileNameWithoutExtension(path);
                        RefreshLists();
                        break;
                    }
                    catch (Exception ex) { _status = "删除失败：" + ex.Message; }
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(8f);
            GUILayout.Label("从 Studio 场景读取。");
            GUILayout.BeginHorizontal();
            GUILayout.Label("筛选：", GUILayout.Width(50f));
            _sceneFilter = GUILayout.TextField(_sceneFilter ?? "", GUILayout.Width(280f));
            if (GUILayout.Button("刷新场景列表", GUILayout.Width(140f))) RefreshLists();
            GUILayout.EndHorizontal();
            GUILayout.Label("场景目录：" + PresetStore.StudioSceneDirectory, GUILayout.Width(660f));
            _sceneScroll = GUILayout.BeginScrollView(_sceneScroll, GUILayout.Height(245f));
            int shown = 0;
            for (int i = 0; i < _sceneFiles.Count; i++)
            {
                string path = _sceneFiles[i];
                string name = Path.GetFileNameWithoutExtension(path);
                if (!string.IsNullOrEmpty(_sceneFilter) && name.IndexOf(_sceneFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label(name, GUILayout.Width(330f));
                if (GUILayout.Button("读取场景", GUILayout.Width(170f)))
                {
                    try
                    {
                        StudioSceneImport imported = PresetStore.ImportStudioScene(path);
                        fx.LoadWorking(imported.effects, true);
                        if (FreeHStudioSuite.Lights != null) FreeHStudioSuite.Lights.LoadWorking(imported.lights, true);
                        _presetName = name;
                        _status = "已读取并启用场景画面效果与灯光：" + name;
                    }
                    catch (Exception ex)
                    {
                        _status = "读取场景失败：" + ex.Message;
                        FreeHStudioSuite.Logger.LogWarning("Screen effects scene import failed for " + path + ": " + ex);
                    }
                }
                GUILayout.EndHorizontal();
                shown++;
            }
            if (shown == 0) GUILayout.Label("（目录中没有匹配的 .png 场景）");
            GUILayout.EndScrollView();
        }
    }
}
