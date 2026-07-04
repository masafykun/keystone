using System.Collections.Generic;
using UnityEngine;

// KEYSTONE — 3D slingshot DEMOLITION where you don't smash everything, you drop the ONE block that
// holds it all up. ONE control: DRAG BACK & RELEASE (or ARROWS + SPACE / touch). A dotted arc shows
// your shot. Each level is a tall totem-tower balanced on a glowing amber KEYSTONE (its structural
// "neck"). A golden CROWN gem sits at the very summit — armored, you can't score it directly. The
// skill: read the structure, land a hard hit on the KEYSTONE, and let real gravity BUCKLE the tower
// so the CROWN comes crashing all the way to the ground and SHATTERS = level clear. The more of the
// tower that topples from one keystone break, the bigger your COLLAPSE combo. Limited balls — a clean
// one-shot topple is worth the most. Levels grow taller (crown falls farther), necks toughen, and
// shield BRICKS get bolted in front of the keystone so you must break through to reach it.
//
// Distinct from the studio's other 3D slingshot cores (sling-smash = knock crystals OFF the edge,
// chain-blast = TNT explosion chains, carom-crash = bank/ricochet multiplier): here the fantasy is
// STRUCTURAL COLLAPSE / engineering demolition — one precise load-bearing hit, gravity does the rest.
//
// Built entirely from code (CreatePrimitive) so it renders & simulates reliably in WebGL with engine
// stripping DISABLED (see AutoBuilder). Uses ONLY Box/Sphere colliders that ship with primitives —
// never MeshCollider (the coin-cruiser WebGL killer). Real Rigidbody physics drives the toppling; the
// rest (preview dots, debris) is collider-free. Coexists with Juice & AutoShot.
public class Keystone : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        Application.runInBackground = true;
        var go = new GameObject("__Keystone");
        go.AddComponent<Keystone>();
        DontDestroyOnLoad(go);
    }

    // ---- scene refs ----
    Transform cam; Camera camComp;
    Transform pouch, band0, band1;
    Vector3 pouchRest;
    TextMesh hudScore, hudBest, hudLevel, hudBalls, hudGoal, hudHint, comboText, bannerText, dbg;

    readonly List<KBlock> blocks = new List<KBlock>();
    readonly List<Transform> dots = new List<Transform>();
    KProjectile activeProj;
    KBlock crown;
    Vector3 crownStart;

    // ---- state ----
    enum State { Idle, Flying, Collapsing, Cleared, GameOver }
    State state = State.Idle;
    int score, best, level = 1, balls, keystonesLeft;
    int combo; float comboFlash, bannerTimer, clearTimer, collapseTimer, settleTimer;
    int collapseCount;
    bool aiming; Vector2 dragStart; Vector3 lastVel; float lastSpeed01, lastYaw;
    bool attract = true, started; float attractTimer;
    bool shotToppled;          // did the CURRENT shot break a keystone? (for CLEAN TOPPLE bonus)
    int shotsThisLevel;
    float aspect = 1.78f, hudScale = 1f, halfH, halfW;

    // key aim (arrows) fallback
    float aimPow = 0.6f, aimYaw = 0f;

    // ---- tuning ----
    const float TOWER_Z = 6.2f;
    static readonly Vector3 LAUNCH = new Vector3(0f, 2.45f, -2.2f);
    const float MAXDRAG = 260f;
    const float MINSPEED = 8f, MAXSPEED = 22f;
    const float MAXYAW = 40f;
    float towerTopY = 6f;
    const float KILL_Y = -3.4f;
    const float GROUND_Y = 1.7f;     // crown at/below here (after falling from its perch) = grounded
    const float HUD_Z = 6.5f;
    const int DOT_COUNT = 24;

    bool showDbg; int dbgKnocks, dbgBreaks;

    Material steelMat, steelMat2, brickMat, keyMat, crownMat, crownCore, platMat, edgeMat,
             ballMat, ballCore, bandMat, postMat, dotMat, dotMatFar, debrisMat;

    // ===================================================================== boot
    void Start()
    {
        foreach (var c in FindObjectsByType<Camera>(FindObjectsSortMode.None)) Destroy(c.gameObject);
        foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None)) Destroy(l.gameObject);
        // remove any stray default primitives baked into the built scene
        foreach (var mf in FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
            if (mf.gameObject.name == "Cube" || mf.gameObject.name == "Sphere") Destroy(mf.gameObject);

        best = PlayerPrefs.GetInt("keystone_best", 0);

        Physics.gravity = new Vector3(0f, -24f, 0f);
        Physics.defaultSolverIterations = 14;

        BuildMaterials();
        BuildWorld();
        BuildCamera();
        BuildSling();
        BuildHud();
        BuildDots();

        level = 1; score = 0;
        BuildLevel();
        attractTimer = 1.1f;
    }

    // ===================================================================== materials
    static Material Mat(Color c, float metal = 0f, float smooth = 0.25f, bool emi = false, float ei = 0.8f)
    {
        var sh = Shader.Find("Universal Render Pipeline/Lit"); if (sh == null) sh = Shader.Find("Standard");
        var m = new Material(sh);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
        if (emi && m.HasProperty("_EmissionColor")) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", c * ei); }
        return m;
    }

    void BuildMaterials()
    {
        steelMat   = Mat(new Color(0.46f, 0.52f, 0.60f), 0.55f, 0.45f);
        steelMat2  = Mat(new Color(0.38f, 0.44f, 0.53f), 0.55f, 0.42f);
        brickMat   = Mat(new Color(0.60f, 0.30f, 0.26f), 0.05f, 0.20f);
        keyMat     = Mat(new Color(1.00f, 0.70f, 0.12f), 0.1f, 0.6f, true, 1.6f);
        crownMat   = Mat(new Color(1.00f, 0.82f, 0.24f), 0.85f, 0.85f, true, 1.2f);
        crownCore  = Mat(new Color(1.00f, 0.95f, 0.55f), 0.2f, 0.9f, true, 2.2f);
        platMat    = Mat(new Color(0.20f, 0.26f, 0.34f), 0.1f, 0.25f);
        edgeMat    = Mat(new Color(0.30f, 0.85f, 1.00f), 0f, 0.5f, true, 1.0f);
        ballMat    = Mat(new Color(0.90f, 0.94f, 1.00f), 0.7f, 0.9f);
        ballCore   = Mat(new Color(0.35f, 0.85f, 1.00f), 0f, 0.7f, true, 1.6f);
        bandMat    = Mat(new Color(0.50f, 0.16f, 0.14f), 0f, 0.3f);
        postMat    = Mat(new Color(0.32f, 0.24f, 0.18f), 0f, 0.25f);
        dotMat     = Mat(new Color(0.55f, 1.00f, 0.85f), 0f, 0.5f, true, 1.2f);
        dotMatFar  = Mat(new Color(1.00f, 0.60f, 0.40f), 0f, 0.5f, true, 1.0f);
        debrisMat  = Mat(new Color(1.00f, 0.62f, 0.14f), 0.1f, 0.5f, true, 1.0f);
    }

    // ===================================================================== world
    static GameObject Prim(PrimitiveType pt, Vector3 pos, Vector3 scale, Material m, bool keepCollider)
    {
        var g = GameObject.CreatePrimitive(pt);
        if (!keepCollider) { var c = g.GetComponent<Collider>(); if (c) Destroy(c); }
        g.transform.position = pos; g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = m;
        return g;
    }

    void BuildWorld()
    {
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = new Color(1.0f, 0.95f, 0.84f);
        sun.intensity = 1.2f;
        sun.transform.rotation = Quaternion.Euler(48f, 32f, 0f);
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.65f;

        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor     = new Color(0.50f, 0.60f, 0.78f);
        RenderSettings.ambientEquatorColor = new Color(0.36f, 0.40f, 0.48f);
        RenderSettings.ambientGroundColor  = new Color(0.16f, 0.18f, 0.22f);

        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(0.55f, 0.66f, 0.82f);
        RenderSettings.fogStartDistance = 30f;
        RenderSettings.fogEndDistance = 100f;

        var plat = Prim(PrimitiveType.Cube, new Vector3(0f, -0.5f, TOWER_Z - 0.3f), new Vector3(12f, 1f, 15f), platMat, true);
        plat.name = "Platform";
        var pm = new PhysicsMaterial { dynamicFriction = 0.75f, staticFriction = 0.85f, bounciness = 0.02f };
        plat.GetComponent<Collider>().material = pm;

        for (int s = -1; s <= 1; s += 2)
            Prim(PrimitiveType.Cube, new Vector3(s * 6f, 0.02f, TOWER_Z - 0.3f), new Vector3(0.16f, 0.06f, 15f), edgeMat, false);
        Prim(PrimitiveType.Cube, new Vector3(0f, 0.02f, TOWER_Z + 7f), new Vector3(12f, 0.06f, 0.16f), edgeMat, false);
        Prim(PrimitiveType.Cube, new Vector3(0f, 0.02f, TOWER_Z - 7.8f), new Vector3(12f, 0.06f, 0.16f), edgeMat, false);

        for (int i = 0; i < 7; i++)
        {
            float x = (i - 3f) * 10f;
            Prim(PrimitiveType.Cube, new Vector3(x, 4f, TOWER_Z + 42f + (i % 2) * 7f),
                 new Vector3(3.2f, 9f + (i % 3) * 3.5f, 3.2f),
                 Mat(new Color(0.26f, 0.32f, 0.44f), 0f, 0.1f), false);
        }
    }

    void BuildCamera()
    {
        var cgo = new GameObject("MainCamera"); cgo.tag = "MainCamera";
        camComp = cgo.AddComponent<Camera>();
        camComp.clearFlags = CameraClearFlags.SolidColor;
        camComp.backgroundColor = new Color(0.60f, 0.72f, 0.90f);
        camComp.fieldOfView = 52f;
        camComp.farClipPlane = 240f;
        cgo.AddComponent<AudioListener>();
        cam = cgo.transform;
        cam.position = new Vector3(0f, 6.6f, -12.5f);
        cam.rotation = Quaternion.LookRotation(new Vector3(0f, 3.0f, TOWER_Z) - cam.position, Vector3.up);
    }

    void BuildSling()
    {
        for (int s = -1; s <= 1; s += 2)
            Prim(PrimitiveType.Cube, new Vector3(s * 0.65f, 1.0f, LAUNCH.z - 0.1f), new Vector3(0.22f, 2.0f, 0.22f), postMat, false);
        pouchRest = LAUNCH;
        var p = Prim(PrimitiveType.Sphere, pouchRest, Vector3.one * 0.5f, ballMat, false);
        p.name = "Pouch"; pouch = p.transform;
        Prim(PrimitiveType.Sphere, Vector3.zero, Vector3.one * 0.55f, ballCore, false).transform.SetParent(pouch, false);

        band0 = MakeBand(); band1 = MakeBand();
        UpdateBands();
    }

    Transform MakeBand() { return Prim(PrimitiveType.Cube, Vector3.zero, new Vector3(0.06f, 0.06f, 1f), bandMat, false).transform; }

    void UpdateBands()
    {
        if (band0 == null) return;
        PlaceBand(band0, new Vector3(-0.65f, 1.95f, LAUNCH.z - 0.1f), pouch.position);
        PlaceBand(band1, new Vector3( 0.65f, 1.95f, LAUNCH.z - 0.1f), pouch.position);
    }

    void PlaceBand(Transform b, Vector3 a, Vector3 c)
    {
        Vector3 mid = (a + c) * 0.5f; float len = (c - a).magnitude;
        b.position = mid;
        b.rotation = Quaternion.LookRotation((c - a).normalized, Vector3.up);
        b.localScale = new Vector3(0.06f, 0.06f, Mathf.Max(0.01f, len));
    }

    // ===================================================================== HUD
    TextMesh MakeText(float size, Color c, TextAnchor anchor)
    {
        var t = new GameObject("T").AddComponent<TextMesh>();
        t.fontSize = 96; t.characterSize = size; t.color = c; t.anchor = anchor;
        t.alignment = TextAlignment.Center;
        t.transform.SetParent(cam, false);
        t.transform.localRotation = Quaternion.identity;
        return t;
    }

    void BuildHud()
    {
        hudScore   = MakeText(0.085f, Color.white, TextAnchor.UpperLeft);
        hudBest    = MakeText(0.05f,  new Color(1f, 0.92f, 0.7f), TextAnchor.UpperRight);
        hudLevel   = MakeText(0.05f,  new Color(0.7f, 0.95f, 1f), TextAnchor.UpperRight);
        hudBalls   = MakeText(0.075f, new Color(0.6f, 0.9f, 1f), TextAnchor.LowerLeft);
        hudGoal    = MakeText(0.055f, new Color(1f, 0.75f, 0.25f), TextAnchor.LowerRight);
        hudHint    = MakeText(0.052f, new Color(1f, 1f, 0.92f), TextAnchor.MiddleCenter);
        comboText  = MakeText(0.1f,   new Color(1f, 0.7f, 0.25f), TextAnchor.MiddleCenter);
        bannerText = MakeText(0.12f,  Color.white, TextAnchor.MiddleCenter);
        dbg        = MakeText(0.04f,  new Color(0.7f, 1f, 0.7f), TextAnchor.LowerLeft);
        dbg.gameObject.SetActive(false);
        comboText.text = ""; bannerText.text = "";
        AdjustHud();
    }

    void AdjustHud()
    {
        if (camComp == null) return;
        aspect = Mathf.Max(0.3f, camComp.aspect);
        halfH = HUD_Z * Mathf.Tan(camComp.fieldOfView * 0.5f * Mathf.Deg2Rad);
        halfW = halfH * aspect;
        hudScale = Mathf.Clamp(halfW / 6.0f, 0.16f, 1.3f);
        float ix = halfW * 0.95f, iy = halfH * 0.93f;

        hudScore.transform.localPosition = new Vector3(-ix, iy, HUD_Z);                    hudScore.characterSize = 0.085f * hudScale;
        hudBest.transform.localPosition  = new Vector3( ix, iy, HUD_Z);                    hudBest.characterSize  = 0.05f  * hudScale;
        hudLevel.transform.localPosition = new Vector3( ix, iy - 0.30f * halfH, HUD_Z);    hudLevel.characterSize = 0.05f  * hudScale;
        hudBalls.transform.localPosition = new Vector3(-ix, -iy, HUD_Z);                   hudBalls.characterSize = 0.075f * hudScale;
        hudGoal.transform.localPosition  = new Vector3( ix, -iy, HUD_Z);                   hudGoal.characterSize  = 0.055f * hudScale;
        hudHint.transform.localPosition  = new Vector3(0f, iy * 0.52f, HUD_Z);             hudHint.characterSize  = 0.052f * hudScale;
        dbg.transform.localPosition      = new Vector3(-ix, -iy * 0.4f, HUD_Z);            dbg.characterSize      = 0.04f  * hudScale;
        comboText.transform.localPosition = new Vector3(0f, halfH * 0.62f, HUD_Z);
        if (comboFlash <= 0f) comboText.characterSize = 0.062f * hudScale;
    }

    void RefreshHud()
    {
        if (hudScore) hudScore.text = "SCORE  " + score;
        if (hudBest)  hudBest.text  = "BEST  " + best;
        if (hudLevel) hudLevel.text = "TOWER  " + level;
        if (hudBalls) hudBalls.text = "BALLS  " + Mathf.Max(0, balls);
        if (hudGoal)  hudGoal.text  = keystonesLeft > 0 ? "KEYSTONE  ×" + keystonesLeft : "TOPPLE  THE  CROWN";
    }

    void SetHudVisible(bool v)
    {
        hudScore.gameObject.SetActive(v); hudBest.gameObject.SetActive(v);
        hudLevel.gameObject.SetActive(v); hudBalls.gameObject.SetActive(v);
        hudGoal.gameObject.SetActive(v);
    }

    void BuildDots()
    {
        for (int i = 0; i < DOT_COUNT; i++)
        {
            var d = Prim(PrimitiveType.Sphere, Vector3.zero, Vector3.one * 0.16f, dotMat, false);
            d.name = "dot"; d.SetActive(false);
            dots.Add(d.transform);
        }
    }

    // ===================================================================== level build
    void BuildLevel()
    {
        ClearBlocks();
        balls = 3 + Mathf.Min(level, 3);                   // 4..6 balls
        int baseLayers = 2;
        int upperLayers = 3 + Mathf.Min(level, 4);         // 4..7 — taller crown = bigger fall
        int necks = 1 + (level >= 4 ? 1 : 0);              // second neck from tower 4
        shotsThisLevel = 0;

        const float SZ = 0.98f, STEP = 1.0f;
        float[] xs = { -0.51f, 0.51f };
        float[] zs = { TOWER_Z - 0.51f, TOWER_Z + 0.51f };

        keystonesLeft = 0;
        int L = 0;                       // running layer index (bottom -> top)

        // section pattern: [base 2x2] (neck) [upper 2x2] (neck) [upper 2x2] ... then crown
        int sections = necks;            // number of neck+upper repeats above the base
        // --- base ---
        for (int r = 0; r < baseLayers; r++, L++)
        {
            float y = SZ * 0.5f + L * STEP;
            foreach (var x in xs) foreach (var z in zs) MakeBlock(new Vector3(x, y, z), Kind.Steel, SZ);
        }

        int perUpper = Mathf.Max(2, upperLayers / sections);
        for (int s = 0; s < sections; s++)
        {
            // neck: single narrow glowing keystone centred on the column
            float ny = SZ * 0.5f + L * STEP; L++;
            MakeBlock(new Vector3(0f, ny, TOWER_Z), Kind.Keystone, 0.82f);
            keystonesLeft++;

            // optional shield bricks bolted in FRONT of the neck (must break through) at higher towers
            if (level >= 2)
            {
                float bz = TOWER_Z - 0.85f;
                MakeBlock(new Vector3(-0.42f, ny, bz), Kind.Brick, 0.66f);
                MakeBlock(new Vector3( 0.42f, ny, bz), Kind.Brick, 0.66f);
                if (level >= 5) MakeBlock(new Vector3(0f, ny, bz), Kind.Brick, 0.66f);
            }

            // upper stack for this section (last section shorter to leave room but still tall)
            int rows = (s == sections - 1) ? perUpper + upperLayers % Mathf.Max(1, sections) : perUpper;
            for (int r = 0; r < rows; r++, L++)
            {
                float y = SZ * 0.5f + L * STEP;
                foreach (var x in xs) foreach (var z in zs) MakeBlock(new Vector3(x, y, z), Kind.Steel, SZ);
            }
        }

        // --- crown gem on the summit ---
        float cy = SZ * 0.5f + L * STEP + 0.15f;
        towerTopY = cy + 0.6f;
        crown = MakeCrown(new Vector3(0f, cy, TOWER_Z));
        crownStart = crown.transform.position;

        RefreshHud();
        if (!started)
            hudHint.text = "DRAG BACK & RELEASE\nknock out the amber KEYSTONE\nto topple the CROWN";
    }

    enum Kind { Steel, Keystone, Crown, Brick }

    KBlock MakeBlock(Vector3 pos, Kind kind, float sc)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = kind.ToString();
        g.transform.position = pos;
        g.transform.localScale = Vector3.one * sc;
        Material m = kind == Kind.Keystone ? keyMat
                   : kind == Kind.Brick    ? brickMat
                   : (Random.value < 0.5f ? steelMat : steelMat2);
        g.GetComponent<Renderer>().sharedMaterial = m;

        var rb = g.AddComponent<Rigidbody>();
        // heavy, low base = stable tower that resists brute-force toppling; the KEYSTONE is the real way down
        bool isBase = pos.y < 2.1f && kind == Kind.Steel;
        rb.mass = isBase ? 5.0f : kind == Kind.Keystone ? 1.0f : kind == Kind.Brick ? 0.7f : 2.2f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.maxDepenetrationVelocity = 3f;
        rb.sleepThreshold = 0.06f;

        var pm = new PhysicsMaterial { dynamicFriction = 0.7f, staticFriction = 0.8f, bounciness = 0.02f,
            frictionCombine = PhysicsMaterialCombine.Average, bounceCombine = PhysicsMaterialCombine.Minimum };
        g.GetComponent<Collider>().material = pm;

        var b = g.AddComponent<KBlock>();
        b.Init(this, kind, pos);
        blocks.Add(b);
        rb.Sleep();
        return b;
    }

    KBlock MakeCrown(Vector3 pos)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = "Crown";
        g.transform.position = pos;
        g.transform.rotation = Quaternion.Euler(0f, 45f, 45f);     // gem-like diamond silhouette
        g.transform.localScale = Vector3.one * 0.92f;
        g.GetComponent<Renderer>().sharedMaterial = crownMat;
        var core = Prim(PrimitiveType.Sphere, Vector3.zero, Vector3.one * 0.72f, crownCore, false);
        core.transform.SetParent(g.transform, false);

        var rb = g.AddComponent<Rigidbody>();
        rb.mass = 2.4f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.maxDepenetrationVelocity = 3f;
        rb.sleepThreshold = 0.06f;
        g.GetComponent<Collider>().material =
            new PhysicsMaterial { dynamicFriction = 0.5f, staticFriction = 0.55f, bounciness = 0.05f };

        var b = g.AddComponent<KBlock>();
        b.Init(this, Kind.Crown, pos);
        blocks.Add(b);
        rb.Sleep();
        return b;
    }

    void ClearBlocks()
    {
        foreach (var b in blocks) if (b) Destroy(b.gameObject);
        blocks.Clear();
        crown = null;
    }

    // ===================================================================== update / input
    void Update()
    {
        float dt = Time.deltaTime;
        if (Input.GetKeyDown(KeyCode.F1)) { showDbg = !showDbg; dbg.gameObject.SetActive(showDbg); }

        bool down = Input.GetMouseButtonDown(0);
        bool held = Input.GetMouseButton(0);
        bool up = Input.GetMouseButtonUp(0);
        Vector2 ptr = Input.mousePosition;
        for (int i = 0; i < Input.touchCount; i++)
        {
            var t = Input.GetTouch(i);
            if (t.phase == TouchPhase.Began) { down = true; ptr = t.position; }
            if (t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary) { held = true; ptr = t.position; }
            if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled) { up = true; ptr = t.position; }
        }

        bool keyFire = HandleKeyAim(dt);
        if (down || keyFire || Input.GetKeyDown(KeyCode.Space)) { attract = false; started = true; if (hudHint) hudHint.text = ""; }

        switch (state)
        {
            case State.Idle:
                HandleAimInput(down, held, up, ptr);
                if (keyFire) Launch(LaunchVel(aimPow, aimYaw));
                break;
            case State.Flying: break;
            case State.Collapsing:
                settleTimer -= dt;
                if (settleTimer <= 0f) ResolveCollapse();
                break;
            case State.Cleared:
                clearTimer -= dt;
                if (clearTimer <= 0f) { level++; BuildLevel(); ReturnToIdle(); bannerText.text = ""; }
                break;
            case State.GameOver:
                if (down || Input.GetKeyDown(KeyCode.R) || Input.GetKeyDown(KeyCode.Space)) RestartGame();
                break;
        }

        if (attract && state == State.Idle && activeProj == null)
        {
            attractTimer -= dt;
            if (attractTimer <= 0f) { AttractShoot(); attractTimer = 3.0f; }
        }

        UpdateProjectile(dt);
        CheckCrown();
        CullBlocks();
        UpdateCamera(dt);
        UpdatePouch(dt);
        TickHud(dt);
        if (collapseTimer > 0f) collapseTimer -= dt;
        if (combo > 0 && collapseTimer <= 0f && state != State.Flying) EndCombo();
        if (showDbg) UpdateDbg();
    }

    bool HandleKeyAim(float dt)
    {
        if (state != State.Idle) return false;
        float ax = (Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A) ? -1f : 0f)
                 + (Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D) ? 1f : 0f);
        float ay = (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.W) ? 1f : 0f)
                 + (Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.S) ? -1f : 0f);
        bool active = Mathf.Abs(ax) > 0f || Mathf.Abs(ay) > 0f;
        if (active && !aiming)
        {
            aimYaw = Mathf.Clamp(aimYaw + ax * 30f * dt, -MAXYAW, MAXYAW);
            aimPow = Mathf.Clamp(aimPow + ay * 0.5f * dt, 0.1f, 1f);
            lastSpeed01 = aimPow; lastYaw = aimYaw;
            ShowPreview(LaunchVel(aimPow, aimYaw));
            pouch.position = pouchRest + new Vector3(aimYaw / MAXYAW * 0.9f, -aimPow * 0.9f, -aimPow * 1.1f);
            UpdateBands();
        }
        return Input.GetKeyDown(KeyCode.Space) && !aiming;
    }

    void HandleAimInput(bool down, bool held, bool up, Vector2 ptr)
    {
        if (down) { aiming = true; dragStart = ptr; }
        if (aiming && (held || up))
        {
            Vector2 d = ptr - dragStart;
            float back = Mathf.Clamp(-d.y, 0f, MAXDRAG);
            float side = Mathf.Clamp(d.x, -MAXDRAG, MAXDRAG);
            float power01 = back / MAXDRAG;
            float yawDeg = (side / MAXDRAG) * MAXYAW;
            lastSpeed01 = power01; lastYaw = yawDeg;
            lastVel = LaunchVel(power01, yawDeg);

            pouch.position = pouchRest + new Vector3(side / MAXDRAG * 0.9f, -power01 * 0.9f, -power01 * 1.1f);
            UpdateBands();

            if (power01 > 0.06f) ShowPreview(lastVel); else HidePreview();

            if (up)
            {
                aiming = false;
                if (power01 > 0.08f) Launch(lastVel);
                else { pouch.position = pouchRest; UpdateBands(); HidePreview(); }
            }
        }
    }

    Vector3 LaunchVel(float power01, float yawDeg)
    {
        float speed = Mathf.Lerp(MINSPEED, MAXSPEED, power01);
        float pitch = Mathf.Lerp(33f, 17f, power01);
        Vector3 dir = Quaternion.Euler(-pitch, yawDeg, 0f) * Vector3.forward;
        return dir * speed;
    }

    void ShowPreview(Vector3 vel)
    {
        Vector3 p = pouchRest; Vector3 v = vel; float h = 0.05f;
        for (int i = 0; i < dots.Count; i++)
        {
            for (int s = 0; s < 4; s++) { p += v * h; v += Physics.gravity * h; }
            var d = dots[i];
            if (p.y < -1f) { d.gameObject.SetActive(false); continue; }
            d.gameObject.SetActive(true);
            d.position = p;
            float f = i / (float)dots.Count;
            d.localScale = Vector3.one * Mathf.Lerp(0.30f, 0.13f, f);
            d.GetComponent<Renderer>().sharedMaterial = f > 0.6f ? dotMatFar : dotMat;
        }
    }

    void HidePreview() { foreach (var d in dots) d.gameObject.SetActive(false); }

    void Launch(Vector3 vel)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        g.name = "Ball";
        g.transform.position = pouchRest;
        g.transform.localScale = Vector3.one * 0.72f;
        g.GetComponent<Renderer>().sharedMaterial = ballMat;
        Prim(PrimitiveType.Sphere, Vector3.zero, Vector3.one * 0.6f, ballCore, false).transform.SetParent(g.transform, false);

        var rb = g.AddComponent<Rigidbody>();
        rb.mass = 8f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.linearVelocity = vel;

        activeProj = g.AddComponent<KProjectile>();
        activeProj.Init(this);

        if (!attract) { balls--; shotsThisLevel++; }
        shotToppled = false;
        state = State.Flying;
        HidePreview();
        pouch.gameObject.SetActive(false);
        Juice.Blip(340f + lastSpeed01 * 220f, 0.09f, 0.45f);
        Juice.Shake(0.12f);
        RefreshHud();
    }

    void AttractShoot()
    {
        float power = 0.85f, yaw = Random.Range(-4f, 4f);
        // prefer the FASTEST (highest-power) shot that still enters the neck band => hard hit => keystone break
        for (float p = 0.9f; p >= 0.34f; p -= 0.03f)
            if (ArcHitsNeck(LaunchVel(p, yaw))) { power = p; break; }
        lastSpeed01 = power;
        Launch(LaunchVel(power, yaw));
    }

    bool ArcHitsNeck(Vector3 v)
    {
        // aim the demo at the lowest live keystone
        float ky = LowestKeystoneY();
        Vector3 p = pouchRest; float h = 0.02f;
        for (int i = 0; i < 400; i++)
        {
            p += v * h; v += Physics.gravity * h;
            if (p.z > TOWER_Z - 1.4f && p.z < TOWER_Z + 1.4f && Mathf.Abs(p.x) < 1.2f &&
                p.y > ky - 0.7f && p.y < ky + 0.7f) return true;
            if (p.y < -1f) break;
        }
        return false;
    }

    float LowestKeystoneY()
    {
        float y = 3f; bool any = false;
        foreach (var b in blocks)
            if (b && !b.dead && b.kind == (int)Kind.Keystone)
            { if (!any || b.transform.position.y < y) { y = b.transform.position.y; any = true; } }
        return any ? y : towerTopY * 0.4f;
    }

    // ===================================================================== projectile lifecycle
    void UpdateProjectile(float dt)
    {
        if (activeProj == null) return;
        if (activeProj.ShouldEnd())
        {
            Destroy(activeProj.gameObject);
            activeProj = null;
            OnShotResolved();
        }
    }

    void OnShotResolved()
    {
        if (state != State.Flying) return;
        if (CrownGrounded()) { CrownShatter(); return; }
        // always give the structure time to finish falling before judging the shot
        state = State.Collapsing;
        settleTimer = TowerMoving() ? 3.2f : 0.35f;
        pouch.gameObject.SetActive(false);
    }

    bool TowerMoving()
    {
        foreach (var b in blocks)
        {
            if (b == null || b.dead) continue;
            var rb = b.GetComponent<Rigidbody>();
            if (rb != null && !rb.IsSleeping() && rb.linearVelocity.magnitude > 1.2f) return true;
        }
        return false;
    }

    void ResolveCollapse()
    {
        if (state != State.Collapsing) return;
        if (CrownGrounded()) { CrownShatter(); return; }
        if (TowerMoving()) { settleTimer = 1.2f; return; }   // still falling — keep waiting
        pouch.gameObject.SetActive(true); pouch.position = pouchRest; UpdateBands();
        EndCombo();
        if (balls <= 0) GameOver(); else state = State.Idle;
    }

    void ReturnToIdle() { state = State.Idle; pouch.gameObject.SetActive(true); pouch.position = pouchRest; UpdateBands(); }

    bool CrownGrounded()
    {
        if (crown == null || crown.dead) return false;
        Vector3 p = crown.transform.position;
        return p.y < GROUND_Y || p.y < KILL_Y;
    }

    void CheckCrown()
    {
        if (crown == null || crown.dead) return;
        // a grounded crown is a win no matter how it got there (keystone break OR brute-force topple)
        if (state != State.Cleared && state != State.GameOver && CrownGrounded())
            CrownShatter();
    }

    // ===================================================================== scoring events (from KBlock)
    public void OnBlockKnocked(KBlock b)
    {
        dbgKnocks++;
        int gain = 15;
        if (collapseTimer > 0f) { collapseCount++; BumpCombo(); gain = 15 * Mathf.Max(1, combo); }
        score += gain;
        Juice.Pop(b.transform.position, new Color(0.7f, 0.8f, 0.95f), 5);
        RefreshHud();
    }

    public void OnKeystoneBreak(KBlock k, float impact)
    {
        if (k.dead) return;
        k.dead = true; dbgBreaks++;
        keystonesLeft = Mathf.Max(0, keystonesLeft - 1);
        shotToppled = true;
        score += 150; RefreshHud();

        Vector3 kp = k.transform.position;
        Juice.Score(kp);
        Juice.Pop(kp, new Color(1f, 0.7f, 0.15f), 18);
        Juice.Shake(0.35f);
        Juice.Blip(520f, 0.1f, 0.45f);
        SpawnDebris(kp, 7);
        FloatText("KEYSTONE!  +150", new Color(1f, 0.75f, 0.2f));

        // start the COLLAPSE combo window and BUCKLE the structure above
        collapseTimer = 3.0f; collapseCount = 0;
        Vector3 kick = new Vector3(Random.Range(-0.4f, 0.4f), 0.55f, 1f).normalized;
        foreach (var b in blocks)
        {
            if (b == null || b.dead) continue;
            var rb = b.GetComponent<Rigidbody>();
            if (rb == null) continue;
            float above = b.transform.position.y - kp.y;
            if (above > -0.2f && b.kind != (int)Kind.Keystone)
            {
                rb.WakeUp();
                float f = Mathf.Lerp(13f, 5f, Mathf.Clamp01(above / 6f));
                rb.AddForce(kick * f, ForceMode.Impulse);
                rb.AddExplosionForce(95f, kp, 4f, 0.7f, ForceMode.Impulse);
                rb.AddTorque(Random.insideUnitSphere * 6f, ForceMode.Impulse);
            }
        }
        blocks.Remove(k);
        Destroy(k.gameObject);
    }

    void CrownShatter()
    {
        if (crown == null || crown.dead || state == State.Cleared || state == State.GameOver) return;
        crown.dead = true;
        state = State.Cleared;

        float fell = Mathf.Max(0f, crownStart.y - crown.transform.position.y);
        Vector3 wp = crown.transform.position;
        bool clean = shotsThisLevel <= 1;
        int fallBonus = Mathf.RoundToInt(fell * 45f);
        int ballBonus = Mathf.Max(0, balls) * 250;
        int cleanBonus = clean ? 700 : 0;
        int collapseBonus = collapseCount * 40;
        int bonus = 800 + fallBonus + ballBonus + cleanBonus + collapseBonus;
        score += bonus;
        if (score > best) { best = score; PlayerPrefs.SetInt("keystone_best", best); PlayerPrefs.Save(); }

        Juice.Score(wp);
        Juice.Pop(wp, new Color(1f, 0.85f, 0.25f), 22);
        Juice.Pop(wp, new Color(1f, 1f, 0.7f), 14);
        Juice.Shake(0.55f);
        Juice.Blip(880f, 0.14f, 0.5f);
        SpawnDebris(wp, 12, new Color(1f, 0.85f, 0.3f));
        blocks.Remove(crown);
        Destroy(crown.gameObject); crown = null;

        bannerText.transform.localPosition = new Vector3(0, 0.22f * halfH, HUD_Z);
        bannerText.characterSize = 0.072f * hudScale; bannerText.color = new Color(1f, 0.85f, 0.35f);
        bannerText.text = (clean ? "CLEAN TOPPLE!" : "TOWER DOWN!") + "\nCROWN SHATTERED\n+" + bonus;
        RefreshHud();
        clearTimer = 2.3f;
    }

    void SpawnDebris(Vector3 pos, int n) { SpawnDebris(pos, n, new Color(1f, 0.62f, 0.14f)); }
    void SpawnDebris(Vector3 pos, int n, Color col)
    {
        for (int i = 0; i < n; i++)
        {
            var d = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var c = d.GetComponent<Collider>(); if (c) Destroy(c);
            d.transform.position = pos + Random.insideUnitSphere * 0.3f;
            d.transform.localScale = Vector3.one * Random.Range(0.12f, 0.26f);
            var mr = d.GetComponent<MeshRenderer>();
            mr.sharedMaterial = debrisMat;
            if (col != debrisMat.color) mr.material = Mat(col, 0.1f, 0.5f, true, 1.0f);
            d.AddComponent<KDebris>().Init(new Vector3(Random.Range(-4f, 4f), Random.Range(3f, 8f), Random.Range(-4f, 4f)));
        }
    }

    void BumpCombo()
    {
        combo++; collapseTimer = Mathf.Max(collapseTimer, 1.4f); comboFlash = 1f;
        if (combo >= 2) { comboText.text = "COLLAPSE ×" + combo; FlashCombo(); }
    }
    void EndCombo() { combo = 0; collapseCount = 0; if (comboText) comboText.text = ""; }
    void FlashCombo()
    {
        comboText.color = combo >= 8 ? new Color(1f, 0.4f, 0.3f)
                        : combo >= 4 ? new Color(1f, 0.7f, 0.2f)
                                     : new Color(1f, 0.85f, 0.4f);
    }

    void GameOver()
    {
        state = State.GameOver;
        bool nb = score >= best && score > 0;
        if (score > best) { best = score; PlayerPrefs.SetInt("keystone_best", best); PlayerPrefs.Save(); }
        Juice.Lose();
        hudHint.gameObject.SetActive(false);
        comboText.text = "";
        SetHudVisible(false);
        bannerText.transform.localPosition = new Vector3(0, 0, HUD_Z);
        bannerText.characterSize = 0.062f * hudScale; bannerText.color = Color.white;
        bannerText.text = "OUT OF BALLS\nTOWER STILL STANDS\n\nSCORE  " + score
                        + (nb ? "\nNEW BEST!" : "\nBEST  " + best)
                        + "\nREACHED TOWER " + level + "\n\nTAP TO TRY AGAIN";
    }

    void RestartGame()
    {
        bannerText.text = ""; comboText.text = ""; combo = 0; collapseTimer = 0f;
        hudHint.gameObject.SetActive(true); hudHint.text = "";
        SetHudVisible(true);
        level = 1; score = 0;
        BuildLevel(); ReturnToIdle();
    }

    void CullBlocks()
    {
        for (int i = blocks.Count - 1; i >= 0; i--)
        {
            var b = blocks[i];
            if (b == null) { blocks.RemoveAt(i); continue; }
            if (b.transform.position.y < KILL_Y)
            {
                if (b.kind == (int)Kind.Crown) { CrownShatter(); }
                else { blocks.RemoveAt(i); Destroy(b.gameObject); }
            }
        }
    }

    // ===================================================================== camera / pouch / hud
    void UpdateCamera(float dt)
    {
        if (cam == null) return;
        Vector3 look = new Vector3(0f, 3.0f, TOWER_Z);
        Vector3 wantPos = new Vector3(0f, 6.6f, -12.5f);

        if (state == State.Flying && activeProj != null)
        {
            Vector3 bp = activeProj.transform.position;
            look = Vector3.Lerp(look, new Vector3(bp.x * 0.5f, Mathf.Max(2f, bp.y), Mathf.Clamp(bp.z, -2f, TOWER_Z + 4f)), 0.55f);
            wantPos.x = Mathf.Clamp(bp.x * 0.25f, -3f, 3f);
        }
        else if (state == State.Collapsing && crown != null && !crown.dead)
        {
            Vector3 cp = crown.transform.position;
            look = Vector3.Lerp(look, new Vector3(cp.x * 0.5f, Mathf.Max(1.5f, cp.y), Mathf.Clamp(cp.z, 0f, TOWER_Z + 5f)), 0.5f);
        }

        cam.position = Vector3.Lerp(cam.position, wantPos, 1f - Mathf.Exp(-4f * dt));
        Quaternion q = Quaternion.LookRotation(look - cam.position, Vector3.up);
        cam.rotation = Quaternion.Slerp(cam.rotation, q, 1f - Mathf.Exp(-6f * dt));
        AdjustHud();
    }

    void UpdatePouch(float dt)
    {
        if (pouch == null || !pouch.gameObject.activeSelf) return;
        if (!aiming && state != State.Flying)
        {
            pouch.position = Vector3.Lerp(pouch.position, pouchRest, 1f - Mathf.Exp(-14f * dt));
            UpdateBands();
        }
    }

    void TickHud(float dt)
    {
        if (comboFlash > 0f)
        {
            comboFlash -= dt * 2.2f;
            if (comboText) comboText.characterSize = 0.062f * hudScale * (1f + Mathf.Max(0f, comboFlash) * 0.35f);
        }
        if (bannerTimer > 0f) { bannerTimer -= dt; if (bannerTimer <= 0f && state != State.GameOver && state != State.Cleared) bannerText.text = ""; }
        if (hudHint)
        {
            bool showHint = !started && state == State.Idle;
            if (hudHint.gameObject.activeSelf != showHint) hudHint.gameObject.SetActive(showHint);
            if (showHint)
            {
                float a = 0.55f + 0.45f * Mathf.Sin(Time.time * 4f);
                hudHint.color = new Color(1f, 1f, 0.92f, a);
            }
        }
    }

    void FloatText(string s, Color c)
    {
        if (state == State.Cleared || state == State.GameOver) return;
        bannerText.transform.localPosition = new Vector3(0, -halfH * 0.32f, HUD_Z);
        bannerText.characterSize = 0.095f * hudScale;
        bannerText.text = s; bannerText.color = c; bannerTimer = 0.9f;
    }

    void UpdateDbg()
    {
        dbg.text = string.Format(
            "state {0}  tower {1}  balls {2}\nscore {3}  best {4}  combo {5}\nkeys {6}  blocks {7}  collapse {8}\nknocks {9} breaks {10}  proj {11}\ncrownY {12:0.00}  pwr {13:0.00} yaw {14:0.0}\nfps {15:0}  asp {16:0.00}",
            state, level, balls, score, best, combo, keystonesLeft, blocks.Count, collapseCount,
            dbgKnocks, dbgBreaks, activeProj != null ? 1 : 0,
            crown != null ? crown.transform.position.y : -99f, lastSpeed01, lastYaw,
            1f / Mathf.Max(0.0001f, Time.smoothDeltaTime), aspect);
    }

    // for KBlock keystone pulse
    public float Pulse() { return 0.6f + 0.4f * Mathf.Sin(Time.time * 5f); }
}

