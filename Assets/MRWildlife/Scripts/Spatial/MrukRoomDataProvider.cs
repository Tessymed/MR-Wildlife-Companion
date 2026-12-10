using System;
using System.Collections;
using System.Collections.Generic;
using Meta.XR.MRUtilityKit;
using MRWildlife.Core;
using UnityEngine;

namespace MRWildlife.Spatial
{
    /// <summary>
    /// WP2/WP3 Room-Agnostic Meta MRUK Room Data Provider.
    /// Bridges ANY physical Quest 3 room (or MRUK simulated rooms in Unity Editor) into our SDK-independent
    /// IRoomDataProvider contract with axis-agnostic world-space top-face extraction, multi-room awareness,
    /// MRUK WorldLock re-synchronization, and strict floor-to-ceiling elevation safety bounds.
    /// </summary>
    public class MrukRoomDataProvider : MonoBehaviour, IRoomDataProvider
    {
        [Header("MRUK Room Loading")]
        [Tooltip("If MRUK has not produced a room within this timeout, trigger Tier 3 Passthrough Fallback so the encounter always starts.")]
        [SerializeField, Min(1f)] private float fallbackTimeoutSeconds = 8.0f;

        [Tooltip("Treat horizontal 'OTHER' room anchors at table/desk height (0.35 m - 1.65 m) as valid Desk/Table surfaces.")]
        [SerializeField] private bool allowHorizontalOtherAsDesk = true;

        [Tooltip("Maximum deviation from world-up (degrees) for a plane anchor to be accepted as horizontal.")]
        [SerializeField, Range(5f, 25f)] private float maxHorizontalSlopeDegrees = 15f;

        [Tooltip("Hard maximum perch height above room floor (meters) so tall wardrobes/cabinets near the ceiling are never chosen.")]
        [SerializeField, Range(1.2f, 2.2f)] private float maxElevatedSurfaceHeightMeters = 1.80f;

        [Tooltip("Minimum clearance required below the room ceiling (meters) for any elevated perch surface.")]
        [SerializeField, Range(0.35f, 1.0f)] private float minCeilingClearanceMeters = 0.50f;

        private readonly List<RawSurfaceCandidate> _cachedSurfaces = new List<RawSurfaceCandidate>();
        private MRUKRoom _activeRoom;
        private Bounds _roomBounds = new Bounds(Vector3.zero, Vector3.zero);
        private float _floorY;
        private float _ceilingY = 2.6f;
        private bool _hasNotifiedOnce;
        private bool _wasWorldLocked;
        private Coroutine _fallbackCoroutine;

        public bool IsRoomDataAvailable { get; private set; }
        public MRUKRoom ActiveRoom => _activeRoom;
        public bool IsUsingRealDeviceRoom => _activeRoom != null && _activeRoom.IsLocal;
        public bool IsWorldLockActive => MRUK.Instance != null && MRUK.Instance.IsWorldLockActive;
        public event Action OnRoomDataUpdated;

        private void Awake()
        {
#if !UNITY_EDITOR
            // CRITICAL on Quest 3: Never silently fall back to a fake virtual Prefab room over real Passthrough!
            // If no real room scan exists on device, our own Tier 3 Passthrough Fallback spawns a clean freestanding perch.
            var mruk = MRUK.Instance ?? FindFirstObjectByType<MRUK>();
            if (mruk != null && mruk.SceneSettings.DataSource == MRUK.SceneDataSource.DeviceWithPrefabFallback)
            {
                mruk.SceneSettings.DataSource = MRUK.SceneDataSource.Device;
                Debug.Log("[MrukRoomDataProvider] Forced MRUK DataSource = Device on Quest 3 (disabled fake Prefab room fallback).");
            }
#endif
        }

        private void OnEnable()
        {
            StartCoroutine(SubscribeWhenMrukReady());
            if (_fallbackCoroutine != null)
                StopCoroutine(_fallbackCoroutine);
            _fallbackCoroutine = StartCoroutine(FallbackTimeoutRoutine());
        }

