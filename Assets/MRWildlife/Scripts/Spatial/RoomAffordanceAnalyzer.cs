using System;
using System.Collections.Generic;
using UnityEngine;
using MRWildlife.Core;

namespace MRWildlife.Spatial
{
    /// <summary>
    /// Room-agnostic spatial affordance analyzer (PRD Sections 4 & 11).
    /// Evaluates ANY scanned physical room (bedroom, living room, office, empty studio, or unscanned fallback)
    /// without hardcoded coordinates, generating validated surfaces, safe perch points, habitat anchor sites,
    /// and personal-space-safe flight corridors.
    /// </summary>
    public static class RoomAffordanceAnalyzer
    {
        private const float MaxAllowedSlopeDegrees = 14f;
        private const float MinConfidenceThreshold = 0.45f;

        public static RoomSpatialMap AnalyzeRoom(
            IReadOnlyList<RawSurfaceCandidate> rawSurfaces,
            SpeciesProfileConfig species,
            Transform userHeadTransform,
            float floorY,
            float ceilingY,
            Bounds roomBounds,
            LayerMask obstacleMask = default)
        {
            var map = new RoomSpatialMap
            {
                floorElevationY = floorY,
                ceilingElevationY = ceilingY > floorY + 1.5f ? ceilingY : floorY + 2.6f,
                roomBounds = roomBounds
            };

            Vector3 userPos = userHeadTransform != null ? userHeadTransform.position : new Vector3(0f, floorY + 1.5f, 0f);
            Vector3 userForwardFlat = userHeadTransform != null
                ? Vector3.ProjectOnPlane(userHeadTransform.forward, Vector3.up).normalized
                : Vector3.forward;
            if (userForwardFlat.sqrMagnitude < 0.001f)
                userForwardFlat = Vector3.forward;

            // Tier 3 Fallback: no scanned surfaces at all (permission denied / unscanned / outdoor-like)
            if (rawSurfaces == null || rawSurfaces.Count == 0)
            {
                BuildPassthroughFallbackMap(map, species, userPos, userForwardFlat);
                return map;
            }

            // 1. Validate & score every discovered room surface dynamically
            foreach (var raw in rawSurfaces)
            {
                if (!TryValidateSurface(raw, species, floorY, map.ceilingElevationY, userPos, userForwardFlat, obstacleMask, out var validated))
                    continue;

                map.validatedSurfaces.Add(validated);
            }

            map.validatedSurfaces.Sort((a, b) => b.suitabilityScore.CompareTo(a.suitabilityScore));

            // 2. Generate safe inset perch points on elevated validated surfaces
            ValidatedSurface bestHabitatSurface = null;
            int perchCounter = 0;

            foreach (var surface in map.validatedSurfaces)
            {
                if (surface.category == SemanticSurfaceCategory.Floor ||
                    surface.category == SemanticSurfaceCategory.VirtualFallbackFloor)
                    continue;

                if (bestHabitatSurface == null && (surface.allowedActions & SurfaceActionFlags.PlaceHabitatProp) != 0)
                    bestHabitatSurface = surface;

                if ((surface.allowedActions & SurfaceActionFlags.Land) == 0)
                    continue;

                var generatedPerches = GeneratePerchTargetsForSurface(surface, species, userPos, ref perchCounter, obstacleMask);
                map.perchTargets.AddRange(generatedPerches);
            }

            // 3. Classify Room Readiness Tier cleanly for ANY room configuration
            if (map.perchTargets.Count > 0)
            {
                map.readinessTier = RoomReadinessTier.Tier1_FurnishedRoom;
                map.primaryHabitatSurface = bestHabitatSurface ?? FindHighestScoringSurface(map.validatedSurfaces, excludeFloor: true);
                map.requiresFreestandingFloorPerch = false;
                map.recommendedSpawnTarget = SelectBestInitialSpawnPerch(map.perchTargets, species, userPos, userForwardFlat);
                map.diagnosticSummary =
                    $"Tier 1 (Furnished Room): {map.validatedSurfaces.Count} validated surfaces, {map.perchTargets.Count} safe perches.";
            }
            else if (HasValidatedFloor(map.validatedSurfaces))
            {
                // Tier 2: Minimal / Empty Room (floor & walls only) -> spawn freestanding rainforest perch on validated floor
                map.readinessTier = RoomReadinessTier.Tier2_MinimalFloorOnly;
                map.requiresFreestandingFloorPerch = true;
                ComputeFreestandingFloorPerch(map, species, userPos, userForwardFlat, obstacleMask);
                map.diagnosticSummary =
                    "Tier 2 (Minimal Room): Valid floor detected without elevated furniture; freestanding virtual perch enabled.";
            }
            else
            {
                BuildPassthroughFallbackMap(map, species, userPos, userForwardFlat);
            }

            return map;
        }

