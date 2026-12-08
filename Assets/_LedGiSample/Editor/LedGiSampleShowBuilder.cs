using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Show scene: an arena (70 x 22 x 100 m, the size of the arena scene) dressed as a concert, where every feature of the
/// sample has a place to show.
///
///   five LED panels (back wall, two wings, ceiling, stage front)  receiver mode 8, so all five cast shadows
///   grille under the ceiling panel, sliding slatted screens        light shafts in the fog, moving shadows
///   LED bars on the roof, the runway, the stands and the ceiling   merged into the stage's volume
///   three spot lights on the performers                            regular URP lights on the same surfaces
///   flying boards, balls and beams                                 moving casters and receivers
///   test pattern "Show Reel": a scan line, a wipe, a chase...      the light changes in amount and place
///   turns (play mode): all panels lit, then one panel at a time    what each panel adds, and its shafts on their own
///
/// The shafts are placed for a camera in the audience: light looks like shafts when the view runs along the light, so
/// the slots of the grille run towards the stage.
/// The venue is dark and the LED light strong: the fog gets its brightness from the LED light, the surfaces from the
/// LED light times their color, so this is what makes the fog read at a density that still lets the stage through.
/// The static set (trusses, stands, stage, barriers) is merged into one mesh per material, so its thousands of boxes
/// cost a few draw calls in each shadow map.
/// </summary>
public static partial class LedGiSampleBuilder
{
    private const float ShowHalfWidth = 35f;   // x: -35 .. 35
    private const float ShowHalfDepth = 50f;   // z: -50 .. 50 (the stage is at +z)
    private const float ShowHeight = 22f;
    private const float ShowDeckTop = 2.6f;    // main stage: z 32 .. 48
    private const float ShowDeckFront = 32f;
    private const float ShowRunwayTop = 1.4f;  // runway and the small stage in the audience

    /// <summary>Boxes collected per material and merged into one mesh each.</summary>
    private sealed class ShowBatch
    {
        private readonly List<Material> materials = new List<Material>();
        private readonly List<List<CombineInstance>> instances = new List<List<CombineInstance>>();
        private readonly Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");

        public int Count { get; private set; }

        public void Box(Material material, Vector3 centre, Vector3 size)
        {
            Box(material, centre, size, Quaternion.identity);
        }

        public void Box(Material material, Vector3 centre, Vector3 size, Quaternion rotation)
        {
            int index = materials.IndexOf(material);
            if (index < 0)
            {
                index = materials.Count;
                materials.Add(material);
                instances.Add(new List<CombineInstance>());
            }
            instances[index].Add(new CombineInstance { mesh = cube, transform = Matrix4x4.TRS(centre, rotation, size) });
            Count++;
        }

        /// <summary>A square bar from a to b.</summary>
        public void Beam(Material material, Vector3 a, Vector3 b, float thickness)
        {
            Vector3 d = b - a;
            if (d.sqrMagnitude < 1e-6f)
                return;
            Vector3 up = Mathf.Abs(d.normalized.y) > 0.99f ? Vector3.forward : Vector3.up;
            Box(material, (a + b) * 0.5f, new Vector3(thickness, thickness, d.magnitude), Quaternion.LookRotation(d, up));
        }

        /// <summary>A box truss from a to b: four chords, a square frame every bay and a diagonal on each face.</summary>
        public void Truss(Material material, Vector3 a, Vector3 b, float width)
        {
            Vector3 axis = (b - a).normalized;
            Vector3 side = Vector3.Cross(Mathf.Abs(axis.y) > 0.9f ? Vector3.right : Vector3.up, axis).normalized;
            Vector3 other = Vector3.Cross(axis, side);
            float half = width * 0.5f, chord = Mathf.Max(width * 0.1f, 0.06f), lacing = chord * 0.6f;
            var corners = new[] { (-side - other) * half, (side - other) * half, (side + other) * half, (-side + other) * half };
            foreach (Vector3 corner in corners)
                Beam(material, a + corner, b + corner, chord);
            float length = (b - a).magnitude;
            int bays = Mathf.Max(1, Mathf.RoundToInt(length / width));
            for (int i = 0; i <= bays; i++)
            {
                Vector3 p = a + axis * (length * i / bays);
                Vector3 next = a + axis * (length * Mathf.Min(i + 1, bays) / bays);
                for (int k = 0; k < 4; k++)
                {
                    Vector3 c0 = corners[k], c1 = corners[(k + 1) % 4];
                    Beam(material, p + c0, p + c1, lacing);
                    if (i < bays)
                        Beam(material, p + (i % 2 == 0 ? c0 : c1), next + (i % 2 == 0 ? c1 : c0), lacing);
                }
            }
        }

        /// <summary>Creates one renderer per material under parent and saves the meshes in one asset.</summary>
        public void Build(GameObject parent, string assetPath)
        {
            AssetDatabase.DeleteAsset(assetPath);
            for (int i = 0; i < materials.Count; i++)
            {
                var mesh = new Mesh { name = "Set_" + materials[i].name, indexFormat = IndexFormat.UInt32 };
                mesh.CombineMeshes(instances[i].ToArray(), true, true);
                mesh.RecalculateBounds();
                if (i == 0)
                    AssetDatabase.CreateAsset(mesh, assetPath);
                else
                    AssetDatabase.AddObjectToAsset(mesh, assetPath);
                var go = new GameObject(mesh.name);
                go.transform.SetParent(parent.transform);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = materials[i];
            }
        }
    }

