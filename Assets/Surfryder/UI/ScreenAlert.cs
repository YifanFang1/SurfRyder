using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Screen-edge warning glow: red outline when heat is high, black outline when energy is low.
/// Auto-created in any scene with a Player. The soft edge texture is generated in code (no assets needed).
/// </summary>
public class ScreenAlert : MonoBehaviour
{
    [Header("Heat (red)")]
    [SerializeField] Color heatColor = new Color(1f, 0.05f, 0.02f, 1f);
    [SerializeField, Range(0f, 1f)] float heatStart = 0.7f;      // heat where it starts
    [Header("Low energy (black)")]
    [SerializeField] Color energyColor = new Color(0f, 0f, 0f, 1f);
    [SerializeField, Range(0f, 1f)] float energyStart = 0.3f;    // energy where it starts
    [Header("Look")]
    [SerializeField, Range(0.05f, 0.5f)] float edgeWidth = 0.25f; // fraction of the screen
    [SerializeField, Range(0f, 1f)] float maxAlpha = 0.9f;
    [SerializeField] float pulseSpeed = 8f;                       // throb when critical
    [SerializeField] float fadeSpeed = 4f;

    Player player;
    RawImage heatImage, energyImage;
    float heatAmount, energyAmount;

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
        if (FindFirstObjectByType<ScreenAlert>() != null) return;
        new GameObject("ScreenAlert").AddComponent<ScreenAlert>();
    }

    void Start()
    {
        player = FindFirstObjectByType<Player>();

        var canvasObj = new GameObject("AlertCanvas");
        canvasObj.transform.SetParent(transform, false);
        var canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 40;

        Texture2D tex = MakeEdgeTexture(128, edgeWidth);
        energyImage = MakeLayer("LowEnergy", canvasObj.transform, tex, energyColor);
        heatImage = MakeLayer("Overheat", canvasObj.transform, tex, heatColor);   // red drawn on top
    }

    static RawImage MakeLayer(string name, Transform parent, Texture tex, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(RawImage));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var img = go.GetComponent<RawImage>();
        img.texture = tex;
        img.color = new Color(color.r, color.g, color.b, 0f);
        img.raycastTarget = false;   // never block UI clicks
        return img;
    }

    // White everywhere, alpha 1 at the screen edge fading to 0 toward the middle.
    static Texture2D MakeEdgeTexture(int n, float width)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                float dx = Mathf.Min(x, n - 1 - x) / (float)(n - 1);   // 0 at the edge, 0.5 at the center
                float dy = Mathf.Min(y, n - 1 - y) / (float)(n - 1);
                float d = Mathf.Min(dx, dy);
                float a = 1f - Mathf.SmoothStep(0f, width, d);
                px[y * n + x] = new Color(1f, 1f, 1f, a * a);
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        return tex;
    }

    void Update()
    {
        if (player == null)
        {
            player = FindFirstObjectByType<Player>();
            if (player == null) return;
        }

        float heatTarget = Mathf.InverseLerp(heatStart, 1f, player.HeatPercent);
        float energyTarget = Mathf.InverseLerp(energyStart, 0f, player.EnergyPercent);
        heatAmount = Mathf.MoveTowards(heatAmount, heatTarget, fadeSpeed * Time.unscaledDeltaTime);
        energyAmount = Mathf.MoveTowards(energyAmount, energyTarget, fadeSpeed * Time.unscaledDeltaTime);

        Apply(heatImage, heatColor, heatAmount);
        Apply(energyImage, energyColor, energyAmount);
    }

    void Apply(RawImage img, Color color, float amount)
    {
        if (img == null) return;
        float pulse = amount > 0.8f ? 0.8f + 0.2f * Mathf.Sin(Time.unscaledTime * pulseSpeed) : 1f;   // throb when nearly critical
        img.color = new Color(color.r, color.g, color.b, amount * maxAlpha * pulse);
    }
}