// ---------------------------------------------------------------------------- a physics block
public class KBlock : MonoBehaviour
{
    Keystone game; public int kind; public bool dead;   // kind mirrors Keystone.Kind ints
    Vector3 startPos; bool knocked; Renderer rend; Material keyMatInstance;
    const int STEEL = 0, KEYSTONE = 1, CROWN = 2, BRICK = 3;

    public void Init(Keystone g, System.Enum k, Vector3 sp)
    {
        game = g; kind = System.Convert.ToInt32(k); startPos = sp;
        rend = GetComponent<Renderer>();
        if (kind == KEYSTONE) keyMatInstance = rend.material;   // instance so we can pulse emission
    }

    void OnCollisionEnter(Collision c)
    {
        if (dead) return;
        var pj = c.gameObject.GetComponent<KProjectile>();
        if (pj != null)
        {
            float impact = c.relativeVelocity.magnitude;
            if (kind == KEYSTONE && impact > 4.5f) { game.OnKeystoneBreak(this, impact); return; }
            if (impact > 4f) { Juice.Shake(Mathf.Min(0.4f, impact * 0.018f)); Juice.Blip(170f, 0.05f, 0.22f); }
        }
    }

    void Update()
    {
        if (dead) return;
        if (kind == KEYSTONE && keyMatInstance != null && keyMatInstance.HasProperty("_EmissionColor"))
        {
            float p = game.Pulse();
            keyMatInstance.SetColor("_EmissionColor", new Color(1f, 0.7f, 0.12f) * (1.1f + p * 0.9f));
        }
        float moved = (transform.position - startPos).magnitude;
        if (!knocked && moved > 1.2f && kind != CROWN)
        {
            knocked = true;
            game.OnBlockKnocked(this);
        }
    }
}