    public static string BuildShow()
    {
        if (EditorSceneManager.GetActiveScene().isDirty)
            return "active scene has unsaved changes; aborted";
        const string scenePath = Root + "/Scenes/LedGiSampleShow.unity";

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var rootGo = new GameObject("LedGiSampleStage");
        var stage = rootGo.AddComponent<LedGiSampleStage>();
        stage.enabled = false;
        stage.compute = AssetDatabase.LoadAssetAtPath<ComputeShader>(Root + "/Shaders/LedGiSample.compute");
        stage.volumeMin = new Vector3(-ShowHalfWidth, 0f, -ShowHalfDepth);
        stage.volumeSize = new Vector3(ShowHalfWidth * 2f, ShowHeight, ShowHalfDepth * 2f);
        // Cells of 2.5 x 2.2 x 2.5 m and 12 x 7 tiles per panel: with five panels this keeps the weights under 100 MB on disk.
        stage.volumeResolution = new Vector3Int(28, 10, 40);
        stage.tilesX = 12;
        stage.tilesY = 7;
        stage.weightColumns = 16;
        stage.shadowed = true;
        stage.debugMode = 8; // merged volume x shadow ratio: every panel is shadowed and the bars are included
        stage.patternMode = 6;   // show reel
        stage.patternTime = 4.05f; // edit mode: the full image at the start of the wipe scene
        stage.intensity = 12f;
        stage.shadowResolution = 4096;
        stage.shadowPullBack = 6f; // the shafts and the shadows of the screens fan out less
        stage.fog = true;
        stage.fogDensity = 0.012f;
        stage.fogMaxDistance = 150f;

        // LED panels. Each is given by its corner at UV (0,0) and its two edges; the normal follows from them.
        Material ledMat = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Materials/Led.mat");
        void AddPanel(string name, Vector3 origin, Vector3 axisX, Vector3 axisY)
        {
            Vector3 normal = Vector3.Cross(axisY, axisX).normalized;
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = name;
            quad.transform.SetParent(rootGo.transform);
            quad.transform.position = origin + axisX * 0.5f + axisY * 0.5f;
            quad.transform.rotation = Quaternion.LookRotation(-normal, axisY.normalized);
            quad.transform.localScale = new Vector3(axisX.magnitude, axisY.magnitude, 1f);
            Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.GetComponent<MeshRenderer>().sharedMaterial = ledMat;
            stage.panels.Add(new LedGiSampleStage.Panel
            {
                origin = origin, axisX = axisX, axisY = axisY, normal = normal, renderer = quad.GetComponent<MeshRenderer>(),
            });
        }

        const float ledBottom = ShowDeckTop + 1f, ledZ = 46f, ledHeight = 10f, wingWidth = 10f, wingAngle = 30f;
        float wingRad = wingAngle * Mathf.Deg2Rad;
        var wingLeftDir = new Vector3(Mathf.Cos(wingRad), 0f, Mathf.Sin(wingRad));    // from the outer end to the inner end
        var wingRightDir = new Vector3(Mathf.Cos(wingRad), 0f, -Mathf.Sin(wingRad));  // from the inner end to the outer end
        // Back wall (24 x 10 m) between two wings folded towards the audience. The test image is split across the
        // panels in this order, so it runs from left to right across the three of them.
        AddPanel("LED_WingLeft", new Vector3(-12.5f, ledBottom, ledZ) - wingLeftDir * wingWidth, wingLeftDir * wingWidth, new Vector3(0f, ledHeight, 0f));
        AddPanel("LED_Centre", new Vector3(-12f, ledBottom, ledZ), new Vector3(24f, 0f, 0f), new Vector3(0f, ledHeight, 0f));
        AddPanel("LED_WingRight", new Vector3(12.5f, ledBottom, ledZ), wingRightDir * wingWidth, new Vector3(0f, ledHeight, 0f));
        // ceiling: 24 x 13.5 m above the small stage in the audience, facing down
        const float ceilingY = 19.2f, ceilingZ = 15.75f, ceilingWidth = 24f, ceilingDepth = 13.5f;
        AddPanel("LED_Ceiling", new Vector3(-ceilingWidth * 0.5f, ceilingY, ceilingZ + ceilingDepth * 0.5f), new Vector3(ceilingWidth, 0f, 0f),
            new Vector3(0f, 0f, -ceilingDepth));
        // strip on the front face of the main stage, above the runway
        AddPanel("LED_StageFront", new Vector3(-17f, ShowRunwayTop + 0.1f, ShowDeckFront - 0.03f), new Vector3(34f, 0f, 0f), new Vector3(0f, 1f, 0f));

        Material gray = SetMaterial("MatteGray"), white = SetMaterial("MatteWhite"), dark = SetMaterial("MatteDark");
        Material metal = SetMaterial("MetalSmooth"), metalRough = SetMaterial("MetalRough"), gold = SetMaterial("Gold");
        Material whiteGloss = SetMaterial("WhiteGloss");
        Material deckMat = BarsMaterial("Show_Deck", new Color(0.2f, 0.2f, 0.22f), 0f, 0.75f);

        // The box. Every slab sits just outside the volume.
        var venue = new GameObject("Venue");
        venue.transform.SetParent(rootGo.transform);
        const float wall = 0.5f;
        float w = ShowHalfWidth * 2f, d = ShowHalfDepth * 2f;
        SetBox(venue, "Floor", new Vector3(0f, -wall * 0.5f, 0f), new Vector3(w, wall, d), dark);
        SetBox(venue, "Ceiling", new Vector3(0f, ShowHeight + wall * 0.5f, 0f), new Vector3(w, wall, d), dark);
        SetBox(venue, "WallLeft", new Vector3(-ShowHalfWidth - wall * 0.5f, ShowHeight * 0.5f, 0f), new Vector3(wall, ShowHeight, d), dark);
        SetBox(venue, "WallRight", new Vector3(ShowHalfWidth + wall * 0.5f, ShowHeight * 0.5f, 0f), new Vector3(wall, ShowHeight, d), dark);
        SetBox(venue, "WallBack", new Vector3(0f, ShowHeight * 0.5f, -ShowHalfDepth - wall * 0.5f), new Vector3(w, ShowHeight, wall), dark);
        SetBox(venue, "WallStage", new Vector3(0f, ShowHeight * 0.5f, ShowHalfDepth + wall * 0.5f), new Vector3(w, ShowHeight, wall), dark);

        var set = new ShowBatch();

        // Main stage, runway and the small stage in the audience (dark and glossy: shadows and reflections both show).
        const float deckDepth = 16f, runwayWidth = 4.5f, smallZ = 14f, smallWidth = 10f, smallDepth = 8f;
        float smallFront = smallZ - smallDepth * 0.5f, smallBack = smallZ + smallDepth * 0.5f;
        set.Box(deckMat, new Vector3(0f, ShowDeckTop * 0.5f, ShowDeckFront + deckDepth * 0.5f), new Vector3(40f, ShowDeckTop, deckDepth));
        set.Box(deckMat, new Vector3(0f, ShowRunwayTop * 0.5f, (smallBack + ShowDeckFront) * 0.5f), new Vector3(runwayWidth, ShowRunwayTop, ShowDeckFront - smallBack));
        set.Box(deckMat, new Vector3(0f, ShowRunwayTop * 0.5f, smallZ), new Vector3(smallWidth, ShowRunwayTop, smallDepth));
        for (int i = 0; i < 4; i++) // steps from the main stage down to the runway
            set.Box(gray, new Vector3(0f, ShowRunwayTop + 0.15f + i * 0.3f, ShowDeckFront - 0.2f - (3 - i) * 0.4f), new Vector3(2.4f, 0.3f, 0.4f));
        // band risers and backline
        set.Box(gray, new Vector3(0f, ShowDeckTop + 0.3f, 43.5f), new Vector3(5f, 0.6f, 3.5f));
        set.Box(gray, new Vector3(-9f, ShowDeckTop + 0.2f, 42.5f), new Vector3(4f, 0.4f, 3f));
        set.Box(gray, new Vector3(9f, ShowDeckTop + 0.2f, 42.5f), new Vector3(4f, 0.4f, 3f));
        for (int i = 0; i < 2; i++)
        {
            float sx = i == 0 ? -1f : 1f;
            for (int k = 0; k < 3; k++) // amplifier stacks
                set.Box(dark, new Vector3(sx * (5.2f + k * 1.3f), ShowDeckTop + 0.9f, 44.6f), new Vector3(1.2f, 1.8f, 0.7f));
            set.Box(dark, new Vector3(sx * 9f, ShowDeckTop + 1.25f, 42.2f), new Vector3(2.6f, 0.18f, 0.9f)); // keyboards
            set.Box(metalRough, new Vector3(sx * 9f, ShowDeckTop + 0.8f, 42.2f), new Vector3(0.12f, 0.8f, 0.12f));
            for (int k = 0; k < 4; k++) // floor monitors along the front edge
                set.Box(dark, new Vector3(sx * (3.5f + k * 4f), ShowDeckTop + 0.2f, ShowDeckFront + 1f), new Vector3(1f, 0.4f, 0.6f), Quaternion.Euler(-25f, 0f, 0f));
        }

        // Stage roof: four towers, a truss frame and two lighting trusses, with fixtures hanging below.
        const float roofY = 18f, towerX = 21.5f, roofFront = 32.5f, roofBack = 47.5f, trussWidth = 1f;
        for (int i = 0; i < 4; i++)
        {
            float x = i % 2 == 0 ? -towerX : towerX, z = i < 2 ? roofFront : roofBack;
            set.Truss(dark, new Vector3(x, 0f, z), new Vector3(x, roofY + 0.5f, z), trussWidth);
            set.Box(metalRough, new Vector3(x, 0.1f, z), new Vector3(2.2f, 0.2f, 2.2f));
        }
        float[] crossZ = { roofFront, 37.5f, 42.5f, roofBack };
        foreach (float z in crossZ)
        {
            set.Truss(dark, new Vector3(-towerX, roofY, z), new Vector3(towerX, roofY, z), trussWidth);
            if (z >= roofBack)
                continue;
            for (float x = -19.5f; x <= 19.6f; x += 1.5f) // moving heads
            {
                set.Box(dark, new Vector3(x, roofY - 0.75f, z), new Vector3(0.3f, 0.5f, 0.3f));
                set.Box(metalRough, new Vector3(x, roofY - 1.2f, z - 0.1f), new Vector3(0.45f, 0.5f, 0.5f), Quaternion.Euler(35f, 0f, 0f));
            }
        }
        set.Truss(dark, new Vector3(-towerX, roofY, roofFront), new Vector3(-towerX, roofY, roofBack), trussWidth);
        set.Truss(dark, new Vector3(towerX, roofY, roofFront), new Vector3(towerX, roofY, roofBack), trussWidth);

        // PA: a curved line array hanging from an arm on each front tower.
        for (int i = 0; i < 2; i++)
        {
            float sx = i == 0 ? -1f : 1f;
            set.Truss(dark, new Vector3(sx * towerX, roofY, roofFront - 1f), new Vector3(sx * (towerX + 5.5f), roofY, roofFront - 1f), 0.6f);
            for (int k = 0; k < 10; k++)
                set.Box(dark, new Vector3(sx * (towerX + 4.5f), roofY - 1f - k * 0.62f, roofFront - 1.2f + k * k * 0.018f),
                    new Vector3(1.7f, 0.56f, 1f), Quaternion.Euler(-3f * k, 0f, 0f));
            for (int k = 0; k < 3; k++) // subwoofers on the floor
                set.Box(dark, new Vector3(sx * (9f + k * 2.2f), 0.6f, ShowDeckFront - 0.9f), new Vector3(2f, 1.2f, 1.4f));
        }

        // Grille hanging 4.7 m below the ceiling panel: planks with slots between them, running towards the stage.
        // The light that passes the slots fans out sideways, and from the audience it is seen along the slots.
        const float grilleY = 14.5f, grilleHalfX = ceilingWidth * 0.5f + 1f, grilleHalfZ = ceilingDepth * 0.5f + 0.6f;
        for (int i = 0; i < 10; i++) // 1.5 m planks with 0.9 m slots; a slot, not a plank, is right under the centre of the panel
            set.Box(dark, new Vector3(-10.8f + i * 2.4f, grilleY, ceilingZ), new Vector3(1.5f, 0.25f, grilleHalfZ * 2f));
        for (int i = 0; i < 2; i++)
        {
            float sz = i == 0 ? -1f : 1f, sx = sz;
            set.Truss(dark, new Vector3(-grilleHalfX, grilleY + 0.5f, ceilingZ + sz * grilleHalfZ), new Vector3(grilleHalfX, grilleY + 0.5f, ceilingZ + sz * grilleHalfZ), 0.7f);
            set.Truss(dark, new Vector3(sx * grilleHalfX, grilleY + 0.5f, ceilingZ - grilleHalfZ), new Vector3(sx * grilleHalfX, grilleY + 0.5f, ceilingZ + grilleHalfZ), 0.7f);
            for (int k = 0; k < 2; k++) // hangers up to the ceiling, and a frame around the panel
                set.Truss(dark, new Vector3(sx * grilleHalfX, grilleY + 0.5f, ceilingZ + (k == 0 ? -1f : 1f) * grilleHalfZ),
                    new Vector3(sx * grilleHalfX, ShowHeight, ceilingZ + (k == 0 ? -1f : 1f) * grilleHalfZ), 0.5f);
            set.Box(dark, new Vector3(0f, ceilingY + 0.2f, ceilingZ + sz * (ceilingDepth * 0.5f + 0.15f)), new Vector3(ceilingWidth + 0.6f, 0.5f, 0.3f));
            set.Box(dark, new Vector3(sx * (ceilingWidth * 0.5f + 0.15f), ceilingY + 0.2f, ceilingZ), new Vector3(0.3f, 0.5f, ceilingDepth));
        }

        // Catwalk trusses under the ceiling, across the hall.
        foreach (float z in new[] { -34f, -10f })
            set.Truss(dark, new Vector3(-ShowHalfWidth + 0.5f, 20.7f, z), new Vector3(ShowHalfWidth - 0.5f, 20.7f, z), 1.2f);

        // Tiered stands along both sides and at the back.
        const float tierDepth = 1.3f, tierRise = 0.75f, standBase = 1.5f;
        const int sideTiers = 10, backTiers = 13;
        const float floorHalfWidth = ShowHalfWidth - sideTiers * tierDepth;   // 22 m
        const float floorBack = -ShowHalfDepth + backTiers * tierDepth;       // -33.1 m
        const float sideFront = 30f;                                          // side stands end here (towards the stage)
        var seats = new List<Vector3>();
        for (int t = 0; t < sideTiers; t++)
        {
            float top = standBase + t * tierRise;
            float x = floorHalfWidth + (t + 0.5f) * tierDepth;
            float zMid = (sideFront - ShowHalfDepth) * 0.5f, zLen = sideFront + ShowHalfDepth;
            set.Box(dark, new Vector3(-x, top * 0.5f, zMid), new Vector3(tierDepth, top, zLen));
            set.Box(dark, new Vector3(x, top * 0.5f, zMid), new Vector3(tierDepth, top, zLen));
            for (float z = floorBack + 0.4f; z < sideFront - 0.4f; z += 0.8f)
            {
                seats.Add(new Vector3(-x, top, z));
                seats.Add(new Vector3(x, top, z));
            }
        }
        for (int t = 0; t < backTiers; t++)
        {
            float top = standBase + t * tierRise;
            float z = floorBack - (t + 0.5f) * tierDepth;
            set.Box(dark, new Vector3(0f, top * 0.5f, z), new Vector3(floorHalfWidth * 2f, top, tierDepth));
            for (float x = -floorHalfWidth + 0.4f; x < floorHalfWidth - 0.4f; x += 0.8f)
                seats.Add(new Vector3(x, top, z));
        }

        // Mixing position in the middle of the floor: a platform, the desks and a roof on four posts.
        const float mixZ = -8f;
        set.Box(gray, new Vector3(0f, 0.4f, mixZ), new Vector3(8f, 0.8f, 6f));
        set.Box(dark, new Vector3(0f, 1.35f, mixZ + 1.6f), new Vector3(6f, 1.1f, 1.2f));
        set.Box(dark, new Vector3(0f, 1.2f, mixZ - 1.2f), new Vector3(4f, 0.8f, 1f));
        for (int i = 0; i < 4; i++)
            set.Beam(metalRough, new Vector3(i % 2 == 0 ? -3.9f : 3.9f, 0.8f, mixZ + (i < 2 ? -2.9f : 2.9f)),
                new Vector3(i % 2 == 0 ? -3.9f : 3.9f, 3.6f, mixZ + (i < 2 ? -2.9f : 2.9f)), 0.1f);
        set.Box(dark, new Vector3(0f, 3.65f, mixZ), new Vector3(8.2f, 0.1f, 6.2f));

        // Crowd barriers: in front of the main stage, along the runway and around the small stage.
        void Barrier(Vector3 a, Vector3 b)
        {
            set.Beam(metalRough, a + Vector3.up * 1.1f, b + Vector3.up * 1.1f, 0.08f);
            set.Beam(metalRough, a + Vector3.up * 0.55f, b + Vector3.up * 0.55f, 0.05f);
            int posts = Mathf.Max(1, Mathf.RoundToInt((b - a).magnitude / 1.2f));
            for (int i = 0; i <= posts; i++)
            {
                Vector3 p = Vector3.Lerp(a, b, (float)i / posts);
                set.Beam(metalRough, p, p + Vector3.up * 1.1f, 0.06f);
            }
        }
        const float barrierZ = ShowDeckFront - 2.4f, laneX = runwayWidth * 0.5f + 1.2f, aroundX = smallWidth * 0.5f + 1.2f;
        Barrier(new Vector3(-floorHalfWidth, 0f, barrierZ), new Vector3(-laneX, 0f, barrierZ));
        Barrier(new Vector3(laneX, 0f, barrierZ), new Vector3(floorHalfWidth, 0f, barrierZ));
        for (int i = 0; i < 2; i++)
        {
            float sx = i == 0 ? -1f : 1f;
            Barrier(new Vector3(sx * laneX, 0f, barrierZ), new Vector3(sx * laneX, 0f, smallBack + 1.2f));
            Barrier(new Vector3(sx * laneX, 0f, smallBack + 1.2f), new Vector3(sx * aroundX, 0f, smallBack + 1.2f));
            Barrier(new Vector3(sx * aroundX, 0f, smallBack + 1.2f), new Vector3(sx * aroundX, 0f, smallFront - 1.2f));
        }
        Barrier(new Vector3(-aroundX, 0f, smallFront - 1.2f), new Vector3(aroundX, 0f, smallFront - 1.2f));

        var setGo = new GameObject("Set");
        setGo.transform.SetParent(rootGo.transform);
        set.Build(setGo, Root + "/Baked/LedGiSampleShowSet.asset");

        // Slatted screens standing 5 m in front of the back panel. In play mode they slide apart and together in mirror
        // image, so the shadows on the stage and the audience move. The mount is scaled by 3: the motion script slides
        // the screen by a fixed 1.6 units along the mount's X axis.
        var louvers = new GameObject("Louvers");
        louvers.transform.SetParent(rootGo.transform);
        void AddLouver(string name, float x, float yaw)
        {
            var mount = new GameObject(name);
            mount.transform.SetParent(louvers.transform);
            mount.transform.SetPositionAndRotation(new Vector3(x, ShowDeckTop, ledZ - 5f), Quaternion.Euler(0f, yaw, 0f));
            mount.transform.localScale = Vector3.one * 3f;
            var screen = new GameObject("Screen");
            screen.transform.SetParent(mount.transform, false);
            for (int i = 0; i < 5; i++)
                SetBox(screen, "Slat", new Vector3(-1.08f + i * 0.54f, 1.8f, 0f), new Vector3(0.17f, 3.6f, 0.05f), dark);
            SetBox(screen, "RailTop", new Vector3(0f, 3.64f, 0f), new Vector3(2.5f, 0.08f, 0.1f), dark);
            SetBox(screen, "RailBottom", new Vector3(0f, 0.04f, 0f), new Vector3(2.5f, 0.08f, 0.1f), dark);
            var motion = mount.AddComponent<LedGiSampleSetMotion>();
            motion.louver = screen.transform;
            motion.props = false;
        }
        AddLouver("LouverLeft", -8.6f, 0f);
        AddLouver("LouverRight", 8.6f, 180f);

        // Performers and their instruments as individual objects, so they can be moved by hand.
        var performers = new GameObject("Performers");
        performers.transform.SetParent(rootGo.transform);
        Vector3[] performerSpots =
        {
            new Vector3(0f, ShowRunwayTop, smallZ), new Vector3(0f, ShowDeckTop, 34.5f), new Vector3(-5f, ShowDeckTop, 36f),
            new Vector3(5f, ShowDeckTop, 36f), new Vector3(-9f, ShowDeckTop + 0.4f, 43.2f), new Vector3(9f, ShowDeckTop + 0.4f, 43.2f),
            new Vector3(0f, ShowDeckTop + 0.6f, 44.4f),
        };
        foreach (Vector3 spot in performerSpots)
            MakePrimitive(performers, "Person", PrimitiveType.Capsule, spot + new Vector3(0f, 0.85f, 0f), new Vector3(0.45f, 0.85f, 0.45f), white);
        // drum kit on the centre riser
        var drumBase = new Vector3(0f, ShowDeckTop + 0.6f, 43f);
        MakePrimitive(performers, "Kick", PrimitiveType.Cylinder, drumBase + new Vector3(0f, 0.35f, 0f), new Vector3(0.7f, 0.22f, 0.7f), whiteGloss);
        performers.transform.GetChild(performers.transform.childCount - 1).rotation = Quaternion.Euler(90f, 0f, 0f);
        MakePrimitive(performers, "Tom", PrimitiveType.Cylinder, drumBase + new Vector3(-0.75f, 0.75f, 0.3f), new Vector3(0.42f, 0.14f, 0.42f), whiteGloss);
        MakePrimitive(performers, "Tom", PrimitiveType.Cylinder, drumBase + new Vector3(0.75f, 0.75f, 0.3f), new Vector3(0.42f, 0.14f, 0.42f), whiteGloss);
        MakePrimitive(performers, "Cymbal", PrimitiveType.Cylinder, drumBase + new Vector3(-1.2f, 1.4f, 0.5f), new Vector3(0.55f, 0.01f, 0.55f), gold);
        MakePrimitive(performers, "Cymbal", PrimitiveType.Cylinder, drumBase + new Vector3(1.2f, 1.45f, 0.5f), new Vector3(0.6f, 0.01f, 0.6f), gold);
        foreach (Collider c in performers.GetComponentsInChildren<Collider>())
            Object.DestroyImmediate(c);

        // A mirror-like ball and a gold one hanging over the audience: the specular term follows the colors of the panels.
        var balls = new GameObject("Balls");
        balls.transform.SetParent(rootGo.transform);
        for (int i = 0; i < 2; i++)
        {
            var centre = new Vector3(i == 0 ? -16f : 16f, 12.5f, 24f);
            MakePrimitive(balls, i == 0 ? "BallMetal" : "BallGold", PrimitiveType.Sphere, centre, Vector3.one * 2.4f, i == 0 ? metal : gold);
            SetBox(balls, "Wire", new Vector3(centre.x, (centre.y + 1.2f + ShowHeight) * 0.5f, centre.z),
                new Vector3(0.05f, ShowHeight - centre.y - 1.2f, 0.05f), dark);
        }
        foreach (Collider c in balls.GetComponentsInChildren<Collider>())
            Object.DestroyImmediate(c);

        // Audience: standing on the floor (the runway, the small stage and the mixing position stay clear) and in the stands.
        var random = new System.Random(2468);
        var spots = new List<Vector3>(seats);
        for (float z = floorBack + 1.5f; z < barrierZ - 0.6f; z += 1.0f)
        {
            for (float x = -floorHalfWidth + 1.2f; x < floorHalfWidth - 1.2f; x += 0.9f)
            {
                bool runway = Mathf.Abs(x) < laneX + 0.5f && z > smallBack;
                bool small = Mathf.Abs(x) < aroundX + 0.5f && z > smallFront - 1.8f && z < smallBack + 1.8f;
                bool mix = Mathf.Abs(x) < 4.8f && Mathf.Abs(z - mixZ) < 3.8f;
                if (runway || small || mix)
                    continue;
                spots.Add(new Vector3(x + ((float)random.NextDouble() - 0.5f) * 0.4f, 0f, z + ((float)random.NextDouble() - 0.5f) * 0.4f));
            }
        }
        var crowd = new GameObject("Audience");
        crowd.transform.SetParent(rootGo.transform);
        int people = ShowCrowd(crowd, spots, new[] { gray, gray, dark }, random, Root + "/Baked/LedGiSampleShowCrowd.asset");

        // Regular URP lights: spot lights with shadows on the performers (two from the front truss, one from the catwalk).
        var lights = new GameObject("Lights");
        lights.transform.SetParent(rootGo.transform);
        Light AddSpot(string name, Vector3 position, Vector3 target, float intensity, float angle)
        {
            var go = new GameObject(name);
            go.transform.SetParent(lights.transform);
            go.transform.position = position;
            go.transform.LookAt(target);
            var light = go.AddComponent<Light>();
            light.type = LightType.Spot;
            light.color = new Color(1f, 0.86f, 0.66f);
            light.intensity = intensity;
            light.range = (target - position).magnitude * 1.6f;
            light.spotAngle = angle;
            light.innerSpotAngle = angle * 0.75f;
            light.shadows = LightShadows.Hard;
            return light;
        }
        Light spotLeft = AddSpot("SpotLeft", new Vector3(-13f, roofY - 1.7f, roofFront - 1f), new Vector3(3f, ShowDeckTop + 0.9f, 35.5f), 600f, 34f);
        Light spotRight = AddSpot("SpotRight", new Vector3(13f, roofY - 1.7f, roofFront - 1f), new Vector3(-3f, ShowDeckTop + 0.9f, 35.5f), 600f, 34f);
        Light spotSmall = AddSpot("SpotSmallStage", new Vector3(0f, 19.8f, -10f), new Vector3(0f, ShowRunwayTop + 0.9f, smallZ), 1400f, 14f);

        // Boards, balls and beams flying between the audience and the grille, through the shafts (play mode).
        var flyersGo = new GameObject("Flyers");
        flyersGo.transform.SetParent(rootGo.transform);
        var flyers = flyersGo.AddComponent<LedGiSampleFlyers>();
        flyers.count = 10;
        flyers.center = new Vector3(0f, 8.5f, 4f);
        flyers.extent = new Vector3(17f, 3.5f, 18f);
        flyers.size = 1f;
        flyers.speed = 0.8f;
        flyers.materials = new[] { whiteGloss, metal, gold, white };

        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.01f, 0.01f, 0.01f);
        RenderSettings.skybox = null;
        RenderSettings.reflectionIntensity = 0f;

