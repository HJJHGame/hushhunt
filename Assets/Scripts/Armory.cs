using UnityEngine;

// 종이와 총 지급 규칙.
// - 종이를 찾은 잡는 팀 사람은 즉시 총(4발)을 받는다. 종이로 받는 건 사람당 한 번이다.
// - 누군가 첫 종이를 찾으면 그 시점부터 1분 뒤, 아직 총이 없는 잡는 팀 모두에게 자동 지급한다.
// - 종이를 이미 찾은(총이 있는) 사람은 다른 종이를 주울 수 없다.
public class Armory : MonoBehaviour
{
    public const float AutoGrantDelay = MatchRules.AutoGrantDelay; // 첫 종이 발견 후 자동 지급까지(초). 값은 MatchRules에서 바꾼다

    float firstPaperAt = -1f;
    float clock; // 일시정지 중엔 멈추는 게임 시계(초). 자동 지급 타이머가 쓴다.

    // 첫 종이가 발견됐고 자동 지급 시각이 아직 안 지났으면 남은 초, 아니면 -1.
    public float AutoGrantLeft
    {
        get
        {
            if (firstPaperAt < 0f) return -1f;
            float left = firstPaperAt + AutoGrantDelay - clock;
            return left > 0f ? left : -1f;
        }
    }

    public bool CanTakePaper(GunHolder who)
    {
        return who != null && who.IsAlive && who.IsSeeker && !who.HasGun;
    }

    // 종이를 주웠다.
    public void OnPaperTaken(GunHolder who)
    {
        if (!CanTakePaper(who)) return;
        if (firstPaperAt < 0f) firstPaperAt = clock;
        who.Grant(true);
    }

    GameManager gm0;
    string msg; float msgUntil;
    GUIStyle msgStyle;

    void OnGUI()
    {
        if (Time.unscaledTime >= msgUntil || MainMenu.IsMenuOpen || Event.current.type != EventType.Repaint) return;
        if (msgStyle == null) msgStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        float sc = Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.5f);
        msgStyle.fontSize = Mathf.RoundToInt(26f * sc);
        // 안내 띠(화면 높이 25% 기준 위 72 ~ 아래 32)와 겹치지 않게 띠 바로 아래에 둔다.
        UiTheme.Toast(new Rect(0f, Screen.height * 0.25f + 40f * sc, Screen.width, 48f * sc), msg, msgStyle, 1f, Color.white);
    }
    static readonly WeaponKind[] kinds3 = { WeaponKind.Pistol, WeaponKind.Rifle, WeaponKind.Knife }; // 자동 지급은 랜덤 무기

    void Update()
    {
        // 숨는 팀은 판이 시작되면 무기(권총/소총/칼) 중 하나를 무작위로 하나 받는다.
        if (gm0 == null) gm0 = FindFirstObjectByType<GameManager>();
        if ((NetAvatars.RealMulti || !MainMenu.IsMenuOpen) && (gm0 == null || !gm0.paused)) clock += Time.deltaTime; // 혼자 방장 싱글은 예전처럼 메뉴 열리면 시계가 멈춘다
        if (gm0 != null && (gm0.CurrentPhase == GameManager.Phase.Hiding || gm0.CurrentPhase == GameManager.Phase.Seeking))
        {
            foreach (var h in GunHolder.All)
            {
                if (h == null || !h.IsAlive || h.IsSeeker || h.GotStartWeapon) continue;
                h.GotStartWeapon = true;
                if (h.HasGun) continue;
                var kinds = new[] { WeaponKind.Pistol, WeaponKind.Rifle, WeaponKind.Knife };
                h.Grant(false, kinds[Random.Range(0, kinds.Length)]);
            }
        }

        // 1분이 지나면 총이 없는 잡는 팀 모두에게 지급한다 (늦게 합류한 사람도 같다).
        if (firstPaperAt >= 0f && clock >= firstPaperAt + AutoGrantDelay)
            foreach (var h in GunHolder.All)
                if (h != null && h.IsAlive && h.IsSeeker && !h.HasGun) h.Grant(false, kinds3[Random.Range(0, kinds3.Length)]);
    }
}
