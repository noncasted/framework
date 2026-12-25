# WebGL build size: analysis

Written by hand from [RESULTS.md](RESULTS.md) (measured 2026-11-06); the numbers there are generated, the conclusions
here are not. Download = wasm + data + framework.js + loader, brotli as served, KiB.

## Versions

| Variant | 6000.6.8f1 | 6000.7.0b8 | 7000.0.0a10 | 7000.0.0a11 | 7000.0.0a12 | 7000.0.0a16 (.NET 10 BCL) |
|---|---:|---:|---:|---:|---:|---:|
| base | 4,013 | 3,771 | **3,624** | 3,875 | 3,972 | **5,362** |
| aggressive | 2,851 | 2,598 | **2,614** | 2,866 | 2,909 | **4,278** |

The brotli of the whole data file moves by about ±20 KiB with any small change of the
scene (16 bytes more in `data.unity3d` gave 16 KiB more), so differences below that are noise.

- **6.7 and Unity 7 before .NET 10 are lighter than 6.6**: the wasm code is 7.4-7.8 MB raw against 10.5 MB; the
  managed assemblies are about the same (`mscorlib` 1.2 MB everywhere). 6.7 lands next to 7000.0.0a10.
- **7000.0.0a11 adds `UnityEngine.EntitiesModule`** (20 -> 307 KiB raw after the linker) and a larger
  `ManagedKernelModule` (51 -> 137 KiB): +250 KiB download in both variants, the scene uses none of it. It is an engine
  module (no `com.unity.modules.*` package to remove, no submodule of the stripping tool).
- **7000.0.0a12**: `UnityEngine.CoreModule` 430 -> 508 KiB raw, +40-100 KiB download.
- **The .NET 10 BCL of a16 adds about 1.4 MB** against a12 with the same scene and stripping:
  - `System.Private.CoreLib` after the linker is 1.8 MB against 1.2 MB of `mscorlib`; all assemblies 4.4 MB against 3.8 MB;
  - the IL2CPP metadata in the data file: 831 against 624 KiB br (3.1 against 2.4 MB raw);
  - new in the data file: the ICU data of the BCL `Il2CppData/Icu/icudt.dat`, 322 KiB br (1.5 MB raw), and the
    resources of the assemblies (exception messages), 59 KiB br;
  - the wasm before the submodule stripping is 6.6 MB br against 5.2 MB; the stripping removes more (2.9 against
    2.3 MB), the rest stays.

## Variants

| | 6000.6.8f1 | 6000.7.0b8 | 7000.0.0a10 | 7000.0.0a11 | 7000.0.0a12 | 7000.0.0a16 |
|---|---:|---:|---:|---:|---:|---:|
| saved by `aggressive` | -1,162 | -1,173 | -1,010 | -1,009 | -1,064 | -1,084 |

No canvas, uGUI, TextMeshPro and physics (2D and 3D), the packages the scene does not use removed from the manifest
and the text, tilemap, physics and BCL submodules stripped save 1.0-1.2 MB in every version. Nothing else pulls uGUI in (only the built-in `com.unity.textmeshpro` depends on
it, and the manifest does not list it); `UniTask.TextMeshPro` compiles to an empty assembly.

## What else can be stripped (submodule profiling)

`--profile` builds without the submodule stripping, instruments the build and lists the submodules the scene called
(`profiles/`):

- `aggressive` on a10 and a16: no candidates left, nothing called is stripped. The submodules are exhausted for this
  scene; what remains is the code it calls, the engine modules without submodules (EntitiesModule) and the BCL.
- Two submodules of the first aggressive list are called by the sprites: `Mesh Skinning` and
  `2D Rendering Sprite Atlas`. The page stayed alive only through `Ignore`, so they are kept.
- `base` on a10 (the list of pixel-swarm against this scene): never called and not stripped are
  `2D Rendering Sprite Tiling`, `Clipper`, `GPU Instancing`, `System.Security Core`, `System.TimeZoneInfo`,
  `Texture Decompression Crunch`, `Tilemap Core`, `Tilemap Script Bindings`, `libtess2`. These are candidates for the
  games, each checked on the game itself: the scene has no tilemaps, crunched textures or sprite shapes.
- The submodule definitions of the BCL (`System.*`) target the old mscorlib: on a16 the profiler reports no `System.*`
  submodule (106 profiled submodules against 114 on a10), so the BCL of .NET 10 cannot be stripped through them.

## What broke and what it says about the stripping on .NET 10

