using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// 게임 메인 화면: 타이틀(모드 선택, 설정)과 일시정지 메뉴.
// uGUI를 전부 코드로 만든다. 씬 수정 없이 시작할 때 적용된다.
// 게임 시작 시 타이틀이 열리고 커서가 풀린다. Esc로 일시정지를 연다.
// 온라인 모드는 멀티플레이어 작업 전까지 비활성으로 표시한다.
public class MainMenu : MonoBehaviour
{
    // 씬에 하나만 있는 메뉴. static 상태 대신 인스턴스를 참조한다 (issue #28).
    public static MainMenu Instance { get; private set; }
    public bool IsOpen { get; private set; }

    // 다른 시스템이 "메뉴가 입력/화면을 점유 중인가"를 묻는 단일 창구.
    // 예전에는 각 클래스가 FindFirstObjectByType으로 따로 찾아 캐시했다.
    public static bool IsMenuOpen { get { return Instance != null && Instance.IsOpen; } }

    enum Mode { Hidden, Title, Pause, Settings }

    Mode mode = Mode.Hidden;
    Mode settingsReturn = Mode.Title;

    Font font;
    Canvas canvas;
    GameManager gm;
    FirstPersonController fpc;
    RectTransform titlePanel, pausePanel, settingsPanel;
    RectTransform titleButtons; // 첫 화면의 큰 버튼 4개 (방 화면에서는 숨긴다)
    Text sensValue, volValue;
    Text fpsLabel;

    static readonly Color BgTitle = new Color(0.015f, 0.02f, 0.035f, 1f);
    static readonly Color BgPause = new Color(0f, 0f, 0f, 0.55f);
    static readonly Color PanelBox = new Color(0.03f, 0.03f, 0.04f, 0.95f);
    static readonly Color ButtonNormal = new Color(0.07f, 0.07f, 0.08f, 0.94f);
    static readonly Color ButtonHover = new Color(0.30f, 0.07f, 0.06f, 1f);
    static readonly Color ButtonPressed = new Color(0.48f, 0.10f, 0.08f, 1f);
    static readonly Color ButtonDisabled = new Color(0.10f, 0.11f, 0.13f, 0.7f);
    static readonly Color TextMain = new Color(0.92f, 0.95f, 1f);
    static readonly Color TextSub = new Color(0.85f, 0.88f, 0.92f); // 어두운 화면+압축에서도 읽히게 밝게

    void Awake()
    {
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        GameSettings.Save();
    }

    void OnApplicationQuit()
    {
        GameSettings.Save();
    }

    void Start()
    {
        gm = FindFirstObjectByType<GameManager>();
        fpc = FindFirstObjectByType<FirstPersonController>();
        font = UiTheme.Font; // 깔린 깔끔한 글꼴이 있으면 사용, 없으면 유니티 기본 글꼴
        if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        Build();
        GameSettings.Apply();
        OpenTitle();
    }

    // 메뉴의 모든 uGUI 글씨에 지금 언어의 글꼴을 강제로 입힌다 (영어=픽셀 글꼴, 한국어=OS 한글). 만들 때 글꼴이 아직 없었던 글씨도 여기서 바로잡힌다.
    Font appliedFont;
    float appliedScale = -1f;
    string appliedLang = "";