        // Bloom, so the panels and the bars glow.
        var volumeGo = new GameObject("Global Volume");
        var volume = volumeGo.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.sharedProfile = ShowVolumeProfile();

        // Camera in the top rows of the back stand, facing the stage (the view from the upper seats).
        var camGo = new GameObject("Camera");
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.transform.position = new Vector3(0f, 12f, -46.5f);
        cam.transform.LookAt(new Vector3(0f, 7f, 40f));
        cam.fieldOfView = 34f;
        cam.farClipPlane = 300f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.allowHDR = true;
        cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;

        var job = new BakeJob
        {
            volumeMin = stage.volumeMin, volumeSize = stage.volumeSize, volumeResolution = stage.volumeResolution,
            tilesX = stage.tilesX, tilesY = stage.tilesY, weightColumns = stage.weightColumns, occlusion = false,
            mirrorBehindPanels = true, writeGeometricF = false,
            ledOrigins = stage.panels.ConvertAll(p => p.origin).ToArray(),
            ledAxesX = stage.panels.ConvertAll(p => p.axisX).ToArray(),
            ledAxesY = stage.panels.ConvertAll(p => p.axisY).ToArray(),
            ledNormals = stage.panels.ConvertAll(p => p.normal).ToArray(),
        };
        string bakeInfo = Bake(job, "Show");
        stage.weights = job.weights;
        stage.enabled = true;
        // The bars name their baked assets after the scene, so it has to be saved before they are added.
        EditorSceneManager.SaveScene(scene, scenePath);

