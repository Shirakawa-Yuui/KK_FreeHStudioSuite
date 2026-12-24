using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using BepInEx;
using ExtensibleSaveFormat;
using HarmonyLib;
using Studio;
using UnityEngine;

namespace KK_FreeHStudioSuite
{
    internal static class PresetStore
    {
        public const int CurrentSchemaVersion = 9;

        public static string SuiteDirectory
        {
            get { return Path.Combine(Path.Combine(Paths.GameRootPath, "UserData"), "FreeHStudioSuite"); }
        }
        public static string PresetDirectory
        {
            get { return Path.Combine(Path.Combine(SuiteDirectory, "Presets"), "screen-effects"); }
        }
        public static string StudioSceneDirectory
        {
            get { return Path.Combine(Path.Combine(Path.Combine(Paths.GameRootPath, "UserData"), "studio"), "scene"); }
        }
        public static string ExportDirectory
        {
            get { return Path.Combine(SuiteDirectory, "Exports"); }
        }
        public static string ImportDirectory
        {
            get { return Path.Combine(SuiteDirectory, "Imports"); }
        }
        private static string ImportedDirectory
        {
            get { return Path.Combine(ImportDirectory, "Imported"); }
        }

        public static void EnsureDirectories()
        {
            Directory.CreateDirectory(PresetDirectory);
            Directory.CreateDirectory(ExportDirectory);
            Directory.CreateDirectory(ImportDirectory);
        }

        private static string SafeStem(string name)
        {
            if (string.IsNullOrEmpty(name)) name = "preset";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim().TrimEnd('.');
            if (name.Length == 0) name = "preset";
            if (name.Length > 80) name = name.Substring(0, 80);
            return name;
        }

        public static string FileForName(string name)
        {
            return Path.Combine(PresetDirectory, SafeStem(name) + ".json");
        }

        private static ScreenEffectsPreset CreatePreset(string name, ScreenEffectsState state, StudioLightsState lights)
        {
            if (string.IsNullOrEmpty(name) || name.Trim().Length == 0) name = "preset";
            ScreenEffectsPreset preset = new ScreenEffectsPreset();
            preset.name = name.Trim();
            preset.createdUtc = DateTime.UtcNow.ToString("o");
            preset.schemaVersion = CurrentSchemaVersion;
            preset.screenEffects = state == null ? ScreenEffectsState.CreateDefault() : state.Clone();
            preset.screenEffects.Sanitize();
            preset.studioLights = lights == null ? null : lights.Clone();
            if (preset.studioLights != null) preset.studioLights.Sanitize();
            return preset;
        }

        private static void WritePreset(string path, ScreenEffectsPreset preset)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonCodec.ToJson(preset, true), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        public static ScreenEffectsPreset Save(string name, ScreenEffectsState state, StudioLightsState lights)
        {
            EnsureDirectories();
            if (string.IsNullOrEmpty(name) || name.Trim().Length == 0) throw new ArgumentException("预设名称不能为空");
            string path = FileForName(name);
            ScreenEffectsPreset preset = CreatePreset(name, state, lights);
            WritePreset(path, preset);
            FreeHStudioSuite.Logger.LogInfo("Screen effects preset saved: " + path);
            return preset;
        }

        public static ScreenEffectsPreset Load(string path)
        {
            if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new Exception("预设文件过大（上限 4 MB）");
            return NormalizePreset(JsonCodec.FromJson<ScreenEffectsPreset>(File.ReadAllText(path)));
        }