    // 픽셀 글꼴은 화면에 그려지는 크기가 9의 배수(9/18/27/36...)일 때만 또렷한 픽셀로 보인다.
    // 다른 크기로 그리면 부드럽게 뭉개져서 '그냥 보통 글꼴'처럼 보인다. (캔버스 배율까지 계산해서 맞춘다)
    void SnapPixelSizes()
    {
        if (canvas == null) return;
        float sf = Mathf.Max(0.05f, canvas.scaleFactor);
        bool snap = !Loc.IsKorean && UiTheme.Font != null && UiTheme.Font.name.ToLowerInvariant().Contains("pixel");
        foreach (var t in canvas.GetComponentsInChildren<Text>(true))
        {
            var ps = t.GetComponent<PixelSize>();
            if (ps == null) continue;
            if (!snap) { t.fontSize = ps.baseSize; t.fontStyle = ps.style; continue; }
            t.fontStyle = FontStyle.Normal; // 픽셀 글꼴은 가짜 굵게를 쓰면 뭉개진다
            float px = ps.baseSize * sf;
            float snapped = Mathf.Max(9f, Mathf.Floor(px / 9f + 0.25f) * 9f);
            t.fontSize = Mathf.Max(1, Mathf.RoundToInt(snapped / sf));
            // 칸 폭을 넘으면 9px씩 줄여 맞춘다 (버튼 글씨가 두 줄로 꺾여 잘리는 것 방지)
            if (ps.maxWidth > 0f)
            {
                float curPx = snapped;
                while (curPx > 9f && t.preferredWidth > ps.maxWidth)
                {
                    curPx -= 9f;
                    t.fontSize = Mathf.Max(1, Mathf.RoundToInt(curPx / sf));
                }
            }
        }
        appliedScale = canvas.scaleFactor;
        appliedLang = Loc.IsKorean ? "ko" : "en";
    }

    void ApplyMenuFont()
    {
        var f = UiTheme.Font;
        if (f == null || canvas == null) return;
        font = f;
        foreach (var t in canvas.GetComponentsInChildren<Text>(true)) if (t.font != f) t.font = f;
        if (appliedFont != f)
        {
            // 진단: 어떤 클래스가 만든 Text가 몇 개이고 실제로 어떤 글꼴인지 (제목 글씨 하나는 따로)
            var all = canvas.GetComponentsInChildren<Text>(true);
            var counts = new Dictionary<string, int>();
            foreach (var t in all) { string n = t.font != null ? t.font.name : "(없음)"; int c; counts.TryGetValue(n, out c); counts[n] = c + 1; }
            string sum = "";
            foreach (var kv in counts) sum += kv.Key + " x" + kv.Value + "  ";
            string first = all.Length > 0 ? all[0].text + " / 글꼴=" + (all[0].font != null ? all[0].font.name : "없음") + " / 동적=" + (all[0].font != null && all[0].font.dynamic) + " / 크기=" + all[0].fontSize : "없음";
            Debug.Log("[UiTheme] 메뉴 글씨 글꼴 적용(만든 클래스=MainMenu): 요청=" + f.name + " 동적=" + f.dynamic + " 언어=" + Loc.Current + " | Text " + all.Length + "개: " + sum + "| 첫 글씨: " + first);
        }
        appliedFont = f;
        SnapPixelSizes();
    }

    void Update()
    {
        if (canvas != null && UiTheme.Font != appliedFont) ApplyMenuFont();
        else if (canvas != null && (Mathf.Abs(canvas.scaleFactor - appliedScale) > 0.001f || appliedLang != (Loc.IsKorean ? "ko" : "en"))) SnapPixelSizes();
        if (titleButtons != null) titleButtons.gameObject.SetActive(!InRoomScreen);
        // 판이 시작되기 전(타이틀/설정/멀티플레이어 화면)에는 게임 소리를 모두 멈춘다. 판이 시작되면 다시 난다.
        bool beforeGame = gm != null && gm.CurrentPhase == GameManager.Phase.Waiting && IsOpen && CurrentModeIsTitle();
        if (AudioListener.pause != beforeGame) AudioListener.pause = beforeGame;
        // 술래가 숨는 시간 검은 화면 동안은 일시정지/설정 배경을 완전히 검게 해서 뒤의 맵이 비치지 않게 한다.
        float bgA = GameManager.SeekerBlackout ? 1f : BgPause.a;
        if (pausePanel != null) { var im = pausePanel.GetComponent<Image>(); if (im != null && im.color.a != bgA) im.color = new Color(0f, 0f, 0f, bgA); }
        if (settingsPanel != null) { var im2 = settingsPanel.GetComponent<Image>(); if (im2 != null && im2.color.a != bgA) im2.color = new Color(0f, 0f, 0f, bgA); }
        if (!Input.GetKeyDown(KeyCode.Escape)) return;
        switch (mode)
        {
            case Mode.Hidden:
                // 종료 화면에서는 Esc를 열지 않는다 (R 재시작 안내와 겹치지 않게)
                if (gm == null || gm.CurrentPhase != GameManager.Phase.Ended) OpenPause();
                break;
            case Mode.Title:
                // 멀티플레이어 화면에서 Esc = 뒤로 (방에 들어가 있으면 [방 나가기]로만 나간다)
                if (InRoomScreen && !NetAvatars.NetOn) InRoomScreen = false;
                break;
            case Mode.Pause:
                Resume();
                break;
            case Mode.Settings:
                CloseSettings();
                break;
        }
    }

