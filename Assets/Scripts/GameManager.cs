using UnityEngine;

// 한 판의 흐름: 타이틀 대기 -> 숨는 시간(60초) -> 수색 시간(9분) -> 종료. 제한시간은 숨는 시간을 포함해 총 10분.
// 확정 규칙: 시간이 다 되면 숨는 팀 승리(단, 술래 전멸 후 탈출구가 열렸는데 전원 탈출 못 하면 숨는 팀 패배).
// 잡는 팀이 숨는 팀을 전멸시키면 잡는 팀 승리, 살아 있는 숨는 팀 전원이 탈출구로 나가면 숨는 팀 승리.
// 전멸/탈출은 아직 없다. 나중 단계(종이->총, 체력, 탈출구)가 EndRound(결과)를 부르면 된다.
// 캐릭터/무기/네트워크는 아직 없으므로 이 단계에서는 단계 전환, 화면 표시, 종료 후 R 키 재시작만 담당한다.
// Waiting 단계는 MainMenu 타이틀 화면과 짝이다. 타이머는 돌지 않는다.
public class GameManager : MonoBehaviour
{
    public enum Phase { Waiting, Hiding, Seeking, Ended }
    public enum Outcome { None, HidersWin, SeekersWin, HidersEscaped } // 판 결과 (Ended일 때 의미 있음)
    public enum Role { Hider, Seeker }

    // 확정 규칙 값. 씬에 저장된 값이 아니라 항상 이 상수를 쓴다 (Start에서 덮어씀).
    public const float HideSeconds = MatchRules.HideSeconds;
    public const float MatchSeconds = MatchRules.MatchSeconds; // 한 판 총 제한시간 (숨는 시간 60초 포함). 수색 시간은 540초(9분)

    // 로컬 플레이어의 팀. 혼자 테스트에서는 GameSystems가 시작할 때 정하고 G로 바뀐다. (잡는 팀 시점은 숨는 시간 동안 검은 화면 + 타이머)
    public static Role LocalRole = Role.Hider;

    // 단계/결과가 바뀔 때 알린다. 종이/총/체력/탈출구 같은 다음 단계들이 여기에 붙는다.
    public event System.Action<Phase> PhaseChanged;
    public event System.Action<Outcome> RoundEnded;

    [Header("단계별 시간 (초)")]
    public float hideDuration = 60f;  // 숨는 팀이 숨는 시간
    public float seekDuration = 300f; // 수색 시간. 다 지나면 잡는 팀 승리

    [Header("연출")]
    public float bannerSeconds = 3f;  // "수색 시작" 안내가 떠 있는 시간
    public float urgentSeconds = 10f; // 남은 시간이 이 이하면 빨갛게 맥동

    public Phase CurrentPhase { get; private set; }
    public Outcome Result { get; private set; }
    public float TimeLeft { get; private set; }

    // MainMenu가 열려 있으면 타이머를 멈춘다.
    public bool paused;

    float bannerUntil = -1f;

    // OnGUI마다 GUIStyle을 새로 만들면 GC가 계속 쌓이므로 처음 한 번만 만든다.
    static GUIStyle timerStyle, titleStyle, subStyle;

    static GameManager inst;
    // 술래가 숨는 시간 동안 검은 화면에서 기다리는 중인가. 이때는 맵 소리(바람, 종이 빗소리, 남의 발소리)를 막는다.
    public static bool SeekerBlackout { get { return inst != null && inst.CurrentPhase == Phase.Hiding && LocalRole == Role.Seeker; } }

    void Start()
    {
        inst = this;
        // 타이틀 화면에서 '연습 시작'을 누르면 BeginRound로 실제 판이 시작된다.
        hideDuration = HideSeconds;
        seekDuration = MatchSeconds - HideSeconds;
        Result = Outcome.None;
        CurrentPhase = Phase.Waiting;
        TimeLeft = hideDuration;
    }

    void SetPhase(Phase p)
    {
        CurrentPhase = p;
        if (PhaseChanged != null) PhaseChanged(p);
    }

    // 판을 끝낸다. 시간 종료(숨는 팀 승리), 전멸(잡는 팀 승리), 탈출(숨는 팀 승리)이 부른다.
    public void EndRound(Outcome result)
    {
        if (CurrentPhase == Phase.Ended || CurrentPhase == Phase.Waiting) return;
        Result = result;
        TimeLeft = 0f;
        SetPhase(Phase.Ended);
        if (RoundEnded != null) RoundEnded(result);
    }

    // 타이틀 메뉴에서 호출: 숨는 시간부터 판을 시작한다.
    // 멀티플레이가 채운다: 판이 시작되기 직전에 방장이 팀을 랜덤으로 정한다.
    public static System.Action BeforeBegin;

    bool building; // 월드를 만드는 중 (두 프레임)