- **The group `Advanced Text Generator Support` contains `ICU`** (`advanced_text_generator.json` of the stripping
  tool: HarfBuzz, ICU, TextCoreTextEngine). Stripping the group strips ICU even with `ICU` kept, and on a16 the .NET
  10 BCL calls ICU at the start of the player (the AppContext setup of IL2CPP with `icudt.dat`, then
  `ulocdata_getCLDRVersion`): the player stops. `aggressive` strips `TextCoreTextEngine` instead of the group and
  keeps `ICU` from a16. A game on a16 that strips ICU, or the group, has to check its own start: a stopped player logs
  `Unable to load required ICU Globalization data` or an ICU call that failed.
- The libil2cpp of a16 has the compile time switch `IL2CPP_SYSTEM_GLOBALIZATION_INVARIANT` (`vm/AppContext.cpp`):
  the BCL in the invariant mode, no ICU. No player setting for it was found; if Unity exposes it (or it can be set
  through the IL2CPP arguments), ICU and `icudt.dat` (~0.3 MB br, more with the ICU code) are the first thing to cut.
- A TextMeshPro font asset that keeps its source font makes the player load it through Freetype and the font
  engine, which the list strips: the player hangs at the start without an error. The fonts of pixel-swarm are static
  without a source font; the built-in TMP Settings of the uGUI fork name the dynamic LiberationSans SDF, so a game
  that has no TMP Settings of its own ships it.
- The batchmode build runs with `-nographics`: with a graphics device the editor opened the TMP importer window
  (`TMP_Settings` found no settings asset while the project was assembled). The wasm is the same either way.

## 7000.0.0a20 and the size switches (gzip)

Measured 2026-11-19. The sizes here are gzip (`gzip -9` of the unpacked files of `Build/`, the CDN of a game serves
gzip), KiB; RESULTS.md stays brotli.

- **a20 against a16**: base 7,211 against 7,134 (+77), aggressive 5,731 against 5,632 (+99), almost all in the wasm
  code (`CoreModule` +20, `EntitiesModule` +25 KiB raw). The built-in uGUI of a20 (new code under 7.0.0, measured with
  the patches of the fork) adds 6 KiB raw of assemblies.
- **Where the code of aggressive goes** (10.0 MB raw before the submodule stripping, by the name section and the
  `MethodMap.tsv` of IL2CPP): engine 4.3 MB (serialization 0.9 with `GenerateTypeTreeTransfer` 0.3, rendering 0.6,
  graphics device 0.35), `System.Private.CoreLib` 2.0 MB, the ICU of the BCL 1.5 MB, `EntitiesModule` +
  `ManagedKernelModule` 0.5 MB, the IL2CPP runtime 0.3 MB. The ICU of the BCL is not the `ICU` submodule of Unity (that
  one is the ICU of the engine, `icu_73::`), so no list strips it.
- **The column "wasm before submodule stripping"** includes the name section (8.9 MB raw of 21 MB): the stripping
  itself removed 1.1 MB raw of code in aggressive, the rest of the difference is the names.

| aggressive on a20 | Download | wasm | data | Saved |
|---|---:|---:|---:|---:|
| aggressive | 5,731 | 3,945 | 1,704 | |
| incremental GC off (`gcIncremental` 0) | 5,731 | 3,945 | 1,704 | 0: the wasm is the same byte for byte |
| `aggressive-novector` | 5,648 | 3,896 | 1,669 | -83 (-1.4%) |
| `aggressive-size` (Optimize Size) | 5,296 | 3,658 | 1,556 | -435 (-7.6%) |
| `aggressive-invariant` | 4,682 | 3,340 | 1,260 | -1,049 (-18.3%) |
| `aggressive-lean` (invariant + resource keys + Optimize Size) | 4,179 | 3,053 | 1,044 | -1,552 (-27.1%) |

- **The invariant globalization** needs four pieces, each found in the decompiled build programs of a20: no player
  setting reaches `DotnetRuntimeFeatures.InvariantGlobalization` of the IL2CPP build (the player build program does
  not copy it from the IL2CPP arguments), so ICU is still compiled and `icudt.dat` still packed.
  - the feature switch of UnityLinker alone does not do it: `GlobalizationMode.Settings` reads
    `System.Globalization.Invariant` from the AppContext at run time and the player stops with `Unable to load
    required ICU Globalization data`;
  - `--compiler-flags=-DIL2CPP_SYSTEM_GLOBALIZATION_INVARIANT=1` in the IL2CPP arguments reaches every native program,
    libil2cpp too (`AppContext::SetupAppContextSwitches` sets the switch, `IcuData::LoadIcuData` loads nothing). A
    define through `--additional-defines` reaches only the generated code;
  - with the BCL invariant the ICU code is still reachable (the interop of the BCL keeps both branches), so the
    submodule `BCL Globalization ICU` strips it: -1.5 MB raw of wasm. A `--trace-missing` run of `aggressive-lean` calls
    none of it;
  - `icudt.dat` (1.5 MB raw) is taken out of the `.data` file after the build.
  For a game: `CultureInfo.CurrentCulture` is the invariant culture, `new CultureInfo("en-US")` throws
  (`CultureNotFoundException`, the predefined cultures only), formatting and parsing are invariant, casing stays full
  Unicode. In the games only the `SimpleFileBrowser` plugin of storytale-workshop makes a culture by name.