    // ---- 화면 전환 ----

    void OpenTitle()
    {
        ShowOnly(titlePanel);
        SetOpen(true, Mode.Title);
    }

    void OpenPause()
    {
        ShowOnly(pausePanel);
        SetOpen(true, Mode.Pause);
    }

    void OpenSettings(Mode returnTo)
    {
        settingsReturn = returnTo;
        // 타이틀에서 연 설정은 배경이 타이틀과 같아야 한다 (게임 화면이 비치지 않게). 일시정지에서 연 설정은 반투명 그대로.
        var si = settingsPanel != null ? settingsPanel.GetComponent<Image>() : null;
        if (si != null) si.color = returnTo == Mode.Title ? BgTitle : BgPause;
        RefreshSettings();
        ShowOnly(settingsPanel);
        mode = Mode.Settings; // IsOpen은 그대로
    }

    void CloseSettings()
    {
        // 슬라이더를 조작하는 동안은 메모리 값만 바뀐다. 화면을 나갈 때 한 번에 저장한다.
        GameSettings.Save();
        if (settingsReturn == Mode.Pause) OpenPause();
        else OpenTitle();
    }

    void Resume()
    {
        ShowOnly(null);
        SetOpen(false, Mode.Hidden);
    }

    // 멀티플레이: true를 돌려주면 이 PC에서는 직접 시작할 수 없다 (참가자는 방장이 시작하길 기다린다). NetAvatars가 채운다.
    public static System.Func<bool> BlockLocalStart;

    // 단독(혼자) 플레이 허용 여부. 봇 5마리 단독 모드를 열어서 true (2026-11-30).
    public static bool SinglePlayerEnabled = true;

    // 멀티플레이어 화면(방 이름/방 만들기/방 목록)을 보여 주는 중인가. 방에 들어가 있는 동안에도 true (NetLobby가 관리).
    public static bool InRoomScreen = false;

    // 방 화면의 [게임 시작] 버튼이 부른다 (방장만 실제로 시작된다).
    public void StartFromRoom() { StartPractice(); }

    void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // 멀티플레이: 방장이 판을 시작해서 타이틀을 닫는다 (판 시작 자체는 GameManager.SyncFromHost가 한다).
    public bool CurrentModeIsTitle() { return mode == Mode.Title || (mode == Mode.Settings && settingsReturn == Mode.Title); }

    public void CloseForNetworkStart()
    {
        ShowOnly(null);
        SetOpen(false, Mode.Hidden);
    }

    void StartPractice()
    {
        // 단독 플레이가 꺼져 있으면 방장(방을 만든 사람)만 시작할 수 있다. 참가자는 기다린다.
        if (BlockLocalStart != null ? BlockLocalStart() : !SinglePlayerEnabled) return;
        // 싱글 시작: 네트워크가 꺼져 있으면 "혼자 방장"(오프라인 호스트)을 켠다. 판 판정이 멀티와 같은 방장 판정 코드로 돌아간다.
        if (!NetAvatars.NetOn) NetAvatars.StartOfflineHost();
        ShowOnly(null);
        SetOpen(false, Mode.Hidden);
        if (gm != null) gm.BeginRound();
    }

