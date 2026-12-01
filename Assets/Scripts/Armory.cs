using UnityEngine;

// 종이와 무기 지급 규칙.
// - 잡는 팀(술래)은 판이 시작되면 무기(권총/소총/칼) 중 하나를 무작위로 받는다. 숨는 팀은 맨손으로 시작한다.
// - 은행나무의 종이는 숨는 팀만 주울 수 있고, 6장을 팀이 함께 센다.
// - 6장을 모으면 살아 있는 숨는 팀 전원이 무작위 무기를 받고 탈출구가 열린다.
public class Armory : MonoBehaviour
{
    // 지금까지 모은 종이 수 (팀 공유). 멀티 참가자는 방장 중계로 맞춘다.
    public int PapersTaken { get; private set; }

    static readonly WeaponKind[] kinds3 = { WeaponKind.Pistol, WeaponKind.Rifle, WeaponKind.Knife }; // 지급은 랜덤 무기
    bool gatePending; // 종이 6장 완료: 탈출구를 연다 (수색 단계 전이라 못 열면 Update에서 재시도)

    // 종이를 주울 수 있는지. 살아 있는 숨는 팀만.
    public bool CanTakePaper(GunHolder who)
    {
        return who != null && who.IsAlive && !who.IsSeeker;
    }

    // 종이를 주웠다.
    public void OnPaperTaken(GunHolder who)
    {
        if (!CanTakePaper(who)) return;
        PapersTaken++;
        Toast(Loc.T("Paper ", "종이 ") + PapersTaken + "/" + MatchRules.PaperCount);
        // 멀티에서는 방장(NetAvatars)이 6장을 세어 방송한다. 싱글(오프라인 방장)은 여기서 바로 처리한다.
        if (!NetAvatars.RealMulti && PapersTaken >= MatchRules.PaperCount) ArmAllHidersLocal();
    }

    // 6장 도달(싱글/오프라인 방장): 살아 있는 숨는 팀 모두에게 무작위 무기를 주고 탈출구를 연다.
    void ArmAllHidersLocal()
    {
        foreach (var h in GunHolder.All)
            if (h != null && h.IsAlive && !h.IsSeeker && !h.HasGun)
                h.Grant(false, kinds3[Random.Range(0, kinds3.Length)]);
        gatePending = true;
    }

    // 멀티: 방장이 세어 준 누적 종이 수로 맞춘다 (중계가 늦어도 숫자는 방장이 기준).
    public void NoteRemotePapers(int taken)
    {
        if (taken > PapersTaken)
        {
            PapersTaken = taken;
            Toast(Loc.T("Paper ", "종이 ") + PapersTaken + "/" + MatchRules.PaperCount);
        }
    }

    // 멀티: 6장 도달 방송을 받았다. 이 PC 플레이어가 살아 있는 숨는 팀이면 무기를 받는다.
    public void ArmLocalHider()
    {
        foreach (var h in GunHolder.All)
        {
            if (h == null || h.GetComponent<FirstPersonController>() == null) continue; // 이 PC 플레이어만
            if (!h.IsAlive || h.IsSeeker || h.HasGun) return;
            h.Grant(false, kinds3[Random.Range(0, kinds3.Length)]);
            Toast(Loc.T("Got a weapon", "무기를 얻었다"));
            return;
        }
    }

    string msg; float msgUntil;
    void Toast(string t) { msg = t; msgUntil = Time.unscaledTime + 3f; }

    GameManager gm0;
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

    void Update()
    {
        // 술래는 판이 시작되면 무기(권총/소총/칼) 중 하나를 무작위로 하나 받는다.
        if (gm0 == null) gm0 = FindFirstObjectByType<GameManager>();
        if (gm0 != null && (gm0.CurrentPhase == GameManager.Phase.Hiding || gm0.CurrentPhase == GameManager.Phase.Seeking))
        {
            foreach (var h in GunHolder.All)
            {
                if (h == null || !h.IsAlive || !h.IsSeeker || h.GotStartWeapon) continue;
                h.GotStartWeapon = true;
                if (h.HasGun) continue;
                h.Grant(false, kinds3[Random.Range(0, kinds3.Length)]);
            }
        }

        // 종이 6장을 모았으면 탈출구를 연다. 수색 단계 전에는 OpenAt이 스스로 거부하니 열릴 때까지 재시도한다.
        if (gatePending)
        {
            var gate = FindFirstObjectByType<EscapeGate>();
            if (gate == null || gate.IsOpen) gatePending = false;
            else gate.OpenAt(-1);
        }
    }
}