- **Optimize Size** saves more than on a10 (-308 against -119 KiB brotli): the generics of the .NET 10 BCL.
- **`UseSystemResourceKeys`** (in lean): about -50 KiB brotli, the resources of the assemblies; exception messages become keys.
- **The vector substitutions** remove 189 KiB raw of wasm (the vectorized branches of the span helpers), -83 gzip. They
  cost no speed: libil2cpp answers `false` to `IsHardwareAccelerated` (`intrinsics/.../Vector128.h`), so the player ran
  the scalar branches already; IL2CPP compiled the vectorized ones because the method tables reference every method
  the linker keeps.
- **On a20 aggressive calls a stripped function**: `InstancingBatcher::~InstancingBatcher()` of `GPU Instancing`, once
  in the sprite part (seen with `--trace-missing`). With `Ignore` the destructor does not run.

## aggressive-lean of a20 below 2.9 MB brotli

Measured 2026-11-22; brotli KiB as RESULTS.md (gzip at the end). Each row adds to the one above.

| aggressive-lean on a20 | Download | Saved |
|---|---:|---:|
| lean of 2026-11-19 (invariant + resource keys + Optimize Size) | 3,195 | |
| the trimmed MemoryPack fork | 3,161 | -34 |
| `unused.txt`: Safe Binary Read, Graphics State Collection, Platform Audio, Content Load Backend, Text From Binary Renderer, BCL Event Source, BCL JavaScript Interop | 3,084 | -77 |
| `zeroDeadData` | 2,957 | -127 |
| the vector substitutions | 2,918 | -39 |
| `reoptimize` | 2,899 | -19 |
| `unused.txt`: Content Load Manager, BCL Resources | 2,874 | -25 |

In gzip the download went from 4,179 to 3,795 (wasm 3,053 to 2,710, data 1,044 to 1,004).

- **MemoryPack**: the fork keeps only the formatters the protocols of the games use (primitives, string, Guid, enums,
  arrays, `List`, `Dictionary`, `IReadOnlyList`, `IReadOnlyDictionary`, nullables, `DateTime` / `TimeSpan`, Unity
  structs, unmanaged structs): the other collections, the array-likes (`Memory`, `ArraySegment`, sequences, pools),
  `decimal` and `DateTimeOffset` went, and the BCL code only they reached.
- **`unused.txt`**: functions of at least 200 bytes that neither scene (`aggressive-lean`, `aggressive-lean-assetbundles`)
  calls, in groups whose reason holds for a game (`tools/unused_definition.py`, the description of each group in the
  definitions). The largest: the reading of serialized data with another type tree (127 KiB raw, the bundles of
  `ContentBuild` have no type trees), the GraphicsStateCollection API (83), EventSource (67: `IsSupported` is false
  for IL2CPP, but the type keeps all its methods), the content files of `Unity.Loading` (35 + 19: no game uses the
  API), the lookup of the resource strings of the BCL (24: with `UseSystemResourceKeys` the linker sets
  `SR.s_usingResourceKeys` to true). `BCL Resources` only goes with `UseSystemResourceKeys`.
- **The dead data of the wasm** (`tools/dead_data.py`): 411 KiB raw of 1,379 the code left after the stripping no
  longer reaches, zeroed: the tables of ICU (the property tries, the names of the properties, the normalization data:
  ~260 KiB), the tables of the stripped texture decoders (BC6H, BC7, ASTC), the strings of the stripped code. The wasm
  alone: -100 KiB brotli, -116 gzip at the same compression. The other ~29 KiB of the row is the window of brotli: the
  file is recompressed with `brotli -q 11` (window 24 bits), Unity keeps 22. The relocations of a link with
  `--emit-relocs` tell the addresses from the numbers; only a few tables are decided by the literal rule (`0xF0000`,
  `0x10FFFF`, `999999` in the middle of the tries of ICU, `429496` in a table of BC6H), listed first in `dead.txt`.
  Packing the segments afterwards (`--memory-packing`) gives a smaller raw file but a larger brotli one.
