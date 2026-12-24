using System;
using System.Collections.Generic;
using UnityEngine;

namespace KK_FreeHStudioSuite
{
    /// <summary>
    /// The 17 original Koikatsu LUTs plus every additional LUT currently installed and present in
    /// Studio.Info.dicFilterLoadInfo (Sideloader / zipmod / plugin-added filters).
    /// </summary>
    internal static class LutLibrary
    {
        public const int NeutralLut = -1;
        public const int NativeCount = 17;

        // Chinese display names for the original 17, in Studio's original order.
        private static readonly string[] ChineseNames =
        {
            "早晨", "黄昏", "夜晚", "演唱会舞台", "朝气", "怀旧", "复古", "平色", "力色",
            "漫画", "单色", "深棕色", "反单色", "反色", "突出红色", "突出蓝色", "突出绿色"
        };

        private static readonly Dictionary<int, Texture> Textures = new Dictionary<int, Texture>();
        private static readonly HashSet<int> Failed = new HashSet<int>();
        private static bool _listed;

        /// <summary>
        /// Original 17 are always accepted. Added filters are accepted when they are in the loaded
        /// Studio.Info table. Before the table has loaded we cannot know, so accept non-negative ids
        /// and let GetTexture resolve them once the table is ready.
        /// </summary>
        public static bool IsValidChoice(int id)
        {
            if (id == NeutralLut) return true;
            if (id < 0) return false;
            Studio.Info info = Studio.Info.Instance;
            if (info == null || !info.isLoadList) return true;
            return info.dicFilterLoadInfo.ContainsKey(id);
        }

        public static string NameFor(int id)
        {
            if (id == NeutralLut) return "原色（无滤镜）";
            if (id >= 0 && id < ChineseNames.Length) return ChineseNames[id];
            Studio.Info info = Studio.Info.Instance;
            if (info != null)
            {
                Studio.Info.LoadCommonInfo fi;
                if (info.dicFilterLoadInfo.TryGetValue(id, out fi) && fi != null && !string.IsNullOrEmpty(fi.name))
                    return fi.name + "  [" + id + "]";
            }
            return "追加滤镜 #" + id + "（当前未加载）";
        }

        /// <summary>All selectable filters: neutral, original 17, then every installed added filter by id.</summary>
        public static List<int> AvailableIds()
        {
            List<int> ids = new List<int> { NeutralLut };
            for (int i = 0; i < NativeCount; i++) ids.Add(i);
            Studio.Info info = Studio.Info.Instance;
            if (info != null && info.isLoadList)
            {
                List<int> added = new List<int>();
                foreach (int id in info.dicFilterLoadInfo.Keys)
                    if (id >= NativeCount) added.Add(id);
                added.Sort();
                ids.AddRange(added);
            }
            return ids;
        }

        public static int Next(int id, int direction)
        {
            List<int> ids = AvailableIds();
            int idx = ids.IndexOf(id);
            if (idx < 0) idx = 0;
            idx = (idx + direction + ids.Count) % ids.Count;
            return ids[idx];
        }

        public static bool InfoReady
        {
            get
            {
                Studio.Info info = Singleton<Studio.Info>.Instance;
                return info != null && info.isLoadList;
            }
        }

        public static void EnsureInitialized(MonoBehaviour runner)
        {
            if (Studio.Info.Instance != null) return;
            try
            {
                GameObject go = new GameObject("FreeHStudioSuite_Info");
                UnityEngine.Object.DontDestroyOnLoad(go);
                Studio.Info info = go.AddComponent<Studio.Info>();
                if (info != null)
                {
                    runner.StartCoroutine(info.LoadExcelDataCoroutine());
                    FreeHStudioSuite.Logger.LogInfo("Screen effects: created a minimal Studio.Info to read the LUT table.");
                }
            }
            catch (Exception ex)
            {
                FreeHStudioSuite.Logger.LogWarning("Screen effects: could not create Studio.Info: " + ex);
            }
        }

        public static void LogNativeFiltersOnce()
        {
            if (_listed || !InfoReady) return;
            _listed = true;
            Studio.Info info = Studio.Info.Instance;
            List<int> keys = new List<int>(info.dicFilterLoadInfo.Keys);
            keys.Sort();
            int added = 0;
            foreach (int key in keys)
            {
                Studio.Info.LoadCommonInfo fi = info.dicFilterLoadInfo[key];
                bool native = key >= 0 && key < NativeCount;
                if (!native) added++;
                // Log the native entries individually; summarize added filters on one line.
                if (native)
                    FreeHStudioSuite.Logger.LogInfo("LUT table: id=" + key + " name='" + fi.name + "' bundle='" + fi.bundlePath + "' file='" + fi.fileName + "' [native]");
            }
            FreeHStudioSuite.Logger.LogInfo("LUT table: " + added + " additional filter(s) available for selection.");
            foreach (int key in keys)
            {
                if (key >= 0 && key < NativeCount) continue;
                Studio.Info.LoadCommonInfo fi = info.dicFilterLoadInfo[key];
                FreeHStudioSuite.Logger.LogInfo("LUT table: id=" + key + " name='" + fi.name + "' bundle='" + fi.bundlePath + "' file='" + fi.fileName + "' [added]");
            }
        }

        public static Texture GetTexture(int id)
        {
            if (id == NeutralLut) return null;
            if (id < 0) return null;
            Texture cached;
            if (Textures.TryGetValue(id, out cached)) return cached;
            if (Failed.Contains(id)) return null;

            Studio.Info info = Studio.Info.Instance;
            if (info == null || !info.isLoadList) return null;
            Studio.Info.LoadCommonInfo fi;
            if (!info.dicFilterLoadInfo.TryGetValue(id, out fi) || fi == null)
            {
                Failed.Add(id);
                FreeHStudioSuite.Logger.LogWarning("Screen effects: LUT id " + id + " is not installed in Studio.Info; using neutral/default LUT instead.");
                return null;
            }
            try
            {
                Texture tex = CommonLib.LoadAsset<Texture>(fi.bundlePath, fi.fileName, false, string.Empty);
                if (tex == null)
                {
                    Failed.Add(id);
                    FreeHStudioSuite.Logger.LogWarning("Screen effects: LUT asset " + id + " (" + fi.bundlePath + "/" + fi.fileName + ") returned null.");
                }
                else
                {
                    Textures[id] = tex;
                    FreeHStudioSuite.Logger.LogInfo("Screen effects: loaded LUT id=" + id + " name='" + fi.name + "' -> Texture '" + tex.name + "'");
                }
                return tex;
            }
            catch (Exception ex)
            {
                Failed.Add(id);
                FreeHStudioSuite.Logger.LogWarning("Screen effects: failed to load LUT " + id + ": " + ex);
                return null;
            }
        }
    }
}
