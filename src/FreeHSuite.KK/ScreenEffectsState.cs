using System;
using Studio;
using UnityEngine;

namespace KK_FreeHStudioSuite
{
    /// <summary>A color value stored as RGBA floats so presets can be shared across languages.</summary>
    [Serializable]
    public class ColorValue
    {
        public float r;
        public float g;
        public float b;
        public float a = 1f;

        public ColorValue() { }
        public ColorValue(float r, float g, float b, float a = 1f) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public Color ToColor() { return new Color(r, g, b, a); }
        public static ColorValue FromColor(Color c) { return new ColorValue(c.r, c.g, c.b, c.a); }
        public static ColorValue FromBytes(byte r, byte g, byte b) { return new ColorValue(r / 255f, g / 255f, b / 255f, 1f); }
        public ColorValue Clone() { return new ColorValue(r, g, b, a); }
    }

    /// <summary>
    /// Extra custom color grade applied to the whole H camera image after the Studio LUTs. It is
    /// baked into a second Amplify Color LUT at runtime, so it is independent of Studio's two LUTs.
    /// </summary>
    [Serializable]
    public class LensColorFilterData
    {
        public bool enabled = false;
        public ColorValue tint = new ColorValue(1f, 1f, 1f, 1f);
        public float strength = 0.5f;   // 0 = white/no cast, 1 = full tint multiply
        public float saturation = 1f;   // 0 = grayscale, 1 = original, 2 = double saturation
        public float contrast = 1f;     // 1 = original
        public float brightness = 1f;   // 1 = original

        public LensColorFilterData Clone()
        {
            LensColorFilterData c = (LensColorFilterData)MemberwiseClone();
            c.tint = tint == null ? null : tint.Clone();
            return c;
        }
    }

    /// <summary>
    /// Everything on Studio's native System -> Screen Effects page. It intentionally does not contain
    /// character lights, map lights, Light objects or StudioSceneSettings data.
    /// </summary>
    [Serializable]
    public class ScreenEffectsState
    {
        public int colorFlavor1 = 0;
        public int colorFlavor2 = -1; // -1 = neutral/default LUT
        public float colorFlavorBlend = 0f;
        public bool colorFlavorEnabled = true;

        public LensColorFilterData lensColorFilter = new LensColorFilterData();
        public SceneColorFilterData sceneColorFilter = new SceneColorFilterData();

        public bool enableAOE = true;
        public ColorValue aoeColor = ColorValue.FromBytes(180, 180, 180);
        public float aoeRadius = 0.1f;

        public bool enableBloom = true;
        public float bloomIntensity = 0.4f;
        public float bloomBlur = 0.8f;
        public float bloomThreshold = 0.6f;

        public bool enableDepth = false;
        public float depthFocalSize = 0.95f;
        public float depthAperture = 0.6f;

        public bool enableVignette = true;

        public bool enableFog = false;
        public ColorValue fogColor = ColorValue.FromBytes(137, 193, 221);
        public float fogHeight = 1f;
        public float fogStartDistance = 0f;

        public bool enableSunShafts = false;
        public ColorValue sunThresholdColor = ColorValue.FromBytes(128, 128, 128);
        public ColorValue sunColor = ColorValue.FromBytes(255, 255, 255);
        public int sunCaster = -1;

        public bool enableShadow = true;
        public float lineColorG = 0.8f;
        public ColorValue ambientShadow = ColorValue.FromBytes(128, 128, 128);
        public float lineWidthG = 0.3f;
        public int rampG = 0;
        public float ambientShadowG = 0.5f;

        public static ScreenEffectsState CreateDefault()
        {
            ScreenEffectsState s = new ScreenEffectsState();
            try
            {
                var etc = Manager.Config.EtcData;
                s.lineColorG = etc.lineDepth;
                s.lineWidthG = etc.lineWidth;
                s.rampG = etc.rampId;
                s.ambientShadowG = etc.shadowDepth;
            }
            catch (System.Exception ex)
            {
                FreeHStudioSuite.Logger.LogWarning("Screen effects: could not read Config.EtcData defaults: " + ex.Message);
            }
            return s;
        }

        /// <summary>Read only the saved values of a Studio scene (no objects/characters are loaded into H).</summary>
        public static ScreenEffectsState FromStudioSceneInfo(SceneInfo info)
        {
            ScreenEffectsState s = CreateDefault();
            s.colorFlavor1 = info.aceNo;
            // Classic Studio stores one LUT and a blend value. AmplifyColor interprets that as a blend
            // toward its neutral default LUT, represented here by -1.
            s.colorFlavor2 = -1;
            s.colorFlavorBlend = info.aceBlend;
            s.colorFlavorEnabled = true;

            s.enableAOE = info.enableAOE;
            s.aoeColor = ColorValue.FromColor(info.aoeColor);
            s.aoeRadius = info.aoeRadius;
            s.enableBloom = info.enableBloom;
            s.bloomIntensity = info.bloomIntensity;
            s.bloomBlur = info.bloomBlur;
            s.bloomThreshold = info.bloomThreshold;
            s.enableDepth = info.enableDepth;
            s.depthFocalSize = info.depthFocalSize;
            s.depthAperture = info.depthAperture;
            s.enableVignette = info.enableVignette;
            s.enableFog = info.enableFog;
            s.fogColor = ColorValue.FromColor(info.fogColor);
            s.fogHeight = info.fogHeight;
            s.fogStartDistance = info.fogStartDistance;
            s.enableSunShafts = info.enableSunShafts;
            s.sunThresholdColor = ColorValue.FromColor(info.sunThresholdColor);
            s.sunColor = ColorValue.FromColor(info.sunColor);
            s.sunCaster = info.sunCaster;
            s.enableShadow = info.enableShadow;
            s.lineColorG = info.lineColorG;
            s.ambientShadow = ColorValue.FromColor(info.ambientShadow);
            s.lineWidthG = info.lineWidthG;
            s.rampG = info.rampG;
            s.ambientShadowG = info.ambientShadowG;
            return s;
        }

