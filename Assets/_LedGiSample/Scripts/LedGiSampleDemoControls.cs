using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Show scene, play mode and builds: switches for the LED panels, the LED bars and the fog, and a free camera
/// that moves like the Scene view (hold the right mouse button to look, WASD / QE to move).
/// It adds itself when the Show scene starts, so the scene does not need to hold it.
/// </summary>
[DefaultExecutionOrder(-9)] // after LedGiSampleShowTurns (which sets the panel brightness), before LedGiSampleStage
public sealed class LedGiSampleDemoControls : MonoBehaviour
{
    [Tooltip("LED panels: their image and the light they cast.")]
    public bool led = true;
    [Tooltip("LED bars: the tubes and the light they cast.")]
    public bool ledBars = true;
    [Tooltip("Fog.")]
    public bool fog = true;
    [Tooltip("Camera speed (meters per second). The mouse wheel changes it.")]
    public float moveSpeed = 8f;
    [Tooltip("Mouse look speed (degrees per pixel).")]
    public float lookSpeed = 0.15f;
    [Tooltip("Show the panel with the switches. H toggles it.")]
    public bool showPanel = true;

    private LedGiSampleStage stage;
    private LedGiSampleBars bars;
    private Renderer[] barRenderers = new Renderer[0];
    private Camera cam;
    private Camera[] cameras = new Camera[0];
    private int cameraIndex;
    private float yaw, pitch;
    private Vector4 gain, gainHigh;
    private bool ledApplied = true, barsApplied = true;
    private bool looking;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (FindFirstObjectByType<LedGiSampleShowTurns>() == null || FindFirstObjectByType<LedGiSampleDemoControls>() != null)
            return;
        new GameObject("LedGiSampleDemoControls").AddComponent<LedGiSampleDemoControls>();
    }

    private void Start()
    {
        if (!Application.isEditor)
            Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
        stage = FindFirstObjectByType<LedGiSampleStage>();
        bars = FindFirstObjectByType<LedGiSampleBars>(FindObjectsInactive.Include);
        var found = new System.Collections.Generic.List<Renderer>();
        foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (r.sharedMaterial != null && r.sharedMaterial.shader != null && r.sharedMaterial.shader.name == "LedGiSample/Bar")
                found.Add(r);
        }
        barRenderers = found.ToArray();
        // Several cameras may draw to the screen; only the last one is seen. Keep one, C switches to the next.
        cameras = FindObjectsByType<Camera>(FindObjectsSortMode.InstanceID);
        System.Array.Sort(cameras, (a, b) => a.depth.CompareTo(b.depth));
        UseCamera(cameras.Length - 1);
        if (stage != null)
        {
            fog = stage.fog;
            gain = stage.panelGain;
            gainHigh = stage.panelGainHigh;
        }
        if (bars != null)
            ledBars = bars.isActiveAndEnabled;
        barsApplied = ledBars;
    }

    private void UseCamera(int index)
    {
        if (cameras.Length == 0)
            return;
        cameraIndex = (index % cameras.Length + cameras.Length) % cameras.Length;
        for (int i = 0; i < cameras.Length; i++)
            cameras[i].enabled = i == cameraIndex;
        cam = cameras[cameraIndex];
        Vector3 e = cam.transform.eulerAngles;
        yaw = e.y;
        pitch = e.x > 180f ? e.x - 360f : e.x;
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1)) led = !led;
        if (Input.GetKeyDown(KeyCode.Alpha2)) ledBars = !ledBars;
        if (Input.GetKeyDown(KeyCode.Alpha3)) fog = !fog;
        if (Input.GetKeyDown(KeyCode.H)) showPanel = !showPanel;
        if (Input.GetKeyDown(KeyCode.C)) UseCamera(cameraIndex + 1);
        if (Input.GetKeyDown(KeyCode.Escape) && !Application.isEditor) Application.Quit();
        Apply();
        MoveCamera();
    }

    private void Apply()
    {
        if (stage != null)
        {
            stage.fog = fog;
            if (!led)
            {
                // The show sequence writes the brightness every frame before this runs; without it the values are kept here.
                if (ledApplied)
                {
                    gain = stage.panelGain;
                    gainHigh = stage.panelGainHigh;
                }
                stage.panelGain = Vector4.zero;
                stage.panelGainHigh = Vector4.zero;
            }
            else if (!ledApplied)
            {
                stage.panelGain = gain;
                stage.panelGainHigh = gainHigh;
            }
            ledApplied = led;
        }
        if (ledBars != barsApplied)
        {
            if (bars != null)
            {
                if (ledBars)
                    bars.gameObject.SetActive(true); // the scene may hold the bars switched off
                bars.enabled = ledBars;
            }
            foreach (Renderer r in barRenderers)
            {
                if (r != null)
                    r.enabled = ledBars;
            }
            barsApplied = ledBars;
        }
    }

    private void MoveCamera()
    {
        if (cam == null)
            return;
        float wheel = Input.mouseScrollDelta.y;
        if (wheel != 0f)
            moveSpeed = Mathf.Clamp(moveSpeed * Mathf.Pow(1.15f, wheel), 0.5f, 100f);

        bool held = Input.GetMouseButton(1);
        if (held && looking)
        {
            yaw += Input.GetAxisRaw("Mouse X") * lookSpeed * 10f;
            pitch = Mathf.Clamp(pitch - Input.GetAxisRaw("Mouse Y") * lookSpeed * 10f, -89f, 89f);
            cam.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }
        looking = held; // skip the first frame, its mouse delta can hold the jump from locking the cursor
        Cursor.lockState = held ? CursorLockMode.Locked : CursorLockMode.None;

        Vector3 move = Vector3.zero;
        if (Input.GetKey(KeyCode.W)) move += Vector3.forward;
        if (Input.GetKey(KeyCode.S)) move += Vector3.back;
        if (Input.GetKey(KeyCode.D)) move += Vector3.right;
        if (Input.GetKey(KeyCode.A)) move += Vector3.left;
        if (Input.GetKey(KeyCode.E)) move += Vector3.up;
        if (Input.GetKey(KeyCode.Q)) move += Vector3.down;
        if (move != Vector3.zero)
        {
            float speed = moveSpeed * (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 3f : 1f);
            cam.transform.position += cam.transform.TransformDirection(move.normalized) * (speed * Time.unscaledDeltaTime);
        }
    }

    private void OnGUI()
    {
        if (!showPanel)
            return;
        float scale = Mathf.Max(Screen.height / 1080f, 0.75f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        GUILayout.BeginArea(new Rect(16f, 16f, 300f, 260f), GUI.skin.box);
        led = GUILayout.Toggle(led, " LED panels  [1]");
        ledBars = GUILayout.Toggle(ledBars, " LED bars  [2]");
        fog = GUILayout.Toggle(fog, " Fog  [3]");
        GUILayout.Space(8f);
        GUILayout.Label("Right mouse button + move: look\nW A S D / Q E: move   Shift: faster\nMouse wheel: speed (" + moveSpeed.ToString("0.0") + " m/s)\nH: hide this panel   Esc: quit" + (cameras.Length > 1 ? "\nC: next camera (" + (cam != null ? cam.name : "") + ")" : ""));
        GUILayout.EndArea();
    }
}