        /// <summary>
        /// Checks whether a short indoor flight path between two targets is clear of geometry
        /// and NEVER crosses the user's face or personal-space exclusion cylinder (PRD Page 4 & 11).
        /// </summary>
        public static bool IsFlightCorridorSafe(
            Vector3 fromWorldPos,
            Vector3 toWorldPos,
            SpeciesProfileConfig species,
            Vector3 userHeadWorldPos,
            LayerMask obstacleMask)
        {
            float distance = Vector3.Distance(fromWorldPos, toWorldPos);
            if (distance < 0.35f || distance > species.maxSingleFlightDistanceMeters)
                return false;

            // Sample gentle upward flight arc (realistic short bird hop/flight trajectory)
            const int samples = 8;
            float arcHeight = Mathf.Clamp(distance * 0.18f, 0.12f, 0.45f);
            Vector3 prevPoint = fromWorldPos + Vector3.up * 0.12f;

            for (int i = 1; i <= samples; i++)
            {
                float t = i / (float)samples;
                Vector3 linear = Vector3.Lerp(fromWorldPos, toWorldPos, t);
                float parabola = 4f * t * (1f - t) * arcHeight;
                Vector3 currentPoint = linear + Vector3.up * (0.12f + parabola);

                // Hard personal-space cylinder check around user's head
                Vector2 flatPoint = new Vector2(currentPoint.x, currentPoint.z);
                Vector2 flatHead = new Vector2(userHeadWorldPos.x, userHeadWorldPos.z);
                float horizontalDistToUser = Vector2.Distance(flatPoint, flatHead);
                float verticalDeltaToHead = Mathf.Abs(currentPoint.y - userHeadWorldPos.y);

                if (horizontalDistToUser < species.userFaceExclusionRadiusMeters && verticalDeltaToHead < 0.75f)
                    return false;

                // Physics clearance check against room mesh / furniture colliders
                if (obstacleMask.value != 0)
                {
                    Vector3 segment = currentPoint - prevPoint;
                    float segLen = segment.magnitude;
                    if (segLen > 0.01f &&
                        Physics.SphereCast(prevPoint, species.flightClearanceRadiusMeters * 0.65f, segment / segLen, out _, segLen, obstacleMask, QueryTriggerInteraction.Ignore))
                    {
                        return false;
                    }
                }

                prevPoint = currentPoint;
            }

            return true;
        }

        private static bool TryValidateSurface(
            RawSurfaceCandidate raw,
            SpeciesProfileConfig species,
            float floorY,
            float ceilingY,
            Vector3 userPos,
            Vector3 userForwardFlat,
            LayerMask obstacleMask,
            out ValidatedSurface validated)
        {
            validated = null;

            if (raw.category == SemanticSurfaceCategory.Unsupported)
                return false;

            if (raw.scanConfidence < MinConfidenceThreshold)
                return false;

            // Reject slanted/vertical surfaces for horizontal perching
            float slopeAngle = Vector3.Angle(raw.worldNormal, Vector3.up);
            if (slopeAngle > MaxAllowedSlopeDegrees)
                return false;

            // Reject narrow/unstable ledges
            float minSpan = Mathf.Min(raw.planeSizeMeters.x, raw.planeSizeMeters.y);
            if (minSpan < species.minSurfaceSpanMeters)
                return false;

            float elevation = raw.worldCenter.y - floorY;
            float headroom = EstimateHeadroom(raw.worldCenter, ceilingY, obstacleMask);
            if (headroom < species.minHeadroomMeters)
                return false;

            SurfaceActionFlags actions = DetermineAllowedActions(raw.category, minSpan, elevation, species);
            if (actions == SurfaceActionFlags.None)
                return false;

            float score = ScoreSurface(raw, species, elevation, headroom, userPos, userForwardFlat);

            validated = new ValidatedSurface
            {
                surfaceId = raw.surfaceId,
                category = raw.category,
                worldCenter = raw.worldCenter,
                worldRotation = raw.worldRotation,
                worldNormal = raw.worldNormal.normalized,
                planeSizeMeters = raw.planeSizeMeters,
                worldBounds = raw.worldBounds,
                elevationAboveFloor = elevation,
                headroomClearanceMeters = headroom,
                confidence = raw.scanConfidence,
                suitabilityScore = score,
                allowedActions = actions
            };

            return true;
        }

