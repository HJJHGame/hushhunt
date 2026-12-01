using System.Collections.Generic;
using UnityEngine;

public enum Team { Hider, Seeker }

// 확정 전투 규칙 값: 체력 100. 무기별 피해는 GunHolder(RifleDamage/PistolDamage/KnifeDamage)에 있고,
// 팀과 상관없이 같은 값이 들어간다 (소총 3발, 권총 5발, 칼 4번).
public static class CombatRules
{
    public const float MaxHp = 100f;
}

// 한 판의 규칙 판정을 한곳에 모은 곳. 나중에 멀티플레이어에서는 "방장(서버)"만 이 판정을 내리고,
// 다른 플레이어는 입력(이동, 발사 요청)만 보낸다. 지금(혼자 하기)은 내 컴퓨터가 방장이라 동작은 그대로다.
// 숫자(시간, 무기 수치)와 "이게 되는가?" 판정(쏠 수 있나, 피해를 받나, 누가 이겼나)만 여기에 있고,
// 화면/소리/연출은 각 컴포넌트에 남는다.
public static class MatchRules
{
    // ---- 시간 ----
    public const float HideSeconds = 10f;   // 숨는 시간 (이 숫자 하나로 바꾼다). 수색에는 제한시간이 없다: 전멸/탈출로만 판이 끝난다

    // ---- 무기 수치: 팀과 상관없이 같은 무기는 같은 값 ----
    public const int RifleRounds = 6;           // 볼트액션 소총 탄약 (재장전 없음). 6발 = 3발씩 2명
    public const int PistolRounds = 7;          // 권총 탄약
    public const float RifleDamage = 34f;       // 소총: 한 발 34 (3발)
    public const float PistolDamage = 20f;      // 권총: 한 발 20 (5발)
    public const float KnifeDamage = 33f;       // 칼: 한 번 33 (4번)
    public const float RifleCooldown = 1.7f;    // 소총 발사 간격(초): 볼트를 당겨 다시 장전하는 시간
    public const float PistolCooldown = 0.45f;  // 권총 발사 간격(초): 반자동
    public const float KnifeCooldown = 2f;      // 칼 휘두르는 간격(초)
    public const float RifleRange = 1000f;      // 소총: 사거리 제한 없음
    public const float PistolRange = 60f;       // 권총: 사거리(m). 이 안에서는 거리와 상관없이 같은 피해
    public const float KnifeRange = 2.5f;       // 칼 닿는 거리(m). 예전 2 (조금 늘려 달라고 해서 올림)
    public const float RifleSpreadDeg = 0.5f;   // 소총 탄 퍼짐(도, 약간)
    public const float PistolSpreadDeg = 1f;    // 권총 탄 퍼짐(도, 아주 약간)

    // ---- 튜닝 값: 게임 전체의 조절 숫자는 여기만 바꾼다. 각 코드는 이 값을 참조만 한다 ----
    // 시야/가시 거리(m): 역할 x 손전등 켬/끔. 그 너머는 완전한 어둠.
    public const float SeekerOnVision = 20f;   // 술래, 손전등 켬. 숨는 쪽보다 좁다 (숨는 쪽이 앞서 달아나게)
    public const float SeekerOffVision = 10f;  // 술래, 손전등 끔
    public const float HiderOnVision = 30f;    // 숨는 쪽, 손전등 켬
    public const float HiderOffVision = 15f;   // 숨는 쪽, 손전등 끔
    public const float BeamVision = 60f;       // 손전등 불빛/빛기둥이 보이는 최대 거리 (몸이 안개에 가려도 빛은 보인다)
    public const float FarClip = 65f;          // 카메라가 그리는 최대 거리. BeamVision보다 조금 크게
    public const float FarFogStart = 0.6f;     // 안개 시작 = 시야 거리 x 이 값
    public const float FarFogEnd = 1f;         // 안개 끝 = 시야 거리 x 이 값
    public const float ViewFov = 50f;          // 세로 시야각(도)

    // 손전등
    public const float LampIntensity = 8f;          // 밝기 (3.5 -> 5.0 -> 6.5 -> 8.0)
    public const float SpotAngle = 60f;             // 빛 원뿔 각도(도)
    public const float CloseFalloffDistance = 1.5f; // 이 거리 안에서 가까워질수록 어두워진다(m)
    public const float CloseMinFactor = 0.4f;       // 바짝 붙었을 때 밝기 배율
    public const float SprintTiltDegrees = 28f;     // 달릴 때 손전등을 숙이는 각도(도)