        private void OnDisable()
        {
            if (_fallbackCoroutine != null)
            {
                StopCoroutine(_fallbackCoroutine);
                _fallbackCoroutine = null;
            }

            if (MRUK.Instance != null)
            {
                MRUK.Instance.SceneLoadedEvent.RemoveListener(HandleSceneLoaded);
                MRUK.Instance.RoomCreatedEvent.RemoveListener(HandleRoomChanged);
                MRUK.Instance.RoomUpdatedEvent.RemoveListener(HandleRoomChanged);
                MRUK.Instance.RoomRemovedEvent.RemoveListener(HandleRoomRemoved);
            }
        }

        private void Update()
        {
            // When MRUK World Lock activates after initial room load, re-analyze once with settled real-world head & room poses
            if (MRUK.Instance != null)
            {
                bool lockedNow = MRUK.Instance.IsWorldLockActive;
                if (lockedNow && !_wasWorldLocked && _activeRoom != null)
                {
                    _wasWorldLocked = true;
                    Debug.Log("[MrukRoomDataProvider] MRUK World Lock active — refreshing spatial map for exact real-world alignment.");
                    RefreshFromCurrentRoom();
                }
                else if (!lockedNow)
                {
                    _wasWorldLocked = false;
                }
            }
        }

        private IEnumerator SubscribeWhenMrukReady()
        {
            while (MRUK.Instance == null)
                yield return null;

#if !UNITY_EDITOR
            if (MRUK.Instance.SceneSettings.DataSource == MRUK.SceneDataSource.DeviceWithPrefabFallback)
                MRUK.Instance.SceneSettings.DataSource = MRUK.SceneDataSource.Device;
#endif

            MRUK.Instance.RegisterSceneLoadedCallback(HandleSceneLoaded);
            MRUK.Instance.RoomCreatedEvent.AddListener(HandleRoomChanged);
            MRUK.Instance.RoomUpdatedEvent.AddListener(HandleRoomChanged);
            MRUK.Instance.RoomRemovedEvent.AddListener(HandleRoomRemoved);

            if (MRUK.Instance.IsInitialized && MRUK.Instance.Rooms.Count > 0)
                RefreshFromCurrentRoom();
        }

        private IEnumerator FallbackTimeoutRoutine()
        {
            yield return new WaitForSeconds(fallbackTimeoutSeconds);

            if (!_hasNotifiedOnce)
            {
                Debug.LogWarning("[MrukRoomDataProvider] No MRUK room data received within timeout. Activating Tier 3 Passthrough Fallback.");
                IsRoomDataAvailable = false;
                _cachedSurfaces.Clear();
                _hasNotifiedOnce = true;
                OnRoomDataUpdated?.Invoke();
            }
        }

        [ContextMenu("Reload MRUK Room Data")]
        public void RequestRoomLoad()
        {
            if (MRUK.Instance == null)
            {
                Debug.LogWarning("[MrukRoomDataProvider] MRUK.Instance not found in scene; falling back to Tier 3.");
                IsRoomDataAvailable = false;
                _cachedSurfaces.Clear();
                _hasNotifiedOnce = true;
                OnRoomDataUpdated?.Invoke();
                return;
            }

            if (MRUK.Instance.GetCurrentRoom() != null || MRUK.Instance.Rooms.Count > 0)
            {
                RefreshFromCurrentRoom();
            }
            else
            {
                _ = LoadFromDeviceSafeAsync();
            }
        }

        private async System.Threading.Tasks.Task LoadFromDeviceSafeAsync()
        {
            try
            {
                var result = await MRUK.Instance.LoadSceneFromDevice(requestSceneCaptureIfNoDataFound: false);
                if (result != MRUK.LoadDeviceResult.Success)
                {
                    Debug.LogWarning($"[MrukRoomDataProvider] LoadSceneFromDevice returned {result}; using Tier 3 Passthrough Fallback.");
                    IsRoomDataAvailable = false;
                    _cachedSurfaces.Clear();
                    _hasNotifiedOnce = true;
                    OnRoomDataUpdated?.Invoke();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MrukRoomDataProvider] Device room load skipped/failed ({ex.Message}); using Tier 3 Passthrough Fallback.");
                IsRoomDataAvailable = false;
                _cachedSurfaces.Clear();
                _hasNotifiedOnce = true;
                OnRoomDataUpdated?.Invoke();
            }
        }

