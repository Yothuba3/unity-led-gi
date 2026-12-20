using UnityEngine;

/// <summary>
/// Shots for judging the shadows of large things and of turning LEDs in the demo reel's hall (play mode).
/// N: next shot. J: traced shadows / shadow maps / no shadows. P: hold the motion. K: the audience on / off.
/// The camera stays free between the shots (right mouse button, WASD).
/// </summary>
[DefaultExecutionOrder(-10)] // move before the shadows and the area
public sealed class LedGiTracedReel : MonoBehaviour
{
    public LedGiArea area;
    public LedGiTracedShadows shadows;
    public enum Method { Traced, ShadowMaps, None }

    /// <summary>Where the shadows come from (key J). Shadow Maps: the package's own, of the panels that had them.</summary>
    public Method method;
    public LedGiBars bars;
    public Camera shotCamera;
    public Material pillarMaterial;
    [Tooltip("Objects hidden with K.")]
    public GameObject audience;
    public bool keyboard = true;
    [Tooltip("The images of the LEDs: colors that drift and a bright band that travels. Off: plain colors that stand still.")]
    public bool movingImages = true;

    public static readonly string[] Names =
    {
        "円柱LEDを囲む柱の輪が回る", "曲面LEDと六角LEDが回る", "大きな板と梁がLEDの前を回る", "LEDパネルが次々に傾く", "全部のLED",
    };

    public int Shot { get; private set; } = -1;
    public float Clock { get; set; }
    public bool Hold { get; set; }

    private static readonly Vector3[] From = { new Vector3(12f, 17.5f, -21f), new Vector3(-4f, 18f, -36f), new Vector3(9f, 12f, -15f), new Vector3(-10f, 10.5f, -24f), new Vector3(-19f, 13f, -36f) };
    private static readonly Vector3[] To = { new Vector3(-1f, 0f, 0f), new Vector3(4f, 0f, -11f), new Vector3(-2f, 1f, 18f), new Vector3(-5f, 2f, 1f), new Vector3(2f, 3f, 12f) };
    private static readonly float[] Fov = { 62f, 60f, 62f, 62f, 62f }, Bright = { 1.5f, 1.5f, 1f, 1.5f, 2f };

    private const int Cylinder = 5, Hexagon = 6, Wall = 7, Kinetic = 9; // places in the area's list of panels
    private Transform ring, boards, slabs;
    private Texture2D twoTone, warm, white, cool;
    private Texture2D[] live;
    private readonly Color[] pixels = new Color[48 * 12];
    private readonly System.Collections.Generic.List<MonoBehaviour> paused = new System.Collections.Generic.List<MonoBehaviour>();
    private Material plain;
    private readonly System.Collections.Generic.List<(Renderer renderer, Material material)> painted = new System.Collections.Generic.List<(Renderer, Material)>();
    private float intensity;
    private float[] gains;
    private int pattern;
    private float patternTime;
    private bool animate, barsOn;
    private Vector3[] startPosition;
    private bool[] castShadows;
    private bool autoShadowMask;
    private Quaternion[] startRotation;

