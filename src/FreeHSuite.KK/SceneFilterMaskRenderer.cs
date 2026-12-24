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
            // Keep RGB black and alpha transparent for the background; character pixels are opaque
            // white. After inversion the scene mask is white/opaque and characters are black/clear.
            _maskCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            _maskCamera.cullingMask = characterMask;
            _maskCamera.allowHDR = false;
            _maskCamera.allowMSAA = false;

            RenderTextureReadWrite readWrite = RenderTextureReadWrite.Linear;
            _renderTexture = new RenderTexture(MaskWidth, MaskHeight, 24, RenderTextureFormat.ARGB32, readWrite);
            _renderTexture.name = "FHSuiteSceneFilterMaskRT";
            _renderTexture.Create();
            _maskCamera.targetTexture = _renderTexture;

            Shader whiteShader = Shader.Find("Unlit/Color");
            if (whiteShader == null) whiteShader = Shader.Find("Sprites/Default");
            if (whiteShader == null) whiteShader = Shader.Find("UI/Default");
            if (whiteShader == null)
                throw new Exception("no built-in unlit shader is available for the character mask camera");
            _maskCamera.SetReplacementShader(whiteShader, "");

            _maskTexture = new Texture2D(MaskWidth, MaskHeight, TextureFormat.RGBA32, false, true);
            _maskTexture.name = "FHSuiteSceneFilterMask";
            _maskTexture.hideFlags = HideFlags.HideAndDontSave;
            _maskTexture.filterMode = FilterMode.Bilinear;
            _maskTexture.wrapMode = TextureWrapMode.Clamp;
            Color32[] initialMask = new Color32[MaskWidth * MaskHeight];
            for (int i = 0; i < initialMask.Length; i++) initialMask[i] = new Color32(255, 255, 255, 255);
            _maskTexture.SetPixels32(initialMask);
            _maskTexture.Apply(false, false);
            _initialized = true;
            FreeHStudioSuite.Logger.LogInfo("Screen effects: scene-filter character mask camera ready (replacement shader='" + whiteShader.name + "', mask=" + MaskWidth + "x" + MaskHeight + ").");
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

            Color32[] pixels = _maskTexture.GetPixels32();
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 p = pixels[i];
                pixels[i] = new Color32((byte)(255 - p.r), (byte)(255 - p.g), (byte)(255 - p.b), (byte)(255 - p.a));
            }
            _maskTexture.SetPixels32(pixels);
            _maskTexture.Apply(false, false);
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