        public List<RawSurfaceCandidate> QueryRawSurfaces()
        {
            return new List<RawSurfaceCandidate>(_cachedSurfaces);
        }

        public bool TryGetFloorAndCeilingY(out float floorY, out float ceilingY)
        {
            floorY = _floorY;
            ceilingY = _ceilingY;
            return IsRoomDataAvailable;
        }

        public Bounds GetRoomBounds() => _roomBounds;

        private void HandleSceneLoaded()
        {
            RefreshFromCurrentRoom();
        }

        private void HandleRoomChanged(MRUKRoom room)
        {
            RefreshFromCurrentRoom();
        }

        private void HandleRoomRemoved(MRUKRoom room)
        {
            if (_activeRoom == room)
                _activeRoom = null;
            RefreshFromCurrentRoom();
        }

        private MRUKRoom SelectBestActiveRoom()
        {
            if (MRUK.Instance == null || MRUK.Instance.Rooms == null || MRUK.Instance.Rooms.Count == 0)
                return null;

            // 1. Trust MRUK's own current-room detection first
            MRUKRoom current = MRUK.Instance.GetCurrentRoom();
            if (current != null)
                return current;

            // 2. If user has multiple scanned rooms saved on Quest 3, pick the one containing or closest to the head
            Vector3 headPos = GetUserHeadPosition();
            MRUKRoom best = null;
            float bestDistSq = float.MaxValue;

            foreach (var room in MRUK.Instance.Rooms)
            {
                if (room == null)
                    continue;

                if (room.IsPositionInRoom(headPos))
                    return room;

                Bounds b = room.GetRoomBounds();
                Vector3 refPoint = b.size.sqrMagnitude > 0.01f ? b.center : room.transform.position;
                float distSq = (refPoint - headPos).sqrMagnitude;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    best = room;
                }
            }

            return best;
        }

        private static Vector3 GetUserHeadPosition()
        {
            var rig = FindFirstObjectByType<OVRCameraRig>();
            if (rig != null && rig.centerEyeAnchor != null)
                return rig.centerEyeAnchor.position;

            return Camera.main != null ? Camera.main.transform.position : new Vector3(0f, 1.55f, 0f);
        }

        private void RefreshFromCurrentRoom()
        {
            _cachedSurfaces.Clear();
            _activeRoom = SelectBestActiveRoom();

            if (_activeRoom == null || _activeRoom.Anchors == null || _activeRoom.Anchors.Count == 0)
            {
                IsRoomDataAvailable = false;
                _hasNotifiedOnce = true;
                OnRoomDataUpdated?.Invoke();
                return;
            }

#if !UNITY_EDITOR
            // Safety guard: never place anchors from a non-local Prefab room on Quest 3
            if (!_activeRoom.IsLocal)
            {
                Debug.LogWarning($"[MrukRoomDataProvider] Ignoring non-local prefab room '{_activeRoom.name}' on Quest 3; using Tier 3 Passthrough Fallback.");
                IsRoomDataAvailable = false;
                _hasNotifiedOnce = true;
                OnRoomDataUpdated?.Invoke();
                return;
            }
#endif

            ExtractFloorCeilingAndBounds(_activeRoom);

            int index = 0;
            foreach (var anchor in _activeRoom.Anchors)
            {
                if (anchor == null)
                    continue;

                if (TryExtractHorizontalSurface(anchor, index, out var candidate))
                {
                    _cachedSurfaces.Add(candidate);
                    index++;
                }
            }

            IsRoomDataAvailable = _cachedSurfaces.Count > 0;
            _hasNotifiedOnce = true;

            Debug.Log($"[MrukRoomDataProvider] Extracted {_cachedSurfaces.Count} surfaces from '{_activeRoom.name}' (isLocal={_activeRoom.IsLocal}, worldLock={IsWorldLockActive}, floorY={_floorY:F2}m, ceilingY={_ceilingY:F2}m).");
            OnRoomDataUpdated?.Invoke();
        }