- **`reoptimize`**: `--gufa-optimizing -Oz` on the stripped wasm follows through the whole program the defaults the
  stubs of the removed functions return. A second `-Oz` alone gives about the same; `--converge` nothing more. Without
  `--optimize-stack-ir` as the last pass binaryen writes the same module 38 KB larger in brotli.
- **Tried and dropped**:
  - ILLink substitutions of `SR.InternalGetResourceString`, of the editor connection of `PlayerConnection` and of the
    static constructor of `BurstCompilerOptions`: -5 KiB, the same BCL code stays through other paths;
  - `--ignore-descriptors` (the descriptor of CoreLib, written for the Mono runtime): -44 KiB, but the player hangs at
    the start: libil2cpp needs some of the types it keeps (`ThreadAbortException`, `TargetException`, `Pointer`, ...);
  - `--used-attrs-only`: IL2CPP fails, the `UnsafeAccessor` of `NoAllocHelpers` loses its attribute;
  - a link attributes file against the `DynamicallyAccessedMembers` of `EventSource`: no effect;
  - `GenerateTypeTreeTransfer` (-55 KiB in a simulation): the player builds the type trees of the loaded types when
    it reads an AssetBundle, even one without type trees.
- **Left** (by size): a reduced copy of the descriptor of CoreLib with what libil2cpp names (up to -44); the objects of
  `unity default resources` a game never references (13 primitive meshes 47 KiB brotli, the legacy font 28, textures
  20), by the references of the game; the code of the built-in render pipeline (`Camera::DefaultPerformRenderFunction`,
  `DoForwardShaderRenderLoop`, ...: every game is on URP), with the coverage of a game, since URP shares the shadow and
  culling code.

### 7000.0.0a21 and stripping tool 1.4.1 (2026-11-24)

| Build | brotli | gzip | wasm br | data br |
|---|---:|---:|---:|---:|
| a20, tool 1.4.0 | 2,874 | 3,795 | 1,974 | 811 |
| a20, tool 1.4.1 | 2,872 | 3,793 | 1,973 | 809 |
| a21, tool 1.4.1 | 2,899 | 3,820 | 1,990 | 820 |

- The tool changes nothing in size: 1.4.1 fixes the editor windows, the MethodMap copy and the obsolete Wasm settings
  of Unity 7, the passes of wasm-opt are the same.
- a21 is +25 KiB brotli of the engine itself: the managed `UnityEngine.EntitiesModule` +29 KiB (so the metadata +8 KiB
  brotli), the code section +36 KB raw, the data section +29 KB raw (fewer dead bytes: 386 KiB instead of 411).
- The definitions written from a20 hold: every function of the groups of `engine_unused.json` and `bcl_unused.json`
  is in a21 (one of the 166 of Safe Binary Read is gone), the scene runs (smoke ready).

## 7000.0.0a23 (gzip, 2026-12-02)

KiB of gzip (`tools/gzip_sizes.py`). a20 base and aggressive measured again the same day with the current template (the
trimmed MemoryPack), a20 lean of 2026-11-22, a21 lean 3,821.9.

| Variant | a20 | a23 | Change | wasm | data |
|---|---:|---:|---:|---:|---:|
| base | 7,111.5 | 7,069.4 | -42.1 | +28.4 | -70.5 |
| aggressive | 5,651.7 | 5,666.7 | +15.0 | +57.5 | -42.4 |
| aggressive-lean | 3,795.4 | 3,839.7 | +44.3 | +29.0 | +15.5 |

- **a23 compiles the scripts with MSBuild** (`*.gen.csproj` next to every asmdef, the framework folders of `file:`
  packages too; net10.0, LangVersion latest, `NET7_0_OR_GREATER`). Two consequences for MemoryPack, handled by
  `template/overrides.json` (README, overrides):
  - the generator takes `NET7_0_OR_GREATER` as "net7 or later" whatever the LangVersion and writes the static abstract
    members of `IMemoryPackFormatterRegister`: the netstandard2.1 fork does not compile with them (CS0539), a net10.0
    build of the same sources does (`net10+framework:`, +5 KB managed, +2 KB of wasm code);
  - a23 passes to the compiler only the `RoslynAnalyzer` DLLs of packages inside the project: `AnalyzerResolver` of
    `AsmDefToCSProjLib` matches the full paths of `GetAllRoslynAnalyzerPaths`, which are `Packages/<name>/...`, so the
    generator of a `file:` package outside the project becomes `<Reference Remove>` and the player throws
    "not registered in this provider" at the first serialization. Embedded in `Packages/` it is an analyzer again. Every
    game references the framework by `file:`: its generators (MemoryPack, ContainerGenerator) need the same until Unity
    fixes it.
