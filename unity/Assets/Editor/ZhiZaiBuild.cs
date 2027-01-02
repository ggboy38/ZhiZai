using System;
using System.IO;
using UnityEditor;
#if UNITY_ANDROID
using System.Xml;
using UnityEditor.Android;
#endif
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using ZhiZai;

public static class ZhiZaiBuild
{
    private const string Scene = "Assets/Scenes/Workbench.unity";

    [MenuItem("ZhiZai/Prepare Workbench")]
    public static void Prepare()
    {
        Directory.CreateDirectory("Assets/Resources");
        Directory.CreateDirectory("Assets/Scenes");
        MaterialAsset("Solid", "Standard");
        MaterialAsset("Pointer", "Sprites/Default");
        if (!File.Exists(Scene))
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("ZhiZai Workbench", typeof(Workbench));
            EditorSceneManager.SaveScene(scene, Scene);
        }
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(Scene, true) };
        AssetDatabase.SaveAssets();
    }

    private static void MaterialAsset(string name, string shaderName)
    {
        string path = $"Assets/Resources/{name}.mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(path)) return;
        var shader = Shader.Find(shaderName);
        if (!shader) throw new BuildFailedException("Missing shader: " + shaderName);
        AssetDatabase.CreateAsset(new Material(shader), path);
    }

    [MenuItem("ZhiZai/Build Windows")]
    public static void Windows()
    {
        PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
        Build(BuildTarget.StandaloneWindows64, "dist/Windows/ZhiZai.exe", BuildOptions.None);
    }

    [MenuItem("ZhiZai/Build PICO Course APK")]
    public static void CoursePico()=>PicoBuild(true);

    [MenuItem("ZhiZai/Build PICO Development APK")]
    public static void Pico()=>PicoBuild(false);
    static void PicoBuild(bool course)
    {
        CheckAndroidRuntime();
        var loaderSettings = AssetDatabase.LoadAssetAtPath<ScriptableObject>(
            "Assets/XR/Settings/XRSettingsPerBuildTarget.asset");
        var picoSettings = AssetDatabase.LoadAssetAtPath<ScriptableObject>(
            "Assets/XR/Settings/PXR_Settings.asset");
        if (!loaderSettings || !picoSettings)
            throw new BuildFailedException("Stage the PICO SDK and Android loader first. See docs/v0.2.md.");
        EditorBuildSettings.AddConfigObject("com.unity.xr.management.loader_settings", loaderSettings, true);
        EditorBuildSettings.AddConfigObject("Unity.XR.PXR.Settings", picoSettings, true);
        AssetDatabase.SaveAssets();
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.zhizai.studio");
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
        PlayerSettings.Android.forceInternetPermission = true;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
        // Development APK targets a trusted LAN. A deployed service must use HTTPS.
        PlayerSettings.insecureHttpOption = course ? InsecureHttpOption.AlwaysAllowed : InsecureHttpOption.DevelopmentOnly;
        EditorUserBuildSettings.exportAsGoogleAndroidProject =
            Array.IndexOf(Environment.GetCommandLineArgs(), "-zhizai-export-gradle") >= 0;
        string output = EditorUserBuildSettings.exportAsGoogleAndroidProject ?
            "dist/PICOGradle" : "dist/PICO/ZhiZai.apk";
        Build(BuildTarget.Android, output, course ? BuildOptions.None : BuildOptions.Development);
    }

    // Unity can report a successful APK build even when the native player rejects
    // the editor's serialized data. In particular, f1 and f1c1 are distinct.
    public static void CheckAndroidRuntime()
    {
        const string relative = "PlaybackEngines/AndroidPlayer/Variations/il2cpp/Development/Libs/arm64-v8a/libunity.so";
        string path = Path.Combine(EditorApplication.applicationContentsPath, relative);
        if (!File.Exists(path))
            throw new BuildFailedException("Install Android ARM64 IL2CPP support for " + Application.unityVersion);

        var pattern = new System.Text.RegularExpressions.Regex(
            @"(?<![0-9])20[0-9]{2}\.[0-9]+\.[0-9]+f[0-9]+(?:c[0-9]+)?(?![0-9a-zA-Z])");
        var buffer = new byte[65536];
        string tail = "";
        using (var stream = File.OpenRead(path))
        {
            int count;
            while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                string block = tail + System.Text.Encoding.ASCII.GetString(buffer, 0, count);
                var match = pattern.Match(block);
                // A match at the block boundary may be missing the final c1 suffix.
                if (match.Success && (match.Index + match.Length < block.Length || stream.Position == stream.Length))
                {
                    if (match.Value != Application.unityVersion)
                        throw new BuildFailedException($"PICO_RUNTIME_MISMATCH editor={Application.unityVersion} Android={match.Value}. Install the exact matching Android module.");
                    Debug.Log("PICO_RUNTIME_OK " + match.Value);
                    return;
                }
                tail = block.Substring(Math.Max(0, block.Length - 64));
            }
        }
        throw new BuildFailedException("Cannot verify Android player version in " + path);
    }

    private static void Build(BuildTarget target, string output, BuildOptions options)
    {
        Check();
        Prepare();
        PlayerSettings.productName = "ZhiZai Studio";
        PlayerSettings.companyName = "ZhiZai";
        PlayerSettings.bundleVersion = "2.0.0";
        PlayerSettings.defaultScreenWidth = 1366;
        PlayerSettings.defaultScreenHeight = 768;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        var report = BuildPipeline.BuildPlayer(new[] { Scene }, output, target, options);
        if (report.summary.result != BuildResult.Succeeded)
            throw new BuildFailedException($"Build failed: {target}, {report.summary.result}");
        Debug.Log($"ZHIZAI_BUILD_OK {target} {Path.GetFullPath(output)}");
    }

    [MenuItem("ZhiZai/Check Offline Replay")]
    public static void Check()
    {
        ZhiZai.Robotics.StudioCheck.Run();
    }
}

#if UNITY_ANDROID
public sealed class PICODevelopmentManifest : IPostGenerateGradleAndroidProject
{
    public int callbackOrder => 1000;

    public void OnPostGenerateGradleAndroidProject(string path)
    {
        if (PlayerSettings.insecureHttpOption == InsecureHttpOption.NotAllowed ||
            PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android) != "com.zhizai.studio")
            return;
        const string android = "http://schemas.android.com/apk/res/android";
        string file = Path.Combine(path, "src/main/AndroidManifest.xml");
        var manifest = new XmlDocument();
        manifest.Load(file);
        var app = manifest.DocumentElement.SelectSingleNode("application") as XmlElement;
        if (app == null) throw new BuildFailedException("Android manifest has no application element.");
        if (PlayerSettings.insecureHttpOption == InsecureHttpOption.AlwaysAllowed)
        {
            var dir=Path.Combine(path,"src/main/res/xml");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir,"zhizai_network.xml"),
                "<network-security-config><base-config cleartextTrafficPermitted='false'/>"+
                "<domain-config cleartextTrafficPermitted='true'><domain>127.0.0.1</domain>"+
                "<domain>localhost</domain></domain-config></network-security-config>");
            app.SetAttribute("networkSecurityConfig",android,"@xml/zhizai_network");
        }
        else app.SetAttribute("usesCleartextTraffic", android, "true");
        manifest.Save(file);
    }
}
#endif
