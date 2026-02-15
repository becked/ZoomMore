# Camera Zoom Mod for Old World

A guide to creating a Harmony mod that extends the camera zoom range in Old World. Every method and value in this document has been validated against the decompiled game code.

## How Zoom Works in Old World

Old World uses Unity and has a single camera controller: `GameCamera` (a `MonoBehaviour` in `Assembly-CSharp.dll`). The zoom system operates on a **normalized 0.0 to 1.0 range** that maps to physical camera distance via a power curve.

### Core Fields (GameCamera.cs)

| Field | Default | Purpose |
|-------|---------|---------|
| `minZoomDistance` | 30f | Camera distance when fully zoomed in (zoom = 0.0) |
| `maxZoomDistance` | 300f | Camera distance when fully zoomed out (zoom = 1.0) |
| `cityMinZoomDistance` | 30f | Min distance when viewing a city |
| `minZoomFOV` | 45f | Field of view when zoomed in |
| `maxZoomFOV` | 45f | Field of view when zoomed out (same as min = constant FOV) |
| `minZoomRotation` | (45, 0, 0) | Camera pitch when zoomed in |
| `maxZoomRotation` | (45, 0, 0) | Camera pitch when zoomed out (same = constant angle) |
| `zoomDistanceExponent` | 2f | Power curve exponent (quadratic by default) |

These are `public` serialized Unity fields. Their actual runtime values come from the Unity scene file, which may differ from the C# defaults above. The Harmony patch overrides whatever values are loaded.

### Zoom Calculation

```
targetZoom: 0.0 (fully zoomed in) to 1.0 (fully zoomed out)
  → clamped by Mathf.Clamp01() in UpdateCameraZoom() (line 351)

distance = Lerp(currentMinZoomDistance, maxZoomDistance, Pow(targetZoom, zoomDistanceExponent))
  → With defaults: Lerp(30, 300, Pow(zoom, 2))
  → At zoom 0.0: distance = 30
  → At zoom 0.5: distance = Lerp(30, 300, 0.25) = 97.5
  → At zoom 1.0: distance = 300

FOV = Lerp(minZoomFOV, maxZoomFOV, Pow(zoom, exponent))
  → Currently both 45°, so FOV is always 45°

Rotation = Lerp(minZoomRotation, maxZoomRotation, Pow(zoom, exponent))
  → Currently both (45,0,0), so pitch is always 45°
```

### Zoom Input (lines 333-352)

- Mouse wheel: `targetZoom += -scrollDelta * 0.1` (field: `zoomMouseWheelSpeed`)
- Page Down/Up: `targetZoom -= deltaTime * zoomKeySpeed` (zoom in) / `+= ...` (zoom out)
- Result is clamped to [0, 1] - **the 0-1 range itself cannot be extended**

### Key Insight

Because everything routes through the normalized 0-1 range, changing `minZoomDistance` and `maxZoomDistance` is sufficient to change the actual zoom range. The input system, interpolation, LOD thresholds, and all other consumers operate on the normalized value and will continue to work correctly.

---

## Why a Harmony DLL Mod Is Required

The zoom limits are C# fields on a MonoBehaviour, not XML configuration. The only camera-related XML globals are:

- `CAMERA_MAX_TRAVEL_DISTANCE` (globalsInt.xml) - max pan jump distance, not zoom
- `AUDIO_LISTENER_MAX_ZOOM_HEIGHT` (globalsFloat.xml) - audio listener height, not zoom

There is no XML path to change zoom limits. A Harmony DLL mod is the only option.

---

## The Assembly-CSharp Restriction

**Critical constraint**: Old World explicitly blocks mods from referencing `Assembly-CSharp.dll` at compile time.

From `UserScriptManager.cs` (line 13, 346-355):
```csharp
private static List<string> invalidDllReferenceNames = new List<string> { "Assembly-CSharp" };

// During LoadAssembly():
AssemblyName[] referencedAssemblies = assembly.GetReferencedAssemblies();
for (int i = 0; i < referencedAssemblies.Length; i++)
{
    if (invalidDllReferenceNames.Contains(referencedAssemblies[i].Name))
    {
        invalidMod = true;
        Debug.LogError("Mod dlls cannot reference Assembly-CSharp. Disabling Mod: " + filePath);
        return (filePath, null);
    }
}
```

