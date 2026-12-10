#if UNITY_EDITOR
using System.IO;
using Meta.XR.EnvironmentDepth;
using Meta.XR.MRUtilityKit;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using MRWildlife.Core;
using MRWildlife.Spatial;

namespace MRWildlife.EditorTools
{
    /// <summary>
    /// WP1 & WP2 one-click Editor setup utilities for MR Wildlife Companions.
    /// Creates the African Grey SpeciesProfileConfig, real-world-scale greybox prefabs,
    /// WP1 synthetic spatial test scene, WP2 Quest 3 MRUK + Passthrough + Occlusion + NavMesh scene,
    /// and baseline Quest 3 Android PlayerSettings.
    /// </summary>
    public static class MRWildlifeProjectSetup
    {
        private const string ProfilesFolder = "Assets/MRWildlife/Data/Profiles";
        private const string ProfileAssetPath = ProfilesFolder + "/SpeciesProfile_AfricanGreyParrot.asset";
        private const string KnowledgeBaseJsonPath = "Assets/MRWildlife/Data/KnowledgeBase/psittacus_erithacus.json";
        private const string GreyboxFolder = "Assets/MRWildlife/Prefabs/Greybox";
        private const string ParrotPrefabPath = GreyboxFolder + "/Parrot_AfricanGrey_Greybox.prefab";
        private const string FloorPerchPrefabPath = GreyboxFolder + "/Perch_FreestandingBranch_Greybox.prefab";
        private const string MaterialsFolder = "Assets/MRWildlife/Materials";
        private const string DepthOcclusionMatPath = MaterialsFolder + "/Mat_MRDepthOcclusion.mat";
        private const string ScenesFolder = "Assets/MRWildlife/Scenes";
        private const string Wp1ScenePath = ScenesFolder + "/WP1_SpatialFoundation.unity";
        private const string Wp2ScenePath = ScenesFolder + "/WP2_Quest3_MRUK.unity";
        private const string OvrCameraRigPrefabPath = "Packages/com.meta.xr.sdk.core/Prefabs/OVRCameraRig.prefab";
        private const string MrukPrefabPath = "Packages/com.meta.xr.mrutilitykit/Core/Tools/MRUK.prefab";
        private const string EffectMeshPrefabPath = "Packages/com.meta.xr.mrutilitykit/Core/Tools/EffectMesh.prefab";

        [MenuItem("MR Wildlife/WP1/Run Full WP1 Bootstrap (All Steps)", priority = 1)]
        public static void RunFullWp1Bootstrap()
        {
            ApplyQuest3AndroidSettings();
            var profile = CreateOrUpdateAfricanGreyProfile();
            BuildGreyboxPrefabs(profile);
            CreateWp1SpatialScene(profile);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[MRWildlife] WP1 Bootstrap complete! Press Play in WP1_SpatialFoundation.unity and use keys 1-4 (room archetypes) and Space (cycle perches).");
        }

        [MenuItem("MR Wildlife/WP1/1. Create African Grey Species Profile", priority = 20)]
        public static SpeciesProfileConfig CreateOrUpdateAfricanGreyProfile()
        {
            EnsureFolder(ProfilesFolder);

            var profile = AssetDatabase.LoadAssetAtPath<SpeciesProfileConfig>(ProfileAssetPath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<SpeciesProfileConfig>();
                AssetDatabase.CreateAsset(profile, ProfileAssetPath);
            }

            var kbJson = AssetDatabase.LoadAssetAtPath<TextAsset>(KnowledgeBaseJsonPath);
            if (kbJson != null)
                profile.knowledgeBaseJson = kbJson;
            else
                Debug.LogWarning($"[MRWildlife] Could not find knowledge base JSON at {KnowledgeBaseJsonPath}");

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            Selection.activeObject = profile;
            Debug.Log($"[MRWildlife] SpeciesProfileConfig ready at {ProfileAssetPath}");
            return profile;
        }