    private void OnEnable()
    {
        // The scene comes with a show of its own that sets the brightness and turns the panels every frame.
        foreach (MonoBehaviour b in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
        {
            if (!(b is LedGiShowTurns || b is LedGiKineticPanels) || !b.enabled)
                continue;
            b.enabled = false;
            paused.Add(b);
        }
        int n = area.panels.Count;
        live = new Texture2D[n];
        for (int i = 0; i < n; i++)
            live[i] = new Texture2D(48, 12, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.DontSave };
        gains = area.GetPanelGains(gains);
        pattern = area.patternMode;
        patternTime = area.patternTime;
        animate = area.animate;
        area.animate = false;
        barsOn = bars != null && bars.gameObject.activeSelf;
        startPosition = new Vector3[n];
        startRotation = new Quaternion[n];
        for (int i = 0; i < n; i++)
            area.panels[i].renderer.transform.GetPositionAndRotation(out startPosition[i], out startRotation[i]);
        twoTone = new Texture2D(64, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.DontSave };
        for (int x = 0; x < 64; x++)
            twoTone.SetPixel(x, 0, x < 32 ? new Color(1f, 0.5f, 0.2f) : new Color(0.2f, 0.45f, 1f));
        twoTone.Apply();
        warm = Plain(new Color(1f, 0.55f, 0.28f));
        white = Plain(new Color(0.85f, 0.9f, 1f));
        cool = Plain(new Color(0.3f, 0.5f, 1f));
        intensity = area.intensity;
        // the hall is nearly black: a plain gray in the shots that are there for the shadows
        plain = new Material(pillarMaterial) { name = "Plain", hideFlags = HideFlags.DontSave };
        plain.SetColor("_BaseColor", new Color(0.5f, 0.5f, 0.5f));
        plain.SetFloat("_Smoothness", 0.2f);

        // No hide flags: the area finds its casters with FindObjectsByType, which skips DontSave objects.
        ring = new GameObject("Ring (runtime)").transform;
        ring.position = new Vector3(startPosition[Cylinder].x, 0f, startPosition[Cylinder].z);
        for (int i = 0; i < 8; i++)
        {
            Quaternion turn = Quaternion.Euler(0f, i * 45f, 0f), half = Quaternion.Euler(0f, i * 45f + 22.5f, 0f);
            Box(ring, turn * new Vector3(0f, 4.2f, 8f), turn, new Vector3(1.6f, 8.4f, 0.35f));
            Box(ring, half * new Vector3(0f, 8.55f, 7.5f), half, new Vector3(6.6f, 0.3f, 0.5f));
        }
        slabs = new GameObject("Slabs (runtime)").transform;
        slabs.position = new Vector3(startPosition[Wall].x, 0f, startPosition[Wall].z);
        for (int i = 0; i < 7; i++)
        {
            Quaternion turn = Quaternion.Euler(0f, i * 360f / 7f, 0f);
            Box(slabs, turn * new Vector3(0f, 2.5f, 9f), turn, new Vector3(1.8f, 5f, 0.4f));
        }
        if (shadows != null)
        {
            shadows.movers.Add(ring.gameObject);
            shadows.movers.Add(slabs.gameObject);
        }
        boards = new GameObject("Boards (runtime)").transform;
        boards.position = new Vector3(0f, 8f, 28f);
        for (int i = 0; i < 3; i++)
            Box(boards, Quaternion.Euler(0f, i * 120f, 0f) * new Vector3(0f, 0f, 6.5f), Quaternion.Euler(0f, i * 120f + 30f, 0f), new Vector3(5f, 7f, 0.25f));
        Box(boards, new Vector3(0f, 5f, 0f), Quaternion.identity, new Vector3(18f, 0.6f, 0.6f));
        Box(boards, new Vector3(0f, 5f, 0f), Quaternion.Euler(0f, 90f, 0f), new Vector3(18f, 0.6f, 0.6f));
        if (shadows != null)
            shadows.movers.Add(boards.gameObject);
        castShadows = new bool[n];
        for (int i = 0; i < n; i++)
            castShadows[i] = area.panels[i].castShadows;
        autoShadowMask = area.autoShadowMask;
        Shadows();
        Play(0);
    }

    // Hands the shadows over to the chosen method: the rays, the shadow maps of the package, or nothing.
    private void Shadows()
    {
        for (int i = 0; i < castShadows.Length && i < area.panels.Count; i++)
            area.panels[i].castShadows = method == Method.ShadowMaps && castShadows[i];
        area.autoShadowMask = method == Method.ShadowMaps && autoShadowMask;
        if (shadows != null)
            shadows.enabled = method == Method.Traced; // off: it also gives the areas their baked weights back
    }

    private void OnDisable()
    {
        if (area == null || startPosition == null)
            return;
        for (int i = 0; i < startPosition.Length; i++)
        {
            area.SetPanelImage(i, null);
            if (area.panels[i].renderer == null)
                continue;
            area.panels[i].renderer.enabled = true;
            area.panels[i].renderer.transform.SetPositionAndRotation(startPosition[i], startRotation[i]);
        }
        area.SetPanelGains(gains);
        area.patternMode = pattern;
        area.patternTime = patternTime;
        area.animate = animate;
        area.intensity = intensity;
        for (int i = 0; castShadows != null && i < castShadows.Length && i < area.panels.Count; i++)
            area.panels[i].castShadows = castShadows[i];
        area.autoShadowMask = autoShadowMask;
        if (shadows != null)
        {
            shadows.enabled = true;
            foreach (Transform t in new[] { ring, slabs, boards })
            {
                if (t != null)
                    shadows.movers.Remove(t.gameObject);
            }
        }
        Paint(false);
        if (bars != null)
            bars.gameObject.SetActive(barsOn);
        if (ring != null)
            Destroy(ring.gameObject);
        if (boards != null)
            Destroy(boards.gameObject);
        if (slabs != null)
            Destroy(slabs.gameObject);
        foreach (Object o in new Object[] { twoTone, warm, white, cool, plain })
            Destroy(o);
        foreach (Texture2D t in live)
            Destroy(t);
        foreach (MonoBehaviour b in paused)
        {
            if (b != null)
                b.enabled = true;
        }
        paused.Clear();
    }

    private static Texture2D Plain(Color color)
    {
        var t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        t.SetPixel(0, 0, color);
        t.Apply();
        return t;
    }

    private void Paint(bool on)
    {
        foreach ((Renderer renderer, Material material) in painted)
        {
            if (renderer != null)
                renderer.sharedMaterial = material;
        }
        painted.Clear();
        if (!on)
            return;
        foreach (MeshRenderer r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            Material m = r.sharedMaterial;
            if (m == null || (m.name != "MatteDark" && m.name != "Show_Deck" && m.name != "MatteGray"))
                continue;
            painted.Add((r, m));
            r.sharedMaterial = plain;
        }
    }

    private void Box(Transform parent, Vector3 at, Quaternion turn, Vector3 scale)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = at;
        go.transform.localRotation = turn;
        go.transform.localScale = scale;
        if (pillarMaterial != null)
            go.GetComponent<MeshRenderer>().sharedMaterial = pillarMaterial;
    }