    void BackToTitle()
    {
        // 씬을 다시 불러오면 타이틀이 기본 상태로 열린다.
        SceneReloader.ReloadActive();
    }

    void ShowOnly(RectTransform panel)
    {
        if (titlePanel != null) titlePanel.gameObject.SetActive(panel == titlePanel);
        if (pausePanel != null) pausePanel.gameObject.SetActive(panel == pausePanel);
        if (settingsPanel != null) settingsPanel.gameObject.SetActive(panel == settingsPanel);
    }

    void SetOpen(bool open, Mode m)
    {
        mode = m;
        IsOpen = open;
        Cursor.lockState = open ? CursorLockMode.None : CursorLockMode.Locked;
        Cursor.visible = open;
        if (fpc != null)
        {
            // 메뉴를 닫아도 죽었거나 탈출한 몸은 다시 움직이지 않는다 (Health.Die/탈출이 꺼 둔 조작을 되살리지 않는다).
            var hh = fpc.GetComponent<Health>();
            var gg = fpc.GetComponent<GunHolder>();
            bool locked = (hh != null && hh.IsDead) || (gg != null && gg.Escaped);
            fpc.enabled = !open && !locked;
        }
        if (gm != null) gm.paused = open && !NetAvatars.RealMulti; // 진짜 멀티에서는 메뉴가 판을 멈추지 않는다 (혼자 방장 싱글은 예전처럼 멈춘다)
    }

    // ---- UI 만들기 ----