        // LED bars: 26 bars of 8 segments (the bar weights grow with segments x voxels, so the count is kept low).
        LedGiSampleBars bars = BeginStageBars(stage);
        bars.segmentsPerBar = 8;
        bars.barRadius = 0.06f;
        bars.intensity = 150f;
        bars.patternMode = 2;
        void AddBar(Vector3 a, Vector3 b) => bars.bars.Add(new LedGiSampleBars.Bar { start = a, end = b });
        for (int i = 0; i < 2; i++)
        {
            float sx = i == 0 ? -1f : 1f;
            // up the front towers
            AddBar(new Vector3(sx * towerX, 3f, roofFront - 0.65f), new Vector3(sx * towerX, roofY - 0.8f, roofFront - 0.65f));
            // along the front of the roof
            AddBar(new Vector3(sx * 20f, roofY + 0.7f, roofFront - 0.6f), new Vector3(sx * 10.2f, roofY + 0.7f, roofFront - 0.6f));
            AddBar(new Vector3(sx * 9.8f, roofY + 0.7f, roofFront - 0.6f), new Vector3(sx * 0.2f, roofY + 0.7f, roofFront - 0.6f));
            // along the runway and the sides of the small stage (the pulses of the pattern run along them towards the stage)
            AddBar(new Vector3(sx * (runwayWidth * 0.5f + 0.05f), ShowRunwayTop - 0.15f, smallBack + 0.2f),
                new Vector3(sx * (runwayWidth * 0.5f + 0.05f), ShowRunwayTop - 0.15f, ShowDeckFront - 0.2f));
            AddBar(new Vector3(sx * (smallWidth * 0.5f + 0.05f), ShowRunwayTop - 0.15f, smallFront), new Vector3(sx * (smallWidth * 0.5f + 0.05f), ShowRunwayTop - 0.15f, smallBack));
            // along the front edge of the side stands
            for (int k = 0; k < 4; k++)
            {
                float z0 = floorBack + 0.6f + k * 15.6f;
                AddBar(new Vector3(sx * (floorHalfWidth - 0.1f), standBase - 0.2f, z0), new Vector3(sx * (floorHalfWidth - 0.1f), standBase - 0.2f, z0 + 15f));
            }
            // chevrons under the ceiling above the audience, pointing at the stage
            for (int k = 0; k < 3; k++)
            {
                float z0 = -46f + k * 19f;
                AddBar(new Vector3(sx * 17f, 20.4f, z0), new Vector3(sx * 2f, 20.4f, z0 + 8f));
            }
        }
        // front and back edges of the small stage
        AddBar(new Vector3(-smallWidth * 0.5f, ShowRunwayTop - 0.15f, smallFront - 0.05f), new Vector3(smallWidth * 0.5f, ShowRunwayTop - 0.15f, smallFront - 0.05f));
        AddBar(new Vector3(-smallWidth * 0.5f, ShowRunwayTop - 0.15f, smallBack + 0.05f), new Vector3(-runwayWidth * 0.5f, ShowRunwayTop - 0.15f, smallBack + 0.05f));
        string barsInfo = FinishStageBars(bars);