        private static ScreenEffectsPreset NormalizePreset(ScreenEffectsPreset preset)
        {
            if (preset == null || preset.schema != "freeh-studio-suite/screen-effects")
                throw new Exception("不是 FreeH Studio Suite 的画面效果预设文件");
            if (preset.schemaVersion > CurrentSchemaVersion)
                throw new Exception("预设由更新版本的 FreeH Studio Suite 创建（schema " + preset.schemaVersion + "）。");
            if (preset.screenEffects == null) preset.screenEffects = ScreenEffectsState.CreateDefault();
            if (preset.studioLights != null)
            {
                preset.studioLights.Sanitize();
                if (preset.studioLights.sceneColorFilter != null)
                {
                    preset.screenEffects.sceneColorFilter = preset.studioLights.sceneColorFilter;
                    preset.studioLights.sceneColorFilter = null;
                }
            }
            preset.screenEffects.Sanitize();
            if (preset.studioLights != null && preset.schemaVersion < 3 && preset.studioLights.anchorValid)
            {
                // Presets saved from an imported Studio scene before v0.3.3 did not have the flag.
                // They should keep using scene lighting instead of H's native map lights.
                preset.studioLights.takeoverHLights = true;
            }
            if (string.IsNullOrEmpty(preset.name)) preset.name = "Imported preset";
            if (string.IsNullOrEmpty(preset.createdUtc)) preset.createdUtc = DateTime.UtcNow.ToString("o");
            return preset;
        }

        /// <summary>Builds the JSON text used for clipboard export.</summary>
        public static string BuildExportJson(string name, ScreenEffectsState state, StudioLightsState lights)
        {
            return JsonCodec.ToJson(CreatePreset(name, state, lights), true);
        }

        /// <summary>Writes the current settings to the Exports folder and returns the written path.</summary>
        public static string ExportToFile(string name, ScreenEffectsState state, StudioLightsState lights)
        {
            EnsureDirectories();
            string stem = SafeStem(string.IsNullOrEmpty(name) || name.Trim().Length == 0 ? "preset" : name.Trim());
            string path = Path.Combine(ExportDirectory, stem + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".json");
            WritePreset(path, CreatePreset(name, state, lights));
            FreeHStudioSuite.Logger.LogInfo("Preset exported: " + path);
            return path;
        }

        /// <summary>Imports a preset from JSON text into the preset library without overwriting an existing preset.</summary>
        public static ScreenEffectsPreset ImportText(string text, out string importedName)
        {
            importedName = null;
            if (string.IsNullOrEmpty(text)) throw new Exception("没有可导入的预设内容");
            if (text.Length > 4 * 1024 * 1024) throw new Exception("预设内容过大（上限 4 MB）");
            ScreenEffectsPreset preset = NormalizePreset(JsonCodec.FromJson<ScreenEffectsPreset>(text));
            EnsureDirectories();
            string baseName = SafeStem(string.IsNullOrEmpty(preset.name) || preset.name.Trim().Length == 0 ? "Imported preset" : preset.name);
            string candidate = baseName;
            int n = 2;
            while (File.Exists(FileForName(candidate)))
                candidate = baseName + " (" + (n++) + ")";
            preset.name = candidate;
            preset.schemaVersion = CurrentSchemaVersion;
            string path = FileForName(candidate);
            WritePreset(path, preset);
            importedName = candidate;
            FreeHStudioSuite.Logger.LogInfo("Preset imported as '" + candidate + "': " + path);
            return preset;
        }

        /// <summary>Imports every .json file placed in the Imports folder and moves processed files to Imported.</summary>
        public static void ImportInbox(out int imported, out int failed, out string firstError)
        {
            imported = 0;
            failed = 0;
            firstError = "";
            EnsureDirectories();
            Directory.CreateDirectory(ImportedDirectory);
            List<string> files = new List<string>(Directory.GetFiles(ImportDirectory, "*.json"));
            files.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                try
                {
                    if (new FileInfo(file).Length > 4 * 1024 * 1024) throw new Exception("文件过大（上限 4 MB）");
                    string importedName;
                    ImportText(File.ReadAllText(file), out importedName);
                    string destination = Path.Combine(ImportedDirectory, Path.GetFileName(file));
                    int suffix = 2;
                    while (File.Exists(destination)) destination = Path.Combine(ImportedDirectory, Path.GetFileNameWithoutExtension(file) + " (" + (suffix++) + ").json");
                    File.Move(file, destination);
                    imported++;
                }
                catch (Exception ex)
                {
                    failed++;
                    if (string.IsNullOrEmpty(firstError)) firstError = Path.GetFileName(file) + ": " + ex.Message;
                    FreeHStudioSuite.Logger.LogWarning("Preset import failed for " + file + ": " + ex.Message);
                }
            }
        }

