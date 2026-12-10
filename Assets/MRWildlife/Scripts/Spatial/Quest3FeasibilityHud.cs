using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace MRWildlife.Spatial
{
    /// <summary>
    /// WP3 On-Device M0 Feasibility Diagnostics HUD & Quest 3 Controller Helper.
    /// Displays live Room Tier, surface/perch counts, active perch elevation, Depth API status,
    /// NavMesh readiness, and FPS directly in the Quest 3 headset.
    /// Controls on Quest 3 Touch Plus:
    ///   [A] or [Right Trigger] -> Hop parrot to next validated perch
    ///   [B]                    -> Toggle this HUD on/off
    ///   [X]                    -> Reload MRUK room scan
    /// </summary>
    public class Quest3FeasibilityHud : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private MREnvironmentManager environmentManager;
        [SerializeField] private GreyboxParrotSpawner parrotSpawner;
        [SerializeField] private MrukRoomDataProvider mrukProvider;
        [SerializeField] private Quest3PassthroughOcclusionController passthroughController;
        [SerializeField] private Transform userHeadTransform;

        [Header("Floating Panel Layout")]
        [SerializeField] private bool startVisible = true;
        [SerializeField] private float distanceMeters = 1.25f;
        [SerializeField] private Vector2 angularOffsetMeters = new Vector2(-0.28f, -0.22f);
        [SerializeField] private float followLerpSpeed = 5.0f;

        private GameObject _hudRoot;
        private TextMesh _statusText;
        private bool _isVisible;
        private float _fpsTimer;
        private int _fpsFrames;
        private float _currentFps;
        private float _refreshTimer;

        private void Awake()
        {
            if (environmentManager == null)
                environmentManager = GetComponent<MREnvironmentManager>() ?? FindFirstObjectByType<MREnvironmentManager>();

            if (parrotSpawner == null)
                parrotSpawner = GetComponent<GreyboxParrotSpawner>() ?? FindFirstObjectByType<GreyboxParrotSpawner>();

            if (mrukProvider == null)
                mrukProvider = GetComponent<MrukRoomDataProvider>() ?? FindFirstObjectByType<MrukRoomDataProvider>();

            if (passthroughController == null)
                passthroughController = GetComponent<Quest3PassthroughOcclusionController>() ?? FindFirstObjectByType<Quest3PassthroughOcclusionController>();

            if (userHeadTransform == null)
            {
                var rig = FindFirstObjectByType<OVRCameraRig>();
                if (rig != null && rig.centerEyeAnchor != null)
                    userHeadTransform = rig.centerEyeAnchor;
                else if (Camera.main != null)
                    userHeadTransform = Camera.main.transform;
            }

            BuildFloatingHud();
            SetHudVisible(startVisible);
        }

        private void OnEnable()
        {
            if (environmentManager != null)
                environmentManager.OnSpatialMapReady += HandleSpatialMapUpdated;
        }

        private void OnDisable()
        {
            if (environmentManager != null)
                environmentManager.OnSpatialMapReady -= HandleSpatialMapUpdated;
        }

        private void Update()
        {
            UpdateFpsCounter();
            HandleQuestControllerAndEditorInput();
            UpdateHudPose();

            _refreshTimer += Time.unscaledDeltaTime;
            if (_refreshTimer >= 0.4f)
            {
                _refreshTimer = 0f;
                RefreshHudText();
            }
        }

        private void HandleSpatialMapUpdated(RoomSpatialMap _)
        {
            RefreshHudText();
        }

        private void UpdateFpsCounter()
        {
            _fpsFrames++;
            _fpsTimer += Time.unscaledDeltaTime;
            if (_fpsTimer >= 0.5f)
            {
                _currentFps = _fpsFrames / _fpsTimer;
                _fpsFrames = 0;
                _fpsTimer = 0f;
            }
        }

        private void HandleQuestControllerAndEditorInput()
        {
            // Quest 3 Touch Plus controllers via OVRInput
            if (OVRInput.GetDown(OVRInput.Button.One) ||
                OVRInput.GetDown(OVRInput.Button.SecondaryIndexTrigger))
            {
                if (parrotSpawner != null)
                {
                    parrotSpawner.CycleToNextValidatedPerch();
                    RefreshHudText();
                }
            }

            if (OVRInput.GetDown(OVRInput.Button.Two))
            {
                SetHudVisible(!_isVisible);
            }

            if (OVRInput.GetDown(OVRInput.Button.Three))
            {
                if (mrukProvider != null)
                    mrukProvider.RequestRoomLoad();
            }

            if (OVRInput.GetDown(OVRInput.Button.Four))
            {
                if (passthroughController != null)
                {
                    passthroughController.ToggleRoomMeshDebugView();
                    RefreshHudText();
                }
            }

#if UNITY_EDITOR && ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame)
                SetHudVisible(!_isVisible);
#endif
        }

        private void UpdateHudPose()
        {
            if (!_isVisible || _hudRoot == null || userHeadTransform == null)
                return;

            Vector3 forwardFlat = Vector3.ProjectOnPlane(userHeadTransform.forward, Vector3.up);
            if (forwardFlat.sqrMagnitude < 0.001f)
                forwardFlat = userHeadTransform.forward;
            forwardFlat.Normalize();

            Vector3 rightFlat = Vector3.Cross(Vector3.up, forwardFlat).normalized;

            Vector3 targetPos = userHeadTransform.position
                + forwardFlat * distanceMeters
                + rightFlat * angularOffsetMeters.x
                + Vector3.up * angularOffsetMeters.y;

            Vector3 lookDir = targetPos - userHeadTransform.position;
            Quaternion targetRot = lookDir.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(lookDir.normalized, Vector3.up)
                : Quaternion.identity;

            float t = 1f - Mathf.Exp(-followLerpSpeed * Time.unscaledDeltaTime);
            _hudRoot.transform.position = Vector3.Lerp(_hudRoot.transform.position, targetPos, t);
            _hudRoot.transform.rotation = Quaternion.Slerp(_hudRoot.transform.rotation, targetRot, t);
        }

        private void SetHudVisible(bool visible)
        {
            _isVisible = visible;
            if (_hudRoot != null)
                _hudRoot.SetActive(visible);
            if (visible)
                RefreshHudText();
        }

        private void RefreshHudText()
        {
            if (_statusText == null || !_isVisible)
                return;

            RoomSpatialMap map = environmentManager != null ? environmentManager.CurrentSpatialMap : null;
            string tier = map != null ? map.readinessTier.ToString() : "Scanning Room...";
            int surfaces = map != null ? map.validatedSurfaces.Count : 0;
            int elevatedSurfaces = 0;
            if (map != null)
            {
                for (int i = 0; i < map.validatedSurfaces.Count; i++)
                {
                    var cat = map.validatedSurfaces[i].category;
                    if (cat != Core.SemanticSurfaceCategory.Floor && cat != Core.SemanticSurfaceCategory.VirtualFallbackFloor)
                        elevatedSurfaces++;
                }
            }
            int perches = map != null ? map.perchTargets.Count : 0;

            PerchTarget activePerch = parrotSpawner != null ? parrotSpawner.CurrentPerchTarget : null;
            string perchLine = activePerch != null
                ? $"{activePerch.surfaceCategory} (y={activePerch.worldPosition.y:F2}m, {activePerch.gripType})"
                : "None yet";

            string depthState = passthroughController != null && passthroughController.IsDepthOcclusionActive
                ? "Depth API: Active"
                : "Depth API: Static Mesh";

            string navState = passthroughController != null && passthroughController.IsNavMeshReady
                ? "NavMesh: Ready"
                : "NavMesh: Pending";

            string roomSrc = mrukProvider != null
                ? (mrukProvider.IsUsingRealDeviceRoom ? "RealScan" : (mrukProvider.ActiveRoom != null ? "Prefab" : "None"))
                : "Unknown";
            string worldLock = mrukProvider != null && mrukProvider.IsWorldLockActive ? "Lock:ON" : "Lock:OFF";
            string boundaryState = passthroughController != null && passthroughController.IsBoundarySuppressed ? "Boundary:OFF" : "Boundary:ON";
            float floorY = map != null ? map.floorElevationY : 0f;
            float headY = userHeadTransform != null ? userHeadTransform.position.y : 0f;

            _statusText.text =
                $"MR Wildlife M0 — Quest 3 Feasibility\n" +
                $"Tier: {tier}  |  {roomSrc} ({worldLock})  |  {boundaryState}\n" +
                $"Surfaces: {surfaces} ({elevatedSurfaces} elevated)  |  Perches: {perches}  |  FloorY={floorY:F2}\n" +
                $"Parrot Perch: {perchLine}\n" +
                $"{depthState}  |  {navState}  |  {_currentFps:F0} FPS\n" +
                $"[A] Perch  [B] HUD  [X] Reload  [Y] RoomMesh";
        }

        private void BuildFloatingHud()
        {
            _hudRoot = new GameObject("M0_FeasibilityHUD");
            if (userHeadTransform != null)
                _hudRoot.transform.position = userHeadTransform.position + userHeadTransform.forward * distanceMeters;

            // Dark translucent backing plate (unlit so it's always crisp over Passthrough)
            var plate = GameObject.CreatePrimitive(PrimitiveType.Quad);
            plate.name = "BackingPlate";
            plate.transform.SetParent(_hudRoot.transform, false);
            plate.transform.localScale = new Vector3(0.56f, 0.22f, 1f);
            plate.transform.localPosition = new Vector3(0f, 0f, 0.004f);

            var col = plate.GetComponent<Collider>();
            if (col != null)
                Destroy(col);

            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            if (unlit != null)
            {
                var mat = new Material(unlit);
                Color bg = new Color(0.06f, 0.08f, 0.11f, 0.88f);
                if (mat.HasProperty("_BaseColor"))
                    mat.SetColor("_BaseColor", bg);
                else
                    mat.color = bg;
                plate.GetComponent<Renderer>().sharedMaterial = mat;
            }

            // Crisp world-space TextMesh
            var textGo = new GameObject("StatusText");
            textGo.transform.SetParent(_hudRoot.transform, false);
            textGo.transform.localPosition = new Vector3(-0.26f, 0.092f, 0f);
            textGo.transform.localScale = Vector3.one * 0.0042f;

            _statusText = textGo.AddComponent<TextMesh>();
            _statusText.anchor = TextAnchor.UpperLeft;
            _statusText.alignment = TextAlignment.Left;
            _statusText.fontSize = 34;
            _statusText.characterSize = 1f;
            _statusText.lineSpacing = 1.15f;
            _statusText.color = new Color(0.92f, 0.96f, 0.98f, 1f);
            _statusText.text = "MR Wildlife M0 — Initializing...";
        }
    }
}
