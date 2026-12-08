using UnityEngine;
using UnityEngine.XR;

// Minimal head tracking without requiring TrackedPoseDriver wiring.
// Uses whatever XR provider is active; silently keeps the fallback pose when XR is absent.
public class JMHeadTrack : MonoBehaviour
{
    public Vector3 FallbackLocalPosition = new Vector3(0f, 1.6f, 0f);

    void Awake()
    {
        transform.localPosition = FallbackLocalPosition;
    }

    void Update()
    {
        var hmd = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        if (!hmd.isValid)
        {
            return;
        }
        if (hmd.TryGetFeatureValue(CommonUsages.centerEyePosition, out Vector3 pos))
        {
            transform.localPosition = pos;
        }
        if (hmd.TryGetFeatureValue(CommonUsages.centerEyeRotation, out Quaternion rot))
        {
            transform.localRotation = rot;
        }
    }
}
