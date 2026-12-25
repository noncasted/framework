# Render utilities of pixel-swarm that may move into the framework

Written on 2026-11-04 (the user). Status (2026-12-25): **`StaticTilemaps` and `QuadMesh` completed and moved into `client/modules/rendering` (`com.noncasted.framework.rendering`)**; WebGL SIMD / `-msimd128` evaluated on Unity `7000.0.0b2`.

## Baking tilemaps into static meshes — Done (`client/modules/rendering`)
- What: pixel-swarm step 39 (`03b14144`): `GamePlay/Arena/StaticTilemaps/{StaticTilemaps,TilemapMeshes,TilemapTextureMesh,TilemapMeshMaterials}.cs`,
  `StaticTilemapsSetup` in `LocationAssembler`, the keyword `_SPRITE_MESH`, the tests `StaticTilemapsTests` (tiles and sorting as in Chunk).
  When a location loads, the `TilemapRenderer`s are replaced by static meshes per material and sorting.
- Why: on Android (Mali, ANGLE) the tilemaps took ~25-30% of the render CPU (TilemapRendererGeometryJob 17%, culling of chunks), -3..-4 ms.
  Tilemap SRPBatch was tried: culling x3 worse.
- Resolution: moved into `client/modules/rendering/Tilemaps/` (`Internal.Rendering.Tilemaps`, namespace `Global.Rendering`, gated on `com.unity.modules.tilemap` via `FRAMEWORK_TILEMAP`) with optional editor/build-time baking in `client/modules/rendering/Editor/StaticTilemapsBaker.cs` (`Internal.Rendering.Editor`, namespace `Global.Rendering.Editor`) and tests in `client/modules/rendering/Tests/`.

## Many quads in one mesh (QuadMesh) — Done (`client/modules/rendering`)
- What: `GamePlay/Services/QuadMesh/QuadMesh.cs` (step 40, `7c7ea5c8`); the swarm shadows run on it (`SwarmShadows`, 10080 -> 1680 vertices) and
  the pixel particles (`PixelQuads`); sparks in one mesh (step 18). The proposal of step 43: the swarm bodies in one mesh instead of ~300 SpriteRenderers (-3..-4 ms on a phone).
- Traps: `Mesh.SetVertexBufferParams/SetVertexBufferData` crashes the WebGL player (memory access out of bounds) - only SetVertices/SetColors/
  SetUVs/SetIndices; `unity_SpriteColor` is 0 for a MeshRenderer -> the keyword `_SPRITE_MESH` in the shader.
- Resolution: moved into `client/modules/rendering/Runtime/QuadMesh.cs` (`Internal.Rendering`, namespace `Global.Rendering`, zero framework dependencies) with unit tests in `client/modules/rendering/Tests/Editor/QuadMeshTests.cs` and headless Chromium WebGL verification in `client/measurements/ANALYSIS.md` (0 OOB/WebGL errors, 0.0 B alloc/op; requires keeping `Mesh Script Bindings` and `Mesh Advanced Editing API` in WebGL submodule stripping).

## IL2CPP OptimizeSpeed & WASM SIMD (`-msimd128`)
- pixel-swarm step 20 (`b9a7ebda`): wasm.br 3.51 -> 3.90 MB (+11%), build 201 -> 281 s; the CPU gain on devices is not measured.
- The user (2026-11-04): most likely dropped - the build size matters more. Decision: measure the CPU before / after on the stand; if there is no gain, return
  OptimizeSize in pixel-swarm. Do not move it into the framework.
- `7000.0.0b2` `-msimd128` finding ([client/measurements/ANALYSIS.md](../../client/measurements/ANALYSIS.md)): Unity `7000.0.0b2` ships Wasm 2023 (`wasm23`) and already passes `-msimd128 -msse4.2` unconditionally to `GameAssembly` and `emcc` (`32,035` SIMD instructions in baseline), while `-Oz` (`DiskSizeMaxLTO`) suppresses LLVM loop/SLP auto-vectorization. Adding manual `-msimd128` flags is a redundant no-op (**No-Go**), and switching globally from `-Oz` to `-O2` is not recommended because of the download budget.
