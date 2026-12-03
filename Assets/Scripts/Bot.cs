using UnityEngine;

// 싱글플레이용 봇 BotCount마리. 걸음 소리는 기본 걸음 범위(12m) 안에서만 3D로 들린다.
// 플레이어와 같은 몸 모델을 쓰고, 계속 돌아다니며, 손전등을 들고 다닌다 (몸에 붙는 빛은 없다).
// 5마리 중 2마리는 플레이어 편, 3마리는 상대 팀 (3:3). G를 누르면 살아 있는 상대 팀 캐릭터 하나와 조종을 맞바꾼다(빙의). 쏘지는 않는다.
// Health/GunHolder를 그대로 써서 피해, 숨는 시간 규칙, 사망, 관전 규칙이 플레이어와 같다.
[DefaultExecutionOrder(50)]
public class Bot : MonoBehaviour
{
    public static bool Enabled = true;     // 싱글플레이에서는 봇을 만든다. 멀티플레이가 켜지면 NetAvatars가 끈다
    public const int BotCount = 5;         // 싱글플레이 봇 수 (2026-11-30 희재: 5마리)
    public static Bot Instance { get; private set; }

    public const float Speed = MatchRules.BotSpeed;             // 걷는 속도. 값은 MatchRules에서 바꾼다
    public const float RetargetSeconds = MatchRules.BotRetargetSeconds;
    public const float WanderRadius = MatchRules.BotWanderRadius;
    public const float GrindWait = MatchRules.GrindSeconds;     // 수색 시작 뒤 술래가 멈춰 있는 시간 (Zones 돌 소리와 같은 값)

    // 술래 봇 추격 (수색 시간에만): 플레이어가 숨는 팀이고 살아 있을 때, 가까우면 소리로, 멀면 시야(벽에 안 막힘)로 알아채고 쫓는다.
    // 놓치면 마지막으로 본 자리까지 가 보고 LoseSeconds 뒤에 다시 돌아다닌다. 아직 쏘지는 않는다 (3m 앞에서 멈춘다).
    public const float ChaseSpeed = MatchRules.BotChaseSpeed;   // 추격 속도. 값은 MatchRules에서 바꾼다
    // 봇도 사람과 같은 시야: 팀과 손전등 켬/끔에 따라 술래 20/10m, 숨는 쪽 30/15m (MatchRules). 봇 전용 값은 없다.
    float DetectRange => health.team == Team.Seeker ? (health.LampOn ? MatchRules.SeekerOnVision : MatchRules.SeekerOffVision) : (health.LampOn ? MatchRules.HiderOnVision : MatchRules.HiderOffVision);
    public const float HearRange = MatchRules.FootstepHearDistance; // 이 안에서는 벽 뒤여도 발소리를 듣는다. 발소리 거리는 MatchRules.FootstepHearDistance 하나만 바꾼다
    public const float LoseSeconds = MatchRules.BotLoseSeconds;
    public const float ChaseStopDist = MatchRules.BotChaseStopDist;
    FirstPersonController playerFpc;
    Health playerHp;
    Vector3 lastSeen;
    float chaseUntil, nextSightAt, giveUpUntil, sidestepUntil;
    int stuckCount, sideSign = 1;

    Health health;
    GunHolder gun;
    CharacterController cc;
    GameManager gm;
    Transform visual;
    readonly System.Collections.Generic.List<Material> mats = new System.Collections.Generic.List<Material>();
    readonly System.Collections.Generic.List<Color> baseColors = new System.Collections.Generic.List<Color>();
    Light lamp;      // 손에 든 손전등 (몸에 붙는 빛은 없다)
    RemoteLamp beacon; // 멀리서 보이는 빛의 점 표시용
    Vector3 target;
    Vector3 lastPos;
    float retargetAt, nextStuckCheck, vy, seekFrom = -100f;
    bool tipped, hiddenNow;

