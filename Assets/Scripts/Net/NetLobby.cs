using UnityEngine;
#if MIRROR
using Mirror;
using kcp2k; // KcpTransport는 kcp2k 네임스페이스에 있다 (Mirror 96.6.4 소스 확인)
#endif

// 멀티플레이 2단계 첫 조각: 최소 접속 골격 (호스트 = 서버, 로컬/직접 주소 접속만. 스팀은 3단계).
// - Mirror 패키지(Packages/manifest.json)가 설치돼 MIRROR 심볼이 생기면 켜진다. 없으면 이 파일은 아무 일도 안 한다.
// - 메뉴(타이틀/일시정지)가 열려 있을 때만 화면 아래에 작은 패널이 보인다. 네트워크를 켜지 않으면 지금처럼 단독 플레이.
// - 아직 플레이어 동기화는 없다(접속만). 플레이어 생성/동기화는 다음 조각.
public class NetLobby : MonoBehaviour
{
#if MIRROR
    const ushort DefaultPort = 7777;

    static NetLobby instance;
    string address = "localhost";
    string status = "";
    string myIp = "";
    bool joining;
    GameManager gm;
    GUIStyle label, field, button;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        var go = new GameObject("NetLobby");
        instance = go.AddComponent<NetLobby>();
        DontDestroyOnLoad(go);
    }

    // 처음 호스트/참가를 누를 때만 NetworkManager를 만든다. (안 누르면 네트워크 객체가 전혀 없다)
    static NetworkManager EnsureManager()
    {
        if (NetworkManager.singleton != null) return NetworkManager.singleton;
        var go = new GameObject("NetworkManager");
        var transport = go.AddComponent<KcpTransport>();
        var nm = go.AddComponent<NetworkManager>();
        nm.transport = transport;
        Transport.active = transport;
        nm.autoCreatePlayer = false; // 플레이어 프리팹은 아직 없다 (다음 조각)
        nm.networkAddress = "localhost";
        return nm;
    }

    static bool Connected { get { return NetworkServer.active || NetworkClient.active; } }

    void Host()
    {
        var nm = EnsureManager();
        nm.StartHost();
        // 같은 맵을 쓰도록 방장이 시드를 정하고 장면을 다시 불러온다 (참가자는 접속하면 이 시드를 받는다).
        RandomizeLayout.SharedSeed = new System.Random().Next(1, int.MaxValue);
        SceneReloader.ReloadActive();
        myIp = LocalIp();
        status = "방을 열었다. 친구에게 이 주소를 알려 준다 (포트 " + DefaultPort + ")";
    }

    void Join()
    {
        var nm = EnsureManager();
        nm.networkAddress = string.IsNullOrWhiteSpace(address) ? "localhost" : address.Trim();
        nm.StartClient();
        joining = true;
        status = nm.networkAddress + " 방에 들어가는 중...";
    }

    void Stop()
    {
        var nm = NetworkManager.singleton;
        if (nm == null) return;
        if (NetworkServer.active && NetworkClient.isConnected) nm.StopHost();
        else if (NetworkClient.active) nm.StopClient();
        else if (NetworkServer.active) nm.StopServer();
        joining = false;
        myIp = "";
        status = "방에서 나왔다";
    }

    // 같은 네트워크(집/PC방) 안에서 친구가 입력할 내 주소. 못 찾으면 빈 문자열.
    static string LocalIp()
    {
        try
        {
            foreach (var a in System.Net.Dns.GetHostEntry(System.Net.Dns.GetHostName()).AddressList)
                if (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(a))
                    return a.ToString();
        }
        catch (System.Exception) { }
        return "";
    }

    void Update()
    {
        // 참가 결과 표시: 들어갔으면 안내를 지우고, 시간이 지나 연결이 꺼졌으면 실패로 알린다.
        if (!joining) return;
        if (NetworkClient.isConnected) { joining = false; status = ""; }
        else if (!NetworkClient.active) { joining = false; status = "방에 못 들어갔다. 주소와 방화벽(UDP 7777)을 확인한다"; }
    }

    void OnGUI()
    {
        GUI.depth = -20; // Layout 이벤트에서도 지정해야 정렬에 반영된다
        if (!MainMenu.IsMenuOpen) return;

        float scale = Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.5f);
        if (label == null)
        {
            label = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            field = new GUIStyle(GUI.skin.textField) { alignment = TextAnchor.MiddleCenter };
            button = new GUIStyle(GUI.skin.button);
        }
        int fs = Mathf.RoundToInt(18f * scale);
        label.fontSize = field.fontSize = button.fontSize = fs;
        UiTheme.Apply(label); UiTheme.Apply(field); UiTheme.Apply(button);

        float w = 520f * scale, h = 235f * scale;
        var r = new Rect((Screen.width - w) * 0.5f, Screen.height - h - 24f * scale, w, h);
        if (Event.current.type == EventType.Repaint) UiTheme.Frame(r, 0.85f);

        float pad = 12f * scale, row = 34f * scale, y = r.y + pad;
        GUI.Label(new Rect(r.x, y, r.width, row), "멀티플레이 (실험)" + (!Connected && !MainMenu.SinglePlayerEnabled ? "  방을 만들어야 시작할 수 있어요" : ""), label);
        y += row + 4f * scale;

        if (!Connected)
        {
            float lw = 130f * scale;
            GUI.Label(new Rect(r.x + pad, y, lw, row), "방 주소", label);
            address = GUI.TextField(new Rect(r.x + pad + lw, y, r.width - pad * 2f - lw, row), address, field);
            y += row + 6f * scale;
            float bw = (r.width - pad * 3f) * 0.5f;
            if (GUI.Button(new Rect(r.x + pad, y, bw, row), "방 만들기", button)) Host();
            if (GUI.Button(new Rect(r.x + pad * 2f + bw, y, bw, row), "방 참가", button)) Join();
        }
        else
        {
            string now = NetworkServer.active
                ? "내 방 (" + NetworkServer.connections.Count + "명)" + (myIp.Length > 0 ? "  주소: " + myIp : "")
                : NetworkClient.isConnected ? "방에 들어옴" : "방에 들어가는 중...";
            if (NetAvatars.ClientMustWait() && NetworkClient.isConnected)
            {
                if (gm == null) gm = FindFirstObjectByType<GameManager>();
                if (gm != null && gm.CurrentPhase == GameManager.Phase.Waiting) now = "방에 들어옴. 방장이 시작하길 기다리는 중...";
            }
            if (NetworkServer.active)
            {
                if (gm == null) gm = FindFirstObjectByType<GameManager>();
                if (gm != null && gm.CurrentPhase == GameManager.Phase.Waiting) now += "  (위의 [게임 시작 (방장)]을 누르세요)";
            }
            GUI.Label(new Rect(r.x, y, r.width, row), now, label);
            y += row + 6f * scale;
            if (GUI.Button(new Rect(r.x + pad, y, r.width - pad * 2f, row), "방 나가기", button)) Stop();
        }

        if (!string.IsNullOrEmpty(status))
            GUI.Label(new Rect(r.x + pad, r.yMax - row * 1.8f, r.width - pad * 2f, row * 1.7f), status, label);
    }
#endif
}