        public static List<string> ListPresetFiles()
        {
            List<string> result = new List<string>();
            try
            {
                if (Directory.Exists(PresetDirectory)) result.AddRange(Directory.GetFiles(PresetDirectory, "*.json"));
            }
            catch (Exception ex) { FreeHStudioSuite.Logger.LogWarning("Screen effects: could not list presets: " + ex.Message); }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        public static List<string> ListStudioSceneFiles()
        {
            List<string> result = new List<string>();
            try
            {
                if (Directory.Exists(StudioSceneDirectory)) result.AddRange(Directory.GetFiles(StudioSceneDirectory, "*.png"));
            }
            catch (Exception ex) { FreeHStudioSuite.Logger.LogWarning("Screen effects: could not list Studio scenes: " + ex.Message); }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        /// <summary>
        /// Reads only the scene header values used by the screen-effects page. Works without loading the
        /// scene's characters/items/map into the main game.
        /// </summary>
        public static StudioSceneImport ImportStudioScene(string path)
        {
            SceneInfo info = null;
            Exception firstError = null;
            try
            {
                info = new SceneInfo();
            }
            catch (Exception ex)
            {
                firstError = ex;
            }
            if (info == null) info = CreateUninitializedSceneInfo();
            bool loaded;
            FreeHStudioSuite.KeepLightsDuringSceneRead = true;
            try { loaded = info.Load(path); }
            finally { FreeHStudioSuite.KeepLightsDuringSceneRead = false; }
            if (!loaded) throw new Exception("Studio 场景文件读取失败");
            ScreenEffectsState state = ScreenEffectsState.FromStudioSceneInfo(info);
            try
            {
                int secondLut;
                if (TryReadTwoLutSecondSlot(out secondLut))
                {
                    state.colorFlavor2 = secondLut;
                    FreeHStudioSuite.Logger.LogInfo("Screen effects: KK_TwoLut second color flavor id=" + secondLut + " (" + LutLibrary.NameFor(secondLut) + ") read from Studio scene extended data.");
                }
                else
                {
                    // KK_TwoLut's OnSceneLoad sets CurrentLut2LocalSlot = 0 when a scene has no
                    // TwoLutPlugin data. Its setter maps 0 to the first filter in dicFilterLoadInfo
                    // (key 0, Lut_Amount / 早晨), which is also what Studio displays in the second
                    // dropdown after reading such a scene. Match that runtime state instead of
                    // treating "no extended data" as "neutral second LUT".
                    bool twoLutInstalled = File.Exists(Path.Combine(Path.Combine(Path.Combine(Path.Combine(Paths.GameRootPath, "BepInEx"), "plugins"), "KK_Plugins"), "KK_TwoLut.dll"));
                    state.colorFlavor2 = twoLutInstalled ? 0 : LutLibrary.NeutralLut;
                    if (twoLutInstalled)
                        FreeHStudioSuite.Logger.LogInfo("Screen effects: scene has no saved KK_TwoLut slot; Studio's KK_TwoLut runtime falls back to id=0 (" + LutLibrary.NameFor(0) + ").");
                }
            }
            catch (Exception ex)
            {
                state.colorFlavor2 = LutLibrary.NeutralLut;
                FreeHStudioSuite.Logger.LogWarning("Screen effects: could not read KK_TwoLut scene data; second color flavor stays neutral: " + ex.Message);
            }
            state.Sanitize();
            FreeHStudioSuite.Logger.LogInfo("Screen effects imported from Studio scene " + Path.GetFileName(path) + ": " + state.Summary());
            StudioLightsState lights = StudioLightsModule.ExtractFromSceneInfo(info);
            if (firstError != null) FreeHStudioSuite.Logger.LogDebug("Screen effects: Studio singleton was not initialized; read-only SceneInfo fallback was used (" + firstError.Message + ")");
            return new StudioSceneImport { effects = state, lights = lights };
        }

        private static bool TryReadTwoLutSecondSlot(out int slot)
        {
            slot = -1;
            PluginData data = null;
            // KKAPI SceneCustomFunctionController save key used by TwoLutPlugin is "TwoLutPlugin".
            data = ExtendedSave.GetSceneExtendedDataById("TwoLutPlugin");
            if (data == null) data = ExtendedSave.GetSceneExtendedDataById("com.deathweasel.bepinex.twolut");
            if (data == null || data.data == null) return false;
            object slotObj;
            if (!data.data.TryGetValue("slot", out slotObj) || slotObj == null) return false;
            try { slot = Convert.ToInt32(slotObj); } catch { return false; }
            if (slot <= 0) return false;

            object guidObj;
            if (data.data.TryGetValue("guid", out guidObj) && guidObj is string && !string.IsNullOrEmpty((string)guidObj))
            {
                int resolved = ResolveStudioFilterByGuid((string)guidObj, slot);
                if (resolved > 0) slot = resolved;
                else FreeHStudioSuite.Logger.LogWarning("Screen effects: KK_TwoLut guid '" + guidObj + "' slot " + slot + " could not be resolved; trying saved id as raw filter id.");
            }
            Studio.Info info = Studio.Info.Instance;
            if (info != null && info.isLoadList && !info.dicFilterLoadInfo.ContainsKey(slot))
            {
                FreeHStudioSuite.Logger.LogWarning("Screen effects: KK_TwoLut second filter id " + slot + " is not installed in Studio.Info; second color flavor will stay neutral.");
                return false;
            }
            return true;
        }

        /// <summary>
        /// KK_TwoLut saves mod-added filters as a Sideloader GUID + slot. Resolve it to the local
        /// dicFilterLoadInfo id by reflection so this plugin does not need a hard Sideloader reference.
        /// </summary>
        private static int ResolveStudioFilterByGuid(string guid, int modSlot)
        {
            try
            {
                Type resolver = null;
                foreach (System.Reflection.Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    resolver = asm.GetType("Sideloader.AutoResolver.UniversalAutoResolver", false);
                    if (resolver != null) break;
                }
                if (resolver == null) return -1;
                System.Reflection.MethodInfo method = resolver.GetMethod("GetStudioResolveInfos", new[] { typeof(string), typeof(int), typeof(bool) });
                if (method == null) return -1;
                object result = method.Invoke(null, new object[] { guid, modSlot, true });
                System.Collections.IEnumerable e = result as System.Collections.IEnumerable;
                if (e == null) return -1;
                foreach (object info in e)
                {
                    if (info == null) continue;
                    Type t = info.GetType();
                    System.Reflection.FieldInfo f = t.GetField("LocalSlot");
                    if (f != null) return Convert.ToInt32(f.GetValue(info));
                    System.Reflection.PropertyInfo p = t.GetProperty("LocalSlot");
                    if (p != null) return Convert.ToInt32(p.GetValue(info, null));
                }
            }
            catch (Exception ex) { FreeHStudioSuite.Logger.LogWarning("Screen effects: resolving KK_TwoLut Sideloader guid failed: " + ex.Message); }
            return -1;
        }

        private static SceneInfo CreateUninitializedSceneInfo()
        {
            SceneInfo info = (SceneInfo)FormatterServices.GetUninitializedObject(typeof(SceneInfo));
            info.dicObject = new Dictionary<int, ObjectInfo>();
            info.cameraData = new Studio.CameraControl.CameraData[10];
            info.caMap = new ChangeAmount();
            info.charaLight = new CameraLightCtrl.LightInfo();
            info.mapLight = new CameraLightCtrl.MapLightInfo();
            info.bgmCtrl = new BGMCtrl();
            info.envCtrl = new ENVCtrl();
            info.outsideSoundCtrl = new OutsideSoundCtrl();
            Traverse.Create(info).Field("hashIndex").SetValue(new HashSet<int>());
            return info;
        }
    }
}
