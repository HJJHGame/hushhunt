using System.Collections.Generic;
using UnityEngine;

// 손전등 (T 키). 카메라에 붙은 스포트라이트. 아주 미세한 밝기 떨림만 넣는다 (뚝 떨어지는 깜빡임은 화면이 깜빡이는 것처럼 느껴져 제거했다).
// 그림자를 켜서 빛이 벽과 나무를 통과하지 않게 한다: 어둠 속에서 보이게 해주지만
// 빛이 켜져 있으면 멀리서도 눈에 띈다는 점이 PvP 숨바꼭질의 긴장 요소.
public class Flashlight : MonoBehaviour
{
    public KeyCode toggleKey = KeyCode.T;
    public bool startOn = true;
    // 광택/눈부심 줄이기: 밝기를 낮추고(예전 5.0), 벽/나무에 가까이 대면 더 어둡게 한다 (가까울수록 빛이 몰려 번쩍이던 것).
    public const float LampIntensity = MatchRules.LampIntensity;     // 손전등 밝기. 값은 MatchRules에서 바꾼다
    public const float CloseFalloffDistance = MatchRules.CloseFalloffDistance;
    public const float CloseMinFactor = MatchRules.CloseMinFactor;
    // 달릴 때 손전등을 아래로 숙인다 (앞이 잘 안 보이게). 각도(도)는 이 숫자 하나만 바꾸면 된다.
    public const float SprintTiltDegrees = MatchRules.SprintTiltDegrees;
    // 손에 든 느낌: 카메라가 돌아도 손전등은 살짝 늦게 따라온다 (영상 'Realistic Flashlight'처럼). 클수록 빨리 따라온다.
    public const float FollowSpeed = 8f;   // 손목이 카메라보다 한 박자 늦게 따라오는 느낌
    public const float HandLampForward = 0.14f; // 사람 손전등: 빛이 렌즈 바로 앞(모형 렌즈 면 0.137m)에서 시작한다 (예전 0.30은 모형 앞 16cm 허공에서 시작했다)
    public const float LampForward = 0.30f; // 손전등 빛이 나오는 앞쪽 위치(m), 모형 기준. 예전 0.13 (몸/무기에 가려지거나 번쩍이지 않게 더 앞으로)
    public float intensity = LampIntensity;
    // 시야 거리(m): 역할마다 다르다. 이 네 숫자만 바꾸면 된다. 그 너머는 완전한 어둠 (안개 시작은 시야의 70%).
    const float FarFogStart = MatchRules.FarFogStart; // 안개 시작 = 시야 거리 x 이 값
    const float FarFogEnd = MatchRules.FarFogEnd;     // 안개 끝 = 시야 거리 x 이 값. 잔디/덮개는 60m(BeamVision)까지 그린다
    public const float SeekerOnVision = MatchRules.SeekerOnVision;   // 술래, 손전등 켬. 값은 MatchRules에서 바꾼다
    public const float SeekerOffVision = MatchRules.SeekerOffVision; // 술래, 손전등 끔
    public const float HiderOnVision = MatchRules.HiderOnVision;     // 숨는 쪽, 손전등 켬
    public const float HiderOffVision = MatchRules.HiderOffVision;   // 숨는 쪽, 손전등 끔
    public const float BeamVision = MatchRules.BeamVision; // 다른 사람 손전등 불빛/빛기둥이 보이는 최대 거리(m)
    // 손전등을 꺼도 완전히 캄캄하지 않게 발밑만 겨우 보이는 아주 약한 빛 (손전등 빛 말고는 이것뿐). 0으로 하면 완전한 암흑.
    public const int RemoteBodyLayer = 28; // 상대 플레이어 몸 레이어 (몸 주변 빛이 비추지 않는다)
    const float NightVisionRange = 4f;   // 예전 5m (처음 3m)
    const float NightVisionIntensity = 0.08f; // 예전 0.18 (처음 0.06)
    const float OnVision = SeekerOnVision;    // 손전등 빛 사거리(최대값, 위 시야가 실제 끝을 정한다)
    const float OffVision = SeekerOffVision;
    public float range = 10f;
    public const float SpotAngle = MatchRules.SpotAngle; // 빛 원뿔 각도(도). 값은 MatchRules에서 바꾼다
    public float spotAngle = SpotAngle;

