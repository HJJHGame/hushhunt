using System.Collections.Generic;
using UnityEngine;
#if MIRROR
using Mirror;
#endif

// 다른 PC 플레이어의 "맞는 곳" 표시. 총알 광선이 이걸 맞으면 GunHolder가 호스트에게 알린다.
// (Mirror 없이도 컴파일되도록 #if 밖에 둔다.)
public class RemoteHitProxy : MonoBehaviour
{
    public int id;
    public Team team;
    public bool dead;
}

#if MIRROR
// 위치 메시지. Mirror 웨이버가 읽고 쓰는 코드를 만들어 주므로 최상위 타입으로 둔다.
public struct PoseMsg : NetworkMessage
{
    public int id;       // 보낸 사람 번호 (서버가 채운다)
    public Vector3 feet; // 발 위치
    public float yaw;    // 좌우 방향(도)
    public byte team;    // 0 = 숨는 팀, 1 = 잡는 팀 (서버가 채운다. 호스트 본인 것은 호스트가 보낸 값)
    public bool dead;    // 죽었는지 (죽은 사람은 맞지 않는다)
    public bool escaped; // 탈출구로 탈출했는지 (방장이 승리 판정에 쓴다)
    public byte weapon;  // 들고 있는 무기 (WeaponKind 값, 0 = 없음). 상대 화면의 블록 인간형이 들고 있게 한다
    public bool light;   // 손전등이 켜져 있는지 (상대 화면에 불빛으로 보인다)
    public bool sprint;  // 달리는 중인지 (상대 화면에서 손전등이 아래로 숙여진다)
}

// 총을 쏜 PC -> 호스트: 이 사람을 맞췄다.
public struct HitMsg : NetworkMessage
{
    public int targetId;
    public byte weapon; // WeaponKind
}

// 호스트 -> 참가자: 지금 판 단계와 남은 시간 (호스트가 시작하면 참가자도 같이 시작한다).
public struct RoundMsg : NetworkMessage
{
    public byte phase;      // GameManager.Phase
    public float timeLeft;
    public int seed;        // 방장의 맵 시드: 월드를 만들기 전에 이 값으로 맞춘다 (모든 PC가 같은 맵)
}

// 호스트 -> 맞은 PC: 이만큼 피해를 입어라.
public struct DamageMsg : NetworkMessage
{
    public float amount;
}

// 판이 끝났다 (결과는 GameManager.Outcome 값). 어느 PC에서 끝났든 모두에게 같은 결과를 알린다.
public struct EndMsg : NetworkMessage
{
    public byte outcome;
}

// 탈출구가 열렸다 (구역 번호). 모두 같은 구역에 열린다.
public struct GateMsg : NetworkMessage
{
    public int zone;
}

// 방장이 판을 다시 시작한다 (새 맵 시드). 참가자도 같은 시드로 장면을 다시 불러온다.
public struct RestartMsg : NetworkMessage
{
    public int seed;
}

// 서버(호스트)가 접속자에게 맵 시드를 알린다 (같은 시드로 집/나무/스폰 구역을 똑같이 배치하려고).
public struct SeedMsg : NetworkMessage
{
    public int seed;
}

// 서버(호스트)가 접속자에게 배정한 팀을 알린다.
public struct TeamMsg : NetworkMessage
{
    public byte team;
    public byte slot; // 시작 위치 번호(0~2): 술래는 구역 안 자리, 숨는 팀은 각자 따로 뽑힌 위치. 서버가 팀 안 배정 순서대로 정해 준다
}

// 발사 알림: 쏜 PC -> 호스트 -> 다른 PC (상대 화면에서 총소리/총구 섬광을 재생한다).
// 호스트는 이 메시지로 들고 있는 무기/남은 탄/쿨다운도 검사한다 (거짓 발사 거절).
public struct ShotMsg : NetworkMessage
{
    public int id;      // 쏜 사람 번호 (서버가 채운다)
    public byte weapon; // WeaponKind
    public Vector3 pos; // 쏜 위치 (소리 재생용)
}

// 종이를 주웠다: 주운 PC -> 호스트 -> 다른 PC. 모든 PC에서 그 종이를 지운다.
// 종이 번호는 TreePaper가 붙이는 순번: 같은 판 시드로 만들어져 모든 PC에서 같다.
public struct PaperMsg : NetworkMessage
{
    public int id;    // 주운 사람 번호 (서버가 채운다)
    public int paper; // 종이 번호
    public int taken; // 지금까지 모은 종이 수 (서버가 채운다. 팀 공유 카운터)
}

// 종이 6장을 모았다: 호스트 -> 모든 PC. 살아 있는 숨는 팀은 각자 자기 몸에 무작위 무기를 받는다 (탈출구는 방장이 연다).
public struct ArmHidersMsg : NetworkMessage { }

// 방이 가득 차서(6명) 참가를 거절한다.
public struct FullMsg : NetworkMessage { }
#endif

// 멀티플레이 2단계 두 번째 조각: 접속한 상대 플레이어를 마인크래프트식 블록 인간형으로 보여 주고 위치를 맞춘다.
// 설계(가장 안전한 쪽): 기존 플레이어에 NetworkIdentity를 붙이지 않는다. 대신 Mirror 메시지만 쓴다.
//  - 각 PC는 자기 플레이어의 위치/방향을 초당 15번 서버(호스트)에 보낸다.
//  - 서버는 받은 위치를 보낸 사람을 뺀 모두에게 다시 전달한다.
//  - 받는 쪽은 상대마다 블록 인간형을 코드로 만들고(프리팹/binary 없음) 부드럽게 따라가게 한다.
// 네트워크를 안 켜면 이 파일은 아무것도 하지 않아서 단독 플레이는 그대로다.
public class NetAvatars : MonoBehaviour
{
    // 멀티플레이 중이면 true (혼자 테스트용 G 키 등을 막는 데 쓴다).
    public static bool NetOn;
    // 싱글플레이를 "혼자 방장"(오프라인 호스트)으로 돌릴 때 true. 싱글 시작이 켜고, 연결이 끝나면 ManageBot이 끈다.
    // 진짜 멀티에서는 항상 false라 멀티 동작은 그대로다.
    public static bool OfflineHost;
    // 다른 PC가 참여한 진짜 멀티인가. 혼자 방장(싱글 통합)은 NetOn이어도 RealMulti가 아니다.
    // 싱글 전용 동작(G 조종 이전 등)은 NetOn 대신 이걸로 막는다.
    public static bool RealMulti { get { return NetOn && !OfflineHost; } }

    // 싱글플레이: 수신 포트를 열지 않는 "혼자 방장"을 켠다 (다른 PC는 들어올 수 없다). 성공하면 true.
    // 판 판정(전멸/탈출/탈출구)을 멀티와 같은 방장 판정 코드로 돌리기 위한 것. Mirror가 없거나 이미 켜져 있으면 false.
    public static bool StartOfflineHost()
    {
#if MIRROR
        if (NetOn) return false;
        var nm = NetLobby.EnsureManager();
        Mirror.NetworkServer.listen = false;  // 포트를 열지 않는다: 이 PC 안에서만 도는 호스트
        nm.StartHost();
        Mirror.NetworkServer.listen = true; // 나중에 진짜 방을 열 때를 위해 되돌린다
        if (!Mirror.NetworkServer.active) return false;
        OfflineHost = true;
        return true;
#else
        return false;
#endif
    }

    // 멀티플레이: 내가 쏜 한 발을 호스트에 알린다 (검사 뒤 다른 PC에서 소리/섬광이 난다). 네트워크를 안 켰으면 아무 일도 없다.
    public static void NotifyShot(Vector3 pos, WeaponKind kind)
    {
#if MIRROR
        if (NetworkClient.isConnected) NetworkClient.Send(new ShotMsg { weapon = (byte)kind, pos = pos });
#endif
    }

    // 멀티플레이: 내가 종이를 주웠다고 호스트에 알린다 (모든 PC에서 그 종이가 사라진다). 네트워크를 안 켰으면 아무 일도 없다.
    public static void NotifyPaperTaken(int paperId)
    {
#if MIRROR
        if (NetworkClient.isConnected) NetworkClient.Send(new PaperMsg { paper = paperId });
#endif
    }

    // 온라인 관전: 살아 있는 같은 팀 원격 플레이어의 몸 transform을 모은다 (Mirror/네트워크 없으면 빈 목록).
    public static void AliveRemoteBodies(Team team, List<Transform> dst)
    {
#if MIRROR
        if (instance == null) return;
        foreach (var kv in instance.remotes)
        {
            var r = kv.Value;
            if (r == null || r.go == null || r.proxy == null) continue;
            if (r.proxy.dead || r.proxy.team != team) continue;
            dst.Add(r.go.transform);
        }
#endif
    }

