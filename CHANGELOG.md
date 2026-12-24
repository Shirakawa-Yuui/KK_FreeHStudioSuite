# Changelog

## 1.0.1

- Lens and scene custom color filters now composite a solid single-color overlay: strength is opacity, and at 100% the tint color fully covers the affected image.
- The scene color filter is now a real character-masked camera post-process instead of a lighting tint. It affects scene/background pixels and leaves characters untouched.
- UI labels clarified as filter opacity.

## 1.0.0

- First stable release.
- Studio screen effects and lighting in Koikatsu Free H, with real-time controls and full restore.
- KK_TwoLut integration, H map environment isolation, scene Light reconstruction and Sideloader light-id compatibility.
- Custom scene fill, camera-relative lens fill, independent lens color LUT and scene color filter.
- Studio-ordered screen-effects layout, reviewed in-game copy, configurable hotkey (default F8).
- JSON presets with save/load/delete, Exports/Imports folders and clipboard import/export.
- Clean source tree; no game assets, cards, screenshots, logs, presets or personal paths.

## 0.6.2

- Applied the reviewed in-game copy edits: shortened help labels and removed redundant explanatory lines.

## 0.6.1

- Scene color filter now has the same controls as the lens filter: tint, strength, saturation, contrast and brightness.
- Screen-effects page follows Studio's native section order: color, AO, bloom, depth of field, vignette, fog, sun shafts, self shadow, other shadow/outline settings, then custom camera filter and custom scene filter.
- Scene filter state moved into the screen-effects preset; old presets using the previous location are migrated automatically.
- Preset schema is now 9.

## 0.6.0

- Studio screen effects: color flavors, AO, Bloom, depth of field, fog, vignette, sun shafts and shadow settings.
- Studio lighting: character light, scene Light objects, scene-anchor alignment, H map environment isolation and full restore.
- Optional integrations: KK_TwoLut saved second flavor; Sideloader legacy light-id compatibility.
- Additive custom scene fill and camera-relative lens fill lights.
- Independent camera color LUT.
- Scene color filter over Studio ambient and Map-target lights.
- JSON preset save/load/delete plus exchange-folder and clipboard import/export.
- Configurable panel hotkey (default F8).
