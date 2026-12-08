using System;
using System.IO;
using UnityEngine;

[Serializable]
public class JMConfigData
{
    public string host = "192.168.1.100";
    public int port = 8080;
    public string path = "/ws";
    public int width = 840;
    public int height = 480;
    public int quality = 80;
    public int steps = 2;
    public int maxTemporalIds = 8;
    public int fps = 20;
    public string preset = "server1";
}

public static class JMConfig
{
    static JMConfigData _data;

    public static string FilePath
    {
        get { return Path.Combine(Application.persistentDataPath, "jm_config.json"); }
    }

    public static JMConfigData Data
    {
        get
        {
            if (_data == null)
            {
                Load();
            }
            return _data;
        }
    }

    public static void Load()
    {
        _data = null;
        try
        {
            if (File.Exists(FilePath))
            {
                _data = JsonUtility.FromJson<JMConfigData>(File.ReadAllText(FilePath));
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[JM] config load: " + e.Message);
        }
        if (_data == null)
        {
            _data = new JMConfigData();
        }
        _data.width = Mathf.Clamp(_data.width / 24 * 24, 240, 1920);
        _data.height = Mathf.Clamp(_data.height / 24 * 24, 240, 1080);
        _data.quality = Mathf.Clamp(_data.quality, 30, 98);
        _data.steps = Mathf.Clamp(_data.steps, 1, 20);
        _data.maxTemporalIds = Mathf.Clamp(_data.maxTemporalIds, 1, 64);
        _data.fps = Mathf.Clamp(_data.fps, 1, 30);
    }

    public static void Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonUtility.ToJson(Data, true));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[JM] config save: " + e.Message);
        }
    }

    public static void ApplyPreset(string preset)
    {
        if (preset == "server1")
        {
            Data.host = "192.168.1.100";
            Data.port = 8080;
        }
        else if (preset == "server2")
        {
            Data.host = "192.168.1.101";
            Data.port = 8080;
        }
        Data.preset = preset;
        Save();
    }
}
