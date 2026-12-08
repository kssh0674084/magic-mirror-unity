using System;
using System.Collections.Generic;
using ByteDance.PICO.CameraPack;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

// Grabs the PICO camera texture, scales it to the streaming resolution and encodes JPEG.
public class JMCameraCapture : MonoBehaviour
{
    public PXR_CamTextureManager Cam;
    public JMStreamClient Client;
    public int Width = 840;
    public int Height = 480;
    public int Quality = 80;
    public int Fps = 24;
    public bool FlipY = false;
    public bool UseTestFrames = false;
    public bool UseWebCamFallback = true;
    public string SourceLabel { get; private set; } = "无信号";
    public byte[] LastCropJpeg { get; private set; }
    public int CropVersion { get; private set; }
    public Transform HeadCamera;
    public bool CropToAim = true;
    public Vector3 AimDirection = Vector3.forward;
    public Vector3 AimPoint;
    public bool HasAimPoint;
    public bool HasAim;
    public float CameraHFovDegrees = 80f;
    public float CropWidth = 0.6f;

    RenderTexture _rt;
    float _nextSend;
    bool _pending;
    int _seq;
    byte[] _rgb;
    TextAsset[] _testFrames;
    WebCamTexture _webcam;
    Material _cropMat;
    float _startTime;
    int _testIndex;
    float _nextTest;

    void Awake()
    {
        string model = (SystemInfo.deviceModel ?? "").ToLowerInvariant();
        UseTestFrames = Application.isEditor || Application.platform == RuntimePlatform.WindowsPlayer || model.Contains("sdk") || model.Contains("emulator") || model.Contains("swan") || model.Contains("x86");
        _startTime = Time.unscaledTime;
        var cropShader = Shader.Find("Unlit/Texture");
        if (cropShader != null)
        {
            _cropMat = new Material(cropShader);
        }
        else
        {
            CropToAim = false;
            Debug.LogWarning("[JM] Unlit/Texture shader missing, crop disabled");
        }
        EnsureBuffers();
    }

