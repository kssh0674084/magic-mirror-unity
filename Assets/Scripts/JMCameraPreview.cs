using UnityEngine;
using UnityEngine.UI;
using ByteDance.PICO.CameraPack;

public class JMCameraPreview : MonoBehaviour
{
    public PXR_CamTextureManager Cam;
    public Renderer TargetRenderer;
    public RawImage TargetImage;

    private Texture2D _fallback;

    void Start()
    {
        _fallback = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        _fallback.SetPixels(new[]
        {
            new Color(0.15f, 0.15f, 0.18f), Color.white,
            Color.white, new Color(0.15f, 0.15f, 0.18f)
        });
        _fallback.Apply();
    }

    void Update()
    {
        Texture tex = Cam != null ? Cam.Texture : null;
        if (tex == null)
        {
            tex = _fallback;
        }
        if (TargetRenderer != null)
        {
            Material mat = TargetRenderer.material;
            if (mat != null && mat.mainTexture != tex)
            {
                mat.mainTexture = tex;
            }
        }
        if (TargetImage != null)
        {
            TargetImage.texture = tex;
        }
    }
}
