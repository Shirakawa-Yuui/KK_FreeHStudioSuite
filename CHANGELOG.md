# Changelog

## 1.0.3

- Character light now keeps its rotation in H camera space (`localRotation`) instead of rewriting it to a fixed world rotation every frame. It therefore follows the view/character like the main game's native character light.
- The X/Y angle controls now act as camera-local Euler angles. Restoring the original light still restores its original local rotation.

## 1.0.2

- Custom lens and scene filters now use only color and opacity. Removed the unused saturation, contrast and brightness controls and fields.
- Solid-color layers now use Amplify Color's neutral-to-tint BlendAmount cross-fade, fixing uneven intermediate colors.
- Rebuilt the scene-only filter as a character-masked camera post-process: render the Chara layer on black, build a binary character silhouette on CPU, fill interior holes and dilate the edge by one mask pixel. Characters remain untouched while scene/background pixels receive the tint.
- Opacity zero now fully deactivates both custom filters, clears BlendAmount/LUT/mask references and stops the scene mask camera. Re-enabling always reattaches its textures.
- Added filter transition and LoadWorking summary logs; state summary includes scene-filter status/opacity.
- This release folds all local fixes since 1.0.1 (internal test builds 1.0.2–1.0.5) into the requested 1.0.2 version number.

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
