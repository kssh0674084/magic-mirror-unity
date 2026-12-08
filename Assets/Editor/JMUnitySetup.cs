using System.Collections.Generic;
using System.IO;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;
using ByteDance.PICO.CameraPack;
using ByteDance.PICO.SpatialAdapter;
using ByteDance.PICO.XR;

public static class JMUnitySetup
{
    const string ScenePath = "Assets/Scenes/Main.unity";
    const string XRScenePath = "Assets/Scenes/MainXR.unity";
    const string ManifestPath = "Assets/Plugins/Android/AndroidManifest.xml";

    [MenuItem("MagicMirror/Setup Project")]
    public static void SetupOnly()
    {
        ConfigureXR();
        ConfigurePICO();
        ConfigurePlayer();
        CreateManifest();
        CreateXRScene();
        AssetDatabase.SaveAssets();
        Debug.Log("[JM] setup done");
    }

    [MenuItem("MagicMirror/Build APK")]
    public static void BuildAPK()
    {
        SetupOnly();
        Directory.CreateDirectory("Builds");
        var opts = new BuildPlayerOptions
        {
            scenes = new[] { XRScenePath },
            locationPathName = "Builds/MagicMirror.apk",
            target = BuildTarget.Android,
            options = BuildOptions.Development
        };
        BuildReport report = BuildPipeline.BuildPlayer(opts);
        Debug.Log("[JM] build result=" + report.summary.result + " errors=" + report.summary.totalErrors);
        if (report.summary.result != BuildResult.Succeeded)
        {
            EditorApplication.Exit(1);
        }
    }