    // 밤 밝기
    public const float FaintAmbient = 1f;     // 환경광 (0.25 -> 0.5 -> 0.8 -> 1.0)
    public const float MoonIntensity = 0.08f; // 달빛

    // 소리 거리(m)와 크기
    public const float FootstepHearDistance = 30f; // 발소리: 내가 듣는 상대 발소리도, 술래 봇이 듣는 내 발소리도 이 값 하나
    public const float FootstepLength = 1.6f;      // 발소리 한 번당 이동 거리
    public const float FootstepVolume = 0.55f;     // 발소리 크기
    public const float FootstepOwnRatio = 0.35f;   // 내 발소리 크기 비율 (상대 대비)
    public const float HeartbeatRange = 15f;       // 이 안에 술래가 오면 심장 소리 시작
    public const float HeartbeatMinVolume = 0.6f;  // 심장 소리 가장자리 볼륨
    public const float HeartbeatGain = 1.8f;       // 심장 소리 자체 배율
    public const float RainHearDistance = 30f;     // 종이 빗소리가 들리는 최대 거리 (예전 15m의 2배)
    public const float PaperSoundFade = 0.8f;      // 주운 종이 빗소리가 서서히 꺼지는 시간(초)
    // 바람소리 (가끔 작게 한 번씩 분다)
    public const float WindVolume = 0.09f;        // 한 번 불 때의 최대 크기
    public const float GustMinGap = 15f, GustMaxGap = 40f;       // 다음 바람까지 쉬는 시간(초), 이 범위에서 무작위
    public const float FirstGustMin = 8f, FirstGustMax = 25f;    // 판 시작 후 첫 바람까지(초)
    public const float GustMinLen = 8f, GustMaxLen = 14f;        // 한 번 부는 길이(초)
    public const float GunshotMapWide = 450f;      // 총소리가 들리는 최대 거리

    // 봇
    public const float BotSpeed = 3.5f;         // 걷는 속도(m/s)
    public const float BotChaseSpeed = 3.8f;    // 추격 속도 (사람 걷기 4, 달리기 6보다 느리다)
    public const float BotDetectRange = 22.5f;  // 이 안에서 벽에 안 막히면 보인다. (예전에 술래 켬 시야와 같은 값이었다. 시야를 20m로 줄였지만 봇 탐지 거리는 그대로 22.5m)
    public const float BotLoseSeconds = 4f;     // 놓친 뒤 마지막 위치를 쫓는 시간
    public const float BotChaseStopDist = 3f;   // 이 거리 안에서는 더 다가가지 않는다
    public const float BotRetargetSeconds = 8f; // 이 시간 안에 못 가면 새 목적지
    public const float BotWanderRadius = 40f;   // 한 번에 정하는 목적지 거리(m)

    // 내 이동/스태미나
    public const float WalkSpeed = 4f;
    public const float SprintSpeed = 6f;
    public const float CrouchSpeed = 1.5f;
    public const float SlowWalkSpeed = 2.5f;
    public const float StaminaMax = 100f;
    public const float StaminaDrainPerSecond = 12f; // 달리기 지속 약 8.3초
    public const float StaminaRegenPerSecond = 20f;

    // 규칙 타이밍/멀티 검증
    public const int PaperCount = 6;            // 맵에 놓는 종이 수 (은행나무 80그루 중). 숨는 팀이 다 찾으면 전원 무장 + 탈출구 열림
    public const float GrindSeconds = 4f;       // 돌 갈리는 소리 길이 = 수색 시작 뒤 술래 정지 시간
    public const float GateHoldSeconds = 3f;    // 탈출구에서 F를 누르고 있어야 하는 시간
    public const float HitRangeSlack = 4f;      // 멀티: 사거리 + 이 만큼까지는 인정 (위치 메시지 지연/보간)
    public const float HitCooldownSlack = 0.8f; // 멀티: 쿨다운의 80%보다 빠른 보고는 거절

    // 잔디/덮개/불빛 점 렌더 거리(m)
    public const float GrassDrawDistance = BeamVision; // 잔디 그리는 범위 (불빛이 보이는 곳까지)
    public const float CoverCullDistance = BeamVision; // 바닥 덮개 컬링
    public const float GrassLod0Dist = 6f;   // 이 안은 정밀 모델
    public const float GrassLod1Dist = 12f;  // 이 안은 중간, 그 너머는 가장 단순
    public const float BeaconMinDistance = 8f; // 이보다 가까우면 점 대신 진짜 빛이 보인다

