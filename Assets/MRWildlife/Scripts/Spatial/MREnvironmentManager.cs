using System;
using System.Collections.Generic;
using UnityEngine;
using MRWildlife.Core;

namespace MRWildlife.Spatial
{
    /// <summary>
    /// PRD Section 9: MR Environment Manager.
    /// Consumes ANY IRoomDataProvider (Meta MRUK on Quest 3 or SyntheticRoomTestProvider in Editor),
    /// runs RoomAffordanceAnalyzer, publishes ROOM_READY on the AnimalEventBus, and renders optional
    /// debug gizmos to verify surfaces and perch clearance in any room configuration.
    /// </summary>
    public class MREnvironmentManager : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private SpeciesProfileConfig activeSpecies;
        [SerializeField] private Transform userHeadTransform;
        [SerializeField] private MonoBehaviour roomDataProviderBehaviour;
        [SerializeField] private LayerMask roomObstacleMask;

        [Header("Debug Visualization")]
        [SerializeField] private bool drawSceneGizmos = true;

        private IRoomDataProvider _provider;

        public RoomSpatialMap CurrentSpatialMap { get; private set; }
        public event Action<RoomSpatialMap> OnSpatialMapReady;

        private void Awake()
        {
            if (userHeadTransform == null && Camera.main != null)
                userHeadTransform = Camera.main.transform;

            _provider = roomDataProviderBehaviour as IRoomDataProvider ?? GetComponent<IRoomDataProvider>();
        }

        private void OnEnable()
        {
            if (_provider != null)
                _provider.OnRoomDataUpdated += RebuildSpatialMap;
        }

        private void OnDisable()
        {
            if (_provider != null)
                _provider.OnRoomDataUpdated -= RebuildSpatialMap;
        }

        [ContextMenu("Rebuild Spatial Map")]
        public void RebuildSpatialMap()
        {
            if (activeSpecies == null)
            {
                Debug.LogWarning("[MREnvironmentManager] No SpeciesProfileConfig assigned. Create one via Assets > Create > MR Wildlife > Species Profile Config.");
                return;
            }

            List<RawSurfaceCandidate> rawSurfaces = _provider != null && _provider.IsRoomDataAvailable
                ? _provider.QueryRawSurfaces()
                : new List<RawSurfaceCandidate>();

            float floorY = 0f;
            float ceilingY = 2.6f;
            Bounds bounds = new Bounds(Vector3.zero, Vector3.zero);

            if (_provider != null && _provider.IsRoomDataAvailable)
            {
                _provider.TryGetFloorAndCeilingY(out floorY, out ceilingY);
                bounds = _provider.GetRoomBounds();
            }

            CurrentSpatialMap = RoomAffordanceAnalyzer.AnalyzeRoom(
                rawSurfaces,
                activeSpecies,
                userHeadTransform,
                floorY,
                ceilingY,
                bounds,
                roomObstacleMask);

            Debug.Log($"[MREnvironmentManager] {CurrentSpatialMap.diagnosticSummary}");

            AnimalEventBus.Instance.Publish(new AnimalContextEvent
            {
                eventType = AnimalEventType.RoomReady,
                speciesId = activeSpecies.speciesId,
                behaviorId = "room_analyzed",
                factualLabel = CurrentSpatialMap.readinessTier.ToString(),
                surfaceType = CurrentSpatialMap.recommendedSpawnTarget != null
                    ? CurrentSpatialMap.recommendedSpawnTarget.surfaceCategory.ToString().ToLowerInvariant()
                    : "none",
                evidenceType = "spatial_system",
                metadata = CurrentSpatialMap.diagnosticSummary
            });

            OnSpatialMapReady?.Invoke(CurrentSpatialMap);
        }

        private void OnDrawGizmos()
        {
            if (!drawSceneGizmos || CurrentSpatialMap == null)
                return;

            foreach (var surface in CurrentSpatialMap.validatedSurfaces)
            {
                Gizmos.color = surface.category == SemanticSurfaceCategory.Floor
                    ? new Color(0.2f, 0.7f, 1f, 0.18f)
                    : new Color(0.2f, 0.95f, 0.45f, 0.35f);

                Gizmos.matrix = Matrix4x4.TRS(surface.worldCenter, surface.worldRotation, Vector3.one);
                Gizmos.DrawCube(Vector3.zero, new Vector3(surface.planeSizeMeters.x, 0.02f, surface.planeSizeMeters.y));
                Gizmos.DrawWireCube(Vector3.zero, new Vector3(surface.planeSizeMeters.x, 0.02f, surface.planeSizeMeters.y));
            }

            Gizmos.matrix = Matrix4x4.identity;

            foreach (var perch in CurrentSpatialMap.perchTargets)
            {
                bool isSpawn = perch == CurrentSpatialMap.recommendedSpawnTarget;
                Gizmos.color = isSpawn ? Color.yellow : Color.cyan;
                Gizmos.DrawWireSphere(perch.worldPosition, perch.clearanceRadiusMeters * 0.5f);
                Gizmos.DrawRay(perch.worldPosition, perch.worldRotation * Vector3.forward * 0.28f);
            }
        }
    }
}
