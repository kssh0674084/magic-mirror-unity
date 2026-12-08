using System;
using System.Text;
using UnityEngine;

public static class JMCharacterLibrary
{
    public static readonly string[] Names =
    {
        "黑西装少年",
        "古装白衣",
        "动漫长发",
        "红围巾萌娃"
    };

    public static readonly string[] Prompts =
    {
        "将我替换为参考图片中的角色。",
        "将我替换为参考图片中的角色。",
        "将我替换为参考图片中的角色。",
        "将我替换为参考图片中的角色。"
    };

    static readonly string[] DataUrls = new string[Names.Length];

    public static string GetRefDataUrl(int index)
    {
        index = Mathf.Clamp(index, 0, Names.Length - 1);
        if (!string.IsNullOrEmpty(DataUrls[index]))
        {
            return DataUrls[index];
        }
        string path = "Refs/char" + (index + 1);
        var asset = Resources.Load<TextAsset>(path);
        if (asset == null)
        {
            Debug.LogError("[JM] missing character ref: " + path);
            return null;
        }
        DataUrls[index] = "data:image/jpeg;base64," + Convert.ToBase64String(asset.bytes);
        return DataUrls[index];
    }

    public static readonly string[] StyleNames = { "像素风", "动漫风" };

    public static readonly string[] StylePrompts =
    {
        "将整个画面转换为像素风格，包括所有人物、背景和物体。",
        "将整个画面转换为动漫风格，包括所有人物和背景。"
    };
}