This means:
- You **cannot** write `typeof(GameCamera)` in your code
- You **cannot** use `[HarmonyPatch(typeof(GameCamera), "Start")]` annotations
- You **must** use Harmony's manual patching API with runtime type resolution

### Solution: Manual Patching with AccessTools

Harmony's `AccessTools.TypeByName()` searches all loaded assemblies at runtime (including Assembly-CSharp, which IS loaded - the game runs from it). Combined with `harmony.Patch()`, this lets us patch GameCamera without a compile-time reference.

---

## Systems That Depend on Camera Zoom

All of these use the **normalized** `CurrentZoom` value (0-1), not the physical distance. Changing `minZoomDistance`/`maxZoomDistance` remaps what that 0-1 range means physically, but these systems will continue to trigger at the same normalized thresholds.

### 1. Terrain Texture LOD (TerrainTextureRenderer.cs, line 1342-1348)

```csharp
float num = 0.85f;
bool flag = ((!((AppMain.gApp.Client.Camera?.CurrentZoom ?? 0f) > num)) ? true : false);
zoomedIn = flag;
```

At `CurrentZoom > 0.85`, terrain textures switch to lower detail. This is a **normalized** check - unaffected by distance changes. No action needed.

### 2. Animation LOD (CameraLODNotifier.cs, line 25, 67-76)

```csharp
public float CamZoomThreshold { get; set; } = 0.95f;
// ...
float num = Camera()?.CurrentZoom ?? 0f;
if (num > CamZoomThreshold && !IsZoomedOut()) { TriggerLODChanged(increaseLOD: false); }
```

At `CurrentZoom > 0.95`, unit animations reduce detail. Also a **normalized** check. No action needed.

### 3. Audio Listener Height (AudioTerrainListener.cs, lines 92-98)

```csharp
float num = Mathf.Max(0f, _gameCamera.CurrentZoom - ZoomMinimumMovementThreshold);
if (ZoomMinimumMovementThreshold != 0f)
    num /= 1f - ZoomMinimumMovementThreshold;
num = Mathf.Pow(num, 4f);  // 4th power curve
position.y += globals.AUDIO_LISTENER_MAX_ZOOM_HEIGHT * ListenerHeightPercentage;
```

Uses normalized zoom with a 4th-power curve. The listener height is bounded by `AUDIO_LISTENER_MAX_ZOOM_HEIGHT` (50.0 from globalsFloat.xml). No action needed, though you could increase the XML value if audio feels wrong at extreme zoom-out.

### 4. World-Space UI Scaling (WorldSpaceUI.cs, lines 219-242)

```csharp
public float ZoomScale {
    get {
        // Uses AnimationCurve evaluated at CurrentZoom
        // Default: Keyframe(0f, 1f) to Keyframe(1f, 2f)
        return defaultCurve.Evaluate(CurrentZoom);
    }
}
```

UI elements scale from 1x to 2x across the zoom range. Uses normalized zoom. No action needed.

### 5. Minimap (Minimap.cs, line 114-117)

Tracks `CurrentZoom` to know when to redraw the camera viewport rectangle. Uses normalized zoom. No action needed.

### 6. Camera Pan Speed (GameCamera.cs, line 396)

```csharp
float num = movementSpeed * CalculateZoomDistance(CurrentZoom) * Time.unscaledDeltaTime;
```

Pan speed is proportional to **physical** zoom distance. With a larger `maxZoomDistance`, panning at full zoom-out will be faster (proportionally). This is desirable - you need to pan faster to traverse the larger visible area.

### 7. Layer Cull Distance (GameCamera.cs, lines 175-177)

```csharp
float[] array = new float[32];
array[LayerMask.NameToLayer("Lights")] = 64f;
cameraComponent.layerCullDistances = array;
```

