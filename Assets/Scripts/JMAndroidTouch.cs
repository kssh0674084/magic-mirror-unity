using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

public class JMAndroidTouch : MonoBehaviour
{
    public JMAppController App;

    public void OnAndroidMouse(string msg)
    {
        var parts = msg.Split(',');
        float x, y;
        int action, button;
        if (parts.Length < 4 ||
            !float.TryParse(parts[0], out x) ||
            !float.TryParse(parts[1], out y) ||
            !int.TryParse(parts[2], out action) ||
            !int.TryParse(parts[3], out button))
        {
            return;
        }
        if (App != null)
        {
            App.OnAndroidMouse(x, y, action);
        }
    }

    public void OnAndroidKey(string codeText)
    {
        int code;
        if (int.TryParse(codeText, out code) && App != null)
        {
            App.OnKey(code);
        }
    }

    public void OnAndroidTouch(string msg)
    {
        var parts = msg.Split(',');
        int action;
        float x, y;
        if (parts.Length < 3 ||
            !int.TryParse(parts[0], out action) ||
            !float.TryParse(parts[1], out x) ||
            !float.TryParse(parts[2], out y))
        {
            return;
        }
        if (action != 0)
        {
            return;
        }

        Debug.Log("[JM] android touch " + x + "," + y + " screen=" + Screen.width + "x" + Screen.height);
        float u = x / Mathf.Max(1f, Screen.width);
        float v = 1f - y / Mathf.Max(1f, Screen.height);
        if (App != null && App.HandleTouch(u, v))
        {
            return;
        }

        var es = EventSystem.current;
        if (es == null)
        {
            return;
        }
        var ped = new PointerEventData(es) { position = new Vector2(x, Screen.height - y) };
        var results = new List<RaycastResult>();
        es.RaycastAll(ped, results);
        if (results.Count > 0)
        {
            ExecuteEvents.Execute(results[0].gameObject, ped, ExecuteEvents.pointerClickHandler);
        }
    }
}