    // ---- 팀 편성 (멀티) ----
    public const int TeamSize = 3; // 한 팀 최대 인원 (3:3 = 6명)

    // 새로 들어온 사람의 팀: 인원이 적은 쪽. 같으면 숨는 팀. 한쪽이 꽉 찼으면 다른 쪽.
    public static Team PickTeam(int hiders, int seekers)
    {
        if (hiders >= TeamSize && seekers < TeamSize) return Team.Seeker;
        if (seekers >= TeamSize && hiders < TeamSize) return Team.Hider;
        return seekers < hiders ? Team.Seeker : Team.Hider;
    }

    public static int RoundsOf(WeaponKind k) { return k == WeaponKind.Rifle ? RifleRounds : (k == WeaponKind.Pistol ? PistolRounds : 0); }
    public static float DamageOf(WeaponKind k) { return k == WeaponKind.Rifle ? RifleDamage : (k == WeaponKind.Pistol ? PistolDamage : KnifeDamage); }
    public static float CooldownOf(WeaponKind k) { return k == WeaponKind.Rifle ? RifleCooldown : (k == WeaponKind.Pistol ? PistolCooldown : KnifeCooldown); }
    public static float RangeOf(WeaponKind k) { return k == WeaponKind.Knife ? KnifeRange : (k == WeaponKind.Pistol ? PistolRange : RifleRange); }
    public static float SpreadOf(WeaponKind k) { return k == WeaponKind.Rifle ? RifleSpreadDeg : (k == WeaponKind.Pistol ? PistolSpreadDeg : 0f); }

    // ---- 판정 ----
    public enum FireBlock { None, NotSeeking, NoWeapon, NoAmmo, Cooldown }

    // 지금 쏠(휘두를) 수 있나. 막혔다면 이유를 돌려준다. 시각은 서버 시계(지금은 Time.unscaledTime) 기준.
    public static FireBlock CheckFire(GameManager.Phase phase, bool hasGun, WeaponKind weapon, int ammo, float now, float nextFireAt)
    {
        if (phase != GameManager.Phase.Seeking) return FireBlock.NotSeeking;
        if (!hasGun) return FireBlock.NoWeapon;
        if (weapon != WeaponKind.Knife && ammo <= 0) return FireBlock.NoAmmo;
        if (now < nextFireAt) return FireBlock.Cooldown;
        return FireBlock.None;
    }

    // 피해를 받을 수 있나: 수색 시간에만(판 정보가 없으면 허용), 탈출한 사람은 받지 않는다.
    public static bool CanTakeDamage(GameManager gm, bool escaped)
    {
        if (escaped) return false;
        return gm == null || gm.CurrentPhase == GameManager.Phase.Seeking;
    }

    // 맞힐 수 있는 상대인가: 살아 있고 다른 팀이어야 한다.
    public static bool IsValidTarget(Team attacker, Team victim, bool victimDead)
    {
        return !victimDead && victim != attacker;
    }

    // 한 팀이 전멸했을 때 판 결과. 숨는 팀 전멸이면 잡는 팀 승리, 잡는 팀 전멸이면 숨는 팀 승리(반격 성공).
    public static GameManager.Outcome OutcomeOnTeamWiped(Team wiped)
    {
        return wiped == Team.Hider ? GameManager.Outcome.SeekersWin : GameManager.Outcome.HidersWin;
    }

}

// 체력과 피격 처리. 플레이어(로컬)와 테스트용 봇(Bot), 나중에 다른 플레이어도 이 컴포넌트를 붙인다.
// - 피해는 TakeDamage(수치)로 받는다. 무기 한 번의 피해량은 GunHolder.DamageOf가 정한다.
// - 죽으면 이동을 멈추고, 부활은 없다 (테스트용 G 팀 전환만 예외). 한 팀이 전멸하면 알린다.
// - 숨는 팀이 전멸하면 잡는 팀 승리, 잡는 팀이 전멸하면 숨는 팀 승리(GameManager.EndRound). 온라인 판정은 방장이 한다
public class Health : MonoBehaviour
{
    public Team team = Team.Hider;

