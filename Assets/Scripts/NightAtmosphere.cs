using UnityEngine;
using UnityEngine.Rendering;

// 밤 숲 조명 개선. 씬을 다시 만들지 않아도 시작할 때 적용된다.
// 가벼운 설정만 쓴다: 방향광 1개 그림자, 환경광 그라디언트, 안개 색/농도 조정.
// 기본 밝기는 이전보다 어둡게(0.5배) 맞추고, 설정의 밝기 단계를 곱한다.
public class NightAtmosphere : MonoBehaviour
{
    const float BaseFogDensity = 0.075f; // 몇 미터 밖은 짙은 어둠. 시야를 더 좁혀 손전등 의존도를 높인다
    // 맵의 빛은 달빛 + 손전등뿐: 환경광은 거의 0(Flat 색에 미리 곱해지는 값), 달빛은 형체만 겨우 보일 만큼 아주 약하게.
    // (작은 값도 화면에서는 꽤 밝게 보일 수 있어서, 0.05 같은 값은 나무/땅이 전부 희뿌옇게 보였다.)
    const float FaintAmbient = 1f;     // 예전 0.25 -> 0.5 -> 0.8 -> 1.0 (계속 어둡다고 해서 조금 더 올림). Flat 색(0.6,0.65,0.8)에 곱해진다: 색 약 0.29~0.48. 손전등을 꺼도 형체가 보이는 정도 (Gamma 색 공간이라 이 정도는 돼야 보인다)
    const float MoonIntensity = 0.08f;  // 예전 0.005(너무 어두움). 손전등(5.0)보다 훨씬 약하게 유지. // 유일한 환경 빛. 0이면 달빛(방향광)을 아예 꺼서 그림자 비용도 없다
    const float ViewFov = 50f; // 세로 시야각(도). 예전: 씬 값 (로그 참고, 보통 60)
    const int PixelLights = 8; // 한 물체에 닿는 픽셀 라이트 수 (품질 설정 기본은 보통 1~4)
    Light moon;
    const float Darkness = 0f; // 환경광 없음: 손전등 원뿔 밖은 검정 (보이는 건 손전등 빛이 닿는 곳뿐)

    // 원래 기준 색 (여기에 Darkness와 설정 밝기를 곱해 쓴다)
    static readonly Color SkyBase = new Color(0.13f, 0.17f, 0.27f);
    static readonly Color EquatorBase = new Color(0.07f, 0.10f, 0.12f);
    static readonly Color GroundBase = new Color(0.02f, 0.03f, 0.03f);
    static readonly Color FogBase = new Color(0.004f, 0.005f, 0.007f); // 안개도 사실상 검정(푸른기 최소): 멀리 밝게 뜨지 않게

    void Start()
    {
        // 하늘 배경은 안개보다 어둡게: 별/달이 보이고, 지평선 쪽은 안개 띠가 자연스럽게 이어준다.
        var cam = Camera.main;
        if (cam != null)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.001f, 0.001f, 0.002f);
            // 시야 거리를 좁힌다: 먼 곳은 안개에 묻히고 손전등이 유일한 시야 확보 수단이 된다.
            cam.farClipPlane = 65f; // 예전 50. 다른 사람 손전등 빛기둥이 60m(Flashlight.BeamVision)까지 보여야 해서 올림
            // 시야각(FOV)을 좁힌다: 너무 넓어 보여서. 씬에 저장된 값 대신 이 상수로 확정한다 (원래 값은 로그로 남긴다).
            Debug.Log("[HushHunt] 카메라 FOV " + cam.fieldOfView + " -> " + ViewFov);
            cam.fieldOfView = ViewFov;
        }

        // 안개: 푸른 먹빛. 멀리 나무 실루엣이 겹쳐 보이게.
        RenderSettings.fog = true;
        // 안개 효과는 없다. 시야 제한은 검은 거리 컷(Flashlight)이 한다. 시작값만 맞춘다.
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = Color.black;
        RenderSettings.fogStartDistance = 3f;
        RenderSettings.fogEndDistance = 5f;

        // 달빛: 차가운 색 + 그림자. 어두워진 환경광과 대비되도록 강도를 올린다.
        foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (l.type != LightType.Directional) continue;
            l.color = new Color(0.55f, 0.68f, 0.95f);
            l.intensity = MoonIntensity;
            moon = l;
            l.enabled = MoonIntensity > 0f; // 꺼 둔 채로도 NightSky가 달 방향을 읽을 수 있게 컴포넌트는 남긴다
            l.shadows = MoonIntensity > 0f ? LightShadows.Soft : LightShadows.None;
            l.shadowStrength = 0.9f;
            l.shadowBias = 0.05f;
            l.shadowNormalBias = 0.4f;
            break;
        }

        // 성능: 그림자는 가까운 곳만, 해상도는 보통.
        QualitySettings.pixelLightCount = PixelLights; // 집 불빛/상대 손전등이 많아도 손전등이 밀리지 않게
        QualitySettings.shadowDistance = 45f;
        QualitySettings.shadowCascades = 2;
        QualitySettings.shadowResolution = ShadowResolution.Medium;

        ApplyAtmosphere();
    }

    // 환경광: 위(하늘)는 푸른 기, 옆은 어두운 청록, 아래(땅)는 거의 검정.
    void ApplyAtmosphere()
    {
        float m = Darkness;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = Scale(SkyBase, m);
        RenderSettings.ambientEquatorColor = Scale(EquatorBase, m);
        RenderSettings.ambientGroundColor = Scale(GroundBase, m);
        // 씬에 저장된 값이 환경광을 다시 켜지 못하게 전부 끈다: 환경광 세기, 하늘 반사(스탠더드 셰이더 표면이 하늘빛을 반사해 밝아진다),
        // 환경 프로브(구면조화), 씬에 남은 모든 방향광(예전엔 첫 하나만 껐다).
        RenderSettings.ambientMode = AmbientMode.Flat;
        // Flat 모드에서는 세기(ambientIntensity)가 적용되지 않고 색이 그대로 쓰인다.
        // 밝은 색을 넣으면 손전등 밖까지 씬 전체가 균일하게 밝아지므로, 색 자체를 아주 어둡게 미리 곱해 둔다.
        RenderSettings.ambientLight = new Color(0.6f, 0.65f, 0.8f) * FaintAmbient;
        RenderSettings.ambientIntensity = 1f;
        RenderSettings.reflectionIntensity = 0f;
        RenderSettings.ambientProbe = new SphericalHarmonicsL2(); // 0으로 채운 프로브
        RenderSettings.subtractiveShadowColor = Color.black;
        foreach (var dl in FindObjectsByType<Light>(FindObjectsSortMode.None))
            if (dl.type == LightType.Directional && dl != moon) dl.intensity = 0f; // 달 하나만 남긴다
        // 씬에 남아 있을 수 있는 반사 프로브도 꺼서, 하늘/주변 반사로 밝아지는 것을 막는다.
        foreach (var rp in FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None)) rp.enabled = false;
    }

    static Color Scale(Color c, float m)
    {
        return new Color(c.r * m, c.g * m, c.b * m, c.a);
    }

    // 안개 농도가 숨 쉬듯 천천히 변한다 (시야가 미세하게 좁아졌다 넓어졌다).
    void Update()
    {
        // 안개 농도 변화 없음 (확정 규칙: 안개 없음)
    }
}
