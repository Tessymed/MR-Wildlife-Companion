using System;
using System.Collections.Generic;
using UnityEngine;

namespace MRWildlife.Core
{
    [Flags]
    public enum MovementCapabilities
    {
        None = 0,
        FloorWalk = 1 << 0,
        Perch = 1 << 1,
        ShortFlight = 1 << 2,
        BranchClimb = 1 << 3
    }

    [Flags]
    public enum SurfaceActionFlags
    {
        None = 0,
        Land = 1 << 0,
        Walk = 1 << 1,
        Investigate = 1 << 2,
        Rest = 1 << 3,
        PlaceHabitatProp = 1 << 4,
        Climb = 1 << 5
    }

    public enum SemanticSurfaceCategory
    {
        Unsupported = 0,
        Floor = 1,
        Table = 2,
        Desk = 3,
        ShelfOrStorage = 4,
        Couch = 5,
        Bed = 6,
        WallLedge = 7,
        AuthoredBranchPerch = 8,
        VirtualFallbackFloor = 9
    }

    [Serializable]
    public struct BehaviorWeightEntry
    {
        public string behaviorId;
        public string factualLabel;
        [Range(0f, 10f)] public float baseWeight;
        [Min(0f)] public float cooldownSeconds;
        [Min(0.5f)] public float minDurationSeconds;
        [Min(0.5f)] public float maxDurationSeconds;
        public bool requiresElevatedPerch;
        public bool requiresForagingProp;
        public bool requiresClimbableBranch;
    }

    /// <summary>
    /// Reusable ScriptableObject configuration for a wildlife species (PRD Section 9).
    /// Additional species are added by creating new SpeciesProfileConfig assets rather than duplicating code.
    /// </summary>
    [CreateAssetMenu(fileName = "SpeciesProfile_New", menuName = "MR Wildlife/Species Profile Config", order = 1)]
    public class SpeciesProfileConfig : ScriptableObject
    {
        [Header("Identity & Governance")]
        public string speciesId = "psittacus_erithacus";
        public string commonName = "African Grey Parrot";
        public string scientificName = "Psittacus erithacus";
        public TextAsset knowledgeBaseJson;

        [Header("Real-World Dimensions (Meters)")]
        [Min(0.05f)] public float bodyLengthMeters = 0.33f;
        [Min(0.05f)] public float standingHeightMeters = 0.26f;
        [Min(0.05f)] public float wingspanMeters = 0.49f;
        [Min(0.05f)] public float bodyRadiusMeters = 0.14f;

        [Header("Movement & Locomotion")]
        public MovementCapabilities allowedMovements =
            MovementCapabilities.FloorWalk |
            MovementCapabilities.Perch |
            MovementCapabilities.ShortFlight |
            MovementCapabilities.BranchClimb;

        [Min(0.05f)] public float walkSpeedMps = 0.22f;
        [Min(0.2f)] public float shortFlightSpeedMps = 1.35f;
        [Min(0.5f)] public float maxSingleFlightDistanceMeters = 3.2f;
        [Min(0.15f)] public float flightClearanceRadiusMeters = 0.32f;

        [Header("Room-Agnostic Surface & Perch Preferences")]
        [Tooltip("Minimum flat width/depth required on any real-world surface before accepting it as a perch or prop target.")]
        [Min(0.10f)] public float minSurfaceSpanMeters = 0.22f;
        [Tooltip("Minimum vertical headroom above a surface so the animal can land and take off without clipping.")]
        [Min(0.25f)] public float minHeadroomMeters = 0.50f;
        [Tooltip("Preferred perch elevation range above the room floor (meters).")]
        public Vector2 preferredPerchHeightRange = new Vector2(0.55f, 1.75f);
        [Tooltip("Minimum safe distance from surface edge so feet never overhang or float.")]
        [Min(0.04f)] public float surfaceEdgeInsetMeters = 0.12f;
        [Tooltip("Priority order of semantic surfaces this species prefers across any room layout.")]
        public List<SemanticSurfaceCategory> preferredSurfaces = new List<SemanticSurfaceCategory>
        {
            SemanticSurfaceCategory.AuthoredBranchPerch,
            SemanticSurfaceCategory.Table,
            SemanticSurfaceCategory.Desk,
            SemanticSurfaceCategory.ShelfOrStorage,
            SemanticSurfaceCategory.Couch,
            SemanticSurfaceCategory.Floor
        };