    public float Hp { get; private set; }
    public float Hp01 { get { return Hp / CombatRules.MaxHp; } }
    public bool IsDead { get; private set; }
    // 캐릭터별 스태미나 (싱글 G 조종 이전용). 조종 중인 몸은 FirstPersonController가 들고 있고, 몸을 떠난 캐릭터는 여기에 비율로 남아 봇 몸에서 회복된다.
    public float StoredStamina01 = 1f;
    public bool StoredExhausted;
    public bool LampOn = true; // 캐릭터별 손전등 켬/끔 (G로 옮겨도 각자 그대로). 조종 중에는 Flashlight가, 봇 몸에서는 Bot이 이 값을 따른다.
    public int CharId; // 캐릭터 번호 (싱글: 플레이어로 시작한 캐릭터 0, 봇 1~5). 조종이 옮겨 가도 캐릭터를 따라다닌다.

    // 조종 이전(G): 두 몸이 서로의 캐릭터 상태(팀/체력/번호)를 맞바꾼다. 둘 다 살아 있을 때만 쓴다 (죽은 캐릭터는 대상이 아니다).
    public void SwapStateWith(Health o)
    {
        Team t = team; team = o.team; o.team = t;
        float h = Hp; Hp = o.Hp; o.Hp = h;
        int c = CharId; CharId = o.CharId; o.CharId = c;
        h = StoredStamina01; StoredStamina01 = o.StoredStamina01; o.StoredStamina01 = h;
        bool ex = StoredExhausted; StoredExhausted = o.StoredExhausted; o.StoredExhausted = ex;
        ex = LampOn; LampOn = o.LampOn; o.LampOn = ex;
    }

    public event System.Action<Health, float, GameObject> Damaged; // 누가, 얼마, 누구한테서
    public event System.Action<Health> Died;

    static readonly List<Health> all = new List<Health>();

    GameManager gm;

    void Awake()
    {
        Hp = CombatRules.MaxHp;
        IsDead = false;
    }

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() { all.Remove(this); }

    void Start()
    {
        gm = FindFirstObjectByType<GameManager>();
    }

    public void TakeDamage(float amount, GameObject source)
    {
        if (IsDead || amount <= 0f) return;
        // 탈출에 성공한 사람은 이후 피해를 받지 않는다.
        // 수색 시간에만 피해를 받는다. 숨는 시간(10초)엔 아무 피해도 없다. 판정은 MatchRules.
        var gh = GetComponent<GunHolder>();
        if (!MatchRules.CanTakeDamage(gm, gh != null && gh.Escaped)) return;

        Hp = Mathf.Max(0f, Hp - amount);
        if (Damaged != null) Damaged(this, amount, source);
        if (Hp <= 0f) Die();
    }

    // 테스트용(G 팀 전환): 죽은 상태를 풀고 체력을 채우고 다시 움직일 수 있게 한다.
    // 혼자 테스트할 때 술래로 죽은 뒤 숨는 팀으로 돌아와 탈출해 보는 용도. 실제 판에는 부활이 없다.
    public void ReviveForTest()
    {
        IsDead = false;
        Hp = CombatRules.MaxHp;
        var move = GetComponent<FirstPersonController>();
        if (move != null) move.enabled = true;
    }

    void Die()
    {
        IsDead = true;
        var move = GetComponent<FirstPersonController>();
        if (move != null) move.enabled = false;
        // 구독자(HUD/관전 등)에서 예외가 나도 아래 전멸 판정이 건너뛰어지지 않게 감싼다.
        try { if (Died != null) Died(this); } catch (System.Exception e) { Debug.LogException(e); }

        // 온라인: 다른 PC 플레이어는 여기 Health가 없어서 이 PC만 세면 한 명만 죽어도 전멸로 잘못 본다. 전멸 판정은 방장(NetAvatars)이 한다.
        if (NetAvatars.NetOn) return;
        // 같은 팀이 모두 죽었는지 확인한다 (사라졌거나 꺼진 대상은 세지 않는다).
        foreach (var h in all)
            if (h != null && h.isActiveAndEnabled && h.team == team && !h.IsDead) return;
        Debug.Log("[HushHunt] " + (team == Team.Hider ? "숨는" : "잡는") + " 팀 전멸");
        var outcome = MatchRules.OutcomeOnTeamWiped(team); // 전멸은 항상 판을 끝낸다 (숨는 팀 전멸=술래 승, 잡는 팀 전멸=숨는 팀 승)
        if (gm == null) gm = FindFirstObjectByType<GameManager>(); // 캐시가 비어 있어도 판을 끝낸다
        if (gm != null) gm.EndRound(outcome);
    }
}
