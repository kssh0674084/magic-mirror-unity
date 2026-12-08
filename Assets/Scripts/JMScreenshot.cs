using System.Collections;
using System.IO;
using UnityEngine;

public class JMScreenshot : MonoBehaviour
{
    public JMAppController App;

    void Shot(string name)
    {
        string path = Path.Combine(Application.persistentDataPath, name);
        ScreenCapture.CaptureScreenshot(path);
        Debug.Log("[JM] screenshot " + path);
    }

    IEnumerator Start()
    {
        yield return new WaitForSeconds(10f);
        Shot("jm_ui_main.png");
        yield return new WaitForEndOfFrame();

        if (App != null)
        {
            App.DebugOpenChip(0);
            yield return new WaitForSeconds(2f);
            Shot("jm_ui_char.png");
            yield return new WaitForEndOfFrame();

            App.DebugClose();
            App.DebugOpenChip(1);
            yield return new WaitForSeconds(2f);
            Shot("jm_ui_style.png");
            yield return new WaitForEndOfFrame();

            App.DebugClose();
            App.DebugOpenChip(2);
            yield return new WaitForSeconds(2f);
            Shot("jm_ui_gallery.png");
            yield return new WaitForEndOfFrame();

            App.DebugClose();
            App.DebugOpenChip(3);
            yield return new WaitForSeconds(2f);
            Shot("jm_ui_settings.png");
            yield return new WaitForEndOfFrame();

            App.DebugMove(5);
            App.DebugConfirm();
            yield return new WaitForSeconds(2f);
            Shot("jm_ui_keypad.png");
            yield return new WaitForEndOfFrame();

            App.DebugClose();
            yield return new WaitForSeconds(1f);
            Shot("jm_ui_final.png");
            yield return new WaitForEndOfFrame();
        }
    }
}
