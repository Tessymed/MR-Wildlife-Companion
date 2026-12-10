# MR Wildlife Companions

A standalone **Meta Quest 3** Mixed Reality wildlife encounter and conservation learning experience built in **Unity 6 (`6000.6.10f1` URP)** with **Meta XR SDK (`210.0.0`)**, **MR Utility Kit (MRUK)**, **OpenXR**, and a grounded **AI Naturalist ("Genie Naturalist")** powered by **Gemini API** and **Google / ElevenLabs TTS**.

Rather than a pet simulator, MR Wildlife Companions frames the user as a respectful observer inside their own physical room—starting with the **African grey parrot (*Psittacus erithacus*)**, IUCN Red List **Endangered (`EN`)** (Taxon ID `22724813`, 2021 assessment).

---

## Core Architecture Pillars

- **Room-Agnostic Spatial Intelligence:** Dynamically adapts to *any* real-world room layout without hardcoded furniture coordinates:
  - **Tier 1 (Furnished Room):** Discovers and validates elevated surfaces (tables, desks, shelves, couches) with slope, span, edge-inset, headroom, and user-face personal-space clearance checks.
  - **Tier 2 (Minimal / Floor-Only Room):** Automatically spawns a freestanding virtual rainforest branch perch on the validated floor.
  - **Tier 3 (Unscanned / Passthrough Fallback):** Deploys a head-relative freestanding perch safely ahead of the user so the encounter always works.
- **Data-Driven Multi-Species Scaling:** New species plug in via reusable `SpeciesProfileConfig` ScriptableObjects and versioned Species Knowledge Base JSON files instead of duplicated code.
- **Scientific Grounding & Provenance:** Every runtime action is broadcast through `AnimalEventBus` stamped with `evidenceType = "authored_simulation"` so the AI Naturalist strictly distinguishes simulated animations from real-world field biology and IUCN Red List records.
- **Discreet Genie Naturalist:** Abstract luminous orb/particle guide (non-humanoid, quiet by default, voice-first Q&A + simple hand gestures, never speaks *as* the animal).

---

## Live Roadmap & Work Package Progress

> Updated continuously at every completed milestone.

| WP | Milestone | Focus | Status |
| :--- | :--- | :--- | :--- |
| **WP0** | Kickoff & Governance | Locked PRD decisions, African grey parrot versioned KB JSON, `SpeciesProfileConfig`, `AnimalEventBus`, room-agnostic `RoomAffordanceAnalyzer` + `SyntheticRoomTestProvider`, exhaustive 3D asset spec | ✅ Done |
| **WP1** | Quest 3 & XR Foundation | Unity `6000.6.10f1` Android ARM64/IL2CPP/Vulkan/Min SDK 32, Meta XR Core + MRUK (`210.0.0`), OpenXR (`1.18.1` + Meta OpenXR `2.7.0`), AI Navigation (`2.0.17`), `0.33 m` scale-accurate greybox parrot & freestanding perch, WP1 bootstrap scene | ✅ Done |
| **WP2** | MRUK Room & Passthrough | `MrukRoomDataProvider` bridging real Quest 3 MRUK rooms to `IRoomDataProvider`, Passthrough rig, URP depth-only static occlusion (`EffectMesh`) + Quest 3 Depth API dynamic occlusion, runtime `SceneNavigation` NavMesh (`0.14 m` agent), Editor 3D room preview mode | ✅ Done |
| **WP3** | M0 Feasibility Build | First on-device Quest 3 spatial proof APK verified: Boundaryless MR (`BOUNDARY_VISIBILITY`), real-room MRUK alignment (`SceneDataSource.Device` + WorldLock + axis-agnostic top-face + `GLOBAL_MESH` height snap), anti-shimmer `EffectMesh`, on-device M0 HUD & Touch controller cycling | ✅ Done |
| **WP4** | M1 Spatial Animal Integration | Rigged 3D African grey parrot FBX, Animator state machine, additive head/eye tracking, foot-perch alignment, safe flight splines | 🔄 Next Up |
| **WP5** | M2 Behavior & Habitat | Probabilistic ethogram FSM/BT, authored branch & foraging props (oil palm nut, seed pod, bark strip) | ⬜ Upcoming |
| **WP6–WP8** | M3 Interaction & Audio | Meta Hand Tracking gestures (beckon, summon, dismiss), cautious inspect/retreat, contact shadows, Depth API hand occlusion, 3D spatial wildlife audio + guide ducking | ⬜ Upcoming |
| **WP9–WP10** | M4–M5 Genie Naturalist AI | Luminous orb visual, Quest mic + VAD + STT → Gemini RAG over versioned species JSON + `AnimalEventBus` rolling buffer → Google/ElevenLabs TTS + offline fallback | ⬜ Upcoming |
| **WP11–WP12** | M6–M7 Multi-Species & QA | Second species config validation, Quest 3 72 Hz thermal/draw-call profiling, multi-room diversity QA matrix | ⬜ Upcoming |