- **The resources of the BCL are gone by default**: the player build program of a23 links with
  `UseSystemResourceKeys` and copies no `Il2CppData/Resources` unless *Use Embedded Resources* is on
  (`CopyIl2CppResources => useEmbeddedResources`; a21 copied them always). -42 (aggressive) to -70 (base) KiB of the
  `.data` file, the IL of CoreLib 210 KB smaller. Exception messages of the BCL become their resource keys
  (`Arg_NullReferenceException`). lean had it already.
- **The engine grew again**: the code of lean +68 KB raw from a21 (the boot of a player built as a content directory,
  `ContentLoad::ContentPlayerBoot` and `ContentLoadManager::RegisterPlayerContentDirectory`, +18 KB; serialization and
  type trees; CoreLib +7, EntitiesModule +5, CoreModule +4), a new managed `UnityEngine.ScriptingReflectionModule`.
- **The definitions of `unused.txt` on a23** (coverage of lean and lean-assetbundles): `ContentPlayerBoot` joins
  Content Load Manager, Platform Audio also takes the templated resamplers (`void PlatformAudio::...`, missed by
  `^PlatformAudio::`); `unused_definition.py` merges with the names of a20 and drops those a23 calls
  (`PlatformAudio::StreamFormat::Validate`, `ContentLoadManager::WaitForSceneLoadCompletion`). lean -13.5 KiB.
- **No new size setting**: the native fields of `PlayerSettings.WebGL` are those of a10; the toolchain is the same as a21
  (emscripten 4.0.20-git, clang 22, wasm-opt 124); the build program only drops the paths without Wasm 2023. The profile
  already has `m_CodeOptimization: 6` (`WasmCodeOptimization.DiskSizeMaxLTO`). uGUI 7.0.0 of a23 no longer depends on
  IMGUI, but the linker removed `IMGUIModule` and `UIElementsModule` from base already on a20.
- **Feature switches**: UnityLinker sets for IL2CPP `System.Linq.Enumerable.IsSizeOptimized` and turns off EventSource,
  the debugger, Metrics, COM, UTF-7, custom resource types (`Unity.Linker/LinkerOptions.cs`). Of the rest,
  `--enable-feature-setting=System.TimeZoneInfo.Invariant` with startup hooks and the metadata updater off gave -2.6 KiB:
  the TZif code (30 KB raw) stays reachable through other paths. Not taken. `TimeZoneInfo.Local` is UTC on the web anyway,
  on a10 (Mono BCL) and a23 alike: a Chromium in `Asia/Tokyo` (JS offset -540) gets `DateTime.Now == DateTime.UtcNow`.

### What else lean strips on a23 (2026-12-02)

| aggressive-lean on a23, KiB gzip | total | wasm | data |
|---|---:|---:|---:|
| the lists of a20 with the names of a23 (the table above) | 3,839.7 | 2,738.9 | 1,019.2 |
| + Built-in Render Loop, Animation Bindings, BCL Time Zone Database | 3,790.6 | 2,689.7 | 1,019.2 |
| + `dropBuiltinResources` | **3,678.6** | 2,689.7 | 907.2 |

- **What is left to strip**: 2,484 KiB of the code of lean (functions of at least 200 B, after the stripping) neither
  scene calls. A group is a candidate only with a reason that holds for every game; the gain of each was estimated
  before the build by the stripping of the last build again with the group added (the ids of `StripSimulation`, the
  passes of the fork, gzip of the wasm), the callers checked in the static call graph (`wasm-opt --print-call-graph` of
  the debug wasm).
- **Taken into `unused.txt`** (the definitions of the fork, `unused_definition.py`), -49.1 KiB:
  - Built-in Render Loop (-36.5 estimated): the forward and deferred loops of the built-in pipeline, its shadow maps,
    `OnRenderImage`, legacy flares and halos. Reached only from `Camera::Render` with the default perform function and
    from `ProbeRenderer::Render`; every game sets a URP asset, the measurement its own SRP.
  - Animation Bindings (-6.4): the curves bound to MonoBehaviour fields, materials, sprites; only for a build that strips
    the Animation submodules (no game has an Animator or Animation).
  - BCL Time Zone Database (-4.1): the TZif parsing; the web player has no tz files, so it never runs.
- **`dropBuiltinResources`**, -112.0 KiB of the `.data` file: `unity default resources` without the primitive meshes, the
  legacy font and the watermark, Esc-to-exit and warning textures (README, Built-in resources). The games reference
  none of them; a game takes the step after its own grep and a run without errors.
