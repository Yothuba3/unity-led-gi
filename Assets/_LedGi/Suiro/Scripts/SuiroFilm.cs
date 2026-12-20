using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

/// <summary>
/// Makes the film of the gallery: SuiroLedGi.exe -film D:/out.mp4 shows all the rooms one after the other, with the frame rate
/// in green and nothing else on the picture. Every room runs twice: in real time, to measure, then frame by frame, to write
/// the pictures; the numbers in the film are the measured ones. The images of the LEDs always move: the film has its own
/// order of the effects, and it fails without a film if the light of a room stands still. Needs ffmpeg in the PATH.
/// With -voxels as well the shadows are made without the ray tracing hardware, with -noshadows there are none of the people, with -nobake those of the building are
/// traced as well and nothing baked is used, with -fog the fog is on.
/// A report is written next to the film (.txt). Exit code 0: done, 1: failed.
/// </summary>
[DefaultExecutionOrder(-100)] // before SuiroShow
public sealed class SuiroFilm : MonoBehaviour
{
    private const float Seconds = 8f, Part = 4f, Block = 0.5f;
    private const int Rate = 60;
    private const float LeastChange = 0.1f; // of the light of a room within its part of the film, relative

    // What the LEDs show: never the artwork as it is, which does not move.
    private static readonly SuiroShow.Program[] Effects = { SuiroShow.Program.Color, SuiroShow.Program.Wave, SuiroShow.Program.Pulse };

