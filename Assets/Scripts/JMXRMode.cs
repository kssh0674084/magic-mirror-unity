using System;
using ByteDance.PICO.XR;
using UnityEngine;

public class JMXRMode : MonoBehaviour
{
    void Start()
    {
        try
        {
            PXR_Manager.EnableVideoSeeThrough = true;
            Debug.Log("[JM] video see-through requested");
        }
        catch (Exception e)
        {
            Debug.LogWarning("[JM] see-through unavailable: " + e.Message);
        }
    }
}