Point lights are culled beyond 64 units from the camera. At max zoom-out, the camera is physically far from the terrain, so point lights already stop rendering in the upper portion of the default zoom range. With a larger `maxZoomDistance`, this remains unchanged - lights were already invisible at high zoom. You could increase this to ~128 or higher for closer-zoom scenarios, but it would cost performance.

### 8. Shadow Distance (CameraShadowSettings.cs)

```csharp
currentShadowDistance = 1f;
currentShadowDistance *= Vector4.Dot(shadowDistanceFromCameraPosition, cameraPosition.SetW(1f));
currentShadowDistance *= Vector4.Dot(shadowDistanceFromCameraDirection, cameraForward.SetW(1f));
QualitySettings.shadowDistance = currentShadowDistance;
```

Shadows scale with camera position (not normalized zoom). At greater distances, the dot product with `shadowDistanceFromCameraPosition` increases, naturally extending the shadow draw distance. However, the actual shadow maps may become too sparse to be visible. Shadows potentially look thin/absent when zoomed far out. This is a cosmetic-only issue.

### 9. Far Clip Plane

The Unity Camera's `farClipPlane` is set in the scene file (not in code). If the default far clip plane is less than your new `maxZoomDistance`, distant terrain will clip. The patch should set `farClipPlane` to be safely larger than `maxZoomDistance`.

### 10. Private Field: currentMinZoomDistance (line 82)

`Start()` copies `minZoomDistance` into the private field `currentMinZoomDistance` on line 166:
```csharp
currentMinZoomDistance = minZoomDistance;
```

This runs BEFORE our Postfix. So after our Postfix changes `minZoomDistance`, `currentMinZoomDistance` still holds the old value. However, `MoveTowardsTarget()` (called every frame) lerps it toward the correct value:
```csharp
currentMinZoomDistance = Mathf.Lerp(currentMinZoomDistance, cityMode ? cityMinZoomDistance : minZoomDistance, t);
```

This self-corrects within a few frames. For immediate effect, the patch can set it via Traverse.

---

## What to Change

### Required Changes

| Field | Default | Suggested | Why |
|-------|---------|-----------|-----|
| `maxZoomDistance` | 300f | 500-600f | Zoom out farther |
| `minZoomDistance` | 30f | 10-15f | Zoom in closer |
| `farClipPlane` | scene default | maxZoomDistance + 200 | Prevent terrain clipping at extreme zoom-out |

### Optional Changes

| Field | Default | Suggested | Why |
|-------|---------|-----------|-----|
| `cityMinZoomDistance` | 30f | 10-15f | Zoom in closer in city view too |
| `currentMinZoomDistance` | (private, copied from minZoomDistance) | same as minZoomDistance | Immediate effect without waiting for lerp |
| `maxZoomFOV` | 45f | 50-55f | Slightly wider view when zoomed out (risk: fisheye) |
| `maxZoomRotation` | (45, 0, 0) | (55-65, 0, 0) | Steeper angle when zoomed out for better overview |
| Light cull distance | 64f | 128-200f | Render point lights at more zoom levels (costs perf) |

---

## Complete Mod Implementation

### Project Structure

```
CameraZoomMod/
├── Source/
│   └── CameraZoomMod.cs
├── CameraZoomMod.csproj
├── ModInfo.xml
├── deploy.sh
└── .env
```

