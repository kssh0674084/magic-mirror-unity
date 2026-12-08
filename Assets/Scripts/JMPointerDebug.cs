using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

public class JMPointerDebug : MonoBehaviour
{
    float _nextStatus;

    void Update()
    {
        if (Time.unscaledTime >= _nextStatus)
        {
            _nextStatus = Time.unscaledTime + 3f;
            Debug.Log("[JM] input touchCount=" + Input.touchCount +
                      " mousePresent=" + Input.mousePresent +
                      " mouse=" + Input.mousePosition);
        }

        if (Input.GetMouseButtonDown(0))
        {
            Debug.Log("[JM] mouse down " + Input.mousePosition);
            LogRay(Input.mousePosition);
        }
        if (Input.touchCount > 0)
        {
            var t = Input.GetTouch(0);
            if (t.phase == TouchPhase.Began)
            {
                Debug.Log("[JM] touch began " + t.position);
                LogRay(t.position);
            }
        }
    }

    void LogRay(Vector2 pos)
    {
        var es = EventSystem.current;
        if (es == null)
        {
            Debug.Log("[JM] no EventSystem");
            return;
        }
        var ped = new PointerEventData(es) { position = pos };
        var results = new List<RaycastResult>();
        es.RaycastAll(ped, results);
        Debug.Log("[JM] ray hits=" + results.Count +
                  (results.Count > 0 ? " first=" + results[0].gameObject.name : ""));
    }
}