- **Not taken**, the estimates for a game that has the reason:
  - EntitiesModule, the code the empty ECS world of the engine never runs (structural changes, blob assets, its
    shutdown): -34.7. Every scene calls 153 KB of it (the world is created and updated every frame); the rest runs only
    for entities, which no game makes, but the coverage of a game is the proof.
  - The 2D tessellator `UnityEngine.U2D.UTess` (SpriteShape, the shapes of URP 2D lights): -16.1; peace-data-reborn has
    2D lights.
  - Skinned meshes (`SkinnedMeshRenderer`, the skinning jobs): -11.7; no game has one today.
  - AudioMixer: -7.1; the web player supports the volume of mixer groups, so a game with a mixer runs it.
- **Checked on a game** (pixel-swarm on its 7000.0.0a10, `tools/game_coverage.py`: 410 s of the autorun, the menu and
  stage 1 to squad level 15, 21,873 functions called): it calls no function of any engine group of `engine_unused.json`,
  the three new ones included (all 27 of the Built-in Render Loop are in its wasm under the same names), nor the
  AudioMixer. It does call the type tree of its scripts (`SerializationBackendV2::V2TreeEmitLeafGroup` and 37 more): the
  scenes here do not, which is why the type tree is no candidate. Its build without the built-in resources played
  290 s with the same console (the cut meta only), `.data` 2,100 -> 1,989 KiB gzip. The BCL groups and EntitiesModule
  are not checked: a10 has the Mono BCL and almost no EntitiesModule; that needs a game on a23.
- **The games strip none of the groups of the fork**: the `SubmodulesToStrip` of pixel-swarm, mines-leader,
  peace-data-reborn and gamejam-autobattler name no group of `engine_unused.json` / `bcl_unused.json`. For pixel-swarm,
  estimated on its debug wasm with its own list: the six old groups -98.4 KiB gzip, Built-in Render Loop + Animation
  Bindings -38.3, Clipper and 2D Rendering Sprite Tiling (not called by its run) -19.6; all -156.6 KiB of the wasm, with
  the built-in resources about -268 KiB.
- **Not candidates**: `GenerateTypeTreeTransfer` (149 KB): AssetBundles without type trees still make the player
  generate the type trees of the loaded classes (a20 too), so a game calls those of its own classes; the write path of
  `SerializationBackendV2` (`Instantiate` of a MonoBehaviour); the SRP batcher, `GfxDeviceGLES`, `prcore` (texture
  conversion per device), the parsing and formatting of the BCL.

## 7000.0.0b1 (2026-12-14)

Both variants used the same stripping lists as a23 (94 submodules for `base`, 143 for `aggressive-lean`).
Both reached `ready` in Chromium without console errors. Sizes and changes are in KiB, rounded after subtraction.

| Variant | a23 Brotli | b1 Brotli | Change | a23 gzip | b1 gzip | Change |
|---|---:|---:|---:|---:|---:|---:|
| base | 5,338.3 | 5,352.3 | +14.0 | 7,069.4 | 7,086.9 | +17.5 |
| aggressive-lean | 2,790.9 | 2,808.2 | +17.3 | 3,678.6 | 3,695.5 | +16.8 |

The wasm accounts for most of the increase in gzip (+10.9 KiB for `base`, +11.4 KiB for `aggressive-lean`).
The largest change among the managed assemblies after linking was `UnityEngine.EntitiesModule.dll`, up 34.5 KiB
raw in both variants. On b1, `aggressive-lean` saves 47.5% with Brotli and 47.9% with gzip against `base`.
This includes omitting the UI and 2D physics from the scene.

## Next

- The groups of the fork and the built-in resources in the games (their `SubmodulesToStrip`, a step after the build).
- The coverage of a game on a23 for the EntitiesModule group and the BCL groups.
- A game on a23: the MemoryPack fork for net10.0 next to the netstandard2.1 one (two DLLs with the define constraints
  `NET7_0_OR_GREATER` / `!NET7_0_OR_GREATER`; a23 lists the symbol in `PlayerDefineConstraintSymbols.txt`) and its
  analyzers passed to the compiler (an embedded copy, a `csc.rsp` with `-a:` next to each asmdef, or a fixed Unity).
- `lean` on `base` and on a game (pixel-swarm), with its own start and scenes checked.
- A variant with Addressables and the client core of the framework (the container, scopes), which the scene does
  not have, so their cost per version is measured too.
- Each new Unity release: `tools/measure.py <version>`, then this file.

## 7000.0.0b2 and sub-2 MiB / split-boot research (2026-12-25)

- **Unity `7000.0.0b2` is smaller than `b1`**: `base` dropped `-873 KiB` brotli (`5,352 -> 4,479 KiB`) because `b2`
  enables Invariant Globalization by default for WebGL and no longer ships `icudt.dat` or BCL ICU.
