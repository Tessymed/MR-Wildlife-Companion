using System;
using System.Collections;
using System.Collections.Generic;
using Meta.XR.MRUtilityKit;
using MRWildlife.Core;
using UnityEngine;

namespace MRWildlife.Spatial
{
    /// <summary>
    /// WP2 Room-Agnostic Meta MRUK Room Data Provider.
    /// Bridges ANY physical Quest 3 room (or any MRUK simulated Editor room) into our SDK-independent
    /// IRoomDataProvider contract so RoomAffordanceAnalyzer works seamlessly across furnished rooms (Tier 1),
    /// minimal floor-only rooms (Tier 2), and unscanned / permission-denied Passthrough fallback (Tier 3).
    /// </summary>
    public class MrukRoomDataProvider : MonoBehaviour, IRoomDataProvider
    {
        [Header("MRUK Room Loading")]
        [Tooltip("If MRUK has not produced a room within this timeout, trigger Tier 3 Passthrough Fallback so the encounter always starts.")]
        [SerializeField, Min(1f)] private float fallbackTimeoutSeconds = 4.5f;

        [Tooltip("Treat horizontal 'OTHER' room anchors at table/desk height (0.40 m - 1.75 m) as valid Desk/Table surfaces.")]
        [SerializeField] private bool allowHorizontalOtherAsDesk = true;

        [Tooltip("Maximum deviation from world-up (degrees) for an MRUK anchor surface to be exported as a horizontal candidate.")]
        [SerializeField, Range(5f, 25f)] private float maxHorizontalSlopeDegrees = 15f;

        private readonly List<RawSurfaceCandidate> _cachedSurfaces = new List<RawSurfaceCandidate>();
        private MRUKRoom _activeRoom;
        private Bounds _roomBounds = new Bounds(Vector3.zero, Vector3.zero);
        private float _floorY;
        private float _ceilingY = 2.6f;
        private bool _hasNotifiedOnce;
        private Coroutine _fallbackCoroutine;

        public bool IsRoomDataAvailable { get; private set; }
        public MRUKRoom ActiveRoom => _activeRoom;
        public event Action OnRoomDataUpdated;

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

        private IEnumerator SubscribeWhenMrukReady()
        {
            while (MRUK.Instance == null)
                yield return null;

            MRUK.Instance.RegisterSceneLoadedCallback(HandleSceneLoaded);
            MRUK.Instance.RoomCreatedEvent.AddListener(HandleRoomChanged);
            MRUK.Instance.RoomUpdatedEvent.AddListener(HandleRoomChanged);
            MRUK.Instance.RoomRemovedEvent.AddListener(HandleRoomRemoved);

            if (MRUK.Instance.IsInitialized && MRUK.Instance.GetCurrentRoom() != null)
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
            if (room != null)
                _activeRoom = room;
            RefreshFromCurrentRoom();
        }

        private void HandleRoomRemoved(MRUKRoom room)
        {
            if (_activeRoom == room)
                _activeRoom = null;
            RefreshFromCurrentRoom();
        }

        private void RefreshFromCurrentRoom()
        {
            _cachedSurfaces.Clear();

            if (MRUK.Instance != null)
            {
                _activeRoom = MRUK.Instance.GetCurrentRoom();
                if (_activeRoom == null && MRUK.Instance.Rooms.Count > 0)
                    _activeRoom = MRUK.Instance.Rooms[0];
            }

            if (_activeRoom == null || _activeRoom.Anchors == null || _activeRoom.Anchors.Count == 0)
            {
                IsRoomDataAvailable = false;
                _hasNotifiedOnce = true;
                OnRoomDataUpdated?.Invoke();
                return;
            }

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

            Debug.Log($"[MrukRoomDataProvider] Extracted {_cachedSurfaces.Count} horizontal surface candidates from MRUK room '{_activeRoom.name}' (floorY={_floorY:F2}m, ceilingY={_ceilingY:F2}m).");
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

            // In Meta MRUK, both Plane anchors and Volume anchors orient their local +Z (transform.forward)
            // outward from the primary/top face, with local X & Y spanning the horizontal plane.
            Vector3 worldNormal = anchor.transform.forward;
            float slopeToUp = Vector3.Angle(worldNormal, Vector3.up);
            if (slopeToUp > maxHorizontalSlopeDegrees)
                return false;

            Vector3 topSurfaceWorldCenter;
            Vector2 planeSize;
            Bounds worldBounds;

            if (anchor.VolumeBounds.HasValue)
            {
                Bounds vb = anchor.VolumeBounds.Value;
                Vector3 localTopCenter = new Vector3(vb.center.x, vb.center.y, vb.max.z);
                topSurfaceWorldCenter = anchor.transform.TransformPoint(localTopCenter);
                planeSize = new Vector2(Mathf.Abs(vb.size.x), Mathf.Abs(vb.size.y));

                Vector3 worldVolCenter = anchor.transform.TransformPoint(vb.center);
                worldBounds = new Bounds(worldVolCenter, new Vector3(planeSize.x, Mathf.Abs(vb.size.z), planeSize.y));
            }
            else if (anchor.PlaneRect.HasValue)
            {
                Rect pr = anchor.PlaneRect.Value;
                Vector3 localCenter = new Vector3(pr.center.x, pr.center.y, 0f);
                topSurfaceWorldCenter = anchor.transform.TransformPoint(localCenter);
                planeSize = new Vector2(Mathf.Abs(pr.width), Mathf.Abs(pr.height));
                worldBounds = new Bounds(topSurfaceWorldCenter, new Vector3(planeSize.x, 0.04f, planeSize.y));
            }
            else
            {
                return false;
            }

            if (planeSize.x < 0.08f || planeSize.y < 0.08f)
                return false;

            float elevation = topSurfaceWorldCenter.y - _floorY;
            SemanticSurfaceCategory category = MapLabelToCategory(anchor.Label, elevation);
            if (category == SemanticSurfaceCategory.Unsupported)
                return false;

            // Convert MRUK's Z-up anchor frame into our Y-up horizontal surface frame
            // (local X = planeSize.x, local Z = planeSize.y, local Y = worldNormal).
            Vector3 flatForward = Vector3.ProjectOnPlane(anchor.transform.up, Vector3.up);
            if (flatForward.sqrMagnitude < 0.001f)
                flatForward = Vector3.forward;
            Quaternion yUpRotation = Quaternion.LookRotation(flatForward.normalized, worldNormal.normalized);

            candidate = new RawSurfaceCandidate
            {
                surfaceId = $"mruk_{anchor.Label.ToString().ToLowerInvariant()}_{index}",
                category = category,
                worldCenter = topSurfaceWorldCenter,
                worldRotation = yUpRotation,
                worldNormal = worldNormal.normalized,
                planeSizeMeters = planeSize,
                worldBounds = worldBounds,
                scanConfidence = 0.92f
            };
            return true;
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
                if (elevationMeters >= 0.40f && elevationMeters <= 1.75f)
                    return SemanticSurfaceCategory.Desk;
            }

            return SemanticSurfaceCategory.Unsupported;
        }
    }
}
