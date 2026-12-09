using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace StylizedFireKit
{
    /// <summary>
    /// Offscreen capture of the campfire showcase (no window needed: run the player with -batchmode).
    /// <c>Campfire.exe -batchmode -campfireCapture &lt;dir&gt; [-cfW 1920 -cfH 1080] [-cfStills] [-cfShots 1,3] [-cfTag name]</c>
    /// Every frame is rendered at 2× (a URP render request into a 2W×2H target, post included) and box-downsampled to W×H,
    /// at a fixed 30 fps (Time.captureFramerate), so the result is frame-perfect whatever the machine's speed. Each shot
    /// streams to its own MP4 (<c>&lt;tag&gt;_s01_push.mp4</c>, CRF 12 intermediates for the edit) through ffmpeg, plus
    /// three JPG stills per shot (15 %, 50 %, 85 %) for judging. <c>-cfStills</c> only renders the stills (fast look).
    /// The fire warms up for 4 s off the record first and keeps burning across the shots (no resets).
    /// </summary>
    [DefaultExecutionOrder(32000)]
    public class CampfireCapture2x : MonoBehaviour
    {
        const string Tag = "[StylizedFire] capture: ";
        const string DefaultFfmpeg = "ffmpeg";   // on PATH, or pass -cfFfmpeg <path>
        const int Fps = 30;

        /// Capture runs are silent from the first frame (user rule); a normal launch keeps its sound.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Mute()
        {
            var a = Environment.GetCommandLineArgs();
            if (Array.IndexOf(a, "-campfireCapture") >= 0 || Array.IndexOf(a, "-mute") >= 0) AudioListener.volume = 0f;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-campfireCapture") < 0) return;
            var go = new GameObject("CampfireCapture2x");
            DontDestroyOnLoad(go);
            go.AddComponent<CampfireCapture2x>();
        }

        /// A camera move: u 0..1 over the shot → position, look point, vertical fov.
        public struct Shot
        {
            public string name;
            public float seconds;
            public Func<float, (Vector3 pos, Vector3 look, float fov)> cam;
        }

        static float Ease(float u) => u * u * (3f - 2f * u);
        static Vector3 Orbit(float deg, float r, float y) => new(Mathf.Sin(deg * Mathf.Deg2Rad) * r, y, -Mathf.Cos(deg * Mathf.Deg2Rad) * r);

        /// The edit (~22 s): a slow push-in from the dark woods, a low orbit at log height, a close-up on the tongues and
        /// embers, then a slow rise back out to the wide pool of light (ends near where it began: loops gently).
        public static readonly Shot[] Shots =
        {
            new() { name = "push", seconds = 6.5f, cam = u => { float e = Ease(u); return (Vector3.Lerp(new Vector3(0.4f, 1.05f, -5.0f), new Vector3(0.15f, 1.0f, -3.4f), e), Vector3.Lerp(new Vector3(0f, 0.62f, 0f), new Vector3(0f, 0.8f, 0f), e), 32f); } },   // frame bottom on the lit ground, flame tips + sky clear the top
            new() { name = "orbit", seconds = 6.5f, cam = u => (Orbit(Mathf.Lerp(-48f, 32f, u), 2.9f, 0.5f), new Vector3(0f, 0.85f, 0f), 42f) },
            new() { name = "close", seconds = 5.5f, cam = u => { float e = Ease(u); return (Vector3.Lerp(new Vector3(1.19f, 0.45f, -2.44f), new Vector3(0.69f, 0.66f, -2.31f), e), Vector3.Lerp(new Vector3(0f, 0.7f, 0f), new Vector3(0f, 0.9f, 0f), e), 40f); } },
            new() { name = "wide", seconds = 5.5f, cam = u => { float e = Ease(u); return (Vector3.Lerp(Orbit(-20f, 3.4f, 1.1f), new Vector3(0.45f, 1.05f, -5.2f), e), new Vector3(0f, Mathf.Lerp(0.8f, 0.62f, e), 0f), Mathf.Lerp(38f, 32f, e)); } },   // ends near the push-in opening: the clip loops
        };

        string outDir, ffmpegPath, tag;
        int w = 1920, h = 1080;
        bool stillsOnly;
        HashSet<int> only;

        Camera cam;
        RenderTexture big, small;
        Texture2D tex;
        byte[] frame, header;
        Process ff;
        Stream ffIn;
        bool recording;
        string stillPath;
        Vector3 camPos, camLook;
        float camFov = 40f;
        int frames;

        void Awake()
        {
            Time.captureFramerate = Fps;
            var a = Environment.GetCommandLineArgs();
            outDir = Arg(a, "-campfireCapture", Path.Combine(Application.persistentDataPath, "campfire"));
            ffmpegPath = Arg(a, "-cfFfmpeg", DefaultFfmpeg);
            w = int.Parse(Arg(a, "-cfW", "1920"), CultureInfo.InvariantCulture) / 2 * 2;
            h = int.Parse(Arg(a, "-cfH", "1080"), CultureInfo.InvariantCulture) / 2 * 2;
            tag = Arg(a, "-cfTag", w + "x" + h);
            stillsOnly = Array.IndexOf(a, "-cfStills") >= 0;
            string o = Arg(a, "-cfShots", "");
            if (o.Length > 0) { only = new HashSet<int>(); foreach (var s in o.Split(',')) only.Add(int.Parse(s.Trim(), CultureInfo.InvariantCulture)); }
            Directory.CreateDirectory(outDir);
        }

        static string Arg(string[] a, string name, string def)
        {
            int i = Array.IndexOf(a, name);
            return i >= 0 && i + 1 < a.Length && !a[i + 1].StartsWith("-") ? a[i + 1] : def;
        }

        void Start() => StartCoroutine(Run());

        IEnumerator Run()
        {
            yield return null;
            cam = Camera.main;
            if (!cam) { Debug.LogError(Tag + "no main camera"); Quit(2); yield break; }
            cam.aspect = w / (float)h;
            big = new RenderTexture(new RenderTextureDescriptor(w * 2, h * 2, RenderTextureFormat.ARGB32, 24) { sRGB = true, msaaSamples = 1 }) { name = "CampfireBig", filterMode = FilterMode.Bilinear };
            small = new RenderTexture(new RenderTextureDescriptor(w, h, RenderTextureFormat.ARGB32, 0) { sRGB = true }) { name = "CampfireSmall" };
            big.Create(); small.Create();
            tex = new Texture2D(w, h, TextureFormat.RGB24, false, false);
            frame = new byte[w * h * 3];
            header = Bmp(w, h);
            Debug.Log(Tag + $"{w}x{h} (rendered {w * 2}x{h * 2}), {Fps} fps, out {outDir}, stills only {stillsOnly}");

            // warm-up off the record: the fire builds, the smoke column forms
            Set(Shots[0], 0f);
            for (int i = 0; i < 4 * Fps; i++) yield return null;

            for (int n = 0; n < Shots.Length; n++)
            {
                if (only != null && !only.Contains(n + 1)) continue;
                var s = Shots[n];
                int count = Mathf.RoundToInt(s.seconds * Fps);
                if (!stillsOnly && !Open($"{tag}_s{n + 1:00}_{s.name}.mp4")) { Quit(3); yield break; }
                int[] stillAt = { Mathf.RoundToInt(count * 0.15f), count / 2, Mathf.RoundToInt(count * 0.85f) };
                for (int i = 0; i < count; i++)
                {
                    Set(s, i / (float)(count - 1));
                    int k = Array.IndexOf(stillAt, i);
                    if (k >= 0) stillPath = Path.Combine(outDir, $"{tag}_s{n + 1:00}_{s.name}_{k}.jpg");
                    recording = !stillsOnly || k >= 0;
                    yield return null;
                }
                recording = false;
                Close();
            }
            Debug.Log(Tag + $"done: {frames} frames");
            Quit(0);
        }

        void Set(in Shot s, float u)
        {
            var c = s.cam(Mathf.Clamp01(u));
            camPos = c.pos; camLook = c.look; camFov = c.fov;
        }

        bool Open(string file)
        {
            if (!File.Exists(ffmpegPath)) { Debug.LogError(Tag + "ffmpeg not found: " + ffmpegPath); return false; }
            var psi = new ProcessStartInfo(ffmpegPath,
                $"-y -loglevel error -f image2pipe -c:v bmp -framerate {Fps} -i - -c:v libx264 -preset slow -crf 12 -pix_fmt yuv420p \"{Path.Combine(outDir, file)}\"")
            { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true };
            ff = Process.Start(psi);
            ffIn = ff.StandardInput.BaseStream;
            return true;
        }

        void Close()
        {
            if (ff == null) return;
            try { ffIn.Flush(); ffIn.Close(); ff.WaitForExit(180000); } catch (Exception ex) { Debug.LogWarning(Tag + ex.Message); }
            ff = null;
        }

        void LateUpdate()
        {
            AudioListener.volume = 0f;
            if (!cam) return;
            cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(camLook - camPos));
            cam.fieldOfView = camFov;
            if (!recording) return;
            var req = new RenderPipeline.StandardRequest { destination = big };
            if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
            else { var prev = cam.targetTexture; cam.targetTexture = big; cam.Render(); cam.targetTexture = prev; }
            Graphics.Blit(big, small);   // 2× → 1×: bilinear at the half-texel = a 2×2 box filter
            var was = RenderTexture.active;
            RenderTexture.active = small;
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            RenderTexture.active = was;
            if (stillPath != null) { tex.Apply(false); File.WriteAllBytes(stillPath, tex.EncodeToJPG(94)); stillPath = null; }
            if (ff == null) return;
            var src = tex.GetRawTextureData<byte>();
            for (int i = 0; i < frame.Length; i += 3) { frame[i] = src[i + 2]; frame[i + 1] = src[i + 1]; frame[i + 2] = src[i]; }
            try { ffIn.Write(header, 0, header.Length); ffIn.Write(frame, 0, frame.Length); frames++; }
            catch (Exception ex) { Debug.LogError(Tag + "ffmpeg pipe: " + ex.Message); recording = false; }
        }

        static byte[] Bmp(int w, int h)
        {
            var b = new byte[54];
            BitConverter.GetBytes(54 + w * h * 3).CopyTo(b, 2);
            b[0] = (byte)'B'; b[1] = (byte)'M';
            BitConverter.GetBytes(54).CopyTo(b, 10);
            BitConverter.GetBytes(40).CopyTo(b, 14);
            BitConverter.GetBytes(w).CopyTo(b, 18);
            BitConverter.GetBytes(h).CopyTo(b, 22);     // bottom-up rows, as ReadPixels gives them
            BitConverter.GetBytes((short)1).CopyTo(b, 26);
            BitConverter.GetBytes((short)24).CopyTo(b, 28);
            BitConverter.GetBytes(w * h * 3).CopyTo(b, 34);
            return b;
        }

        void Quit(int code)
        {
            Debug.Log(Tag + "quit " + code);
            Close();
            Application.Quit(code);
        }

        void OnDestroy() => Close();
    }
}