// ---------------------------------------------------------------------------- the launched ball
public class KProjectile : MonoBehaviour
{
    Keystone game; Rigidbody rb; float age; int contacts; float restTime;
    public void Init(Keystone g) { game = g; rb = GetComponent<Rigidbody>(); }

    void Update()
    {
        age += Time.deltaTime;
        if (rb != null && rb.linearVelocity.magnitude < 0.9f && age > 0.4f) restTime += Time.deltaTime;
        else restTime = 0f;
    }

    void OnCollisionEnter(Collision c)
    {
        contacts++;
        if (contacts == 1)
        {
            Juice.Shake(0.18f);
            Juice.Pop(c.GetContact(0).point, new Color(0.6f, 0.9f, 1f), 8);
            Juice.Blip(210f, 0.06f, 0.3f);
        }
    }

    public bool ShouldEnd()
    {
        if (transform.position.y < -3.4f) return true;
        if (age > 5.5f) return true;
        if (restTime > 0.7f && contacts > 0) return true;
        if (age > 2.4f && contacts == 0) return true;
        return false;
    }
}

// ---------------------------------------------------------------------------- collider-free debris
public class KDebris : MonoBehaviour
{
    Vector3 vel; float age, life = 1.3f; float spin;
    public void Init(Vector3 v) { vel = v; spin = Random.Range(-360f, 360f); }
    void Update()
    {
        float dt = Time.deltaTime; age += dt;
        vel += new Vector3(0f, -22f, 0f) * dt;
        transform.position += vel * dt;
        transform.Rotate(spin * dt, spin * dt * 0.7f, 0f);
        if (age >= life || transform.position.y < -4f) Destroy(gameObject);
    }
}