    public void BeginRound()
    {
        if (CurrentPhase != Phase.Waiting || building) return;
        if (BeforeBegin != null) { try { BeforeBegin(); } catch (System.Exception e) { Debug.LogException(e); } }
        if (!GameSystems.WorldBuilt) { StartCoroutine(BuildThen(Phase.Hiding, hideDuration)); return; }
        TimeLeft = hideDuration;
        SetPhase(Phase.Hiding);
    }

    // 월드는 판이 시작될 때 처음 만든다. 새로 붙은 시스템들이 Start까지 끝낸 뒤(두 프레임 뒤) 단계를 바꾼다.
    System.Collections.IEnumerator BuildThen(Phase phase, float timeLeft)
    {
        building = true;
        GameSystems.BuildWorld();
        yield return null;
        yield return null;
        building = false;
        TimeLeft = timeLeft;
        SetPhase(phase);
        if (phase == Phase.Seeking) bannerUntil = Time.unscaledTime + bannerSeconds;
    }

    // 멀티플레이: 방장(호스트)의 단계/남은 시간에 맞춘다. 참가자 PC에서만 NetAvatars가 부른다.
    // 호스트가 판을 시작했으면 참가자도 같이 시작하고, 이후에는 남은 시간이 0.5초 넘게 어긋날 때만 맞춘다.
    public void SyncFromHost(Phase phase, float timeLeft)
    {
        if (phase != Phase.Hiding && phase != Phase.Seeking) return; // 종료/대기는 아직 동기화하지 않는다
        if (CurrentPhase == Phase.Waiting)
        {
            if (building) return;
            if (!GameSystems.WorldBuilt) { StartCoroutine(BuildThen(phase, timeLeft)); return; } // 참가자도 시작을 받은 이 순간 월드를 만든다
            TimeLeft = timeLeft;
            SetPhase(phase);
            if (phase == Phase.Seeking) bannerUntil = Time.unscaledTime + bannerSeconds;
            return;
        }
        if (CurrentPhase == Phase.Hiding && phase == Phase.Seeking)
        {
            TimeLeft = timeLeft;
            bannerUntil = Time.unscaledTime + bannerSeconds;
            SetPhase(Phase.Seeking);
            return;
        }
        if (CurrentPhase == phase && Mathf.Abs(TimeLeft - timeLeft) > 0.5f) TimeLeft = timeLeft;
    }

    void Update()
    {
        if (CurrentPhase == Phase.Ended)
        {
            if (Input.GetKeyDown(KeyCode.R))
                Restart();
            return;
        }
        if (paused || CurrentPhase == Phase.Waiting) return;

        TimeLeft -= Time.deltaTime;
        if (TimeLeft > 0f) return;

        if (CurrentPhase == Phase.Hiding)
        {
            TimeLeft = seekDuration;
            bannerUntil = Time.unscaledTime + bannerSeconds;
            SetPhase(Phase.Seeking);
        }
        else
        {
            // 제한시간 종료: 술래가 살아 있으면 숨는 팀 승리.
            // 술래가 전멸해 탈출구가 열렸는데 전원 탈출 못 했으면 숨는 팀 패배.
            var gate = FindFirstObjectByType<EscapeGate>();
            EndRound(MatchRules.TimeoutOutcome(gate != null && gate.IsOpen));
        }
    }

    // 멀티플레이가 채운다: true를 돌려주면 이 PC에서는 직접 재시작하지 않는다 (참가자는 방장이 재시작하길 기다린다).
    public static System.Func<bool> RestartHook;