- **The `+471 KiB` `wasm.br` jump in `aggressive-cut` (`1,046 -> 1,517 KiB`) is policy hardening, not Unity**:
  under the identical Dec 17 `wasm_cut_policy.json`, `b2` produces `1,056.0 KiB` wasm.br (`1,399.3 KiB` gzip, smoke
  `ready` 2.0 s, 0 errors) vs `b1`'s `1,046.4 KiB` (`+9.6 KiB` br). Between Dec 17 and Dec 25, `wasm_cut_policy.json`
  added `il2cpp` + `anonymous` categories (`+364.1 KiB` raw), `protectedAssemblies` with unbounded closure
  (`+275.8 KiB`), `game`/`framework` unbounded closure (`+165.6 KiB`), and `unboundedNativePatterns` (`+654.9 KiB`,
  led by `RuntimeSerializationCommandInfo`, `ProxyFunctionPointers_|_UnmanagedCallers_`, `(?i)_custom_`, `System.*`,
  and `VirtualRedirectTransfer`), plus `-89.4 KiB` less post-strip dead-data zeroing.
- **Targeted stripping on `b2`**: stripping unobserved `EntitiesModule` + `ManagedKernelModule` + `U2DRuntimeModule`
  + `GenerateTypeTreeTransfer` saves `-105.8 KiB` br (`-157.7 KiB` gz, smoke `ready` 1.8 s), though `257.9 KiB` raw
  of Entity/ECS/Kernel code is actively executed at boot by Unity 7 and `GenerateTypeTreeTransfer` is still required
  by games using ContentBundles. Narrowing over-broad unbounded policy rules saves `-178.3 KiB` br (`-265.8 KiB` gz,
  smoke `ready` 1.9 s). Initial-build shaders are negligible (`14.2 KiB` raw on `b2`, `15.1 KiB` on `mines-leader`).
- **Binaryen `wasm-split` (v124) works out of the box on Unity 7 IL2CPP WASM**:
  - `7000.0.0b2` primary (`--no-placeholders`): `1,005.8 KiB` br (`1,325.2 KiB` gz, `1,687 KiB` total initial
    download — sub-2 MiB), boots alone in Chromium (`smoke.mjs` `ready`, 0 errors) and links `secondary.wasm.br`
    (`1,079.4 KiB` br) via `WebAssembly.instantiate(sec, { primary: primaryInstance.exports })` in `6.7 ms`.
  - `mines-leader` (`7000.0.0b2`, `2,695.8 KiB` cut `ship` wasm.br) split by merged desktop+Android+iOS boot profiles:
    primary drops to **`1,504.2 KiB` br** (`-1,191.6 KiB` / `-44.2%`), bringing full-game initial download to
    **`2,697 KiB` (~2.63 MiB, < 3 MiB)** and cutting V8 compile time from `21.8 ms` to `8.6 ms` (`-60.5%`).
- **`ContainerGenerator` and reactive generics are already lean**: `static abstract IGeneratedScope.Create` is
  implemented; on `mines-leader`, all DI (`57.0 KiB` raw) + `Framework.Common` (`22.8 KiB` raw; `ViewableProperty`
  `1.6 KiB`) total ~`21 KiB` br. Real managed generic bloat is `System.Collections.Generic` (`257.7 KiB`),
  `MemoryPack` (`192.1 KiB` + `53.7 KiB` metadata strings), `UniTask` (`144.0 KiB`), and `System.Linq` (`102.8 KiB`).

## WASM SIMD (`-msimd128`) tradeoff and `QuadMesh` WebGL verification (`7000.0.0b2`, 2026-12-25)

Measured with `tools/bench.py --unity 7000.0.0b2 --runs 2` comparing `microbench` (baseline `Optimize Size`,
`DiskSizeMaxLTO` `-Oz`) against `microbench-simd` (adding `webGLEmscriptenArgs: "-msimd128"` and
`additionalIl2CppArgs: "--compiler-flags=-msimd128"`). Both runs reached `ready` in headless Chromium (SwiftShader)
with **0 browser/WebGL errors** and identical grand checksum `7602599698179406061`.

### Why `-msimd128` is already active on Unity `7000.0.0b2`

- **Unity `7000.0.0b2` ships only Wasm 2023 (`wasm23`) engine variations** (`modules_wasm23_optsize`, etc.) and
  unconditionally passes `-msimd128 -msse4.2` to both `C_WebGL_wasm` (`GameAssembly`) and `Link_WebGL_wasm` (`emcc`):
  - `microbench` Bee DAG: `GameAssembly` `count(-msimd128)=1`, `Link` `count(-msimd128)=1`.
  - `microbench-simd` Bee DAG: `GameAssembly` `count(-msimd128)=2`, `Link` `count(-msimd128)=2`.
