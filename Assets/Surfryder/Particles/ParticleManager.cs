using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Every effect is a Particle System that lives under the Player and is switched on/off by game state.
/// Find-by-name: any Particle System under the Player whose name contains a keyword is used as-is.
///   Continuous (emit while the condition holds): spray, smoke, fire, steam, sparks
///   Bursts (Emit once per event):               splash (jump/landing), pickup (energy), explosion (game over)
/// A keyword with no emitter gets a built-in default. Use "Generate Editable Effects" (component menu) to
/// create all defaults under the Player in the scene so you can restyle or move them.
/// </summary>
public class ParticleManager : MonoBehaviour
{
    static ParticleManager instance;

    [Header("Thresholds")]
    [SerializeField, Range(0f, 1f)] float smokeAt = 0.5f;       // heat where smoke starts
    [SerializeField, Range(0f, 1f)] float fireAt = 0.85f;       // heat where fire starts
    [SerializeField, Range(0f, 1f)] float sparksBelow = 0.25f;  // energy where sparks start
    [SerializeField] float boostSprayBonus = 0.8f;              // extra spray while boosting

    static readonly string[] Keys = { "explosion", "splash", "pickup", "spray", "smoke", "fire", "steam", "sparks" };

    // A set of emitters for one effect. Rates are read from your authored Emission before it gets switched off.
    class Group
    {
        public readonly List<ParticleSystem> systems = new List<ParticleSystem>();
        readonly List<float> baseRates = new List<float>();
        readonly List<int> counts = new List<int>();
        bool on;
        float level = -1f;

        public void Add(ParticleSystem ps, int defaultCount)
        {
            var e = ps.emission;
            systems.Add(ps);
            baseRates.Add(e.rateOverTimeMultiplier);
            counts.Add(e.burstCount > 0 ? Mathf.RoundToInt(e.GetBurst(0).count.constant) : defaultCount);
        }

        // Toggle: on/off, with an optional strength that scales your authored rate.
        public void Set(bool enable, float k = 1f)
        {
            if (enable == on && Mathf.Abs(k - level) < 0.02f) return;
            on = enable;
            level = k;
            for (int i = 0; i < systems.Count; i++)
            {
                if (systems[i] == null) continue;
                var e = systems[i].emission;
                e.enabled = enable;
                if (enable) e.rateOverTimeMultiplier = baseRates[i] * k;
            }
        }

        // One-shot: emit your Burst count (or the default), scaled.
        public void Burst(float scale)
        {
            for (int i = 0; i < systems.Count; i++)
                if (systems[i] != null) systems[i].Emit(Mathf.Max(1, Mathf.RoundToInt(counts[i] * scale)));
        }
    }

    readonly Dictionary<string, Group> groups = new Dictionary<string, Group>();
    readonly List<ParticleSystem> all = new List<ParticleSystem>();
    readonly List<ParticleSystem> built = new List<ParticleSystem>();   // defaults made by Generate (editor)
    Player player;
    float lastVx = float.NaN, lastVz = float.NaN;
    bool dead;