---

## Tech Stack

| Layer | Technology |
| :--- | :--- |
| **Engine & Render Pipeline** | Unity `6000.6.10f1` · Universal Render Pipeline (`17.6.0`) |
| **Target Hardware** | Standalone Meta Quest 3 (Android API 32+, ARM64, IL2CPP, Vulkan) |
| **XR & Spatial SDKs** | `com.meta.xr.sdk.core` (`210.0.0`), `com.meta.xr.mrutilitykit` (`210.0.0`), `com.unity.xr.openxr` (`1.18.1`), `com.unity.xr.meta-openxr` (`2.7.0`), `com.unity.ai.navigation` (`2.0.17`) |
| **AI Naturalist (WP9+)** | Gemini API (grounded RAG) + Google Cloud TTS / ElevenLabs TTS (local secrets `.gitignore`-d) |

---

## Repository Structure

```text
├── Docs/
│   └── PROJECT_KICKOFF_AND_ASSET_SPEC.md   # Locked WP0 decisions, roadmap & exhaustive 3D/audio spec
├── Packages/
│   └── manifest.json                       # Meta XR scoped registry + OpenXR + AI Navigation packages
└── Assets/MRWildlife/
    ├── Data/
    │   ├── KnowledgeBase/
    │   │   └── psittacus_erithacus.json    # Versioned WP0 species facts, IUCN record & ethogram-lite
    │   └── Profiles/
    │       └── SpeciesProfile_AfricanGreyParrot.asset
    ├── Editor/
    │   └── MRWildlifeProjectSetup.cs       # One-click WP1 bootstrap & Quest 3 Android PlayerSettings
    ├── Materials/
    │   └── Mat_MRDepthOcclusion.mat        # Invisible URP depth-only room occlusion material (Quest 3)
    ├── Prefabs/Greybox/                    # Scale-accurate 0.33 m parrot & 1.15 m branch perch greyboxes
    ├── Scenes/
    │   ├── WP1_SpatialFoundation.unity     # Multi-room synthetic spatial foundation scene
    │   └── WP2_Quest3_MRUK.unity           # Quest 3 MRUK + Passthrough + Occlusion + NavMesh scene
    ├── Shaders/
    │   └── MRDepthOcclusionOnly.shader     # URP stereo-safe depth-only occlusion shader
    └── Scripts/
        ├── Core/
        │   ├── AnimalEventBus.cs           # Typed event bus + rolling context buffer for Gemini RAG
        │   └── SpeciesProfileConfig.cs     # Reusable multi-species ScriptableObject config
        └── Spatial/
            ├── SpatialRoomModels.cs        # SDK-independent surface, perch & IRoomDataProvider contracts
            ├── RoomAffordanceAnalyzer.cs   # 3-tier room-agnostic analyzer + flight personal-space safety
            ├── SyntheticRoomTestProvider.cs# 4-archetype Editor room simulator (QA matrix)
            ├── MrukRoomDataProvider.cs     # Meta MRUK 210.0.0 room-agnostic IRoomDataProvider
            ├── Quest3PassthroughOcclusionController.cs # Passthrough, boundary suppression, occlusion, NavMesh & Editor 3D preview
            ├── Quest3FeasibilityHud.cs     # On-device Quest 3 M0 diagnostics HUD & Touch Plus controls
            ├── MREnvironmentManager.cs     # Spatial orchestrator, ROOM_READY events & debug gizmos
            └── GreyboxParrotSpawner.cs     # Real-scale greybox & Tier 2/3 floor perch spawner
```

---

## Quick Start (Unity Editor Spatial Verification)

