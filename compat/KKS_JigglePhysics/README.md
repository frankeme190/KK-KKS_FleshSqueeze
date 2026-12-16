# KKS Jiggle Physics

**0.11.4.6-fleshsqueeze** builds on the installed 0.11.4.5 compatibility branch. Character and clothing reloads retire live proxies before rebuilding shared bindings. Scene restore waits for a ready character and distinct stable frames. A staggered renderer and bone inventory check discovers late or replaced clothes, retaining saved settings for paths that are temporarily absent. FastRig display proxies share the lifetime and transform of their source renderer. FleshSqueeze can still replace the mesh on an existing renderer without rebinding the entire character when its bones match.

Build with `./build-kks.ps1` (no installation by default); `-Install` explicitly installs. Source provenance is recorded in `SOURCE_SNAPSHOT.json`, `SOURCE_UPDATE.json` and `DELIVERY_MANIFEST.json`. Scene schema remains upstream V6; historical V1–V5 migration is not added.

KKS CharaStudio runtime jiggle plugin aligned with the bone-driven Verlet solver from the Blender `jiggle_physics` add-on.

## Physics runtime

- Blender root/normal/tip/solo/merge tree classification.
- Back-project, normal, and forward-project virtual particles.
- Static intermediate bones and merge promotion using a root-space `0.01` threshold.
- Blender parameter ownership for Verlet drag, friction, gravity, and static particles.
- Root, angle, length, connected-bone, collision, and backward constraint order.
- Blender-style blend, inherited rotation, rolling error, and branch direction averaging.
- Coordinate-mapped 3D/4D Blender wind turbulence.
- Auto-detected Connected and tail geometry with per-bone overrides.
- Canonical relative bone paths with sibling ordinals, so same-name bones and independent forests are isolated.
- Animated pose snapshots are sampled before rendering; ordinary parent motion retains world-space particle inertia and large teleports reset safely.
- Disabled off-branch bones use their original animated matrices and never receive Jiggle deltas.

The default bone parameters match Blender: Root `0.8`, Angle `0.6`, Length `0.8`, Soften `0`, Gravity `1`, Blend `1`, Air Drag `0`, Friction `0.1`, and Collision Radius `0.1`.

## Rendering

- `FastRig`: one shared character proxy rig, with exact source root transforms and per-renderer matrix validation.
- `PostSkinProxy`: `BakeMesh`, weighted bone delta correction, custom normal/tangent delta transforms, and render-time visibility switching.
- `Auto`: uses FastRig when its matrices are representable and falls back to PostSkin per renderer when necessary.

Both paths consume the same animated and simulated bone matrices. Original character bones remain animation inputs and are not modified by the solver.

Blender Simulation FPS defines the original discrete equations in realtime and capture. Catch-up steps reuse the current final animation pose; parameters are not converted according to output FPS. Capture executes every due logical step. Realtime jumps larger than four logical frames use Blender's one-step safety policy. Renderer Output FPS controls presentation separately.

The runtime compiles the required pose-transform closure at rebind time and advances it through contiguous arrays. FastRig/PostSkin cache their particle and pose indices, while PostSkin also compiles a compact four-influence table for affected vertices. These are data-layout optimizations only; they do not change the solver, constraint order, or output matrices.

## Runtime mesh refinement

- One-click renderer or character-wide midpoint subdivision and jiggle-weight smoothing.
- Level 1 keeps the bind-pose surface unchanged and creates four triangles per source triangle.
- Position, normals, tangents, UV1-UV4, colors, bindposes, submeshes, materials, bone weights, and every blendshape frame are transferred.
- New vertex weights are interpolated, reduced to the strongest four influences, and normalized.
- `Jiggle Smooth` changes jiggle-bone weights while preserving non-jiggle weights and the dominant influence.
- Coincident seam vertices are synchronized after every smoothing iteration. Safe mode requires compatible source weights; Strict mode synchronizes every coincident vertex.
- The default processed-mesh budget is 150,000 vertices. Level 2 is available as an advanced 16x-triangle option.
- Auto is selected by the one-click workflow. PostSkin is supported but its CPU cost scales with the processed vertex count.

## Scene persistence and presets

- Scene data is Version 6 and restores after the Studio object and skeleton remain stable for two frames.
- Normal load, Scene Import, object copy, and object deletion use canonical Studio object and bone identities.
- The Bones page supports active-bone editing plus a separate multi-selection for transactional batch enable and parameter application.
- Bone settings can be copied in memory or saved as external JSON presets under `BepInEx/config/KKS_JigglePhysics/Presets`.
- Presets include Connected, Inherit Rotation, tail source, and custom local tail direction/length. Derived root/normal/tip/merge/solo modes are never persisted in presets.

## Build and tests

```powershell
.\test-math.ps1
.\build-kks.ps1 -KksRoot "D:\APP\KoikatuSunshine"
```

The parity test generates reference results from a standalone Python transcription of the Blender equations. It compares angle/backward constraints, rolling pose propagation, 3D/4D wind, and 240-frame trajectories at 20, 30, and 60 Hz.

The installed plugin is:

```text
D:\APP\KoikatuSunshine\BepInEx\plugins\KKS_JigglePhysics\KKS_JigglePhysics.dll
```

Open the window in CharaStudio with `LeftControl + F10`.

## Runtime notes

- Use the same simulation rate as Blender's scene FPS when comparing trajectories.
- Unity does not retain Blender bone-tail or connected metadata. Auto inference is shown in the UI and can be overridden per bone.
- Collision uses Unity Collider geometry. Constraint timing and radius semantics are aligned, but Blender Mesh/Empty closest-point queries are not reproduced.
- Collision filtering is resolved before the solver: unmarked or disabled colliders do not activate the collision-specific backward constraint. Sphere, capsule, and box proxies also handle initial penetration explicitly; MeshCollider remains a warned fallback.
- Scene data is Version 6. Version 1-5 data is intentionally rejected.

## Performance changes in 0.11.4

- FastRig copies sampled local transforms only outside simulated ancestry; simulated bones and their descendants keep world compensation. Every submitted bone still has its actual world matrix checked at the existing tolerance, with the original world-matrix path as fallback.
- Parent inverses are reused between compensated siblings. Pose snapshots retain current local/world inputs but no unused previous-pose history.
- Renderer material checks reuse lists, blendshape submissions skip unchanged values, visibility accessors use cached delegates with reflection fallback, and timing/status objects are reused.
- PostSkin fallback surface reconstruction refreshes current source attributes into reusable buffers and computes skin/normal matrices once per bone. In-place upstream surface changes remain visible.
- Collider geometry is cached per sample and interpolation ratio. Collision order, candidate filtering, projection equations and MeshCollider fallback remain unchanged. Collider refresh frames no longer sample the same set twice.
- Broad mesh caching, snapshot-scope reduction, collision candidate culling and partial topology rebuilds remain deferred until their invalidation rules are verified against upstream deformers.

`test-math.ps1` also compiles the production FastRig, collision sample/cache and visibility helper against engine-independent adapters. Regression cases cover 240-frame animated/compensated matrices, multiple forests, mirrored/nonuniform scale, shared bones, rebuilds, unrepresentable matrices, moving collider cache invalidation and cached normal transformations. This does not replace CharaStudio/VE/FleshSqueeze visual or frame-time verification.
