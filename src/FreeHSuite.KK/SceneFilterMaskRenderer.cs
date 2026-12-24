using System;
using UnityEngine;

namespace KK_FreeHStudioSuite
{
    /// <summary>
    /// Builds the mask used by the scene-only Amplify Color layer. A child camera renders character
    /// silhouettes white on black using a replacement unlit shader. After the readback the pixels are
    /// inverted: characters become black, the scene and background become white. Amplify Color's
    /// mask shader therefore receives the scene filter only outside character pixels.
    /// </summary>
    internal sealed class SceneFilterMaskRenderer : MonoBehaviour
    {
        private const int MaskWidth = 320;
        private const int MaskHeight = 180;

        private Camera _sourceCamera;
        private Camera _maskCamera;
        private RenderTexture _renderTexture;
        private Texture2D _maskTexture;
        private bool _initialized;
        private int _framesRendered;
        private Color32[] _outputPixels;
        private bool[] _silhouette;
        private bool[] _outside;
        private int[] _queue;

        public Texture MaskTexture { get { return _maskTexture; } }

        public void Initialize(Camera sourceCamera, int characterMask)
        {
            if (_initialized) return;
            if (sourceCamera == null) throw new Exception("source H camera is null");

            _sourceCamera = sourceCamera;
            transform.SetParent(sourceCamera.transform, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
            transform.localScale = Vector3.one;

            _maskCamera = gameObject.AddComponent<Camera>();
            _maskCamera.CopyFrom(sourceCamera);
            _maskCamera.enabled = false;
            _maskCamera.depth = sourceCamera.depth - 1f;
            _maskCamera.clearFlags = CameraClearFlags.SolidColor;
            _maskCamera.backgroundColor = Color.black;
            _maskCamera.cullingMask = characterMask;
            _maskCamera.allowHDR = false;
            _maskCamera.allowMSAA = false;

            RenderTextureReadWrite readWrite = RenderTextureReadWrite.Linear;
            _renderTexture = new RenderTexture(MaskWidth, MaskHeight, 24, RenderTextureFormat.ARGB32, readWrite);
            _renderTexture.name = "FHSuiteSceneFilterMaskRT";
            _renderTexture.Create();
            _maskCamera.targetTexture = _renderTexture;

            _maskTexture = new Texture2D(MaskWidth, MaskHeight, TextureFormat.RGBA32, false, true);
            _maskTexture.name = "FHSuiteSceneFilterMask";
            _maskTexture.hideFlags = HideFlags.HideAndDontSave;
            _maskTexture.filterMode = FilterMode.Bilinear;
            _maskTexture.wrapMode = TextureWrapMode.Clamp;
            Color32[] initialMask = new Color32[MaskWidth * MaskHeight];
            // Fail safe until the first genuine character render is read: do not apply grading.
            for (int i = 0; i < initialMask.Length; i++) initialMask[i] = new Color32(0, 0, 0, 255);
            _maskTexture.SetPixels32(initialMask);
            _maskTexture.Apply(false, false);
            _outputPixels = new Color32[MaskWidth * MaskHeight];
            _silhouette = new bool[MaskWidth * MaskHeight];
            _outside = new bool[MaskWidth * MaskHeight];
            _queue = new int[MaskWidth * MaskHeight];
            _initialized = true;
            FreeHStudioSuite.Logger.LogInfo("Screen effects: scene-filter character silhouette camera ready (normal Chara render on pure black, CPU binary mask, " + MaskWidth + "x" + MaskHeight + ").");
        }

        public void SetActive(bool active)
        {
            if (!_initialized || _maskCamera == null) return;
            _maskCamera.enabled = active;
        }

        private void SyncMaskCameraToSource()
        {
            if (!_initialized || _sourceCamera == null || _maskCamera == null) return;
            _maskCamera.fieldOfView = _sourceCamera.fieldOfView;
            _maskCamera.aspect = _sourceCamera.aspect;
            _maskCamera.nearClipPlane = _sourceCamera.nearClipPlane;
            _maskCamera.farClipPlane = _sourceCamera.farClipPlane;
            _maskCamera.orthographic = _sourceCamera.orthographic;
            _maskCamera.orthographicSize = _sourceCamera.orthographicSize;
            _maskCamera.rect = _sourceCamera.rect;
            _maskCamera.transform.position = _sourceCamera.transform.position;
            _maskCamera.transform.rotation = _sourceCamera.transform.rotation;
        }

        // OnPreRender runs after all LateUpdate camera movement, so the mask matches the current frame.
        private void OnPreRender()
        {
            SyncMaskCameraToSource();
        }

        private void OnPostRender()
        {
            if (!_initialized || _maskTexture == null || _renderTexture == null) return;
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = _renderTexture;
            _maskTexture.ReadPixels(new Rect(0f, 0f, MaskWidth, MaskHeight), 0, 0, false);
            RenderTexture.active = previous;

            Color32[] raw = _maskTexture.GetPixels32();
            int litPixels = BuildSilhouetteMask(raw);
            _maskTexture.SetPixels32(_outputPixels);
            _maskTexture.Apply(false, false);
            _framesRendered++;
            if (_framesRendered == 5)
            {
                int dark = 0, white = 0, mid = 0;
                for (int i = 0; i < _outputPixels.Length; i++)
                {
                    if (_outputPixels[i].r < 32) dark++;
                    else if (_outputPixels[i].r > 223) white++;
                    else mid++;
                }
                string debugPath = "";
                try
                {
                    debugPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FHSuite_scene_mask_debug.png");
                    System.IO.File.WriteAllBytes(debugPath, _maskTexture.EncodeToPNG());
                }
                catch { debugPath = "(write failed)"; }
                FreeHStudioSuite.Logger.LogInfo("Screen effects: scene mask frame5 cullingMask=0x" + _maskCamera.cullingMask.ToString("X") + " rawLitCharacterPixels=" + litPixels + " finalBlackCharacters=" + dark + " finalWhiteScene=" + white + " mid=" + mid + " of " + _outputPixels.Length + "; debugImage=" + debugPath);
            }
        }

        /// <summary>
        /// The mask camera renders the real Chara layer on a pure black background with the game's
        /// own character shaders. Convert any non-black raw pixel to a character silhouette, fill
        /// enclosed dark holes, dilate by one mask pixel, then invert for Amplify: white=scene gets
        /// graded, black=character is left unchanged. Unity 5.6's camera replacement shader did not
        /// take effect on the H character materials, so this CPU threshold avoids it entirely.
        /// </summary>
        private int BuildSilhouetteMask(Color32[] raw)
        {
            int w = MaskWidth, h = MaskHeight, n = raw.Length;
            int lit = 0;
            for (int i = 0; i < n; i++)
            {
                Color32 p = raw[i];
                bool isChar = p.r > 2 || p.g > 2 || p.b > 2;
                _silhouette[i] = isChar;
                _outside[i] = false;
                if (isChar) lit++;
            }

            if (lit < 8 || lit > n * 9 / 10)
            {
                // No usable character render (or the mask camera was not isolated): never fall
                // through to "apply everywhere"; disable the scene layer with an all-black mask.
                Color32 off = new Color32(0, 0, 0, 255);
                for (int i = 0; i < n; i++) _outputPixels[i] = off;
                return lit;
            }

            int head = 0, tail = 0;
            for (int x = 0; x < w; x++)
            {
                int top = (h - 1) * w + x;
                if (!_silhouette[x] && !_outside[x]) { _outside[x] = true; _queue[tail++] = x; }
                if (!_silhouette[top] && !_outside[top]) { _outside[top] = true; _queue[tail++] = top; }
            }
            for (int y = 0; y < h; y++)
            {
                int left = y * w;
                int right = left + w - 1;
                if (!_silhouette[left] && !_outside[left]) { _outside[left] = true; _queue[tail++] = left; }
                if (!_silhouette[right] && !_outside[right]) { _outside[right] = true; _queue[tail++] = right; }
            }
            while (head < tail)
            {
                int idx = _queue[head++];
                int x = idx % w, y = idx / w;
                if (x > 0) AddOutside(idx - 1, ref tail);
                if (x + 1 < w) AddOutside(idx + 1, ref tail);
                if (y > 0) AddOutside(idx - w, ref tail);
                if (y + 1 < h) AddOutside(idx + w, ref tail);
            }

            // Anything not reachable from the border is character (including dark interior holes).
            // Dilate the character silhouette by one pixel to cover antialiased edges as well.
            for (int i = 0; i < n; i++) _silhouette[i] = !_outside[i];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int idx = y * w + x;
                    if (!_silhouette[idx]) continue;
                    if (x > 0) _outside[idx - 1] = false;
                    if (x + 1 < w) _outside[idx + 1] = false;
                    if (y > 0) _outside[idx - w] = false;
                    if (y + 1 < h) _outside[idx + w] = false;
                    if (x > 0 && y > 0) _outside[idx - w - 1] = false;
                    if (x + 1 < w && y > 0) _outside[idx - w + 1] = false;
                    if (x > 0 && y + 1 < h) _outside[idx + w - 1] = false;
                    if (x + 1 < w && y + 1 < h) _outside[idx + w + 1] = false;
                }
            }

            Color32 black = new Color32(0, 0, 0, 255), white = new Color32(255, 255, 255, 255);
            for (int i = 0; i < n; i++) _outputPixels[i] = _outside[i] ? white : black;
            return lit;
        }

        private void AddOutside(int index, ref int tail)
        {
            if (_silhouette[index] || _outside[index]) return;
            _outside[index] = true;
            _queue[tail++] = index;
        }

        private void OnDestroy()
        {
            if (_maskCamera != null) _maskCamera.enabled = false;
            if (_renderTexture != null)
            {
                _renderTexture.Release();
                UnityEngine.Object.Destroy(_renderTexture);
                _renderTexture = null;
            }
            if (_maskTexture != null)
            {
                UnityEngine.Object.Destroy(_maskTexture);
                _maskTexture = null;
            }
            _initialized = false;
        }
    }
}