- **`wasm-dis` binary proof**: both final stripped `.wasm` binaries contain **32,035** SIMD (`v128`/`*x4`/`*x2`)
  instructions (`microbench` raw `8,969,674 B` vs `microbench-simd` raw `8,969,747 B`, `+73 B`).
- **Why `-Oz` does not auto-vectorize managed loops**: LLVM's `-Oz` (`minsize`) suppresses loop and SLP
  auto-vectorization even when `-msimd128` (and `-fvectorize -fslp-vectorize`) is active (direct probe with Unity's
  bundled `clang++ --target=wasm32-unknown-emscripten`: `0` SIMD lines under `-Oz -msimd128` and
  `-Oz -msimd128 -fvectorize -fslp-vectorize`, vs `21` SIMD lines under `-O2 -msimd128`). The 32,035 SIMD
  instructions in the shipped binary come from precompiled engine modules, explicit intrinsics, and 16-byte
  `v128` zero/copy lowers.

### Build size delta (`microbench` vs `microbench-simd`, KiB)

| Artifact | `microbench` Raw / Gzip / Br | `microbench-simd` Raw / Gzip / Br | Delta (Raw / Gzip / Br) |
|---|---:|---:|---:|
| WASM | 8,759.45 / 3,346.83 / 2,467.14 | 8,759.52 / 3,346.71 / 2,466.22 | +0.07 / -0.12 / -0.92 |
| `global-metadata.dat` | 2,681.82 / 828.16 / 650.56 | 2,681.82 / 828.16 / 650.56 | 0.00 / 0.00 / 0.00 |
| Data (`.data`) | 3,437.05 / 1,212.38 / 985.85 | 3,437.05 / 1,212.31 / 987.68 | 0.00 / -0.07 / +1.83 |
| **Total Download** | **12,540.37 / 4,641.85 / 3,543.10** | **12,540.44 / 4,641.66 / 3,543.99** | **+0.07 / -0.19 / +0.89** |

### Per-case runtime & `QuadMesh` WebGL verification (quiet 2-run medians)

| Case | `microbench` | `microbench-simd` | Delta | Alloc / Heap Δ (B/op) | Checksum |
|---|---:|---:|---:|---:|---|
| `ScopeBuild` | 609.4 ns/op | 615.6 ns/op | +1.0% | 0.0 / 201.5 | `8128424000` |
| `Updater` | 1.71 us/op | 1.71 us/op | 0.0% | 0.0 / 0.3 | `25728000` |
| `EventSource` | 125.7 ns/op | 126.0 ns/op | +0.2% | 0.0 / 0.0 | `405002700000` |
| `ViewableProperty` | 160.6 ns/op | 160.6 ns/op | 0.0% | 0.0 / 0.0 | `32000400000` |
| `Lifetime` | 96.9 ns/op | 97.5 ns/op | +0.6% | 0.0 / 113.3 | `80000` |
| `NetworkObjectsCollection` | 460.0 ns/op | 456.2 ns/op | -0.8% | 0.0 / 64.4 | `800140000` |
| `WebRtcFraming` | 3.63 us/op | 3.32 us/op | -8.5% | 0.0 / 8196.1 | `21675000` |
| `QuadMesh` (256/192 quads) | 9.60 us/op | 6.60 us/op | noise | 0.0 / 0.0 | `1716000` |

- **`QuadMesh` WebGL smoke**: `BenchQuadMesh` (`Global.Rendering.QuadMesh` with per-vertex `Color32` + `Vector2` UVs,
  alternating 256 and 192 quads per iteration to exercise both grow and shrink-indices-before-vertices upload paths)
  runs cleanly on headless Chromium WebGL with **0 OOB/WebGL errors**, **0.0 B alloc/op**, and **0.0 B heap Δ/op**.
  Games using `QuadMesh` with WebGL submodule stripping must keep both `Mesh Script Bindings` and
  `Mesh Advanced Editing API` (stripping the latter stubs `Mesh.get_subMeshCount`/`set_subMeshCount`/`get_vertexCount`).
- **Decision (Go/No-Go for manual `-msimd128` in games)**: **No-Go** on adding manual `-msimd128` flags to game
  build profiles on Unity `7000.0.0b2`. Wasm 2023 (`-msimd128 -msse4.2`) is already enabled by default in Unity 7, so
  adding `-msimd128` is a redundant no-op (identical 32,035 SIMD instructions, ~0 KiB download delta, no speedup
  beyond run-to-run noise). Switching from `-Oz` (`DiskSizeMaxLTO`) to `-O2` to unlock auto-vectorization is not
  recommended globally because it sacrifices the `-Oz` download budget.