    void Restart()
    {
        if (RestartHook != null && RestartHook()) return;
        SceneReloader.ReloadActive();
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        if (MainMenu.IsMenuOpen || CurrentPhase == Phase.Waiting) return;
        EnsureStyles();

        bool urgent = CurrentPhase != Phase.Ended && TimeLeft <= urgentSeconds;
        Color timeColor = Color.white;
        if (urgent)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 8f);
            timeColor = Color.Lerp(Color.white, new Color(1f, 0.25f, 0.2f), pulse);
        }

        switch (CurrentPhase)
        {
            case Phase.Hiding:
                if (LocalRole == Role.Seeker)
                {
                    // 잡는 팀은 숨는 시간 동안 맵 밖: 검은 화면과 타이머만 본다.
                    DrawEndOverlayAlpha(1f);
                    DrawCenter(Loc.T("Hiding time ", "숨는 시간 ") + FormatTime(TimeLeft), Loc.T("Please wait", "잠시 기다리세요"), timeColor);
                }
                else
                    DrawCenter(Loc.T("Hiding time ", "숨는 시간 ") + FormatTime(TimeLeft), Loc.T("Find a place to hide", "숨을 곳을 찾으세요"), timeColor);
                break;
            case Phase.Seeking:
                DrawTimer(FormatTime(TimeLeft), timeColor);
                DrawProgress(TimeLeft / Mathf.Max(1f, seekDuration), urgent);
                if (Time.unscaledTime < bannerUntil)
                    DrawCenter(Loc.T("THE HUNT BEGINS", "수색 시작"), Loc.T("Time left: ", "남은 시간 ") + Mathf.RoundToInt(seekDuration / 60f) + Loc.T(" min", "분"), Color.white);
                break;
            case Phase.Ended:
                DrawEndOverlay();
                DrawCenter(EndTitle(), Loc.T("Press R to restart", "R 키를 눌러 다시 시작"), Color.white);
                break;
        }

    }

    string EndTitle()
    {
        switch (Result)
        {
            case Outcome.SeekersWin: return Loc.T("SEEKERS WIN", "잡는 팀 승리");
            case Outcome.HidersEscaped: return Loc.T("ESCAPED - HIDERS WIN", "탈출 성공 - 숨는 팀 승리");
            default: return Loc.T("TIME UP - HIDERS WIN", "시간 종료 - 숨는 팀 승리");
        }
    }

    // 해상도 배율: 높이 1080 기준. 위치와 크기를 모두 이 값으로 곱한다.
    static float Sc { get { return Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.5f); } }

    void EnsureStyles()
    {
        if (timerStyle == null)
        {
            timerStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            titleStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            subStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        }
        // 글자 크기도 해상도에 맞춰 매번 갱신 (창 크기를 바꿔도 따라간다)
        timerStyle.fontSize = Mathf.RoundToInt(34f * Sc);
        titleStyle.fontSize = Mathf.RoundToInt(40f * Sc);
        subStyle.fontSize = Mathf.RoundToInt(23f * Sc);
    }

    static string FormatTime(float seconds)
    {
        int s = Mathf.Max(0, Mathf.CeilToInt(seconds));
        return (s / 60) + ":" + (s % 60).ToString("00");
    }

    // 수색 중 화면 위쪽 중앙의 남은 시간
    static void DrawTimer(string text, Color color)
    {
        UiTheme.Apply(timerStyle);
        float s = Sc;
        float tw = timerStyle.CalcSize(new GUIContent(text)).x + 56f * s;
        UiTheme.Frame(new Rect((Screen.width - tw) * 0.5f, 8f * s, tw, 48f * s), 0.62f, 1f, 7f * s); // 숫자 뒤 틀(모서리 장식)
        DrawShadowed(new Rect(0f, 12f * s, Screen.width, 40f * s), text, timerStyle, color);
    }

    // 타이머 아래 가느다란 남은 시간 막대
    static void DrawProgress(float fraction, bool urgent)
    {
        float s = Sc;
        float w = 260f * s;
        float x = (Screen.width - w) * 0.5f;
        float y = 56f * s;
        UiTheme.SegBar(new Rect(x, y + 8f * s, w, 4f * s), fraction, urgent ? new Color(0.9f, 0.2f, 0.15f) : new Color(0.85f, 0.85f, 0.8f), 12);
    }

    // 화면 위쪽 1/4 지점의 큰 안내 (제목 + 부제). 정중앙 크로스헤어와 겹치지 않게 위로 올렸다.
    static void DrawCenter(string title, string subtitle, Color titleColor)
    {
        float s = Sc;
        // 띠는 항상 화면 가운데 기준 좌우 대칭. 미니맵 왼쪽(여백 14*배율)에서 끝나도록 폭만 줄인다.
        // 큰 지도(M)가 가운데를 덮으면 겹칠 수밖에 없어서 그동안은 띠를 그리지 않는다.
        float cx = Screen.width * 0.5f;
        float half = Mathf.Min(cx, Minimap.OccupiedLeft - 14f * s - cx);
        if (half < 120f * s) return;
        float bx = cx - half, bw = half * 2f;
        UiTheme.Banner(new Rect(bx, Screen.height * 0.25f - 72f * s, bw, 104f * s));
        DrawShadowed(new Rect(bx, Screen.height * 0.25f - 60f * s, bw, 50f * s), title, titleStyle, titleColor);
        DrawShadowed(new Rect(bx, Screen.height * 0.25f - 10f * s, bw, 30f * s), subtitle, subStyle, Color.white);
    }

    // 종료 후 화면을 어둡게
    static void DrawEndOverlay()
    {
        DrawEndOverlayAlpha(0.55f);
    }

    static void DrawEndOverlayAlpha(float alpha)
    {
        Color prev = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, alpha);
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = prev;
    }

    // 진한 외곽선 + 불투명 글씨 (HudText)로 어두운 배경에서도 읽히게 한다.
    static void DrawShadowed(Rect rect, string text, GUIStyle style, Color color)
    {
        HudText.Label(rect, text, style, color);
    }
}
