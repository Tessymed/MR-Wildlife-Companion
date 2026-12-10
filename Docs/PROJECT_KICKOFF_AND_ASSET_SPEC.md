# MR Wildlife Companions — Developer Guide, Locked Decisions & Asset Spec

> **Status:** WP0 Locked & Spatial Core Scaffolded · Ready for WP1 (Meta XR SDK + MRUK Setup)  
> **Project Root:** `C:\Users\lawal\OneDrive\Documents\Unity Progress\MR Wildlife Companion`  
> **Engine:** Unity `6000.6.10f1` (`URP 17.6.0`) · **Target:** Standalone Meta Quest 3

---

## 1. Locked WP0 Decisions (From Kickoff)

| Decision | Locked Choice |
| :--- | :--- |
| **Target Hardware** | Meta Quest 3 (standalone Android ARM64 / IL2CPP / OpenXR) |
| **Pilot Species** | African grey parrot (*Psittacus erithacus*), IUCN Endangered (`EN`), Taxon ID `22724813`, 2021 assessment |
| **Guide Persona** | Discreet "Genie Naturalist" — abstract luminous orb/particle signature (non-humanoid, quiet by default, never speaks as the animal) |
| **Interaction Model** | Voice-first Q&A + simple hand gestures (beckon, summon, dismiss); cautious proximity / hand inspection by default (no forced petting) |
| **3D Asset Pipeline** | User will create the hero 3D parrot model, rig, and animations themselves (per spec in Section 3) |
| **AI Voice & LLM Stack** | **Gemini API** (grounded RAG + LLM) + **Google / ElevenLabs TTS** |
| **Spatial Room Requirement** | **Room-Agnostic Intelligence** — must work dynamically in *any* room type or configuration (furnished, minimal/empty floor-only, or unscanned Passthrough fallback), never hardcoded to a single prototype room |

---

## 2. Already Scaffolded in This Repository

- `Assets/MRWildlife/Data/KnowledgeBase/psittacus_erithacus.json` — Versioned WP0 Species Knowledge Base, Ethogram-lite (8 behaviors), verified IUCN/BirdLife fields, conservation actions, offline fallback facts, and source register.
- `Assets/MRWildlife/Scripts/Core/SpeciesProfileConfig.cs` — Reusable `ScriptableObject` for scaling to 5+ species via data config.
- `Assets/MRWildlife/Scripts/Core/AnimalEventBus.cs` — Typed event bus stamping behaviors with `evidenceType = "authored_simulation"` + rolling context buffer for Gemini RAG.
- `Assets/MRWildlife/Scripts/Spatial/SpatialRoomModels.cs` — SDK-independent room surface, perch, and `IRoomDataProvider` contracts.
- `Assets/MRWildlife/Scripts/Spatial/RoomAffordanceAnalyzer.cs` — Room-agnostic spatial analyzer (3 adaptive tiers + surface scoring + inset perches + user-face personal-space flight exclusion).
- `Assets/MRWildlife/Scripts/Spatial/SyntheticRoomTestProvider.cs` — Multi-room Editor test harness (`LivingRoom`, `SmallOffice`, `EmptyStudio`, `NoScanFallback`).
- `Assets/MRWildlife/Scripts/Spatial/MREnvironmentManager.cs` — Orchestrates room analysis, `ROOM_READY` events, and Scene View debug gizmos.

---

## 3. Execution Roadmap (Critical Dependency Order)

1. **WP1–WP3 (M0 Feasibility):** Install Meta XR All-in-One SDK (`com.meta.xr.sdk.all`), MRUK (`com.meta.xr.mrutilitykit`), OpenXR (`com.unity.xr.openxr`, `com.unity.xr.meta-openxr`), AI Navigation (`com.unity.ai.navigation`) → wire `MrukRoomDataProvider`, Passthrough, static/dynamic occlusion, runtime NavMesh, and scaled `0.33 m` greybox parrot.
2. **WP4–WP5 (M1 Spatial Animal & M2 Behavior):** Integrate user's rigged 3D African grey parrot, Animator state machine, additive head/eye tracking, perch foot-alignment, safe flight splines, probabilistic FSM/Behavior Tree, and habitat/foraging props.
3. **WP6–WP8 (M3 Interaction):** Meta Hand Tracking + Interaction SDK beckon/summon/dismiss gestures, cautious approach/inspect/retreat, contact shadows, Depth API hand-blend fallback, 3D spatial audio + guide ducking.
4. **WP9–WP10 (M4 Conversational Proof & M5 Contextual Guide):** Genie Naturalist light/orb visual, Quest mic capture + VAD + STT → Gemini RAG over versioned species JSON + `AnimalEventBus` context → Google/ElevenLabs TTS spatial playback + offline fallback.
5. **WP11–WP12 (M6 Integrated & M7 Expansion):** Multi-species `SpeciesProfileConfig` scaling, Quest 3 profiling (72 Hz, draw calls, thermals), room-diversity QA matrix.

---

## 4. Exhaustive 3D Hero Asset Spec — African Grey Parrot (*Psittacus erithacus*)

