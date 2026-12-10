using System;
using System.Collections.Generic;
using UnityEngine;
using MRWildlife.Core;

namespace MRWildlife.Spatial
{
    public enum SyntheticRoomArchetype
    {
        LivingRoom_Furnished = 0,
        SmallOffice_DeskAndShelf = 1,
        EmptyStudio_FloorOnly = 2,
        NoScan_PassthroughFallback = 3
    }

    /// <summary>
    /// Editor/Desktop simulator implementing IRoomDataProvider so we can test room-agnostic placement,
    /// perch generation, and fallback tiers across diverse room layouts before and alongside Quest 3 testing.
    /// </summary>
    public class SyntheticRoomTestProvider : MonoBehaviour, IRoomDataProvider
    {
        [Header("Room Archetype Simulation (PRD QA Matrix)")]
        [SerializeField] private SyntheticRoomArchetype roomArchetype = SyntheticRoomArchetype.LivingRoom_Furnished;
        [SerializeField] private bool autoLoadOnStart = true;

        private readonly List<RawSurfaceCandidate> _surfaces = new List<RawSurfaceCandidate>();
        private Bounds _roomBounds = new Bounds(new Vector3(0f, 1.35f, 0f), new Vector3(4.5f, 2.7f, 4.5f));
        private float _floorY = 0f;
        private float _ceilingY = 2.7f;

        public bool IsRoomDataAvailable { get; private set; }
        public SyntheticRoomArchetype ActiveArchetype => roomArchetype;
        public event Action OnRoomDataUpdated;

        private void Start()
        {
            if (autoLoadOnStart)
                RequestRoomLoad();
        }

        public void SetArchetypeAndReload(SyntheticRoomArchetype archetype)
        {
            roomArchetype = archetype;
            RequestRoomLoad();
        }

        [ContextMenu("Reload Synthetic Room")]
        public void RequestRoomLoad()
        {
            _surfaces.Clear();
            IsRoomDataAvailable = false;

            switch (roomArchetype)
            {
                case SyntheticRoomArchetype.LivingRoom_Furnished:
                    _roomBounds = new Bounds(new Vector3(0f, 1.35f, 0.5f), new Vector3(5.0f, 2.7f, 5.0f));
                    AddSurface("floor_main", SemanticSurfaceCategory.Floor, new Vector3(0f, 0f, 0.5f), new Vector2(5.0f, 5.0f));
                    AddSurface("coffee_table", SemanticSurfaceCategory.Table, new Vector3(0.15f, 0.52f, 1.65f), new Vector2(1.1f, 0.65f));
                    AddSurface("side_shelf", SemanticSurfaceCategory.ShelfOrStorage, new Vector3(-1.45f, 1.15f, 1.85f), new Vector2(0.95f, 0.38f));
                    AddSurface("couch_seat", SemanticSurfaceCategory.Couch, new Vector3(1.55f, 0.45f, 1.40f), new Vector2(1.8f, 0.85f));
                    IsRoomDataAvailable = true;
                    break;

                case SyntheticRoomArchetype.SmallOffice_DeskAndShelf:
                    _roomBounds = new Bounds(new Vector3(0f, 1.25f, 0.4f), new Vector3(2.8f, 2.5f, 3.0f));
                    AddSurface("floor_office", SemanticSurfaceCategory.Floor, new Vector3(0f, 0f, 0.4f), new Vector2(2.8f, 3.0f));
                    AddSurface("work_desk", SemanticSurfaceCategory.Desk, new Vector3(0f, 0.76f, 1.35f), new Vector2(1.4f, 0.72f));
                    AddSurface("wall_shelf", SemanticSurfaceCategory.ShelfOrStorage, new Vector3(0.95f, 1.42f, 1.10f), new Vector2(0.75f, 0.28f));
                    IsRoomDataAvailable = true;
                    break;

                case SyntheticRoomArchetype.EmptyStudio_FloorOnly:
                    _roomBounds = new Bounds(new Vector3(0f, 1.4f, 0.5f), new Vector3(4.0f, 2.8f, 4.0f));
                    AddSurface("floor_empty", SemanticSurfaceCategory.Floor, new Vector3(0f, 0f, 0.5f), new Vector2(4.0f, 4.0f));
                    IsRoomDataAvailable = true;
                    break;

                case SyntheticRoomArchetype.NoScan_PassthroughFallback:
                    _roomBounds = new Bounds(Vector3.zero, Vector3.zero);
                    IsRoomDataAvailable = false;
                    break;
            }

            OnRoomDataUpdated?.Invoke();
        }

        public List<RawSurfaceCandidate> QueryRawSurfaces() => new List<RawSurfaceCandidate>(_surfaces);

        public bool TryGetFloorAndCeilingY(out float floorY, out float ceilingY)
        {
            floorY = _floorY;
            ceilingY = _ceilingY;
            return IsRoomDataAvailable;
        }

        public Bounds GetRoomBounds() => _roomBounds;

        private void AddSurface(string id, SemanticSurfaceCategory category, Vector3 center, Vector2 size)
        {
            _surfaces.Add(new RawSurfaceCandidate
            {
                surfaceId = id,
                category = category,
                worldCenter = center,
                worldRotation = Quaternion.identity,
                worldNormal = Vector3.up,
                planeSizeMeters = size,
                worldBounds = new Bounds(center, new Vector3(size.x, 0.05f, size.y)),
                scanConfidence = 0.95f
            });
        }
    }
}