    private readonly StringBuilder report = new StringBuilder();
    private SuiroShow show;
    private string path, text = "";
    private GUIStyle style;
    private float clock = -1f;
    private int first, errors, written;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        string[] a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, "-film");
        if (!Application.isEditor && i >= 0 && i + 1 < a.Length && FindFirstObjectByType<SuiroShow>() != null)
            new GameObject("Film").AddComponent<SuiroFilm>().path = Path.GetFullPath(a[i + 1]);
    }

    private void Update()
    {
        if (clock >= 0f && show != null)
            show.program = Effects[(first + (int)(clock / Part)) % Effects.Length];
    }

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        Application.logMessageReceived += (message, stack, type) =>
        {
            if (type != LogType.Exception && type != LogType.Error)
                return;
            if (errors++ < 5)
                report.AppendLine(type + ": " + message);
        };
        show = FindFirstObjectByType<SuiroShow>();
        show.keyboardShortcut = false;
        var stats = FindFirstObjectByType<SuiroStats>();
        yield return new WaitForSecondsRealtime(2f);
        stats.enabled = false;
        var shadows = FindFirstObjectByType<LedGiTracedShadows>();
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-voxels") >= 0)
            shadows.technique = LedGiTracedShadows.Rays.Voxels;
        FindFirstObjectByType<SuiroLedGi>().fog = Array.IndexOf(Environment.GetCommandLineArgs(), "-fog") >= 0;
        int people = (int)Number("-people", -1f);
        if (people >= 0)
            FindFirstObjectByType<SuiroWalkers>().perRoom = people;
        shadows.building = Array.IndexOf(Environment.GetCommandLineArgs(), "-nobake") >= 0;
        shadows.Shown = Array.IndexOf(Environment.GetCommandLineArgs(), "-noshadows") < 0;
        QualitySettings.vSyncCount = 0;
        report.AppendLine($"{SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsDeviceType}, {Screen.width} x {Screen.height}, shadows: {(!shadows.Shown ? "none" : shadows.UsesHardware ? "ray tracing hardware" : "voxels")}{(shadows.building ? ", building by rays, nothing baked" : "")}{(FindFirstObjectByType<SuiroLedGi>().fog ? ", fog" : "")}");

        string folder = path + ".frames";
        if (Directory.Exists(folder))
            Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        bool good = true;
        var walk = FindFirstObjectByType<Suiro.SuiroWalk>();
        // -rooms 3,4,8: only these rooms. -nofilm: measure only, write no pictures.
        int only = Array.IndexOf(Environment.GetCommandLineArgs(), "-rooms");
        string[] wanted = only >= 0 && only + 1 < Environment.GetCommandLineArgs().Length ? Environment.GetCommandLineArgs()[only + 1].Split(',') : null;
        bool pictures = Array.IndexOf(Environment.GetCommandLineArgs(), "-nofilm") < 0;
        for (int room = 0; room < walk.viewpoints.Length; room++)
        {
            if (wanted != null && Array.IndexOf(wanted, (room + 1).ToString()) < 0)
                continue;
            first = room;
            walk.WarpTo(room);
            var blocks = new List<float>();
            IEnumerator step = Measure(blocks);
            while (step.MoveNext())
                yield return step.Current;
            var light = new List<Vector3[]>();
            if (pictures)
            {
                step = Write(folder, room, blocks, light);
                while (step.MoveNext())
                    yield return step.Current;
            }
            float change = pictures ? Change(light) : 1f;
            good &= change >= LeastChange;
            float ms = blocks.Average() * 1000f;
            report.AppendLine($"room {room + 1}: {1000f / ms:0} FPS, {ms:0.00} ms; light of the LEDs changes by {change * 100f:0} %" + (change < LeastChange ? "  STANDS STILL" : ""));
        }
        good &= errors == 0;
        if (good && pictures)
            good = Encode(folder);
        else
            report.AppendLine("No film: " + (errors > 0 ? errors + " errors" : "the LEDs of a room stand still"));
        Directory.Delete(folder, true);
        File.WriteAllText(path + ".txt", report.ToString());
        Application.Quit(good ? 0 : 1);
    }

    private static float Number(string name, float otherwise)
    {
        string[] a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? float.Parse(a[i + 1], System.Globalization.CultureInfo.InvariantCulture) : otherwise;
    }

    // Everybody and everything back to the same start.
    private void Begin()
    {
        var people = FindFirstObjectByType<SuiroWalkers>();
        people.enabled = false;
        people.enabled = true;
        FindFirstObjectByType<LedGiTracedShadows>().ResetHistory();
        show.Clock = 0f;
        clock = 0f;
        show.program = Effects[first % Effects.Length];
        show.Apply(1f);
    }

    private IEnumerator Measure(List<float> blocks)
    {
        Begin();
        for (int i = 0; i < 60; i++)
            yield return null;
        Begin();
        yield return null;
        float began = Time.realtimeSinceStartup, last = began;
        int frames = 0;
        while (blocks.Count < (int)(Seconds / Block))
        {
            clock = Time.realtimeSinceStartup - began;
            yield return null;
            frames++;
            float now = Time.realtimeSinceStartup;
            if (now - last < Block)
                continue;
            blocks.Add((now - last) / frames);
            last = now;
            frames = 0;
        }
    }

    private IEnumerator Write(string folder, int room, List<float> blocks, List<Vector3[]> light)
    {
        Time.captureFramerate = Rate;
        Begin();
        for (int i = 0; i < 20; i++) // the history of the shadows fills
            yield return null;
        LedGiArea area = AreaAt(Camera.main.transform.position);
        var shot = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        int count = (int)(Seconds * Rate);
        for (int i = 0; i < count; i++)
        {
            clock = (float)i / Rate;
            float ms = blocks[Mathf.Min((int)(clock / Block), blocks.Count - 1)] * 1000f;
            text = $"{1000f / ms:0} FPS   {ms:0.0} ms";
            yield return new WaitForEndOfFrame();
            shot.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            File.WriteAllBytes($"{folder}/{written++:00000}.jpg", shot.EncodeToJPG(97));
            if (i % (Rate / 4) == 0)
                light.Add(Tiles(area));
            yield return null;
        }
        Destroy(shot);
        Time.captureFramerate = 0;
        text = "";
        clock = -1f;
    }

    private static LedGiArea AreaAt(Vector3 p)
    {
        LedGiArea best = null;
        float least = float.MaxValue;
        foreach (LedGiArea a in FindFirstObjectByType<SuiroLedGi>().areas)
        {
            float d = (a.volumeMin + a.volumeSize * 0.5f - p).sqrMagnitude;
            if (d < least && new Bounds(a.volumeMin + a.volumeSize * 0.5f, a.volumeSize).Contains(p))
            {
                least = d;
                best = a;
            }
        }
        return best;
    }

    // The colors the LEDs of a room give light with right now.
    private static Vector3[] Tiles(LedGiArea area)
    {
        if (area == null)
            return new Vector3[0];
        AsyncGPUReadbackRequest q = AsyncGPUReadback.Request(area.Tiles, 0, TextureFormat.RGBAFloat);
        q.WaitForCompletion();
        return q.hasError ? new Vector3[0] : q.GetData<Vector4>().ToArray().Select(c => (Vector3)c).ToArray();
    }

    // How much the light differs between two moments a second apart, on average over the part of the film.
    private static float Change(List<Vector3[]> light)
    {
        float change = 0f, all = 0f;
        for (int k = 4; k < light.Count; k++)
        {
            for (int i = 0; i < light[k].Length; i++)
            {
                change += (light[k][i] - light[k - 4][i]).magnitude;
                all += light[k][i].magnitude;
            }
        }
        return all > 0f ? change / all : 0f;
    }

    private bool Encode(string folder)
    {
        try
        {
            var start = new ProcessStartInfo("ffmpeg", $"-y -loglevel error -framerate {Rate} -i \"{folder}/%05d.jpg\" -c:v libx264 -preset slow -crf 18 -pix_fmt yuv420p \"{path}\"")
            {
                UseShellExecute = false, CreateNoWindow = true,
            };
            using (Process p = Process.Start(start))
            {
                p.WaitForExit();
                report.AppendLine("ffmpeg " + p.ExitCode);
                return p.ExitCode == 0;
            }
        }
        catch (Exception e)
        {
            report.AppendLine("ffmpeg: " + e.Message);
            return false;
        }
    }

    private void OnGUI()
    {
        if (text.Length == 0 || Event.current.type != EventType.Repaint)
            return;
        style ??= new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(Screen.height / 24f), fontStyle = FontStyle.Bold, wordWrap = false };
        style.normal.textColor = new Color(0.1f, 1f, 0.2f);
        style.Draw(new Rect(28f, 20f, 900f, 80f), new GUIContent(text), false, false, false, false);
    }
}
