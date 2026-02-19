using System;
using System.Reflection;
using HarmonyLib;
using TenCrowns.AppCore;
using TenCrowns.GameCore;
using UnityEngine;

namespace ZoomMore
{
    public class CameraZoomMod : ModEntryPointAdapter
    {
        private const string HarmonyId = "com.jeff.zoommore";
        private static Harmony _harmony;

        // ── Zoom configuration ──
        // Vanilla defaults: min=30, max=300, cityMin=30
        private const float MinZoomDistance = 15f;
        private const float MaxZoomDistance = 500f;
        private const float CityMinZoomDistance = 15f;

        // Vanilla zoomMouseWheelSpeed = 0.1 (10% of range per scroll tick).
        // Reduced to ~1/3 of vanilla to give fine-grained control over the wider range.
        private const float ZoomMouseWheelSpeed = 0.025f;

        // Default zoom position (normalized 0-1, vanilla scene default = 0.5).
        // 0.55 gives distance ~Lerp(15, 500, 0.3025) ≈ 162, a comfortable
        // starting view slightly zoomed in from the physical midpoint.
        private const float DefaultTargetZoom = 0.4f;

        // Far clip plane must exceed max camera distance to prevent terrain clipping.
        private const float FarClipPlane = 800f;

        public override void Initialize(ModSettings modSettings)
        {
            base.Initialize(modSettings);

            if (_harmony != null) return; // Triple-load guard: game loads DLL three times

            try
            {
                _harmony = new Harmony(HarmonyId);
                ApplyPatches();
                Debug.Log("[ZoomMore] Harmony patches applied successfully.");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ZoomMore] Failed to apply patches: {ex}");
            }
        }

        public override void Shutdown()
        {
            _harmony?.UnpatchAll(HarmonyId);
            _harmony = null;
            Debug.Log("[ZoomMore] Harmony patches removed.");
            base.Shutdown();
        }

        private void ApplyPatches()
        {
            // GameCamera is in Assembly-CSharp, which we cannot reference at compile time.
            // Use AccessTools.TypeByName to resolve it at runtime from loaded assemblies.
            Type gameCameraType = AccessTools.TypeByName("GameCamera");
            if (gameCameraType == null)
            {
                Debug.LogError("[ZoomMore] Could not find GameCamera type.");
                return;
            }

            MethodInfo startMethod = AccessTools.Method(gameCameraType, "Start");
            if (startMethod == null)
            {
                Debug.LogError("[ZoomMore] Could not find GameCamera.Start method.");
                return;
            }

            _harmony.Patch(
                original: startMethod,
                postfix: new HarmonyMethod(typeof(CameraZoomMod), nameof(GameCameraStartPostfix))
            );

            Debug.Log($"[ZoomMore] Patched GameCamera.Start -> " +
                      $"zoom [{MinZoomDistance}, {MaxZoomDistance}], " +
                      $"wheelSpeed={ZoomMouseWheelSpeed}, defaultZoom={DefaultTargetZoom}, " +
                      $"farClip={FarClipPlane}");
        }

        /// <summary>
        /// Runs after GameCamera.Start(). At this point Unity has deserialized scene
        /// values and Start() has copied minZoomDistance into currentMinZoomDistance.
        /// We override both the public fields and the private copy.
        /// </summary>
        private static void GameCameraStartPostfix(object __instance)
        {
            try
            {
                Traverse t = Traverse.Create(__instance);

                // Extend zoom distance range
                t.Field("minZoomDistance").SetValue(MinZoomDistance);
                t.Field("maxZoomDistance").SetValue(MaxZoomDistance);
                t.Field("cityMinZoomDistance").SetValue(CityMinZoomDistance);

                // Fix private field that Start() already copied from the old minZoomDistance
                t.Field("currentMinZoomDistance").SetValue(MinZoomDistance);

                // Reduce scroll wheel zoom speed to compensate for wider range
                t.Field("zoomMouseWheelSpeed").SetValue(ZoomMouseWheelSpeed);

                // Set starting zoom to the physical midpoint of the range.
                // Start() already ran CurrentZoom = targetZoom with the scene default (0.5),
                // so we must update both the target and the backing field.
                t.Field("targetZoom").SetValue(DefaultTargetZoom);
                t.Field("currentZoom").SetValue(DefaultTargetZoom);

                // Extend far clip plane to prevent terrain clipping at max zoom-out
                Camera cam = t.Field("cameraComponent").GetValue<Camera>();
                if (cam != null)
                {
                    cam.farClipPlane = FarClipPlane;
                }

                Debug.Log("[ZoomMore] Camera zoom values applied.");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ZoomMore] Error in GameCamera.Start postfix: {ex}");
            }
        }
    }
}