    Light lamp;
    AudioSource clickSource;
    AudioClip clickClip;
    Material lensMat;
    bool lensLit;
    readonly List<Material> propMats = new List<Material>();
    Transform propTransform;
    Transform beamTransform;
    Mesh beamMesh;
    Material beamMaterial;
    Renderer beamRenderer;
    Vector3 propBasePosition;
    Quaternion propBaseRotation;
    float swayX, swayY;
    float walkPhase;

    public static readonly List<Flashlight> All = new List<Flashlight>();
    public Vector3 LampPosition { get { return lamp != null ? lamp.transform.position : transform.position; } }
    Health ownHealth;
    FirstPersonController ownFpc;
    float tilt; // 지금 아래로 숙인 각도
    Quaternion tiltRot = Quaternion.identity;
    bool followInit;
    float diagAt = -1f;
    float visionNow; // 지금 적용 중인 가시거리(m)

    // 진단 로그: 조명이 왜 이런지 콘솔로 한 번에 본다. 시작 3초 뒤 한 번, 그리고 T 키를 누를 때마다 찍는다.
    void LogState(string why)
    {
        if (lamp == null) return;
        var sb = new System.Text.StringBuilder();
        sb.Append("[HushHunt] 조명 진단(" + why + "): 손전등 켜짐=" + lamp.enabled + " 세기=" + lamp.intensity + " 사거리=" + lamp.range
            + " 각도=" + lamp.spotAngle + " 쿠키=" + (lamp.cookie != null) + " 그림자=" + lamp.shadows + " 컬링마스크=" + lamp.cullingMask);
        sb.Append(" | PixelLightCount=" + QualitySettings.pixelLightCount + " 그림자설정=" + QualitySettings.shadows + " ColorSpace=" + QualitySettings.activeColorSpace);
        sb.Append(" | 환경광모드=" + RenderSettings.ambientMode + " 환경광세기=" + RenderSettings.ambientIntensity + " 환경광색=" + RenderSettings.ambientLight
            + " 반사세기=" + RenderSettings.reflectionIntensity + " 안개=" + RenderSettings.fog + "(" + RenderSettings.fogStartDistance + "~" + RenderSettings.fogEndDistance + ")");
        int dirs = 0;
        foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (l.type == LightType.Directional) { dirs++; sb.Append(" | 방향광 " + l.name + "=" + l.intensity); }
        }
        sb.Append(" | 방향광 " + dirs + "개, 전체 빛 " + FindObjectsByType<Light>(FindObjectsSortMode.None).Length + "개");
        Debug.Log(sb.ToString());
    }

    // 카메라가 먼저 돈 뒤(Update) 손전등이 부드럽게 따라간다: 목표 = 손 모형 방향 x 숙임. 달리기 숙임/원뿔 각도는 그 위에 그대로 적용된다.
    void LateUpdate()
    {
        UpdateHandMotion();
        if (lamp == null || !lamp.enabled) { followInit = false; return; }
        Transform hand = lamp.transform.parent;
        if (hand == null) return;
        Quaternion want = hand.rotation * tiltRot;
        if (!followInit) { lamp.transform.rotation = want; followInit = true; return; } // 켤 때는 곧장 맞춘다
        if (FollowSpeed <= 0f) { lamp.transform.rotation = want; return; }
        float k = 1f - Mathf.Exp(-FollowSpeed * Time.deltaTime);
        lamp.transform.rotation = Quaternion.Slerp(lamp.transform.rotation, want, k);
    }

    void OnEnable() { if (!All.Contains(this)) All.Add(this); }
    void OnDisable() { All.Remove(this); }

    public bool IsOn { get { return lamp != null && lamp.enabled; } }

    void Start()
    {
        Transform pivot = null;
        var fpc = GetComponent<FirstPersonController>();
        if (fpc != null) pivot = fpc.cameraPivot;
        if (pivot == null && Camera.main != null) pivot = Camera.main.transform;
        if (pivot == null) { enabled = false; return; }

        // 왼손에 들린 손전등 모형: 카메라 왼쪽 아래에 간단한 프리미티브로 만든다.
        // KayKit 전신 애니메이션은 팔을 크게 흔들어 손 뼈에 붙이면 화면 밖으로 벗어나므로
        // 1인칭 소품 표준처럼 카메라 피벗에 붙인다.
        var prop = new GameObject("Flashlight Prop");
        prop.transform.SetParent(pivot, false);
        prop.transform.localPosition = new Vector3(-0.24f, -0.19f, 0.38f);
        prop.transform.localRotation = Quaternion.identity;
        BuildProp(prop.transform);
        propTransform = prop.transform;
        propBasePosition = prop.transform.localPosition;
        propBaseRotation = prop.transform.localRotation;

        var go = new GameObject("Flashlight");
        go.transform.SetParent(prop.transform, false);
        go.transform.localPosition = new Vector3(0f, 0f, HandLampForward); // 렌즈 면에서 시작: 손에서 빛기둥이 뻗는다
        go.transform.localRotation = Quaternion.identity;

        range = OnVision; // 씬에 저장된 값과 상관없이 확정 값
        spotAngle = SpotAngle; // 씬에 저장된 값(42)이 남아 있어도 이 상수로 확정
        intensity = LampIntensity; // 밝기도 씬에 저장된 값 대신 코드 값으로 확정 (이전에는 씬 값이 남을 수 있었다)
        diagAt = Time.time + 3f;
        lamp = go.AddComponent<Light>();
        lamp.type = LightType.Spot;
        lamp.range = range;
        lamp.spotAngle = spotAngle;
        lamp.innerSpotAngle = spotAngle * 0.5f;
        lamp.intensity = intensity;
        lamp.color = new Color(0.95f, 0.97f, 1f); // 참고 영상처럼 중성~살짝 차가운 흰색 (예전 따뜻한 노랑 1, 0.89, 0.68)
        lamp.cookie = MakeSoftCookie(); // 가장자리가 부드럽게 번지는 둥근 빛 웅덩이 (기본 스포트라이트는 가장자리가 딱딱하다)
        // 스포트라이트 하나의 그림자라 비용이 크지 않고, 빛의 존재감이 크게 달라진다.
        lamp.shadows = LightShadows.Soft;
        lamp.shadowStrength = 0.95f;
        lamp.shadowBias = 0.05f;
        // 나뭇잎에 닿은 그림자가 삼각형으로 깨져 보이던 것: 그림자 해상도를 높이고 법선 바이어스를 줘서 가장자리를 매끄럽게 한다.
        lamp.shadowResolution = UnityEngine.Rendering.LightShadowResolution.VeryHigh;
        lamp.shadowNormalBias = 0.3f;
        lamp.flare = null; // 렌즈 플레어 없음
        lamp.enabled = startOn;
        BuildVolumetricBeam(go.transform);
        if (beamRenderer != null) beamRenderer.enabled = startOn;

        // 몸/카메라에 붙은 빛은 없다: 보이는 건 손에 든 손전등 빛과 아주 약한 달빛/환경광뿐이다 (예전 NightVision 점광원 제거).

        // 토글 클릭 소리 (사용자 요청으로 복원): 파일 없이 런타임에 만드는 짧은 스위치음.
        clickClip = MakeClick();
        clickSource = gameObject.AddComponent<AudioSource>();
        clickSource.spatialBlend = 0f;
        clickSource.playOnAwake = false;
    }

    void Update()
    {
        if (lamp == null) return;
        if (diagAt > 0f && Time.time >= diagAt) { diagAt = -1f; LogState("시작 3초 뒤"); }

        // 로컬 플레이어의 시야 거리: 손전등 ON 10m, OFF 5m. 그 너머는 검정(안개가 아니라 어둠으로 시야를 자른다).
        if (GetComponent<FirstPersonController>() != null)
        {
            if (ownHealth == null) ownHealth = GetComponent<Health>();
            bool hider = ownHealth != null && ownHealth.team == Team.Hider;
            float onV = hider ? HiderOnVision : SeekerOnVision;
            lamp.range = onV; // 손전등 빛도 시야 끝에서 끊는다
            // 시야를 '내 주변의 밝은 원'처럼 보이게 하던 거리 컷(예전 술래 20/10m, 숨는 쪽 15/7m)은 없앴다.
            // 이제 멀리까지 보이는 정도는 손전등 빛 사거리(위 20/15m)와 달빛이 정한다. 안개는 맨 끝에서만 아주 완만하게 검어진다.
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Color.black;
            // 가시거리: 손전등을 켜면 OnVision(술래 30/숨는 쪽 22.5m), 끄면 OffVision(15/10.5m)까지만 보인다.
            // 그 너머는 안개가 검게 덮는다. 켜고 끌 때 갑자기 튀지 않게 부드럽게 따라간다 (카메라 이동이 아니라 거리 값만).
            float offV = hider ? HiderOffVision : SeekerOffVision;
            float targetV = lamp.enabled ? onV : offV;
            if (visionNow <= 0f) visionNow = targetV;
            visionNow = Mathf.MoveTowards(visionNow, targetV, 40f * Time.deltaTime);
            RenderSettings.fogStartDistance = visionNow * FarFogStart;
            RenderSettings.fogEndDistance = visionNow * FarFogEnd;
        }

        // 메뉴(타이틀/일시정지)가 열려 있으면 토글 입력만 무시한다. 밝기 떨림 연출은 유지.
        if (!MainMenu.IsMenuOpen && Input.GetKeyDown(KeyCode.T))
        {
            lamp.enabled = !lamp.enabled;
            clickSource.PlayOneShot(clickClip, 0.6f);
            LogState("T 키");
        }

        if (!lamp.enabled)
        {
            SetLens(false);
            if (beamRenderer != null) beamRenderer.enabled = false;
            return;
        }
        SetLens(true);
        UpdateBeamLength();

        // 달리는 동안 부드럽게 아래로 숙인다 (달리기를 멈추면 부드럽게 돌아온다).
        if (ownFpc == null) ownFpc = GetComponent<FirstPersonController>();
        float wantTilt = ownFpc != null && ownFpc.IsSprinting ? SprintTiltDegrees : 0f;
        tilt = Mathf.MoveTowards(tilt, wantTilt, SprintTiltDegrees * 3f * Time.deltaTime);
        tiltRot = Quaternion.Euler(tilt, 0f, 0f); // 실제 회전은 LateUpdate에서 부드럽게 따라가며 적용

        // 바짝 대면 어둡게: 가까운 면에 빛이 몰려 번쩍이는 것을 줄인다. 깜빡임/떨림은 없다 (확정 규칙).
        float k = 1f;
        RaycastHit hit;
        // 내 몸(캐릭터 콜라이더)에 맞은 것은 무시한다: 안 그러면 늘 가까운 벽으로 착각해 빛이 40%로 어두워진다.
        if (Physics.Raycast(lamp.transform.position, lamp.transform.forward, out hit, CloseFalloffDistance, ~0, QueryTriggerInteraction.Ignore)
            && hit.collider.transform.root != transform.root)
            k = Mathf.Lerp(CloseMinFactor, 1f, hit.distance / CloseFalloffDistance);
        lamp.intensity = intensity * k;
    }

    // 켜지면 렌즈가 발광하고 꺼지면 꺼진다. 상태가 바뀔 때만 머티리얼을 건드린다.
    void SetLens(bool on)
    {
        if (lensMat == null || on == lensLit) return;
        lensLit = on;
        RuntimeMaterials.SetEmission(lensMat, on ? new Color(1f, 0.93f, 0.7f) * 1.6f : Color.black);
    }

    // 카메라에 완전히 고정하지 않고 손목의 관성처럼 아주 약하게 흔들린다.
    // 이동 중에는 발걸음에 맞춰 상하로 움직이고, 시점을 돌리면 손전등이 살짝 늦게 반응한다.
    void UpdateHandMotion()
    {
        if (propTransform == null || ownFpc == null && GetComponent<FirstPersonController>() == null) return;
        if (ownFpc == null) ownFpc = GetComponent<FirstPersonController>();

        float dt = Mathf.Max(Time.deltaTime, 0.0001f);
        float mx = Cursor.lockState == CursorLockMode.Locked ? Input.GetAxisRaw("Mouse X") : 0f;
        float my = Cursor.lockState == CursorLockMode.Locked ? Input.GetAxisRaw("Mouse Y") : 0f;
        float targetX = Mathf.Clamp(mx, -8f, 8f);
        float targetY = Mathf.Clamp(my, -8f, 8f);
        swayX = Mathf.Lerp(swayX, targetX, 1f - Mathf.Exp(-9f * dt));
        swayY = Mathf.Lerp(swayY, targetY, 1f - Mathf.Exp(-9f * dt));

        CharacterController cc = GetComponent<CharacterController>();
        float speed = cc != null ? new Vector3(cc.velocity.x, 0f, cc.velocity.z).magnitude : 0f;
        float moveAmount = Mathf.Clamp01(speed / 4f);
        walkPhase += dt * (ownFpc.IsSprinting ? 11f : 7f) * moveAmount;
        float bobY = Mathf.Sin(walkPhase * 2f) * 0.012f * moveAmount;
        float bobX = Mathf.Cos(walkPhase) * 0.008f * moveAmount;

        Vector3 targetPosition = propBasePosition + new Vector3(bobX - swayX * 0.0015f, bobY + swayY * 0.0012f, 0f);
        Quaternion targetRotation = propBaseRotation * Quaternion.Euler(-swayY * 0.45f, swayX * 0.12f, -swayX * 0.65f);
        float blend = 1f - Mathf.Exp(-12f * dt);
        propTransform.localPosition = Vector3.Lerp(propTransform.localPosition, targetPosition, blend);
        propTransform.localRotation = Quaternion.Slerp(propTransform.localRotation, targetRotation, blend);
    }

    // 투명한 원뿔 메시로 공기 중 빛기둥을 표현한다. 실제 조명/그림자는 기존 Spot Light가 담당한다.
    // 20m 기준 메시를 한 번 만들고, 역할별 사거리와 앞의 장애물에 맞춰 길이만 조절한다.
    void BuildVolumetricBeam(Transform lightTransform)
    {
        var beam = new GameObject("Volumetric Beam");
        beam.transform.SetParent(lightTransform, false);
        beam.transform.localPosition = new Vector3(0f, 0f, 0.03f);
        beam.transform.localRotation = Quaternion.identity;
        beamTransform = beam.transform;

        const int radial = 32;
        const int rings = 10;
        const float maxLength = SeekerOnVision;
        float maxRadius = Mathf.Tan(SpotAngle * 0.5f * Mathf.Deg2Rad) * maxLength;
        var vertices = new Vector3[(rings + 1) * radial];
        var colors = new Color[vertices.Length];
        var triangles = new int[rings * radial * 6];

        for (int ring = 0; ring <= rings; ring++)
        {
            float t = ring / (float)rings;
            float lengthFade = Mathf.Sin(Mathf.PI * Mathf.Pow(t, 0.72f));
            for (int i = 0; i < radial; i++)
            {
                float angle = i / (float)radial * Mathf.PI * 2f;
                int index = ring * radial + i;
                vertices[index] = new Vector3(Mathf.Cos(angle) * maxRadius * t, Mathf.Sin(angle) * maxRadius * t, maxLength * t);
                colors[index] = new Color(0.78f, 0.86f, 1f, 0.09f * lengthFade);
            }
        }

        int ti = 0;
        for (int ring = 0; ring < rings; ring++)
        for (int i = 0; i < radial; i++)
        {
            int a = ring * radial + i;
            int b = ring * radial + (i + 1) % radial;
            int c = (ring + 1) * radial + i;
            int d = (ring + 1) * radial + (i + 1) % radial;
            triangles[ti++] = a; triangles[ti++] = c; triangles[ti++] = b;
            triangles[ti++] = b; triangles[ti++] = c; triangles[ti++] = d;
        }

        beamMesh = new Mesh { name = "Flashlight Volumetric Cone" };
        beamMesh.vertices = vertices;
        beamMesh.colors = colors;
        beamMesh.triangles = triangles;
        beamMesh.RecalculateNormals();
        beamMesh.bounds = new Bounds(new Vector3(0f, 0f, maxLength * 0.5f), new Vector3(maxRadius * 2f, maxRadius * 2f, maxLength));

        var mf = beam.AddComponent<MeshFilter>();
        mf.sharedMesh = beamMesh;
        var mr = beam.AddComponent<MeshRenderer>();
        beamRenderer = mr;
        // 알파 블렌딩이 확실한 셰이더만 쓴다. 예전 Particles/Standard Unlit은 키워드를 안 켜면 불투명으로 그려져
        // 화면이 통째로 옅은 하늘색으로 덮였다. 못 찾으면 빛기둥만 꺼진다.
        Shader shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader != null)
        {
            beamMaterial = new Material(shader);
            beamMaterial.name = "Flashlight Volumetric Beam";
            if (beamMaterial.HasProperty("_Mode")) beamMaterial.SetFloat("_Mode", 2f);
            if (beamMaterial.HasProperty("_SrcBlend")) beamMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (beamMaterial.HasProperty("_DstBlend")) beamMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (beamMaterial.HasProperty("_ZWrite")) beamMaterial.SetInt("_ZWrite", 0);
            if (beamMaterial.HasProperty("_Cull")) beamMaterial.SetInt("_Cull", 0);
            if (beamMaterial.HasProperty("_Color")) beamMaterial.SetColor("_Color", Color.white);
            if (beamMaterial.HasProperty("_TintColor")) beamMaterial.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
            beamMaterial.renderQueue = 3000;
            mr.sharedMaterial = beamMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }
        else
        {
            mr.enabled = false;
            Debug.LogWarning("[HushHunt] 손전등 볼류메트릭 셰이더를 찾지 못해 빛기둥 효과를 비활성화했다.");
        }
        beamRenderer.enabled = startOn;
    }

    void UpdateBeamLength()
    {
        if (beamTransform == null || beamRenderer == null || beamMaterial == null) return;
        float length = lamp.range;
        if (Physics.Raycast(lamp.transform.position, lamp.transform.forward, out var hit, lamp.range, ~0, QueryTriggerInteraction.Ignore)
            && hit.collider.transform.root != transform.root)
            length = Mathf.Max(0.35f, hit.distance - 0.08f);

        float scale = length / SeekerOnVision;
        beamTransform.localScale = Vector3.one * scale;
        beamRenderer.enabled = lamp.enabled && length > 0.35f;
    }

    void BuildProp(Transform root)
    {
        // 몸통: 길이 16cm, 지름 3cm의 어두운 금속 통
        var bodyMat = RuntimeMaterials.CreateLit("Flashlight Body", new Color(0.13f, 0.13f, 0.14f), 0.55f);
        propMats.Add(bodyMat);
        AddPart(root, "Body", new Vector3(0f, 0f, 0f), new Vector3(0.03f, 0.08f, 0.03f), bodyMat);

        // 머리(베젤): 지름 5cm, 살짝 넓어진다
        AddPart(root, "Head", new Vector3(0f, 0f, 0.09f), new Vector3(0.05f, 0.03f, 0.05f), bodyMat);

        // 렌즈: 손전등 상태에 따라 발광한다
        lensMat = RuntimeMaterials.CreateLit("Flashlight Lens", Color.white);
        RuntimeMaterials.SetEmission(lensMat, Color.black);
        propMats.Add(lensMat);
        AddPart(root, "Lens", new Vector3(0f, 0f, 0.122f), new Vector3(0.042f, 0.006f, 0.042f), lensMat);

        // 모형 그림자는 끈다 (손전등 빛에 자기 그림자가 생기는 것 방지)
        foreach (var r in root.GetComponentsInChildren<Renderer>())
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    static void AddPart(Transform root, string name, Vector3 pos, Vector3 scale, Material mat)
    {
        var part = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        part.name = name;
        Destroy(part.GetComponent<Collider>()); // 프리미티브 기본 콜라이더는 필요 없다
        part.transform.SetParent(root, false);
        part.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // 통 길이 방향을 앞(Z)으로
        part.transform.localPosition = pos;
        part.transform.localScale = scale;
        part.GetComponent<Renderer>().sharedMaterial = mat;
    }

    void OnDestroy()
    {
        if (clickClip != null) Destroy(clickClip);
        foreach (var m in propMats) if (m != null) Destroy(m);
        propMats.Clear();
        if (beamMesh != null) Destroy(beamMesh);
        if (beamMaterial != null) Destroy(beamMaterial);
    }

    // 빛 가장자리를 부드럽게 만드는 쿠키: 중심은 밝고 바깥 45%에서 서서히 0이 된다. 파일 없이 런타임에 만든다.
    const float CookieSoftStart = 0.55f; // 이 반경(0~1)부터 흐려지기 시작 (작을수록 더 부드럽다)
    static Texture2D softCookie;
    // 사람 손전등과 같은 모양을 봇/다른 PC 플레이어 손전등에도 입힌다 (한 곳에서 정한다: 밝기, 각도, 부드러운 가장자리, 팀별 사거리).
    // 사람 것과 위치도 같게: 눈높이에서 왼쪽 0.24m, 아래 0.19m, 앞 0.38+0.30m (Start의 prop + LampForward와 같은 값).
    // 눈높이 1.62m는 봇/원격 몸 기준 (모델 원점이 발). 그림자만 비용 때문에 다르다 (사람 것은 켬).
    public static readonly Vector3 BodyLampOffset = new Vector3(-0.24f, 1.62f - 0.19f, 0.38f + 0.30f); // 원격 플레이어 전용 값 (예전 LampForward 0.30 그대로 고정: 멀티 동작 불변)
    public static void StyleBodyLamp(Light l, Team team)
    {
        l.type = LightType.Spot;
        l.renderMode = LightRenderMode.ForcePixel;
        l.range = team == Team.Seeker ? SeekerOnVision : HiderOnVision;
        l.spotAngle = SpotAngle;
        l.innerSpotAngle = SpotAngle * 0.5f;
        l.intensity = LampIntensity;
        l.color = new Color(0.95f, 0.97f, 1f);
        l.cookie = MakeSoftCookie();
        l.shadows = LightShadows.None;
    }

    static Texture2D MakeSoftCookie()
    {
        if (softCookie != null) return softCookie;
        const int n = 128;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false); // 예전 Alpha8: 스포트 쿠키가 알파/RGB 어느 쪽을 읽어도 같게 둘 다 채운다
        tex.wrapMode = TextureWrapMode.Clamp;
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            float t = Mathf.Clamp01((1f - r) / (1f - CookieSoftStart));
            float a = t * t * (3f - 2f * t); // smoothstep
            byte v = (byte)(a * 255f);
            px[y * n + x] = new Color32(v, v, v, v);
        }
        tex.SetPixels32(px);
        tex.Apply();
        softCookie = tex;
        return tex;
    }

    // 짧은 스위치 클릭: 노이즈 + 고주파 사인, 빠른 지수 감쇠.
    static AudioClip MakeClick()
    {
        const int rate = 44100;
        int n = (int)(rate * 0.06f);
        var s = new float[n];
        var r = new System.Random(5);
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            s[i] = (Noise(r) * 0.6f + Mathf.Sin(2f * Mathf.PI * 1800f * t) * 0.4f) * Mathf.Exp(-t * 90f);
        }
        var clip = AudioClip.Create("FlashlightClick", n, 1, rate, false);
        clip.SetData(s, 0);
        return clip;
    }

    static float Noise(System.Random r)
    {
        return (float)r.NextDouble() * 2f - 1f;
    }
}


