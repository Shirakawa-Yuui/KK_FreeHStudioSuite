using System;
using System.Collections.Generic;
using UnityEngine;

namespace KK_FreeHStudioSuite
{
    [Serializable]
    public class StudioCharaLightData
    {
        public ColorValue color = new ColorValue(1f, 1f, 1f, 1f);
        public float intensity = 1f;
        public float rotX = 0f;
        public float rotY = 0f;
        public bool shadow = true;

        public StudioCharaLightData Clone()
        {
            StudioCharaLightData c = (StudioCharaLightData)MemberwiseClone();
            c.color = color == null ? null : color.Clone();
            return c;
        }
    }

    [Serializable]
    public class StudioMapLightData
    {
        public ColorValue color = new ColorValue(1f, 1f, 1f, 1f);
        public float intensity = 1f;
        public float rotX = 0f;
        public float rotY = 0f;
        public bool shadow = true;
        public int type = 1;

        public StudioMapLightData Clone()
        {
            StudioMapLightData c = (StudioMapLightData)MemberwiseClone();
            c.color = color == null ? null : color.Clone();
            return c;
        }
    }

    /// <summary>
    /// Additive directional fill light. One instance targets Map/MapNoShadow (world-fixed); the other
    /// acts on everything H's camera can see and is oriented relative to that camera.
    /// </summary>
    [Serializable]
    public class StudioCustomFillLightData
    {
        public bool enabled = false;
        public ColorValue color = new ColorValue(1f, 1f, 1f, 1f);
        public float intensity = 0.5f;
        // For the lens fill these are relative to the camera (0,0 == camera.forward). For the scene
        // fill they are world-space angles.
        public float rotX = 45f;
        public float rotY = 180f;
        public bool shadow = false;

        public StudioCustomFillLightData Clone()
        {
            StudioCustomFillLightData c = (StudioCustomFillLightData)MemberwiseClone();
            c.color = color == null ? null : color.Clone();
            return c;
        }
    }

    /// <summary>
    /// Scene-only single-color overlay. Applied as a character-masked camera LUT so it affects the
    /// scene/background but not character pixels. The fields mirror LensColorFilterData.
    /// </summary>
    [Serializable]
    public class SceneColorFilterData
    {
        public bool enabled = false;
        public ColorValue tint = new ColorValue(1f, 1f, 1f, 1f);
        public float strength = 0.5f;
        public float saturation = 1f;
        public float contrast = 1f;
        public float brightness = 1f;

        public SceneColorFilterData Clone()
        {
            SceneColorFilterData c = (SceneColorFilterData)MemberwiseClone();
            c.tint = tint == null ? null : tint.Clone();
            return c;
        }
    }

    /// <summary>One Studio Light object (point, spot, directional...) loaded from the scene tree.</summary>
    [Serializable]
    public class StudioLightObjectData
    {
        public int no = 0;
        public string name = "";
        public ColorValue color = new ColorValue(1f, 1f, 1f, 1f);
        public float intensity = 1f;
        public float range = 10f;
        public float spotAngle = 30f;
        public bool shadow = true;
        public bool enable = true;
        public float posX = 0f;
        public float posY = 0f;
        public float posZ = 0f;
        public float rotX = 0f;
        public float rotY = 0f;
        public float rotZ = 0f;
        public float scaleX = 1f;
        public float scaleY = 1f;
        public float scaleZ = 1f;

        public StudioLightObjectData Clone()
        {
            StudioLightObjectData c = (StudioLightObjectData)MemberwiseClone();
            c.color = color == null ? null : color.Clone();
            return c;
        }
    }

    [Serializable]
    public class StudioLightsState
    {
        public StudioCharaLightData charaLight = new StudioCharaLightData();
        public StudioCustomFillLightData customSceneLight = new StudioCustomFillLightData();
        // Field name kept for preset compatibility; since 0.4.4 this is the camera-relative fill
        // for the entire camera-visible scene (not only character layers).
        public StudioCustomFillLightData customCharacterLight = new StudioCustomFillLightData { rotX = 0f, rotY = 0f };
        public StudioCustomFillLightData customCameraLight { get { return customCharacterLight; } set { customCharacterLight = value; } }
        // Legacy location used by v0.6.0 presets. NormalizePreset moves it to
        // ScreenEffectsState.sceneColorFilter; new saves always leave this null.
        public SceneColorFilterData sceneColorFilter;
        // Kept for scene/preset round-tripping. In Koikatsu's Studio code this legacy field is saved
        // but not used for rendering; actual map-targeting illumination comes from Light objects.
        public StudioMapLightData mapLight = new StudioMapLightData();

        public List<StudioLightObjectData> lights = new List<StudioLightObjectData>();

        /// <summary>
        /// True for a state read from a Studio scene (or a preset saved from one): while the lights
        /// module is active, suppress H's native map lights and ambient setup so the Studio scene's
        /// lighting is used instead. Default H scenes keep false and are left untouched.
        /// </summary>
        public bool takeoverHLights = false;

        // Studio scene-space -> H character-start alignment, same math the old scene loader used.
        public bool anchorValid = false;
        public float anchorX = 0f;
        public float anchorY = 0f;
        public float anchorZ = 0f;
        public float anchorYaw = 0f;

        public static StudioLightsState CreateDefault()
        {
            return new StudioLightsState();
        }

