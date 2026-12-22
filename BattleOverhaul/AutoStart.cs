using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Sprocket;
using Sprocket.CustomBattles;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Debug: opens Custom Battle from the main menu and presses its confirm button, using the saved
    /// setup (CustomBattleSetup.json). Runs once per game launch.
    /// </summary>
    public class AutoStart : MonoBehaviour
    {
        public AutoStart(IntPtr ptr) : base(ptr) { }

        private enum Phase { WaitMenu, WaitSetup, Done }
        private Phase phase = Phase.WaitMenu;
        private float seenAt = -1f, nextLook, startedAt = -1f;
        private bool mapSet;
        private string savePath, savedSetup;
        private float restoreAt = -1f, shotAt = -1f;
        private int shots;
        private static float menuShotAt = -1f;

        /// <summary>Debug: two screenshots of the battle, 35 s and 50 s after it was requested, into BepInEx.</summary>
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct ManagedSpanWrapper { public IntPtr Begin; public int Length; }

        /// <summary>ScreenCapture.CaptureScreenshot through its engine icall (the interop wrapper needs a stripped span method).
        /// The file name goes as a UTF-16 span, as Unity 6 bindings pass strings.</summary>
        internal static unsafe void Capture(string path)
        {
            IntPtr p = IL2CPP.il2cpp_resolve_icall("UnityEngine.ScreenCapture::CaptureScreenshot_Injected");
            if (p == IntPtr.Zero) throw new InvalidOperationException("CaptureScreenshot_Injected icall not found");
            var fn = (delegate* unmanaged<ManagedSpanWrapper*, int, int, void>)p;
            fixed (char* c = path)
            {
                var span = new ManagedSpanWrapper { Begin = (IntPtr)c, Length = path.Length };
                fn(&span, 1, 1); // superSize 1, StereoScreenCaptureMode.LeftEye (1)
            }
        }

        /// <summary>Selects the "Generated terrain" entry the way the map dropdown does (MapConfigurator.SetMap).</summary>
        private static void PickGeneratedEntry()
        {
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<MapConfigurator>()))
            {
                var mc = o.TryCast<MapConfigurator>();
                if (mc?.maps == null) continue;
                for (int i = 0; i < mc.maps.Length; i++)
                    if (mc.maps[i]?.Localization?.Identifier == GeneratedMapMenu.Id) { mc.SetMap(i); if (Plugin.AutoShot.Value) menuShotAt = Time.realtimeSinceStartup + 2f; Plugin.Logger.LogInfo($"Auto-start: picked map entry {i} '{GeneratedMapMenu.Label}'."); return; }
            }
            Plugin.Logger.LogWarning("Auto-start: no 'Generated terrain' entry found in the map list.");
        }

        /// <summary>Debug: camera, terrain and volume state next to each screenshot.</summary>
        private static void RenderState()
        {
            var sb = new System.Text.StringBuilder("Render state:");
            foreach (var c in Camera.allCameras)
                sb.Append($"\n  camera '{c.name}' at {c.transform.position} near {c.nearClipPlane} far {c.farClipPlane} enabled {c.enabled} mask {c.cullingMask:X}");
            foreach (var t in Terrain.activeTerrains)
            {
                var p = t.transform.position;
                sb.Append($"\n  terrain at ({p.x:0},{p.z:0}) enabled {t.enabled} drawHeightmap {t.drawHeightmap} active {t.gameObject.activeInHierarchy}");
                break;
            }
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Behaviour>()))
            {
                var b = o.TryCast<Behaviour>();
                if (b == null) continue;
                string n = b.GetIl2CppType().Name;
                if (n.Contains("Water") || n.Contains("Volume") || n.Contains("Environment") || n.Contains("Sky") || n.Contains("Fog") || n.Contains("Underwater"))
                    sb.Append($"\n  {b.GetIl2CppType().FullName} '{b.name}' enabled {b.enabled} at {b.transform.position}");
            }
            Plugin.Logger.LogInfo(sb.ToString());
        }

        private GameObject roadCam;
        private void RenderRoad(string path)
        {
            var cam = roadCam.GetComponent<Camera>();
            var rt = new RenderTexture(1600, 900, 24);
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;
            System.IO.File.WriteAllBytes(path, ImageConversion.EncodeToPNG(tex));
            UnityEngine.Object.Destroy(tex);
            rt.Release();
        }

        /// <summary>Debug ("houseshots" in Generated map skip): a camera on the destructible house nearest the player, and
        /// scripted collapses. 0: intact; 1: a quadrant hit by a big blast (thrown chunks), mid-fall; 2: settled, dust;
        /// 3: a second quadrant dropped with no blast (chunks fall where they stood).</summary>
        private bool HouseCamera(int mode)
        {
            var c = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
            var h = HouseDamage.NearestHouse(c);
            if (h == null) { Plugin.Logger.LogInfo("Auto-start: no destructible house"); return false; }
            var centre = h.Centre;
            var eye = centre + new Vector3(-26f, 9f, -26f);
            foreach (var t in Terrain.activeTerrains) { var tp = t.transform.position; var sz = t.terrainData.size; if (eye.x >= tp.x && eye.x <= tp.x + sz.x && eye.z >= tp.z && eye.z <= tp.z + sz.z) eye.y = Math.Max(eye.y, t.SampleHeight(eye) + tp.y + 6f); }
            if (mode == 1) HouseDamage.TestCollapse(h, eye, 0, 12f);
            if (mode == 3) HouseDamage.TestCollapse(h, eye, 1, 0f);
            roadCam = new GameObject("BattleOverhaul house camera");
            var cam = roadCam.AddComponent<Camera>();
            if (Camera.main != null) cam.CopyFrom(Camera.main);
            cam.enabled = true; cam.depth = 100f; cam.fieldOfView = 55f; cam.farClipPlane = 5000f; // enabled, so the effects system counts it: a culled VFX stops simulating
            roadCam.transform.position = eye;
            roadCam.transform.rotation = Quaternion.LookRotation(centre + Vector3.up * 3f - eye);
            try { RoadDecals.CameraDecalLayers(cam); } catch { }
            Plugin.Logger.LogInfo($"Auto-start: house camera {mode} on {h.Name} at {centre}");
            return true;
        }

        /// <summary>Debug ("farmshots" in Generated map skip): a temporary camera on the farmland nearest the player instead of
        /// the road. 0: low, along the furrows; 1: low, across the strips; 2: 45 m up, oblique; 3: 160 m up, steep.</summary>
        private bool FarmCamera(int mode)
        {
            var gen = Farmland.Gen;
            if (gen == null || Regions.Current == null) return false;
            var c = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
            float Ground(float x, float z) { foreach (var t in Terrain.activeTerrains) { var tp = t.transform.position; var sz = t.terrainData.size; if (x >= tp.x && x <= tp.x + sz.x && z >= tp.z && z <= tp.z + sz.z) return t.SampleHeight(new Vector3(x, 0f, z)) + tp.y; } return float.NaN; }
            Vector3 best = Vector3.zero; float bd = float.MaxValue;
            for (float dz = -1500f; dz <= 1500f; dz += 25f)
                for (float dx = -1500f; dx <= 1500f; dx += 25f)
                {
                    float x = c.x + dx, z = c.z + dz, d = dx * dx + dz * dz;
                    if (d >= bd) continue;
                    var mb = Regions.At(x, z);
                    if (mb.Farm < 0.8f || Farmland.At(gen, x, z, mb, out float inside, out _) == Farmland.Kind.None || inside < 15f) continue;
                    float y = Ground(x, z);
                    if (float.IsNaN(y)) continue;
                    best = new Vector3(x, y, z); bd = d;
                }
            if (bd == float.MaxValue) { Plugin.Logger.LogInfo("Auto-start: no farmland near the player"); return false; }
            Vector3 eye, look;
            switch (mode)
            {
                case 0: eye = best + new Vector3(-30f, 2.5f, 0f); look = best + new Vector3(40f, 0f, 0f); break;
                case 1: eye = best + new Vector3(0f, 3f, -20f); look = best + new Vector3(0f, 0f, 90f); break;
                case 2: eye = best + new Vector3(-60f, 45f, -60f); look = best; break;
                default: eye = best + new Vector3(-40f, 160f, -40f); look = best + new Vector3(20f, 0f, 20f); break;
            }
            float ey = Ground(eye.x, eye.z); if (!float.IsNaN(ey)) eye.y = Math.Max(eye.y, ey + (mode < 2 ? 2.5f : 30f));
            float ly = Ground(look.x, look.z); if (!float.IsNaN(ly)) look.y = ly;
            roadCam = new GameObject("BattleOverhaul farm camera");
            var cam = roadCam.AddComponent<Camera>();
            if (Camera.main != null) cam.CopyFrom(Camera.main);
            cam.enabled = false; cam.depth = 100f; cam.fieldOfView = 60f; cam.farClipPlane = 5000f;
            roadCam.transform.position = eye;
            roadCam.transform.rotation = Quaternion.LookRotation(look - eye);
            try { RoadDecals.CameraDecalLayers(cam); } catch { }
            Plugin.Logger.LogInfo($"Auto-start: farm camera {mode} at {eye}, parcel {best}");
            return true;
        }

        /// <summary>Debug: a temporary camera over the longest road, looking along it, for the third screenshot.</summary>

        /// <summary>Debug, after the house shots: 0 = along the longest road from 30 m up and back (ditches, verges,
        /// forest edges); 1 = the first guardrail run from beside the road.</summary>
        private void ExtraCamera(int mode)
        {
            var cam = Camera.main;
            if (cam == null) return;
            if (mode == 0) { if (Roads.Current != null && Roads.Current.Lines.Count > 0) RoadCamera(0); return; }
            if (mode >= 5) { PoleCamera(mode - 5); return; }
            if (mode >= 2) { var wy = Ways.Current; WayCamera(wy == null ? null : mode == 2 ? wy.Streams : mode == 3 ? wy.Creeks : wy.Paths, mode == 2 ? "stream" : mode == 3 ? "creek" : "path"); return; }
            if (RoadProps.FirstRail == null) { Plugin.Logger.LogInfo("Auto-start: no guardrail to look at"); RoadCamera(1); return; }
            var p = RoadProps.FirstRail.Value; var d = RoadProps.FirstRailDir;
            var eye = p - d * 14f + Vector3.Cross(Vector3.up, d) * -3f + Vector3.up * 2.5f;
            foreach (var t in Terrain.activeTerrains) { var tp = t.transform.position; var sz = t.terrainData.size; if (eye.x >= tp.x && eye.x <= tp.x + sz.x && eye.z >= tp.z && eye.z <= tp.z + sz.z) eye.y = Math.Max(eye.y, t.SampleHeight(eye) + tp.y + 1.8f); }
            roadCam = new GameObject("BattleOverhaul guardrail camera");
            var rc = roadCam.AddComponent<Camera>();
            rc.CopyFrom(cam);
            rc.enabled = false; rc.depth = 100f; rc.fieldOfView = 55f; rc.farClipPlane = 5000f;
            roadCam.transform.position = eye;
            roadCam.transform.rotation = Quaternion.LookRotation(p + d * 4f - eye);
            try { RoadDecals.CameraDecalLayers(rc); } catch { }
            Plugin.Logger.LogInfo($"Auto-start: guardrail camera at {p}");
        }
        /// <summary>Debug, house run shots 11-14: 0 = a wired pole from beside the road; 1 = the same view after it is
        /// broken (3 s of falling); 2 = 3 s later (wires settled); 3 = the nearest haystack.</summary>
        private PoleLines.Pole testPole; private Vector3 poleEye, poleAt;
        private void PoleCamera(int step)
        {
            var cam = Camera.main;
            if (cam == null) return;
            float H(Vector3 p) { foreach (var t in Terrain.activeTerrains) { var tp = t.transform.position; var sz = t.terrainData.size; if (p.x >= tp.x && p.x <= tp.x + sz.x && p.z >= tp.z && p.z <= tp.z + sz.z) return t.SampleHeight(p) + tp.y; } return p.y; }
            if (step == 0)
            {
                testPole = PoleLines.PickTest(cam.transform.position);
                if (testPole == null) { Plugin.Logger.LogInfo("Auto-start: no wired pole to break"); return; }
                var t = testPole.T; var across = t.forward; across.y = 0f; across.Normalize(); // poles face along the road: wires run along forward
                var side = Vector3.Cross(Vector3.up, across);
                poleEye = t.position + side * 16f - across * 6f; poleEye.y = H(poleEye) + 3f;
                poleAt = t.position + Vector3.up * 4f;
            }
            if (step <= 2 && testPole == null) return;
            if (step == 3)
            {
                var hay = Structures.Placed.FindAll(x => x.role == "haystack");
                if (hay.Count == 0) { Plugin.Logger.LogInfo("Auto-start: no haystack to look at"); return; }
                var me = cam.transform.position; var h = hay[0];
                foreach (var q in hay) if ((new Vector2(q.x - me.x, q.z - me.z)).sqrMagnitude < (new Vector2(h.x - me.x, h.z - me.z)).sqrMagnitude) h = q;
                poleAt = new Vector3(h.x, 0f, h.z); poleAt.y = H(poleAt) + 1.6f;
                poleEye = poleAt + new Vector3(9f, 0f, 6f); poleEye.y = H(poleEye) + 2.2f;
            }
            roadCam = new GameObject("BattleOverhaul pole camera");
            var rc = roadCam.AddComponent<Camera>();
            rc.CopyFrom(cam);
            rc.enabled = false; rc.depth = 100f; rc.fieldOfView = 60f; rc.farClipPlane = 5000f;
            roadCam.transform.position = poleEye;
            roadCam.transform.rotation = Quaternion.LookRotation(poleAt - poleEye);
            try { RoadDecals.CameraDecalLayers(rc); } catch { }
            if (step == 1) { var away = testPole.T.position - poleEye; away.y = 0f; PoleLines.Break(testPole, away.normalized); }
            Plugin.Logger.LogInfo($"Auto-start: pole camera step {step} at {poleAt}");
        }

        /// <summary>Debug ("kitshots" in Generated map skip), shots 2-10: the nearest depot from above and at its gate, its
        /// watchtower, the nearest farmstead from above and in its yard, the nearest trench line from above and from its lip,
        /// the nearest village sign, and a stretch of the depot's chain link.</summary>
        private bool KitCamera(int mode)
        {
            var cam = Camera.main;
            if (cam == null) return false;
            float H(Vector3 p) { foreach (var t in Terrain.activeTerrains) { var tp = t.transform.position; var sz = t.terrainData.size; if (p.x >= tp.x && p.x <= tp.x + sz.x && p.z >= tp.z && p.z <= tp.z + sz.z) return t.SampleHeight(p) + tp.y; } return p.y; }
            var me = cam.transform.position;
            Vector3? Site(string what)
            {
                Vector3? best = null; float bd = float.MaxValue;
                foreach (var (c, w) in Structures.Sites) { if (w != what) continue; float d = (new Vector2(c.x - me.x, c.y - me.z)).sqrMagnitude; if (d < bd) { bd = d; best = new Vector3(c.x, 0f, c.y); } }
                if (best is Vector3 b) b.y = H(b);
                return best is Vector3 v ? new Vector3(v.x, H(v), v.z) : (Vector3?)null;
            }
            Vector3? Role(string role)
            {
                Vector3? best = null; float bd = float.MaxValue;
                foreach (var (x, z, r) in Structures.Placed) { if (r != role) continue; float d = (new Vector2(x - me.x, z - me.z)).sqrMagnitude; if (d < bd) { bd = d; best = new Vector3(x, 0f, z); } }
                return best is Vector3 v ? new Vector3(v.x, H(v), v.z) : (Vector3?)null;
            }
            Vector3? at; Vector3 eyeOff, lookOff = Vector3.zero; float lift;
            switch (mode)
            {
                case 0: at = Site("depot"); eyeOff = new Vector3(-70f, 55f, -70f); lift = 30f; break;
                case 1: at = Site("depot"); eyeOff = new Vector3(-25f, 3f, -45f); lookOff = new Vector3(0f, 3f, 0f); lift = 2f; break;
                case 2: at = Role("tower"); eyeOff = new Vector3(-12f, 4f, -14f); lookOff = new Vector3(0f, 7f, 0f); lift = 2f; break;
                case 3: at = Site("farm"); eyeOff = new Vector3(-40f, 30f, -40f); lift = 20f; break;
                case 4: at = Site("farm"); eyeOff = new Vector3(-6f, 2.2f, -6f); lookOff = new Vector3(4f, 3f, 6f); lift = 1.8f; break;
                case 5: at = Site("trench"); eyeOff = new Vector3(-22f, 16f, -22f); lift = 10f; break;
                case 6: at = Site("trench"); eyeOff = new Vector3(-3f, 1.7f, -3f); lookOff = new Vector3(4f, -1f, 4f); lift = 1.6f; break;
                case 7: at = Role("sign"); eyeOff = new Vector3(-6f, 1.8f, -6f); lookOff = new Vector3(0f, 2f, 0f); lift = 1.6f; break;
                default: at = Role("fence") is Vector3 f && Site("depot") is Vector3 dp ? (Vector3?)(dp + (f - dp) * 0f) : null; eyeOff = new Vector3(-48f, 2.5f, -10f); lookOff = new Vector3(0f, 1.5f, 0f); lift = 2f; break;
            }
            if (at == null) { Plugin.Logger.LogInfo($"Auto-start: kit camera {mode}: nothing to look at"); return false; }
            var look = at.Value + lookOff;
            var eye = at.Value + eyeOff; eye.y = Math.Max(eye.y, H(eye) + lift);
            roadCam = new GameObject("BattleOverhaul kit camera");
            var rc = roadCam.AddComponent<Camera>();
            rc.CopyFrom(cam);
            rc.enabled = false; rc.depth = 100f; rc.fieldOfView = 60f; rc.farClipPlane = 5000f;
            roadCam.transform.position = eye;
            roadCam.transform.rotation = Quaternion.LookRotation(look - eye);
            try { RoadDecals.CameraDecalLayers(rc); } catch { }
            Plugin.Logger.LogInfo($"Auto-start: kit camera {mode} at {look}");
            return true;
        }

        /// <summary>Debug: a camera beside the longest stream, creek or path, 60 % along it, looking down its course.</summary>
        private void WayCamera(Roads net, string what)
        {
            var cam = Camera.main;
            if (cam == null) return;
            if (net == null || net.Lines.Count == 0) { Plugin.Logger.LogInfo($"Auto-start: no {what} to look at"); return; }
            int best = 0;
            for (int i = 1; i < net.Lines.Count; i++) if (net.Lines[i].Length > net.Lines[best].Length) best = i;
            var line = net.Lines[best];
            int k = (int)(line.Length * (what == "path" ? 0.15f : 0.6f)), k2 = Math.Min(line.Length - 1, k + 6), k0 = Math.Max(0, k - 4);
            var d2 = (line[k2] - line[k0]).normalized;
            var side = new Vector2(-d2.y, d2.x);
            float H(Vector2 p) { foreach (var t in Terrain.activeTerrains) { var tp = t.transform.position; var sz = t.terrainData.size; if (p.x >= tp.x && p.x <= tp.x + sz.x && p.y >= tp.z && p.y <= tp.z + sz.z) return t.SampleHeight(new Vector3(p.x, 0f, p.y)) + tp.y; } return 0f; }
            var e2 = line[k0] + side * 4f;
            var eye = new Vector3(e2.x, H(e2) + 3.2f, e2.y);
            var at = new Vector3(line[k2].x, H(line[k2]) + 0.3f, line[k2].y);
            roadCam = new GameObject("BattleOverhaul " + what + " camera");
            var rc = roadCam.AddComponent<Camera>();
            rc.CopyFrom(cam);
            rc.enabled = false; rc.depth = 100f; rc.fieldOfView = 60f; rc.farClipPlane = 5000f;
            roadCam.transform.position = eye;
            roadCam.transform.rotation = Quaternion.LookRotation(at - eye);
            try { RoadDecals.CameraDecalLayers(rc); } catch { }
            if (what == "stream")
                try
                {
                    // Debug: the player's tank dropped into the stream ahead, rolling downstream, and a 100 mm shell's splash
                    // just before the shot (taken 3 s after this).
                    int kt = Math.Min(line.Length - 1, k + 3);
                    var dt = (line[Math.Min(line.Length - 1, kt + 1)] - line[kt - 1]).normalized;
                    var rb = Surfaces.NearestHeavy(cam.transform.position);
                    if (rb != null)
                    {
                        var tp = new Vector3(line[kt].x, H(line[kt]) + 1.2f, line[kt].y);
                        rb.position = tp; rb.rotation = Quaternion.LookRotation(new Vector3(dt.x, 0f, dt.y));
                        rb.velocity = new Vector3(dt.x, 0f, dt.y) * 5f; rb.angularVelocity = Vector3.zero;
                        Plugin.Logger.LogInfo($"Auto-start: {rb.name} put in the stream at {tp}");
                    }
                    var sp = line[Math.Min(line.Length - 1, k + 1)] + side * -1.2f;
                    Surfaces.DebugSplash(new Vector3(sp.x, H(sp), sp.y), 2.55f, 100f);
                }
                catch (Exception e) { Plugin.Logger.LogWarning("Auto-start: stream debug: " + e.Message); }
            Plugin.Logger.LogInfo($"Auto-start: {what} camera at {eye}, line {best} of {net.Lines.Count}");
        }

        private void RoadCamera(int mode)
        {
            var r = Roads.Current;
            int best = 0;
            for (int i = 1; i < r.Lines.Count; i++) if (r.Lines[i].Length > r.Lines[best].Length) best = i;
            var line = r.Lines[best];
            var lv = r.Levels[best];
            int k = line.Length / 2, k2 = Math.Min(line.Length - 1, k + 20);
            float back = 30f, up = 9f;
            bool junction = mode == 1;
            if (mode >= 2) { k2 = Math.Min(line.Length - 1, k + 3); back = mode == 2 ? 5f : 2.5f; up = mode == 2 ? 2.2f : 0.9f; }
            if (junction)
                // A road whose last point lies on another road: look along it at the junction from 30 m back.
                for (int i = 0; i < r.Lines.Count; i++)
                {
                    var l = r.Lines[i];
                    if (l.Length < 12) continue;
                    var e = l[^1];
                    bool meets = false;
                    for (int j = 0; j < r.Lines.Count && !meets; j++)
                        if (j != i) foreach (var p in r.Lines[j]) if ((p - e).sqrMagnitude < 9f) { meets = true; break; }
                    if (!meets) continue;
                    line = l; lv = r.Levels[i]; k = l.Length - 9; k2 = l.Length - 1; back = 12f; up = 14f;
                    break;
                }
            var at = new Vector3(line[k].x, r.BaseY + lv[k], line[k].y);
            var ahead = new Vector3(line[k2].x, r.BaseY + lv[k2], line[k2].y);
            var dir = (ahead - at); dir.y = 0f; dir.Normalize();
            roadCam = new GameObject("BattleOverhaul road camera");
            var cam = roadCam.AddComponent<Camera>();
            if (Camera.main != null) cam.CopyFrom(Camera.main);
            cam.enabled = false;
            cam.depth = 100f;
            cam.fieldOfView = 60f;
            cam.farClipPlane = 5000f;
            roadCam.transform.position = at - dir * back + Vector3.up * up;
            roadCam.transform.rotation = Quaternion.LookRotation(ahead - roadCam.transform.position);
            try { RoadDecals.CameraDecalLayers(cam); } catch { }
            Plugin.Logger.LogInfo($"Auto-start: road camera at {roadCam.transform.position}");
        }

        // Debug ("grasspair" in Generated map skip): after the second battle shot, two fixed views near the player
        // (oblique and straight down), each rendered with the grass on and then off, to compare grass with ground.
        private float pairAt = -1f;
        private System.Collections.Generic.List<Behaviour> pairOff;
        private Camera[] pairCams; private float pairDist;
        private int pairPhase;
        private System.Collections.Generic.List<Behaviour> pairHidden = new();
        private void PairStep()
        {
            if (pairAt < 0f || Time.realtimeSinceStartup < pairAt) return;
            string Dir(string n) => System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, $"BattleOverhaul-pair-{n}.png");
            try
            {
                if (pairOff == null)
                {
                    var c = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
                    float Ground(float x, float z) { foreach (var t in Terrain.activeTerrains) { var tp = t.transform.position; var sz = t.terrainData.size; if (x >= tp.x && x <= tp.x + sz.x && z >= tp.z && z <= tp.z + sz.z) return t.SampleHeight(new Vector3(x, 0f, z)) + tp.y; } return 0f; }
                    var fwd = Camera.main != null ? Camera.main.transform.forward : Vector3.forward; fwd.y = 0f; if (fwd.sqrMagnitude < 1e-3f) fwd = Vector3.forward; fwd.Normalize();
                    var baseP = new Vector3(c.x, Ground(c.x, c.z), c.z);
                    pairCams = new Camera[2];
                    for (int i = 0; i < 2; i++)
                    {
                        var go = new GameObject("BattleOverhaul pair camera " + i);
                        var cam = go.AddComponent<Camera>();
                        if (Camera.main != null) cam.CopyFrom(Camera.main);
                        cam.enabled = false; cam.fieldOfView = 60f; cam.farClipPlane = 5000f;
                        if (i == 0) { go.transform.position = baseP + Vector3.up * 3f; var look = baseP + fwd * 40f; look.y = Ground(look.x, look.z); go.transform.rotation = Quaternion.LookRotation(look - go.transform.position); }
                        else { var p = baseP + fwd * 15f; p.y = Ground(p.x, p.z) + 10f; go.transform.position = p; go.transform.rotation = Quaternion.LookRotation(Vector3.down, fwd); }
                        pairCams[i] = cam;
                    }
                    pairOff = new System.Collections.Generic.List<Behaviour>(); pairPhase = 0;
                }
                if (pairPhase == 0) { GrassTint.GroundLight(false); RenderTo(pairCams[0], Dir("oblique-on")); RenderTo(pairCams[1], Dir("down-on")); GrassTint.GroundLight(true); pairPhase = 1; pairAt = Time.realtimeSinceStartup + 1f; return; }
                if (pairPhase == 1)
                {
                    RenderTo(pairCams[0], Dir("oblique-lit")); RenderTo(pairCams[1], Dir("down-lit")); GrassTint.GroundLight(Plugin.GrassGroundLight.Value);
                    pairHidden.Clear();
                    foreach (var r in UnityEngine.Object.FindObjectsByType<BRGInstancedRenderer.TerrainBRGRegisterer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) if (r != null && r.enabled) { r.enabled = false; pairHidden.Add(r); }
                    pairPhase = 2; pairAt = Time.realtimeSinceStartup + 2f; return;
                }
                RenderTo(pairCams[0], Dir("oblique-off")); RenderTo(pairCams[1], Dir("down-off"));
                Plugin.Logger.LogInfo($"Auto-start: grass pair screenshots: on, ground-lit, off ({GrassTint.GrassMats.Count} materials, {pairHidden.Count} renderers hidden)");
            }
            catch (Exception e) { Plugin.Logger.LogWarning("Grass pair: " + e.Message); }
            foreach (var b in pairHidden) if (b != null) b.enabled = true;
            pairHidden.Clear();
            if (pairCams != null) foreach (var cam in pairCams) if (cam != null) UnityEngine.Object.Destroy(cam.gameObject);
            pairAt = -1f;
        }

        internal static void RenderTo(Camera cam, string path)
        {
            var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;
            System.IO.File.WriteAllBytes(path, ImageConversion.EncodeToPNG(tex));
            UnityEngine.Object.Destroy(tex);
            rt.Release();
        }

        private void ShotStep()
        {
            if (shotAt < 0f || Time.realtimeSinceStartup < shotAt) return;
            string path = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, $"BattleOverhaul-shot{shots}.png");
            try { RenderState(); } catch (Exception e) { Plugin.Logger.LogWarning($"Render state: {e.Message}"); }
            try { GeneratedMap.GroundProbe("screenshot"); } catch { }
            if (shots == 0) try { GrassDistance.Probe(); } catch (Exception e) { Plugin.Logger.LogWarning("Grass probe: " + e.Message); }
            if (shots == 0) try { foreach (var tt in Terrain.activeTerrains) { var mm = tt.materialTemplate; var msx = tt.GetComponent<JBooth.MicroSplat.MicroSplatTerrain>(); var mi = msx != null ? msx.matInstance : null; string U(Material q) => q == null ? "-" : $"{q.name}#{q.GetInstanceID()} uv {(q.HasProperty("_UVScale") ? q.GetVector("_UVScale").ToString("0.###") : "-")} tri {(q.HasProperty("_TriplanarUVScale") ? q.GetVector("_TriplanarUVScale").ToString("0.###") : "-")} diff {q.GetTexture("_Diffuse")?.name} props {(q.HasProperty("_PerTexProps") ? q.GetTexture("_PerTexProps")?.name : "-")} kw {string.Join(" ", q.shaderKeywords)}"; Plugin.Logger.LogInfo($"UV probe {tt.name} @{tt.transform.position}: template {U(mm)} instance {U(mi)}"); } } catch (Exception e) { Plugin.Logger.LogWarning("UV probe: " + e.Message); }
            if (shots == 0) try { GeneratedMap.TerrainCensus(); } catch (Exception e) { Plugin.Logger.LogWarning($"Census: {e.Message}"); }
            try { if (roadCam != null) RenderRoad(path); else Capture(path); Plugin.Logger.LogInfo($"Auto-start: screenshot {path}"); }
            catch (Exception e) { Plugin.Logger.LogWarning($"Auto-start: screenshot failed: {e.Message}"); shotAt = -1f; return; }
            shots++;
            if (shots == 1 && (Plugin.GenSkip.Value ?? "").Contains("grassslide")) { Plugin.Logger.LogInfo("Grass slide: before " + GrassDistance.Census()); GrassDistance.Slide(Plugin.GrassDistance.Value + 500f); }
            if (shots == 1 && (Plugin.GenSkip.Value ?? "").Contains("grasssweep")) GrassDistance.StartSweep();
            if (shots == 2 && (Plugin.GenSkip.Value ?? "").Contains("grassslide")) Plugin.Logger.LogInfo("Grass slide: after " + GrassDistance.Census());
            if (roadCam != null) { UnityEngine.Object.Destroy(roadCam); roadCam = null; }
            if (shots == 2 && (Plugin.GenSkip.Value ?? "").Contains("grasspair")) { pairAt = Time.realtimeSinceStartup + 1f; shotAt = -1f; return; }
            bool houseRun = (Plugin.GenSkip.Value ?? "").Contains("houseshots");
            bool kitRun = (Plugin.GenSkip.Value ?? "").Contains("kitshots");
            shotAt = shots < (houseRun ? 15 : kitRun ? 11 : 6) ? Time.realtimeSinceStartup + (shots >= 2 ? 3f : 15f) : -1f;
            if (kitRun && shots >= 2 && shotAt > 0f) { KitCamera(shots - 2); return; }
            if (houseRun && shots >= 6 && shotAt > 0f) { ExtraCamera(shots - 6); return; }
            if (shots >= 2 && shotAt > 0f && (Plugin.GenSkip.Value ?? "").Contains("houseshots") && HouseCamera(shots - 2)) { shotAt = Time.realtimeSinceStartup + (shots == 3 ? 0.9f : shots == 5 ? 1.6f : 3f); }
            else if (shots >= 2 && shotAt > 0f && (Plugin.GenSkip.Value ?? "").Contains("farmshots") && FarmCamera(shots - 2)) { }
            else if (shots >= 2 && shotAt > 0f) { if (Roads.Current == null || Roads.Current.Lines.Count == 0) shotAt = -1f; else RoadCamera(shots == 2 ? 0 : shots == 3 ? 1 : shots == 4 ? 2 : 3); }
        }

        private void Update()
        {
            if (phase == Phase.Done) { RestoreStep(); ShotStep(); PairStep(); return; }
            float now = Time.realtimeSinceStartup;
            if (menuShotAt > 0f && now >= menuShotAt) { menuShotAt = -1f; try { Capture(System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "BattleOverhaul-shot-menu.png")); } catch { } }
            if (startedAt < 0f) startedAt = now;
            if (now - startedAt > 300f) { Finish("gave up after 5 minutes"); return; }
            if (now < nextLook) return;
            nextLook = now + 0.5f;

            try
            {
                if (phase == Phase.WaitMenu) MenuStep(now);
                else if (phase == Phase.WaitSetup) SetupStep(now);
            }
            catch (Exception e) { Finish($"failed: {e}"); }
        }

        private void MenuStep(float now)
        {
            var menus = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<MainMenu>());
            if (menus == null || menus.Length == 0) { seenAt = -1f; return; }
            var menu = menus[0].TryCast<MainMenu>();
            if (menu == null || menu.screens == null) return;
            if (seenAt < 0f) { seenAt = now; Plugin.Logger.LogInfo("Auto-start: main menu found, waiting for it to settle."); return; }
            if (now - seenAt < Plugin.AutoStartDelay.Value) return;

            MainMenuCustomBattle target = null;
            foreach (var s in menu.screens)
            {
                var cb = s == null ? null : s.TryCast<MainMenuCustomBattle>();
                if (cb != null) { target = cb; break; }
            }
            if (target == null) { Finish("no Custom Battle screen in the main menu"); return; }

            Plugin.Logger.LogInfo("Auto-start: opening Custom Battle.");
            menu.SetActiveMenu(target);
            phase = Phase.WaitSetup;
            seenAt = -1f;
        }

        private int fillStage, fillTries;

        private void SetupStep(float now)
        {
            var found = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<CustomBattleCreation>());
            if (found == null || found.Length == 0) return;
            var setup = found[0].TryCast<CustomBattleCreation>();
            if (setup == null || setup.confirmButton == null) return;
            if (seenAt < 0f) { seenAt = now; Plugin.Logger.LogInfo("Auto-start: setup screen found, waiting for the saved setup to load."); return; }
            if (now - seenAt < Plugin.AutoStartDelay.Value) return;

            if (!mapSet && !string.IsNullOrWhiteSpace(Plugin.AutoStartMap.Value))
            {
                mapSet = true;
                try
                {
                    savePath = setup.AutoSavePath;
                    if (!string.IsNullOrEmpty(savePath) && System.IO.File.Exists(savePath)) savedSetup = System.IO.File.ReadAllText(savePath);
                }
                catch { }
                string json = setup.SaveConfigToJSON();
                bool generated = string.Equals(Plugin.AutoStartMap.Value.Trim(), GeneratedMapMenu.Label, StringComparison.OrdinalIgnoreCase);
                string map = (generated ? Plugin.TemplateScene : Plugin.AutoStartMap.Value).Trim().Replace("\"", "\\\"");
                string changed = System.Text.RegularExpressions.Regex.Replace(json, "\"MapName\"\\s*:\\s*\"(?:[^\"\\\\]|\\\\.)*\"", "\"MapName\": \"" + map + "\"");
                setup.LoadConfig(changed);
                if (generated) PickGeneratedEntry();
                Plugin.Logger.LogInfo($"Auto-start: map set to '{Plugin.AutoStartMap.Value}' (saved setup restored after the battle starts).");
                seenAt = now;
                return;
            }
            string err = "";
            try { if (setup.errorMessageDisplay != null && setup.errorMessageDisplay.gameObject.activeInHierarchy) err = setup.errorMessageDisplay.text; } catch { }
            if (!string.IsNullOrWhiteSpace(err)) Plugin.Logger.LogWarning($"Auto-start: setup shows an error: {err}");
            if (fillStage == 0 && err.IndexOf("no units", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                fillStage = 1; // built-in designs are always there: show them, then fill on a later step
                try
                {
                    var lo = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UnitSelectionLoader>());
                    var loader = lo != null && lo.Length > 0 ? lo[0].TryCast<UnitSelectionLoader>() : null;
                    if (loader != null) loader.SetFaction(UnitSelectionLoader.BuiltInFactionOption);
                }
                catch (Exception e) { Plugin.Logger.LogWarning("Auto-start: built-in faction: " + e.Message); }
                seenAt = now;
                return;
            }
            if (fillStage == 1)
            {
                fillStage = 2;
                bool retry = false;
                try
                {
                    var us = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UnitSelection>());
                    var sel = us != null && us.Length > 0 ? us[0].TryCast<UnitSelection>() : null;
                    var ro = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Roster>());
                    var roster = ro != null && ro.Length > 0 ? ro[0].TryCast<Roster>() : null;
                    var units = new List<UnitDefinition>();
                    if (sel?.available != null)
                    {
                        var all = new List<UnitDefinition>();
                        var list = sel.available.TryCast<Il2CppSystem.Collections.Generic.List<UnitDefinition>>();
                        if (list != null) { for (int i = 0; i < list.Count; i++) if (list[i] != null) all.Add(list[i]); } // by index: its enumerator throws
                        else
                        {
                            var en = sel.available.GetEnumerator();
                            var it = en.Cast<Il2CppSystem.Collections.IEnumerator>();
                            while (it.MoveNext()) if (en.Current != null) all.Add(en.Current);
                        }
                        foreach (var u0 in all) { bool ok = false; try { ok = u0.Valid; } catch { } if (ok) units.Add(u0); if (units.Count >= 8) break; }
                    }
                    int teams = roster != null ? roster.TeamCount : 0, added = 0;
                    var names = new List<string>();
                    for (int t = 0; t < teams && units.Count > 0; t++)
                    {
                        if (roster.GetUnitCount(t) > 0) continue;
                        var ctx = roster.context;
                        ctx.SetActiveTeam(t);
                        var u = units[t % units.Count];
                        roster.AddInstance(u, 1);
                        roster.Apply();
                        added++;
                        try { names.Add(u.Name); } catch { }
                    }
                    Plugin.Logger.LogInfo($"Auto-start: teams were empty; {added} of {teams} given one built-in design each ({units.Count} available: {string.Join(", ", names)}).");
                }
                catch (Exception e)
                {
                    // The built-in list may still be loading (its enumeration throws while it changes): try again on a later step.
                    if (++fillTries < 3) { retry = true; fillStage = 1; Plugin.Logger.LogInfo("Auto-start: unit list still loading, retrying (" + e.GetType().Name + " at " + (e.StackTrace ?? "").Split('\n')[0].Trim() + ")."); }
                    else Plugin.Logger.LogWarning("Auto-start: team fill failed: " + e);
                }
                if (retry) { seenAt = now - Plugin.AutoStartDelay.Value + 1f; return; }
                seenAt = now;
                return;
            }

            Plugin.Logger.LogInfo("Auto-start: pressing the confirm button.");
            setup.confirmButton.Click();
            if (savedSetup != null) restoreAt = now + 20f;
            if (Plugin.AutoShot.Value) { shotAt = now + 35f; shots = 0; }
            Finish("battle requested");
        }

        /// <summary>Puts the user's saved setup back after a map override (the game saves the setup on confirm).</summary>
        private void RestoreStep()
        {
            if (restoreAt < 0f || Time.realtimeSinceStartup < restoreAt) return;
            restoreAt = -1f;
            try { System.IO.File.WriteAllText(savePath, savedSetup); Plugin.Logger.LogInfo("Auto-start: saved custom battle setup restored."); }
            catch (Exception e) { Plugin.Logger.LogWarning($"Auto-start: could not restore the saved setup: {e.Message}"); }
        }

        private void Finish(string why)
        {
            phase = Phase.Done;
            Plugin.Logger.LogInfo($"Auto-start: {why}.");
        }
    }
}