    public void Play(int shot)
    {
        Shot = (shot % Names.Length + Names.Length) % Names.Length;
        Clock = 0f;
        bool reel = Shot == 4;
        ring.gameObject.SetActive(Shot == 0 || Shot == 3 || reel);
        boards.gameObject.SetActive(Shot == 2 || reel);
        slabs.gameObject.SetActive(Shot == 1);
        if (audience != null)
            audience.SetActive(reel);
        for (int i = 0; i < area.panels.Count; i++)
        {
            bool lit = reel || (Shot == 0 ? i == Cylinder : Shot == 1 ? i == Wall || i == Hexagon : Shot == 2 ? i < 3 : i >= Kinetic);
            Renderer r = area.panels[i].renderer;
            area.SetPanelGain(i, lit ? 1f : 0f);
            area.SetPanelImage(i, movingImages ? live[i] : reel ? null : i == Cylinder ? twoTone : i == 0 || i == Wall ? warm : i == 2 || i == Hexagon ? cool : white);
            // an LED that is not used would only stand in the way
            r.enabled = lit;
            r.transform.SetPositionAndRotation(lit ? startPosition[i] : new Vector3(0f, -300f, 0f), startRotation[i]);
        }
        area.patternMode = pattern;
        area.patternTime = 4.05f;
        area.intensity = reel ? intensity * 4f : intensity * Bright[Shot];
        Paint(!reel);
        if (bars != null)
            bars.gameObject.SetActive(false);
        if (shotCamera != null)
        {
            shotCamera.transform.position = From[Shot];
            shotCamera.transform.LookAt(To[Shot]);
            shotCamera.fieldOfView = Fov[Shot];
        }
        if (shadows != null)
            shadows.ResetHistory();
        Apply();
    }

