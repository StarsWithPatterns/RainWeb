# Unity API inventory

What Rain World asks of Unity, measured from a local install, to size the job of running it in the browser on .NET WebAssembly with a replacement `UnityEngine`.

This file holds API names and counts only. It contains no game code and no game files.

- **Game version:** v1.11.8, built with Unity 2020.3.45f1 on the Mono scripting backend (Windows, Steam).
- **Raw data:** [`unity-api-inventory.csv`](unity-api-inventory.csv)

## Summary

The Unity surface is small for a game this size. The game's own code makes 93,739 references to Unity, but they land on only 732 distinct members of 100 types, and 96% of them are maths and simple value types such as `Vector2` and `Mathf`.

- **The .NET code looks portable.** Of 88,659 references to the .NET base library, all but 24 resolve against .NET 10 and are not marked unsupported in the browser.
- **Unity physics is barely used.** There are 7 references, all to collider shapes, and none to rigidbodies, raycasts or the physics step.
- **Shader source is available.** The install ships readable source for 294 of the 296 shaders the game looks up by name.
- **The hard parts** are execution speed, the shaders, background threads, and Unity's packed asset formats. They are ranked below.

## Inventory by area

| Area | References | Distinct members | Types |
| --- | ---: | ---: | ---: |
| Math and value types | 89,952 | 307 | 16 |
| Shaders and materials | 769 | 42 | 5 |
| Rendering, textures and display | 1,164 | 141 | 19 |
| Objects, scenes, lifecycle and time | 865 | 73 | 14 |
| Input | 368 | 23 | 4 |
| Audio | 224 | 33 | 6 |
| Asset loading and web requests | 104 | 38 | 11 |
| Physics | 7 | 6 | 3 |
| Unity UI | 38 | 10 | 4 |
| Application, saves and platform | 117 | 31 | 6 |
| Diagnostics, attributes and other | 131 | 28 | 12 |
| **Total** | **93,739** | **732** | **100** |

"References" are places in the code that mention a member. They are not how often it runs. A member used once can still run every frame.

## Hardest parts, in order

### 1. Execution speed

