using UnityEngine;

// 화면 전체 연출: 어두운 비네팅 + 필름 그레인.
// 포스트 프로세싱 패키지 없이 OnGUI로 그리므로 어떤 렌더 파이프라인에서도 동작한다.
// 달리는 중에는 비네팅이 숨 가쁜 것처럼 맥동한다.
public class HorrorOverlay : MonoBehaviour
{
    public float vignetteStrength = 0.85f;
    public float grainStrength = 0.04f;
    // 둥근 시야: 정사각형 한 변 = 화면 높이 x 이 값. 작을수록 원이 작아진다 (예전: 화면 전체에 타원형 0.55~1.35).
    const float VignetteSquare = 1.3f;
    const float VignetteStrength = 0.35f; // 모서리 어둠 세기. 예전 0.85 (너무 진해서 '내 주변이 밝은 원'처럼 보였다)

    Texture2D vignette;
    Texture2D[] grain;
    FirstPersonController fpc;
    float grainTimer;
    int grainIndex;

    Rect grainUv = new Rect(0f, 0f, 1f, 1f);

    void Awake()
    {
        vignetteStrength = VignetteStrength; // 씬에 저장된 값(0.85)이 남아 있어도 이 상수로 확정
        vignette = BuildVignette(128);
        grain = new Texture2D[4];
        for (int i = 0; i < grain.Length; i++) grain[i] = BuildGrain(64, 100 + i);
    }

    void Start()
    {
        fpc = FindFirstObjectByType<FirstPersonController>();
    }

    void OnDestroy()
    {
        if (vignette != null) Destroy(vignette);
        if (grain != null)
            foreach (var g in grain) if (g != null) Destroy(g);
    }

    void OnGUI()
    {
        // depth는 Layout 이벤트에서도 지정해야 정렬에 반영된다 (Repaint에서만 지정하면 무시된다).
        GUI.depth = 100; // 다른 UI보다 뒤에 그린다
        if (Event.current.type != EventType.Repaint) return;
        if (MainMenu.IsMenuOpen) return; // 메뉴 위에 비네팅/그레인을 얹지 않는다
        var screen = new Rect(0f, 0f, Screen.width, Screen.height);
        Color prev = GUI.color;

        float strength = vignetteStrength;
        if (fpc != null && fpc.IsSprinting)
            strength = Mathf.Min(1f, strength * (1.1f + 0.12f * Mathf.Sin(Time.time * 9f)));
        GUI.color = new Color(1f, 1f, 1f, strength);
        // 둥근 비네팅: 정사각형(화면 높이 x VignetteSquare)으로 그려 동그란 모양을 지키고, 옆으로 남는 부분은 같은 농도의 검정으로 채운다.
        float side = Screen.height * VignetteSquare;
        var sq = new Rect((Screen.width - side) * 0.5f, (Screen.height - side) * 0.5f, side, side);
        GUI.DrawTexture(sq, vignette, ScaleMode.StretchToFill);
        if (sq.x > 0f)
        {
            GUI.color = new Color(0f, 0f, 0f, strength);
            GUI.DrawTexture(new Rect(0f, 0f, sq.x, Screen.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(sq.xMax, 0f, Screen.width - sq.xMax, Screen.height), Texture2D.whiteTexture);
        }

        grainTimer -= Time.unscaledDeltaTime;
        if (grainTimer <= 0f)
        {
            grainTimer = 1f / 14f;
            grainIndex = Random.Range(0, grain.Length);
            grainUv = new Rect(Random.value, Random.value, Screen.width / 128f, Screen.height / 128f);
        }
        GUI.color = new Color(1f, 1f, 1f, grainStrength);
        GUI.DrawTextureWithTexCoords(screen, grain[grainIndex], grainUv);

        GUI.color = prev;
    }

    static Texture2D BuildVignette(int s)
    {
        var t = new Texture2D(s, s, TextureFormat.RGBA32, false);
        t.wrapMode = TextureWrapMode.Clamp;
        t.filterMode = FilterMode.Bilinear;
        for (int y = 0; y < s; y++)
        {
            for (int x = 0; x < s; x++)
            {
                float dx = (x / (float)(s - 1) - 0.5f) * 2f;
                float dy = (y / (float)(s - 1) - 0.5f) * 2f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1.0f, r));
                t.SetPixel(x, y, new Color(0f, 0f, 0f, a));
            }
        }
        t.Apply(false);
        return t;
    }

    static Texture2D BuildGrain(int s, int seed)
    {
        var t = new Texture2D(s, s, TextureFormat.RGBA32, false);
        t.wrapMode = TextureWrapMode.Repeat;
        t.filterMode = FilterMode.Point;
        var r = new System.Random(seed);
        var px = new Color[s * s];
        for (int i = 0; i < px.Length; i++)
        {
            float g = (float)r.NextDouble() * 0.3f; // 예전 0~1 (평균 회색이라 검정을 회색으로 들어 올렸다). 어둡게만 흔든다
            px[i] = new Color(g, g, g, 1f);
        }
        t.SetPixels(px);
        t.Apply(false);
        return t;
    }
}