    void Build()
    {
        if (FindFirstObjectByType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        var cgo = new GameObject("Menu Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas = cgo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = cgo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        BuildTitle();
        BuildPause();
        BuildSettings();
        ApplyMenuFont();
    }

    void BuildTitle()
    {
        titlePanel = FullScreenPanel("Title Panel", BgTitle);
        AddVignette(titlePanel, new Color(0.45f, 0.02f, 0.02f, 0.75f));

        var title = MakeText(titlePanel, "HUSH HUNT", 120, TextAnchor.MiddleCenter, TextMain, FontStyle.Bold);
        Place(title.rectTransform, 0f, 300f, 1200f, 160f);
        var sub = MakeText(titlePanel, Loc.T("Hide. Or hunt.", "숨거나, 사냥하거나."), 30, TextAnchor.MiddleCenter, TextSub);
        Place(sub.rectTransform, 0f, 190f, 800f, 50f);
        var line = new GameObject("Title Line", typeof(RectTransform), typeof(Image));
        line.transform.SetParent(titlePanel, false);
        line.GetComponent<Image>().color = new Color(0.7f, 0.1f, 0.08f, 0.85f);
        line.GetComponent<Image>().raycastTarget = false;
        Place((RectTransform)line.transform, 0f, 224f, 420f, 2f);

        // 첫 화면 버튼 4개. 싱글플레이어는 SinglePlayerEnabled가 true가 되면 켜진다 (지금은 준비 중이라 회색).
        var bgo = new GameObject("Title Buttons", typeof(RectTransform));
        titleButtons = (RectTransform)bgo.transform;
        titleButtons.SetParent(titlePanel, false);
        titleButtons.anchorMin = Vector2.zero; titleButtons.anchorMax = Vector2.one;
        titleButtons.offsetMin = Vector2.zero; titleButtons.offsetMax = Vector2.zero;
        MakeButton(titleButtons, SinglePlayerEnabled ? Loc.T("Singleplayer", "싱글플레이어") : Loc.T("Singleplayer (coming soon)", "싱글플레이어 (준비 중)"), 60f, SinglePlayerEnabled, StartPractice);
        MakeButton(titleButtons, Loc.T("Multiplayer", "멀티플레이어"), -40f, true, () => { InRoomScreen = true; });
        MakeButton(titleButtons, Loc.T("Settings", "설정"), -140f, true, () => OpenSettings(Mode.Title));
        MakeButton(titleButtons, Loc.T("Quit", "게임 종료"), -240f, true, QuitGame);

        var ver = MakeText(titlePanel, Loc.T("Unity 6 · Prototype", "Unity 6 · 프로토타입"), 22, TextAnchor.MiddleCenter, TextSub);
        Place(ver.rectTransform, 0f, -480f, 600f, 30f);
    }

    void BuildPause()
    {
        pausePanel = FullScreenPanel("Pause Panel", BgPause);
        AddVignette(pausePanel, new Color(0.45f, 0.02f, 0.02f, 0.5f));

        var box = MakeBox(pausePanel, 0f, 0f, 600f, 560f);
        var title = MakeText(box, Loc.T("Paused", "일시정지"), 44, TextAnchor.MiddleCenter, TextMain, FontStyle.Bold);
        Place(title.rectTransform, 0f, 200f, 560f, 70f);
        MakeButton(box, Loc.T("Resume", "계속하기"), 80f, true, Resume);
        MakeButton(box, Loc.T("Settings", "설정"), 0f, true, () => OpenSettings(Mode.Pause));
        MakeButton(box, Loc.T("Back to Title", "타이틀로"), -80f, true, BackToTitle);
        var hint = MakeText(box, Loc.T("Press Esc to close", "Esc로 닫기"), 22, TextAnchor.MiddleCenter, TextSub);
        Place(hint.rectTransform, 0f, -220f, 560f, 34f);
    }

    void BuildSettings()
    {
        settingsPanel = FullScreenPanel("Settings Panel", BgPause);

        var box = MakeBox(settingsPanel, 0f, 0f, 640f, 720f);
        var title = MakeText(box, Loc.T("Settings", "설정"), 44, TextAnchor.MiddleCenter, TextMain, FontStyle.Bold);
        Place(title.rectTransform, 0f, 300f, 480f, 70f);

        sensValue = MakeSlider(box, Loc.T("Mouse Sensitivity", "마우스 감도"), 190f, GameSettings.SensitivityMin, GameSettings.SensitivityMax, GameSettings.Sensitivity,
            v => GameSettings.SetSensitivity(v), v => v.ToString("0.0"));
        volValue = MakeSlider(box, Loc.T("Volume", "볼륨"), 70f, 0f, 1f, GameSettings.Volume,
            v => GameSettings.SetVolume(v), v => Mathf.RoundToInt(v * 100f) + "%");

        var fpsButton = MakeButton(box, "", -60f, true, () =>
        {
            GameSettings.SetMaxFps(GameSettings.MaxFps == 0 ? 60 : 0);
            RefreshSettings();
        });
        fpsLabel = fpsButton.GetComponentInChildren<Text>();

        // 언어 바꾸기: 누르면 영어 <-> 한국어, 메뉴를 새 언어로 다시 만든다.
        MakeButton(box, Loc.T("Language: English", "언어: 한국어"), -160f, true, () => { Loc.Toggle(); RebuildMenus(); });

        MakeButton(box, Loc.T("Back", "뒤로"), -260f, true, CloseSettings);
    }

    // 언어가 바뀌면 메뉴 글씨를 모두 새로 만든다. 지금 열린 화면(설정)은 그대로 유지한다.
    void RebuildMenus()
    {
        if (canvas != null) { canvas.gameObject.SetActive(false); Destroy(canvas.gameObject); }
        var nf = UiTheme.Font; // 언어에 맞는 글꼴로 바꾼다
        if (nf != null) font = nf;
        Build();
        RefreshSettings();
        ShowOnly(mode == Mode.Settings ? settingsPanel : titlePanel);
        var si = settingsPanel != null ? settingsPanel.GetComponent<Image>() : null;
        if (si != null) si.color = settingsReturn == Mode.Title ? BgTitle : BgPause;
    }

    void RefreshSettings()
    {
        if (sensValue != null) sensValue.text = GameSettings.Sensitivity.ToString("0.0");
        if (volValue != null) volValue.text = Mathf.RoundToInt(GameSettings.Volume * 100f) + "%";
        if (fpsLabel != null) fpsLabel.text = Loc.T("Max FPS: ", "최대 FPS: ") + (GameSettings.MaxFps == 0 ? Loc.T("Unlimited", "무제한") : "60");
    }

    // ---- 조각 helpers ----

    RectTransform FullScreenPanel(string name, Color bg)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(canvas.transform, false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        go.GetComponent<Image>().color = bg;
        return rt;
    }

    RectTransform MakeBox(Transform parent, float x, float y, float w, float h)
    {
        var go = new GameObject("Box", typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        go.GetComponent<Image>().color = PanelBox;
        AddOutline(go, 0.4f);
        Place(rt, x, y, w, h);
        return rt;
    }

    // 가는 흰 테두리 (uGUI Outline)
    static void AddOutline(GameObject go, float alpha)
    {
        var o = go.AddComponent<Outline>();
        o.effectColor = new Color(0.92f, 0.92f, 0.9f, alpha);
        o.effectDistance = new Vector2(1f, -1f);
    }

    // 화면 가장자리를 물들이는 비네트 (UiTheme이 런타임에 만든 텍스처, 파일 없음)
    static void AddVignette(RectTransform panel, Color color)
    {
        var go = new GameObject("Vignette", typeof(RectTransform), typeof(RawImage));
        var rt = (RectTransform)go.transform;
        rt.SetParent(panel, false);
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        var ri = go.GetComponent<RawImage>();
        ri.texture = UiTheme.Vignette;
        ri.color = color;
        ri.raycastTarget = false;
    }

    static void Place(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(w, h);
    }

    Text MakeText(Transform parent, string content, int size, TextAnchor anchor, Color color, FontStyle style = FontStyle.Normal)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        var t = go.GetComponent<Text>();
        t.font = font;
        t.text = content;
        t.fontSize = size;
        { var ps0 = go.AddComponent<PixelSize>(); ps0.baseSize = size; ps0.style = style; } // 원래 크기를 기억해 두고 픽셀 글꼴일 때 9의 배수로 맞춘다
        t.alignment = anchor;
        t.color = color;
        t.fontStyle = style;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        var sh = go.AddComponent<Shadow>(); // 글씨 그림자
        sh.effectColor = new Color(0f, 0f, 0f, 0.75f);
        sh.effectDistance = new Vector2(2f, -2f);
        rt.sizeDelta = new Vector2(600f, size * 1.6f);
        return t;
    }

    // 글씨가 칸보다 길면 자동으로 작게 (최소 10). 줄바꿈은 끄고 한 줄로 맞춘다.
    static void FitText(Text t, int maxSize)
    {
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        t.resizeTextForBestFit = Loc.IsKorean; // 영어 픽셀 글꼴은 크기를 9의 배수로 고정해야 또렷해서 자동 축소를 끈다
        t.resizeTextMinSize = 10;
        t.resizeTextMaxSize = maxSize;
    }

    GameObject MakeButton(Transform parent, string label, float y, bool interactable, UnityAction onClick)
    {
        var go = new GameObject("Button " + label, typeof(RectTransform), typeof(Image), typeof(Button));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        Place(rt, 0f, y, 460f, 66f);

        var img = go.GetComponent<Image>();
        img.color = Color.white; // 실제 색은 Button의 ColorTint가 관리한다
        AddOutline(go, interactable ? 0.45f : 0.15f); // 가는 흰 테두리

        var b = go.GetComponent<Button>();
        b.targetGraphic = img;
        var colors = b.colors;
        colors.normalColor = ButtonNormal;
        colors.highlightedColor = ButtonHover;
        colors.pressedColor = ButtonPressed;
        colors.selectedColor = ButtonNormal;
        colors.disabledColor = ButtonDisabled;
        colors.fadeDuration = 0.08f;
        b.colors = colors;
        b.interactable = interactable;
        if (onClick != null) b.onClick.AddListener(onClick);

        var text = MakeText(go.transform, label, 24, TextAnchor.MiddleCenter,
            interactable ? TextMain : TextSub);
        var trt = text.rectTransform;
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(10f, 4f);
        trt.offsetMax = new Vector2(-10f, -4f);
        FitText(text, 24); // 넓은 글꼴(영어 픽셀)에서도 버튼 밖으로 안 나가게 줄여 맞춘다
        text.GetComponent<PixelSize>().maxWidth = 460f - 20f; // 영어 픽셀 글꼴: 이 폭을 넘으면 9px씩 줄인다
        return go;
    }

    // 슬라이더 하나: 이름 + 현재값 + 본체. 현재값 Text를 돌려준다.
    Text MakeSlider(Transform parent, string label, float y, float min, float max, float value,
        UnityAction<float> onChange, System.Func<float, string> format)
    {
        var labelText = MakeText(parent, label, 22, TextAnchor.MiddleLeft, TextSub);
        Place(labelText.rectTransform, -80f, y + 38f, 300f, 34f);
        FitText(labelText, 22);
        labelText.GetComponent<PixelSize>().maxWidth = 300f;
        var valueText = MakeText(parent, format(value), 22, TextAnchor.MiddleRight, TextMain);
        Place(valueText.rectTransform, 140f, y + 38f, 140f, 34f);

        var root = new GameObject("Slider " + label, typeof(RectTransform));
        var rt = (RectTransform)root.transform;
        rt.SetParent(parent, false);
        Place(rt, 0f, y, 460f, 24f);

        var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
        var bgRt = (RectTransform)bg.transform;
        bgRt.SetParent(rt, false);
        bgRt.anchorMin = new Vector2(0f, 0.25f);
        bgRt.anchorMax = new Vector2(1f, 0.75f);
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;
        bg.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.55f);

        var fillArea = new GameObject("Fill Area", typeof(RectTransform));
        var fillAreaRt = (RectTransform)fillArea.transform;
        fillAreaRt.SetParent(rt, false);
        fillAreaRt.anchorMin = new Vector2(0f, 0.25f);
        fillAreaRt.anchorMax = new Vector2(1f, 0.75f);
        fillAreaRt.offsetMin = Vector2.zero;
        fillAreaRt.offsetMax = Vector2.zero;

        var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        var fillRt = (RectTransform)fill.transform;
        fillRt.SetParent(fillAreaRt, false);
        fillRt.anchorMin = Vector2.zero;
        fillRt.anchorMax = Vector2.one;
        fillRt.offsetMin = Vector2.zero;
        fillRt.offsetMax = Vector2.zero;
        fill.GetComponent<Image>().color = new Color(0.45f, 0.66f, 0.6f);

        var handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
        var handleAreaRt = (RectTransform)handleArea.transform;
        handleAreaRt.SetParent(rt, false);
        handleAreaRt.anchorMin = Vector2.zero;
        handleAreaRt.anchorMax = Vector2.one;
        handleAreaRt.offsetMin = new Vector2(10f, 0f);
        handleAreaRt.offsetMax = new Vector2(-10f, 0f);

        var handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
        var handleRt = (RectTransform)handle.transform;
        handleRt.SetParent(handleAreaRt, false);
        handleRt.sizeDelta = new Vector2(20f, 0f);
        handle.GetComponent<Image>().color = Color.white;

        var s = root.AddComponent<Slider>();
        s.fillRect = fillRt;
        s.handleRect = handleRt;
        s.targetGraphic = handle.GetComponent<Image>();
        s.direction = Slider.Direction.LeftToRight;
        s.minValue = min;
        s.maxValue = max;
        s.wholeNumbers = false;
        s.SetValueWithoutNotify(value);
        s.onValueChanged.AddListener(v =>
        {
            onChange(v);
            valueText.text = format(v);
        });
        return valueText;
    }
}

// 메뉴 Text의 원래 글씨 크기 (픽셀 글꼴 크기 맞춤용)
public class PixelSize : MonoBehaviour
{
    public int baseSize;
    public FontStyle style;
    public float maxWidth; // 0이면 폭 맞춤 없음. 영어 픽셀 글꼴에서 이 폭(캔버스 단위)을 넘으면 9px씩 줄인다
}