        [MenuItem("MR Wildlife/WP1/2. Build Scale-Accurate Greybox Prefabs", priority = 21)]
        public static void BuildGreyboxPrefabsMenu()
        {
            var profile = CreateOrUpdateAfricanGreyProfile();
            BuildGreyboxPrefabs(profile);
        }

        private static void BuildGreyboxPrefabs(SpeciesProfileConfig profile)
        {
            EnsureFolder(GreyboxFolder);

            // Save persistent materials so prefabs don't hold unserialized runtime materials
            EnsureFolder(GreyboxFolder + "/Materials");

            GameObject parrotTemp = GreyboxParrotSpawner.BuildProceduralGreyboxParrot(profile);
            PersistRendererMaterials(parrotTemp, GreyboxFolder + "/Materials/Mat_Parrot_");
            GameObject parrotPrefab = PrefabUtility.SaveAsPrefabAsset(parrotTemp, ParrotPrefabPath);
            Object.DestroyImmediate(parrotTemp);

            GameObject perchTemp = GreyboxParrotSpawner.BuildProceduralFloorPerch();
            PersistRendererMaterials(perchTemp, GreyboxFolder + "/Materials/Mat_Perch_");
            GameObject perchPrefab = PrefabUtility.SaveAsPrefabAsset(perchTemp, FloorPerchPrefabPath);
            Object.DestroyImmediate(perchTemp);

            if (profile != null)
            {
                profile.fallbackGreyboxPrefab = parrotPrefab;
                profile.freestandingFloorPerchPrefab = perchPrefab;
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssets();
            }

            Debug.Log($"[MRWildlife] Greybox prefabs built & assigned: {ParrotPrefabPath}, {FloorPerchPrefabPath}");
        }

        [MenuItem("MR Wildlife/WP1/3. Create WP1 Spatial Test Scene", priority = 22)]
        public static void CreateWp1SpatialSceneMenu()
        {
            var profile = CreateOrUpdateAfricanGreyProfile();
            CreateWp1SpatialScene(profile);
        }

        private static void CreateWp1SpatialScene(SpeciesProfileConfig profile)
        {
            EnsureFolder(ScenesFolder);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Re-load ScriptableObject asset after NewScene so Unity never drops the reference
            profile = AssetDatabase.LoadAssetAtPath<SpeciesProfileConfig>(ProfileAssetPath);

            // Directional Light
            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // Standing-eye-height camera (1.55 m) — replaced/augmented with OVRCameraRig for Quest 3 Passthrough
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.10f, 0.12f, 0f);
            cam.nearClipPlane = 0.05f;
            camGo.AddComponent<AudioListener>();
            camGo.transform.position = new Vector3(0f, 1.55f, 0f);
            camGo.transform.rotation = Quaternion.identity;

            // Core Spatial Environment Orchestrator
            var envGo = new GameObject("MRWildlife_Environment");
            var syntheticProvider = envGo.AddComponent<SyntheticRoomTestProvider>();
            var envManager = envGo.AddComponent<MREnvironmentManager>();
            var spawner = envGo.AddComponent<GreyboxParrotSpawner>();

            // Wire serialized references cleanly
            var envSo = new SerializedObject(envManager);
            envSo.FindProperty("activeSpecies").objectReferenceValue = profile;
            envSo.FindProperty("userHeadTransform").objectReferenceValue = camGo.transform;
            envSo.FindProperty("roomDataProviderBehaviour").objectReferenceValue = syntheticProvider;
            envSo.ApplyModifiedPropertiesWithoutUndo();

