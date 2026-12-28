using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using InThisTown.Runtime;

#if AR_FOUNDATION_PRESENT
using UnityEngine.XR.ARFoundation;
#endif

#if XR_MANAGEMENT_PRESENT
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine.XR.Management;
#endif

#if URP_PRESENT
using UnityEngine.Rendering.Universal;
#endif

namespace InThisTown.Editor
{
    /// <summary>
    /// Editor helper to wire the In This Town scene, URP AR background renderer feature,
    /// XR Plug-in Management (ARCore/ARKit), and mobile AR build settings.
    /// </summary>
    [InitializeOnLoad]
    public static class InThisTownProjectSetup
    {
        private const string MainScenePath = "Assets/Scenes/InThisTown.unity";
        private const string ConfiguredSessionKey = "InThisTown.ConfiguredMobileAR.v2";

        static InThisTownProjectSetup()
        {
            EditorApplication.delayCall += EnsureProjectReadyOnce;
        }

        private static void EnsureProjectReadyOnce()
        {
            if (Application.isBatchMode) return;
            if (!File.Exists(MainScenePath) || !SessionState.GetBool(ConfiguredSessionKey, false))
            {
                SessionState.SetBool(ConfiguredSessionKey, true);
                ConfigureMobileArSettingsOnly();
                if (!File.Exists(MainScenePath))
                {
                    SetupSceneAndBuildSettings();
                }
            }
        }

        [MenuItem("In This Town/Setup Scene & Build Settings")]
        public static void SetupSceneAndBuildSettings()
        {
            if (!Directory.Exists("Assets/Scenes"))
            {
                AssetDatabase.CreateFolder("Assets", "Scenes");
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            if (Object.FindAnyObjectByType<InThisTownApp>() == null)
            {
                var root = new GameObject("InThisTownApp");
                root.AddComponent<InThisTownApp>();
            }

            EditorSceneManager.SaveScene(scene, MainScenePath);
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(MainScenePath, true)
            };

            ConfigureMobileArSettingsOnly();
            Debug.Log("[InThisTown] Scene, URP AR Background, ARCore/ARKit loaders, and mobile build settings configured.");
        }

        [MenuItem("In This Town/Configure Mobile AR (ARCore + ARKit + URP)")]
        public static void ConfigureMobileArSettingsOnly()
        {
            PlayerSettings.companyName = "In This Town Studio";
            PlayerSettings.productName = "In This Town";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.inthistown.arlasertag");
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, "com.inthistown.arlasertag");
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;