    // 참가가 거절된 이유 (방이 가득 참). NetLobby가 실패 문구로 보여 주고 나면 지운다.
    public static string JoinError;
#if MIRROR
    class Remote
    {
        public GameObject go;
        public Vector3 target;
        public float yaw;
        public float lastSeen;
        public Transform legL, legR, armL, armR; // 흔들 팔다리 (어깨/엉덩이 기준점)
        public float phase, amount;              // 걸음 위상, 흔들림 세기(0~1)
        public Material[] mats;                  // 정리용
        public Material shirt;                   // 팀 색을 입히는 셔츠
        public int team = -1;
        public WeaponKind weapon;          // 상대가 들고 있다고 알려 준 무기
        public WeaponKind weaponShown;     // 지금 손에 만들어 둔 무기 모양
        public Transform weaponRoot;
        public bool lightOn;               // 상대 손전등이 켜져 있다고 알려 줌
        public bool sprint;                // 상대가 달리는 중
        public float lampTilt;             // 상대 손전등을 숙인 각도
        public Light lamp;                 // 상대 손전등 빛
        public Material lampMat;           // 손전등 모형 재질 (정리용)
        public RemoteLamp beacon;          // 멀리서 점으로 보이게 하는 표시
        public Light muzzle;               // 총구 섬광 (쐈다는 알림을 받았을 때 아주 잠깐 켠다)
        public float muzzleUntil;
        public Material gunMat, woodMat, steelMat;
        public RemoteHitProxy proxy;
        public Collider hitCol;
    }

    const float SendInterval = 1f / 15f;
    const float StaleSeconds = 3f; // 이만큼 소식이 없으면 나간 것으로 보고 캐릭터를 지운다

    static NetAvatars instance;
    readonly Dictionary<int, Remote> remotes = new Dictionary<int, Remote>();
    bool serverReg, clientReg;
    // 서버: 접속 번호 -> 팀. 호스트 본인 것은 호스트가 보내는 값을 따르고, 나머지는 여기서 배정한다.
    static readonly Dictionary<int, Team> serverTeams = new Dictionary<int, Team>();
    static readonly Dictionary<int, float> teamFixAt = new Dictionary<int, float>();
    // 서버: 접속 번호 -> 죽었나 / 탈출했나 (각 PC가 위치 메시지에 실어 보낸 값). 처음 메시지를 받은 사람만 들어 있다.
    static readonly Dictionary<int, bool> serverDead = new Dictionary<int, bool>();
    static readonly Dictionary<int, bool> serverEscaped = new Dictionary<int, bool>();
    // 서버: 접속 번호 -> 마지막 발 위치 / 마지막으로 인정한 공격 시각. 맞았다는 보고(HitMsg)가 말이 되는지 확인하는 데 쓴다.
    static readonly Dictionary<int, Vector3> serverFeet = new Dictionary<int, Vector3>();
    static readonly Dictionary<int, float> serverLastHit = new Dictionary<int, float>();