    // --- Auto-create in any scene that has a Player -----------------------------------
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded += (scene, mode) => TryCreate();
        TryCreate();
    }

    static void TryCreate()
    {
        if (FindFirstObjectByType<Player>() == null) return;
        if (FindFirstObjectByType<ParticleManager>() != null) return;
        new GameObject("ParticleManager").AddComponent<ParticleManager>();
    }

    // --- Public API (pos is unused: emitters sit where you put them under the Player) ---
    public static void Splash(Vector3 pos, float strength)
    {
        if (instance != null && !instance.dead) instance.Run("splash", Mathf.Lerp(0.4f, 1.6f, Mathf.Clamp01(strength)));
    }

    public static void SparkBurst(Vector3 pos)
    {
        if (instance != null && !instance.dead) instance.Run("pickup", 1f);
    }

    public static void Explosion(Vector3 pos)
    {
        if (instance == null || instance.dead) return;
        instance.dead = true;   // stops continuous effects and freezes the world drift
        foreach (var k in Keys) if (instance.groups.TryGetValue(k, out var g) && k != "explosion" && k != "splash" && k != "pickup") g.Set(false);
        instance.Run("explosion", 1f);
    }

    void Run(string key, float scale)
    {
        if (groups.TryGetValue(key, out var g)) g.Burst(scale);
    }

    // --- Setup -------------------------------------------------------------------------
    void Awake() { instance = this; }
    void OnDestroy() { if (instance == this) instance = null; }

    void Setup()
    {
        foreach (var k in Keys) groups[k] = new Group();

        foreach (var ps in player.GetComponentsInChildren<ParticleSystem>(true))
        {
            string key = Classify(ps.name);
            if (key != null) Register(key, ps, 20);
        }

        foreach (var k in Keys)
            if (groups[k].systems.Count == 0) Build(k, player.transform, true);
    }

    static string Classify(string name)
    {
        string n = name.ToLowerInvariant();
        foreach (var k in Keys) if (n.Contains(k)) return k;   // first match wins (Keys is ordered)
        return null;
    }

    // Takes over a Particle System: world space (stays behind as the world scrolls), drift on, emission off until triggered.
    void Register(string key, ParticleSystem ps, int defaultCount)
    {
        groups[key].Add(ps, defaultCount);
        all.Add(ps);

        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.playOnAwake = false;
        var vol = ps.velocityOverLifetime;
        vol.enabled = true;
        vol.space = ParticleSystemSimulationSpace.World;
        var emission = ps.emission;
        emission.enabled = false;
        MakeRound(ps);
        ps.Play();
    }

    // A material with no texture draws hard squares: give its instance a soft round one (the asset is untouched).
    static void MakeRound(ParticleSystem ps)
    {
        var rend = ps.GetComponent<ParticleSystemRenderer>();
        if (rend == null || rend.sharedMaterial == null) return;
        Material inst = rend.material;
        foreach (string prop in new[] { "_BaseMap", "_MainTex" })
            if (inst.HasProperty(prop) && inst.GetTexture(prop) == null)
                inst.SetTexture(prop, SoftCircle());
    }

    static Texture2D softCircle;

    static Texture2D SoftCircle()
    {
        if (softCircle != null) return softCircle;
        const int n = 64;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                px[y * n + x] = new Color(1f, 1f, 1f, a * a * (3f - 2f * a));
            }
        tex.SetPixels(px);
        tex.Apply();
        softCircle = tex;
        return tex;
    }

    // --- Built-in defaults -------------------------------------------------------------
    class Spec
    {
        public bool additive, stretched, sphere;
        public float gravity, life0, life1, speed0, speed1, size0, size1, rate, angle = 20f, radius = 0.15f;
        public int count = 20;
        public Gradient color;
        public AnimationCurve grow = AnimationCurve.Linear(0, 1, 1, 1);
    }

    static Gradient Fade(Color start, Color end, float peak)
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(start, 0f), new GradientColorKey(end, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(peak, 0.12f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    static readonly Gradient SprayCol = Fade(new Color(0.85f, 0.95f, 1f), new Color(0.7f, 0.9f, 1f), 0.75f);
    static readonly Gradient SmokeCol = Fade(new Color(0.25f, 0.25f, 0.27f), new Color(0.12f, 0.12f, 0.13f), 0.55f);
    static readonly Gradient SteamCol = Fade(Color.white, new Color(0.9f, 0.95f, 1f), 0.45f);
    static readonly Gradient FireCol = Fade(new Color(1f, 0.85f, 0.3f), new Color(1f, 0.2f, 0.05f), 1f);
    static readonly Gradient SparkCol = Fade(new Color(0.8f, 1f, 1f), new Color(0.2f, 0.7f, 1f), 1f);

    // Adds the default emitter(s) for one effect under 'parent'. register = hook them up now (play mode) vs just create (editor).
    void Build(string key, Transform parent, bool register)
    {
        Vector3 up = new Vector3(-90f, 0f, 0f);   // cones point along +Z, so this aims them up

        void Add(string name, Vector3 pos, Spec s)
        {
            var ps = Make(name, parent, pos, up, s);
            if (register) Register(key, ps, s.count); else built.Add(ps);
        }

        switch (key)
        {
            case "spray":
                Add("Spray", new Vector3(0f, -0.3f, 1f), new Spec { gravity = 1.6f, life0 = 0.5f, life1 = 0.9f, speed0 = 2f, speed1 = 4f, size0 = 0.1f, size1 = 0.25f, rate = 60f, angle = 35f, radius = 0.5f, color = SprayCol });
                break;
            case "smoke":
                Add("Smoke", new Vector3(0f, 0.5f, -1.8f), new Spec { gravity = -0.15f, life0 = 1.2f, life1 = 2.2f, speed0 = 1f, speed1 = 2f, size0 = 0.5f, size1 = 0.9f, rate = 30f, angle = 18f, radius = 0.3f, color = SmokeCol, grow = AnimationCurve.Linear(0, 0.5f, 1, 2.2f) });
                break;
            case "fire":
                Add("Fire", new Vector3(0f, 0.5f, -1.8f), new Spec { additive = true, gravity = -0.4f, life0 = 0.35f, life1 = 0.7f, speed0 = 1.5f, speed1 = 3f, size0 = 0.35f, size1 = 0.7f, rate = 60f, angle = 15f, radius = 0.25f, color = FireCol, grow = AnimationCurve.Linear(0, 1, 1, 0.2f) });
                break;
            case "steam":
                foreach (float x in new[] { -0.6f, 0.6f })
                    Add(x < 0 ? "Steam Left" : "Steam Right", new Vector3(x, 0.6f, -0.5f), new Spec { gravity = -0.25f, life0 = 1.2f, life1 = 2f, speed0 = 1f, speed1 = 2.2f, size0 = 0.8f, size1 = 1.4f, rate = 35f, angle = 25f, radius = 0.5f, color = SteamCol, grow = AnimationCurve.Linear(0, 0.5f, 1, 2f) });
                break;
            case "sparks":
                Add("Sparks", new Vector3(0f, 0.5f, 0f), new Spec { additive = true, stretched = true, sphere = true, radius = 1f, gravity = 1.2f, life0 = 0.12f, life1 = 0.3f, speed0 = 2.5f, speed1 = 6f, size0 = 0.06f, size1 = 0.12f, rate = 25f, color = SparkCol, grow = AnimationCurve.Linear(0, 1, 1, 0.2f) });
                break;
            case "splash":
                Add("Splash", new Vector3(0f, -0.2f, 0f), new Spec { gravity = 1.6f, life0 = 0.7f, life1 = 1.2f, speed0 = 3f, speed1 = 7f, size0 = 0.15f, size1 = 0.3f, angle = 60f, radius = 0.4f, count = 25, color = SprayCol });
                break;
            case "pickup":
                Add("Pickup Burst", new Vector3(0f, 0.5f, 0f), new Spec { additive = true, stretched = true, sphere = true, radius = 0.3f, gravity = 1.2f, life0 = 0.3f, life1 = 0.6f, speed0 = 4f, speed1 = 9f, size0 = 0.08f, size1 = 0.16f, count = 35, color = SparkCol, grow = AnimationCurve.Linear(0, 1, 1, 0.2f) });
                break;
            case "explosion":
                Add("Explosion Fire", new Vector3(0f, 0.5f, 0f), new Spec { additive = true, sphere = true, radius = 0.5f, gravity = -0.4f, life0 = 0.6f, life1 = 1.2f, speed0 = 3f, speed1 = 7f, size0 = 0.8f, size1 = 1.8f, count = 45, color = FireCol, grow = AnimationCurve.Linear(0, 1, 1, 0.2f) });
                Add("Explosion Smoke", new Vector3(0f, 0.5f, 0f), new Spec { sphere = true, radius = 0.5f, gravity = -0.15f, life0 = 1.5f, life1 = 2.8f, speed0 = 1.5f, speed1 = 3.5f, size0 = 1.2f, size1 = 2.5f, count = 35, color = SmokeCol, grow = AnimationCurve.Linear(0, 0.5f, 1, 2.2f) });
                Add("Explosion Sparks", new Vector3(0f, 0.5f, 0f), new Spec { additive = true, stretched = true, sphere = true, radius = 0.3f, gravity = 1.2f, life0 = 0.4f, life1 = 0.9f, speed0 = 6f, speed1 = 14f, size0 = 0.08f, size1 = 0.18f, count = 60, color = SparkCol, grow = AnimationCurve.Linear(0, 1, 1, 0.2f) });
                break;
        }
    }

    static ParticleSystem Make(string name, Transform parent, Vector3 pos, Vector3 euler, Spec s)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.Euler(euler);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = 1500;
        main.gravityModifier = s.gravity;
        main.startLifetime = new ParticleSystem.MinMaxCurve(s.life0, s.life1);
        main.startSpeed = new ParticleSystem.MinMaxCurve(s.speed0, s.speed1);
        main.startSize = new ParticleSystem.MinMaxCurve(s.size0, s.size1);

        var emission = ps.emission;
        emission.rateOverTime = s.rate;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = s.sphere ? ParticleSystemShapeType.Sphere : ParticleSystemShapeType.Cone;
        shape.radius = s.radius;
        if (!s.sphere) shape.angle = s.angle;

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(s.color);

        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, s.grow);

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.material = MakeMaterial(s.additive);
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        if (s.stretched)
        {
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.lengthScale = 2f;
            r.velocityScale = 0.06f;
        }
        return ps;
    }

    static Material MakeMaterial(bool additive)
    {
        Shader sh = Resources.Load<Shader>("SurfRyderParticle");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        var m = new Material(sh);
        if (m.HasProperty("_SrcBlend"))
        {
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        }
        return m;
    }