            // Google ARCore requires min API 24/25, ARM64 (IL2CPP), and OpenGLES3
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel25;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });

            PlayerSettings.iOS.targetOSVersionString = "14.0";
            PlayerSettings.iOS.cameraUsageDescription = "Camera is used for real-world AR gameplay and player target detection in In This Town.";

            EnsureResourcesMaterialAndShaders();
            EnsureUrpArBackgroundFeatures();
            EnsureXrLoaders();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static void EnsureResourcesMaterialAndShaders()
        {
            if (!Directory.Exists("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
            if (!Directory.Exists("Assets/Resources/Materials")) AssetDatabase.CreateFolder("Assets/Resources", "Materials");

            const string matPath = "Assets/Resources/Materials/InThisTownLit.mat";
            if (AssetDatabase.LoadAssetAtPath<Material>(matPath) == null)
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
                if (lit != null)
                {
                    var mat = new Material(lit);
                    AssetDatabase.CreateAsset(mat, matPath);
                }
            }

            // Ensure URP Lit & Unlit shaders are never stripped from Android/iOS builds
            var gfxSettingsObj = AssetDatabase.LoadMainAssetAtPath("ProjectSettings/GraphicsSettings.asset");
            if (gfxSettingsObj != null)
            {
                var so = new SerializedObject(gfxSettingsObj);
                var shadersProp = so.FindProperty("m_AlwaysIncludedShaders");
                if (shadersProp != null && shadersProp.isArray)
                {
                    string[] requiredShaders = { "Universal Render Pipeline/Lit", "Universal Render Pipeline/Unlit" };
                    for (int s = 0; s < requiredShaders.Length; s++)
                    {
                        Shader shader = Shader.Find(requiredShaders[s]);
                        if (shader == null) continue;
                        bool exists = false;
                        for (int i = 0; i < shadersProp.arraySize; i++)
                        {
                            if (shadersProp.GetArrayElementAtIndex(i).objectReferenceValue == shader)
                            {
                                exists = true;
                                break;
                            }
                        }
                        if (!exists)
                        {
                            shadersProp.arraySize++;
                            shadersProp.GetArrayElementAtIndex(shadersProp.arraySize - 1).objectReferenceValue = shader;
                        }
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
        }

        [MenuItem("In This Town/Switch Build Target to Android")]
        public static void SwitchToAndroid()
        {
            ConfigureMobileArSettingsOnly();
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
            Debug.Log("[InThisTown] Switched active build target to Android (ARCore ARM64).");
        }

        private static void EnsureUrpArBackgroundFeatures()
        {
#if AR_FOUNDATION_PRESENT && URP_PRESENT
            string[] rendererGuids = AssetDatabase.FindAssets("t:UniversalRendererData", new[] { "Assets/Settings" });
            for (int i = 0; i < rendererGuids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(rendererGuids[i]);
                var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                if (rendererData == null) continue;

                bool hasArBg = false;
                if (rendererData.rendererFeatures != null)
                {
                    for (int f = 0; f < rendererData.rendererFeatures.Count; f++)
                    {
                        if (rendererData.rendererFeatures[f] is ARBackgroundRendererFeature)
                        {
                            hasArBg = true;
                            break;
                        }
                    }
                }

                if (!hasArBg)
                {
                    var feature = ScriptableObject.CreateInstance<ARBackgroundRendererFeature>();
                    feature.name = nameof(ARBackgroundRendererFeature);
                    AssetDatabase.AddObjectToAsset(feature, rendererData);
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);

                    var so = new SerializedObject(rendererData);
                    var featuresProp = so.FindProperty("m_RendererFeatures");
                    var mapProp = so.FindProperty("m_RendererFeatureMap");
                    if (featuresProp != null && mapProp != null)
                    {
                        featuresProp.arraySize++;
                        featuresProp.GetArrayElementAtIndex(featuresProp.arraySize - 1).objectReferenceValue = feature;
                        mapProp.arraySize++;
                        mapProp.GetArrayElementAtIndex(mapProp.arraySize - 1).longValue = localId;
                        so.ApplyModifiedPropertiesWithoutUndo();
                    }
                    EditorUtility.SetDirty(rendererData);
                    Debug.Log($"[InThisTown] Added ARBackgroundRendererFeature to {path}");
                }
            }
#endif
        }

        private static void EnsureXrLoaders()
        {
#if XR_MANAGEMENT_PRESENT
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget settingsAsset) || settingsAsset == null)
            {
                if (!Directory.Exists("Assets/XR")) AssetDatabase.CreateFolder("Assets", "XR");
                settingsAsset = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(settingsAsset, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, settingsAsset, true);
            }

            EnsureLoaderForTarget(settingsAsset, BuildTargetGroup.Android, "UnityEngine.XR.ARCore.ARCoreLoader");
            EnsureLoaderForTarget(settingsAsset, BuildTargetGroup.iOS, "UnityEngine.XR.ARKit.ARKitLoader");
#endif
        }

#if XR_MANAGEMENT_PRESENT
        private static void EnsureLoaderForTarget(XRGeneralSettingsPerBuildTarget settingsAsset, BuildTargetGroup targetGroup, string loaderTypeName)
        {
            if (!settingsAsset.HasSettingsForBuildTarget(targetGroup))
            {
                settingsAsset.CreateDefaultSettingsForBuildTarget(targetGroup);
            }
            if (!settingsAsset.HasManagerSettingsForBuildTarget(targetGroup))
            {
                settingsAsset.CreateDefaultManagerSettingsForBuildTarget(targetGroup);
            }

            XRGeneralSettings general = settingsAsset.SettingsForBuildTarget(targetGroup);
            XRManagerSettings manager = settingsAsset.ManagerSettingsForBuildTarget(targetGroup);
            if (general != null) general.InitManagerOnStart = true;

            if (manager != null && !XRPackageMetadataStore.IsLoaderAssigned(loaderTypeName, targetGroup))
            {
                XRPackageMetadataStore.AssignLoader(manager, loaderTypeName, targetGroup);
                EditorUtility.SetDirty(manager);
                EditorUtility.SetDirty(settingsAsset);
                Debug.Log($"[InThisTown] Assigned {loaderTypeName} for {targetGroup}");
            }
        }
#endif
    }
}