        private void ExtractFloorCeilingAndBounds(MRUKRoom room)
        {
            _floorY = 0f;
            _ceilingY = 2.6f;

            if (room.FloorAnchors != null && room.FloorAnchors.Count > 0 && room.FloorAnchors[0] != null)
                _floorY = room.FloorAnchors[0].transform.position.y;

            if (room.CeilingAnchors != null && room.CeilingAnchors.Count > 0 && room.CeilingAnchors[0] != null)
                _ceilingY = room.CeilingAnchors[0].transform.position.y;
            else
                _ceilingY = _floorY + 2.6f;

            if (_ceilingY < _floorY + 1.5f)
                _ceilingY = _floorY + 2.6f;

            _roomBounds = room.GetRoomBounds();
            if (_roomBounds.size.sqrMagnitude < 0.01f && room.FloorAnchors != null && room.FloorAnchors.Count > 0)
            {
                var floor = room.FloorAnchors[0];
                if (floor.PlaneRect.HasValue)
                {
                    Vector2 size = floor.PlaneRect.Value.size;
                    float height = Mathf.Max(2.2f, _ceilingY - _floorY);
                    _roomBounds = new Bounds(
                        new Vector3(floor.transform.position.x, _floorY + height * 0.5f, floor.transform.position.z),
                        new Vector3(size.x, height, size.y));
                }
            }
        }

        private bool TryExtractHorizontalSurface(MRUKAnchor anchor, int index, out RawSurfaceCandidate candidate)
        {
            candidate = default;

            bool isFloor = (anchor.Label & MRUKAnchor.SceneLabels.FLOOR) != 0;

            // Explicitly ignore ceiling, walls, doors, windows, lamps, plants, art, and raw global mesh for perching
            if ((anchor.Label & (MRUKAnchor.SceneLabels.CEILING |
                                 MRUKAnchor.SceneLabels.WALL_FACE |
                                 MRUKAnchor.SceneLabels.INNER_WALL_FACE |
                                 MRUKAnchor.SceneLabels.INVISIBLE_WALL_FACE |
                                 MRUKAnchor.SceneLabels.DOOR_FRAME |
                                 MRUKAnchor.SceneLabels.WINDOW_FRAME |
                                 MRUKAnchor.SceneLabels.WALL_ART |
                                 MRUKAnchor.SceneLabels.SCREEN |
                                 MRUKAnchor.SceneLabels.LAMP |
                                 MRUKAnchor.SceneLabels.PLANT |
                                 MRUKAnchor.SceneLabels.GLOBAL_MESH)) != 0)
            {
                return false;
            }

            Vector3 topSurfaceWorldCenter;
            Vector2 planeSize;
            Quaternion yUpRotation;
            Bounds worldBounds;

            if (anchor.VolumeBounds.HasValue && !isFloor)
            {
                // Axis-agnostic world-space top-face extraction from the 8 corners of VolumeBounds.
                // Works accurately regardless of whether Meta oriented the anchor's local +Z or +Y upward!
                ExtractTopFaceFromVolume(anchor, anchor.VolumeBounds.Value, out topSurfaceWorldCenter, out planeSize, out yUpRotation, out worldBounds);
            }
            else if (anchor.PlaneRect.HasValue)
            {
                // In Meta MRUK, Plane anchors orient local +Z (transform.forward) along the plane normal.
                Vector3 worldNormal = anchor.transform.forward;
                float slopeToUp = Vector3.Angle(worldNormal, Vector3.up);
                if (slopeToUp > maxHorizontalSlopeDegrees)
                    return false;

                Rect pr = anchor.PlaneRect.Value;
                Vector3 localCenter = new Vector3(pr.center.x, pr.center.y, 0f);
                topSurfaceWorldCenter = anchor.transform.TransformPoint(localCenter);
                planeSize = new Vector2(Mathf.Abs(pr.width), Mathf.Abs(pr.height));
                worldBounds = new Bounds(topSurfaceWorldCenter, new Vector3(planeSize.x, 0.04f, planeSize.y));

                Vector3 flatForward = Vector3.ProjectOnPlane(anchor.transform.up, Vector3.up);
                if (flatForward.sqrMagnitude < 0.001f)
                    flatForward = Vector3.forward;
                yUpRotation = Quaternion.LookRotation(flatForward.normalized, Vector3.up);
            }
            else
            {
                return false;
            }

            if (planeSize.x < 0.08f || planeSize.y < 0.08f)
                return false;

            float elevation = topSurfaceWorldCenter.y - _floorY;
            float maxAllowedElevation = Mathf.Min(maxElevatedSurfaceHeightMeters, (_ceilingY - _floorY) - minCeilingClearanceMeters);

            // Hard safety clamp: elevated surfaces MUST sit cleanly between floor + 0.25m and ceiling - clearance!
            if (!isFloor)
            {
                if (elevation < 0.25f || elevation > maxAllowedElevation)
                {
                    Debug.Log($"[MrukRoomDataProvider] Rejected {anchor.Label} at elevation {elevation:F2}m (valid range: 0.25m..{maxAllowedElevation:F2}m).");
                    return false;
                }

                // Refine coarse semantic bounding-box height using the room's high-detail GLOBAL_MESH scan if available,
                // plus a tiny 4 mm anti-depth-clipping contact bias so feet sit rock-solid with zero shimmer.
                topSurfaceWorldCenter.y = RefineElevatedSurfaceHeight(_activeRoom, topSurfaceWorldCenter) + 0.004f;
                elevation = topSurfaceWorldCenter.y - _floorY;
            }

            SemanticSurfaceCategory category = MapLabelToCategory(anchor.Label, elevation);
            if (category == SemanticSurfaceCategory.Unsupported)
                return false;

            candidate = new RawSurfaceCandidate
            {
                surfaceId = $"mruk_{anchor.Label.ToString().ToLowerInvariant()}_{index}",
                category = category,
                worldCenter = topSurfaceWorldCenter,
                worldRotation = yUpRotation,
                worldNormal = Vector3.up,
                planeSizeMeters = planeSize,
                worldBounds = worldBounds,
                scanConfidence = 0.92f
            };
            return true;
        }