    // 봇 시작 자리: 술래는 구역 안 고정 지점, 숨는 팀은 판마다 새로 뽑힌 각자의 지점을 쓴다.
    // 팀 구성: 5마리 중 AllyCount마리는 플레이어와 같은 팀(2), 나머지(3)는 반대 팀. G(조종 이전)를 눌러도 3:3 구성은 그대로다.
    public const int AllyCount = 2;
    bool ally;            // 플레이어와 같은 팀인 봇
    int groupIdx, groupN; // 같은 편 안에서의 번호/인원 (시작 자리 배치용)
    // 월드는 판이 시작될 때(BuildWorld) 새로 정해지므로, 그때 PlaceAtSpawns가 이 자리로 다시 옮긴다.
    // - 술래: 그 판 봉쇄 구역 안의 시작점 3곳(Zones.SeekerSpawnPoint 0~2)을 쓴다. 플레이어가 술래면 0번은 플레이어 자리라 봇은 1번부터.
    // - 숨는 팀: 이 판에 따로 뽑힌 시작 위치 3곳(RandomizeLayout.HiderSpawns)을 한 명씩 쓴다. 모두 구역 밖이고 서로 10m 이상 떨어져 있다.
    //   플레이어가 숨는 팀이면 [0]이 플레이어 자리라 봇은 1번부터. 자리를 못 뽑았으면 첫 자리(HiderSpawn)에 모인다.
    public static Vector3 HiderStart()
    {
        Vector3 c = RandomizeLayout.HiderSpawn;
        return c == Vector3.zero ? Zones.HiderSpawnPoint() : c; // 아직 정해지지 않았으면 구역 밖 아무 곳
    }
    static Vector3 FixedSpot(Team team, int k, int n, bool playerSeeker)
    {
        if (team == Team.Seeker) return Zones.SeekerSpawnPoint(k + (playerSeeker ? 1 : 0));
        int idx = k + (playerSeeker ? 0 : 1); // 플레이어가 숨는 팀이면 [0]은 플레이어 자리
        Vector3 p = idx >= 0 && idx < RandomizeLayout.HiderSpawns.Length ? RandomizeLayout.HiderSpawns[idx] : Vector3.zero;
        return p == Vector3.zero ? HiderStart() : p;
    }

    // 판이 시작되어 월드(술래 구역, 숨는 팀 시작 위치)가 새로 정해진 직후, 봇을 제 자리로 옮긴다.
    // 봇은 타이틀 장면이 만들어질 때 먼저 생기는데 그때는 구역이 아직 임시 값이라 자리가 어긋났었다. 봇이 없으면(진짜 멀티) 아무 일도 없다.
    public static void PlaceAtSpawns()
    {
        var bots = Object.FindObjectsByType<Bot>(FindObjectsSortMode.None);
        if (bots.Length == 0) return;
        var player = Object.FindFirstObjectByType<FirstPersonController>();
        var ph = player != null ? player.GetComponent<Health>() : null;
        bool playerSeeker = ph != null && ph.team == Team.Seeker;
        foreach (var b in bots)
            if (b != null && b.health != null) b.MoveTo(FixedSpot(b.health.team, b.groupIdx, b.groupN, playerSeeker));
    }

    // 씬마다 한 번 만든다 (GameSystems가 부른다).
    public static void EnsureSpawned()
    {
        if (!Enabled || Object.FindFirstObjectByType<Bot>() != null) return;
        var player = Object.FindFirstObjectByType<FirstPersonController>();
        var ph = player != null ? player.GetComponent<Health>() : null;
        Team playerTeam = (ph != null && ph.team == Team.Seeker) ? Team.Seeker : Team.Hider;
        Team opp = playerTeam == Team.Seeker ? Team.Hider : Team.Seeker;
        lastPossessCharId = -1; // 조종 이전 순번 처음부터

        for (int i = 0; i < BotCount; i++)
        {
            var go = new GameObject("Bot " + (i + 1));
            // 같은 지점에 겹쳐 나오지 않게 스폰 주변으로 조금씩 흩뿌린다.
            bool isAlly = i < AllyCount;               // 앞 2마리는 내 편, 나머지 3마리는 상대 팀
            Team botTeam = isAlly ? playerTeam : opp;
            int gi = isAlly ? i : i - AllyCount, gn = isAlly ? Mathf.Min(AllyCount, BotCount) : BotCount - AllyCount;
            go.transform.position = FixedSpot(botTeam, gi, gn, playerTeam == Team.Seeker);
            var c = go.AddComponent<CharacterController>();
            c.height = 2f; c.radius = 0.4f; c.center = Vector3.zero;
            var h = go.AddComponent<Health>();
            h.team = botTeam;
            h.CharId = 1 + i; // 캐릭터 번호 (봇 1~5, 플레이어 시작 캐릭터는 0). G로 조종이 옮겨 가도 캐릭터를 따라간다
            go.AddComponent<GunHolder>();
            var nb = go.AddComponent<Bot>();
            nb.ally = isAlly; nb.groupIdx = gi; nb.groupN = gn;
        }
    }