    public void Apply()
    {
        float t = Clock;
        if (movingImages)
            Images(t);
        if (ring.gameObject.activeSelf)
            ring.rotation = Quaternion.Euler(0f, Shot == 3 ? 10f : t * 20f, 0f);
        if (boards.gameObject.activeSelf)
            boards.rotation = Quaternion.Euler(0f, t * 25f, 0f);
        if (Shot == 0 || Shot == 4)
            Turn(Cylinder, Quaternion.Euler(0f, t * -35f, 0f));
        if (Shot == 1 || Shot == 4)
        {
            Turn(Wall, Quaternion.Euler(0f, t * 40f, 0f));
            Turn(Hexagon, Quaternion.Euler(0f, Mathf.Sin(t * 0.9f) * 60f, 0f));
        }
        if (Shot == 3 || Shot == 4)
        {
            for (int i = Kinetic; i < area.panels.Count; i++)
                Turn(i, Quaternion.Euler(Mathf.Sin(t * 1.3f - (i - Kinetic) * 0.8f) * 40f, 0f, 0f));
        }
        if (Shot == 4)
            area.patternTime = t;
    }

    private void Images(float t)
    {
        for (int i = 0; i < live.Length; i++)
        {
            if (area.GetPanelGain(i) <= 0f)
                continue;
            for (int y = 0; y < 12; y++)
            {
                for (int x = 0; x < 48; x++)
                {
                    float u = x / 48f, band = 0.5f + 0.5f * Mathf.Cos(2f * Mathf.PI * (u - t * 0.22f + i * 0.17f + y / 60f));
                    pixels[y * 48 + x] = Color.HSVToRGB(Mathf.Repeat(0.58f + i * 0.21f + t * 0.07f + u * 0.12f, 1f), 0.72f, 0.18f + 0.82f * band * band);
                }
            }
            live[i].SetPixels(pixels);
            live[i].Apply(false);
        }
    }

    private void Turn(int panel, Quaternion turn) => area.panels[panel].renderer.transform.rotation = turn * startRotation[panel];

    private void Update()
    {
        if (keyboard)
        {
            if (Input.GetKeyDown(KeyCode.N))
                Play(Shot + 1);
            if (Input.GetKeyDown(KeyCode.J) && shadows != null)
            {
                method = (Method)(((int)method + 1) % 3);
                Shadows();
            }
            if (Input.GetKeyDown(KeyCode.P))
                Hold = !Hold;
            if (Input.GetKeyDown(KeyCode.K) && audience != null)
                audience.SetActive(!audience.activeSelf);
        }
        if (!Hold)
            Clock += Time.deltaTime;
        Apply();
    }

    private void OnGUI()
    {
        if (!keyboard || shadows == null)
            return;
        float scale = Mathf.Max(Screen.height / 1080f, 0.75f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        GUILayout.BeginArea(new Rect(330f, 16f, 420f, 100f), GUI.skin.box);
        GUILayout.Label((Shot + 1) + " / " + Names.Length + "  " + Names[Shot] + "   [N] 次へ");
        string now = method == Method.Traced ? shadows.UsesHardware ? "新方式（レイトレーシング）" : "新方式（ボクセル）" : method == Method.ShadowMaps ? "今の影マップ" : "なし";
        GUILayout.Label("影: " + now + "   [J] 切り替え");
        GUILayout.Label("[P] 動きを止める   [K] 観客の表示");
        GUILayout.EndArea();
    }
}