`Assembly-CSharp.dll` is 9 MB with 25,420 methods and about 2.1 million IL instructions. Ahead-of-time compilation happens when a .NET WebAssembly app is built, and this project cannot build or ship the game's code. DLLs loaded from the player's folder should therefore run in the [.NET interpreter with its partial JIT](https://learn.microsoft.com/en-us/aspnet/core/blazor/webassembly-build-tools-and-aot). That is an inference from the documentation and has not been tested.

The game leans on tiny `Vector2` and `Mathf` calls, over 72,000 references between them, which is a poor fit for an interpreter. The shim itself can be compiled ahead of time, but each call into it still has a cost. Whether a full room can hold the game's 40 updates per second is the biggest unknown in the project, and it should be measured before anything else is built.

### 2. Shaders

| Measure | Count |
| --- | ---: |
| Shader source files | 308 |
| Use `GrabPass` (read back the screen mid-frame) | 73 |
| Sample the level texture | 178 |
| Target shader model 3 | 197 |
| Target shader model 4 or 5 | 93 |
| Have compile-time variants | 39 |
| Have more than one program | 16 |
| Read the depth texture | 11 |
| Use stencil or geometry stages | 0 |

They are Unity ShaderLab with Cg/HLSL, so each needs translating to WebGL2 (GLSL) or WebGPU (WGSL) on the player's machine, along with the parts of `UnityCG.cginc` they use. `GrabPass` forces a screen copy between draws, so draw order must match Unity's exactly. One effect uses a compute shader, which WebGL2 does not have. It can be skipped at first.

### 3. Threads and blocking waits

The game's main assembly creates threads in 9 places and the platform layer in 9 more. They cover world loading, room preparation, AI maps, mod merging and save files. There are also 17 `Thread.Sleep` calls, several of them in world and map loading, where they may be waiting for a worker to finish.

By default .NET in the browser is single-threaded, and `Thread.Start` is marked unsupported there. The multithreaded build is [described as an experiment and is off by default](https://github.com/dotnet/runtime/blob/main/src/mono/wasm/features.md), with open reports of [heap corruption](https://github.com/dotnet/runtime/issues/137903). It also needs special security headers that GitHub Pages cannot set directly. The safer route is to rewrite these call sites as the DLL is loaded, so the work runs inline or in slices.

### 4. Unity's packed assets

Levels, palettes and most text are loose files, which the existing viewer already reads. The rest is not:

- **Resources files:** about 660 MB, reached through 27 `Resources.Load` references.
- **Sound and music bundles:** about 1.8 GB in four LZ4-compressed `UnityFS` bundles. The audio inside needs a decoder, and its exact format has not been checked.
- **Addressables:** about 320 MB in six more bundles, reached through one helper.

This needs a parser for Unity's serialized files, texture formats and audio clips. Files this size must be read in pieces, never loaded whole.

### 5. Synchronous file access

The code makes 438 references to `File` and 120 to `Directory`, all expecting an immediate answer. Browser folder access is asynchronous. The install has over 30,000 loose files, so the shim needs an in-memory index and either preloaded files or a worker with synchronous storage.

### 6. Camera, render targets and readback

Beyond drawing meshes, the game uses `RenderTexture`, `Graphics.Blit`, command buffers attached to camera events, and one asynchronous GPU readback. The set is small (see the CSV), but the ordering has to be right for the level and water effects. `Texture2D` pixel reads and writes are frequent, with 156 references to `GetPixel` alone, so textures need a CPU-side copy.

## Easier than expected

- **Objects and scenes:** The game has few `MonoBehaviour` classes and one scene load. The shim needs a basic object, component and update loop, not Unity's full scene system.
- **Input:** Input goes through the Rewired library as well as Unity's `Input`. The game touches 172 Rewired members in 703 references. Replacing that layer with a small stand-in avoids running Rewired itself, which is obfuscated and calls Windows input libraries directly.
- **Randomness:** Only 9 members of `Random` are used, but seeds are set in 185 places. The shim must reproduce Unity's exact number sequence or seeded content will differ from the real game.
- **.NET gaps:** Besides threads, the gaps are MD5 (2 references), Rijndael encryption for saves (2) and `NetDataContractSerializer` (1). All can be replaced with small managed versions.

## Native libraries to stub

None of these can load in a browser. Offline stand-ins are enough.

| Library | References from the game | Distinct members |
| --- | ---: | ---: |
| Steamworks.NET | 114 | 64 |
| Epic Online Services | 68 | 49 |
| Epic plugin for Unity | 50 | 20 |
| GOG Galaxy | 20 | 15 |

The game also refers to the MonoMod hook library for its built-in mod hooks. MonoMod patches running code, so the hook events should become plain stand-ins. Code mods are out of scope until the base game runs.

## Suggested next step

Build a small speed test before any rendering work: load the player's own `Assembly-CSharp.dll` in .NET WebAssembly against a stub `UnityEngine` that has only the maths types, then time a maths-heavy part of the game. If that is too slow, the plan needs to change, for example by compiling the DLL to WebAssembly on the player's machine.

## Method and limits

The DLLs were read with Mono.Cecil and nothing was executed. Counts cover `Assembly-CSharp`, `Assembly-CSharp-firstpass` and `GoKit`, and include method calls, field accesses and method pointers. The CSV also lists types used only in signatures, fields, locals, attributes and generics.

- Built-in array operations on Unity types are excluded from the totals.
- Calls made through reflection are not visible to this method.
- Third-party libraries are not in the totals. If Rewired, Unity UI, TextMeshPro or Addressables were run as they are, each would add between 65 and 376 members beyond the 732.
- Base library references were compared with the .NET 10.0.12 desktop runtime by name and parameters, using its "unsupported in browser" markers. That check also covered Rewired. Matching signatures do not prove matching behaviour.
- Shader counts are text matches on the source with comments removed.

## Details by area

### Math and value types

| Type | References | Members | Most used |
| --- | ---: | ---: | --- |
| `UnityEngine.Vector2` | 54,956 | 44 | operator Multiply 8,997, y 8,242, x 8,089, operator Addition 7,777, constructor 7,606 |
| `UnityEngine.Mathf` | 17,798 | 43 | Lerp 6,243, InverseLerp 2,440, Pow 2,094, Max 1,455, Abs 1,223 |
| `UnityEngine.Random` | 8,470 | 9 | get value 5,588, Range 2,302, InitState 185, get state 172, set state 171 |
| `UnityEngine.Color` | 4,805 | 32 | constructor 2,098, Lerp 1,284, get white 255, r 190, g 176 |
| `UnityEngine.Vector3` | 1,653 | 37 | Slerp 306, z 237, x 220, y 204, constructor 176 |
| `Unity.Mathematics.float2` | 1,008 | 13 | operator Multiply 244, operator Implicit 190, operator Subtraction 145, operator Addition 113, y 95 |
| `UnityEngine.Rect` | 659 | 28 | get width 93, get height 79, constructor 53, get xMin 51, get y 49 |
| `UnityEngine.Vector4` | 167 | 12 | operator Implicit 33, y 31, x 28, w 23, constructor 21 |
| `Unity.Mathematics.float4` | 112 | 24 | operator Multiply 16, constructor 15, operator Addition 12, w 11, x 11 |
| `Unity.Mathematics.math` | 110 | 13 | lerp 56, distance 26, pow 6, dot 5, sign 4 |
| `Unity.Mathematics.float3` | 83 | 17 | z 15, x 14, constructor 13, y 12, operator Multiply 11 |
| `UnityEngine.Quaternion` | 63 | 16 | operator Multiply 13, get eulerAngles 9, AngleAxis 7, Euler 5, y 5 |
| `Unity.Mathematics.int2` | 29 | 4 | constructor 9, x 9, y 9, operator Addition 2 |
| `UnityEngine.Color32` | 28 | 8 | operator Implicit 8, g 5, a 4, b 4, r 4 |
| `UnityEngine.Vector2Int` | 8 | 6 | operator Implicit 3, constructor 1, get x 1, get y 1, set x 1 |
| `UnityEngine.Bounds` | 3 | 1 | constructor 3 |

### Shaders and materials

| Type | References | Members | Most used |
| --- | ---: | ---: | --- |
| `UnityEngine.Shader` | 705 | 16 | Find 382, PropertyToID 74, SetGlobalFloat 68, SetGlobalTexture 60, SetGlobalVector 58 |
| `UnityEngine.Material` | 48 | 12 | constructor 18, SetFloat 11, set renderQueue 6, SetVector 3, EnableKeyword 2 |
| `UnityEngine.ComputeBuffer` | 6 | 4 | get count 3, constructor 1, Release 1, SetData 1 |
| `UnityEngine.MaterialPropertyBlock` | 6 | 6 | constructor 1, Clear 1, SetBuffer 1, SetColor 1, SetFloat 1 |
| `UnityEngine.ComputeShader` | 4 | 4 | Dispatch 1, SetBuffer 1, SetFloat 1, SetVector 1 |

### Rendering, textures and display

| Type | References | Members | Most used |
| --- | ---: | ---: | --- |
| `UnityEngine.Texture2D` | 450 | 24 | GetPixel 156, constructor 100, SetPixel 76, Apply 42, get blackTexture 22 |
| `UnityEngine.Texture` | 297 | 7 | get height 86, get width 79, set filterMode 79, set wrapMode 39, set anisoLevel 12 |
| `UnityEngine.Mesh` | 116 | 22 | set vertices 22, constructor 16, set uv 15, set triangles 14, RecalculateBounds 10 |
| `UnityEngine.Camera` | 76 | 24 | get main 20, RemoveCommandBuffer 7, set orthographicSize 6, set targetTexture 6, GetCommandBuffers 5 |
| `UnityEngine.ImageConversion` | 40 | 3 | LoadImage 34, EncodeToPNG 6 |
| `UnityEngine.RenderTexture` | 38 | 12 | constructor 18, GetTemporary 6, Release 3, ReleaseTemporary 3, set autoGenerateMips 3 |
| `UnityEngine.Screen` | 27 | 7 | SetResolution 5, get currentResolution 5, get fullScreen 5, get height 4, get width 4 |
| `UnityEngine.Renderer` | 22 | 8 | get material 11, SetPropertyBlock 3, GetPropertyBlock 2, set sharedMaterial 2, get isVisible 1 |
| `UnityEngine.Graphics` | 21 | 4 | Blit 20, CopyTexture 1 |
| `UnityEngine.Rendering.CommandBuffer` | 21 | 10 | get name 6, Blit 5, constructor 3, set name 3, Dispose 2 |
| `UnityEngine.MeshFilter` | 16 | 3 | set sharedMesh 8, get sharedMesh 7, get mesh 1 |
| `UnityEngine.Display` | 12 | 3 | get main 6, get systemHeight 3, get systemWidth 3 |
| `UnityEngine.Rendering.RenderTargetIdentifier` | 12 | 1 | operator Implicit 12 |
| `UnityEngine.QualitySettings` | 6 | 4 | set vSyncCount 3, GetQualityLevel 1, get maxQueuedFrames 1, get vSyncCount 1 |
| `UnityEngine.Resolution` | 3 | 3 | get height 1, get refreshRate 1, get width 1 |
| `UnityEngine.Rendering.AsyncGPUReadbackRequest` | 2 | 2 | GetData 1, get hasError 1 |

3 more types are in the CSV.

### Objects, scenes, lifecycle and time

| Type | References | Members | Most used |
| --- | ---: | ---: | --- |
| `UnityEngine.Object` | 435 | 14 | operator Inequality 161, operator Equality 109, Destroy 92, set name 27, operator Implicit 19 |
| `UnityEngine.GameObject` | 122 | 10 | get transform 31, AddComponent 25, GetComponent 20, constructor 19, SetActive 19 |
| `UnityEngine.Time` | 81 | 10 | get deltaTime 29, get time 24, get frameCount 11, get fixedDeltaTime 5, get realtimeSinceStartup 3 |
| `UnityEngine.Transform` | 78 | 19 | get position 8, set parent 8, get localScale 7, set position 7, get rotation 6 |
| `UnityEngine.Component` | 61 | 5 | get gameObject 45, get transform 7, GetComponent 6, GetComponentInParent 2, set tag 1 |
| `UnityEngine.MonoBehaviour` | 53 | 2 | constructor 44, StartCoroutine 9 |
| `UnityEngine.Behaviour` | 14 | 2 | set enabled 11, get enabled 3 |
| `UnityEngine.AsyncOperation` | 9 | 4 | get isDone 5, set allowSceneActivation 2, add_completed 1, get progress 1 |
| `UnityEngine.Events.UnityEvent` | 5 | 1 | Invoke 5 |
| `UnityEngine.ScriptableObject` | 3 | 2 | constructor 2, CreateInstance 1 |
| `UnityEngine.LayerMask` | 1 | 1 | GetMask 1 |
| `UnityEngine.WaitForEndOfFrame` | 1 | 1 | constructor 1 |
| `UnityEngine.WaitForSeconds` | 1 | 1 | constructor 1 |
| `UnityEngine.SceneManagement.SceneManager` | 1 | 1 | LoadSceneAsync 1 |

### Input

| Type | References | Members | Most used |
| --- | ---: | ---: | --- |
| `UnityEngine.Input` | 350 | 14 | GetKey 219, GetMouseButton 75, get mousePosition 23, GetKeyDown 17, get anyKey 6 |
| `UnityEngine.Cursor` | 8 | 1 | set visible 8 |
| `UnityEngine.Touch` | 8 | 6 | get deltaPosition 2, get position 2, get deltaTime 1, get fingerId 1, get phase 1 |
| `UnityEngine.GUIUtility` | 2 | 2 | get systemCopyBuffer 1, set systemCopyBuffer 1 |

### Audio

| Type | References | Members | Most used |
| --- | ---: | ---: | --- |
| `UnityEngine.AudioSource` | 176 | 19 | get clip 47, set clip 21, get isPlaying 16, get time 13, set time 13 |
| `UnityEngine.AudioClip` | 35 | 7 | get length 16, get loadState 12, LoadAudioData 3, GetData 1, get frequency 1 |
| `UnityEngine.AudioListener` | 9 | 4 | set volume 6, get pause 1, get volume 1, set pause 1 |
| `UnityEngine.AudioLowPassFilter` | 2 | 1 | set cutoffFrequency 2 |
| `UnityEngine.Networking.DownloadHandlerAudioClip` | 1 | 1 | GetContent 1 |
| `UnityEngine.Networking.UnityWebRequestMultimedia` | 1 | 1 | GetAudioClip 1 |

### Asset loading and web requests

| Type | References | Members | Most used |
| --- | ---: | ---: | --- |
| `UnityEngine.Resources` | 37 | 5 | Load 27, UnloadAsset 6, FindObjectsOfTypeAll 2, UnloadUnusedAssets 2 |
| `UnityEngine.Networking.UnityWebRequest` | 23 | 7 | get error 6, Dispose 4, get downloadHandler 4, SendWebRequest 3, Get 2 |
| `UnityEngine.AssetBundle` | 12 | 5 | Contains 5, LoadAsset 4, LoadAssetAsync 1, LoadFromFileAsync 1, Unload 1 |
| `UnityEngine.WWW` | 12 | 9 | constructor 3, GetAudioClip 3, get assetBundle 2, Dispose 1, get error 1 |
| `UnityEngine.TextAsset` | 5 | 1 | get text 5 |
| `UnityEngine.Networking.DownloadHandler` | 4 | 1 | get data 4 |
| `UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle`1` | 4 | 3 | WaitForCompletion 2, get Result 1, get Status 1 |
| `UnityEngine.AddressableAssets.Addressables` | 3 | 3 | LoadAssetsAsync 1, LoadResourceLocationsAsync 1, Release 1 |
| `UnityEngine.AssetBundleManifest` | 2 | 2 | GetAllAssetBundlesWithVariant 1, GetAllDependencies 1 |
| `UnityEngine.AssetBundleCreateRequest` | 1 | 1 | get assetBundle 1 |
| `UnityEngine.AssetBundleRequest` | 1 | 1 | get asset 1 |

### Physics

| Type | References | Members | Most used |
| --- | ---: | ---: | --- |
| `UnityEngine.MeshCollider` | 3 | 2 | set convex 2, set sharedMesh 1 |
| `UnityEngine.BoxCollider` | 2 | 2 | get center 1, get size 1 |
| `UnityEngine.SphereCollider` | 2 | 2 | get center 1, get radius 1 |

### Unity UI

| Type | References | Members | Most used |
| --- | ---: | ---: | --- |
| `UnityEngine.UI.Text` | 26 | 3 | set text 20, set font 5, get text 1 |
| `UnityEngine.UI.CanvasScaler` | 5 | 2 | set referenceResolution 3, get referenceResolution 2 |
| `UnityEngine.UI.RawImage` | 4 | 2 | set texture 3, set uvRect 1 |
| `UnityEngine.RectTransform` | 3 | 3 | get rect 1, set offsetMax 1, set offsetMin 1 |

### Application, saves and platform

| Type | References | Members | Most used |
| --- | ---: | ---: | --- |
| `UnityEngine.Application` | 61 | 14 | get persistentDataPath 16, get dataPath 12, Quit 7, get streamingAssetsPath 7, set targetFrameRate 5 |
| `UnityEngine.SocialPlatforms.Impl.Achievement` | 24 | 8 | get id 7, get completed 5, constructor 3, get lastReportedDate 3, SetCompleted 2 |
| `UnityEngine.PlayerPrefs` | 23 | 4 | GetString 6, HasKey 6, Save 6, SetString 5 |
| `UnityEngine.SocialPlatforms.IAchievement` | 6 | 2 | get completed 4, get id 2 |
| `UnityEngine.SystemInfo` | 2 | 2 | get graphicsDeviceVersion 1, get processorCount 1 |
| `UnityEngine.Application/LogCallback` | 1 | 1 | constructor 1 |

### Diagnostics, attributes and other

| Type | References | Members | Most used |
| --- | ---: | ---: | --- |
| `UnityEngine.Debug` | 91 | 7 | Log 60, LogWarning 23, LogError 6, LogException 2 |
| `UnityEngine.Gizmos` | 17 | 3 | DrawLine 7, set color 7, get color 3 |
| `Unity.Burst.CompilerServices.Hint` | 3 | 1 | Likely 3 |
| `Unity.Collections.NativeArray`1` | 3 | 2 | get Item 2, get Length 1 |
| `UnityEngine.PropertyAttribute` | 3 | 1 | constructor 3 |
| `Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderDescription` | 3 | 3 | get Category 1, get Name 1, get UnitType 1 |
| `Unity.Profiling.ProfilerRecorder` | 3 | 3 | Dispose 1, StartNew 1, get LastValue 1 |
| `Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle` | 2 | 2 | GetAvailable 1, GetDescription 1 |
| `UnityEngine.FrameTimingManager` | 2 | 2 | CaptureFrameTimings 1, GetLatestTimings 1 |
| `UnityEngine.FrameTiming` | 2 | 2 | cpuFrameTime 1, gpuFrameTime 1 |
| `UnityEngine.ParticleSystem` | 1 | 1 | IsAlive 1 |
| `Unity.Profiling.ProfilerCategory` | 1 | 1 | operator Implicit 1 |