    void Awake()
    {
        Instance = this;
        health = GetComponent<Health>();
        gun = GetComponent<GunHolder>();
        cc = GetComponent<CharacterController>();
        BuildVisual();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (gm != null) gm.PhaseChanged -= OnPhase;
        if (propMat != null) Destroy(propMat);
    }

    void Start()
    {
        gm = FindFirstObjectByType<GameManager>();
        if (gm != null) gm.PhaseChanged += OnPhase;
        health.Died += OnDied;
        lastPos = transform.position;
        Refresh();
        PickTarget();
    }

    void OnPhase(GameManager.Phase p)
    {
        if (p == GameManager.Phase.Seeking) seekFrom = Time.time;
    }

    void OnDied(Health h)
    {
        // 쓰러진 모습: 눕히고 불빛을 끈다. 몸은 남는다.
        tipped = true;
        if (visual != null) { visual.localRotation = Quaternion.Euler(90f, 0f, 0f); visual.localPosition = new Vector3(0f, -0.8f, 0f); }
        if (lamp != null) lamp.enabled = false;
        if (beacon != null) beacon.on = false;
        foreach (var m in mats) RuntimeMaterials.SetEmission(m, Color.black);
    }

    // 팀 색: 내 팀은 청록, 상대 팀은 빨강. 어느 팀을 잡아도 내 화면에서는 이 기준으로 보인다. 살아나면 다시 세우고 불을 켠다.
    void Refresh()
    {
        var lp = FindFirstObjectByType<FirstPersonController>();
        var lh = lp != null ? lp.GetComponent<Health>() : null;
        bool mine = lh != null && health.team == lh.team;
        Color col = mine ? new Color(0.1f, 1f, 0.8f) : new Color(1f, 0.15f, 0.1f);
        // 플레이어와 같은 몸 모델(PlayerBody)의 재질에 팀 색을 섞는다. 발광은 끈다.
        for (int i = 0; i < mats.Count; i++)
        {
            mats[i].color = Color.Lerp(baseColors[i], col, 0.55f); // 팀 색은 색만 섞는다 (자체 발광 없음: 예전엔 col*1.6 발광을 줘서 몸이 빛났다)
            RuntimeMaterials.SetEmission(mats[i], Color.black);
        }
        if (lamp != null)
        {
            lamp.range = health.team == Team.Seeker ? Flashlight.SeekerOnVision : Flashlight.HiderOnVision;
            lamp.enabled = !hiddenNow && health.LampOn; // 캐릭터의 손전등 켬/끔을 따른다
        }
        if (beacon != null) { beacon.team = health.team; beacon.on = lamp != null && lamp.enabled; }
        if (tipped && visual != null) { visual.localRotation = Quaternion.identity; visual.localPosition = Vector3.zero; }
        tipped = false;
    }