// 봇 손전등의 빛기둥: 사람 손전등과 같은 투명 원뿔(알파 블렌딩 전용 셰이더만 쓴다, 못 찾으면 끈다).
// 실제 빛은 Spot Light가 맡고 이 원뿔은 공기 중 빛줄기만 보여 준다. 앞에 벽이 있으면 거기서 끊는다.
public class BodyBeam : MonoBehaviour
{
    static Mesh sharedMesh;
    static Material sharedMat;
    Light lamp;
    MeshRenderer mr;
    Transform cone;

    public static void Attach(Light l)
    {
        // 안개를 무시하는 셰이더를 먼저 쓴다: 안개(검정 거리 컷) 너머 60m(BeamVision)에서도 빛기둥이 보여야 해서.
        // (예전 Particles/Alpha Blended는 안개가 적용돼서 시야 거리 밖의 빛기둥이 검게 지워졌다.)
        var shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
        if (shader == null) return; // 불투명으로 화면을 덮는 일이 없게: 셰이더가 없으면 빛기둥만 없다
        if (sharedMat == null)
        {
            sharedMat = new Material(shader) { name = "Body Beam" };
            if (sharedMat.HasProperty("_Color")) sharedMat.SetColor("_Color", Color.white);
            if (sharedMat.HasProperty("_TintColor")) sharedMat.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
            if (sharedMat.HasProperty("_ZWrite")) sharedMat.SetInt("_ZWrite", 0);
            if (sharedMat.HasProperty("_Cull")) sharedMat.SetInt("_Cull", 0);
            sharedMat.renderQueue = 3000;
        }
        if (sharedMesh == null) sharedMesh = MakeCone();
        var go = new GameObject("Body Beam");
        go.transform.SetParent(l.transform, false);
        go.transform.localPosition = new Vector3(0f, 0f, 0.03f);
        go.transform.localRotation = Quaternion.identity;
        go.AddComponent<MeshFilter>().sharedMesh = sharedMesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = sharedMat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        var b = go.AddComponent<BodyBeam>();
        b.lamp = l; b.mr = r; b.cone = go.transform;
        r.enabled = false;
    }

