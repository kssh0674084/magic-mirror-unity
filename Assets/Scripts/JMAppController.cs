using System;
using System.Collections.Generic;
using System.IO;
using ByteDance.PICO.CameraPack;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.XR;


public enum JMPage
{
    None,
    Character,
    Style,
    Gallery,
    Settings,
    Keypad,
    Preview
}

public class JMAppController : MonoBehaviour
{
    public PXR_CamTextureManager Cam;
    public JMCameraCapture Capture;
    public bool WindowMode = true;

    readonly JMStreamClient _client = new JMStreamClient();

    // ui
    Font _font;
    Transform _panelRoot;
    Transform _deviceRoot;
    Transform _bodyRoot;
    RawImage _video;
    Text _status;
    Text _hint;
    Text _sourceText;
    Text[] _chips;
    GameObject _chipsRoot;
    Image[] _chipButtons;
    Image[] _pageItemButtons;
    GameObject _pageRoot;
    Text _pageTitle;
    Text[] _pageItems;
    Text _pageFooter;
    GameObject _toast;
    Text _toastText;

    // state
    JMPage _page = JMPage.None;
    int _chipIndex;
    int _pageIndex;
    int _characterIndex;
    int _styleIndex = 1;
    List<string> _pageList = new List<string>();
    List<Action> _pageActions = new List<Action>();
    int _pageColumns = 1;
    int _pageRows = 5;
    string _keypad = "";
    int _keypadIndex;
    bool _previewing;
    bool _effectActive;
    int _seenCrop;
    struct RxFrame { public byte[] Jpeg; public float At; }
    readonly Queue<RxFrame> _rx = new Queue<RxFrame>();
    float _nextShow;
    const float PlayDelay = 0.18f;
    const float PlayMax = 0.28f;
    const float PlayInterval = 1f / 20f;

    // video
    Texture2D _videoTex;
    byte[] _lastFrame;

    // input
    float _navCooldown;
    bool _lTrigPrev, _lMenuPrev, _rTrigPrev;
    float _zoom;
    float _devYaw;
    float _devPitch;
    bool _isEmulator;
    Vector2 _cursorUv = new Vector2(0.125f, 0.06f);
    Vector3 _baseCamPos;
    Quaternion _baseCamRot;
    bool _baseSet;
    Image _cursorImage;
    RectTransform _canvasRect;
    LineRenderer _rayLine;
    float _toastUntil;

    // panel
    Vector3 _panelTargetPos;
    Quaternion _panelTargetRot;

    bool _live;
    int _frameCount;

    void Start()
    {
        string devModel = (SystemInfo.deviceModel ?? "").ToLowerInvariant();
        _isEmulator = Application.isEditor || devModel.Contains("sdk") || devModel.Contains("swan") || devModel.Contains("x86");
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Camera))
        {
            UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Camera);
        }
#endif
        _font = Resources.Load<Font>("Fonts/NotoSansSC-Regular");
        if (_font == null)
        {
            Debug.LogWarning("[JM] bundled CJK font missing, falling back to OS font");
            _font = Font.CreateDynamicFontFromOSFont(
                new[] { "Noto Sans CJK SC", "Noto Sans CJK", "Droid Sans Fallback", "Arial" }, 28);
        }
        if (_font == null)
        {
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        if (WindowMode)
        {
            var ht = Camera.main != null ? Camera.main.GetComponent<JMHeadTrack>() : null;
            if (ht != null)
            {
                ht.enabled = false;
            }
        }
        _chipIndex = 4;
        BuildUI();
        var cfg = JMConfig.Data;
        if (Capture != null)
        {
            Capture.HeadCamera = Camera.main != null ? Camera.main.transform : null;
            Capture.Client = _client;
            Capture.Width = cfg.width;
            Capture.Height = cfg.height;
            Capture.Quality = cfg.quality;
            Capture.Fps = Mathf.Min(cfg.fps, 20);
        }
        _client.Connect(cfg.host, cfg.port, cfg.path);
        SetStatus("原图");
        ClosePage();
    }

    void OnDestroy()
    {
        _client.Close();
    }

    void Update()
    {
        DrainNetwork();
        if (!_effectActive && Capture != null && Capture.LastCropJpeg != null &&
            Capture.CropVersion != _seenCrop)
        {
            _seenCrop = Capture.CropVersion;
            if (_videoTex != null)
            {
                _videoTex.LoadImage(Capture.LastCropJpeg);
                _hint.gameObject.SetActive(false);
            }
        }
        PumpPlayback();
        PollInput();
        UpdatePointer();
        UpdateVideo();
        UpdatePanel(Time.deltaTime);
        if (_toast != null && _toast.activeSelf && Time.unscaledTime > _toastUntil)
        {
            _toast.SetActive(false);
        }
        if (_sourceText != null && Capture != null)
        {
            _sourceText.text = Capture.SourceLabel;
        }
    }

    // ---------------- streaming ----------------

    void StartCharacter(int index)
    {
        _characterIndex = Mathf.Clamp(index, 0, JMCharacterLibrary.Names.Length - 1);
        _effectActive = true;
        _lastFrame = null;
        _seenCrop = 0;
        _rx.Clear();
        _nextShow = 0f;
        while (_client.Frames.TryDequeue(out _))
        {
        }
        var cfg = JMConfig.Data;
        _client.StartSession(JMCharacterLibrary.Prompts[_characterIndex],
            JMCharacterLibrary.GetRefDataUrl(_characterIndex),
            cfg.width, cfg.height, cfg.quality, cfg.steps, cfg.maxTemporalIds, Mathf.Min(cfg.fps, 20));
        SetStatus("人物替换 · " + JMCharacterLibrary.Names[_characterIndex]);
        _previewing = false;
    }

    void StartStyle(int index)
    {
        _styleIndex = Mathf.Clamp(index, 0, JMCharacterLibrary.StyleNames.Length - 1);
        _effectActive = true;
        _lastFrame = null;
        _seenCrop = 0;
        _rx.Clear();
        _nextShow = 0f;
        while (_client.Frames.TryDequeue(out _))
        {
        }
        var cfg = JMConfig.Data;
        _client.StartSession(JMCharacterLibrary.StylePrompts[_styleIndex], null,
            cfg.width, cfg.height, cfg.quality, cfg.steps, cfg.maxTemporalIds, Mathf.Min(cfg.fps, 20));
        SetStatus("风格切换 · " + JMCharacterLibrary.StyleNames[_styleIndex]);
        _previewing = false;
    }

    void DrainNetwork()
    {
        while (_client.Frames.TryDequeue(out var jpeg))
        {
            if (!_effectActive)
            {
                continue;
            }
            _frameCount++;
            if (_frameCount == 10 || _frameCount % 120 == 0)
            {
                Debug.Log("[JM] frames received: " + _frameCount + " bytes=" + jpeg.Length);
            }
            _rx.Enqueue(new RxFrame { Jpeg = jpeg, At = Time.unscaledTime });
            while (_rx.Count > 0 && Time.unscaledTime - _rx.Peek().At > PlayMax)
            {
                _rx.Dequeue();
            }
        }
        while (_client.Events.TryDequeue(out var text))
        {
            Debug.Log("[JM] event: " + (text.Length > 140 ? text.Substring(0, 140) : text));
            if (text.Contains("started"))
            {
                if (_effectActive)
                {
                    _live = true;
                    SetStatus("● 实时");
                }
            }
            else if (text.Contains("session_granted"))
            {
                if (_effectActive)
                {
                    SetStatus("会话已分配，模型加载中…");
                }
            }
            else if (text.Contains("session_timeout") || text.Contains("session_closed"))
            {
                _live = false;
                if (_effectActive)
                {
                    SetStatus("会话超时，重连中…");
                }
            }
            else if (text.Contains("socket_open"))
            {
                if (_effectActive)
                {
                    SetStatus("已连接，等待会话…");
                }
            }
            else if (text.Contains("socket_closed"))
            {
                _live = false;
                SetStatus(_effectActive ? "● 未连接" : "原图");
            }
        }
    }

    // ---------------- input ----------------

    void PollInput()
    {
        var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);

        Vector2 lstick = Vector2.zero;
        bool ltrig = false, lmenu = false;
        if (left.isValid)
        {
            left.TryGetFeatureValue(CommonUsages.primary2DAxis, out lstick);
            left.TryGetFeatureValue(CommonUsages.triggerButton, out ltrig);
            left.TryGetFeatureValue(CommonUsages.menuButton, out lmenu);
        }

        Vector2 rstick = Vector2.zero;
        bool rtrig = false;
        if (right.isValid)
        {
            right.TryGetFeatureValue(CommonUsages.primary2DAxis, out rstick);
            right.TryGetFeatureValue(CommonUsages.triggerButton, out rtrig);
        }

        // keyboard fallback (desktop / emulator)
        bool kLeft = false, kRight = false, kUp = false, kDown = false, kConfirm = false, kBack = false, kPhoto = false;