    void BuildVisual()
    {
        // 플레이어와 같은 몸(PlayerBody: 몸통/머리/후드/배낭/팔다리, 걸을 때 다리 흔들림). 봇은 전신이 보인다.
        var foot = GetComponent<Footsteps>();
        if (foot == null) { foot = gameObject.AddComponent<Footsteps>(); foot.volume = 1f; } // 발소리 범위는 Footsteps.HearDistance (30m) 하나로 통일
        var body = GetComponent<PlayerBody>();
        if (body == null) body = gameObject.AddComponent<PlayerBody>();
        body.SetFirstPerson(false);
        visual = transform.Find("Character Model");
        if (visual != null)
            foreach (var r in visual.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var m = r.sharedMaterial;
                if (m != null && !mats.Contains(m)) { mats.Add(m); baseColors.Add(m.color); }
            }

        // 손에 든 손전등: 몸 앞을 비추는 스폿 라이트. 모양/색은 상대 플레이어 손전등(NetAvatars)과 같게 맞춘다.
        // 그림자는 비용상 끈다 (봇 5개에 그림자를 켜면 무겁다). 몸에 붙는 다른 빛은 없다 (희재 지시, 2026-11-30).
        // 왼팔을 앞으로 뻗어(PlayerBody.holdLampArm, 80도) 손에 손전등 모형을 쥐고, 빛은 모형 렌즈 면에서 나온다.
        // 봇 원점은 컨트롤러 중심(발은 -1m). 왼팔 축 (-6u,-1+24u,0), u=0.058 -> (-0.348, 0.392, 0). 손 중심은 축에서 10u(0.58m) 아래로
        // 80도 앞으로 든 방향 (0,-0.174,0.985) -> (-0.348, 0.291, 0.571). 모형은 이 손 중심에서 앞으로 길이 0.16m(렌즈 면 +0.09).
        body.holdLampArm = true;
        Vector3 hand = new Vector3(-0.348f, 0.291f, 0.571f);
        if (visual != null)
        {
            var mat = RuntimeMaterials.CreateLit("Bot Flashlight Body", new Color(0.13f, 0.13f, 0.14f), 0.55f);
            propMat = mat;
            AddBotProp(visual, "Flashlight Body", hand + new Vector3(0f, 0f, 0.02f), new Vector3(0.035f, 0.07f, 0.035f), mat);   // 통: 손 중심 -0.06 ~ +0.10
            AddBotProp(visual, "Flashlight Head", hand + new Vector3(0f, 0f, 0.11f), new Vector3(0.055f, 0.02f, 0.055f), mat);  // 머리: 앞 +0.09 ~ +0.13
        }
        var fl = new GameObject("Bot Flashlight");
        fl.transform.SetParent(transform, false);
        fl.transform.localPosition = hand + new Vector3(0f, 0f, 0.14f); // 렌즈 면(앞 0.13m) 바로 앞. 눈높이 오프셋 아님
        fl.transform.localRotation = Quaternion.identity; // 정면 수평
        lamp = fl.AddComponent<Light>();
        Flashlight.StyleBodyLamp(lamp, health != null ? health.team : Team.Hider); // 사람과 같은 밝기/각도/쿠키/사거리 (Refresh가 팀 바뀔 때 사거리를 다시 정한다)
        beacon = fl.AddComponent<RemoteLamp>();
        BodyBeam.Attach(lamp); // 사람과 같은 옅은 빛기둥 (알파 블렌딩, 앞에 벽이 있으면 거기서 끊김)
    }

    Material propMat;

