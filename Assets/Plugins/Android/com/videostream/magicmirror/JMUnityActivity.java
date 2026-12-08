package com.videostream.magicmirror;

import android.util.Log;
import android.view.MotionEvent;

import com.unity3d.player.UnityPlayer;
import com.unity3d.player.UnityPlayerActivity;

// PICO spatial windows do not deliver MotionEvents to Unity's Input (touchCount stays 0),
// so forward raw touches to the Unity UI directly.
public class JMUnityActivity extends UnityPlayerActivity
{
    private static final String TAG = "JMJava";

    @Override
    public boolean dispatchTouchEvent(MotionEvent ev)
    {
        try
        {
            float x = ev.getX();
            float y = ev.getY();
            int action = ev.getActionMasked();
            Log.i(TAG, "touch action=" + action + " x=" + x + " y=" + y);
            UnityPlayer.UnitySendMessage("JMApp", "OnAndroidTouch",
                    action + "," + x + "," + y);
        }
        catch (Throwable t)
        {
            Log.w(TAG, "forward touch failed: " + t);
        }
        return super.dispatchTouchEvent(ev);
    }

    @Override
    public boolean dispatchKeyEvent(android.view.KeyEvent event)
    {
        if (event.getAction() == android.view.KeyEvent.ACTION_DOWN)
        {
            int code = event.getKeyCode();
            Log.i(TAG, "key " + code);
            UnityPlayer.UnitySendMessage("JMApp", "OnAndroidKey", Integer.toString(code));
        }
        return super.dispatchKeyEvent(event);
    }

    @Override
    public boolean dispatchGenericMotionEvent(android.view.MotionEvent ev)
    {
        int action = ev.getActionMasked();
        Log.i(TAG, "mouse action=" + action + " x=" + ev.getX() + " y=" + ev.getY());
        UnityPlayer.UnitySendMessage("JMApp", "OnAndroidMouse",
                ev.getX() + "," + ev.getY() + "," + action + "," + ev.getActionButton());
        return super.dispatchGenericMotionEvent(ev);
    }
}