        private static SurfaceActionFlags DetermineAllowedActions(
            SemanticSurfaceCategory category,
            float minSpanMeters,
            float elevationMeters,
            SpeciesProfileConfig species)
        {
            switch (category)
            {
                case SemanticSurfaceCategory.Table:
                case SemanticSurfaceCategory.Desk:
                case SemanticSurfaceCategory.ShelfOrStorage:
                    var flags = SurfaceActionFlags.Land | SurfaceActionFlags.Walk | SurfaceActionFlags.Investigate | SurfaceActionFlags.Rest;
                    if (minSpanMeters >= 0.35f && elevationMeters >= 0.45f && elevationMeters <= 1.65f)
                        flags |= SurfaceActionFlags.PlaceHabitatProp;
                    return flags;

                case SemanticSurfaceCategory.Couch:
                case SemanticSurfaceCategory.Bed:
                    // PRD Page 5: "A table may support landing or investigation; a sofa may support approach or rest"
                    return SurfaceActionFlags.Land | SurfaceActionFlags.Rest;

                case SemanticSurfaceCategory.AuthoredBranchPerch:
                    return SurfaceActionFlags.Land | SurfaceActionFlags.Rest | SurfaceActionFlags.Climb;

                case SemanticSurfaceCategory.Floor:
                case SemanticSurfaceCategory.VirtualFallbackFloor:
                    return (species.allowedMovements & MovementCapabilities.FloorWalk) != 0
                        ? SurfaceActionFlags.Walk | SurfaceActionFlags.Investigate
                        : SurfaceActionFlags.None;

                default:
                    return SurfaceActionFlags.None;
            }
        }

        private static float ScoreSurface(
            RawSurfaceCandidate raw,
            SpeciesProfileConfig species,
            float elevation,
            float headroom,
            Vector3 userPos,
            Vector3 userForwardFlat)
        {
            float score = raw.scanConfidence * 20f;

            // Species preference rank
            int prefIndex = species.preferredSurfaces.IndexOf(raw.category);
            score += prefIndex >= 0 ? Mathf.Max(5f, 35f - prefIndex * 6f) : 0f;

            // Elevation comfort band bonus
            if (elevation >= species.preferredPerchHeightRange.x && elevation <= species.preferredPerchHeightRange.y)
                score += 25f;
            else if (raw.category != SemanticSurfaceCategory.Floor)
                score -= 10f;

            // Distance & sightline relative to user
            Vector3 toSurface = raw.worldCenter - userPos;
            float flatDist = new Vector2(toSurface.x, toSurface.z).magnitude;
            if (flatDist >= species.spawnDistanceRangeMeters.x && flatDist <= species.spawnDistanceRangeMeters.y)
                score += 20f;
            else if (flatDist < species.userFaceExclusionRadiusMeters)
                score -= 40f;

            Vector3 flatDir = Vector3.ProjectOnPlane(toSurface, Vector3.up).normalized;
            float viewDot = Vector3.Dot(userForwardFlat, flatDir);
            score += Mathf.Clamp01((viewDot + 1f) * 0.5f) * 15f;

            // Headroom & generous area bonus
            score += Mathf.Clamp(headroom, 0f, 1.5f) * 6f;
            float area = raw.planeSizeMeters.x * raw.planeSizeMeters.y;
            score += Mathf.Clamp(area, 0f, 2f) * 5f;

            return score;
        }