        // Turns in play mode: all panels, then each panel alone (with all of them lit the shafts of one panel drown in
        // the haze of the others).
        var turns = rootGo.AddComponent<LedGiSampleShowTurns>();
        turns.stage = stage;
        turns.bars = bars;
        turns.lights = new[] { spotLeft, spotRight, spotSmall };

        EditorSceneManager.SaveScene(scene, scenePath);
        AssetDatabase.SaveAssets();
        return "built show: panels=" + stage.panels.Count + " people=" + people + " set boxes=" + set.Count + "\n" + bakeInfo + "\n" + barsInfo;
    }

    /// <summary>
    /// Merges the audience into one mesh per material (the low-polygon person of the arena scene) and saves them in one asset.
    /// </summary>
    private static int ShowCrowd(GameObject parent, List<Vector3> spots, Material[] materials, System.Random random, string assetPath)
    {
        AssetDatabase.DeleteAsset(assetPath);
        ArenaPersonMesh(out Vector3[] personVertices, out Vector3[] personNormals, out int[] personTriangles);
        var groups = new List<Vector3>[materials.Length];
        for (int g = 0; g < groups.Length; g++)
            groups[g] = new List<Vector3>();
        foreach (Vector3 spot in spots)
            groups[random.Next(materials.Length)].Add(spot);

        Object mainAsset = null;
        for (int g = 0; g < groups.Length; g++)
        {
            int count = groups[g].Count;
            if (count == 0)
                continue;
            var vertices = new Vector3[count * personVertices.Length];
            var normals = new Vector3[vertices.Length];
            var triangles = new int[count * personTriangles.Length];
            for (int n = 0; n < count; n++)
            {
                float height = 0.92f + (float)random.NextDouble() * 0.16f; // 1.56 .. 1.84 m
                int v0 = n * personVertices.Length;
                for (int v = 0; v < personVertices.Length; v++)
                {
                    Vector3 p = personVertices[v];
                    vertices[v0 + v] = groups[g][n] + new Vector3(p.x, p.y * height, p.z);
                    normals[v0 + v] = personNormals[v];
                }
                int t0 = n * personTriangles.Length;
                for (int t = 0; t < personTriangles.Length; t++)
                    triangles[t0 + t] = v0 + personTriangles[t];
            }
            var mesh = new Mesh { name = "Crowd_" + materials[g].name + "_" + g, indexFormat = IndexFormat.UInt32 };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            if (mainAsset == null)
            {
                AssetDatabase.CreateAsset(mesh, assetPath);
                mainAsset = mesh;
            }
            else
                AssetDatabase.AddObjectToAsset(mesh, assetPath);

            var go = new GameObject(mesh.name);
            go.transform.SetParent(parent.transform);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = materials[g];
        }
        return spots.Count;
    }

    /// <summary>The show scene's post-processing profile (bloom and a light vignette). An existing one is kept as it is.</summary>
    private static VolumeProfile ShowVolumeProfile()
    {
        const string folder = Root + "/Scenes/LedGiSampleShow";
        const string path = folder + "/Global Volume Profile.asset";
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
        if (profile != null)
            return profile;
        if (!AssetDatabase.IsValidFolder(folder))
            AssetDatabase.CreateFolder(Root + "/Scenes", "LedGiSampleShow");
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        AssetDatabase.CreateAsset(profile, path);

        var bloom = profile.Add<Bloom>();
        bloom.threshold.Override(1f);
        bloom.intensity.Override(0.8f);
        bloom.scatter.Override(0.7f);
        var vignette = profile.Add<Vignette>();
        vignette.intensity.Override(0.25f);
        vignette.smoothness.Override(0.35f);
        foreach (VolumeComponent component in profile.components)
        {
            component.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(component, profile);
        }
        EditorUtility.SetDirty(profile);
        return profile;
    }
}
