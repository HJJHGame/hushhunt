using UnityEngine;
using UnityEngine.SceneManagement;

// 게임/환경/UI 컴포넌트의 부트스트랩 (issue #28).
// 예전에는 FirstPersonController.Awake가 플레이어 오브젝트에 전부 붙였다.
// 이제 이 클래스가 씬이 로드될 때마다 한 번 실행돼 역할을 나눈다.
// - 환경/UI: "GameSystems" 오브젝트에 씬당 하나씩만
// - 플레이어 본인의 몸/장비(PlayerBody, Flashlight): 플레이어 오브젝트에
//   (멀티플레이어가 되면 이 둘은 플레이어 프리팹 책임으로 옮긴다)
//
// RuntimeInitializeOnLoadMethod는 앱 시작 후 첫 씬에서 딱 한 번만 호출된다.
// 그래서 R 재시작/타이틀로(SceneManager.LoadScene) 뒤에는 sceneLoaded로 다시 붙여야 한다.
// 그러지 않으면 재시작한 씬에 메뉴/HUD/조명 연출이 하나도 없고 라운드도 시작되지 않는다.
public static class GameSystems
{
    const string RootName = "GameSystems";

    // 월드(나무/집/소품/구역/종이/소리/HUD 등)는 방장이 [게임 시작]을 눌러 판이 시작될 때 처음 만든다.
    // 타이틀/방 화면에서는 어두운 밤하늘과 바닥만 보인다. 장면을 다시 불러오면 다시 false.
    public static bool WorldBuilt { get; private set; }
    static readonly System.Collections.Generic.List<GameObject> hiddenWorld = new System.Collections.Generic.List<GameObject>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        // 도메인 리로드를 끈 에디터 설정에서도 핸들러가 중복 등록되지 않게 먼저 뺀다.
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Setup();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // Additive 로드(보조 씬)에는 시스템을 다시 붙이지 않는다.
        if (mode == LoadSceneMode.Single) Setup();
    }

    // 여러 번 불려도 안전하다 (이미 있는 컴포넌트는 건너뛴다).
    static void Setup()
    {
        // 플레이어가 없는 씬(타이틀 전용 씬 등)에는 게임 시스템이 필요 없다.
        WorldBuilt = false;
        // hiddenWorld는 비우지 않는다: Setup이 같은 장면에서 두 번 불리면 이미 숨긴 물건을 잊어버려 집/나무가 영영 안 돌아왔다.
        // (장면을 다시 불러오면 옛 물건은 null이 되어 되살릴 때 건너뛴다)
        var fpc = Object.FindFirstObjectByType<FirstPersonController>();
        if (fpc == null) return;

        var root = GameObject.Find(RootName);
        if (root == null) root = new GameObject(RootName);

        // 타이틀 동안 장면에 미리 놓인 나무/집/소품/지도를 숨긴다 (바닥, 하늘, 조명, 플레이어는 남긴다).
        HideWorld();

        // 타이틀에서도 필요한 것만 먼저 붙인다: 밤 분위기(하늘/안개)와 메뉴.
        AddOnce<NightAtmosphere>(root); // 밤 조명/안개
        AddOnce<NightSky>(root);        // 별/달
        AddOnce<HorrorOverlay>(root);   // 비네팅/그레인
        AddOnce<MainMenu>(root);        // 타이틀/일시정지/설정 메뉴

        FinishPlayerSetup(fpc);
    }

    static void HideWorld()
    {
        var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
        foreach (var go in roots)
        {
            string n = go.name;
            if (n == WorldConfig.Names.PineTree || n == WorldConfig.Names.Rock || n == WorldConfig.Names.FallenLog
                || n == WorldConfig.Names.Stump || n == WorldConfig.Names.OldFence || n == WorldConfig.Names.House)
                HideOne(go);
        }
        foreach (var fp in Object.FindObjectsByType<HouseFootprint>(FindObjectsSortMode.None)) HideOne(fp.gameObject);
        foreach (var mm in Object.FindObjectsByType<Minimap>(FindObjectsSortMode.None)) HideOne(mm.gameObject); // 지도는 집 위치가 정해진 뒤에 만든다
    }

    static void HideOne(GameObject go)
    {
        if (go == null || !go.activeSelf) return;
        go.SetActive(false);
        hiddenWorld.Add(go);
    }

    // 판이 시작될 때 한 번: 숨긴 장면 물건을 되살리고 월드 시스템을 붙인다. (붙이는 즉시 Awake가 돌아 배치가 만들어진다.)
    // 시작 단계(PhaseChanged)를 듣는 컴포넌트가 Start까지 끝낸 뒤 단계가 바뀌도록, 부르는 쪽이 두 프레임 기다린다.
    public static void BuildWorld()
    {
        if (WorldBuilt) return;
        WorldBuilt = true;
        foreach (var go in hiddenWorld) if (go != null) go.SetActive(true);
        hiddenWorld.Clear();
        var fpc = Object.FindFirstObjectByType<FirstPersonController>();
        if (fpc == null) return;
        var root = GameObject.Find(RootName);
        if (root == null) root = new GameObject(RootName);

        AddOnce<Crosshair>(root);       // 크로스헤어
        AddOnce<SpruceForest>(root);    // 가문비 모델 숲 (모델 없으면 아무것도 안 함)
        AddOnce<HouseGlow>(root);       // 집 창문 빛
        AddOnce<GroundTexture>(root);   // 바닥 텍스처
        AddOnce<PropTextures>(root);    // 집/소품 질감
        AddOnce<WallTextures>(root);    // 모든 벽 질감 (집 벽 이어 붙이기, 가장자리/구역 돌벽)
        AddOnce<RockScatter>(root);     // 소품 모델 배치 (PropLayout이 정한 자리, 모델 없으면 건너뜀)
        AddOnce<GroundCover>(root);     // 숲 바닥 덮개 (폴더에 넣으면 흩뿌림)
        AddOnce<LawnTufts>(root);       // 바닥 잔디 (lawn-tufts 모델이 있을 때만)
        AddOnce<Zones>(root);           // 봉쇄 구역 5곳 (돌벽, 수색 시작 때 사라짐)
        Bot.AssignSoloTeams();          // 싱글: 플레이어 팀을 랜덤으로 (봇 5마리와 함께 3:3). 봇이 없으면(멀티) 아무 일 없음
        AddOnce<RandomizeLayout>(root); // 매 판 집/나무/스폰 재배치
        Bot.PlaceAtSpawns();            // 봇을 이 판 구역/숨는 위치의 고정 자리로 옮긴다 (봇이 없으면 아무 일 없음)
        AddOnce<Armory>(root);          // 종이 카운터/무장 규칙 (술래 시작 무장, 6장 완료 시 숨는 팀 전원 무장)
        AddOnce<EscapeGate>(root);      // 탈출구 (종이 6장 완료 시 열림)
        AddOnce<TreePaper>(root);       // 나무에 붙은 A4 용지
        AddOnce<SimplifiedTestMode>(root); // 테스트: 나무/땅만 남기기 (WorldConfig.SimplifiedTestMode)
        AddOnce<FogMotes>(root);        // 떠다니는 먼지 입자
        AddOnce<AmbientSound>(root);    // 바람/먼 소리
        AddOnce<Inventory>(root);       // 인벤토리 (항상 표시, 가진 것만 차례로)
        AddOnce<FlashlightBeacons>(root); // 멀리서 보이는 다른 사람 손전등 점
        AddOnce<Spectator>(root);       // 사망 후 같은 팀 생존자 시점 관전
        AddOnce<Heartbeat>(root);       // 가까운 술래가 있으면 심장박동 (숨는 팀)
        AddOnce<PlayerHud>(root);       // 스태미나/손전등 표시
        Debug.Log("[HushHunt] 월드 생성 (판 시작): 시드 " + RandomizeLayout.SharedSeed);
    }

    static void FinishPlayerSetup(FirstPersonController fpc)
    {
        if (fpc.GetComponent<PlayerBody>() == null) fpc.gameObject.AddComponent<PlayerBody>();
        if (fpc.GetComponent<Flashlight>() == null) fpc.gameObject.AddComponent<Flashlight>();
        if (fpc.GetComponent<Health>() == null) fpc.gameObject.AddComponent<Health>(); // 체력 100
        // 혼자 테스트: 봇이 있으면 플레이어는 잡는 팀으로 시작하고 봇이 숨는 팀이 된다 (G로 서로 바뀜).
        bool seekerStart = Bot.Enabled;
        fpc.GetComponent<Health>().team = seekerStart ? Team.Seeker : Team.Hider;
        fpc.GetComponent<Health>().CharId = 0; // 싱글 캐릭터 번호: 플레이어가 처음 조종하는 캐릭터 (봇은 1~5)
        GameManager.LocalRole = seekerStart ? GameManager.Role.Seeker : GameManager.Role.Hider;
        if (fpc.GetComponent<GunHolder>() == null) fpc.gameObject.AddComponent<GunHolder>(); // 총/탄
        if (fpc.GetComponent<HeldWeapon>() == null) fpc.gameObject.AddComponent<HeldWeapon>(); // 들고 있는 무기 표시

        Bot.EnsureSpawned(); // 혼자 테스트용 봇 (플레이어의 상대 팀)
    }

    static void AddOnce<T>(GameObject root) where T : Component
    {
        // 기존 씬에 이미 같은 컴포넌트가 있으면 중복으로 붙이지 않는다.
        if (Object.FindFirstObjectByType<T>() != null) return;
        root.AddComponent<T>();
    }
}