            var spawnerSo = new SerializedObject(spawner);
            spawnerSo.FindProperty("environmentManager").objectReferenceValue = envManager;
            spawnerSo.FindProperty("speciesProfile").objectReferenceValue = profile;
            spawnerSo.FindProperty("syntheticRoomProvider").objectReferenceValue = syntheticProvider;
            spawnerSo.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, Wp1ScenePath);
            Selection.activeGameObject = envGo;
            Debug.Log($"[MRWildlife] WP1 scene saved at {Wp1ScenePath}");
        }

        [MenuItem("MR Wildlife/WP1/4. Apply Quest 3 Android Player Settings", priority = 23)]
        public static void ApplyQuest3AndroidSettings()
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;
            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
            PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android, "com.mrwildlife.companions");

            Debug.Log("[MRWildlife] Applied Quest 3 Android settings: Linear, Min SDK 32, IL2CPP, ARM64, Vulkan-only, package com.mrwildlife.companions.");
        }

        [MenuItem("MR Wildlife/WP2/Build Quest 3 MRUK Scene (WP2_Quest3_MRUK)", priority = 40)]
        public static void BuildWp2Quest3MrukSceneMenu()
        {
            ApplyQuest3AndroidSettings();
            var profile = CreateOrUpdateAfricanGreyProfile();
            if (profile.fallbackGreyboxPrefab == null || profile.freestandingFloorPerchPrefab == null)
                BuildGreyboxPrefabs(profile);

            Material occlusionMat = CreateOrUpdateDepthOcclusionMaterial();
            EnsureFolder(ScenesFolder);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Re-load ScriptableObject asset after NewScene so Unity never drops the reference
            profile = AssetDatabase.LoadAssetAtPath<SpeciesProfileConfig>(ProfileAssetPath);
            occlusionMat = AssetDatabase.LoadAssetAtPath<Material>(DepthOcclusionMatPath);

            // Soft directional light for mixed reality grounding
            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // 1. OVRCameraRig + Passthrough + EnvironmentDepthManager
            GameObject rigInstance = InstantiatePackagePrefabOrFallback(OvrCameraRigPrefabPath, "OVRCameraRig");
            var ovrRig = rigInstance.GetComponent<OVRCameraRig>() ?? rigInstance.AddComponent<OVRCameraRig>();
            var ovrManager = rigInstance.GetComponent<OVRManager>() ?? rigInstance.AddComponent<OVRManager>();
            ovrManager.isInsightPassthroughEnabled = true;
            ovrManager.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;

            var ptLayer = rigInstance.GetComponent<OVRPassthroughLayer>() ?? rigInstance.AddComponent<OVRPassthroughLayer>();
            ptLayer.hidden = false;

            var depthManager = rigInstance.GetComponent<EnvironmentDepthManager>() ?? rigInstance.AddComponent<EnvironmentDepthManager>();

            Transform centerEye = rigInstance.transform.Find("TrackingSpace/CenterEyeAnchor");
            Transform headTransform = centerEye != null
                ? centerEye
                : (ovrRig.centerEyeAnchor != null ? ovrRig.centerEyeAnchor : rigInstance.transform);

            foreach (var cam in rigInstance.GetComponentsInChildren<Camera>(true))
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                cam.nearClipPlane = 0.05f;
            }

            // 2. MRUK Room Loader (real Quest 3 rooms on device + simulated rooms in Editor)
            GameObject mrukInstance = InstantiatePackagePrefabOrFallback(MrukPrefabPath, "MRUK");
            if (mrukInstance.GetComponent<MRUK>() == null)
                mrukInstance.AddComponent<MRUK>();

            // 3. EffectMesh for invisible static room occlusion + physics obstacle colliders
            GameObject effectMeshInstance = InstantiatePackagePrefabOrFallback(EffectMeshPrefabPath, "MRUK_RoomOcclusionMesh");
            var effectMesh = effectMeshInstance.GetComponent<EffectMesh>() ?? effectMeshInstance.AddComponent<EffectMesh>();
            effectMesh.SpawnOnStart = MRUK.RoomFilter.CurrentRoomOnly;
            effectMesh.Colliders = true;
            effectMesh.MeshMaterial = occlusionMat;
            effectMesh.CastShadow = false;

            // 4. Runtime NavMesh Generator (SceneNavigation)
            var navGo = new GameObject("MRUK_SceneNavigation");
            var sceneNav = navGo.AddComponent<SceneNavigation>();
            sceneNav.UseSceneData = true;
            sceneNav.CustomAgent = true;
            sceneNav.AgentRadius = profile.bodyRadiusMeters;
            sceneNav.AgentHeight = profile.standingHeightMeters + 0.04f;
            sceneNav.AgentClimb = 0.05f;
            sceneNav.AgentMaxSlope = 14f;

            // 5. MR Wildlife Spatial Environment Orchestrator wired to MRUK
            var envGo = new GameObject("MRWildlife_Environment");
            var mrukProvider = envGo.AddComponent<MrukRoomDataProvider>();
            var envManager = envGo.AddComponent<MREnvironmentManager>();
            var spawner = envGo.AddComponent<GreyboxParrotSpawner>();
            var ptOcclusionCtrl = envGo.AddComponent<Quest3PassthroughOcclusionController>();
            var m0Hud = envGo.AddComponent<Quest3FeasibilityHud>();

            var envSo = new SerializedObject(envManager);
            envSo.FindProperty("activeSpecies").objectReferenceValue = profile;
            envSo.FindProperty("userHeadTransform").objectReferenceValue = headTransform;
            envSo.FindProperty("roomDataProviderBehaviour").objectReferenceValue = mrukProvider;
            envSo.FindProperty("roomObstacleMask").intValue = 1; // Default layer used by EffectMesh colliders
            envSo.ApplyModifiedPropertiesWithoutUndo();

            var spawnerSo = new SerializedObject(spawner);
            spawnerSo.FindProperty("environmentManager").objectReferenceValue = envManager;
            spawnerSo.FindProperty("speciesProfile").objectReferenceValue = profile;
            spawnerSo.ApplyModifiedPropertiesWithoutUndo();

            var ctrlSo = new SerializedObject(ptOcclusionCtrl);
            ctrlSo.FindProperty("ovrManager").objectReferenceValue = ovrManager;
            ctrlSo.FindProperty("ovrCameraRig").objectReferenceValue = ovrRig;
            ctrlSo.FindProperty("passthroughLayer").objectReferenceValue = ptLayer;
            ctrlSo.FindProperty("environmentDepthManager").objectReferenceValue = depthManager;
            ctrlSo.FindProperty("roomOcclusionEffectMesh").objectReferenceValue = effectMesh;
            ctrlSo.FindProperty("sceneNavigation").objectReferenceValue = sceneNav;
            ctrlSo.FindProperty("activeSpecies").objectReferenceValue = profile;
            ctrlSo.ApplyModifiedPropertiesWithoutUndo();

            var hudSo = new SerializedObject(m0Hud);
            hudSo.FindProperty("environmentManager").objectReferenceValue = envManager;
            hudSo.FindProperty("parrotSpawner").objectReferenceValue = spawner;
            hudSo.FindProperty("mrukProvider").objectReferenceValue = mrukProvider;
            hudSo.FindProperty("passthroughController").objectReferenceValue = ptOcclusionCtrl;
            hudSo.FindProperty("userHeadTransform").objectReferenceValue = headTransform;
            hudSo.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, Wp2ScenePath);
            RegisterSceneInBuildSettings(Wp2ScenePath);
            AssetDatabase.SaveAssets();
            Selection.activeGameObject = envGo;

            Debug.Log($"[MRWildlife] WP2 Quest 3 MRUK scene created at {Wp2ScenePath} and added as Build Scene 0! Press Play to test with MRUK simulated rooms or Build & Run to Quest 3.");
        }

        [MenuItem("MR Wildlife/WP3/Attach M0 HUD & Verify Quest 3 Build", priority = 60)]
        public static void PrepareWp3Quest3BuildMenu()
        {
            ApplyQuest3AndroidSettings();

            Scene scene = EditorSceneManager.OpenScene(Wp2ScenePath, OpenSceneMode.Single);
            var envManager = Object.FindFirstObjectByType<MREnvironmentManager>();
            if (envManager == null)
            {
                Debug.LogWarning("[MRWildlife] WP2 scene missing MREnvironmentManager — rebuilding WP2_Quest3_MRUK.unity cleanly.");
                BuildWp2Quest3MrukSceneMenu();
                return;
            }

            var envGo = envManager.gameObject;
            var hud = envGo.GetComponent<Quest3FeasibilityHud>() ?? envGo.AddComponent<Quest3FeasibilityHud>();
            var ovrRig = Object.FindFirstObjectByType<OVRCameraRig>();
            Transform headTransform = ovrRig != null
                ? (ovrRig.transform.Find("TrackingSpace/CenterEyeAnchor") ?? ovrRig.transform)
                : null;

            var hudSo = new SerializedObject(hud);
            hudSo.FindProperty("environmentManager").objectReferenceValue = envManager;
            hudSo.FindProperty("parrotSpawner").objectReferenceValue = envGo.GetComponent<GreyboxParrotSpawner>();
            hudSo.FindProperty("mrukProvider").objectReferenceValue = envGo.GetComponent<MrukRoomDataProvider>();
            hudSo.FindProperty("passthroughController").objectReferenceValue = envGo.GetComponent<Quest3PassthroughOcclusionController>();
            hudSo.FindProperty("userHeadTransform").objectReferenceValue = headTransform;
            hudSo.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, Wp2ScenePath);
            RegisterSceneInBuildSettings(Wp2ScenePath);
            AssetDatabase.SaveAssets();

            Debug.Log("[MRWildlife] WP3 M0 Quest 3 Build Ready! Active Build Scene 0: WP2_Quest3_MRUK.unity with M0 Feasibility HUD attached. Connect Quest 3 via USB-C and click File > Build Profiles > Build And Run.");
        }

        private static Material CreateOrUpdateDepthOcclusionMaterial()
        {
            EnsureFolder(MaterialsFolder);
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(DepthOcclusionMatPath);
            Shader shader = Shader.Find("MRWildlife/URP Depth Occlusion Only");
            if (shader == null)
            {
                Debug.LogWarning("[MRWildlife] Could not find shader 'MRWildlife/URP Depth Occlusion Only'. Falling back to URP Lit.");
                shader = Shader.Find("Universal Render Pipeline/Lit");
            }

            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, DepthOcclusionMatPath);
            }
            else if (shader != null && mat.shader != shader)
            {
                mat.shader = shader;
                EditorUtility.SetDirty(mat);
            }

            return mat;
        }

        private static GameObject InstantiatePackagePrefabOrFallback(string assetPath, string fallbackName)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab != null)
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                inst.name = fallbackName;
                return inst;
            }

            Debug.LogWarning($"[MRWildlife] Prefab not found at {assetPath}; creating fallback GameObject '{fallbackName}'.");
            return new GameObject(fallbackName);
        }

        private static void RegisterSceneInBuildSettings(string scenePath)
        {
            var existing = EditorBuildSettings.scenes;
            var updated = new System.Collections.Generic.List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(scenePath, true)
            };

            foreach (var s in existing)
            {
                if (s.path != scenePath)
                    updated.Add(s);
            }

            EditorBuildSettings.scenes = updated.ToArray();
        }

        private static void PersistRendererMaterials(GameObject root, string matPrefixPath)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material mat = renderers[i].sharedMaterial;
                if (mat == null || AssetDatabase.Contains(mat))
                    continue;

                string safeName = renderers[i].gameObject.name.Replace(" ", "_");
                string path = $"{matPrefixPath}{safeName}.mat";
                Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (existing != null)
                {
                    renderers[i].sharedMaterial = existing;
                }
                else
                {
                    AssetDatabase.CreateAsset(mat, path);
                    renderers[i].sharedMaterial = mat;
                }
            }
        }

        private static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath))
                return;

            string[] parts = assetPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    }
}
#endif
