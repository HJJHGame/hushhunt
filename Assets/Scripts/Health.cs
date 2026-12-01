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
    public const float HideSeconds = 10f;   // 숨는 시간 (이 숫자 하나로 바꾼다)
    public const float SeekSeconds = 540f;  // 수색 시간 (9분)
    public const float MatchSeconds = HideSeconds + SeekSeconds; // 한 판 총 제한시간 (숨는 시간 포함)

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

    // 한 팀이 전멸했을 때 판 결과. 숨는 팀 전멸이면 잡는 팀 승리, 잡는 팀 전멸은 판을 끝내지 않는다(탈출구가 열림).
    public static GameManager.Outcome OutcomeOnTeamWiped(Team wiped)
    {
        return wiped == Team.Hider ? GameManager.Outcome.SeekersWin : GameManager.Outcome.None;
    }

    // 제한시간 종료 결과: 탈출구가 열려 있으면(술래 전멸 후 전원 탈출 실패) 잡는 팀 승리, 아니면 숨는 팀 승리.
    public static GameManager.Outcome TimeoutOutcome(bool gateOpen)
    {
        return gateOpen ? GameManager.Outcome.SeekersWin : GameManager.Outcome.HidersWin;
    }

}

// 체력과 피격 처리. 플레이어(로컬)와 테스트용 봇(Bot), 나중에 다른 플레이어도 이 컴포넌트를 붙인다.
// - 피해는 TakeDamage(수치)로 받는다. 무기 한 번의 피해량은 GunHolder.DamageOf가 정한다.
// - 죽으면 이동을 멈추고, 부활은 없다 (테스트용 G 팀 전환만 예외). 한 팀이 전멸하면 알린다.
// - 숨는 팀이 전멸하면 잡는 팀 승리(GameManager.EndRound). 잡는 팀 전멸은 TeamWiped 이벤트만 쏜다
//   (탈출구가 열리는 조각이 이어서 처리한다).
public class Health : MonoBehaviour
{
    public Team team = Team.Hider;

    public float Hp { get; private set; }
    public float Hp01 { get { return Hp / CombatRules.MaxHp; } }
    public bool IsDead { get; private set; }
    public int CharId; // 캐릭터 번호 (싱글: 플레이어로 시작한 캐릭터 0, 봇 1~5). 조종이 옮겨 가도 캐릭터를 따라다닌다.

    // 조종 이전(G): 두 몸이 서로의 캐릭터 상태(팀/체력/번호)를 맞바꾼다. 둘 다 살아 있을 때만 쓴다 (죽은 캐릭터는 대상이 아니다).
    public void SwapStateWith(Health o)
    {
        Team t = team; team = o.team; o.team = t;
        float h = Hp; Hp = o.Hp; o.Hp = h;
        int c = CharId; CharId = o.CharId; o.CharId = c;
    }

    public event System.Action<Health, float, GameObject> Damaged; // 누가, 얼마, 누구한테서
    public event System.Action<Health> Died;
    public static event System.Action<Team> TeamWiped;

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
        // 수색 시간에만 피해를 받는다. 숨는 시간(60초)엔 아무 피해도 없다. 판정은 MatchRules.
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
        try { if (TeamWiped != null) TeamWiped(team); } catch (System.Exception e) { Debug.LogException(e); }
        var outcome = MatchRules.OutcomeOnTeamWiped(team);
        if (outcome != GameManager.Outcome.None)
        {
            if (gm == null) gm = FindFirstObjectByType<GameManager>(); // 캐시가 비어 있어도 판을 끝낸다
            if (gm != null) gm.EndRound(outcome);
        }
    }
}