        public ScreenEffectsState Clone()
        {
            // Manual deep clone. Do not use JsonUtility round-tripping for runtime state: in this
            // Unity runtime it re-created nested reference types as defaults, losing imported
            // color values and lighting data while keeping only top-level primitives.
            ScreenEffectsState c = (ScreenEffectsState)MemberwiseClone();
            c.lensColorFilter = lensColorFilter == null ? null : lensColorFilter.Clone();
            c.sceneColorFilter = sceneColorFilter == null ? null : sceneColorFilter.Clone();
            c.aoeColor = aoeColor == null ? null : aoeColor.Clone();
            c.fogColor = fogColor == null ? null : fogColor.Clone();
            c.sunThresholdColor = sunThresholdColor == null ? null : sunThresholdColor.Clone();
            c.sunColor = sunColor == null ? null : sunColor.Clone();
            c.ambientShadow = ambientShadow == null ? null : ambientShadow.Clone();
            return c;
        }

        public void Sanitize()
        {
            if (lensColorFilter == null) lensColorFilter = new LensColorFilterData();
            if (lensColorFilter.tint == null) lensColorFilter.tint = new ColorValue(1f, 1f, 1f, 1f);
            lensColorFilter.strength = Mathf.Clamp01(lensColorFilter.strength);
            lensColorFilter.saturation = Mathf.Clamp(lensColorFilter.saturation, 0f, 2f);
            lensColorFilter.contrast = Mathf.Clamp(lensColorFilter.contrast, 0.5f, 2f);
            lensColorFilter.brightness = Mathf.Clamp(lensColorFilter.brightness, 0.5f, 2f);
            if (sceneColorFilter == null) sceneColorFilter = new SceneColorFilterData();
            if (sceneColorFilter.tint == null) sceneColorFilter.tint = new ColorValue(1f, 1f, 1f, 1f);
            sceneColorFilter.strength = Mathf.Clamp01(sceneColorFilter.strength);
            sceneColorFilter.saturation = Mathf.Clamp(sceneColorFilter.saturation, 0f, 2f);
            sceneColorFilter.contrast = Mathf.Clamp(sceneColorFilter.contrast, 0.5f, 2f);
            sceneColorFilter.brightness = Mathf.Clamp(sceneColorFilter.brightness, 0.5f, 2f);
            if (aoeColor == null) aoeColor = ColorValue.FromBytes(180, 180, 180);
            if (fogColor == null) fogColor = ColorValue.FromBytes(137, 193, 221);
            if (sunThresholdColor == null) sunThresholdColor = ColorValue.FromBytes(128, 128, 128);
            if (sunColor == null) sunColor = ColorValue.FromBytes(255, 255, 255);
            if (ambientShadow == null) ambientShadow = ColorValue.FromBytes(128, 128, 128);
            if (!LutLibrary.IsValidChoice(colorFlavor1))
            {
                FreeHStudioSuite.Logger.LogWarning("Screen effects: color flavor " + colorFlavor1 + " is not in the currently installed LUT table; using 0 (早晨).");
                colorFlavor1 = 0;
            }
            if (!LutLibrary.IsValidChoice(colorFlavor2))
            {
                if (colorFlavor2 >= 0)
                    FreeHStudioSuite.Logger.LogWarning("Screen effects: second color flavor " + colorFlavor2 + " is not in the currently installed LUT table; using neutral.");
                colorFlavor2 = -1;
            }
            colorFlavorBlend = Mathf.Clamp01(colorFlavorBlend);
            aoeRadius = Mathf.Clamp(aoeRadius, 0f, 5f);
            bloomIntensity = Mathf.Clamp(bloomIntensity, 0f, 5f);
            bloomBlur = Mathf.Clamp(bloomBlur, 0f, 20f);
            bloomThreshold = Mathf.Clamp(bloomThreshold, 0.5f, 1f);
            depthFocalSize = Mathf.Clamp(depthFocalSize, 0.01f, 20f);
            depthAperture = Mathf.Clamp(depthAperture, 0.01f, 20f);
            fogHeight = Mathf.Clamp(fogHeight, 0f, 100f);
            fogStartDistance = Mathf.Clamp(fogStartDistance, 0f, 10000f);
            lineColorG = Mathf.Clamp01(lineColorG);
            lineWidthG = Mathf.Clamp(lineWidthG, 0f, 5f);
            ambientShadowG = Mathf.Clamp01(ambientShadowG);
        }

        public string Summary()
        {
            return string.Format("LUT1={0} LUT2={1} blend={2:F2} LensColor={13} AO={3} Bloom={4} (I={5:F2},T={6:F2},Blur={7:F2}) DOF={8} Fog={9} Vignette={10} SunShafts={11} Shadow={12}",
                colorFlavor1, colorFlavor2, colorFlavorBlend, enableAOE, enableBloom, bloomIntensity, bloomThreshold, bloomBlur,
                enableDepth, enableFog, enableVignette, enableSunShafts, enableShadow, lensColorFilter != null && lensColorFilter.enabled ? "on" : "off");
        }
    }

    [Serializable]
    public class ScreenEffectsPreset
    {
        public string schema = "freeh-studio-suite/screen-effects";
        public int schemaVersion = 1;
        public string name = "";
        public string createdUtc = "";
        public ScreenEffectsState screenEffects = new ScreenEffectsState();
        // Optional for backwards compatibility with presets written before 0.3.0.
        public StudioLightsState studioLights;
    }
}
