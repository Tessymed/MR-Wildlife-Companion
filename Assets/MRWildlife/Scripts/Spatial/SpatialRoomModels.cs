using System;
using System.Collections.Generic;
using UnityEngine;
using MRWildlife.Core;

namespace MRWildlife.Spatial
{
    public enum RoomReadinessTier
    {
        Uninitialized = 0,
        /// <summary>Room has floor + at least one validated elevated surface (table, desk, shelf, couch, etc.).</summary>
        Tier1_FurnishedRoom = 1,
        /// <summary>Room scan has valid floor/bounds but no suitable elevated furniture; spawns freestanding virtual perch.</summary>
        Tier2_MinimalFloorOnly = 2,
        /// <summary>No valid room scan or permission denied; uses head-relative Passthrough fallback anchor.</summary>
        Tier3_PassthroughFallback = 3
    }

    public enum PerchGripType
    {
        FlatSurface = 0,
        CylindricalBranch = 1
    }

    /// <summary>
    /// Raw surface observation produced by Meta MRUK (on Quest 3) or synthetic room test providers (in Editor).
    /// Completely decoupled from room-specific coordinates or hardcoded furniture layouts.
    /// </summary>
    [Serializable]
    public struct RawSurfaceCandidate
    {
        public string surfaceId;
        public SemanticSurfaceCategory category;
        public Vector3 worldCenter;
        public Quaternion worldRotation;
        public Vector3 worldNormal;
        /// <summary>Width (X) and Depth (Z) of the usable horizontal plane in meters.</summary>
        public Vector2 planeSizeMeters;
        public Bounds worldBounds;
        [Range(0f, 1f)] public float scanConfidence;
    }

    /// <summary>
    /// Validated room surface with species-aware clearance, allowed actions, and dynamic suitability score.
    /// Implements PRD Section 4 ("Surface interaction model").
    /// </summary>
    [Serializable]
    public class ValidatedSurface
    {
        public string surfaceId;
        public SemanticSurfaceCategory category;
        public Vector3 worldCenter;
        public Quaternion worldRotation;
        public Vector3 worldNormal;
        public Vector2 planeSizeMeters;
        public Bounds worldBounds;
        public float elevationAboveFloor;
        public float headroomClearanceMeters;
        public float confidence;
        public float suitabilityScore;
        public SurfaceActionFlags allowedActions;
    }

    /// <summary>
    /// Validated landing / perching point dynamically derived for ANY scanned room configuration.
    /// </summary>
    [Serializable]
    public class PerchTarget
    {
        public string targetId;
        public string parentSurfaceId;
        public SemanticSurfaceCategory surfaceCategory;
        public PerchGripType gripType;
        public Vector3 worldPosition;
        public Quaternion worldRotation;
        public float clearanceRadiusMeters;
        public float elevationAboveFloor;
        public bool isHabitatBranchPerch;
        public bool isClimbable;
        public bool isOccupied;
    }

    /// <summary>
    /// Complete room-agnostic spatial understanding result for the active physical environment.
    /// </summary>
    public class RoomSpatialMap
    {
        public RoomReadinessTier readinessTier = RoomReadinessTier.Uninitialized;
        public float floorElevationY;
        public float ceilingElevationY = 2.6f;
        public Bounds roomBounds;
        public List<ValidatedSurface> validatedSurfaces = new List<ValidatedSurface>();
        public List<PerchTarget> perchTargets = new List<PerchTarget>();
        public ValidatedSurface primaryHabitatSurface;
        public PerchTarget recommendedSpawnTarget;
        public Vector3 fallbackFloorPerchPosition;
        public Quaternion fallbackFloorPerchRotation = Quaternion.identity;
        public bool requiresFreestandingFloorPerch;
        public string diagnosticSummary = string.Empty;
    }

    /// <summary>
    /// Abstraction between spatial intelligence and the underlying room provider (Meta MRUK on Quest 3,
    /// synthetic room layouts in Unity Editor, or Passthrough fallback when room scan is absent).
    /// </summary>
    public interface IRoomDataProvider
    {
        bool IsRoomDataAvailable { get; }
        event Action OnRoomDataUpdated;
        void RequestRoomLoad();
        List<RawSurfaceCandidate> QueryRawSurfaces();
        bool TryGetFloorAndCeilingY(out float floorY, out float ceilingY);
        Bounds GetRoomBounds();
    }
}