#if UNITY_EDITOR
    // Component menu > "Generate Editable Effects": adds every missing default under the Player in the open scene.
    [ContextMenu("Generate Editable Effects")]
    void GenerateEditable()
    {
        var pl = FindFirstObjectByType<Player>();
        if (pl == null) { Debug.LogWarning("ParticleManager: no Player in the scene."); return; }

        built.Clear();
        var have = new HashSet<string>();
        foreach (var ps in pl.GetComponentsInChildren<ParticleSystem>(true)) { var k = Classify(ps.name); if (k != null) have.Add(k); }
        foreach (var k in Keys) if (!have.Contains(k)) Build(k, pl.transform, false);

        const string dir = "Assets/Surfryder/Particles/Materials";
        if (!UnityEditor.AssetDatabase.IsValidFolder(dir)) UnityEditor.AssetDatabase.CreateFolder("Assets/Surfryder/Particles", "Materials");
        foreach (var ps in built)
        {
            var r = ps.GetComponent<ParticleSystemRenderer>();
            string path = UnityEditor.AssetDatabase.GenerateUniqueAssetPath(dir + "/" + ps.name + ".mat");
            UnityEditor.AssetDatabase.CreateAsset(new Material(r.sharedMaterial), path);
            r.sharedMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(path);
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(pl.gameObject.scene);
        Debug.Log($"ParticleManager: generated {built.Count} emitters under '{pl.name}'.");
        built.Clear();
    }
#endif

    // --- Per frame ---------------------------------------------------------------------
    void LateUpdate()
    {
        if (player == null)
        {
            player = FindFirstObjectByType<Player>();
            if (player == null) return;
            Setup();
        }

        // Drift every particle with the scrolling world (the player never actually moves).
        float vx = dead ? 0f : -player.SidewaysVelocity;
        float vz = dead ? 0f : -player.ForwardVelocity;
        if (!Mathf.Approximately(vx, lastVx) || !Mathf.Approximately(vz, lastVz))
        {
            lastVx = vx; lastVz = vz;
            foreach (var ps in all)
            {
                if (ps == null) continue;
                var v = ps.velocityOverLifetime;
                v.x = vx; v.y = 0f; v.z = vz;
            }
        }

        if (dead) return;

        float heat = player.HeatPercent;
        float energy = player.EnergyPercent;
        float speedFrac = player.ForwardSpeed > 0.01f ? Mathf.Clamp01(player.ForwardVelocity / player.ForwardSpeed) : 0f;

        groups["spray"].Set(player.OnWater && speedFrac > 0.05f, speedFrac + (player.IsBoosting ? boostSprayBonus : 0f));
        groups["smoke"].Set(heat > smokeAt, Mathf.Max(0.15f, Mathf.InverseLerp(smokeAt, 1f, heat)));
        groups["fire"].Set(heat > fireAt, Mathf.Max(0.15f, Mathf.InverseLerp(fireAt, 1f, heat)));
        groups["steam"].Set(player.IsBraking && heat > 0.02f);
        groups["sparks"].Set(energy < sparksBelow, 0.4f + (1f - energy / sparksBelow));
    }
}