### File Deliverables
- `.FBX` (binary 2018–2020) with Mesh + Armature + Animations, plus source `.blend` / `.ma` and unpacked `.PNG`/`.TGA` textures.
- License/authorship note for the PRD licensing register.

### Scale, Orientation & Pivot
- **Metric Scale (`1 unit = 1 meter`):** Length `0.33 m`, Perched Height `0.25–0.28 m`, Wingspan `0.46–0.52 m`. Transforms baked to Scale `(1,1,1)`, Rotation `(0,0,0)`.
- **Axes:** Forward `+Z` (beak pointing `+Z`), Up `+Y`.
- **Root Pivot `(0,0,0)`:** Centered between left & right feet on the exact perch grip contact plane.

### Anatomy & Quest 3 Geometry Budget
- Scalloped silver-grey plumage, bare pale facial patch, dark hooked beak, **bright crimson tail**, adult pale-yellow iris, dark-grey **zygodactyl feet (2 toes forward, 2 toes backward)**.
- **LOD0 (`< 1.5 m`):** `12,000–25,000 tris` · **LOD1 (`1.5–3.5 m`):** `6,000–10,000 tris` · **LOD2 (`> 3.5 m`):** `2,500–4,000 tris`.
- No cloth/individual feather physics; use sculpted body + selective alpha-cutout wingtip/tail cards.
- **Materials:** Max **2 materials** (body atlas + optional glossy cornea). **2048×2048** URP PBR maps: `Albedo` (sRGB), `Normal` (OpenGL `+Y`), `Roughness` or `Metallic/Smoothness`, `AO`.

### Rigging & Skeleton (Unity Generic Rig, 45–75 bones, max 4 weights/vertex)
- `Root` → `Pelvis` → `Spine_01` → `Spine_02` → `Chest` → `Neck_01` → `Neck_02` → `Head` → `Jaw_Lower`, `Eye_L/R`, eyelids (bones or `Blink_L/R` blendshapes).
- **Wings (L/R):** `Shoulder` → `UpperWing` → `ForeWing` → `Wrist` → `WingTip` + `PrimaryFan_01..03` (must fold flush at rest AND spread cleanly in flight).
- **Tail:** `Tail_Root` → `Tail_Mid` → `Tail_Tip` (+ optional `Tail_Fan_L/R`).
- **Legs & Feet (L/R):** `Thigh` → `Shin` → `Ankle` → **4 toes (2 front, 2 back, ≥2 joints each)** capable of both cylindrical branch grip (`2.5–3.5 cm`) and flat tabletop stance.
- **Sockets:** `Socket_BeakTip`, `Socket_FootContact_L`, `Socket_FootContact_R`, `Socket_VocalOrigin`.

### Minimum Animation Clips (30 FPS, consistent neutral perch pose, In-Place unless noted)
1. `Idle_Perch_Calm_01` (Loop)
2. `Idle_Perch_Scan_02` (Loop)
3. `Idle_Perch_Ruffle_03` (One-shot)
4. `Idle_FlatSurface` (Loop — flat toes)
5. `Perch_Balance_Correct` (One-shot)
6. `Walk_Waddle_Forward` (Loop)
7. `Perch_Sidestep_Left` & `Perch_Sidestep_Right` (Loops)
8. `TakeOff_FromPerch` (One-shot)
9. `Flight_Loop_Forward` (Loop)
10. `Flight_Bank_Left` & `Flight_Bank_Right` (Loop/Additive)
11. `Landing_ToPerch` (One-shot)
12. `Climb_Branch_Up` & `Climb_Branch_Down` (Loops — beak-assisted climbing)
13. `Forage_Inspect_Peck` & `Forage_Manipulate_Reject` (One-shots)
14. `Preen_Groom` (One-shot / loopable middle)
15. `Vocalize_Call` (One-shot / Additive)
16. `Alert_Startle_Freeze` (One-shot → Loop)
17. `Retreat_Cautious` (One-shot)
18. `Gesture_Inspect_Hand` (One-shot / Idle)

---

## 5. Habitat Props, Audio & AI Credentials

- **Authored Perch/Branch (1–2 variants):** `2.5–3.5 cm` branch grip diameter, `0.35–0.55 m` footprint, `1,500–4,000 tris`, 1K PBR textures, pivot at bottom-center.
- **Foliage Accent (1–2 small clusters):** `500–1,500 tris`, 1K alpha-cutout texture.
- **Virtual Foraging Props (2–3 items):** Oil palm nut (*Elaeis guineensis*), forest seed pod, chewable bark strip (`300–800 tris` each, shared 1K atlas).
- **Audio Library (`.WAV`, 44.1/48 kHz, 16-bit):**
  - **Mono (required for 3D spatialization):** 6–10 natural wild *P. erithacus* calls (no human mimicry) + provenance metadata (source, recordist, license, call type); 4–6 wing/flight foley; 6–8 claw/beak/foraging foley.
  - **Stereo:** 1 seamless 30–60 s restrained rainforest ambience loop.
- **AI Credentials (WP9):** Gemini API key + Google Cloud TTS or ElevenLabs API key (kept in `.gitignore`-d local config during prototyping; backend proxy before external sharing).