        public StudioLightsState Clone()
        {
            // Manual deep clone (see ScreenEffectsState.Clone): preserve nested color/rotation/light
            // values; JsonUtility.FromJson here reset these reference types to their defaults.
            StudioLightsState c = (StudioLightsState)MemberwiseClone();
            c.charaLight = charaLight == null ? null : charaLight.Clone();
            c.customSceneLight = customSceneLight == null ? null : customSceneLight.Clone();
            c.customCharacterLight = customCharacterLight == null ? null : customCharacterLight.Clone();
            c.sceneColorFilter = sceneColorFilter == null ? null : sceneColorFilter.Clone();
            c.mapLight = mapLight == null ? null : mapLight.Clone();
            c.lights = new List<StudioLightObjectData>();
            if (lights != null)
                foreach (StudioLightObjectData l in lights)
                    c.lights.Add(l == null ? null : l.Clone());
            return c;
        }

        public void Sanitize()
        {
            if (charaLight == null) charaLight = new StudioCharaLightData();
            if (charaLight.color == null) charaLight.color = new ColorValue(1f, 1f, 1f, 1f);
            charaLight.intensity = Mathf.Clamp(charaLight.intensity, 0f, 5f);
            charaLight.rotX = Mathf.Repeat(charaLight.rotX, 360f);
            charaLight.rotY = Mathf.Repeat(charaLight.rotY, 360f);
            if (customSceneLight == null) customSceneLight = new StudioCustomFillLightData();
            if (customCharacterLight == null) customCharacterLight = new StudioCustomFillLightData();
            SanitizeCustomFill(customSceneLight);
            SanitizeCustomFill(customCharacterLight);
            if (mapLight == null) mapLight = new StudioMapLightData();
            if (mapLight.color == null) mapLight.color = new ColorValue(1f, 1f, 1f, 1f);
            mapLight.intensity = Mathf.Clamp(mapLight.intensity, 0f, 5f);
            if (lights == null) lights = new List<StudioLightObjectData>();
            for (int i = lights.Count - 1; i >= 0; i--)
            {
                StudioLightObjectData l = lights[i];
                if (l == null) { lights.RemoveAt(i); continue; }
                if (l.color == null) l.color = new ColorValue(1f, 1f, 1f, 1f);
                if (l.name == null) l.name = "";
                l.intensity = Mathf.Clamp(l.intensity, 0f, 20f);
                l.range = Mathf.Clamp(l.range, 0.01f, 200f);
                l.spotAngle = Mathf.Clamp(l.spotAngle, 1f, 179f);
                if (float.IsNaN(l.posX) || float.IsInfinity(l.posX)) l.posX = 0f;
                if (float.IsNaN(l.posY) || float.IsInfinity(l.posY)) l.posY = 0f;
                if (float.IsNaN(l.posZ) || float.IsInfinity(l.posZ)) l.posZ = 0f;
                if (float.IsNaN(l.rotX) || float.IsInfinity(l.rotX)) l.rotX = 0f;
                if (float.IsNaN(l.rotY) || float.IsInfinity(l.rotY)) l.rotY = 0f;
                if (float.IsNaN(l.rotZ) || float.IsInfinity(l.rotZ)) l.rotZ = 0f;
                if (l.scaleX == 0f) l.scaleX = 1f;
                if (l.scaleY == 0f) l.scaleY = 1f;
                if (l.scaleZ == 0f) l.scaleZ = 1f;
            }
        }

        private static void SanitizeCustomFill(StudioCustomFillLightData l)
        {
            if (l == null) return;
            if (l.color == null) l.color = new ColorValue(1f, 1f, 1f, 1f);
            if (float.IsNaN(l.intensity) || float.IsInfinity(l.intensity)) l.intensity = 0f;
            l.intensity = Mathf.Clamp(l.intensity, 0f, 5f);
            if (float.IsNaN(l.rotX) || float.IsInfinity(l.rotX)) l.rotX = 0f;
            if (float.IsNaN(l.rotY) || float.IsInfinity(l.rotY)) l.rotY = 0f;
            l.rotX = Mathf.Repeat(l.rotX, 360f);
            l.rotY = Mathf.Repeat(l.rotY, 360f);
        }

        public string Summary()
        {
            return "charaLight color " + (charaLight == null ? "(null)" : charaLight.color.r.ToString("F2") + "," + charaLight.color.g.ToString("F2") + "," + charaLight.color.b.ToString("F2"))
                + " intensity " + (charaLight == null ? 0f : charaLight.intensity) + " rot (" + (charaLight == null ? 0f : charaLight.rotX) + "," + (charaLight == null ? 0f : charaLight.rotY) + ") shadow " + (charaLight != null && charaLight.shadow)
                + "; scene lights " + (lights == null ? 0 : lights.Count) + "; anchor " + (anchorValid ? "(" + anchorX + "," + anchorY + "," + anchorZ + ") yaw " + anchorYaw : "(origin)")
                + "; takeover H native lights " + takeoverHLights
                + "; custom scene light " + (customSceneLight != null && customSceneLight.enabled ? customSceneLight.intensity.ToString("F2") : "off")
                + "; custom camera fill " + (customCharacterLight != null && customCharacterLight.enabled ? customCharacterLight.intensity.ToString("F2") : "off");
        }
    }

    /// <summary>Result of reading a Studio scene card without loading its objects into H.</summary>
    public class StudioSceneImport
    {
        public ScreenEffectsState effects;
        public StudioLightsState lights;
    }
}