        private static List<PerchTarget> GeneratePerchTargetsForSurface(
            ValidatedSurface surface,
            SpeciesProfileConfig species,
            Vector3 userPos,
            ref int perchCounter,
            LayerMask obstacleMask)
        {
            var targets = new List<PerchTarget>();
            float inset = species.surfaceEdgeInsetMeters;
            float usableX = Mathf.Max(0f, surface.planeSizeMeters.x - inset * 2f);
            float usableZ = Mathf.Max(0f, surface.planeSizeMeters.y - inset * 2f);

            // Generate 1 center target for compact surfaces, up to 3 well-spaced points on larger tables/desks
            var localOffsets = new List<Vector3> { Vector3.zero };
            if (usableX >= 0.65f)
            {
                localOffsets.Add(new Vector3(-usableX * 0.35f, 0f, 0f));
                localOffsets.Add(new Vector3(usableX * 0.35f, 0f, 0f));
            }
            else if (usableZ >= 0.65f)
            {
                localOffsets.Add(new Vector3(0f, 0f, -usableZ * 0.35f));
                localOffsets.Add(new Vector3(0f, 0f, usableZ * 0.35f));
            }

            foreach (var localOffset in localOffsets)
            {
                Vector3 worldPos = surface.worldCenter + surface.worldRotation * localOffset;

                // Ensure point is outside the immediate head-exclusion radius if user is standing right next to it
                float flatDistToUser = Vector2.Distance(new Vector2(worldPos.x, worldPos.z), new Vector2(userPos.x, userPos.z));
                if (flatDistToUser < species.userFaceExclusionRadiusMeters * 0.85f)
                    continue;

                if (obstacleMask.value != 0 &&
                    Physics.CheckSphere(worldPos + Vector3.up * (species.standingHeightMeters * 0.55f), species.bodyRadiusMeters * 0.8f, obstacleMask, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }

                Vector3 lookDir = Vector3.ProjectOnPlane(userPos - worldPos, Vector3.up);
                Quaternion rot = lookDir.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(lookDir.normalized, Vector3.up)
                    : Quaternion.identity;

                perchCounter++;
                targets.Add(new PerchTarget
                {
                    targetId = $"perch_{surface.category.ToString().ToLowerInvariant()}_{perchCounter}",
                    parentSurfaceId = surface.surfaceId,
                    surfaceCategory = surface.category,
                    gripType = surface.category == SemanticSurfaceCategory.AuthoredBranchPerch
                        ? PerchGripType.CylindricalBranch
                        : PerchGripType.FlatSurface,
                    worldPosition = worldPos,
                    worldRotation = rot,
                    clearanceRadiusMeters = species.bodyRadiusMeters + 0.10f,
                    elevationAboveFloor = surface.elevationAboveFloor,
                    isHabitatBranchPerch = surface.category == SemanticSurfaceCategory.AuthoredBranchPerch,
                    isClimbable = (surface.allowedActions & SurfaceActionFlags.Climb) != 0,
                    isOccupied = false
                });
            }

            return targets;
        }

        private static PerchTarget SelectBestInitialSpawnPerch(
            List<PerchTarget> perches,
            SpeciesProfileConfig species,
            Vector3 userPos,
            Vector3 userForwardFlat)
        {
            PerchTarget best = perches[0];
            float bestScore = float.MinValue;

            foreach (var p in perches)
            {
                Vector3 toPerch = p.worldPosition - userPos;
                float dist = new Vector2(toPerch.x, toPerch.z).magnitude;
                Vector3 flatDir = Vector3.ProjectOnPlane(toPerch, Vector3.up).normalized;
                float inFront = Vector3.Dot(userForwardFlat, flatDir);

                float idealDist = (species.spawnDistanceRangeMeters.x + species.spawnDistanceRangeMeters.y) * 0.5f;
                float score = inFront * 40f - Mathf.Abs(dist - idealDist) * 18f;

                if (p.elevationAboveFloor >= species.preferredPerchHeightRange.x &&
                    p.elevationAboveFloor <= species.preferredPerchHeightRange.y)
                {
                    score += 15f;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = p;
                }
            }

            return best;
        }

        private static void ComputeFreestandingFloorPerch(
            RoomSpatialMap map,
            SpeciesProfileConfig species,
            Vector3 userPos,
            Vector3 userForwardFlat,
            LayerMask obstacleMask)
        {
            float targetDist = Mathf.Clamp(1.75f, species.spawnDistanceRangeMeters.x, species.spawnDistanceRangeMeters.y);
            Vector3 candidateFloorPos = new Vector3(
                userPos.x + userForwardFlat.x * targetDist,
                map.floorElevationY,
                userPos.z + userForwardFlat.z * targetDist);

            // Clamp inside scanned room bounds with safe wall margin if bounds are valid
            if (map.roomBounds.size.x > 1.0f && map.roomBounds.size.z > 1.0f)
            {
                const float wallMargin = 0.45f;
                candidateFloorPos.x = Mathf.Clamp(candidateFloorPos.x, map.roomBounds.min.x + wallMargin, map.roomBounds.max.x - wallMargin);
                candidateFloorPos.z = Mathf.Clamp(candidateFloorPos.z, map.roomBounds.min.z + wallMargin, map.roomBounds.max.z - wallMargin);
            }

            Quaternion facingUser = Quaternion.LookRotation(-userForwardFlat, Vector3.up);
            map.fallbackFloorPerchPosition = candidateFloorPos;
            map.fallbackFloorPerchRotation = facingUser;

            // Create an elevated perch target on top of the freestanding virtual rainforest branch (1.15m high)
            var standPerch = new PerchTarget
            {
                targetId = "perch_freestanding_branch_1",
                parentSurfaceId = "freestanding_branch_stand",
                surfaceCategory = SemanticSurfaceCategory.AuthoredBranchPerch,
                gripType = PerchGripType.CylindricalBranch,
                worldPosition = candidateFloorPos + Vector3.up * 1.15f,
                worldRotation = facingUser,
                clearanceRadiusMeters = species.bodyRadiusMeters + 0.15f,
                elevationAboveFloor = 1.15f,
                isHabitatBranchPerch = true,
                isClimbable = true,
                isOccupied = false
            };

            map.perchTargets.Add(standPerch);
            map.recommendedSpawnTarget = standPerch;
        }

        private static void BuildPassthroughFallbackMap(
            RoomSpatialMap map,
            SpeciesProfileConfig species,
            Vector3 userPos,
            Vector3 userForwardFlat)
        {
            map.readinessTier = RoomReadinessTier.Tier3_PassthroughFallback;
            map.requiresFreestandingFloorPerch = true;

            // Estimate floor height safely (~1.55m below standing eye level or use provided floorY)
            if (Mathf.Approximately(map.floorElevationY, 0f) && userPos.y > 0.8f)
                map.floorElevationY = 0f;

            ComputeFreestandingFloorPerch(map, species, userPos, userForwardFlat, default);
            map.diagnosticSummary =
                "Tier 3 (Passthrough Fallback): No scanned room surfaces available; placed head-relative freestanding perch safely ahead of user.";
        }

        private static float EstimateHeadroom(Vector3 surfaceCenter, float ceilingY, LayerMask obstacleMask)
        {
            float headroom = Mathf.Max(0f, ceilingY - surfaceCenter.y);
            if (obstacleMask.value != 0 &&
                Physics.Raycast(surfaceCenter + Vector3.up * 0.05f, Vector3.up, out RaycastHit hit, headroom, obstacleMask, QueryTriggerInteraction.Ignore))
            {
                headroom = Mathf.Min(headroom, hit.distance);
            }
            return headroom;
        }

        private static bool HasValidatedFloor(List<ValidatedSurface> surfaces)
        {
            for (int i = 0; i < surfaces.Count; i++)
            {
                if (surfaces[i].category == SemanticSurfaceCategory.Floor ||
                    surfaces[i].category == SemanticSurfaceCategory.VirtualFallbackFloor)
                    return true;
            }
            return false;
        }

        private static ValidatedSurface FindHighestScoringSurface(List<ValidatedSurface> surfaces, bool excludeFloor)
        {
            for (int i = 0; i < surfaces.Count; i++)
            {
                if (excludeFloor &&
                    (surfaces[i].category == SemanticSurfaceCategory.Floor ||
                     surfaces[i].category == SemanticSurfaceCategory.VirtualFallbackFloor))
                    continue;
                return surfaces[i];
            }
            return null;
        }
    }
}