    // 호스트의 발사 검사 상태: 각 사람이 실제로 들고 있을 무기와 남은 탄을 서버 쪽에서도 따라간다.
    // (클라이언트가 "쐈다/맞췄다"고 아무 때나 거짓 보고해도, 가지지 않은 무기/탄/빠른 연사는 거절한다)
    class ShotTrack
    {
        public WeaponKind weapon;      // 지금 들고 있는 무기
        public int ammo;               // 남은 탄 (칼은 안 셈)
        public float lastShot = -100f; // 마지막으로 받아들인 발사 시각
        public bool hitOpen;           // 받아들인 발사가 아직 명중 보고를 안 받았는가 (한 발에 한 명까지만)
        public bool expectStartGrant;  // 잡는 팀 시작 무기를 기다리는가 (무작위라 다음 위치 보고에서 배운다)
        public bool expectArmGrant;    // 종이 6장 무장 지급을 기다리는가
    }
    static readonly Dictionary<int, ShotTrack> serverShots = new Dictionary<int, ShotTrack>();
    static readonly HashSet<int> serverPapersTaken = new HashSet<int>(); // 이번 판에 주워진 종이 번호
    static bool serverGatePending; // 종이 6장 완료: 방장이 탈출구를 연다 (수색 단계 전이라 못 열게 Update에서 재시도)
    static readonly float HitCooldownSlack = MatchRules.HitCooldownSlack; // 쿨다운의 80%보다 빠른 보고는 거절. 값은 MatchRules에서 바꾼다
    static readonly float HitRangeSlack = MatchRules.HitRangeSlack;       // 사거리 + 4m까지는 인정 (위치 메시지가 늦게 오고 보간되는 만큼)
    float nextJudge;
    EscapeGate judgeGate;
    float nextSend;
    FirstPersonController fpc;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        var go = new GameObject("NetAvatars");
        instance = go.AddComponent<NetAvatars>();
        DontDestroyOnLoad(go);
    }

    bool netWasActive;

    // 멀티플레이 중에는 혼자 테스트용 봇을 끈다 (봇이 있으면 전멸 판정/탈출 인원에 끼어든다).
    // 네트워크가 켜지면 있던 봇을 없애고, 장면을 다시 불러와도 봇이 안 생기게 Enabled를 끈다.
    // 연결이 끝나면 Enabled를 되돌린다 (단독 플레이는 예전처럼 봇이 나온다. 이미 지운 봇은 장면을 다시 불러올 때 생긴다).
    void ManageBot()
    {
        bool active = NetworkServer.active || NetworkClient.active;
        // 혼자 방장(싱글 통합)이면 봇을 지우지 않는다 (싱글 = 나 + 봇 5마리). 진짜 멀티(OfflineHost=false)에서는 예전처럼 전부 지운다.
        bool keepBots = OfflineHost && NetworkServer.active;
        if (active && !keepBots)
        {
            Bot.Enabled = false;
            foreach (var b in Object.FindObjectsByType<Bot>(FindObjectsSortMode.None)) Destroy(b.gameObject);
        }
        // 단독 모드에서는 봇 BotCount마리가 나온다 (Bot.Enabled 기본값 true). 멀티가 켜지면 위에서 끄고 지운다.
        // 연결이 끊기면(방 나가기, 방장이 나감, 연결 끊김) 판을 정리하고 타이틀로 돌아간다. 맵 시드도 되돌린다.
        if (!active && netWasActive)
        {
            OfflineHost = false; // 혼자 방장 모드도 여기서 끝난다
            Bot.Enabled = true; // 진짜 멀티에서 꺼 둔 봇을 되돌린다 (안 그러면 다음 싱글에 봇이 없다)
            RandomizeLayout.SharedSeed = 0;
            MainMenu.InRoomScreen = false; // 첫 화면으로 돌아간다
            SceneReloader.ReloadActive();
        }
        netWasActive = active;
        NetOn = active;
    }

    // 참가자(호스트가 아닌 접속자)는 방장이 시작할 때까지 기다린다.
    public static bool ClientMustWait()
    {
        return NetworkClient.active && !NetworkServer.active;
    }

    // 이 PC에서 직접 게임을 시작할 수 없는지: 참가자는 항상 못 하고, 단독 플레이가 꺼져 있으면 방을 만든 방장만 할 수 있다.
    public static bool LocalStartBlocked()
    {
        if (ClientMustWait()) return true;
        return !MainMenu.SinglePlayerEnabled && !NetworkServer.active;
    }

    GameManager gm;
    float nextRoundSend;

    // 호스트: 판이 진행 중이면 0.5초마다 단계와 남은 시간을 참가자에게 알린다 (늦게 들어온 사람도 따라잡는다).
    void BroadcastRound()
    {
        if (!NetworkServer.active || Time.unscaledTime < nextRoundSend) return;
        nextRoundSend = Time.unscaledTime + 0.5f;
        if (gm == null) gm = FindFirstObjectByType<GameManager>();
        if (gm == null || gm.CurrentPhase == GameManager.Phase.Waiting) return;
        var msg = new RoundMsg { phase = (byte)gm.CurrentPhase, timeLeft = gm.TimeLeft, seed = RandomizeLayout.SharedSeed };
        foreach (var kv in NetworkServer.connections)
        {
            var conn = kv.Value;
            if (conn == null || conn == NetworkServer.localConnection) continue; // 호스트 본인은 제외
            conn.Send(msg);
        }
    }

    // 참가자: 호스트의 단계/시간에 맞춘다. 타이틀이 열려 있으면 닫는다.
    void OnClientRound(RoundMsg msg)
    {
        if (NetworkServer.active) return;
        if (gm == null) gm = FindFirstObjectByType<GameManager>();
        if (gm == null) return;
        // 월드를 만들기 전이면 방장의 시드를 먼저 받는다 (SeedMsg가 늦거나 놓쳐도 같은 맵이 나온다).
        if (msg.seed != 0 && !GameSystems.WorldBuilt && msg.seed != RandomizeLayout.SharedSeed)
        {
            RandomizeLayout.SharedSeed = msg.seed;
            Debug.Log("[HushHunt] 판 시작 메시지로 방장 시드를 맞춤: " + msg.seed);
        }
        else if (msg.seed != 0 && GameSystems.WorldBuilt && msg.seed != RandomizeLayout.SharedSeed)
            Debug.LogWarning("[HushHunt] 시드가 방장과 다름 (이미 월드를 만든 뒤): 내 " + RandomizeLayout.SharedSeed + " / 방장 " + msg.seed);
        gm.SyncFromHost((GameManager.Phase)msg.phase, msg.timeLeft);
        if (gm.CurrentPhase != GameManager.Phase.Waiting && MainMenu.IsMenuOpen && MainMenu.Instance != null
            && MainMenu.Instance.CurrentModeIsTitle())
            MainMenu.Instance.CloseForNetworkStart();
    }

    void Update()
    {
        if (hasPendingMove && GameSystems.WorldBuilt) { hasPendingMove = false; MoveToTeamSpawn(pendingSeeker, pendingSlot); }
        ManageBot();
        MainMenu.BlockLocalStart = LocalStartBlocked;
        GameManager.RestartHook = HandleRestart;
        GameManager.BeforeBegin = AssignRandomTeams;
        EnforcePlayerCap();
        HookRound();
        BroadcastRound();
        if (pendingHostTeam >= 0 && applyHostTeamAt > 0f && Time.unscaledTime >= applyHostTeamAt)
        {
            if (fpc == null) fpc = FindFirstObjectByType<FirstPersonController>();
            var myHp = fpc != null ? fpc.GetComponent<Health>() : null;
            if (myHp != null)
            {
                bool seeker = pendingHostTeam == 1;
                myHp.team = seeker ? Team.Seeker : Team.Hider;
                GameManager.LocalRole = seeker ? GameManager.Role.Seeker : GameManager.Role.Hider;
                pendingHostTeam = -1;
                applyHostTeamAt = 0f;
            }
        }
        // 핸들러는 서버/클라이언트가 꺼지면 Mirror가 비우므로, 켜진 뒤마다 한 번씩 다시 등록한다.
        if (NetworkServer.active && !serverReg)
        {
            NetworkServer.RegisterHandler<PoseMsg>(OnServerPose);
            NetworkServer.RegisterHandler<HitMsg>(OnServerHit);
            NetworkServer.RegisterHandler<ShotMsg>(OnServerShot);
            NetworkServer.RegisterHandler<PaperMsg>(OnServerPaper);
            NetworkServer.RegisterHandler<EndMsg>(OnServerEnd);
            NetworkServer.RegisterHandler<GateMsg>(OnServerGate);
            serverReg = true;
        }
        else if (!NetworkServer.active) { serverReg = false; serverTeams.Clear(); teamFixAt.Clear(); serverDead.Clear(); serverEscaped.Clear(); serverFeet.Clear(); serverLastHit.Clear(); serverShots.Clear(); serverPapersTaken.Clear(); serverGatePending = false; }
        ServerJudge();

        // 종이 6장 완료: 방장이 탈출구를 연다 (수색 단계 전이라 OpenAt이 거부하면 열릴 때까지 재시도).
        if (NetworkServer.active && serverGatePending)
        {
            if (judgeGate == null) judgeGate = FindFirstObjectByType<EscapeGate>();
            if (judgeGate != null)
            {
                if (judgeGate.IsOpen) serverGatePending = false;
                else judgeGate.OpenAt(-1); // 열리면 Opened 이벤트로 모두에게 알린다
            }
        }

        if (NetworkClient.active && !clientReg)
        {
            NetworkClient.RegisterHandler<PoseMsg>(OnClientPose);
            NetworkClient.RegisterHandler<TeamMsg>(OnClientTeam);
            NetworkClient.RegisterHandler<SeedMsg>(OnClientSeed);
            NetworkClient.RegisterHandler<EndMsg>(OnClientEnd);
            NetworkClient.RegisterHandler<GateMsg>(OnClientGate);
            NetworkClient.RegisterHandler<RestartMsg>(OnClientRestart);
            NetworkClient.RegisterHandler<DamageMsg>(OnClientDamage);
            NetworkClient.RegisterHandler<RoundMsg>(OnClientRound);
            NetworkClient.RegisterHandler<ShotMsg>(OnClientShot);
            NetworkClient.RegisterHandler<PaperMsg>(OnClientPaper);
            NetworkClient.RegisterHandler<ArmHidersMsg>(OnClientArmHiders);
            NetworkClient.RegisterHandler<FullMsg>(OnClientFull);
            clientReg = true;
        }
        else if (!NetworkClient.active) clientReg = false;

        if (!NetworkClient.active)
        {
            ClearRemotes();
            return;
        }

        SendMine();
        UpdateRemotes();
    }

    void SendMine()
    {
        if (!NetworkClient.isConnected || !clientReg || Time.unscaledTime < nextSend) return;
        if (fpc == null) fpc = FindFirstObjectByType<FirstPersonController>();
        if (fpc == null) return;
        nextSend = Time.unscaledTime + SendInterval;

        // 발 위치: CharacterController가 있으면 그 바닥, 없으면 transform 위치
        Vector3 feet = fpc.transform.position;
        var cc = fpc.GetComponent<CharacterController>();
        if (cc != null) feet = fpc.transform.TransformPoint(cc.center) - Vector3.up * (cc.height * 0.5f);

        var hp = fpc.GetComponent<Health>();
        byte team = hp != null && hp.team == Team.Seeker ? (byte)1 : (byte)0;
        bool dead = hp != null && hp.IsDead;
        var gunHolder = fpc.GetComponent<GunHolder>();
        bool escaped = gunHolder != null && gunHolder.Escaped;
        byte weapon = gunHolder != null && gunHolder.HasGun && gunHolder.IsAlive ? (byte)gunHolder.Weapon : (byte)0;
        var myLamp = fpc.GetComponent<Flashlight>();
        bool light = myLamp != null && myLamp.IsOn && !dead;
        NetworkClient.Send(new PoseMsg { id = 0, feet = feet, yaw = fpc.transform.eulerAngles.y, team = team, dead = dead, escaped = escaped, weapon = weapon, light = light, sprint = fpc.IsSprinting }, Channels.Unreliable);
    }

    // 서버: 보낸 사람 번호를 채워서, 보낸 사람 빼고 모두에게 전달
    static void OnServerPose(NetworkConnectionToClient sender, PoseMsg msg)
    {
        msg.id = sender.connectionId;
        byte reported = msg.team;

        // 나간 접속은 정리하고, 팀을 정한다.
        List<int> dead = null;
        foreach (int key in serverTeams.Keys)
            if (!NetworkServer.connections.ContainsKey(key)) { if (dead == null) dead = new List<int>(); dead.Add(key); }
        if (dead != null) foreach (int key in dead) { serverTeams.Remove(key); serverShots.Remove(key); }

        if (sender == NetworkServer.localConnection)
        {
            serverTeams[sender.connectionId] = msg.team == 1 ? Team.Seeker : Team.Hider; // 호스트 본인은 자기 팀 그대로
        }
        else if (!serverTeams.ContainsKey(sender.connectionId))
        {
            int hiders = 0, seekers = 0;
            foreach (var kv in serverTeams) { if (kv.Value == Team.Seeker) seekers++; else hiders++; }
            Team t = MatchRules.PickTeam(hiders, seekers);
            serverTeams[sender.connectionId] = t;
            serverShots[sender.connectionId] = new ShotTrack { expectStartGrant = t == Team.Seeker }; // 잡는 팀은 시작 무기를 기다린다
            // 시작 자리 번호는 같은 팀 안에서 이미 배정된 수 (접속 번호가 아니다: 3명 넘으면 겹쳤다)
            sender.Send(new TeamMsg { team = t == Team.Seeker ? (byte)1 : (byte)0, slot = (byte)(t == Team.Seeker ? seekers : hiders) });
            sender.Send(new SeedMsg { seed = RandomizeLayout.SharedSeed });
        }
        else if (sender != NetworkServer.localConnection && reported != (serverTeams[sender.connectionId] == Team.Seeker ? (byte)1 : (byte)0)
                 && Time.unscaledTime >= (teamFixAt.ContainsKey(sender.connectionId) ? teamFixAt[sender.connectionId] : 0f))
        {
            // 장면을 다시 불러오면 참가자 팀이 기본값으로 돌아간다: 서버가 정한 팀을 다시 알려 준다 (1초에 한 번까지).
            teamFixAt[sender.connectionId] = Time.unscaledTime + 1f;
            sender.Send(new TeamMsg { team = serverTeams[sender.connectionId] == Team.Seeker ? (byte)1 : (byte)0, slot = (byte)(sender.connectionId % 3) }); // 다시 알리는 것뿐이라 자리가 겹쳐도 큰 문제는 없다
        }
        msg.team = serverTeams[sender.connectionId] == Team.Seeker ? (byte)1 : (byte)0;
        serverDead[sender.connectionId] = msg.dead;       // 방장이 팀 전멸/탈출을 판정하려고 기억한다
        serverEscaped[sender.connectionId] = msg.escaped;
        serverFeet[sender.connectionId] = msg.feet;      // 맞았다는 보고의 거리 확인용
        // 시작/6장 무장 무기는 무작위라 서버가 모른다: 지급을 기다리는 사람의 무기가 처음 보이면 그걸로 맞춘다.
        ShotTrack trPose;
        if (serverShots.TryGetValue(sender.connectionId, out trPose) && (trPose.expectStartGrant || trPose.expectArmGrant) && msg.weapon != 0)
        {
            trPose.weapon = (WeaponKind)msg.weapon;
            trPose.ammo = MatchRules.RoundsOf(trPose.weapon);
            trPose.expectStartGrant = trPose.expectArmGrant = false;
        }

        foreach (var kv in NetworkServer.connections)
        {
            var conn = kv.Value;
            if (conn == null || conn.connectionId == sender.connectionId) continue;
            conn.Send(msg, Channels.Unreliable);
        }
    }

    // 클라이언트(호스트 포함): 상대 위치 기록
    void OnClientPose(PoseMsg msg)
    {
        Remote r;
        if (!remotes.TryGetValue(msg.id, out r))
        {
            r = MakeBlockHuman(msg.id);
            r.target = msg.feet;
            r.go.transform.position = msg.feet;
            if (ignoredFor != null && r.hitCol != null) Physics.IgnoreCollision(r.hitCol, ignoredFor);
            remotes[msg.id] = r;
        }
        r.target = msg.feet;
        r.yaw = msg.yaw;
        r.proxy.dead = msg.dead;
        r.weapon = msg.dead ? WeaponKind.None : (WeaponKind)msg.weapon;
        r.lightOn = msg.light && !msg.dead;
        r.sprint = msg.sprint;
        if (r.team != msg.team) { r.team = msg.team; r.proxy.team = msg.team == 1 ? Team.Seeker : Team.Hider; ApplyTeamColor(r); }
        r.lastSeen = Time.unscaledTime;
    }

    CharacterController ignoredFor;

    void UpdateRemotes()
    {
        GunHolder.OnRemoteHit = SendHit;
        if (fpc == null) fpc = FindFirstObjectByType<FirstPersonController>();
        var cc = fpc != null ? fpc.GetComponent<CharacterController>() : null;
        bool reIgnore = cc != null && cc != ignoredFor; // 플레이어가 새로 만들어졌으면 충돌 무시를 다시 건다
        if (reIgnore) ignoredFor = cc;
        List<int> gone = null;
        foreach (var kv in remotes)
        {
            var r = kv.Value;
            if (Time.unscaledTime - r.lastSeen > StaleSeconds)
            {
                if (gone == null) gone = new List<int>();
                gone.Add(kv.Key);
                continue;
            }
            float dt = Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
            float k = 1f - Mathf.Exp(-14f * dt); // 프레임 속도와 무관한 부드러운 따라가기
            if (reIgnore && r.hitCol != null) Physics.IgnoreCollision(r.hitCol, cc);
            Vector3 before = r.go.transform.position;
            r.go.transform.position = Vector3.Lerp(before, r.target, k);
            // 죽은 사람은 앞으로 쓰러져 엎드린다 (보이는 것만 바뀐다. 맞는 곳 판정은 그대로)
            Quaternion wantRot = Quaternion.Euler(0f, r.yaw, 0f);
            if (r.proxy != null && r.proxy.dead) wantRot = wantRot * Quaternion.Euler(90f, 0f, 0f);
            r.go.transform.rotation = Quaternion.Slerp(r.go.transform.rotation, wantRot, k);

            // 가로 이동 속도로 팔다리를 흔든다 (서 있으면 부드럽게 멈춤)
            Vector3 d = r.go.transform.position - before; d.y = 0f;
            float speed = d.magnitude / dt;
            float moving = Mathf.Clamp01(speed / 2.5f);
            if (r.proxy != null && r.proxy.dead) moving = 0f; // 쓰러진 사람은 팔다리를 흔들지 않는다
            r.amount = Mathf.Lerp(r.amount, moving, 1f - Mathf.Exp(-12f * dt));
            r.phase += speed * dt * 2.2f;
            float sw = Mathf.Sin(r.phase) * 28f * r.amount;
            r.legL.localRotation = Quaternion.Euler(sw, 0f, 0f);
            r.legR.localRotation = Quaternion.Euler(-sw, 0f, 0f);
            r.armL.localRotation = Quaternion.Euler(-80f, 0f, 0f); // 왼팔은 손전등을 든 채 앞으로 (걸어도 흔들리지 않는다)
            r.armR.localRotation = Quaternion.Euler(sw * 0.8f, 0f, 0f);
            if (r.muzzle != null && r.muzzle.enabled && Time.unscaledTime >= r.muzzleUntil) r.muzzle.enabled = false;
            ApplyHeldItems(r);
        }
        if (gone != null)
            foreach (int id in gone)
            {
                Dispose(remotes[id]);
                remotes.Remove(id);
            }
    }

    // 상대가 든 무기와 켠 손전등을 블록 인간형에 보여 준다. 술래가 숨는 시간(맵 밖)에는 무기도 불빛도 숨긴다.
    void ApplyHeldItems(Remote r)
    {
        if (gm == null) gm = FindFirstObjectByType<GameManager>();
        bool seeker = r.proxy != null && r.proxy.team == Team.Seeker;
        bool offMap = seeker && gm != null && gm.CurrentPhase == GameManager.Phase.Hiding;

        WeaponKind want = offMap ? WeaponKind.None : r.weapon;
        if (want != r.weaponShown)
        {
            if (r.weaponRoot != null) Destroy(r.weaponRoot.gameObject);
            r.weaponRoot = want == WeaponKind.None ? null : BuildHeldWeapon(r, want);
            r.weaponShown = want;
        }

        bool lit = r.lightOn && !offMap;
        if (r.lamp == null)
        {
            var lg = new GameObject("Remote Flashlight");
            lg.transform.SetParent(r.go.transform, false);
            // 봇과 같은 손 위치: 원점이 발이라 왼팔 축 (-6u,24u,0)=(-0.348,1.392,0), 손 중심은 축에서 10u(0.58m) 아래로 80도 앞으로 든 방향 -> (-0.348, 1.291, 0.571).
            // 손에 손전등 모형(통+머리)을 쥐고, 빛은 모형 렌즈 면 바로 앞(손 중심 +0.14m)에서 정면으로 나간다.
            Vector3 hand = new Vector3(-0.348f, 1.291f, 0.571f);
            r.lampMat = RuntimeMaterials.CreateLit("Remote flashlight", new Color(0.13f, 0.13f, 0.14f), 0.55f);
            AddLampProp(r.go.transform, "Flashlight Body", hand + new Vector3(0f, 0f, 0.02f), new Vector3(0.035f, 0.07f, 0.035f), r.lampMat);
            AddLampProp(r.go.transform, "Flashlight Head", hand + new Vector3(0f, 0f, 0.11f), new Vector3(0.055f, 0.02f, 0.055f), r.lampMat);
            lg.transform.localPosition = hand + new Vector3(0f, 0f, 0.14f);
            lg.transform.localRotation = Quaternion.identity;
            r.lamp = lg.AddComponent<Light>();
            Flashlight.StyleBodyLamp(r.lamp, seeker ? Team.Seeker : Team.Hider); // 사람과 같은 밝기/각도/쿠키 (그림자만 비용상 끔)
            r.beacon = lg.AddComponent<RemoteLamp>();
            BodyBeam.Attach(r.lamp); // 봇과 같은 옅은 빛기둥
        }
        r.lamp.range = seeker ? Flashlight.SeekerOnVision : Flashlight.HiderOnVision; // 팀이 바뀌면 사거리도 같이 (사람 것과 같은 규칙)
        r.lamp.enabled = lit;
        r.lampTilt = Mathf.MoveTowards(r.lampTilt, r.sprint ? Flashlight.SprintTiltDegrees : 0f, Flashlight.SprintTiltDegrees * 5f * Time.deltaTime);
        r.lamp.transform.localRotation = Quaternion.Euler(r.lampTilt, 0f, 0f);
        r.beacon.on = lit;
        r.beacon.team = seeker ? Team.Seeker : Team.Hider;
    }

    // 손전등 모형 조각 (원통, 길이 방향 앞). 충돌/그림자 없음, 몸과 같은 레이어(내 몸 주변 빛이 비추지 않게).
    static void AddLampProp(Transform parent, string name, Vector3 pos, Vector3 scale, Material m)
    {
        var p = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        p.name = name;
        Destroy(p.GetComponent<Collider>());
        p.transform.SetParent(parent, false);
        p.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        p.transform.localPosition = pos;
        p.transform.localScale = scale;
        p.layer = Flashlight.RemoteBodyLayer;
        var rd = p.GetComponent<Renderer>();
        rd.sharedMaterial = m;
        rd.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    // 블록 인간형 오른쪽 허리 앞에 상자 조합으로 만든 무기 (모델 파일 없이 코드로만). 총구/칼끝은 정면(+Z).
    Transform BuildHeldWeapon(Remote r, WeaponKind kind)
    {
        if (r.gunMat == null)
        {
            r.gunMat = RuntimeMaterials.CreateLit("Remote gun", new Color(0.12f, 0.12f, 0.13f));
            r.woodMat = RuntimeMaterials.CreateLit("Remote wood", new Color(0.30f, 0.18f, 0.09f));
            r.steelMat = RuntimeMaterials.CreateLit("Remote steel", new Color(0.55f, 0.57f, 0.6f));
            var all = new Material[r.mats.Length + 3];
            r.mats.CopyTo(all, 0);
            all[r.mats.Length] = r.gunMat; all[r.mats.Length + 1] = r.woodMat; all[r.mats.Length + 2] = r.steelMat;
            r.mats = all;
        }
        var root = new GameObject("Held " + kind).transform;
        root.SetParent(r.go.transform, false);
        root.localPosition = new Vector3(0.35f, 0.95f, 0.28f); // 오른쪽 허리 높이, 몸 앞
        root.localRotation = Quaternion.identity;
        switch (kind)
        {
            case WeaponKind.Rifle:
                BlockPart(root, "Body", new Vector3(0f, 0f, 0.15f), new Vector3(0.06f, 0.09f, 0.5f), r.gunMat);
                BlockPart(root, "Barrel", new Vector3(0f, 0.015f, 0.55f), new Vector3(0.025f, 0.025f, 0.35f), r.gunMat);
                BlockPart(root, "Stock", new Vector3(0f, -0.02f, -0.18f), new Vector3(0.05f, 0.1f, 0.22f), r.woodMat);
                break;
            case WeaponKind.Pistol:
                BlockPart(root, "Slide", new Vector3(0f, 0.02f, 0.2f), new Vector3(0.04f, 0.05f, 0.24f), r.gunMat);
                BlockPart(root, "Grip", new Vector3(0f, -0.06f, 0.1f), new Vector3(0.04f, 0.12f, 0.06f), r.woodMat);
                break;
            default: // Knife
                BlockPart(root, "Blade", new Vector3(0f, 0f, 0.22f), new Vector3(0.015f, 0.05f, 0.3f), r.steelMat);
                BlockPart(root, "Handle", new Vector3(0f, 0f, -0.02f), new Vector3(0.03f, 0.035f, 0.14f), r.woodMat);
                break;
        }
        return root;
    }

    void ClearRemotes()
    {
        if (remotes.Count == 0) return;
        foreach (var r in remotes.Values) Dispose(r);
        remotes.Clear();
    }

    // 총을 쏜 쪽: 다른 PC 플레이어를 맞췄다고 호스트에게 알린다 (GunHolder가 부른다).
    static void SendHit(int targetId, WeaponKind weapon)
    {
        if (!NetworkClient.isConnected) return;
        NetworkClient.Send(new HitMsg { targetId = targetId, weapon = (byte)weapon });
    }

    // 호스트: 맞았다는 보고를 확인(팀/존재)하고, 맞은 사람 PC에 피해를 보낸다. 피해량은 MatchRules가 정한다.
    static void OnServerHit(NetworkConnectionToClient sender, HitMsg msg)
    {
        var kind = (WeaponKind)msg.weapon;
        if (kind == WeaponKind.None) return;
        Team shooter, victim;
        if (!serverTeams.TryGetValue(sender.connectionId, out shooter)) return;
        if (!serverTeams.TryGetValue(msg.targetId, out victim)) return;
        // 아래는 방장이 직접 아는 것만으로 거르는 확인이다. 무기/탄약은 방장이 모른다(동기화 안 함)라서 아직 못 거른다.
        var gmSrv = FindFirstObjectByType<GameManager>();
        if (gmSrv == null || gmSrv.CurrentPhase != GameManager.Phase.Seeking) return; // 수색 시간에만 맞는다
        bool shooterDead, victimDead;
        if (serverDead.TryGetValue(sender.connectionId, out shooterDead) && shooterDead) return; // 죽은 사람은 못 쏜다
        serverDead.TryGetValue(msg.targetId, out victimDead);
        if (!MatchRules.IsValidTarget(shooter, victim, victimDead)) return; // 이미 죽은 사람/같은 팀은 못 맞힌다
        float now = Time.unscaledTime, lastHit;
        if (serverLastHit.TryGetValue(sender.connectionId, out lastHit) && now < lastHit + MatchRules.CooldownOf(kind) * HitCooldownSlack) return; // 무기 쿨다운보다 빠른 연속 보고
        Vector3 a, b;
        if (serverFeet.TryGetValue(sender.connectionId, out a) && serverFeet.TryGetValue(msg.targetId, out b))
        {
            a.y = 0f; b.y = 0f;
            if (Vector3.Distance(a, b) > MatchRules.RangeOf(kind) + HitRangeSlack) return; // 무기 사거리 밖
        }
        ShotTrack trHit;
        if (!serverShots.TryGetValue(sender.connectionId, out trHit) || !trHit.hitOpen) return; // 받아들인 발사 없이 맞췄다는 보고
        trHit.hitOpen = false; // 한 발에 한 명까지만
        serverLastHit[sender.connectionId] = now;
        NetworkConnectionToClient conn;
        if (!NetworkServer.connections.TryGetValue(msg.targetId, out conn) || conn == null) return;
        conn.Send(new DamageMsg { amount = MatchRules.DamageOf(kind) });
    }

    // 맞은 쪽: 내 플레이어의 체력을 깎는다 (숨는 시간 등 규칙은 Health.TakeDamage가 판정).
    void OnClientDamage(DamageMsg msg)
    {
        if (fpc == null) fpc = FindFirstObjectByType<FirstPersonController>();
        if (fpc == null) return;
        var hp = fpc.GetComponent<Health>();
        if (hp != null) hp.TakeDamage(msg.amount, null);
    }

    // ---- 발사/종이 동기화 + 방 상한 ----

    // 호스트: 발사를 검사한다 (들고 있는 무기와 같은지, 탄이 남았는지, 쿨다운보다 빠르지 않은지).
    // 통과하면 다른 모든 PC에 전해 소리/섬광을 재생한다. (위치 보고처럼 호스트 본인 화면에도 재생되게 호스트에게도 보낸다)
    static void OnServerShot(NetworkConnectionToClient sender, ShotMsg msg)
    {
        var kind = (WeaponKind)msg.weapon;
        if (kind == WeaponKind.None) return;
        ShotTrack tr;
        if (!serverShots.TryGetValue(sender.connectionId, out tr)) return; // 팀 배정 전
        if (kind != tr.weapon) return; // 가지지 않은 무기를 쐈다는 보고
        if (kind != WeaponKind.Knife && tr.ammo <= 0) return; // 탄 없이 쐈다는 보고
        float now = Time.unscaledTime;
        if (now < tr.lastShot + MatchRules.CooldownOf(kind) * HitCooldownSlack) return; // 쿨다운보다 빠른 연사
        tr.lastShot = now;
        tr.hitOpen = true;
        if (kind != WeaponKind.Knife) tr.ammo--;
        msg.id = sender.connectionId;
        SendToAllBut(msg, sender.connectionId);
    }

    // 다른 PC가 쐈다: 그 위치에서 총소리를 재생하고, 그 사람의 총구를 잠깐 번쩍인다.
    void OnClientShot(ShotMsg msg)
    {
        var kind = (WeaponKind)msg.weapon;
        GunSound.Play(msg.pos, kind);
        Remote r;
        if (kind != WeaponKind.Knife && remotes.TryGetValue(msg.id, out r) && r != null && r.go != null)
        {
            if (r.muzzle == null)
            {
                var mg = new GameObject("Remote Muzzle");
                mg.transform.SetParent(r.go.transform, false);
                mg.transform.localPosition = new Vector3(0.35f, 0.95f, 0.6f); // 들고 있는 무기 끝 부근
                r.muzzle = mg.AddComponent<Light>();
                r.muzzle.type = LightType.Point;
                r.muzzle.range = 7f;
                r.muzzle.intensity = 3f;
                r.muzzle.color = new Color(1f, 0.85f, 0.6f);
                r.muzzle.shadows = LightShadows.None;
            }
            r.muzzle.enabled = true;
            r.muzzleUntil = Time.unscaledTime + 0.07f;
        }
    }

    // 호스트: 종이를 주웠다는 보고를 세어서(팀 공유) 누적 수와 함께 다른 PC에 전한다. 같은 번호가 두 번 오면 첫 것만 인정한다.
    // 6장이 모이면 살아 있는 숨는 팀 모두에게 무장을 지시하고 탈출구를 연다.
    static void OnServerPaper(NetworkConnectionToClient sender, PaperMsg msg)
    {
        if (serverPapersTaken.Contains(msg.paper)) return;
        serverPapersTaken.Add(msg.paper);
        msg.id = sender.connectionId;
        msg.taken = serverPapersTaken.Count;
        SendToAllBut(msg, sender.connectionId);
        if (serverPapersTaken.Count < MatchRules.PaperCount) return;
        // 숨는 팀 무장: 무작위 종류는 각 PC가 정하므로 서버는 지급 사실만 맞추고 종류/탄약은 다음 위치 보고에서 배운다.
        foreach (var kv in serverTeams)
        {
            if (kv.Value != Team.Hider) continue;
            ShotTrack tr;
            if (serverShots.TryGetValue(kv.Key, out tr) && tr.weapon == WeaponKind.None) tr.expectArmGrant = true;
        }
        SendToAllBut(new ArmHidersMsg(), -1); // -1: 아무도 빼지 않는다 (호스트 본인 포함 모두)
        serverGatePending = true;
    }

    // 다른 PC가 종이를 주웠다: 이 PC에서도 그 종이를 지우고, 팀 공유 종이 수를 방장 값으로 맞춘다.
    void OnClientPaper(PaperMsg msg)
    {
        var tp = FindFirstObjectByType<TreePaper>();
        if (tp != null) tp.RemovePaperById(msg.paper);
        var a = FindFirstObjectByType<Armory>();
        if (a != null) a.NoteRemotePapers(msg.taken);
    }

    // 종이 6장 완료 방송: 내 몸이 살아 있는 숨는 팀이면 무작위 무기를 받는다.
    void OnClientArmHiders(ArmHidersMsg msg)
    {
        var a = FindFirstObjectByType<Armory>();
        if (a != null) a.ArmLocalHider();
    }

    // 방이 가득 차서 쫓겨났다: 로비가 실패 문구로 보여 주도록 남긴다.
    void OnClientFull(FullMsg msg)
    {
        JoinError = Loc.T("The room is full (6 players).", "방이 가득 찼다 (6명)");
    }

    // 방 인원 상한: 6명(3:3)을 넘어 들어온 사람은 가장 늦게 들어온 사람부터 돌려보낸다.
    void EnforcePlayerCap()
    {
        if (!NetworkServer.active || OfflineHost) return;
        if (NetworkServer.connections.Count <= MatchRules.TeamSize * 2) return;
        NetworkConnectionToClient extra = null;
        foreach (var kv in NetworkServer.connections)
        {
            var c = kv.Value;
            if (c == null || c == NetworkServer.localConnection) continue;
            if (extra == null || c.connectionId > extra.connectionId) extra = c;
        }
        if (extra != null)
        {
            extra.Send(new FullMsg());
            extra.Disconnect();
        }
    }

    // 쏜 사람 빼고 모두에게 (호스트 본인 포함: 호스트 화면에도 상대의 소리/섬광이 보여야 한다).
    static void SendToAllBut<T>(T msg, int excludeConnId) where T : struct, NetworkMessage
    {
        foreach (var kv in NetworkServer.connections)
        {
            var c = kv.Value;
            if (c == null || c.connectionId == excludeConnId) continue;
            c.Send(msg);
        }
    }

    // 방장이 정한 맵 시드를 받으면 같은 시드로 장면을 다시 불러와 맵을 방장과 똑같이 만든다 (판 시작 전 대기 화면에서만 일어난다).
    void OnClientSeed(SeedMsg msg)
    {
        if (msg.seed == 0 || msg.seed == RandomizeLayout.SharedSeed) return;
        RandomizeLayout.SharedSeed = msg.seed;
        Debug.Log("[HushHunt] 방장의 맵 시드를 받음: " + msg.seed + " -> 장면을 다시 불러옴");
        SceneReloader.ReloadActive();
    }

    // 장면을 다시 불러오면 옛 장면의 플레이어/상대 모습이 사라진다: 참조를 비우고 상대 모습은 다시 만든다.
    void OnSceneLoadedReset(UnityEngine.SceneManagement.Scene s, UnityEngine.SceneManagement.LoadSceneMode m)
    {
        ClearRemotes();
        fpc = null;
        gm = null;
        hasPendingMove = false; // 새 장면에서는 옛 위치 이동 예약을 버린다 (팀 메시지가 다시 오면 다시 예약됨)
        if (pendingHostTeam >= 0) applyHostTeamAt = Time.unscaledTime + 0.4f;
    }

    void OnEnable()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoadedReset;
        EscapeGate.Opened += OnLocalGateOpened;
    }

    void OnDisable()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoadedReset;
        EscapeGate.Opened -= OnLocalGateOpened;
    }

    // ---- 판 끝/탈출구/재시작 동기화 ----
    GameManager subGm;
    bool applyingRemote; // 상대가 보낸 걸 적용하는 중이면 다시 보내지 않는다 (되돌아 도는 것 방지)

    // 현재 장면의 GameManager가 판을 끝내면(전멸, 시간, 탈출 어느 쪽이든) 상대에게 같은 결과를 알린다.
    void HookRound()
    {
        if (gm == null) gm = FindFirstObjectByType<GameManager>();
        if (gm == subGm) return;
        if (subGm != null) subGm.RoundEnded -= OnLocalRoundEnded;
        subGm = gm;
        if (gm != null) gm.RoundEnded += OnLocalRoundEnded;
    }

    static void SendToOthers<T>(T msg, NetworkConnection exclude) where T : struct, NetworkMessage
    {
        foreach (var kv in NetworkServer.connections)
        {
            var c = kv.Value;
            if (c == null || c == NetworkServer.localConnection || c == exclude) continue;
            c.Send(msg);
        }
    }

    // 판 결과는 방장이 정한다: 방장만 참가자에게 알린다. 참가자가 보낸 결과는 믿지 않는다.
    void OnLocalRoundEnded(GameManager.Outcome o)
    {
        if (applyingRemote) return;
        var msg = new EndMsg { outcome = (byte)o };
        if (NetworkServer.active) SendToOthers(msg, null);
    }

    // 방장: 팀 전멸/탈출구/탈출 승리를 모든 접속자의 상태(죽음, 탈출)로 판정한다. 결과는 기존 EndMsg/GateMsg로 모두에게 퍼진다.
    // (참가자 PC는 자기 Health만 알아서 혼자 판정하면 한 명만 죽어도 팀 전멸로 잘못 본다.)
    void ServerJudge()
    {
        if (!NetworkServer.active || Time.unscaledTime < nextJudge) return;
        nextJudge = Time.unscaledTime + 0.2f;
        if (gm == null) gm = FindFirstObjectByType<GameManager>();
        if (gm == null || gm.CurrentPhase != GameManager.Phase.Seeking) return;

        int hiders = 0, hidersAlive = 0, hidersOut = 0, seekers = 0, seekersAlive = 0;
        foreach (var kv in serverTeams)
        {
            if (!NetworkServer.connections.ContainsKey(kv.Key)) continue;
            bool isDead;
            if (!serverDead.TryGetValue(kv.Key, out isDead)) continue; // 아직 상태를 못 받은 사람은 세지 않는다
            bool isOut;
            serverEscaped.TryGetValue(kv.Key, out isOut);
            if (kv.Value == Team.Seeker) { seekers++; if (!isDead) seekersAlive++; }
            else { hiders++; if (!isDead) { hidersAlive++; if (isOut) hidersOut++; } }
        }

        // 봇은 네트워크 접속이 아니라 이 PC의 오브젝트라 serverTeams에 없어서 위에서 세지 못한다.
        // 혼자 방장(싱글 통합)일 때를 대비해 봇도 같이 센다. 봇은 탈출하지 않으므로 탈출 수(hidersOut)에는 넣지 않고,
        // 전원 탈출 판정에서도 뺀다 (단독 플레이의 EscapeGate 판정과 같게).
        // 지금 멀티에서는 ManageBot이 봇을 전부 지우므로 이 반복은 아무것도 더하지 않는다 (멀티 동작 그대로).
        int botHidersAlive = 0;
        foreach (var g in GunHolder.All)
        {
            if (g == null || g.GetComponent<Bot>() == null) continue;
            if (g.IsSeeker) { seekers++; if (g.IsAlive) seekersAlive++; }
            else { hiders++; if (g.IsAlive) { hidersAlive++; botHidersAlive++; } }
        }

        if (hiders > 0 && hidersAlive == 0)
        {
            Debug.Log("[HushHunt] 방장 판정: 숨는 팀 전멸");
            gm.EndRound(GameManager.Outcome.SeekersWin);
            return;
        }
        if (judgeGate == null) judgeGate = FindFirstObjectByType<EscapeGate>();
        if (judgeGate == null) return;
        // 술래 전멸은 탈출구가 열렸든 아니든 숨는 팀 승리다 (열린 뒤에도 무시하지 않는다).
        if (seekers > 0 && seekersAlive == 0)
        {
            Debug.Log(judgeGate.IsOpen
                ? "[HushHunt] 방장 판정: 탈출구 열린 뒤 잡는 팀 전멸 -> 숨는 팀 승리"
                : "[HushHunt] 방장 판정: 잡는 팀 전멸 -> 숨는 팀 승리 (반격 성공)");
            gm.EndRound(GameManager.Outcome.HidersWin);
            return;
        }
        if (!judgeGate.IsOpen) return;
        if (hidersAlive - botHidersAlive > 0 && hidersAlive - botHidersAlive == hidersOut)
        {
            Debug.Log("[HushHunt] 방장 판정: 살아 있는 숨는 팀 전원 탈출 (봇 제외)");
            gm.EndRound(GameManager.Outcome.HidersEscaped);
        }
    }

    void ApplyEnd(byte outcome)
    {
        if (gm == null) gm = FindFirstObjectByType<GameManager>();
        if (gm == null) return;
        applyingRemote = true;
        try { gm.EndRound((GameManager.Outcome)outcome); }
        catch (System.Exception e) { Debug.LogException(e); } // 예외가 나도 Mirror가 연결을 끊지 않게
        finally { applyingRemote = false; }
    }

    // 서버: 참가자가 판이 끝났다고 알리면 호스트 PC도 끝내고 다른 참가자에게 전달한다.
    void OnServerEnd(NetworkConnectionToClient sender, EndMsg msg)
    {
        // 판 결과는 방장만 정한다 (참가자가 보낸 결과는 무시).
    }

    void OnClientEnd(EndMsg msg) { ApplyEnd(msg.outcome); }

    void OnLocalGateOpened(int zone)
    {
        if (applyingRemote) return;
        var msg = new GateMsg { zone = zone };
        if (NetworkServer.active) SendToOthers(msg, null); // 탈출구도 방장만 연다
    }

    void ApplyGate(int zone)
    {
        var g = FindFirstObjectByType<EscapeGate>();
        try { if (g != null) g.OpenAt(zone); }
        catch (System.Exception e) { Debug.LogException(e); } // 예외가 나도 Mirror가 연결을 끊지 않게
    }

    void OnServerGate(NetworkConnectionToClient sender, GateMsg msg)
    {
        // 탈출구는 방장만 연다 (참가자가 보낸 메시지는 무시).
    }

    void OnClientGate(GateMsg msg) { ApplyGate(msg.zone); }

    // 재시작: 방장만 할 수 있다. 새 시드를 정해 참가자에게 알리고, 이 PC도 다시 불러온다. 참가자가 R을 누르면 아무 일도 안 한다.
    // 재시작 뒤 방장에게 줄 팀 (-1이면 없음). 장면을 다시 불러온 뒤 잠깐 있다가 적용한다 (기본값 설정이 먼저 끝나도록).
    static int pendingHostTeam = -1;
    static float applyHostTeamAt;

    static bool HandleRestart()
    {
        if (NetworkServer.active)
        {
            if (!OfflineHost) // 혼자 방장(싱글)은 예전처럼 시드를 건드리지 않는다 (시드 0 = 매 판 다른 맵 그대로)
            {
                RandomizeLayout.SharedSeed = new System.Random().Next(1, int.MaxValue);
                SendToOthers(new RestartMsg { seed = RandomizeLayout.SharedSeed }, null);
                // 팀은 다음 판 시작 때 랜덤으로 다시 정한다. 그때까지는 모두 숨는 팀 기본값으로 돌린다.
                pendingHostTeam = -1;
                var ids = new List<int>(serverTeams.Keys);
                foreach (int id in ids) serverTeams[id] = Team.Hider;
            }
            serverDead.Clear(); serverEscaped.Clear(); // 새 판: 죽음/탈출 기록 초기화
            return false; // 호스트는 평소처럼 장면을 다시 불러온다
        }
        return NetworkClient.active; // 참가자는 방장이 재시작하길 기다린다
    }

    void OnClientRestart(RestartMsg msg)
    {
        if (msg.seed != 0) RandomizeLayout.SharedSeed = msg.seed;
        SceneReloader.ReloadActive();
    }

    // 서버가 정해 준 내 팀을 내 플레이어에 반영한다 (팀 표시용. 무기/시작 위치는 아직 그대로).
    void OnClientTeam(TeamMsg msg)
    {
        if (fpc == null) fpc = FindFirstObjectByType<FirstPersonController>();
        if (fpc == null) return;
        bool seeker = msg.team == 1;
        var hp = fpc.GetComponent<Health>();
        if (hp != null) hp.team = seeker ? Team.Seeker : Team.Hider;
        GameManager.LocalRole = seeker ? GameManager.Role.Seeker : GameManager.Role.Hider;
        Debug.Log("[HushHunt] 호스트가 팀을 배정함: " + (seeker ? "잡는 팀" : "숨는 팀"));
        RepaintRemoteColors(); // 내 팀 기준으로 상대 몸 색을 다시 칠한다
        MoveToTeamSpawn(seeker, msg.slot);
    }

    // 팀에 맞는 시작 위치로 한 번에 옮긴다 (대기/숨는 시간에만. 판이 진행 중이면 건드리지 않는다).
    // 잡는 팀은 봉쇄 구역 안, 숨는 팀은 이 판의 숨는 팀 시작 위치. 팀이 늦게 정해져도 엉뚱한 곳에 서 있다가 순간이동하지 않게 한다.
    static bool hasPendingMove, pendingSeeker;
    static int pendingSlot;
    static void MoveToTeamSpawn(bool seeker, int index)
    {
        // 월드는 판이 시작될 때 만든다. 아직이면 기억해 두었다가 만든 뒤에 옮긴다.
        if (!GameSystems.WorldBuilt) { hasPendingMove = true; pendingSeeker = seeker; pendingSlot = index; return; }
        var g = FindFirstObjectByType<GameManager>();
        if (g != null && g.CurrentPhase != GameManager.Phase.Waiting && g.CurrentPhase != GameManager.Phase.Hiding) return;
        var f = FindFirstObjectByType<FirstPersonController>();
        if (f == null) return;
        var cc = f.GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        // 술래: 이 판 구역 한 곳 안의 자리, 숨는 팀: 각자 따로 뽑힌 위치 (시드가 같아 모든 PC가 같은 자리 목록을 가진다. 싱글 봇과 같은 규칙)
        Vector3 hs = RandomizeLayout.HiderSpawns[Mathf.Clamp(index, 0, RandomizeLayout.HiderSpawns.Length - 1)];
        f.transform.position = seeker ? Zones.SeekerSpawnPoint(index) : (hs == Vector3.zero ? RandomizeLayout.HiderSpawn : hs);
        if (cc != null) cc.enabled = true;
    }

    // 호스트: 판을 시작하기 직전에 팀을 랜덤으로 정한다 (첫 판도 재시작 뒤 판도). 1:1이면 한 명은 숨고 한 명은 잡는다.
    // 정한 뒤 접속자에게 TeamMsg로 알리고, 호스트 본인도 바로 맞는 위치로 옮긴다.
    static void AssignRandomTeams()
    {
        if (!NetworkServer.active) return;
        serverDead.Clear(); serverEscaped.Clear(); // 새 판 시작: 죽음/탈출 기록 초기화 (혼자 방장도 같다)
        serverShots.Clear(); serverPapersTaken.Clear(); serverGatePending = false; // 발사 검사/종이 기록도 새 판으로. 혼자 방장은 이전 판 종이 번호가 남아 6장이 일찍 채워지는 걸 막는다
        if (OfflineHost) return; // 혼자 방장(싱글)의 팀은 여기서 안 정한다: Bot.AssignSoloTeams가 월드를 만들 때 랜덤으로 정한다 (50%로 술래/숨는 팀, 봇 5마리와 3:3)
        var ids = new List<int>();
        foreach (var kv in NetworkServer.connections) ids.Add(kv.Key);
        int hostId = NetworkServer.localConnection != null ? NetworkServer.localConnection.connectionId : 0;
        if (!ids.Contains(hostId)) ids.Add(hostId);
        var rnd = new System.Random();
        for (int i = ids.Count - 1; i > 0; i--) { int j = rnd.Next(i + 1); int t = ids[i]; ids[i] = ids[j]; ids[j] = t; }
        int n = ids.Count;
        int seekers = n / 2 + ((n % 2 == 1 && rnd.Next(2) == 0) ? 1 : 0); // 홀수면 잡는 쪽이 하나 더 많을 수도
        if (n == 1) seekers = rnd.Next(2);
        seekers = Mathf.Clamp(seekers, 0, MatchRules.TeamSize);
        int hiderSlot = 0; // 숨는 팀 시작 자리 번호도 배정 순서대로 (각자 다른 위치)
        for (int i = 0; i < n; i++)
        {
            bool seeker = i < seekers;
            int id = ids[i];
            serverTeams[id] = seeker ? Team.Seeker : Team.Hider;
            serverShots[id] = new ShotTrack { expectStartGrant = seeker }; // 잡는 팀은 시작 무기를 기다린다
            int slot = seeker ? i : Mathf.Min(hiderSlot++, 2); // 시작 자리 번호는 팀 안에서 배정 순서대로 (한 팀이 3명을 넘지 않아 겹치지 않는다)
            if (id == hostId)
            {
                var f = FindFirstObjectByType<FirstPersonController>();
                var hp = f != null ? f.GetComponent<Health>() : null;
                if (hp != null) hp.team = seeker ? Team.Seeker : Team.Hider;
                GameManager.LocalRole = seeker ? GameManager.Role.Seeker : GameManager.Role.Hider;
                RepaintRemoteColors(); // 내 팀 기준으로 상대 몸 색을 다시 칠한다
                MoveToTeamSpawn(seeker, slot);
            }
            else
            {
                NetworkConnectionToClient c;
                if (NetworkServer.connections.TryGetValue(id, out c) && c != null) c.Send(new TeamMsg { team = seeker ? (byte)1 : (byte)0, slot = (byte)slot });
            }
        }
        Debug.Log("[HushHunt] 팀 랜덤 배정: 총 " + n + "명 중 잡는 팀 " + seekers + "명");
    }

    // 내 팀은 청록, 상대 팀은 빨강 (봇과 같은 색). 어느 팀을 배정받아도 내 화면에서는 이 기준으로 보인다.
    static void ApplyTeamColor(Remote r)
    {
        if (r.shirt == null) return;
        var f = FindFirstObjectByType<FirstPersonController>();
        var hp = f != null ? f.GetComponent<Health>() : null;
        bool mine = hp != null && (r.team == 1 ? Team.Seeker : Team.Hider) == hp.team;
        Color c = mine ? new Color(0.1f, 0.85f, 0.7f) : new Color(1f, 0.15f, 0.1f);
        r.shirt.color = c;
        RuntimeMaterials.SetEmission(r.shirt, Color.black); // 자체 발광 없음: 손전등 빛이 닿을 때만 보인다
    }

    // 내 팀이 정해지거나 바뀌면 이미 만들어진 상대 몸 색도 새 기준으로 다시 칠한다.
    static void RepaintRemoteColors()
    {
        if (instance == null) return;
        foreach (var kv in instance.remotes) ApplyTeamColor(kv.Value);
    }

    static void Dispose(Remote r)
    {
        if (r.go != null)
        {
            var mc = r.go.GetComponentInChildren<Camera>();
            if (mc != null) mc.transform.SetParent(null, false); // 관전 카메라가 붙어 있으면 같이 지워지지 않게 뗀다
            Destroy(r.go);
        }
        if (r.lampMat != null) Destroy(r.lampMat);
        if (r.mats != null)
            foreach (var m in r.mats) if (m != null) Destroy(m);
    }

    // 마인크래프트 비율의 블록 인간형 (PlayerBody와 같은 치수: u = 5.8cm, 전체 32u = 약 1.86m).
    // 머리 8x8x8, 몸통 8x12x4, 팔/다리 4x12x4. 큐브만 쓰고 충돌은 없다. 원점은 발바닥.
    // 옷 색은 접속자 번호로 구분한다 (팀 정보는 아직 동기화하지 않음).
    static Remote MakeBlockHuman(int id)
    {
        const float u = 0.058f;
        Color shirtC = Color.HSVToRGB((id * 0.23f + 0.05f) % 1f, 0.6f, 0.85f);
        var shirt = RuntimeMaterials.CreateLit("Remote shirt", shirtC);
        var pants = RuntimeMaterials.CreateLit("Remote pants", new Color(0.20f, 0.22f, 0.45f));
        var skin = RuntimeMaterials.CreateLit("Remote skin", new Color(0.72f, 0.52f, 0.40f));
        var hair = RuntimeMaterials.CreateLit("Remote hair", new Color(0.18f, 0.11f, 0.06f));
        // 스스로 빛나지 않는다: 손전등 빛이 닿은 곳만 보인다 (비추지 않은 쪽은 안 보이게)

        var root = new GameObject("RemotePlayer_" + id).transform;
        BlockPart(root, "Torso", new Vector3(0f, 18f * u, 0f), new Vector3(8f * u, 12f * u, 4f * u), shirt);
        BlockPart(root, "Head", new Vector3(0f, 28f * u, 0f), new Vector3(8f * u, 8f * u, 8f * u), skin);
        BlockPart(root, "Hair", new Vector3(0f, 31.6f * u, -0.3f * u), new Vector3(8.3f * u, 1.6f * u, 8.3f * u), hair);
        BlockPart(root, "Eye L", new Vector3(-2f * u, 28.6f * u, 4.05f * u), new Vector3(1.6f * u, 1.2f * u, 0.3f * u), hair);
        BlockPart(root, "Eye R", new Vector3(2f * u, 28.6f * u, 4.05f * u), new Vector3(1.6f * u, 1.2f * u, 0.3f * u), hair);

        var r = new Remote { go = root.gameObject, mats = new[] { shirt, pants, skin, hair }, shirt = shirt };
        // 상대 몸은 전용 레이어: 내 '몸 주변 빛'(Flashlight NightVision)이 상대를 비추지 않게 한다. 손전등/달빛으로만 보인다.
        foreach (var rr in root.GetComponentsInChildren<Renderer>()) rr.gameObject.layer = Flashlight.RemoteBodyLayer;
        // 총알 광선이 맞는 상자 하나 (걷는 데는 걸리지 않게 내 몸과의 충돌은 UpdateRemotes에서 끈다)
        var hitGo = new GameObject("HitBox");
        hitGo.transform.SetParent(root, false);
        var cap = hitGo.AddComponent<CapsuleCollider>();
        cap.center = new Vector3(0f, 0.93f, 0f);
        cap.height = 1.86f;
        cap.radius = 0.35f;
        r.hitCol = cap;
        r.proxy = root.gameObject.AddComponent<RemoteHitProxy>();
        r.proxy.id = id;
        // 상대 발소리: 봇과 같은 낙엽 소리(3D, 방향 있음). 30m 안에서만 들린다. 블록 인간형은 컨트롤러가 없어 Footsteps가 위치 변화로 박자를 잡는다.
        var fst = root.gameObject.AddComponent<Footsteps>();
        fst.volume = 1f;
        r.legL = BlockLimb(root, "Leg L", new Vector3(-2f * u, 12f * u, 0f), 12f * u, 4f * u, pants);
        r.legR = BlockLimb(root, "Leg R", new Vector3(2f * u, 12f * u, 0f), 12f * u, 4f * u, pants);
        r.armL = BlockLimb(root, "Arm L", new Vector3(-6f * u, 24f * u, 0f), 12f * u, 4f * u, shirt);
        r.armR = BlockLimb(root, "Arm R", new Vector3(6f * u, 24f * u, 0f), 12f * u, 4f * u, shirt);
        BlockPart(r.armL, "Hand L", new Vector3(0f, -10f * u, 0f), new Vector3(4.05f * u, 4f * u, 4.05f * u), skin);
        BlockPart(r.armR, "Hand R", new Vector3(0f, -10f * u, 0f), new Vector3(4.05f * u, 4f * u, 4.05f * u), skin);
        return r;
    }

    static Transform BlockLimb(Transform parent, string name, Vector3 pivotPos, float length, float width, Material m)
    {
        var pivot = new GameObject(name).transform;
        pivot.SetParent(parent, false);
        pivot.localPosition = pivotPos;
        BlockPart(pivot, name + " Mesh", new Vector3(0f, -length * 0.5f, 0f), new Vector3(width, length, width), m);
        return pivot;
    }

    static void BlockPart(Transform parent, string name, Vector3 pos, Vector3 scale, Material m)
    {
        var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.name = name;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = pos;
        part.transform.localScale = scale;
        var col = part.GetComponent<Collider>();
        if (col != null) Destroy(col); // 시각 전용
        part.GetComponent<Renderer>().sharedMaterial = m;
    }

    void OnDestroy()
    {
        ClearRemotes();
    }
#endif
}
