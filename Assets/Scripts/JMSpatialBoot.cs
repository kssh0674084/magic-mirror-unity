#if UNITY_ANDROID || UNITY_EDITOR
using ByteDance.PICO.CameraPack;
using ByteDance.PICO.SpatialAdapter;
using UnityEngine;

public class JMSpatialBoot : MonoBehaviour
{
    void Start()
    {
        var cam = FindObjectOfType<SpatialCamera>();
        var cfg = cam != null ? cam.CurrentConfiguration : null;
        var camMgr = FindObjectOfType<PXR_CamTextureManager>();
        Debug.Log("[JM] boot runtime=" + (SpatialAdapterRuntime.Instance != null) +
                  " cam=" + (cam != null) + " cfg=" + (cfg != null) +
                  " camMgr=" + (camMgr != null));

        if (cam != null)
        {
            try
            {
                cam.OpenWindow();
                Debug.Log("[JM] OpenWindow ok");
            }
            catch (System.Exception e)
            {
                Debug.LogError("[JM] OpenWindow threw: " + e);
            }
        }
    }
}
#endif