    void EnsureBuffers()
    {
        if (_rt == null || _rt.width != Width || _rt.height != Height)
        {
            if (_rt != null)
            {
                _rt.Release();
                Destroy(_rt);
            }
            _rt = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32);
            _rt.wrapMode = TextureWrapMode.Clamp;
            _rt.filterMode = FilterMode.Bilinear;
            _rt.Create();
        }
        if (_rgb == null || _rgb.Length != Width * Height * 3)
        {
            _rgb = new byte[Width * Height * 3];
        }
    }

    void OnDestroy()
    {
        if (_webcam != null)
        {
            _webcam.Stop();
        }
        if (_rt != null)
        {
            _rt.Release();
            Destroy(_rt);
        }
    }

    void Update()
    {
        EnsureBuffers();
        if (Client == null)
        {
            return;
        }
        bool hasCam = Cam != null && Cam.Texture != null;
        if (hasCam)
        {
            SourceLabel = "PICO相机 " + Cam.Texture.width + "x" + Cam.Texture.height;
        }
        else if (_webcam != null && _webcam.isPlaying)
        {
            SourceLabel = "WebCam " + _webcam.width + "x" + _webcam.height;
        }
        else
        {
            SourceLabel = UseTestFrames ? "测试帧" : "无信号";
        }
        if (!hasCam && UseTestFrames)
        {
            SendTestFrame();
            return;
        }
        if (!hasCam && UseWebCamFallback && Time.unscaledTime - _startTime > 3f)
        {
            EnsureWebcam();
        }
        Texture source = hasCam ? (Texture)Cam.Texture
            : (_webcam != null && _webcam.isPlaying ? (Texture)_webcam : null);
        if (source == null)
        {
            return;
        }
        if (_pending || Time.unscaledTime < _nextSend)
        {
            return;
        }
        _nextSend = Time.unscaledTime + 1f / Mathf.Max(1, Fps);
        if (CropToAim && HeadCamera != null)
        {
            Vector3 local;
            if (HasAimPoint)
            {
                local = HeadCamera.InverseTransformPoint(AimPoint);
            }
            else
            {
                Vector3 dir = HasAim ? AimDirection : HeadCamera.forward;
                local = HeadCamera.InverseTransformDirection(dir);
            }
            float yaw = Mathf.Atan2(local.x, local.z);
            float pitch = Mathf.Asin(Mathf.Clamp(local.y, -1f, 1f));
            float hFov = Mathf.Max(20f, CameraHFovDegrees) * Mathf.Deg2Rad;
            float cropH = CropWidth * 9f / 16f;
            float u = Mathf.Clamp(0.5f + yaw / hFov, CropWidth * 0.5f, 1f - CropWidth * 0.5f);
            float v = Mathf.Clamp(0.5f + pitch / hFov, cropH * 0.5f, 1f - cropH * 0.5f);
            _cropMat.mainTextureScale = new Vector2(CropWidth, cropH);
            _cropMat.mainTextureOffset = new Vector2(u - CropWidth * 0.5f, v - cropH * 0.5f);
            Graphics.Blit(source, _rt, _cropMat);
        }
        else
        {
            Graphics.Blit(source, _rt);
        }
        _pending = true;
        AsyncGPUReadback.Request(_rt, 0, TextureFormat.RGB24, OnReadback);
    }

    void EnsureWebcam()
    {
        if (_webcam != null)
        {
            return;
        }
        var devices = WebCamTexture.devices;
        if (devices.Length == 0)
        {
            UseWebCamFallback = false;
            Debug.LogWarning("[JM] no webcam devices");
            return;
        }
        _webcam = new WebCamTexture(devices[0].name, Width, Height, Mathf.Max(1, Fps));
        _webcam.Play();
        Debug.Log("[JM] webcam fallback: " + devices[0].name);
    }

    void SendTestFrame()
    {
        if (Time.unscaledTime < _nextTest)
        {
            return;
        }
        _nextTest = Time.unscaledTime + 1f / Mathf.Max(1, Fps);
        if (_testFrames == null)
        {
            var list = new List<TextAsset>();
            for (int i = 0; i < 300; i++)
            {
                var asset = Resources.Load<TextAsset>("TestFrames/frame_" + i.ToString("D4"));
                if (asset == null)
                {
                    break;
                }
                list.Add(asset);
            }
            _testFrames = list.ToArray();
            Debug.Log("[JM] test frames loaded: " + _testFrames.Length);
        }
        if (_testFrames.Length == 0)
        {
            return;
        }
        var frame = _testFrames[_testIndex];
        _testIndex = (_testIndex + 1) % _testFrames.Length;
        if (frame != null)
        {
            LastCropJpeg = frame.bytes;
            CropVersion++;
            Client.SendFrame(frame.bytes, ++_seq);
        }
    }

    void OnReadback(AsyncGPUReadbackRequest request)
    {
        _pending = false;
        if (request.hasError)
        {
            return;
        }
        var data = request.GetData<byte>();
        if (data.Length < _rgb.Length)
        {
            return;
        }
        data.CopyTo(_rgb);
        if (FlipY)
        {
            int stride = Width * 3;
            var tmp = new byte[stride];
            for (int y = 0; y < Height / 2; y++)
            {
                int a = y * stride;
                int b = (Height - 1 - y) * stride;
                Buffer.BlockCopy(_rgb, a, tmp, 0, stride);
                Buffer.BlockCopy(_rgb, b, _rgb, a, stride);
                Buffer.BlockCopy(tmp, 0, _rgb, b, stride);
            }
        }
        byte[] jpeg = ImageConversion.EncodeArrayToJPG(_rgb, GraphicsFormat.R8G8B8_SRGB,
            (uint)Width, (uint)Height, 0, Quality);
        if (jpeg != null && jpeg.Length > 0)
        {
            LastCropJpeg = jpeg;
            CropVersion++;
            Client.SendFrame(jpeg, ++_seq);
        }
    }
}