    void LateUpdate()
    {
        if (lamp == null || mr == null) return;
        if (!lamp.enabled) { mr.enabled = false; return; }
        float length = lamp.range;
        if (Physics.Raycast(lamp.transform.position, lamp.transform.forward, out var hit, lamp.range, ~0, QueryTriggerInteraction.Ignore)
            && hit.collider.transform.root != lamp.transform.root)
            length = Mathf.Max(0.35f, hit.distance - 0.08f);
        cone.localScale = Vector3.one * (length / Flashlight.SeekerOnVision);
        mr.enabled = length > 0.35f;
    }

    // 사람 것(BuildVolumetricBeam)과 같은 모양: 끝점 반지름 = tan(SpotAngle/2) * SeekerOnVision, 처음과 끝은 투명.
    static Mesh MakeCone()
    {
        const int radial = 32, rings = 10;
        float len = Flashlight.SeekerOnVision;
        float rad = Mathf.Tan(Flashlight.SpotAngle * 0.5f * Mathf.Deg2Rad) * len;
        var v = new Vector3[(rings + 1) * radial];
        var c = new Color[v.Length];
        var t = new int[rings * radial * 6];
        for (int ring = 0; ring <= rings; ring++)
        {
            float k = ring / (float)rings;
            float fade = Mathf.Sin(Mathf.PI * Mathf.Pow(k, 0.72f));
            for (int i = 0; i < radial; i++)
            {
                float a = i / (float)radial * Mathf.PI * 2f;
                v[ring * radial + i] = new Vector3(Mathf.Cos(a) * rad * k, Mathf.Sin(a) * rad * k, len * k);
                c[ring * radial + i] = new Color(0.78f, 0.86f, 1f, 0.09f * fade);
            }
        }
        int ti = 0;
        for (int ring = 0; ring < rings; ring++)
        for (int i = 0; i < radial; i++)
        {
            int a = ring * radial + i, b = ring * radial + (i + 1) % radial;
            int cc = (ring + 1) * radial + i, d = (ring + 1) * radial + (i + 1) % radial;
            t[ti++] = a; t[ti++] = cc; t[ti++] = b; t[ti++] = b; t[ti++] = cc; t[ti++] = d;
        }
        var m = new Mesh { name = "Body Beam Cone" };
        m.vertices = v; m.colors = c; m.triangles = t;
        m.RecalculateNormals();
        m.bounds = new Bounds(new Vector3(0f, 0f, len * 0.5f), new Vector3(rad * 2f, rad * 2f, len));
        return m;
    }
}
