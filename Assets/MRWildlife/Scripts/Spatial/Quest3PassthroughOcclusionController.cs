using System.Collections;
using Meta.XR.EnvironmentDepth;
using Meta.XR.MRUtilityKit;
using MRWildlife.Core;
using UnityEngine;
#if UNITY_EDITOR && ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace MRWildlife.Spatial
{
    /// <summary>
    /// WP2 Quest 3 Passthrough, Static/Dynamic Occlusion, and Runtime NavMesh Controller.
    /// Configures Insight Passthrough underlay, transparent eye camera clear color,
    /// MRUK EffectMesh static room occlusion + colliders, Meta EnvironmentDepthManager
    /// dynamic occlusion (on Quest 3), and MRUK SceneNavigation NavMesh generation.
    /// In Unity Editor without a headset attached, automatically enables a 3D room preview
    /// (visible room meshes + eye-height camera + Right-Click/WASD look) without affecting Quest 3 builds.
    /// </summary>
    public class Quest3PassthroughOcclusionController : MonoBehaviour
    {
        [Header("Meta XR Rig References")]
        [SerializeField] private OVRManager ovrManager;
        [SerializeField] private OVRCameraRig ovrCameraRig;
        [SerializeField] private OVRPassthroughLayer passthroughLayer;
        [SerializeField] private EnvironmentDepthManager environmentDepthManager;

        [Header("MRUK Static Occlusion & Runtime NavMesh")]
        [SerializeField] private EffectMesh roomOcclusionEffectMesh;
        [SerializeField] private SceneNavigation sceneNavigation;
        [SerializeField] private SpeciesProfileConfig activeSpecies;

        [Header("Boundaryless Mixed Reality (Quest 3)")]
        [Tooltip("Suppresses the Guardian boundary while Passthrough is active so the user can walk freely anywhere inside their scanned room.")]
        [SerializeField] private bool suppressBoundaryInPassthrough = true;

        [Header("Dynamic Occlusion Settings (Quest 3 Depth API)")]
        [SerializeField] private bool enableEnvironmentDepthOcclusion = true;
        [SerializeField] private OcclusionShadersMode depthOcclusionMode = OcclusionShadersMode.SoftOcclusion;
        [Tooltip("Keep false so the user's real hands naturally occlude the parrot in mixed reality.")]
        [SerializeField] private bool removeHandsFromDepth = false;

        [Header("Unity Editor Preview (No Headset Attached)")]
        [Tooltip("When playing in Editor without an HMD, renders MRUK room geometry with a visible architectural preview material and lifts camera to standing eye height (1.55 m). Automatically disabled on Quest 3.")]
        [SerializeField] private bool enableEditor3DPreviewWithoutHmd = true;
        [SerializeField] private float editorEyeHeightMeters = 1.55f;
        [SerializeField] private float editorFlySpeed = 2.0f;

        private bool _isEditorPreviewActive;
        private bool _isDebugRoomMeshVisible;
        private Material _savedOcclusionMaterial;
        private Material _debugRoomMaterial;
        private float _editorYaw;
        private float _editorPitch;
        private MREnvironmentManager _envManager;

        public bool IsDepthOcclusionActive =>
            environmentDepthManager != null && environmentDepthManager.enabled && EnvironmentDepthManager.IsSupported;
        public bool IsNavMeshReady { get; private set; }
        public bool IsBoundarySuppressed => ovrManager != null && ovrManager.isBoundaryVisibilitySuppressed;
        public bool IsDebugRoomMeshVisible => _isDebugRoomMeshVisible;

        private void Awake()
        {
            AutoResolveReferences();

#if UNITY_EDITOR
            _isEditorPreviewActive = enableEditor3DPreviewWithoutHmd && !OVRManager.isHmdPresent;
#endif

            ConfigurePassthrough();
            ConfigureEditorRoomPreviewIfNeeded();
            ConfigureDynamicDepthOcclusion();
            ConfigureSceneNavigationProfile();
        }

        private void OnEnable()
        {
            StartCoroutine(SubscribeToMrukNavMeshBuild());

            if (_isEditorPreviewActive && _envManager != null)
                _envManager.OnSpatialMapReady += AimEditorCameraAtSpawnPerch;
        }

        private void OnDisable()
        {
            if (MRUK.Instance != null)
            {
                MRUK.Instance.SceneLoadedEvent.RemoveListener(HandleMrukSceneLoaded);
                MRUK.Instance.RoomUpdatedEvent.RemoveListener(HandleMrukRoomUpdated);
            }

            if (_envManager != null)
                _envManager.OnSpatialMapReady -= AimEditorCameraAtSpawnPerch;
        }

#if UNITY_EDITOR
        private void Update()
        {
            if (!_isEditorPreviewActive || ovrCameraRig == null)
                return;

#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null && Mouse.current.rightButton.isPressed)
            {
                Vector2 delta = Mouse.current.delta.ReadValue();
                _editorYaw += delta.x * 0.22f;
                _editorPitch = Mathf.Clamp(_editorPitch - delta.y * 0.22f, -80f, 80f);
                ovrCameraRig.transform.rotation = Quaternion.Euler(_editorPitch, _editorYaw, 0f);
            }

            if (Keyboard.current != null)
            {
                Vector3 move = Vector3.zero;
                if (Keyboard.current.wKey.isPressed) move += ovrCameraRig.transform.forward;
                if (Keyboard.current.sKey.isPressed) move -= ovrCameraRig.transform.forward;
                if (Keyboard.current.dKey.isPressed) move += ovrCameraRig.transform.right;
                if (Keyboard.current.aKey.isPressed) move -= ovrCameraRig.transform.right;
                if (Keyboard.current.eKey.isPressed) move += Vector3.up;
                if (Keyboard.current.qKey.isPressed) move -= Vector3.up;

                if (move.sqrMagnitude > 0.001f)
                    ovrCameraRig.transform.position += move.normalized * (editorFlySpeed * Time.deltaTime);
            }
#endif
        }
#endif

        private void AutoResolveReferences()
        {
            if (ovrCameraRig == null)
                ovrCameraRig = FindFirstObjectByType<OVRCameraRig>();

            if (ovrManager == null)
                ovrManager = FindFirstObjectByType<OVRManager>();

            if (passthroughLayer == null)
                passthroughLayer = FindFirstObjectByType<OVRPassthroughLayer>();

            if (environmentDepthManager == null)
                environmentDepthManager = FindFirstObjectByType<EnvironmentDepthManager>();

            if (roomOcclusionEffectMesh == null)
                roomOcclusionEffectMesh = FindFirstObjectByType<EffectMesh>();

            if (sceneNavigation == null)
                sceneNavigation = FindFirstObjectByType<SceneNavigation>();

            if (_envManager == null)
                _envManager = GetComponent<MREnvironmentManager>() ?? FindFirstObjectByType<MREnvironmentManager>();
        }

        private void ConfigurePassthrough()
        {
            if (ovrManager != null)
            {
                ovrManager.isInsightPassthroughEnabled = true;
                ovrManager.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;
                ovrManager.shouldBoundaryVisibilityBeSuppressed = suppressBoundaryInPassthrough;
            }

            if (roomOcclusionEffectMesh != null)
            {
                // Prevent coplanar Z-fighting shimmer between GLOBAL_MESH and semantic furniture/wall boxes
                roomOcclusionEffectMesh.Labels &= ~MRUKAnchor.SceneLabels.GLOBAL_MESH;
                _savedOcclusionMaterial = roomOcclusionEffectMesh.MeshMaterial;
            }

            if (passthroughLayer != null)
            {
                passthroughLayer.hidden = false;
                passthroughLayer.textureOpacity = 1f;
            }

            // On Quest 3, cameras MUST clear to transparent black (0,0,0,0) for Insight Passthrough.
            // In Unity Editor without an HMD, use a soft slate backdrop so 3D room meshes are clearly visible.
            Color clearColor = _isEditorPreviewActive
                ? new Color(0.11f, 0.13f, 0.17f, 1f)
                : new Color(0f, 0f, 0f, 0f);

            if (ovrCameraRig != null)
            {
                var cameras = ovrCameraRig.GetComponentsInChildren<Camera>(true);
                for (int i = 0; i < cameras.Length; i++)
                    ConfigureCameraForPassthrough(cameras[i], clearColor);
            }
        }

        private void ConfigureEditorRoomPreviewIfNeeded()
        {
            if (!_isEditorPreviewActive)
                return;

            if (ovrCameraRig != null)
            {
                Vector3 pos = ovrCameraRig.transform.position;
                pos.y = editorEyeHeightMeters;
                ovrCameraRig.transform.position = pos;
            }

            if (roomOcclusionEffectMesh != null)
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (lit != null)
                {
                    var previewMat = new Material(lit);
                    Color roomTint = new Color(0.32f, 0.35f, 0.40f, 1f);
                    if (previewMat.HasProperty("_BaseColor"))
                        previewMat.SetColor("_BaseColor", roomTint);
                    else
                        previewMat.color = roomTint;

                    if (previewMat.HasProperty("_Smoothness"))
                        previewMat.SetFloat("_Smoothness", 0.15f);

                    roomOcclusionEffectMesh.MeshMaterial = previewMat;
                    Debug.Log("[Quest3PassthroughOcclusion] Editor Preview Mode active (no HMD): rendering MRUK room meshes visibly and lifted camera to 1.55 m. Hold Right-Click + WASD to look/move; Space cycles perches.");
                }
            }
        }

        private void AimEditorCameraAtSpawnPerch(RoomSpatialMap map)
        {
            if (!_isEditorPreviewActive || ovrCameraRig == null || map == null || map.recommendedSpawnTarget == null)
                return;

            Vector3 targetPos = map.recommendedSpawnTarget.worldPosition + Vector3.up * 0.15f;
            Vector3 lookDir = targetPos - ovrCameraRig.transform.position;
            if (lookDir.sqrMagnitude > 0.01f)
            {
                Quaternion rot = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
                Vector3 euler = rot.eulerAngles;
                _editorYaw = euler.y;
                _editorPitch = euler.x > 180f ? euler.x - 360f : euler.x;
                ovrCameraRig.transform.rotation = Quaternion.Euler(_editorPitch, _editorYaw, 0f);
            }
        }

        private static void ConfigureCameraForPassthrough(Camera cam, Color clearColor)
        {
            if (cam == null)
                return;

            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = clearColor;
            cam.nearClipPlane = 0.05f;
        }

        private void ConfigureDynamicDepthOcclusion()
        {
            if (environmentDepthManager == null)
                return;

            if (!enableEnvironmentDepthOcclusion || !EnvironmentDepthManager.IsSupported)
            {
                environmentDepthManager.enabled = false;
                Debug.Log("[Quest3PassthroughOcclusion] EnvironmentDepthManager disabled (unsupported in Editor or toggled off); relying on MRUK EffectMesh static occlusion.");
                return;
            }

            environmentDepthManager.enabled = true;
            environmentDepthManager.OcclusionShadersMode = depthOcclusionMode;
            environmentDepthManager.RemoveHands = removeHandsFromDepth;
            Debug.Log($"[Quest3PassthroughOcclusion] EnvironmentDepthManager enabled ({depthOcclusionMode}, removeHands={removeHandsFromDepth}).");
        }

        private void ConfigureSceneNavigationProfile()
        {
            if (sceneNavigation == null)
                return;

            sceneNavigation.CustomAgent = true;
            sceneNavigation.AgentRadius = activeSpecies != null ? activeSpecies.bodyRadiusMeters : 0.14f;
            sceneNavigation.AgentHeight = activeSpecies != null ? activeSpecies.standingHeightMeters + 0.04f : 0.30f;
            sceneNavigation.AgentClimb = 0.05f;
            sceneNavigation.AgentMaxSlope = 14f;
        }

        private IEnumerator SubscribeToMrukNavMeshBuild()
        {
            while (MRUK.Instance == null)
                yield return null;

            MRUK.Instance.RegisterSceneLoadedCallback(HandleMrukSceneLoaded);
            MRUK.Instance.RoomUpdatedEvent.AddListener(HandleMrukRoomUpdated);
        }

        private void HandleMrukSceneLoaded()
        {
            RebuildRuntimeNavMesh();
        }

        private void HandleMrukRoomUpdated(MRUKRoom room)
        {
            RebuildRuntimeNavMesh();
        }

        [ContextMenu("Rebuild Runtime Room NavMesh")]
        public void RebuildRuntimeNavMesh()
        {
            if (sceneNavigation == null)
                return;

            var room = MRUK.Instance != null ? MRUK.Instance.GetCurrentRoom() : null;
            if (room == null)
                return;

            sceneNavigation.BuildSceneNavMeshForRoom(room, clearExistingNavMesh: true);
            IsNavMeshReady = true;
            Debug.Log($"[Quest3PassthroughOcclusion] Built runtime NavMesh for MRUK room '{room.name}' (agentRadius={sceneNavigation.AgentRadius:F2}m).");
        }

        /// <summary>
        /// Toggles EffectMesh between invisible depth-only occlusion (production MR) and a visible translucent tint
        /// so you can verify exact alignment between Meta's scanned furniture and your real room on Quest 3.
        /// </summary>
        [ContextMenu("Toggle Room Mesh Debug Alignment View")]
        public void ToggleRoomMeshDebugView()
        {
            if (roomOcclusionEffectMesh == null)
                return;

            _isDebugRoomMeshVisible = !_isDebugRoomMeshVisible;

            if (_isDebugRoomMeshVisible)
            {
                if (_debugRoomMaterial == null)
                {
                    Shader lit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Universal Render Pipeline/Lit");
                    if (lit != null)
                    {
                        _debugRoomMaterial = new Material(lit);
                        if (_debugRoomMaterial.HasProperty("_Surface"))
                            _debugRoomMaterial.SetFloat("_Surface", 1f); // Transparent in URP
                        _debugRoomMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                        _debugRoomMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                        _debugRoomMaterial.SetInt("_ZWrite", 0);
                        _debugRoomMaterial.renderQueue = 3000;
                        Color tint = new Color(0.15f, 0.85f, 0.65f, 0.28f);
                        if (_debugRoomMaterial.HasProperty("_BaseColor"))
                            _debugRoomMaterial.SetColor("_BaseColor", tint);
                        else
                            _debugRoomMaterial.color = tint;
                    }
                }

                ApplyMaterialToEffectMesh(_debugRoomMaterial);
            }
            else if (_savedOcclusionMaterial != null)
            {
                ApplyMaterialToEffectMesh(_savedOcclusionMaterial);
            }

            Debug.Log($"[Quest3PassthroughOcclusion] Room Mesh Debug View: {(_isDebugRoomMeshVisible ? "VISIBLE" : "INVISIBLE OCCLUSION")}");
        }

        private void ApplyMaterialToEffectMesh(Material mat)
        {
            if (roomOcclusionEffectMesh == null || mat == null)
                return;

            roomOcclusionEffectMesh.MeshMaterial = mat;
            foreach (var kv in roomOcclusionEffectMesh.EffectMeshObjects)
            {
                if (kv.Value != null && kv.Value.effectMeshGO != null)
                {
                    var rend = kv.Value.effectMeshGO.GetComponent<Renderer>();
                    if (rend != null)
                        rend.sharedMaterial = mat;
                }
            }
        }
    }
}
