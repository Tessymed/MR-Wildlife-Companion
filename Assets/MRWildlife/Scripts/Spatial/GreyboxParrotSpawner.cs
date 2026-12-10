using System.Collections.Generic;
using UnityEngine;
using MRWildlife.Core;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace MRWildlife.Spatial
{
    /// <summary>
    /// WP1 / M0 Spatial Proof spawner.
    /// Listens to MREnvironmentManager.OnSpatialMapReady and places either the authored animal prefab
    /// or a real-world-scale (0.33 m) greybox African grey parrot on the validated spawn perch.
    /// Automatically spawns a freestanding virtual branch perch in Tier 2 (minimal floor-only)
    /// and Tier 3 (Passthrough fallback) rooms so the experience works in ANY room layout.
    /// </summary>
    public class GreyboxParrotSpawner : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private MREnvironmentManager environmentManager;
        [SerializeField] private SpeciesProfileConfig speciesProfile;
        [SerializeField] private SyntheticRoomTestProvider syntheticRoomProvider;

        [Header("Debug Controls (Unity Editor)")]
        [Tooltip("Keys 1-4 switch synthetic room archetypes; Space cycles validated perch targets.")]
        [SerializeField] private bool enableEditorKeyboardShortcuts = true;

        private GameObject _activeAnimalInstance;
        private GameObject _activeFloorPerchInstance;
        private readonly List<GameObject> _syntheticRoomVisuals = new List<GameObject>();
        private RoomSpatialMap _lastMap;
        private int _currentPerchIndex = -1;

        public GameObject ActiveAnimalInstance => _activeAnimalInstance;
        public PerchTarget CurrentPerchTarget =>
            _lastMap != null && _currentPerchIndex >= 0 && _currentPerchIndex < _lastMap.perchTargets.Count
                ? _lastMap.perchTargets[_currentPerchIndex]
                : null;

        private void Awake()
        {
            if (environmentManager == null)
                environmentManager = GetComponent<MREnvironmentManager>();

            if (syntheticRoomProvider == null)
                syntheticRoomProvider = GetComponent<SyntheticRoomTestProvider>();
        }

        private void OnEnable()
        {
            if (environmentManager != null)
                environmentManager.OnSpatialMapReady += HandleSpatialMapReady;
        }

        private void OnDisable()
        {
            if (environmentManager != null)
                environmentManager.OnSpatialMapReady -= HandleSpatialMapReady;
        }

        private void Start()
        {
            if (environmentManager != null && environmentManager.CurrentSpatialMap != null)
                HandleSpatialMapReady(environmentManager.CurrentSpatialMap);
        }

        private void Update()
        {
            if (_activeAnimalInstance != null)
                AnimateGreyboxSubtleLife(_activeAnimalInstance.transform);

#if UNITY_EDITOR && ENABLE_INPUT_SYSTEM
            if (!enableEditorKeyboardShortcuts || Keyboard.current == null)
                return;

            if (syntheticRoomProvider != null)
            {
                if (Keyboard.current.digit1Key.wasPressedThisFrame)
                    syntheticRoomProvider.SetArchetypeAndReload(SyntheticRoomArchetype.LivingRoom_Furnished);
                else if (Keyboard.current.digit2Key.wasPressedThisFrame)
                    syntheticRoomProvider.SetArchetypeAndReload(SyntheticRoomArchetype.SmallOffice_DeskAndShelf);
                else if (Keyboard.current.digit3Key.wasPressedThisFrame)
                    syntheticRoomProvider.SetArchetypeAndReload(SyntheticRoomArchetype.EmptyStudio_FloorOnly);
                else if (Keyboard.current.digit4Key.wasPressedThisFrame)
                    syntheticRoomProvider.SetArchetypeAndReload(SyntheticRoomArchetype.NoScan_PassthroughFallback);
            }

            if (Keyboard.current.spaceKey.wasPressedThisFrame)
                CycleToNextValidatedPerch();
#endif
        }

        public void HandleSpatialMapReady(RoomSpatialMap map)
        {
            string previousTargetId = CurrentPerchTarget?.targetId;
            _lastMap = map;
            if (map == null || speciesProfile == null)
                return;

            RebuildSyntheticSurfacePreview(map);
            UpdateFreestandingFloorPerch(map);

            // Preserve the active perch across minor WorldLock / room refinements so the parrot stays rock-steady
            PerchTarget target = null;
            if (!string.IsNullOrEmpty(previousTargetId))
            {
                for (int i = 0; i < map.perchTargets.Count; i++)
                {
                    if (map.perchTargets[i].targetId == previousTargetId)
                    {
                        target = map.perchTargets[i];
                        break;
                    }
                }
            }

            if (target == null)
                target = map.recommendedSpawnTarget;
            if (target == null && map.perchTargets.Count > 0)
                target = map.perchTargets[0];

            if (target == null)
            {
                Debug.LogWarning("[GreyboxParrotSpawner] Spatial map produced no perch targets.");
                return;
            }

            EnsureAnimalInstance();
            PlaceAnimalAtPerch(target);
            _currentPerchIndex = map.perchTargets.IndexOf(target);

            AnimalEventBus.Instance.Publish(AnimalContextEvent.CreateSimulationEvent(
                AnimalEventType.Spawned,
                speciesProfile.speciesId,
                "initial_perch_spawn",
                "initial perch placement",
                target.surfaceCategory,
                $"tier={map.readinessTier}; perch={target.targetId}; grip={target.gripType}"));
        }

        [ContextMenu("Cycle To Next Validated Perch")]
        public void CycleToNextValidatedPerch()
        {
            if (_lastMap == null || _lastMap.perchTargets.Count == 0 || _activeAnimalInstance == null)
                return;

            _currentPerchIndex = (_currentPerchIndex + 1) % _lastMap.perchTargets.Count;
            PerchTarget next = _lastMap.perchTargets[_currentPerchIndex];
            PlaceAnimalAtPerch(next);

            Debug.Log($"[GreyboxParrotSpawner] Moved parrot to perch '{next.targetId}' ({next.surfaceCategory}) at y={next.worldPosition.y:F2}m.");
        }

        private void EnsureAnimalInstance()
        {
            if (_activeAnimalInstance != null)
                return;

            GameObject prefab = speciesProfile.animalPrefab != null
                ? speciesProfile.animalPrefab
                : speciesProfile.fallbackGreyboxPrefab;

            if (prefab != null)
            {
                _activeAnimalInstance = Instantiate(prefab);
                _activeAnimalInstance.name = $"{speciesProfile.commonName} (Runtime)";
            }
            else
            {
                _activeAnimalInstance = BuildProceduralGreyboxParrot(speciesProfile);
            }
        }

        private void PlaceAnimalAtPerch(PerchTarget target)
        {
            _activeAnimalInstance.transform.SetPositionAndRotation(target.worldPosition, target.worldRotation);
        }

        private void UpdateFreestandingFloorPerch(RoomSpatialMap map)
        {
            if (!map.requiresFreestandingFloorPerch)
            {
                if (_activeFloorPerchInstance != null)
                    _activeFloorPerchInstance.SetActive(false);
                return;
            }

            if (_activeFloorPerchInstance == null)
            {
                if (speciesProfile.freestandingFloorPerchPrefab != null)
                {
                    _activeFloorPerchInstance = Instantiate(speciesProfile.freestandingFloorPerchPrefab);
                    _activeFloorPerchInstance.name = "FreestandingPerch_Runtime";
                }
                else
                {
                    _activeFloorPerchInstance = BuildProceduralFloorPerch();
                }
            }

            _activeFloorPerchInstance.SetActive(true);
            _activeFloorPerchInstance.transform.SetPositionAndRotation(
                map.fallbackFloorPerchPosition,
                map.fallbackFloorPerchRotation);
        }

        private void RebuildSyntheticSurfacePreview(RoomSpatialMap map)
        {
            for (int i = 0; i < _syntheticRoomVisuals.Count; i++)
            {
                if (_syntheticRoomVisuals[i] != null)
                    Destroy(_syntheticRoomVisuals[i]);
            }
            _syntheticRoomVisuals.Clear();

            // Only visualize synthetic meshes when testing with SyntheticRoomTestProvider in Editor
            if (syntheticRoomProvider == null || !syntheticRoomProvider.isActiveAndEnabled)
                return;

            foreach (var surface in map.validatedSurfaces)
            {
                var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
                visual.name = $"Preview_{surface.surfaceId}";
                visual.transform.SetPositionAndRotation(
                    surface.worldCenter - Vector3.up * 0.015f,
                    surface.worldRotation);
                visual.transform.localScale = new Vector3(surface.planeSizeMeters.x, 0.03f, surface.planeSizeMeters.y);

                var col = visual.GetComponent<Collider>();
                if (col != null)
                    Destroy(col);

                Color tint = surface.category == SemanticSurfaceCategory.Floor
                    ? new Color(0.24f, 0.27f, 0.30f, 1f)
                    : new Color(0.45f, 0.37f, 0.28f, 1f);
                ApplyColor(visual, tint);

                _syntheticRoomVisuals.Add(visual);
            }
        }

        private void AnimateGreyboxSubtleLife(Transform animalRoot)
        {
            Transform headPivot = animalRoot.Find("HeadPivot");
            if (headPivot == null)
                return;

            // Gentle vigilant scan cue during M0 scale validation
            float yaw = Mathf.Sin(Time.time * 0.9f) * 18f;
            float tilt = Mathf.Sin(Time.time * 0.55f) * 4f;
            headPivot.localRotation = Quaternion.Euler(tilt, yaw, 0f);
        }

        /// <summary>
        /// Builds a metric-accurate African grey parrot greybox matching Section 4 of PROJECT_KICKOFF_AND_ASSET_SPEC.md:
        /// Length ~0.33 m, Perched Height ~0.26 m, Forward +Z, Up +Y, Root Pivot (0,0,0) on foot contact plane.
        /// </summary>
        public static GameObject BuildProceduralGreyboxParrot(SpeciesProfileConfig profile = null)
        {
            var root = new GameObject("Parrot_AfricanGrey_Greybox");

            Color silverGrey = new Color(0.56f, 0.58f, 0.60f);
            Color darkWingGrey = new Color(0.38f, 0.40f, 0.43f);
            Color paleFace = new Color(0.85f, 0.85f, 0.83f);
            Color darkBeak = new Color(0.14f, 0.14f, 0.15f);
            Color crimsonTail = new Color(0.78f, 0.12f, 0.16f);
            Color footGrey = new Color(0.28f, 0.29f, 0.31f);

            // Feet resting directly on y = 0.00 (root pivot)
            CreatePart("Foot_L", PrimitiveType.Cube, root.transform, new Vector3(-0.025f, 0.008f, 0.005f), Quaternion.identity, new Vector3(0.022f, 0.016f, 0.045f), footGrey);
            CreatePart("Foot_R", PrimitiveType.Cube, root.transform, new Vector3(0.025f, 0.008f, 0.005f), Quaternion.identity, new Vector3(0.022f, 0.016f, 0.045f), footGrey);

            // Legs
            CreatePart("Leg_L", PrimitiveType.Cylinder, root.transform, new Vector3(-0.025f, 0.032f, 0f), Quaternion.identity, new Vector3(0.012f, 0.025f, 0.012f), footGrey);
            CreatePart("Leg_R", PrimitiveType.Cylinder, root.transform, new Vector3(0.025f, 0.032f, 0f), Quaternion.identity, new Vector3(0.012f, 0.025f, 0.012f), footGrey);

            // Torso tilted naturally forward-upward
            CreatePart("Torso", PrimitiveType.Capsule, root.transform, new Vector3(0f, 0.115f, -0.005f), Quaternion.Euler(28f, 0f, 0f), new Vector3(0.105f, 0.095f, 0.105f), silverGrey);

            // Folded wings (flush against torso)
            CreatePart("Wing_L", PrimitiveType.Capsule, root.transform, new Vector3(-0.052f, 0.115f, -0.022f), Quaternion.Euler(34f, 0f, 6f), new Vector3(0.032f, 0.095f, 0.068f), darkWingGrey);
            CreatePart("Wing_R", PrimitiveType.Capsule, root.transform, new Vector3(0.052f, 0.115f, -0.022f), Quaternion.Euler(34f, 0f, -6f), new Vector3(0.032f, 0.095f, 0.068f), darkWingGrey);

            // Signature bright crimson tail extending rearward (-Z)
            CreatePart("Tail_Crimson", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.055f, -0.115f), Quaternion.Euler(-22f, 0f, 0f), new Vector3(0.048f, 0.012f, 0.125f), crimsonTail);

            // Head pivot (~0.215 m high, top of crown ~0.26 m)
            var headPivot = new GameObject("HeadPivot");
            headPivot.transform.SetParent(root.transform, false);
            headPivot.transform.localPosition = new Vector3(0f, 0.215f, 0.035f);

            CreatePart("Head", PrimitiveType.Sphere, headPivot.transform, Vector3.zero, Quaternion.identity, new Vector3(0.072f, 0.072f, 0.082f), silverGrey);
            CreatePart("FacialPatch", PrimitiveType.Sphere, headPivot.transform, new Vector3(0f, 0.005f, 0.022f), Quaternion.identity, new Vector3(0.068f, 0.032f, 0.055f), paleFace);
            CreatePart("Beak_Upper", PrimitiveType.Cube, headPivot.transform, new Vector3(0f, -0.008f, 0.056f), Quaternion.Euler(28f, 0f, 0f), new Vector3(0.024f, 0.036f, 0.032f), darkBeak);

            // Socket markers matching the Asset Spec
            CreateSocket("Socket_FootContact_L", root.transform, new Vector3(-0.025f, 0f, 0f));
            CreateSocket("Socket_FootContact_R", root.transform, new Vector3(0.025f, 0f, 0f));
            CreateSocket("Socket_BeakTip", headPivot.transform, new Vector3(0f, -0.022f, 0.072f));
            CreateSocket("Socket_VocalOrigin", headPivot.transform, new Vector3(0f, -0.012f, 0.042f));

            return root;
        }

        /// <summary>
        /// Builds a freestanding Tier 2 / Tier 3 virtual rainforest branch stand (1.15 m perch height, 3 cm grip diameter).
        /// Root pivot is at bottom-center on the floor.
        /// </summary>
        public static GameObject BuildProceduralFloorPerch()
        {
            var root = new GameObject("Perch_FreestandingBranch_Greybox");
            Color barkBrown = new Color(0.36f, 0.25f, 0.16f);
            Color baseSlate = new Color(0.25f, 0.24f, 0.22f);

            // Weighted natural base on floor
            CreatePart("Base", PrimitiveType.Cylinder, root.transform, new Vector3(0f, 0.02f, 0f), Quaternion.identity, new Vector3(0.42f, 0.02f, 0.42f), baseSlate);
            // Main upright trunk up to 1.15 m
            CreatePart("Trunk", PrimitiveType.Cylinder, root.transform, new Vector3(0f, 0.575f, 0f), Quaternion.identity, new Vector3(0.055f, 0.575f, 0.055f), barkBrown);
            // Horizontal grip branch at y = 1.135 m so top grip contact is at y = 1.15 m (diameter 0.03 m)
            CreatePart("PerchBranch", PrimitiveType.Cylinder, root.transform, new Vector3(0f, 1.135f, 0f), Quaternion.Euler(0f, 0f, 90f), new Vector3(0.03f, 0.24f, 0.03f), barkBrown);

            return root;
        }

        private static GameObject CreatePart(
            string partName,
            PrimitiveType primitive,
            Transform parent,
            Vector3 localPos,
            Quaternion localRot,
            Vector3 localScale,
            Color color)
        {
            var go = GameObject.CreatePrimitive(primitive);
            go.name = partName;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;

            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying)
                    Destroy(col);
                else
                    DestroyImmediate(col);
            }

            ApplyColor(go, color);
            return go;
        }

        private static void CreateSocket(string socketName, Transform parent, Vector3 localPos)
        {
            var socket = new GameObject(socketName);
            socket.transform.SetParent(parent, false);
            socket.transform.localPosition = localPos;
        }

        private static void ApplyColor(GameObject go, Color color)
        {
            var renderer = go.GetComponent<Renderer>();
            if (renderer == null)
                return;

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null)
                urpLit = Shader.Find("Standard");

            if (urpLit == null)
                return;

            var mat = new Material(urpLit);
            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", color);
            else
                mat.color = color;

            renderer.sharedMaterial = mat;
        }
    }
}
