using System.Collections.Generic;
using UnityEngine;

// 탈출구. 술래가 전멸하면, 처음 술래가 스폰할 수 있던 5곳(Zones) 중 랜덤 한 곳이 탈출구가 되고 위치가 모두에게 공개된다.
// 살아 있는 숨는 팀 전원이 제한시간 안에 그 구역에 들어가 F를 3초 꾹 눌러 탈출해야 숨는 팀 승리.
// 시간 안에 못 나가면 숨는 팀 패배(GameManager가 IsOpen을 보고 처리).
public class EscapeGate : MonoBehaviour
{
    public const float HoldSeconds = MatchRules.GateHoldSeconds; // 구역 안에서 F를 누르고 있어야 하는 시간. 값은 MatchRules에서 바꾼다

    public bool IsOpen { get; private set; }

    // 이 PC에서 탈출구가 열렸을 때(어느 구역인지). 멀티플레이가 상대에게 알리는 데 쓴다.
    public static event System.Action<int> Opened;

    Vector3 pos;
    GameObject beam;
    GameManager gm;
    readonly HashSet<GunHolder> escaped = new HashSet<GunHolder>();
    float bannerUntil;
    float holdStart = -1f;
    GUIStyle style;
    FirstPersonController localFpc;

    void OnEnable() { Health.TeamWiped += OnTeamWiped; }
    void OnDisable() { Health.TeamWiped -= OnTeamWiped; }

    void Start() { gm = FindFirstObjectByType<GameManager>(); }

    void OnTeamWiped(Team t)
    {
        if (NetAvatars.NetOn) return; // 온라인: 탈출구는 방장이 연다
        if (t == Team.Seeker) Open();
    }

    static bool InsideZone(Vector3 p, Vector3 center)
    {
        float h = Zones.Size * 0.5f;
        return Mathf.Abs(p.x - center.x) <= h && Mathf.Abs(p.z - center.z) <= h;
    }

    void Open() { OpenAt(-1); }

    // zone이 0 이상이면 그 구역으로 연다(멀티플레이에서 상대가 정한 구역). -1이면 랜덤으로 정하고 Opened로 알린다.
    public void OpenAt(int zone)
    {
        if (IsOpen || gm == null || gm.CurrentPhase != GameManager.Phase.Seeking) return;
        Zones.Init();
        int idx = zone >= 0 && zone < Zones.Centers.Length ? zone : Random.Range(0, Zones.Centers.Length);
        var c = Zones.Centers[idx];
        pos = new Vector3(c.x, 0f, c.y);
        IsOpen = true;
        bannerUntil = Time.unscaledTime + 5f;

        // 먼 곳에서도 보이는 초록 빛기둥
        var mat = RuntimeMaterials.CreateUnlit("Gate Open", new Color(0.2f, 1f, 0.35f)); // 빌드에서 셰이더가 없어도 죽지 않게
        beam = GameObject.CreatePrimitive(PrimitiveType.Cube);
        beam.name = "Gate Beam";
        beam.transform.position = pos + Vector3.up * 40f;
        beam.transform.localScale = new Vector3(1f, 80f, 1f);
        if (mat != null) beam.GetComponent<Renderer>().sharedMaterial = mat;
        beam.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Destroy(beam.GetComponent<Collider>());
        if (zone < 0 && Opened != null) Opened(idx);
    }

    void Update()
    {
        if (gm == null) return;

        if (!IsOpen || gm.CurrentPhase != GameManager.Phase.Seeking) return;

        // 로컬 플레이어: 구역 안에서 F를 3초 누르면 탈출
        if (localFpc == null) localFpc = FindFirstObjectByType<FirstPersonController>();
        var fpc = localFpc;
        var me = fpc != null ? fpc.GetComponent<GunHolder>() : null;
        if (me != null && me.IsAlive && !me.IsSeeker && !escaped.Contains(me) && !MainMenu.IsMenuOpen
            && InsideZone(me.transform.position, pos) && Input.GetKey(KeyCode.F))
        {
            if (holdStart < 0f) holdStart = Time.unscaledTime;
            if (Time.unscaledTime - holdStart >= HoldSeconds)
            {
                escaped.Add(me);
                me.Escaped = true; // 탈출 뒤에는 피해를 받지 않는다
                fpc.enabled = false;
                holdStart = -1f;
            }
        }
        else holdStart = -1f;

        // 살아 있는 숨는 팀이 모두 탈출했으면 숨는 팀 승리.
        int alive = 0, outCount = 0;
        foreach (var h in GunHolder.All)
        {
            if (h == null || !h.IsAlive || h.IsSeeker || h.GetComponent<Bot>() != null) continue; // 봇은 탈출하지 않으니 세지 않는다
            alive++;
            if (escaped.Contains(h)) outCount++;
        }
        if (!NetAvatars.NetOn && alive > 0 && alive == outCount) gm.EndRound(GameManager.Outcome.HidersEscaped);
    }

    void OnGUI()
    {
        if (!IsOpen || MainMenu.IsMenuOpen || gm == null || gm.CurrentPhase != GameManager.Phase.Seeking) return;
        if (Event.current.type != EventType.Repaint) return;
        // 화면을 그릴 때마다 찾지 않도록 한 번 찾아 둔 걸 쓴다 (없으면 다음에 다시 찾는다).
        if (localFpc == null) localFpc = FindFirstObjectByType<FirstPersonController>();
        var me = localFpc != null ? localFpc.GetComponent<GunHolder>() : null;
        var cam = Camera.main;
        if (me == null || cam == null) return; // 위치는 팀 상관없이 전원에게 공개

        if (style == null) style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        float scale = Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.5f); // 다른 HUD와 같은 배율
        style.fontSize = Mathf.RoundToInt(24f * scale);

        string text;
        if (escaped.Contains(me)) text = Loc.T("You escaped! Waiting for the others", "탈출 성공! 다른 사람을 기다리는 중");
        else
        {
            Vector3 to = pos - cam.transform.position;
            to.y = 0f;
            Vector3 fwd = cam.transform.forward; fwd.y = 0f;
            float ang = Vector3.SignedAngle(fwd, to, Vector3.up); // +면 오른쪽
            string arrow = HudText.Pixel // 픽셀 글꼴에는 화살표 글자가 없을 수 있어 영어에서는 ASCII로
                ? (Mathf.Abs(ang) < 20f ? "^" : (Mathf.Abs(ang) > 140f ? "v" : (ang > 0f ? ">" : "<")))
                : (Mathf.Abs(ang) < 20f ? "↑" : (Mathf.Abs(ang) > 140f ? "↓" : (ang > 0f ? "→" : "←")));
            text = (Time.unscaledTime < bannerUntil ? Loc.T("All seekers down! The exit is open\n", "술래 전멸! 탈출구가 열렸다\n") : "") + Loc.T("Exit ", "탈출구 ") + arrow + " " + Mathf.RoundToInt(to.magnitude) + "m";
            if (!me.IsSeeker && InsideZone(me.transform.position, pos))
                text += holdStart >= 0f
                    ? Loc.T("\nEscaping... ", "\n탈출 중... ") + Mathf.RoundToInt(Mathf.Clamp01((Time.unscaledTime - holdStart) / HoldSeconds) * 100f) + "%"
                    : Loc.T("\nHold F for 3 seconds to escape", "\nF를 3초 꾹 눌러 탈출");
        }
        UiTheme.Toast(new Rect(0f, Screen.height * 0.16f, Screen.width, 100f * scale), text, style, 1f, Color.white);
    }
}
