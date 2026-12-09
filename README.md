# 魔法屏幕 · Magic Mirror（Unity MR）

PICO MR 应用：**真实相机画面 + 左手虚拟摄像机 + AI 实时转化**。

戴上 PICO 后，视野里是真实世界；左手像举着一台带屏幕的摄像机，屏幕显示摄像机取景画面经 AI 转化后的结果。右手柄是射线指针，用来点菜单。

## 功能

- **MR 真实画面**：PICO CameraPack 读取头显相机，铺满整个视野
- **左手虚拟摄像机**：左手柄朝向决定取景，从头显相机画面里裁剪 16:9 的一块
- **AI 转化**：4 个角色替换（黑西装少年 / 古装白衣 / 动漫长发 / 红围巾萌娃）、2 种风格（像素风 / 动漫风）
- **原图启动**：启动时无 AI 效果；点「人物替换」或「风格切换」才开始转化
- **还原**：底部「还原」一键停止 AI、回到原图
- **右手射线**：指向屏幕出现光标，右扳机点击菜单/返回/设置项
- **拍照/相册**：左扳机快门，照片保存在 `Application.persistentDataPath/photos`
- **设置**：服务器地址、分辨率、画质、步数、虚拟键盘手动输入

## 界面截图（PICO 模拟器）

模拟器里没有真实相机，应用用内置人物测试视频代替透视画面：整个视野是人物视频，左手小屏幕从背景中按朝向裁剪一块，再显示 AI 转化结果。真机使用 PICO CameraPack 的真实相机，逻辑相同。

### 风格切换 · 动漫风

| 全景 | 近景 |
| --- | --- |
| ![](docs/screenshots/01-style-anime.png) | ![](docs/screenshots/02-style-anime-close.png) |

### 人物替换

| 黑西装少年 | 红围巾萌娃 |
| --- | --- |
| ![](docs/screenshots/04-character-blackhair.png) | ![](docs/screenshots/05-character-redscarf.png) |

### 菜单

| 风格切换页 | 人物替换页 |
| --- | --- |
| ![](docs/screenshots/03-style-menu.png) | ![](docs/screenshots/06-character-menu.png) |

> 说明：截图中的背景餐厅视频是模拟器测试素材，用于在没有 PICO 相机时验证「背景 → 小屏幕裁剪 → AI 转化」链路；仓库不包含测试视频帧。真机运行时背景是头显透视相机。

## 技术栈

- Unity 2022.3.62f3c1
- PICO Unity Integration SDK 6.2.0（`com.bytedance.pico.xr`，含 Camera Pack，需自行放入 `Packages/`）
- PICO SpatialAdapter 6.2.0（`com.bytedance.pico.spatialadapter`，需自行放入 `Packages/`）
- Android：IL2CPP / ARM64 / Vulkan+GLES3，minSdk 29，targetSdk 33
- 流媒体：WebSocket（`System.Net.WebSockets.ClientWebSocket`）+ MJPEG

## 目录

| 路径 | 作用 |
| --- | --- |
| `Assets/Scenes/MainXR.unity` | MR 主场景（构建用） |
| `Assets/Editor/JMUnitySetup.cs` | 一键配置 XR/PICO、生成场景、打 APK |
| `Assets/Scripts/JMAppController.cs` | UI、菜单、左手跟随、右手射线、拍照/相册/设置 |
| `Assets/Scripts/JMCameraCapture.cs` | 相机取帧 → 按左手朝向裁剪 → JPEG 上行 |
| `Assets/Scripts/JMStreamClient.cs` | WebSocket 客户端，收发 JPEG，180ms 平滑播放 |
| `Assets/Scripts/JMCharacterLibrary.cs` | 4 个角色与 2 个风格的提示词、参考图 |
| `Assets/Scripts/JMConfig.cs` | 服务器/分辨率/画质配置 |
| `Assets/Scripts/JMXRMode.cs` | 视频透视（see-through）开关 |
| `Assets/Resources/Refs/char*.bytes` | 角色参考图（JPEG 原始字节） |
| `Assets/Resources/Fonts/NotoSansSC-Regular.otf` | 中文字体（SIL OFL） |

## 依赖包（重要）

仓库不包含 PICO 官方 SDK（约 318MB，避免仓库过大）：

- `Packages/com.bytedance.pico.xr` ← PICO Unity Integration SDK 6.2.0
- `Packages/com.bytedance.pico.spatialadapter` ← PICO SpatialAdapter 6.2.0

`Packages/manifest.json` 已按本地路径引用这两个目录；把它们放回 `Packages/` 后即可打开工程。

## 构建

前置：

- Unity 2022.3.62f3c1（需 Android Build Support）
- JDK 11
- Android SDK Platform 33 / Build-Tools 33.0.2
- Android NDK 23.1.7779620（r23b）
- 在 Unity 的 External Tools 里配置好上述路径（`JMUnitySetup.cs` 里也有对应路径设置，可按自己的安装位置修改）

步骤：

1. 用 Unity 打开本工程
2. 打开 `Assets/Scenes/MainXR.unity`
3. 菜单 `MagicMirror → Build APK`，或命令行：

```bash
Unity.exe -batchmode -nographics -quit \
  -projectPath "<工程路径>" \
  -executeMethod JMUnitySetup.BuildAPK \
  -logFile build.log
```

4. 产物：`Builds/MagicMirror.apk`

## 运行

1. `adb install -r Builds/MagicMirror.apk`
2. 从 PICO 应用列表启动 **Magic Mirror**（不要用 adb am start）
3. 首次启动允许**相机权限**

## 操作

| 操作 | 功能 |
| --- | --- |
| 左手柄朝向 | 虚拟摄像机取景方向 |
| 左扳机 | 快门 / 拍照 |
| 左手菜单键 | 返回 |
| 右手柄射线 | 指向屏幕，出现光标 |
| 右扳机 | 点击菜单 / 返回 / 设置项 |
| 右手菜单键 | 返回 |
| 页面左上角「← 返回」 | 返回上一级 |
| 底部「还原」 | 立即停止 AI，回到原图 |

模拟器（没有真实手柄/相机时）：

- `I/J/K/L`：转动虚拟摄像机
- 方向键：移动光标；`Enter`：点击；`Esc`：返回；`P`：拍照

## 服务器配置

设置页提供两个预设和手动输入，默认是占位地址：

- 预设 1：`192.168.1.100:8080`
- 预设 2：`192.168.1.101:8080`

请改成你自己的流媒体服务地址；协议为 WebSocket + MJPEG：

- 上行：`{"type":"start",...}` + `{"type":"frame_meta","seq":N}` + JPEG
- 下行：JPEG 帧
- 角色替换通过 `ref_image`（data URL）传递参考图，`detection_mode=off`

## 说明

- 仓库不包含测试视频帧；模拟器上没有 PICO 相机时不会出画面，真机才会读取真实相机
- 启动默认原图，选择人物/风格后才开始 AI 转化；「还原」随时清除
- 第三方组件（PICO SDK、SpatialAdapter、Noto Sans SC）遵循各自许可证；Noto Sans SC 为 SIL Open Font License
