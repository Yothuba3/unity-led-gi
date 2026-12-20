using System;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>Shows the frame rate all the time, and the keys of the gallery. V: vertical sync on / off. Tab: short / long.</summary>
[DisallowMultipleComponent]
public sealed class SuiroStats : MonoBehaviour
{
    [Tooltip("Shaders that are only looked up by name: listed here, they get into a player.")]
    public Shader[] shaders;

    private readonly float[] times = new float[1000], sorted = new float[1000];
    private readonly FrameTiming[] timing = new FrameTiming[1];
    private int at, filled, frames, gpuFrames;
    private float since, gpu;
    private bool brief;
    private string text = "";
    private GUIStyle style;
    private LedGiTracedShadows shadows;
    private SuiroShadowControls controls;
    private SuiroWalkers walkers;

    private void OnEnable()
    {
        shadows = GetComponent<LedGiTracedShadows>();
        controls = GetComponent<SuiroShadowControls>();
        walkers = GetComponent<SuiroWalkers>();
        if (Application.isEditor)
            return;
        QualitySettings.vSyncCount = 0; // the rate of the renderer, not of the monitor
        Application.targetFrameRate = -1;
    }

    private void Update()
    {
        if (Application.isFocused)
        {
            if (Pressed(true))
                QualitySettings.vSyncCount = QualitySettings.vSyncCount == 0 ? 1 : 0;
            if (Pressed(false))
                brief = !brief;
        }
        float dt = Time.unscaledDeltaTime;
        times[at] = dt;
        at = (at + 1) % times.Length;
        filled = Mathf.Min(filled + 1, times.Length);
        since += dt;
        frames++;
        FrameTimingManager.CaptureFrameTimings();
        if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].gpuFrameTime > 0.0)
        {
            gpu += (float)timing[0].gpuFrameTime;
            gpuFrames++;
        }
        if (since < 0.5f)
            return;
        Array.Copy(times, sorted, filled);
        Array.Sort(sorted, 0, filled);
        float slow = 0f;
        int n = Mathf.Max(filled / 100, 1);
        for (int i = filled - n; i < filled; i++)
            slow += sorted[i];
        text = $"<size=BIG><b>{frames / since:0} FPS</b></size>   {since / frames * 1000f:0.0} ms" + (gpuFrames > 0 ? $"   GPU {gpu / gpuFrames:0.0} ms" : "") + $"   遅い1%: {n / slow:0} FPS";
        if (!brief)
            text += $"\n{Screen.width} x {Screen.height}   垂直同期 {(QualitySettings.vSyncCount > 0 ? "入" : "切")} [V]   人 {(walkers != null && walkers.enabled ? walkers.Count : 0)} 人 [K 表示  N 人数]   人の影 {(shadows == null || !shadows.Shown ? "切" : controls == null || controls.View == SuiroShadowControls.Look.Real ? "入（実際の濃さ）" : controls.View == SuiroShadowControls.Look.Strong ? "入（濃く強調）" : "入（影だけ表示）")} [J 入切  L 見せ方]   建物の影 {(shadows != null && shadows.Building ? "レイトレ（焼き込みなし）" : "焼き込み")} [M]"
                + "\n[1-8] 部屋   [クリック] 操作開始   [WASD] 歩く   [F] 飛ぶ   [C] 演出   [G] LEDの光   [H] フォグ   [Esc] マウスを放す   [Tab] 表示を短く";
        since = gpu = 0f;
        frames = gpuFrames = 0;
    }

    private void OnGUI()
    {
        if (Event.current.type != EventType.Repaint)
            return;
        style ??= new GUIStyle(GUI.skin.label) { richText = true, wordWrap = false };
        float scale = Mathf.Max(Screen.height / 1080f, 0.6f);
        style.fontSize = Mathf.RoundToInt(17f * scale);
        var shown = new GUIContent(text.Replace("BIG", Mathf.RoundToInt(34f * scale).ToString()));
        Vector2 size = style.CalcSize(shown);
        var box = new Rect(14f * scale, 12f * scale, size.x + 24f * scale, size.y + 12f * scale);
        Color was = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(box, Texture2D.whiteTexture);
        GUI.color = was;
        style.Draw(new Rect(box.x + 12f * scale, box.y + 6f * scale, size.x + 4f, size.y), shown, false, false, false, false);
    }

    private static bool Pressed(bool sync)
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && (sync ? Keyboard.current.vKey : Keyboard.current.tabKey).wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(sync ? KeyCode.V : KeyCode.Tab);
#else
        return false;
#endif
    }
}