        private static void ExtractTopFaceFromVolume(
            MRUKAnchor anchor,
            Bounds vb,
            out Vector3 topWorldCenter,
            out Vector2 planeSizeMeters,
            out Quaternion yUpRotation,
            out Bounds worldBounds)
        {
            Vector3 min = vb.min;
            Vector3 max = vb.max;

            Vector3[] corners = new Vector3[8];
            corners[0] = anchor.transform.TransformPoint(new Vector3(min.x, min.y, min.z));
            corners[1] = anchor.transform.TransformPoint(new Vector3(max.x, min.y, min.z));
            corners[2] = anchor.transform.TransformPoint(new Vector3(min.x, max.y, min.z));
            corners[3] = anchor.transform.TransformPoint(new Vector3(max.x, max.y, min.z));
            corners[4] = anchor.transform.TransformPoint(new Vector3(min.x, min.y, max.z));
            corners[5] = anchor.transform.TransformPoint(new Vector3(max.x, min.y, max.z));
            corners[6] = anchor.transform.TransformPoint(new Vector3(min.x, max.y, max.z));
            corners[7] = anchor.transform.TransformPoint(new Vector3(max.x, max.y, max.z));

            worldBounds = new Bounds(corners[0], Vector3.zero);
            float maxY = corners[0].y;
            for (int i = 1; i < 8; i++)
            {
                worldBounds.Encapsulate(corners[i]);
                if (corners[i].y > maxY)
                    maxY = corners[i].y;
            }

            // Pick the anchor's horizontal axes (the two local axes most perpendicular to world-up)
            Vector3 axisX = Vector3.ProjectOnPlane(anchor.transform.right, Vector3.up);
            Vector3 axisY = Vector3.ProjectOnPlane(anchor.transform.up, Vector3.up);
            Vector3 axisZ = Vector3.ProjectOnPlane(anchor.transform.forward, Vector3.up);

            // Determine which two local axes span the horizontal footprint
            float dotX = Mathf.Abs(Vector3.Dot(anchor.transform.right.normalized, Vector3.up));
            float dotY = Mathf.Abs(Vector3.Dot(anchor.transform.up.normalized, Vector3.up));
            float dotZ = Mathf.Abs(Vector3.Dot(anchor.transform.forward.normalized, Vector3.up));

            Vector3 flatForward;
            if (dotZ >= dotX && dotZ >= dotY)
            {
                // Standard Meta MRUK: local +Z is vertical, local X & Y span the horizontal tabletop
                planeSizeMeters = new Vector2(Mathf.Abs(vb.size.x), Mathf.Abs(vb.size.y));
                flatForward = axisY.sqrMagnitude > 0.001f ? axisY.normalized : Vector3.forward;
            }
            else if (dotY >= dotX && dotY >= dotZ)
            {
                // Y-up volume: local X & Z span the horizontal tabletop
                planeSizeMeters = new Vector2(Mathf.Abs(vb.size.x), Mathf.Abs(vb.size.z));
                flatForward = axisZ.sqrMagnitude > 0.001f ? axisZ.normalized : Vector3.forward;
            }
            else
            {
                // X-up volume: local Y & Z span the horizontal tabletop
                planeSizeMeters = new Vector2(Mathf.Abs(vb.size.y), Mathf.Abs(vb.size.z));
                flatForward = axisZ.sqrMagnitude > 0.001f ? axisZ.normalized : Vector3.forward;
            }

            yUpRotation = Quaternion.LookRotation(flatForward, Vector3.up);

            // Top surface center sits horizontally at the volume's world center and vertically at exact maxY
            topWorldCenter = new Vector3(worldBounds.center.x, maxY, worldBounds.center.z);
        }

