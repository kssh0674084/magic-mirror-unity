using ByteDance.PICO.CameraPack;
using UnityEngine;

// Full-screen raw camera view behind the UI: what the eyes see is the real camera image.
public class JMBackdrop : MonoBehaviour
{
    public PXR_CamTextureManager Cam;
    public Camera TargetCamera;
    public float Distance = 1.5f;
    public float Padding = 1.08f;

    Material _mat;

    void Start()
    {
        if (TargetCamera == null)
        {
            TargetCamera = GetComponent<Camera>();
        }
        if (TargetCamera == null)
        {
            return;
        }
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "CameraBackdrop";
        Destroy(quad.GetComponent<Collider>());
        quad.transform.SetParent(TargetCamera.transform, false);
        quad.transform.localPosition = new Vector3(0f, 0f, Distance);
        float h = 2f * Distance * Mathf.Tan(TargetCamera.fieldOfView * 0.5f * Mathf.Deg2Rad) * Padding;
        float w = h * Mathf.Max(1f, TargetCamera.aspect);
        quad.transform.localScale = new Vector3(w, h, 1f);

        Shader sh = Shader.Find("Unlit/Texture");
        if (sh == null)
        {
            sh = Shader.Find("Universal Render Pipeline/Unlit");
        }
        _mat = new Material(sh);
        quad.GetComponent<Renderer>().sharedMaterial = _mat;
    }

    void Update()
    {
        if (_mat != null && Cam != null && Cam.Texture != null && _mat.mainTexture != Cam.Texture)
        {
            _mat.mainTexture = Cam.Texture;
        }
    }
}