#if ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null)
        {
            kLeft = kb.aKey.wasPressedThisFrame || kb.leftArrowKey.wasPressedThisFrame;
            kRight = kb.dKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame;
            kUp = kb.wKey.wasPressedThisFrame || kb.upArrowKey.wasPressedThisFrame;
            kDown = kb.sKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame;
            kConfirm = kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame;
            kBack = kb.escapeKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame;
            kPhoto = kb.pKey.wasPressedThisFrame;
        }
#endif

        // navigation repeat
        _navCooldown -= Time.deltaTime;
        bool navLeft = lstick.x < -0.65f || kLeft;
        bool navRight = lstick.x > 0.65f || kRight;
        bool navUp = lstick.y > 0.65f || kUp;
        bool navDown = lstick.y < -0.65f || kDown;
        if (_navCooldown <= 0f)
        {
            if (lstick.x < -0.65f) navLeft = true;
            if (lstick.x > 0.65f) navRight = true;
            if (lstick.y > 0.65f) navUp = true;
            if (lstick.y < -0.65f) navDown = true;
            if (navLeft || navRight || navUp || navDown)
            {
                _navCooldown = 0.22f;
            }
        }
        else
        {
            navLeft = navRight = navUp = navDown = false;
        }
        // keyboard presses are one-shot, do not gate by repeat cooldown
        navLeft |= kLeft;
        navRight |= kRight;
        navUp |= kUp;
        navDown |= kDown;

        if (_page == JMPage.None)
        {
            if (navLeft) { _chipIndex = (_chipIndex + 4) % 5; RefreshChips(); }
            if (navRight) { _chipIndex = (_chipIndex + 1) % 5; RefreshChips(); }
        }
        else
        {
            if (navLeft || navUp) { MovePage(-1); }
            if (navRight || navDown) { MovePage(1); }
        }

        if (Edge(ltrig, ref _lTrigPrev))
        {
            SavePhoto();
        }
        if (kConfirm)
        {
            ClickAt(new Vector2(_cursorUv.x * Screen.width, _cursorUv.y * Screen.height));
        }
        if (Edge(lmenu || kBack, ref _lMenuPrev))
        {
            if (_page != JMPage.None)
            {
                ClosePage();
            }
        }

        if (kPhoto)
        {
            SavePhoto();
        }

        if (right.isValid)
        {
            if (WindowMode)
            {
                _zoom = Mathf.Clamp(_zoom + rstick.y * Time.deltaTime * 0.8f, -0.4f, 0.9f);
            }
            else
            {
                _zoom = Mathf.Clamp(_zoom - rstick.y * Time.deltaTime * 0.7f, -0.25f, 0.9f);
            }
        }
    }

    static bool Edge(bool current, ref bool previous)
    {
        bool pressed = current && !previous;
        previous = current;
        return pressed;
    }

    void MovePage(int delta)
    {
        if (_pageList.Count == 0)
        {
            return;
        }
        int count = _pageList.Count;
        if (_pageColumns > 1)
        {
            if (delta > 0)
            {
                _pageIndex = (_pageIndex + delta) % count;
            }
            else
            {
                _pageIndex = (_pageIndex + count + delta) % count;
            }
        }
        else
        {
            _pageIndex = Mathf.Clamp(_pageIndex + delta, 0, count - 1);
        }
        RefreshPage();
    }

    // ---------------- menu pages ----------------

    void OpenChipPage(int chip)
    {
        _pageIndex = 0;
        _pageActions.Clear();
        _pageList.Clear();
        _pageColumns = 1;
        switch (chip)
        {
            case 0:
                _page = JMPage.Character;
                _pageList.AddRange(JMCharacterLibrary.Names);
                _pageColumns = 2;
                _pageIndex = _characterIndex;
                break;
            case 1:
                _page = JMPage.Style;
                _pageList.AddRange(JMCharacterLibrary.StyleNames);
                _pageColumns = 2;
                _pageIndex = _styleIndex;
                break;
            case 2:
                _page = JMPage.Gallery;
                ScanPhotos();
                if (_pageList.Count == 0)
                {
                    _pageList.Add("暂无照片");
                }
                break;
            case 3:
                BuildSettingsPage();
                break;
            case 4:
                ResetEffect();
                return;
        }
        RefreshPage();
        _pageRoot.SetActive(true);
    }

    void BuildSettingsPage()
    {
        _page = JMPage.Settings;
        _pageList.Clear();
        var cfg = JMConfig.Data;
        _pageList.Add("服务器 · 预设 1 (192.168.1.100:8080)");
        _pageList.Add("服务器 · 预设 2 (192.168.1.101:8080)");
        _pageList.Add("分辨率 · " + cfg.width + "×" + cfg.height);
        _pageList.Add("画质 · " + cfg.quality);
        _pageList.Add("步数 · " + cfg.steps);
        _pageList.Add("手动输入服务器");
        _pageColumns = 1;
    }

    void ConfirmPage()
    {
        if (_pageList.Count == 0 || _pageIndex >= _pageList.Count)
        {
            return;
        }
        switch (_page)
        {
            case JMPage.Character:
                if (_pageIndex < JMCharacterLibrary.Names.Length)
                {
                    StartCharacter(_pageIndex);
                }
                ClosePage();
                return;
            case JMPage.Style:
                if (_pageIndex < JMCharacterLibrary.StyleNames.Length)
                {
                    StartStyle(_pageIndex);
                }
                ClosePage();
                return;
            case JMPage.Gallery:
                OpenPhoto(_pageList[_pageIndex]);
                return;
            case JMPage.Settings:
                ApplySetting(_pageIndex);
                return;
            case JMPage.Keypad:
                KeypadConfirm(_pageIndex);
                return;
            case JMPage.Preview:
                ClosePage();
                return;
        }
    }

    void ApplySetting(int index)
    {
        var cfg = JMConfig.Data;
        switch (index)
        {
            case 0:
                JMConfig.ApplyPreset("server1");
                Reconnect();
                ClosePage();
                break;
            case 1:
                JMConfig.ApplyPreset("server2");
                Reconnect();
                ClosePage();
                break;
            case 2:
                if (cfg.width == 840)
                {
                    cfg.width = 960;
                    cfg.height = 528;
                }
                else
                {
                    cfg.width = 840;
                    cfg.height = 480;
                }
                JMConfig.Save();
                Reconnect();
                BuildSettingsPage();
                RefreshPage();
                break;
            case 3:
                cfg.quality = cfg.quality < 70 ? 80 : (cfg.quality < 90 ? 92 : 60);
                JMConfig.Save();
                Reconnect();
                BuildSettingsPage();
                RefreshPage();
                break;
            case 4:
                cfg.steps = cfg.steps == 2 ? 4 : 2;
                JMConfig.Save();
                Reconnect();
                BuildSettingsPage();
                RefreshPage();
                break;
            case 5:
                OpenKeypad();
                break;
        }
    }

    void Reconnect()
    {
        var cfg = JMConfig.Data;
        _client.Connect(cfg.host, cfg.port, cfg.path);
        Capture.Width = cfg.width;
        Capture.Height = cfg.height;
        Capture.Quality = cfg.quality;
        Capture.Fps = cfg.fps;
        if (_page == JMPage.Style)
        {
            StartStyle(_styleIndex);
        }
        else
        {
            StartCharacter(_characterIndex);
        }
    }

    void OpenKeypad()
    {
        _page = JMPage.Keypad;
        _keypad = JMConfig.Data.host + ":" + JMConfig.Data.port;
        _keypadIndex = 0;
        _pageList.Clear();
        string[] keys =
        {
            "1", "2", "3", "4", "5", "6", "7", "8", "9", "0",
            ".", ":", "/", "-", "退格", "清空", "取消", "确定"
        };
        _pageList.AddRange(keys);
        _pageColumns = 4;
        _pageIndex = 0;
        RefreshPage();
    }

    void KeypadConfirm(int index)
    {
        string[] keys =
        {
            "1", "2", "3", "4", "5", "6", "7", "8", "9", "0",
            ".", ":", "/", "-", "退格", "清空", "取消", "确定"
        };
        if (index < 0 || index >= keys.Length)
        {
            return;
        }
        string key = keys[index];
        if (key == "退格")
        {
            if (_keypad.Length > 0)
            {
                _keypad = _keypad.Substring(0, _keypad.Length - 1);
            }
        }
        else if (key == "清空")
        {
            _keypad = "";
        }
        else if (key == "取消")
        {
            ClosePage();
            return;
        }
        else if (key == "确定")
        {
            if (ParseAddress(_keypad, out var host, out var port, out var path))
            {
                var cfg = JMConfig.Data;
                cfg.host = host;
                cfg.port = port;
                cfg.path = path;
                cfg.preset = "custom";
                JMConfig.Save();
                Reconnect();
                ClosePage();
            }
            else
            {
                Toast("地址格式不正确");
            }
            return;
        }
        else
        {
            _keypad += key;
        }
        RefreshPage();
    }

    static bool ParseAddress(string input, out string host, out int port, out string path)
    {
        host = "";
        port = 8080;
        path = "/ws";
        if (string.IsNullOrEmpty(input))
        {
            return false;
        }
        string s = input.Trim();
        if (s.StartsWith("ws://"))
        {
            s = s.Substring(5);
        }
        int slash = s.IndexOf('/');
        if (slash >= 0)
        {
            path = s.Substring(slash);
            s = s.Substring(0, slash);
        }
        int colon = s.LastIndexOf(':');
        if (colon > 0)
        {
            host = s.Substring(0, colon);
            int p;
            if (int.TryParse(s.Substring(colon + 1), out p))
            {
                port = p;
            }
        }
        else
        {
            host = s;
        }
        return !string.IsNullOrEmpty(host);
    }

    void ClosePage()
    {
        _page = JMPage.None;
        _pageRoot.SetActive(false);
        if (_chipsRoot != null)
        {
            _chipsRoot.SetActive(true);
        }
        _previewing = false;
        _hint.gameObject.SetActive(_lastFrame == null);
        if (_lastFrame != null && _videoTex != null)
        {
            _videoTex.LoadImage(_lastFrame);
        }
    }

    void RefreshPage()
    {
        _pageRoot.SetActive(true);
        if (_chipsRoot != null)
        {
            _chipsRoot.SetActive(false);
        }
        if (_pageList.Count > 0)
        {
            _pageIndex = Mathf.Clamp(_pageIndex, 0, _pageList.Count - 1);
        }
        else
        {
            _pageIndex = 0;
        }
        string title;
        switch (_page)
        {
            case JMPage.Character: title = "人物替换"; break;
            case JMPage.Style: title = "风格切换"; break;
            case JMPage.Gallery: title = "相册"; break;
            case JMPage.Settings: title = "设置"; break;
            case JMPage.Keypad: title = "输入服务器地址"; break;
            case JMPage.Preview: title = "照片预览"; break;
            default: title = ""; break;
        }
        _pageTitle.text = title;

        int perPage = _pageItems.Length;
        int first = 0;
        if (_pageList.Count > perPage)
        {
            first = Mathf.Clamp(_pageIndex - perPage / 2, 0, _pageList.Count - perPage);
        }
        for (int i = 0; i < _pageItems.Length; i++)
        {
            int item = first + i;
            bool visible = item < _pageList.Count;
            _pageItems[i].gameObject.SetActive(visible);
            _pageItemButtons[i].gameObject.SetActive(visible);
            if (!visible)
            {
                continue;
            }
            bool selected = item == _pageIndex;
            string prefix = selected ? "▶ " : "  ";
            _pageItems[i].text = prefix + _pageList[item];
            _pageItems[i].color = selected
                ? new Color(1f, 0.84f, 0.25f, 1f)
                : new Color(0.82f, 0.86f, 0.94f, 1f);
            var rt = _pageItems[i].rectTransform;
            int col = i % _pageColumns;
            int row = i / _pageColumns;
            float cellW = 760f / _pageColumns;
            float cellH = 52f;
            rt.anchoredPosition = new Vector2(-380f + cellW * (col + 0.5f), 130f - row * cellH);
            rt.sizeDelta = new Vector2(cellW - 8f, cellH - 6f);

            var brt = _pageItemButtons[i].rectTransform;
            brt.anchoredPosition = rt.anchoredPosition;
            brt.sizeDelta = rt.sizeDelta;
            var btn = _pageItemButtons[i].GetComponent<Button>();
            btn.onClick.RemoveAllListeners();
            int itemIndex = item;
            btn.onClick.AddListener(() =>
            {
                _pageIndex = itemIndex;
                ConfirmPage();
            });
        }

        if (_page == JMPage.Keypad)
        {
            _pageFooter.text = "当前：" + (_keypad.Length == 0 ? " " : _keypad);
        }
        else if (_page == JMPage.Gallery)
        {
            _pageFooter.text = "共 " + _pageList.Count + " 张 · 确认预览";
        }
        else
        {
            _pageFooter.text = "左摇杆移动 · 扳机确认 · 菜单键返回";
        }
    }

    void RefreshChips()
    {
        string[] labels = { "人物替换", "风格切换", "相册", "设置", "还原" };
        for (int i = 0; i < _chips.Length; i++)
        {
            bool selected = i == _chipIndex;
            _chips[i].text = (selected ? "【" : "") + labels[i] + (selected ? "】" : "");
            _chips[i].color = selected
                ? new Color(1f, 0.84f, 0.25f, 1f)
                : new Color(0.72f, 0.78f, 0.9f, 1f);
        }
    }

    public void DebugOpenChip(int chip)
    {
        _chipIndex = Mathf.Clamp(chip, 0, 3);
        OpenChipPage(_chipIndex);
        RefreshChips();
    }

    public void DebugMove(int delta)
    {
        MovePage(delta);
    }

    public void DebugConfirm()
    {
        ConfirmPage();
    }

    public void DebugClose()
    {
        ClosePage();
    }

    public void OnAndroidMouse(float x, float y, int action)
    {
        _cursorUv = new Vector2(
            Mathf.Clamp01(x / Mathf.Max(1f, Screen.width)),
            Mathf.Clamp01(1f - y / Mathf.Max(1f, Screen.height)));
        if (action == 0 || action == 11)
        {
            ClickAt(new Vector2(x, Screen.height - y));
        }
    }

    public void OnKey(int code)
    {
        switch (code)
        {
            case 19: // up
                _cursorUv.y = Mathf.Clamp01(_cursorUv.y + 0.04f);
                break;
            case 20: // down
                _cursorUv.y = Mathf.Clamp01(_cursorUv.y - 0.04f);
                break;
            case 21: // left
                _cursorUv.x = Mathf.Clamp01(_cursorUv.x - 0.04f);
                break;
            case 22: // right
                _cursorUv.x = Mathf.Clamp01(_cursorUv.x + 0.04f);
                break;
            case 51: // W
                OnNav(0, 1);
                break;
            case 47: // S
                OnNav(0, -1);
                break;
            case 29: // A
                OnNav(-1, 0);
                break;
            case 32: // D
                OnNav(1, 0);
                break;
            case 66: // enter
            case 62: // space
                ClickAt(new Vector2(_cursorUv.x * Screen.width, _cursorUv.y * Screen.height));
                break;
            case 4:  // back
            case 111: // escape
                if (_page != JMPage.None)
                {
                    ClosePage();
                }
                break;
            case 37: // I
                _devPitch = Mathf.Clamp(_devPitch - 5f, -45f, 45f);
                break;
            case 39: // K
                _devPitch = Mathf.Clamp(_devPitch + 5f, -45f, 45f);
                break;
            case 38: // J
                _devYaw = Mathf.Clamp(_devYaw - 5f, -60f, 60f);
                break;
            case 40: // L
                _devYaw = Mathf.Clamp(_devYaw + 5f, -60f, 60f);
                break;
            case 44: // P
                SavePhoto();
                break;
        }
    }

    void OnNav(int dx, int dy)
    {
        if (_page == JMPage.None)
        {
            if (dx < 0)
            {
                _chipIndex = (_chipIndex + 4) % 5;
            }
            else if (dx > 0)
            {
                _chipIndex = (_chipIndex + 1) % 5;
            }
            RefreshChips();
        }
        else if (dx != 0 || dy != 0)
        {
            MovePage(dx != 0 ? dx : dy);
        }
    }

    public bool HandleTouch(float u, float v)
    {
        if (_page == JMPage.None)
        {
            if (v < 0.16f)
            {
                int chip = Mathf.Clamp((int)(u * 5f), 0, 4);
                _chipIndex = chip;
                RefreshChips();
                OpenChipPage(chip);
                return true;
            }
            return false;
        }

        // top-left back button
        if (u < 0.22f && v > 0.78f)
        {
            ClosePage();
            return true;
        }

        // map the touch to the page grid directly (works without an EventSystem ray)
        if (_pageList.Count > 0)
        {
            float canvasX = u * 840f;
            float canvasY = v * 480f;
            float cellW = 760f / Mathf.Max(1, _pageColumns);
            float cellH = 52f;
            int col = Mathf.FloorToInt((canvasX - 40f) / cellW);
            int row = Mathf.RoundToInt((370f - canvasY) / cellH);
            int perPage = _pageItems.Length;
            int first = _pageList.Count > perPage
                ? Mathf.Clamp(_pageIndex - perPage / 2, 0, _pageList.Count - perPage)
                : 0;
            int item = first + row * _pageColumns + col;
            if (col >= 0 && col < _pageColumns && row >= 0 && row < 6 &&
                item >= 0 && item < _pageList.Count)
            {
                _pageIndex = item;
                RefreshPage();
                ConfirmPage();
                return true;
            }
        }
        return false;
    }

    void UpdatePointer()
    {
        var cam = Camera.main;
        if (cam == null || _cursorImage == null)
        {
            return;
        }

        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        Vector3 rpos = Vector3.zero;
        Quaternion rrot = Quaternion.identity;
        bool hasRight = !_isEmulator && right.isValid &&
                        right.TryGetFeatureValue(CommonUsages.devicePosition, out rpos) &&
                        right.TryGetFeatureValue(CommonUsages.deviceRotation, out rrot) &&
                        Vector3.Distance(rpos, cam.transform.position) < 1.2f;
        bool rtrig = false;
        if (hasRight)
        {
            right.TryGetFeatureValue(CommonUsages.triggerButton, out rtrig);
            float trigVal = 0f;
            right.TryGetFeatureValue(CommonUsages.trigger, out trigVal);
            rtrig = rtrig || trigVal > 0.6f;
        }
        if (Time.frameCount % 180 == 0)
        {
            Debug.Log("[JM] right valid=" + right.isValid + " hasRight=" + hasRight +
                      " trig=" + rtrig + " pos=" + rpos);
        }

        if (hasRight)
        {
            Vector3 dir = rrot * Vector3.forward;
            var plane = new Plane(_panelRoot.forward, _panelRoot.position);
            float dist;
            if (plane.Raycast(new Ray(rpos, dir), out dist) && dist > 0f)
            {
                Vector3 hit = rpos + dir * dist;
                Vector3 local = _panelRoot.InverseTransformPoint(hit);
                bool inside = Mathf.Abs(local.x) <= 0.148f && Mathf.Abs(local.y) <= 0.085f;
                Vector2 sp = cam.WorldToScreenPoint(hit);
                SetCursor(sp, inside);
                ShowRay(rpos, hit, inside);
                if (inside && Edge(rtrig, ref _rTrigPrev))
                {
                    ClickAt(sp);
                }
                return;
            }
            ShowRay(rpos, rpos + dir * 2f, false);
            _cursorImage.gameObject.SetActive(false);
            return;
        }

        Vector2 csp = new Vector2(_cursorUv.x * Screen.width, _cursorUv.y * Screen.height);
        SetCursor(csp, true);
        if (_rayLine != null)
        {
            _rayLine.enabled = false;
        }
    }

    void SetCursor(Vector2 screenPoint, bool visible)
    {
        _cursorImage.gameObject.SetActive(visible);
        if (!visible || _canvasRect == null || Camera.main == null)
        {
            return;
        }
        Vector2 local;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _canvasRect, screenPoint, Camera.main, out local))
        {
            _cursorImage.rectTransform.anchoredPosition = local;
        }
    }

    void ShowRay(Vector3 from, Vector3 to, bool hit)
    {
        if (_rayLine == null)
        {
            return;
        }
        _rayLine.enabled = true;
        _rayLine.SetPosition(0, from);
        _rayLine.SetPosition(1, to);
        _rayLine.startColor = hit ? new Color(0.2f, 0.9f, 1f, 0.9f) : new Color(1f, 1f, 1f, 0.25f);
        _rayLine.endColor = hit ? new Color(0.2f, 0.9f, 1f, 0.6f) : new Color(1f, 1f, 1f, 0.1f);
    }

    void ClickAt(Vector2 screenPoint)
    {
        var es = EventSystem.current;
        if (es == null)
        {
            return;
        }
        var ped = new PointerEventData(es) { position = screenPoint };
        var results = new List<RaycastResult>();
        es.RaycastAll(ped, results);
        for (int i = 0; i < results.Count; i++)
        {
            var go = results[i].gameObject;
            if (go.GetComponent<Button>() != null || go.GetComponentInParent<Button>() != null)
            {
                ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerClickHandler);
                Debug.Log("[JM] click " + go.name + " at " + screenPoint);
                return;
            }
        }
        HandleTouch(screenPoint.x / Mathf.Max(1f, Screen.width),
                    screenPoint.y / Mathf.Max(1f, Screen.height));
    }

    public void ResetEffect()
    {
        _effectActive = false;
        _previewing = false;
        _client.StopSession();
        _lastFrame = null;
        _seenCrop = 0;
        _rx.Clear();
        _nextShow = 0f;
        _chipIndex = 4;
        RefreshChips();
        ClosePage();
        SetStatus("原图");
        Toast("已还原");
    }

    void PumpPlayback()
    {
        if (!_effectActive || _videoTex == null)
        {
            return;
        }
        float now = Time.unscaledTime;
        while (_rx.Count > 0)
        {
            var head = _rx.Peek();
            float age = now - head.At;
            if (age < PlayDelay)
            {
                break;
            }
            if (age > PlayMax)
            {
                _rx.Dequeue();
                continue;
            }
            if (now < _nextShow)
            {
                break;
            }
            var f = _rx.Dequeue();
            _lastFrame = f.Jpeg;
            _videoTex.LoadImage(f.Jpeg);
            _hint.gameObject.SetActive(false);
            _nextShow = now + PlayInterval;
            break;
        }
    }

    // ---------------- photos ----------------

    string PhotoDir
    {
        get { return Path.Combine(Application.persistentDataPath, "photos"); }
    }

    void SavePhoto()
    {
        byte[] frame = _effectActive ? _lastFrame : (Capture != null ? Capture.LastCropJpeg : _lastFrame);
        if (frame == null || frame.Length == 0)
        {
            Toast("还没有画面");
            return;
        }
        try
        {
            Directory.CreateDirectory(PhotoDir);
            string file = Path.Combine(PhotoDir, DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".jpg");
            File.WriteAllBytes(file, frame);
            Toast("已保存照片");
        }
        catch (Exception e)
        {
            Debug.LogWarning("[JM] save photo: " + e.Message);
            Toast("保存失败");
        }
    }

    void ScanPhotos()
    {
        _pageList.Clear();
        try
        {
            if (Directory.Exists(PhotoDir))
            {
                var files = Directory.GetFiles(PhotoDir, "*.jpg");
                Array.Sort(files, StringComparer.Ordinal);
                for (int i = files.Length - 1; i >= 0; i--)
                {
                    _pageList.Add(Path.GetFileNameWithoutExtension(files[i]));
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[JM] scan photos: " + e.Message);
        }
    }

    void OpenPhoto(string name)
    {
        if (name == "暂无照片")
        {
            return;
        }
        try
        {
            string file = Path.Combine(PhotoDir, name + ".jpg");
            if (!File.Exists(file))
            {
                Toast("照片不存在");
                return;
            }
            var bytes = File.ReadAllBytes(file);
            if (_videoTex == null)
            {
                _videoTex = new Texture2D(2, 2, TextureFormat.RGB24, false);
            }
            _videoTex.LoadImage(bytes);
            _previewing = true;
            _page = JMPage.Preview;
            _pageList.Clear();
            _pageList.Add("返回实时画面");
            _pageIndex = 0;
            _pageColumns = 1;
            RefreshPage();
            _hint.gameObject.SetActive(false);
            SetStatus("相册预览 · " + name);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[JM] open photo: " + e.Message);
            Toast("打开失败");
        }
    }

    // ---------------- panel / ui ----------------

    void UpdatePanel(float dt)
    {
        var cam = Camera.main;
        if (cam == null)
        {
            return;
        }
        if (WindowMode)
        {
            _panelTargetPos = new Vector3(0f, 0f, 1f);
            _panelTargetRot = Quaternion.identity;
            float kw = 1f - Mathf.Exp(-12f * dt);
            _panelRoot.position = Vector3.Lerp(_panelRoot.position, _panelTargetPos, kw);
            _panelRoot.rotation = Quaternion.Slerp(_panelRoot.rotation, _panelTargetRot, kw);
            return;
        }
        Vector3 targetPos;
        Quaternion targetRot;
        var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        Vector3 lpos = Vector3.zero;
        Quaternion lrot = Quaternion.identity;
        bool hasLeft = !_isEmulator && left.isValid &&
                       left.TryGetFeatureValue(CommonUsages.devicePosition, out lpos) &&
                       left.TryGetFeatureValue(CommonUsages.deviceRotation, out lrot) &&
                       Vector3.Distance(lpos, cam.transform.position) < 1.2f;
        if (Time.frameCount % 180 == 0)
        {
            Debug.Log("[JM] left valid=" + left.isValid + " hasLeft=" + hasLeft +
                      " pos=" + lpos + " rot=" + lrot.eulerAngles);
        }
        if (hasLeft)
        {
            var aimRot = lrot * Quaternion.Euler(_devPitch, _devYaw, 0f);
            targetPos = lpos + aimRot * new Vector3(0f, 0.10f, 0.30f + _zoom);
            targetRot = Quaternion.LookRotation(targetPos - cam.transform.position, Vector3.up);
            if (Capture != null)
            {
                Capture.AimDirection = aimRot * Vector3.forward;
                Capture.AimPoint = lpos + aimRot * Vector3.forward * 1.5f;
                Capture.HasAimPoint = true;
                Capture.HasAim = true;
            }
        }
        else
        {
            if (!_baseSet)
            {
                _baseCamPos = cam.transform.position;
                _baseCamRot = cam.transform.rotation;
                _baseSet = true;
            }
            var devRot = _baseCamRot * Quaternion.Euler(_devPitch, _devYaw, 0f);
            Vector3 fwd = devRot * Vector3.forward;
            Vector3 up = cam.transform.up;
            targetPos = cam.transform.position + cam.transform.forward * (0.45f + _zoom) - up * 0.10f - cam.transform.right * 0.12f;
            targetRot = Quaternion.LookRotation(cam.transform.forward, Vector3.up);
            if (_bodyRoot != null)
            {
                _bodyRoot.position = _baseCamPos + fwd * (0.50f + _zoom) - up * 0.18f;
                _bodyRoot.rotation = devRot;
            }
            if (Capture != null)
            {
                Capture.AimDirection = fwd;
                Capture.AimPoint = _baseCamPos + fwd * 1.5f;
                Capture.HasAimPoint = true;
                Capture.HasAim = false;
            }
        }
        _panelTargetPos = targetPos;
        _panelTargetRot = targetRot;
        float k = 1f - Mathf.Exp(-12f * dt);
        _panelRoot.position = Vector3.Lerp(_panelRoot.position, targetPos, k);
        _panelRoot.rotation = Quaternion.Slerp(_panelRoot.rotation, targetRot, k);
    }

    void UpdateVideo()
    {
        if (_videoTex == null)
        {
            return;
        }
        if (_video.texture != _videoTex)
        {
            _video.texture = _videoTex;
        }
        if (WindowMode)
        {
            float zoom = 1f + Mathf.Max(0f, _zoom) * 0.8f;
            float inv = 1f / zoom;
            _video.uvRect = new Rect((1f - inv) * 0.5f, (1f - inv) * 0.5f, inv, inv);
        }
    }

    void SetStatus(string text)
    {
        if (_status != null)
        {
            _status.text = text;
        }
    }

    void Toast(string text)
    {
        if (_toast == null)
        {
            return;
        }
        _toastText.text = text;
        _toast.SetActive(true);
        _toastUntil = Time.unscaledTime + 2.2f;
    }

    void BuildUI()
    {
        var rootGo = new GameObject("JMPanelRoot");
        rootGo.transform.SetParent(transform, false);
        rootGo.transform.localPosition = Vector3.zero;
        rootGo.transform.localRotation = Quaternion.identity;
        _panelRoot = rootGo.transform;

        var canvasGo = new GameObject("JMPanel", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        canvasGo.transform.SetParent(_panelRoot, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;
        var canvasRt = canvasGo.GetComponent<RectTransform>();
        canvasRt.sizeDelta = new Vector2(840f, 480f);
        canvasGo.transform.localScale = Vector3.one * (WindowMode ? 0.001f : 0.00035f);
        canvasGo.transform.localPosition = Vector3.zero;
        _canvasRect = canvasRt;
        canvasGo.AddComponent<GraphicRaycaster>();
        if (FindObjectOfType<EventSystem>() == null)
        {
            var es = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            es.transform.SetParent(transform, false);
        }

        var bg = NewImage(canvasGo.transform, "BG", new Color(0.02f, 0.03f, 0.06f, 0.96f));
        Stretch(bg.rectTransform);

        var videoGo = new GameObject("Video", typeof(RectTransform));
        videoGo.transform.SetParent(canvasGo.transform, false);
        _video = videoGo.AddComponent<RawImage>();
        _video.color = Color.white;
        var vrt = _video.rectTransform;
        vrt.anchorMin = Vector2.zero;
        vrt.anchorMax = Vector2.one;
        vrt.offsetMin = new Vector2(0f, 66f);
        vrt.offsetMax = Vector2.zero;

        _videoTex = new Texture2D(2, 2, TextureFormat.RGB24, false);
        var clear = new Color32[4];
        for (int i = 0; i < clear.Length; i++)
        {
            clear[i] = new Color32(18, 24, 38, 255);
        }
        _videoTex.SetPixels32(clear);
        _videoTex.Apply();
        _video.texture = _videoTex;

        _hint = NewText(canvasGo.transform, "Hint", 26, TextAnchor.MiddleCenter);
        Stretch(_hint.rectTransform);
        _hint.text = "等待画面…";
        _hint.color = new Color(0.65f, 0.7f, 0.85f, 0.9f);

        _status = NewText(canvasGo.transform, "Status", 20, TextAnchor.UpperLeft);
        var srt = _status.rectTransform;
        srt.anchorMin = new Vector2(0f, 1f);
        srt.anchorMax = new Vector2(1f, 1f);
        srt.pivot = new Vector2(0.5f, 1f);
        srt.offsetMin = new Vector2(16f, -46f);
        srt.offsetMax = new Vector2(-16f, -6f);
        _status.text = "● 未连接";
        _status.color = new Color(0.75f, 0.8f, 0.9f, 1f);

        var titleText = NewText(canvasGo.transform, "Title", 20, TextAnchor.UpperCenter);
        var titleRt = titleText.rectTransform;
        titleRt.anchorMin = new Vector2(0f, 1f);
        titleRt.anchorMax = new Vector2(1f, 1f);
        titleRt.pivot = new Vector2(0.5f, 1f);
        titleRt.offsetMin = new Vector2(0f, -42f);
        titleRt.offsetMax = new Vector2(0f, -8f);
        titleText.text = "魔法屏幕 · 左手虚拟摄像机";
        titleText.color = new Color(0.45f, 0.86f, 1f, 1f);

        _sourceText = NewText(canvasGo.transform, "Source", 16, TextAnchor.UpperRight);
        var srcRt = _sourceText.rectTransform;
        srcRt.anchorMin = new Vector2(1f, 1f);
        srcRt.anchorMax = new Vector2(1f, 1f);
        srcRt.pivot = new Vector2(1f, 1f);
        srcRt.anchoredPosition = new Vector2(-12f, -8f);
        srcRt.sizeDelta = new Vector2(260f, 26f);
        _sourceText.color = new Color(0.6f, 0.66f, 0.78f, 0.9f);

        var chipsGo = new GameObject("Chips", typeof(RectTransform));
        _chipsRoot = chipsGo;
        chipsGo.transform.SetParent(canvasGo.transform, false);
        var crt = chipsGo.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(0f, 0f);
        crt.anchorMax = new Vector2(1f, 0f);
        crt.pivot = new Vector2(0.5f, 0f);
        crt.offsetMin = Vector2.zero;
        crt.offsetMax = new Vector2(0f, 62f);
        _chips = new Text[5];
        _chipButtons = new Image[5];
        for (int i = 0; i < 5; i++)
        {
            var btnImg = NewImage(chipsGo.transform, "ChipBtn" + i, new Color(0f, 0f, 0f, 0f));
            var brt = btnImg.rectTransform;
            brt.anchorMin = new Vector2(i * 0.2f, 0f);
            brt.anchorMax = new Vector2((i + 1) * 0.2f, 1f);
            brt.offsetMin = new Vector2(4f, 6f);
            brt.offsetMax = new Vector2(-4f, -6f);
            btnImg.raycastTarget = true;
            var btn = btnImg.gameObject.AddComponent<Button>();
            btn.targetGraphic = btnImg;
            int idx = i;
            btn.onClick.AddListener(() =>
            {
                _chipIndex = idx;
                RefreshChips();
                OpenChipPage(idx);
            });
            _chipButtons[i] = btnImg;

            var t = NewText(chipsGo.transform, "Chip" + i, 22, TextAnchor.MiddleCenter);
            var rt = t.rectTransform;
            rt.anchorMin = new Vector2(i * 0.2f, 0f);
            rt.anchorMax = new Vector2((i + 1) * 0.2f, 1f);
            rt.offsetMin = new Vector2(4f, 6f);
            rt.offsetMax = new Vector2(-4f, -6f);
            _chips[i] = t;
        }
        RefreshChips();

        string model = (SystemInfo.deviceModel ?? "").ToLowerInvariant();
        if (Application.isEditor || model.Contains("sdk") || model.Contains("swan") || model.Contains("x86"))
        {
            var debugHint = NewText(canvasGo.transform, "DebugHint", 14, TextAnchor.LowerRight);
            var dhrt = debugHint.rectTransform;
            dhrt.anchorMin = new Vector2(1f, 0f);
            dhrt.anchorMax = new Vector2(1f, 0f);
            dhrt.pivot = new Vector2(1f, 0f);
            dhrt.anchoredPosition = new Vector2(-8f, 66f);
            dhrt.sizeDelta = new Vector2(560f, 22f);
            debugHint.text = "方向键光标 · Enter 点击 · Esc 返回 · IJKL 转镜头";
            debugHint.color = new Color(0.55f, 0.6f, 0.7f, 0.85f);
        }

        // page overlay
        var pageBg = NewImage(canvasGo.transform, "Page", new Color(0.03f, 0.04f, 0.08f, 0.985f));
        _pageRoot = pageBg.gameObject;
        Stretch(pageBg.rectTransform);
        _pageTitle = NewText(_pageRoot.transform, "Title", 30, TextAnchor.MiddleCenter);
        var trt = _pageTitle.rectTransform;
        trt.anchorMin = new Vector2(0f, 1f);
        trt.anchorMax = new Vector2(1f, 1f);
        trt.pivot = new Vector2(0.5f, 1f);
        trt.offsetMin = new Vector2(0f, -66f);
        trt.offsetMax = new Vector2(0f, -8f);
        _pageTitle.color = new Color(1f, 0.85f, 0.3f, 1f);

        _pageItems = new Text[20];
        _pageItemButtons = new Image[20];
        for (int i = 0; i < _pageItems.Length; i++)
        {
            var btnImg = NewImage(_pageRoot.transform, "ItemBtn" + i, new Color(0f, 0f, 0f, 0f));
            var brt = btnImg.rectTransform;
            brt.anchorMin = new Vector2(0.5f, 0.5f);
            brt.anchorMax = new Vector2(0.5f, 0.5f);
            brt.pivot = new Vector2(0.5f, 0.5f);
            btnImg.raycastTarget = true;
            var btn = btnImg.gameObject.AddComponent<Button>();
            btn.targetGraphic = btnImg;
            _pageItemButtons[i] = btnImg;

            var t = NewText(_pageRoot.transform, "Item" + i, 23, TextAnchor.MiddleCenter);
            var rt = t.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            _pageItems[i] = t;
            t.gameObject.SetActive(false);
            btnImg.gameObject.SetActive(false);
        }

        _pageFooter = NewText(_pageRoot.transform, "Footer", 19, TextAnchor.MiddleCenter);
        var frt = _pageFooter.rectTransform;
        frt.anchorMin = new Vector2(0f, 0f);
        frt.anchorMax = new Vector2(1f, 0f);
        frt.pivot = new Vector2(0.5f, 0f);
        frt.offsetMin = new Vector2(0f, 8f);
        frt.offsetMax = new Vector2(0f, 56f);
        _pageFooter.color = new Color(0.62f, 0.68f, 0.8f, 1f);

        var backImg = NewImage(_pageRoot.transform, "BackBtn", new Color(0.12f, 0.16f, 0.24f, 0.95f));
        var backRt = backImg.rectTransform;
        backRt.anchorMin = new Vector2(0f, 1f);
        backRt.anchorMax = new Vector2(0f, 1f);
        backRt.pivot = new Vector2(0f, 1f);
        backRt.anchoredPosition = new Vector2(18f, -14f);
        backRt.sizeDelta = new Vector2(132f, 46f);
        backImg.raycastTarget = true;
        var backBtn = backImg.gameObject.AddComponent<Button>();
        backBtn.targetGraphic = backImg;
        backBtn.onClick.AddListener(ClosePage);
        var backText = NewText(backImg.transform, "BackText", 21, TextAnchor.MiddleCenter);
        Stretch(backText.rectTransform);
        backText.text = "← 返回";
        backText.color = new Color(0.85f, 0.9f, 1f, 1f);

        _pageRoot.SetActive(false);

        // toast
        var toastBg = NewImage(canvasGo.transform, "Toast", new Color(0.08f, 0.1f, 0.16f, 0.95f));
        _toast = toastBg.gameObject;
        var tort = toastBg.rectTransform;
        tort.anchorMin = new Vector2(0.5f, 1f);
        tort.anchorMax = new Vector2(0.5f, 1f);
        tort.pivot = new Vector2(0.5f, 1f);
        tort.anchoredPosition = new Vector2(0f, -54f);
        tort.sizeDelta = new Vector2(520f, 48f);
        _toastText = NewText(_toast.transform, "ToastText", 21, TextAnchor.MiddleCenter);
        Stretch(_toastText.rectTransform);
        _toastText.color = new Color(1f, 0.95f, 0.7f, 1f);
        _toast.SetActive(false);

        _cursorImage = NewImage(canvasGo.transform, "Cursor", new Color(0.2f, 0.9f, 1f, 0.9f));
        var cursorRt = _cursorImage.rectTransform;
        cursorRt.anchorMin = new Vector2(0.5f, 0.5f);
        cursorRt.anchorMax = new Vector2(0.5f, 0.5f);
        cursorRt.pivot = new Vector2(0.5f, 0.5f);
        cursorRt.sizeDelta = new Vector2(18f, 18f);
        _cursorImage.raycastTarget = false;
        _cursorImage.gameObject.SetActive(false);

        var lineGo = new GameObject("RightRay");
        lineGo.transform.SetParent(transform, false);
        _rayLine = lineGo.AddComponent<LineRenderer>();
        _rayLine.useWorldSpace = true;
        _rayLine.positionCount = 2;
        _rayLine.startWidth = 0.003f;
        _rayLine.endWidth = 0.002f;
        _rayLine.startColor = new Color(0.2f, 0.9f, 1f, 0.85f);
        _rayLine.endColor = new Color(0.2f, 0.9f, 1f, 0.25f);
        var lineShader = Shader.Find("Sprites/Default");
        if (lineShader == null)
        {
            lineShader = Shader.Find("Unlit/Color");
        }
        if (lineShader != null)
        {
            _rayLine.material = new Material(lineShader);
        }
        _rayLine.enabled = false;

        _panelRoot.position = new Vector3(0f, WindowMode ? 0f : 1.55f, WindowMode ? 1f : 1.0f);
        _panelRoot.rotation = Quaternion.identity;
    }

    void BuildBodySimple()
    {
        var dark = MakeMat(new Color(0.07f, 0.07f, 0.09f));
        var mid = MakeMat(new Color(0.15f, 0.16f, 0.19f));
        if (dark == null)
        {
            return;
        }

        var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        body.name = "Body";
        body.transform.SetParent(_bodyRoot, false);
        body.transform.localPosition = new Vector3(0f, 0f, 0.05f);
        body.transform.localScale = new Vector3(0.10f, 0.06f, 0.12f);
        body.GetComponent<Renderer>().sharedMaterial = dark;
        Destroy(body.GetComponent<Collider>());

        if (mid == null)
        {
            return;
        }
        var lens = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        lens.name = "Lens";
        lens.transform.SetParent(_bodyRoot, false);
        lens.transform.localPosition = new Vector3(0f, 0.01f, 0.12f);
        lens.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        lens.transform.localScale = new Vector3(0.05f, 0.02f, 0.05f);
        lens.GetComponent<Renderer>().sharedMaterial = mid;
        Destroy(lens.GetComponent<Collider>());
    }

    void BuildCamcorderBody()
    {
        var dark = MakeMat(new Color(0.07f, 0.07f, 0.09f));
        var mid = MakeMat(new Color(0.16f, 0.17f, 0.2f));
        var glass = MakeMat(new Color(0.02f, 0.03f, 0.06f));

        var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        body.name = "CamBody";
        body.transform.SetParent(_deviceRoot, false);
        body.transform.localPosition = new Vector3(0f, 0f, 0.06f);
        body.transform.localScale = new Vector3(0.10f, 0.08f, 0.16f);
        body.GetComponent<Renderer>().sharedMaterial = dark;
        Destroy(body.GetComponent<Collider>());

        var lens = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        lens.name = "CamLens";
        lens.transform.SetParent(_deviceRoot, false);
        lens.transform.localPosition = new Vector3(0f, 0.01f, 0.15f);
        lens.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        lens.transform.localScale = new Vector3(0.07f, 0.03f, 0.07f);
        lens.GetComponent<Renderer>().sharedMaterial = mid;
        Destroy(lens.GetComponent<Collider>());

        var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        ring.name = "CamGlass";
        ring.transform.SetParent(_deviceRoot, false);
        ring.transform.localPosition = new Vector3(0f, 0.01f, 0.185f);
        ring.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        ring.transform.localScale = new Vector3(0.055f, 0.005f, 0.055f);
        ring.GetComponent<Renderer>().sharedMaterial = glass;
        Destroy(ring.GetComponent<Collider>());

        var bezel = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bezel.name = "ScreenBezel";
        bezel.transform.SetParent(_deviceRoot, false);
        bezel.transform.localPosition = new Vector3(0f, 0.10f, 0.005f);
        bezel.transform.localScale = new Vector3(0.46f, 0.28f, 0.012f);
        bezel.GetComponent<Renderer>().sharedMaterial = dark;
        Destroy(bezel.GetComponent<Collider>());
    }

    Material MakeMat(Color color)
    {
        Shader sh = Shader.Find("Unlit/Color");
        if (sh == null)
        {
            sh = Shader.Find("Universal Render Pipeline/Unlit");
        }
        if (sh == null)
        {
            sh = Shader.Find("Standard");
        }
        if (sh == null)
        {
            return null;
        }
        var mat = new Material(sh);
        if (mat.HasProperty("_Color"))
        {
            mat.color = color;
        }
        return mat;
    }

    Image NewImage(Transform parent, string name, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    Text NewText(Transform parent, string name, int size, TextAnchor anchor)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<Text>();
        t.font = _font;
        t.fontSize = size;
        t.alignment = anchor;
        t.color = Color.white;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        return t;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