### CameraZoomMod.csproj

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net472</TargetFramework>
    <AssemblyName>CameraZoomMod</AssemblyName>
    <RootNamespace>CameraZoomMod</RootNamespace>
    <LangVersion>9.0</LangVersion>
    <OutputType>Library</OutputType>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>
    <OutputPath>bin/</OutputPath>
  </PropertyGroup>

  <!-- Platform-specific paths to game assemblies -->
  <PropertyGroup Condition="$([MSBuild]::IsOSPlatform('Windows'))">
    <OldWorldManagedPath>$(OldWorldPath)\OldWorld_Data\Managed</OldWorldManagedPath>
  </PropertyGroup>
  <PropertyGroup Condition="$([MSBuild]::IsOSPlatform('OSX'))">
    <OldWorldManagedPath>$(OldWorldPath)/OldWorld.app/Contents/Resources/Data/Managed</OldWorldManagedPath>
  </PropertyGroup>
  <PropertyGroup Condition="$([MSBuild]::IsOSPlatform('Linux'))">
    <OldWorldManagedPath>$(OldWorldPath)/OldWorld_Data/Managed</OldWorldManagedPath>
  </PropertyGroup>

  <ItemGroup>
    <Compile Include="Source/**/*.cs" />
  </ItemGroup>

  <!-- Harmony via NuGet -->
  <ItemGroup>
    <PackageReference Include="Lib.Harmony" Version="2.4.2" />
  </ItemGroup>

  <!-- Game assembly references (Private=false: don't copy to output) -->
  <ItemGroup>
    <Reference Include="TenCrowns.GameCore">
      <HintPath>$(OldWorldManagedPath)/TenCrowns.GameCore.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="UnityEngine">
      <HintPath>$(OldWorldManagedPath)/UnityEngine.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="UnityEngine.CoreModule">
      <HintPath>$(OldWorldManagedPath)/UnityEngine.CoreModule.dll</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>

</Project>
```

### ModInfo.xml

```xml
<?xml version="1.0"?>
<ModInfo xmlns:xsd="http://www.w3.org/2001/XMLSchema"
         xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
  <displayName>Extended Camera Zoom</displayName>
  <description>Extends the camera zoom range to allow zooming in closer and zooming out farther.</description>
  <author>YourName</author>
  <modversion>1.0.0</modversion>
  <modbuild>1.0.81098</modbuild>
  <tags>GameInfo</tags>
  <singlePlayer>true</singlePlayer>
  <multiplayer>false</multiplayer>
  <scenario>false</scenario>
  <scenarioToggle>false</scenarioToggle>
  <blocksMods>false</blocksMods>
  <modDependencies />
  <modIncompatibilities />
  <modWhitelist />
  <gameContentRequired>NONE</gameContentRequired>
</ModInfo>
```

### Source/CameraZoomMod.cs

```csharp
using System;
using System.Reflection;
using HarmonyLib;
using TenCrowns.AppCore;
using UnityEngine;

namespace CameraZoomMod
{
    public class CameraZoomMod : ModEntryPointAdapter
    {
        private const string HarmonyId = "com.community.camerazoom";
        private static Harmony _harmony;

        // ── Configurable zoom values ──
        // Change these to taste. Defaults for comparison:
        //   minZoomDistance = 30, maxZoomDistance = 300, cityMinZoomDistance = 30
        private const float NewMinZoomDistance = 15f;
        private const float NewMaxZoomDistance = 500f;
        private const float NewCityMinZoomDistance = 15f;

        // Far clip plane must exceed max camera distance to avoid terrain clipping.
        // The camera sits at maxZoomDistance from the look-at point, at a 45° angle,
        // so the actual camera-to-far-terrain distance can exceed maxZoomDistance.
        private const float NewFarClipPlane = 800f;

        public override void Initialize(ModSettings modSettings)
        {
            base.Initialize(modSettings);

            try
            {
                _harmony = new Harmony(HarmonyId);
                ApplyPatches();
                Debug.Log("[CameraZoomMod] Harmony patches applied successfully.");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[CameraZoomMod] Failed to apply patches: {ex}");
            }
        }

        public override void Shutdown()
        {
            _harmony?.UnpatchAll(HarmonyId);
            Debug.Log("[CameraZoomMod] Harmony patches removed.");
            base.Shutdown();
        }

        private void ApplyPatches()
        {
            // GameCamera is in Assembly-CSharp, which we cannot reference at compile time.
            // Use AccessTools.TypeByName to resolve it at runtime from loaded assemblies.
            Type gameCameraType = AccessTools.TypeByName("GameCamera");
            if (gameCameraType == null)
            {
                Debug.LogError("[CameraZoomMod] Could not find GameCamera type.");
                return;
            }

            MethodInfo startMethod = AccessTools.Method(gameCameraType, "Start");
            if (startMethod == null)
            {
                Debug.LogError("[CameraZoomMod] Could not find GameCamera.Start method.");
                return;
            }

            // Patch GameCamera.Start() with a Postfix that modifies zoom fields
            // after Unity deserialization and the original Start() have run.
            _harmony.Patch(
                original: startMethod,
                postfix: new HarmonyMethod(typeof(CameraZoomMod), nameof(GameCamera_Start_Postfix))
            );

            Debug.Log($"[CameraZoomMod] Patched GameCamera.Start -> " +
                       $"zoom range [{NewMinZoomDistance}, {NewMaxZoomDistance}], " +
                       $"farClipPlane={NewFarClipPlane}");
        }

        /// <summary>
        /// Runs immediately after GameCamera.Start(). At this point:
        ///   - Unity has deserialized the scene values into the public fields
        ///   - Start() has copied minZoomDistance into private currentMinZoomDistance
        ///   - Start() has set up the Camera component reference
        ///
        /// We use Harmony's Traverse to access fields by name since we cannot
        /// reference the GameCamera type at compile time.
        /// </summary>
        private static void GameCamera_Start_Postfix(object __instance)
        {
            try
            {
                Traverse t = Traverse.Create(__instance);

                // ── Required: extend zoom distance range ──
                t.Field("minZoomDistance").SetValue(NewMinZoomDistance);
                t.Field("maxZoomDistance").SetValue(NewMaxZoomDistance);
                t.Field("cityMinZoomDistance").SetValue(NewCityMinZoomDistance);

                // ── Required: fix private field that Start() already copied ──
                // Start() sets currentMinZoomDistance = minZoomDistance before our
                // Postfix runs, so it holds the old value. MoveTowardsTarget() will
                // lerp it to our new value within a few frames, but setting it here
                // gives immediate effect.
                t.Field("currentMinZoomDistance").SetValue(NewMinZoomDistance);

                // ── Required: extend far clip plane to prevent terrain clipping ──
                // The Camera component is stored in private field "cameraComponent".
                Camera cam = t.Field("cameraComponent").GetValue<Camera>();
                if (cam != null)
                {
                    cam.farClipPlane = NewFarClipPlane;
                }

                Debug.Log("[CameraZoomMod] Camera zoom values applied.");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[CameraZoomMod] Error in Start Postfix: {ex}");
            }
        }
    }
}
```

### .env

```bash
# macOS (Steam)
OLDWORLD_PATH="$HOME/Library/Application Support/Steam/steamapps/common/Old World"
OLDWORLD_MODS_PATH="$HOME/Library/Application Support/OldWorld/Mods"

# Windows (Steam) - uncomment and adjust if needed
# OLDWORLD_PATH="C:\Program Files (x86)\Steam\steamapps\common\Old World"
# OLDWORLD_MODS_PATH="%USERPROFILE%\Documents\My Games\OldWorld\Mods"

# Linux (Steam) - uncomment and adjust if needed
# OLDWORLD_PATH="$HOME/.steam/steam/steamapps/common/Old World"
# OLDWORLD_MODS_PATH="$HOME/.local/share/OldWorld/Mods"
```

### deploy.sh

```bash
#!/bin/bash
set -e
source .env

MOD_NAME="CameraZoomMod"
MOD_DIR="$OLDWORLD_MODS_PATH/$MOD_NAME"

echo "Building $MOD_NAME..."
export OldWorldPath="$OLDWORLD_PATH"
dotnet build -c Release

echo "Deploying to $MOD_DIR..."
mkdir -p "$MOD_DIR"
cp ModInfo.xml "$MOD_DIR/"
cp "bin/$MOD_NAME.dll" "$MOD_DIR/"

# Harmony runtime DLL - required alongside your mod DLL
HARMONY_DLL="$HOME/.nuget/packages/lib.harmony/2.4.2/lib/net472/0Harmony.dll"
if [ -f "$HARMONY_DLL" ]; then
    cp "$HARMONY_DLL" "$MOD_DIR/"
    echo "Copied 0Harmony.dll"
else
    echo "WARNING: 0Harmony.dll not found at $HARMONY_DLL"
    echo "  Run 'dotnet restore' first, then check the NuGet cache path."
fi

echo "Done! Mod deployed to: $MOD_DIR"
echo "Contents:"
ls -la "$MOD_DIR/"
```

---

## Build and Test

```bash
# 1. One-time: restore NuGet packages
dotnet restore

# 2. Build and deploy
chmod +x deploy.sh
./deploy.sh

# 3. Launch Old World, enable "Extended Camera Zoom" in Mod Manager

# 4. Check logs for success/errors
#    macOS: ~/Library/Logs/Mohawk Games/Old World/Player.log
#    Windows: %USERPROFILE%\AppData\LocalLow\Mohawk Games\Old World\Player.log
#    Linux: ~/.config/unity3d/Mohawk Games/Old World/Player.log
```

Look for these log lines:
```
[CameraZoomMod] Harmony patches applied successfully.
[CameraZoomMod] Patched GameCamera.Start -> zoom range [15, 500], farClipPlane=800
[CameraZoomMod] Camera zoom values applied.
```

---

## Tuning Guide

### Zoom Distance Values

| Style | minZoomDistance | maxZoomDistance | Notes |
|-------|---------------|----------------|-------|
| Subtle | 20 | 400 | ~33% more range each way |
| Moderate | 15 | 500 | ~2x close, ~67% more far (recommended) |
| Extreme | 8 | 800 | Very close / very far; test for visual issues |

### Additional Tweaks (Optional)

Add these to the Postfix if desired:

```csharp
// Slightly wider FOV when zoomed out (subtle, avoids fisheye)
t.Field("maxZoomFOV").SetValue(55f);

// Steeper camera angle when zoomed out for a more strategic overview
t.Field("maxZoomRotation").SetValue(new Vector3(60f, 0f, 0f));

// Increase point light render distance (default 64 units, costs perf)
Camera cam = t.Field("cameraComponent").GetValue<Camera>();
if (cam != null)
{
    float[] cullDistances = new float[32];
    cullDistances[LayerMask.NameToLayer("Lights")] = 128f;
    cam.layerCullDistances = cullDistances;
}
```

### What NOT to Change

- **`targetZoom` range (0-1)**: Hardcoded via `Mathf.Clamp01()`. Everything downstream depends on this range.
- **`zoomDistanceExponent`**: Changing from 2 makes zoom feel very different. Usually best left alone.
- **LOD thresholds** (`CamZoomThreshold = 0.95`, terrain texture threshold `0.85`): These are in separate classes and use normalized zoom, so they work correctly without modification.

---

## Compatibility Notes

- **Multiplayer**: Set `<multiplayer>false</multiplayer>` in ModInfo.xml. Camera changes are client-side only but could desync if they affect visibility calculations.
- **Other mods**: This mod patches `GameCamera.Start()`. It will conflict with any other mod that also patches this specific method. No conflicts with mods that patch gameplay classes (Player, City, etc.).
- **Game updates**: If Mohawk changes `GameCamera`'s field names or `Start()` signature, the mod will fail gracefully (logged error, no crash) due to the null checks in `ApplyPatches()`.

---

## Code Reference

All line numbers refer to the decompiled source at `decompiled/Assembly-CSharp/GameCamera.cs`.

| What | Location |
|------|----------|
| Zoom field declarations | Lines 41-62 |
| Start() - field initialization | Lines 159-180 |
| UpdateCameraZoom() - input + Clamp01 | Lines 333-352 |
| MoveTowardsTarget() - currentMinZoomDistance lerp | Lines 516-543 |
| CalculateZoomDistance() | Lines 564-568 |
| CalculateZoomFOV() | Lines 570-574 |
| CalculateZoomRotation() | Lines 576-585 |
| Layer cull distances | Lines 175-177 |
| Assembly-CSharp restriction | UserScriptManager.cs lines 13, 346-355 |
| Terrain texture LOD threshold | TerrainTextureRenderer.cs line 1342 |
| Animation LOD threshold | CameraLODNotifier.cs line 25 |
| Audio listener zoom formula | AudioTerrainListener.cs lines 92-98 |
| World-space UI zoom scaling | WorldSpaceUI.cs lines 219-242 |
| Shadow distance calculation | CameraShadowSettings.cs lines 14-22 |
