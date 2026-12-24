using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace KK_FreeHStudioSuite
{
    [BepInPlugin(GUID, PluginName, Version)]
    public class FreeHStudioSuite : BaseUnityPlugin
    {
        public const string GUID = "com.dsh.freehstudiosuite";
        public const string PluginName = "FreeH Studio Suite";
        public const string PluginNameInternal = "KK_FreeHStudioSuite";
        public const string Version = "1.0.0";

        internal static new ManualLogSource Logger;
        internal static FreeHStudioSuite Instance;
        internal static ConfigEntry<KeyboardShortcut> ToggleUI;
        internal static ScreenEffectsModule ScreenEffects;
        internal static StudioLightsModule Lights;
        internal static bool KeepLightsDuringSceneRead;
        private static bool _disabledInStudio;
        internal static string HotkeyLabel
        {
            get { try { return ToggleUI == null ? "F8" : ToggleUI.Value.ToString(); } catch { return "F8"; } }
        }

        private void Awake()
        {
            Instance = this;
            Logger = base.Logger;
            if (Application.productName == "CharaStudio")
            {
                _disabledInStudio = true;
                Logger.LogInfo("FreeH Studio Suite is a main-game Free H plugin and stays inactive in CharaStudio.");
                return;
            }

            ToggleUI = Config.Bind("General", "Toggle screen-effects UI", new KeyboardShortcut(KeyCode.F8),
                "Open/close the FreeH Studio Suite window while in Free H. Editable in this cfg or the BepInEx Configuration Manager.");
            ScreenEffects = new ScreenEffectsModule();
            Lights = new StudioLightsModule();
            gameObject.AddComponent<SuiteWindow>();
            Harmony.CreateAndPatchAll(typeof(Hooks));
            Logger.LogInfo(PluginName + " " + Version + " loaded. Press " + ToggleUI.Value + " in Free H to open the panel.");
        }

        private void Update()
        {
            if (_disabledInStudio || ScreenEffects == null) return;
            ScreenEffects.Tick();
            if (Lights != null) Lights.Tick();
            if (ScreenEffects.IsInFreeH && ToggleUI.Value.IsDown())
                SuiteWindow.Toggle();
        }

        private static class Hooks
        {
            [HarmonyPostfix, HarmonyPatch(typeof(Manager.Config), nameof(Manager.Config.Start))]
            private static void Config_Start()
            {
                // Build the Studio.Info LUT table during game startup, not when H begins. Loading the
                // filter list takes several seconds; doing it here makes all 17 LUTs usable from the
                // moment the H camera is ready.
                LutLibrary.EnsureInitialized(Instance);
            }

            [HarmonyPostfix, HarmonyPatch(typeof(HSceneProc), nameof(HSceneProc.Start))]
            private static void HSceneProc_Start(HSceneProc __instance)
            {
                if (ScreenEffects != null) ScreenEffects.OnHEnter(__instance);
                if (Lights != null) Lights.OnHEnter(__instance);
            }

            [HarmonyPrefix, HarmonyPatch(typeof(Studio.Studio), nameof(Studio.Studio.IsLightCheck))]
            private static bool Studio_IsLightCheck(ref bool __result)
            {
                if (!KeepLightsDuringSceneRead) return true;
                // Without a Studio.Studio instance (our read-only scene import in the main game),
                // IsLightCheck() returns false and ObjectInfoAssist.LoadChild discards every
                // OILightInfo it reads. Temporarily report "room for lights" so the records survive.
                __result = true;
                return false;
            }

            [HarmonyPrefix, HarmonyPatch(typeof(HSceneProc), "Update")]
            private static bool HSceneProc_Update()
            {
                return !SuiteWindow.IsVisible;
            }

            [HarmonyPrefix, HarmonyPatch(typeof(HSceneProc), "LateUpdate")]
            private static bool HSceneProc_LateUpdate()
            {
                return !SuiteWindow.IsVisible;
            }

            [HarmonyPrefix, HarmonyPatch(typeof(CameraControl_Ver2), "LateUpdate")]
            private static bool CameraControl_LateUpdate()
            {
                return !SuiteWindow.IsVisible;
            }

            [HarmonyPrefix, HarmonyPatch(typeof(HSceneProc), nameof(HSceneProc.OnDestroy))]
            private static void HSceneProc_OnDestroy(HSceneProc __instance)
            {
                if (ScreenEffects != null && ScreenEffects.IsInFreeH)
                {
                    SuiteWindow.CloseIfOpen();
                    if (Lights != null) Lights.OnHExit();
                    ScreenEffects.OnHExit();
                }
            }

            [HarmonyPostfix, HarmonyPatch(typeof(CameraEffectorConfig), "Update")]
            private static void CameraEffectorConfig_Update(CameraEffectorConfig __instance)
            {
                if (ScreenEffects != null) ScreenEffects.OnGameConfigUpdate(__instance);
            }
        }
    }
}