1. Open the project in **Unity `6000.6.10f1`** (with Android Build Support installed).
2. Open `Assets/MRWildlife/Scenes/WP1_SpatialFoundation.unity` (or regenerate via **`MR Wildlife > WP1 > Run Full WP1 Bootstrap (All Steps)`**).
3. Press **Play**:
   - Press **`1`** — Living Room (Tier 1 Furnished)
   - Press **`2`** — Small Office (Tier 1 Furnished)
   - Press **`3`** — Empty Studio (Tier 2 Minimal Floor-Only → spawns freestanding `1.15 m` branch perch)
   - Press **`4`** — No-Scan Fallback (Tier 3 Passthrough Fallback)
   - Press **`Space`** — Cycle the `0.33 m` parrot across validated perch targets.

For the full 3D African grey parrot asset, rig, animation, prop, and spatial audio specifications, see [Docs/PROJECT_KICKOFF_AND_ASSET_SPEC.md](Docs/PROJECT_KICKOFF_AND_ASSET_SPEC.md).

---

## Development Progress Log

- **2026-12-10 — WP3 Complete (M0 Feasibility Verified on Meta Quest 3):**
  - Deployed and verified on-device Quest 3 standalone APK (`WP2_Quest3_MRUK.unity`): clean Insight Passthrough, true-to-life `0.33 m` African grey parrot scale, responsive Touch Plus controls (`[A]` perch hop, `[B]` HUD toggle, `[X]` room reload, `[Y]` room-mesh alignment view).
  - Enabled Contextual Boundaryless MR (`com.oculus.permission.BOUNDARY_VISIBILITY` + `shouldBoundaryVisibilityBeSuppressed`) so users walk freely across their scanned room without Guardian lockout.
  - Hardened `MrukRoomDataProvider` for real Quest 3 hardware: forced `SceneDataSource.Device` on Android (never fake prefab fallback), axis-agnostic 8-corner `VolumeBounds` top-face extraction, strict floor-to-ceiling safety bounds, multi-room/WorldLock re-sync, `GLOBAL_MESH` surface-height raycast snap + `4 mm` anti-clipping contact bias, and `EffectMesh` `GLOBAL_MESH` exclusion to eliminate coplanar Z-fighting shimmer.
- **2026-12-10 — WP2 Complete (MRUK Room Provider, Passthrough, Occlusion & Runtime NavMesh):**
  - Implemented `MrukRoomDataProvider` converting Meta MRUK `210.0.0` Z-up plane/volume anchors into room-agnostic Y-up surfaces (with automatic Tier 3 Passthrough fallback).
  - Implemented `Quest3PassthroughOcclusionController` + stereo-safe `MRDepthOcclusionOnly.shader` for Insight Passthrough underlay, `EffectMesh` static room occlusion & colliders, Quest 3 `EnvironmentDepthManager` dynamic occlusion, `SceneNavigation` runtime NavMesh (`0.14 m` agent radius), and automatic 3D architectural room preview + Right-Click/WASD camera navigation in Editor Play Mode without an HMD.
  - Built and verified `WP2_Quest3_MRUK.unity` (set as Build Scene `0`); removed `com.meta.xr.sdk.interaction.ovr@210.0.0` temporarily to resolve Meta SDK 210's mismatched `ISDKEngineTelemetry.dll` (`1.208.0`) crash on Windows Editor.
- **2026-12-10 — WP0 & WP1 Baseline Committed:**
  - Locked pilot species (*Psittacus erithacus*), Genie Naturalist persona, Gemini + TTS stack, and room-agnostic 3-tier spatial architecture.
  - Scaffolded versioned knowledge base JSON, `SpeciesProfileConfig`, `AnimalEventBus`, `RoomAffordanceAnalyzer`, `SyntheticRoomTestProvider`, `MREnvironmentManager`, `GreyboxParrotSpawner`, and `MRWildlifeProjectSetup`.
  - Installed and verified Meta XR Core, MRUK, Interaction SDK (`210.0.0`), OpenXR (`1.18.1`), Meta OpenXR (`2.7.0`), and AI Navigation (`2.0.17`) on Unity `6000.6.10f1`; configured OpenXR loaders and generated scale-accurate greybox prefabs and `WP1_SpatialFoundation.unity`.
