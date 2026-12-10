#if UNITY_EDITOR
using System.IO;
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
    /// WP1 one-click Editor setup utilities for MR Wildlife Companions.
    /// Creates the African Grey SpeciesProfileConfig, real-world-scale greybox prefabs,
    /// WP1 spatial test scene, and baseline Quest 3 Android PlayerSettings.
    /// </summary>
    public static class MRWildlifeProjectSetup
    {
        private const string ProfilesFolder = "Assets/MRWildlife/Data/Profiles";
        private const string ProfileAssetPath = ProfilesFolder + "/SpeciesProfile_AfricanGreyParrot.asset";
        private const string KnowledgeBaseJsonPath = "Assets/MRWildlife/Data/KnowledgeBase/psittacus_erithacus.json";
        private const string GreyboxFolder = "Assets/MRWildlife/Prefabs/Greybox";
        private const string ParrotPrefabPath = GreyboxFolder + "/Parrot_AfricanGrey_Greybox.prefab";
        private const string FloorPerchPrefabPath = GreyboxFolder + "/Perch_FreestandingBranch_Greybox.prefab";
        private const string ScenesFolder = "Assets/MRWildlife/Scenes";
        private const string Wp1ScenePath = ScenesFolder + "/WP1_SpatialFoundation.unity";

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