        private static float RefineElevatedSurfaceHeight(MRUKRoom room, Vector3 boxTopCenter)
        {
            if (room == null)
                return boxTopCenter.y;

            // Cast a short vertical ray from 15 cm above the semantic box top downward against the scanned GLOBAL_MESH
            Ray downRay = new Ray(boxTopCenter + Vector3.up * 0.15f, Vector3.down);
            var globalMeshFilter = new LabelFilter(MRUKAnchor.SceneLabels.GLOBAL_MESH);

            if (room.Raycast(downRay, 0.30f, globalMeshFilter, out RaycastHit hit, out _))
            {
                float verticalDelta = Mathf.Abs(hit.point.y - boxTopCenter.y);
                float slope = Vector3.Angle(hit.normal, Vector3.up);
                if (verticalDelta <= 0.10f && slope <= 15f)
                    return hit.point.y;
            }

            return boxTopCenter.y;
        }

        private SemanticSurfaceCategory MapLabelToCategory(MRUKAnchor.SceneLabels label, float elevationMeters)
        {
            if ((label & MRUKAnchor.SceneLabels.FLOOR) != 0)
                return SemanticSurfaceCategory.Floor;

            if ((label & MRUKAnchor.SceneLabels.TABLE) != 0)
                return SemanticSurfaceCategory.Table;

            if ((label & MRUKAnchor.SceneLabels.STORAGE) != 0)
                return SemanticSurfaceCategory.ShelfOrStorage;

            if ((label & MRUKAnchor.SceneLabels.COUCH) != 0)
                return SemanticSurfaceCategory.Couch;

            if ((label & MRUKAnchor.SceneLabels.BED) != 0)
                return SemanticSurfaceCategory.Bed;

            if (allowHorizontalOtherAsDesk && (label & MRUKAnchor.SceneLabels.OTHER) != 0)
            {
                if (elevationMeters >= 0.35f && elevationMeters <= 1.65f)
                    return SemanticSurfaceCategory.Desk;
            }

            return SemanticSurfaceCategory.Unsupported;
        }
    }
}