    // 손전등 모형 조각 (원통, 길이 방향 앞). 콜라이더/그림자 없음, 몸(visual)에 붙어서 같이 눕고 숨는다.
    static void AddBotProp(Transform parent, string name, Vector3 pos, Vector3 scale, Material m)
    {
        var p = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        p.name = name;
        Destroy(p.GetComponent<Collider>());
        p.transform.SetParent(parent, false);
        p.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        p.transform.localPosition = pos;
        p.transform.localScale = scale;
        var r = p.GetComponent<Renderer>();
        r.sharedMaterial = m;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    void Update()
    {
        if (health == null) return;
        if (gm == null) gm = FindFirstObjectByType<GameManager>();
        // 타이틀(판 시작 전)에는 모든 봇을 숨긴다. 숨는 시간 동안 잡는 팀 봇은 보이면 안 된다 (맵 밖에 있는 것으로 친다).
        bool hide = gm != null && (gm.CurrentPhase == GameManager.Phase.Waiting
            || (gm.CurrentPhase == GameManager.Phase.Hiding && health.team == Team.Seeker));
        if (hide != hiddenNow)
        {
            hiddenNow = hide;
            if (visual != null) visual.gameObject.SetActive(!hide);
            if (lamp != null) lamp.enabled = !hide && !health.IsDead && health.LampOn;
            if (beacon != null) beacon.on = lamp != null && lamp.enabled;
            if (cc != null) cc.enabled = !hide && !health.IsDead; // 숨어 있는 동안은 부딪히지도 않게
        }
        if (MainMenu.IsMenuOpen) return;
        // 봇 몸에 있는 캐릭터는 달리지 않으므로 스태미나를 회복한다 (조종을 옮겨 올 때 이 값이 보인다).
        if (health.StoredStamina01 < 1f)
        {
            health.StoredStamina01 = Mathf.Min(1f, health.StoredStamina01 + MatchRules.StaminaRegenPerSecond / MatchRules.StaminaMax * Time.deltaTime);
            if (health.StoredExhausted && health.StoredStamina01 >= 0.25f) health.StoredExhausted = false; // FirstPersonController.resumeThreshold와 같은 값
        }
        // G: 싱글플레이에서만 조종 이전 (멀티에서는 아무 일도 없다). 봇이 여럿이라 Instance인 봇 하나만 키를 처리한다.
        // 술래가 풀려난 뒤(수색 시작 + 맷돌 소리 대기 GrindWait)부터 판이 끝나기 전까지만 눌러진다.
        if (this == Instance && !NetAvatars.RealMulti && Input.GetKeyDown(KeyCode.G)
            && gm != null && !gm.paused
            && gm.CurrentPhase == GameManager.Phase.Seeking && Time.time >= seekFrom + GrindWait)
            Possess();
        if (health.IsDead) return;
        if (gm == null || gm.paused) return;
        var ph = gm.CurrentPhase;
        if (ph != GameManager.Phase.Hiding && ph != GameManager.Phase.Seeking) return;
        // 잡는 팀은 숨는 시간엔 움직이지 못하고, 수색이 시작돼도 돌 소리가 끝날 때까지 멈춘다 (플레이어와 같은 규칙).
        if (health.team == Team.Seeker)
        {
            if (ph == GameManager.Phase.Hiding) return;
            if (Time.time < seekFrom + GrindWait) return;
        }

        Vector3 cp = Vector3.zero;
        bool chase = health.team == Team.Seeker && ph == GameManager.Phase.Seeking && Time.time >= giveUpUntil && ChaseTarget(out cp);
        Vector3 to = (chase ? cp : target) - transform.position; to.y = 0f;
        if (!chase && (to.magnitude < 1.5f || Time.time > retargetAt)) PickTarget();
        Vector3 dir = to.sqrMagnitude > 0.01f ? to.normalized : transform.forward;

        // 막혀서 못 움직이면(나무 등) 새 목적지로.
        if (Time.time >= nextStuckCheck)
        {
            Vector3 d = transform.position - lastPos; d.y = 0f;
            if (!chase)
            {
                if (d.magnitude < 0.35f) PickTarget();
                stuckCount = 0;
            }
            else if (to.magnitude > ChaseStopDist + 1f && d.magnitude < 0.35f)
            {
                // 추격 중 막혔다 (시야는 트이는데 낮은 바위/울타리/모서리에 걸림): 1초 옆으로 비켜 걷고, 방향을 바꿔 가며 3번 막히면 2초 추격을 포기하고 돌아다닌다.
                stuckCount++;
                sideSign = -sideSign;
                sidestepUntil = Time.time + 1f;
                if (stuckCount >= 3) { stuckCount = 0; giveUpUntil = Time.time + 2f; chaseUntil = 0f; PickTarget(); }
            }
            else stuckCount = 0;
            lastPos = transform.position;
            nextStuckCheck = Time.time + 0.8f;
        }

        if (chase && Time.time < sidestepUntil) dir = Quaternion.Euler(0f, 90f * sideSign, 0f) * dir; // 막혔을 때 옆으로 비켜 걷기
        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), 1f - Mathf.Exp(-8f * Time.deltaTime));
        vy = cc.isGrounded ? -1f : vy - 20f * Time.deltaTime;
        Vector3 v = transform.forward * (chase ? (to.magnitude < ChaseStopDist ? 0f : ChaseSpeed) : Speed);
        v.y = vy;
        cc.Move(v * Time.deltaTime);
    }

    // 쫓을 위치를 구한다. 쫓지 않으면 false. 시야 검사는 0.2초마다 한 번만 (봇 3마리라 가볍다).
    bool ChaseTarget(out Vector3 pos)
    {
        pos = lastSeen;
        if (playerFpc == null) { playerFpc = Object.FindFirstObjectByType<FirstPersonController>(); playerHp = playerFpc != null ? playerFpc.GetComponent<Health>() : null; }
        if (playerFpc == null || playerHp == null || playerHp.IsDead || playerHp.team != Team.Hider) { chaseUntil = 0f; return false; }
        Vector3 pp = playerFpc.transform.position;
        if (Time.time >= nextSightAt)
        {
            nextSightAt = Time.time + 0.2f;
            Vector3 flat = pp - transform.position; flat.y = 0f;
            float d = flat.magnitude;
            bool seen = d <= HearRange;
            if (!seen && d <= DetectRange)
            {
                Vector3 from = transform.position + Vector3.up * 0.6f; // 봇 머리 높이 (원점이 몸 중심)
                RaycastHit hit;
                seen = !Physics.Linecast(from, pp, out hit, ~0, QueryTriggerInteraction.Ignore) || hit.collider.transform.root == playerFpc.transform.root;
            }
            if (seen) { lastSeen = pp; chaseUntil = Time.time + LoseSeconds; }
        }
        if (Time.time >= chaseUntil) return false;
        pos = lastSeen;
        return true;
    }

    void PickTarget()
    {
        float lim = WorldConfig.Half - 8f;
        Vector3 p = transform.position;
        for (int i = 0; i < 30; i++)
        {
            Vector2 o = Random.insideUnitCircle * WanderRadius;
            float x = Mathf.Clamp(p.x + o.x, -lim, lim), z = Mathf.Clamp(p.z + o.y, -lim, lim);
            if (health.team == Team.Hider && Zones.Contains(x, z, 3f)) continue; // 숨는 팀은 봉쇄 구역 밖에서만
            target = new Vector3(x, p.y, z);
            break;
        }
        retargetAt = Time.time + RetargetSeconds;
    }

    void MoveTo(Vector3 pos)
    {
        cc.enabled = false;
        transform.position = pos;
        cc.enabled = !hiddenNow;
        lastPos = pos;
        vy = 0f;
        PickTarget();
    }

    // 싱글플레이 판 시작: 플레이어의 팀을 반반 확률로 뒤집고(랜덤 배정), 봇 5마리 팀도 같이 맞춰 3:3을 유지한다.
    // 봇이 없으면(진짜 멀티) 아무 일도 하지 않는다. GameSystems가 RandomizeLayout 전에 부른다.
    public static void AssignSoloTeams()
    {
        var bots = Object.FindObjectsByType<Bot>(FindObjectsSortMode.None);
        if (bots.Length == 0) return;
        var player = Object.FindFirstObjectByType<FirstPersonController>();
        var ph = player != null ? player.GetComponent<Health>() : null;
        if (ph == null) return;
        if (Random.value < 0.5f) // 반반이면 이번 판은 모두 반대 팀으로
        {
            ph.team = ph.team == Team.Seeker ? Team.Hider : Team.Seeker;
            foreach (var b in bots)
                if (b != null && b.health != null)
                    b.health.team = b.health.team == Team.Seeker ? Team.Hider : Team.Seeker;
        }
        GameManager.LocalRole = ph.team == Team.Seeker ? GameManager.Role.Seeker : GameManager.Role.Hider;
        foreach (var b in bots)
            if (b != null && b.health != null)
            {
                b.ally = b.health.team == ph.team;
                b.Refresh();
            }
    }

    static int lastPossessCharId = -1; // 마지막으로 조종을 옮겨 간 캐릭터 번호 (G 대상 순회용)

    // G(조종 이전, 싱글플레이 전용): 살아 있는 상대 팀 캐릭터 하나와 조종을 맞바꾼다.
    // 팀을 바꾸거나 새로 만들거나 살리거나 순간이동하는 게 아니라, 내가 상대 캐릭터의 몸으로 들어가고
    // 내가 타고 있던 몸은 봇이 그대로 이어받는다. 캐릭터의 팀/체력/번호/무기는 그 캐릭터를 따라간다.
    // 대상은 캐릭터 번호 순으로 돌아가며 고른다. 살아 있는 상대가 없으면(전멸/탈출) 아무 일도 없다.
    public static void Possess()
    {
        var player = Object.FindFirstObjectByType<FirstPersonController>();
        if (player == null) return;
        var ph = player.GetComponent<Health>();
        var pg = player.GetComponent<GunHolder>();
        if (ph == null || pg == null || ph.IsDead || pg.Escaped) return; // 내 캐릭터가 죽었거나 탈출했으면 못 바꾼다

        var bots = Object.FindObjectsByType<Bot>(FindObjectsSortMode.None);
        Bot pick = null, first = null;
        foreach (var b in bots)
        {
            if (b == null || b.health == null || b.gun == null) continue;
            if (b.health.team == ph.team || b.health.IsDead || b.gun.Escaped) continue; // 같은 편, 죽은 캐릭터, 탈출한 캐릭터는 제외
            if (first == null || b.health.CharId < first.health.CharId) first = b;
            if (b.health.CharId > lastPossessCharId && (pick == null || b.health.CharId < pick.health.CharId)) pick = b;
        }
        if (pick == null) pick = first; // 한 바퀴 돌아 번호가 제일 작은 대상
        if (pick == null) return; // 살아 있는 상대가 없다 (판이 끝났거나 숨는 팀이 탈출한 상태)
        int newId = pick.health.CharId;

        // 자리와 바라보는 방향을 맞바꾼다 (둘 다 컨트롤러를 잠시 꺼서 충돌 상태가 꼬이지 않게).
        var pcc = player.GetComponent<CharacterController>();
        Vector3 pp = player.transform.position, bp = pick.transform.position;
        Quaternion pr = player.transform.rotation, br = pick.transform.rotation;
        if (pcc != null) pcc.enabled = false;
        pick.cc.enabled = false;
        player.transform.position = bp; player.transform.rotation = br;
        pick.transform.position = pp; pick.transform.rotation = pr;
        if (pcc != null) pcc.enabled = true;
        pick.cc.enabled = !pick.hiddenNow;

        // 캐릭터 상태(팀/체력/번호, 무기/탄/종이/탈출)를 맞바꾼다.
        var pfl = player.GetComponent<Flashlight>();
        if (pfl != null) ph.LampOn = pfl.IsOn; // 내 캐릭터의 손전등 켬/끔도 캐릭터에 적어 둔다
        player.SaveStaminaTo(ph); // 내 캐릭터의 스태미나를 캐릭터에 적어 두고, 아래 교환 뒤 새 캐릭터 값을 읽는다
        ph.SwapStateWith(pick.health);
        player.LoadStaminaFrom(ph);
        if (pfl != null) pfl.SetOn(ph.LampOn); // 새 캐릭터의 손전등 상태로 맞춘다 (봇 몸은 아래 Refresh가 따른다)
        pg.SwapStateWith(pick.gun);
        lastPossessCharId = newId;
        GameManager.LocalRole = ph.team == Team.Seeker ? GameManager.Role.Seeker : GameManager.Role.Hider;

        // 봇 편 가르기와 표시(팀 색/손전등 사거리)를 새 팀에 맞춘다.
        foreach (var b in bots)
        {
            if (b == null || b.health == null) continue;
            b.ally = b.health.team == ph.team;
            b.Refresh();
        }
        // 내가 나온 몸(이제 봇이 탄다)은 추격을 끊고 새 목적지를 찾는다.
        pick.chaseUntil = 0f;
        pick.vy = 0f;
        pick.MoveTo(pick.transform.position); // 제자리에서 상태 정리 (콜라이더/목적지/마지막 위치)
    }
}