        [Header("Safety & Personal Space Rules (PRD Section 11)")]
        [Tooltip("Hard cylinder radius around the user's head that flight paths and targets must NEVER enter.")]
        [Min(0.45f)] public float userFaceExclusionRadiusMeters = 0.70f;
        [Tooltip("Comfortable observation / cautious hand-inspection standoff distance.")]
        [Min(0.55f)] public float comfortableApproachDistanceMeters = 0.95f;
        [Tooltip("Preferred initial spawn distance range from the user's head.")]
        public Vector2 spawnDistanceRangeMeters = new Vector2(1.35f, 2.40f);
        [Tooltip("If user moves closer than this quickly, wild species triggers Alert/Retreat.")]
        [Min(0.35f)] public float startleProximityMeters = 0.55f;
        public bool allowDirectPetting = false;

        [Header("Asset References (Assigned in WP4 & WP8)")]
        public GameObject animalPrefab;
        public GameObject fallbackGreyboxPrefab;
        public GameObject authoredPerchPrefab;
        public GameObject freestandingFloorPerchPrefab;
        public List<GameObject> foragingPropPrefabs = new List<GameObject>();
        public List<AudioClip> naturalCallClips = new List<AudioClip>();
        public AudioClip ambientHabitatLoop;

        [Header("Behavior Repertoire & Weights")]
        public List<BehaviorWeightEntry> behaviors = new List<BehaviorWeightEntry>
        {
            new BehaviorWeightEntry
            {
                behaviorId = "perch_scan",
                factualLabel = "perch scan animation",
                baseWeight = 3.5f,
                cooldownSeconds = 4f,
                minDurationSeconds = 5f,
                maxDurationSeconds = 11f,
                requiresElevatedPerch = false
            },
            new BehaviorWeightEntry
            {
                behaviorId = "short_flight",
                factualLabel = "short controlled flight animation",
                baseWeight = 2.0f,
                cooldownSeconds = 12f,
                minDurationSeconds = 2f,
                maxDurationSeconds = 4.5f,
                requiresElevatedPerch = false
            },
            new BehaviorWeightEntry
            {
                behaviorId = "beak_assisted_climb",
                factualLabel = "beak-assisted climbing animation",
                baseWeight = 1.8f,
                cooldownSeconds = 14f,
                minDurationSeconds = 4f,
                maxDurationSeconds = 8f,
                requiresClimbableBranch = true
            },
            new BehaviorWeightEntry
            {
                behaviorId = "forage_investigate",
                factualLabel = "foraging investigation animation",
                baseWeight = 2.4f,
                cooldownSeconds = 10f,
                minDurationSeconds = 5f,
                maxDurationSeconds = 10f,
                requiresForagingProp = true
            },
            new BehaviorWeightEntry
            {
                behaviorId = "preen_groom",
                factualLabel = "feather preening animation",
                baseWeight = 1.4f,
                cooldownSeconds = 18f,
                minDurationSeconds = 6f,
                maxDurationSeconds = 12f,
                requiresElevatedPerch = true
            },
            new BehaviorWeightEntry
            {
                behaviorId = "vocalize_wild_call",
                factualLabel = "species vocalization playback",
                baseWeight = 1.6f,
                cooldownSeconds = 15f,
                minDurationSeconds = 1.5f,
                maxDurationSeconds = 3.5f
            }
        };
    }
}