    [MenuItem("MagicMirror/Build Desktop")]
    public static void BuildDesktop()
    {
        CreateDesktopScene();
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
        {
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64);
        }
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
        Directory.CreateDirectory("Builds");
        const string saDll = "Packages/com.bytedance.pico.spatialadapter/Scripts/Standalone/ByteDance.PICO.SpatialAdapter.Runtime.dll";
        var saImporter = AssetImporter.GetAtPath(saDll) as PluginImporter;
        bool hadWin64 = true, hadWin = true;
        if (saImporter != null)
        {
            hadWin64 = saImporter.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows64);
            hadWin = saImporter.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows);
            saImporter.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows64, false);
            saImporter.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows, false);
            saImporter.SaveAndReimport();
        }
        var opts = new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Scenes/Desktop.unity" },
            locationPathName = "Builds/MagicMirror.exe",
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.Development
        };
        BuildReport report = BuildPipeline.BuildPlayer(opts);
        if (saImporter != null)
        {
            saImporter.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows64, hadWin64);
            saImporter.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows, hadWin);
            saImporter.SaveAndReimport();
        }
        Debug.Log("[JM] desktop build=" + report.summary.result + " errors=" + report.summary.totalErrors);
        if (report.summary.result != BuildResult.Succeeded)
        {
            EditorApplication.Exit(1);
        }
    }

    static void CreateXRScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var camPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Packages/com.bytedance.pico.xr/CameraPack/Prefabs/PXRCamTextureManager.prefab");
        GameObject camGo = camPrefab != null ? (GameObject)PrefabUtility.InstantiatePrefab(camPrefab) : null;
        PXR_CamTextureManager camMgr = camGo != null ? camGo.GetComponentInChildren<PXR_CamTextureManager>(true) : null;
        if (camMgr != null)
        {
            camMgr.AutoOpen = true;
            camMgr.Resolution = new Vector2Int(840, 480);
            EditorUtility.SetDirty(camMgr);
            Debug.Log("[JM] XR camera pack ready resolution=" + camMgr.Resolution);
        }

        var rigGo = new GameObject("JMCameraRig");
        var xrOrigin = rigGo.AddComponent<XROrigin>();
        var mainCamGo = new GameObject("Main Camera");
        mainCamGo.tag = "MainCamera";
        mainCamGo.transform.SetParent(rigGo.transform, false);
        mainCamGo.transform.localPosition = new Vector3(0f, 1.6f, 0f);
        var mainCam = mainCamGo.AddComponent<Camera>();
        mainCam.clearFlags = CameraClearFlags.SolidColor;
        mainCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        mainCam.nearClipPlane = 0.05f;
        mainCam.farClipPlane = 100f;
        mainCam.fieldOfView = 60f;
        mainCamGo.AddComponent<AudioListener>();
        mainCamGo.AddComponent<JMHeadTrack>();
        xrOrigin.Camera = mainCam;
        xrOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
        rigGo.AddComponent<PXR_Manager>();
        rigGo.AddComponent<JMXRMode>();
        var backdrop = mainCamGo.AddComponent<JMBackdrop>();
        backdrop.Cam = camMgr;
        backdrop.TargetCamera = mainCam;
        EditorUtility.SetDirty(xrOrigin);

        var appGo = new GameObject("JMApp");
        var capture = appGo.AddComponent<JMCameraCapture>();
        capture.Cam = camMgr;
        var app = appGo.AddComponent<JMAppController>();
        app.Cam = camMgr;
        app.Capture = capture;
        app.WindowMode = false;
        appGo.AddComponent<JMPointerDebug>();
        var androidTouch = appGo.AddComponent<JMAndroidTouch>();
        androidTouch.App = app;

        Directory.CreateDirectory("Assets/Scenes");
        EditorSceneManager.SaveScene(scene, XRScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(XRScenePath, true) };
        AssetDatabase.SaveAssets();
        Debug.Log("[JM] XR scene saved " + XRScenePath);
    }

    static void CreateDesktopScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var camPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Packages/com.bytedance.pico.xr/CameraPack/Prefabs/PXRCamTextureManager.prefab");
        GameObject camGo = camPrefab != null ? (GameObject)PrefabUtility.InstantiatePrefab(camPrefab) : null;
        PXR_CamTextureManager camMgr = camGo != null ? camGo.GetComponentInChildren<PXR_CamTextureManager>(true) : null;
        if (camMgr != null)
        {
            camMgr.AutoOpen = false;
            EditorUtility.SetDirty(camMgr);
        }

        var rigGo = new GameObject("JMCameraRig");
        var xrOrigin = rigGo.AddComponent<XROrigin>();
        var mainCamGo = new GameObject("Main Camera");
        mainCamGo.tag = "MainCamera";
        mainCamGo.transform.SetParent(rigGo.transform, false);
        var mainCam = mainCamGo.AddComponent<Camera>();
        mainCam.clearFlags = CameraClearFlags.SolidColor;
        mainCam.backgroundColor = new Color(0.04f, 0.05f, 0.08f, 1f);
        mainCam.orthographic = true;
        mainCam.orthographicSize = 0.24f;
        mainCam.nearClipPlane = 0.01f;
        mainCam.farClipPlane = 100f;
        mainCamGo.AddComponent<AudioListener>();
        xrOrigin.Camera = mainCam;
        EditorUtility.SetDirty(xrOrigin);

        var appGo = new GameObject("JMApp");
        var capture = appGo.AddComponent<JMCameraCapture>();
        capture.Cam = camMgr;
        var app = appGo.AddComponent<JMAppController>();
        app.Cam = camMgr;
        app.Capture = capture;
        appGo.AddComponent<JMPointerDebug>();
        var shot = appGo.AddComponent<JMScreenshot>();
        shot.App = app;

        Directory.CreateDirectory("Assets/Scenes");
        EditorSceneManager.SaveScene(scene, "Assets/Scenes/Desktop.unity");
        AssetDatabase.SaveAssets();
        Debug.Log("[JM] desktop scene saved");
    }

    static void ConfigureXR()
    {
        Directory.CreateDirectory("Assets/XR");
        var perTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(
            "Assets/XR/SettingsPerBuildTarget.asset");
        if (perTarget == null)
        {
            perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            AssetDatabase.CreateAsset(perTarget, "Assets/XR/SettingsPerBuildTarget.asset");
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
        }
        if (!perTarget.HasSettingsForBuildTarget(BuildTargetGroup.Android))
        {
            perTarget.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Android);
        }
        if (!perTarget.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android))
        {
            perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
        }
        var general = perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
        if (general != null && general.Manager != null)
        {
            bool assigned = XRPackageMetadataStore.AssignLoader(
                general.Manager, "ByteDance.PICO.XR.PXR_Loader", BuildTargetGroup.Android);
            general.InitManagerOnStart = true;
            EditorUtility.SetDirty(general);
            Debug.Log("[JM] PICO loader assigned=" + assigned);
        }
        AssetDatabase.SaveAssets();
    }

    static void ConfigurePICO()
    {
        var ps = PXR_Settings.GetSettings();
        if (ps == null)
        {
            Directory.CreateDirectory("Assets/Resources");
            ps = ScriptableObject.CreateInstance<PXR_Settings>();
            AssetDatabase.CreateAsset(ps, "Assets/Resources/PXR_Settings.asset");
            EditorBuildSettings.AddConfigObject("ByteDance.PICO.XR.Settings", ps, true);
        }
        ps.appMode = PXR_Settings.AppMode.XR;
        EditorUtility.SetDirty(ps);

        var cfg = PXR_ProjectSetting.GetProjectConfig();
        cfg.isSpatialAdapter = false;
        EditorUtility.SetDirty(cfg);
        AssetDatabase.SaveAssets();
        Debug.Log("[JM] PICO app mode XR, isSpatialAdapter=" + cfg.isSpatialAdapter);
    }

    static void ConfigurePlayer()
    {
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
        {
            bool switched = EditorUserBuildSettings.SwitchActiveBuildTarget(
                BuildTargetGroup.Android, BuildTarget.Android);
            Debug.Log("[JM] switched active target to Android: " + switched);
        }
        AndroidExternalToolsSettings.jdkRootPath = "E:/tools/jdk11";
        AndroidExternalToolsSettings.sdkRootPath = "E:/AndroidSdkUnity";
        AndroidExternalToolsSettings.ndkRootPath = "E:/AndroidSdkUnity/ndk/23.1.7779620";
        Debug.Log("[JM] external tools: JDK11 + E:/AndroidSdkUnity + NDK r23b");
        PlayerSettings.productName = "Magic Mirror";
        PlayerSettings.companyName = "MagicMirror";
        PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.videostream.magicmirror");
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel33;
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android,
            new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 });
        Debug.Log("[JM] android graphics APIs: " +
                  string.Join(",", PlayerSettings.GetGraphicsAPIs(BuildTarget.Android)));
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.Android.forceInternetPermission = true;
        string defines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
        if (defines.Contains("PICO_MS_SDK"))
        {
            var list = new List<string>(defines.Split(new[] { ';' }, System.StringSplitOptions.RemoveEmptyEntries));
            list.Remove("PICO_MS_SDK");
            defines = string.Join(";", list);
            PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, defines);
            Debug.Log("[JM] PICO_MS_SDK removed for XR mode: " + defines);
        }

        var settingsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
        if (settingsAssets.Length > 0)
        {
            var so = new SerializedObject(settingsAssets[0]);
            var inputProp = so.FindProperty("activeInputHandler");
            if (inputProp != null && inputProp.intValue != 2)
            {
                inputProp.intValue = 2;
                so.ApplyModifiedProperties();
                Debug.Log("[JM] active input handler -> Both");
            }
        }
        AssetDatabase.SaveAssets();
    }

    static void CreateManifest()
    {
        Directory.CreateDirectory("Assets/Plugins/Android");
        if (!File.Exists(ManifestPath))
        {
            File.WriteAllText(ManifestPath, @"<?xml version=""1.0"" encoding=""utf-8""?>
<manifest
    xmlns:android=""http://schemas.android.com/apk/res/android""
    xmlns:tools=""http://schemas.android.com/tools"">
    <uses-permission android:name=""android.permission.CAMERA"" />
    <uses-permission android:name=""android.permission.INTERNET"" />
    <application>
        <activity android:name=""com.unity3d.player.UnityPlayerActivity""
                  android:theme=""@style/UnityThemeSelector"">
            <intent-filter>
                <action android:name=""android.intent.action.MAIN"" />
                <category android:name=""android.intent.category.LAUNCHER"" />
            </intent-filter>
            <meta-data android:name=""unityplayer.UnityActivity"" android:value=""true"" />
        </activity>
    </application>
</manifest>
");
            AssetDatabase.Refresh();
        }
    }

    static void CreateScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // SpatialAdapter's own exporter assembly (which normally injects the manifest metadata and
        // adds this runtime object) needs the USD/GLTF packages, so it never compiles here.
        // Set the runtime up by hand instead.
        Directory.CreateDirectory("Assets/Settings");
        const string cfgPath = "Assets/Settings/JMSpatialCameraConfiguration.asset";
        var spatialCfg = AssetDatabase.LoadAssetAtPath<SpatialCameraConfiguration>(cfgPath);
        if (spatialCfg == null)
        {
            spatialCfg = ScriptableObject.CreateInstance<SpatialCameraConfiguration>();
            AssetDatabase.CreateAsset(spatialCfg, cfgPath);
        }
        spatialCfg.mode = SpatialCamera.CameraMode.Constrained;
        spatialCfg.outputDimensions = new Vector3(1.6f, 0.9f, 0.04f);
        EditorUtility.SetDirty(spatialCfg);

        const string resDataPath = "Assets/Settings/JMSpatialResourceData.asset";
        var resData = AssetDatabase.LoadAssetAtPath<SpatialAdapterResourceData>(resDataPath);
        if (resData == null)
        {
            resData = ScriptableObject.CreateInstance<SpatialAdapterResourceData>();
            AssetDatabase.CreateAsset(resData, resDataPath);
        }
        resData.SpatialEngineBundlePath = string.Empty;
        resData.DefaultSpatialCameraConfiguration = spatialCfg;
        EditorUtility.SetDirty(resData);

        var runtimeGo = new GameObject("SpatialAdapterRuntime");
        var adapterRuntime = runtimeGo.AddComponent<SpatialAdapterRuntime>();
        adapterRuntime.EnableSpatialAdapter = false;
        adapterRuntime.EnableRendering = true;
        adapterRuntime.autoCreateSpatialCamera = false;
        adapterRuntime.resourceData = resData;
        runtimeGo.AddComponent<JMSpatialBoot>();
        EditorUtility.SetDirty(adapterRuntime);
        Debug.Log("[JM] SpatialAdapterRuntime added enabled=" + adapterRuntime.EnableSpatialAdapter +
                  " cfg=" + (resData.DefaultSpatialCameraConfiguration != null));

        var spatialPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Packages/com.bytedance.pico.xr/BuildingBlocks/Prefabs/Spatial Camera For Volume Space.prefab");
        if (spatialPrefab != null)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(spatialPrefab);
            go.transform.position = new Vector3(0f, 1.5f, 1.6f);
            go.transform.rotation = Quaternion.identity;
            Debug.Log("[JM] spatial camera prefab ok");
            foreach (var c in go.GetComponentsInChildren<Component>(true))
            {
                Debug.Log("[JM] comp " + c.GetType().FullName);
            }
            var spatialCam = go.GetComponentInChildren<SpatialCamera>();
            if (spatialCam != null)
            {
                spatialCam.OutputConfiguration = spatialCfg;
                spatialCam.OpenWindowOnLoad = false;
                EditorUtility.SetDirty(spatialCam);
                Debug.Log("[JM] spatial camera configured cfg=" + (spatialCfg != null));
            }
        }
        else
        {
            Debug.LogError("[JM] spatial camera prefab missing");
        }

        var camPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Packages/com.bytedance.pico.xr/CameraPack/Prefabs/PXRCamTextureManager.prefab");
        GameObject camGo = camPrefab != null ? (GameObject)PrefabUtility.InstantiatePrefab(camPrefab) : null;
        if (camGo == null)
        {
            Debug.LogError("[JM] camera pack prefab missing");
        }

        var rigGo = new GameObject("JMCameraRig");
        var xrOrigin = rigGo.AddComponent<XROrigin>();
        var mainCamGo = new GameObject("Main Camera");
        mainCamGo.tag = "MainCamera";
        mainCamGo.transform.SetParent(rigGo.transform, false);
        var mainCam = mainCamGo.AddComponent<Camera>();
        mainCam.clearFlags = CameraClearFlags.SolidColor;
        mainCam.backgroundColor = new Color(0.04f, 0.05f, 0.08f, 1f);
        mainCam.orthographic = true;
        mainCam.orthographicSize = 0.24f;
        mainCam.nearClipPlane = 0.01f;
        mainCam.farClipPlane = 100f;
        mainCamGo.AddComponent<AudioListener>();
        xrOrigin.Camera = mainCam;
        xrOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
        EditorUtility.SetDirty(xrOrigin);
        Debug.Log("[JM] camera rig created");

        PXR_CamTextureManager camMgr = null;
        if (camGo != null)
        {
            camMgr = camGo.GetComponentInChildren<PXR_CamTextureManager>(true);
            if (camMgr != null)
            {
                camMgr.AutoOpen = true;
                camMgr.Resolution = new Vector2Int(840, 480);
                EditorUtility.SetDirty(camMgr);
                Debug.Log("[JM] camera pack ready resolution=" + camMgr.Resolution);
            }
        }

        var appGo = new GameObject("JMApp");
        var capture = appGo.AddComponent<JMCameraCapture>();
        capture.Cam = camMgr;
        var app = appGo.AddComponent<JMAppController>();
        app.Cam = camMgr;
        app.Capture = capture;
        appGo.AddComponent<JMPointerDebug>();
        var androidTouch = appGo.AddComponent<JMAndroidTouch>();
        androidTouch.App = app;
        adapterRuntime.sceneData.rootObjects = new List<GameObject>(scene.GetRootGameObjects());
        EditorUtility.SetDirty(adapterRuntime);
        Debug.Log("[JM] app wired roots=" + adapterRuntime.sceneData.rootObjects.Count);

        foreach (var origin in Object.FindObjectsOfType<XROrigin>(true))
        {
            origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
            EditorUtility.SetDirty(origin);
        }

        Directory.CreateDirectory("Assets/Scenes");
        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        AssetDatabase.SaveAssets();
        Debug.Log("[JM] scene saved " + ScenePath);
    }
}
