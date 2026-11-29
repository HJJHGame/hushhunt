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
        status = "호스트로 열림 (포트 " + DefaultPort + ")";
    }

    void Join()
    {
        var nm = EnsureManager();
        nm.networkAddress = string.IsNullOrWhiteSpace(address) ? "localhost" : address.Trim();
        nm.StartClient();
        status = nm.networkAddress + " 에 접속 중...";
    }

    void Stop()
    {
        var nm = NetworkManager.singleton;
        if (nm == null) return;
        if (NetworkServer.active && NetworkClient.isConnected) nm.StopHost();
        else if (NetworkClient.active) nm.StopClient();
        else if (NetworkServer.active) nm.StopServer();
        status = "연결 끊음";
    }

    void OnGUI()
    {
        GUI.depth = -20; // Layout 이벤트에서도 지정해야 정렬에 반영된다
        if (!MainMenu.IsMenuOpen) return;

        float scale = Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.5f);
        if (label == null)
        {
            label = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
            field = new GUIStyle(GUI.skin.textField) { alignment = TextAnchor.MiddleCenter };
            button = new GUIStyle(GUI.skin.button);
        }
        int fs = Mathf.RoundToInt(18f * scale);
        label.fontSize = field.fontSize = button.fontSize = fs;
        UiTheme.Apply(label); UiTheme.Apply(field); UiTheme.Apply(button);

        float w = 460f * scale, h = 150f * scale;
        var r = new Rect((Screen.width - w) * 0.5f, Screen.height - h - 24f * scale, w, h);
        if (Event.current.type == EventType.Repaint) UiTheme.Frame(r, 0.85f);

        float pad = 12f * scale, row = 34f * scale, y = r.y + pad;
        GUI.Label(new Rect(r.x, y, r.width, row), "멀티플레이 (실험)", label);
        y += row + 4f * scale;

        if (!Connected)
        {
            address = GUI.TextField(new Rect(r.x + pad, y, r.width - pad * 2f, row), address, field);
            y += row + 6f * scale;
            float bw = (r.width - pad * 3f) * 0.5f;
            if (GUI.Button(new Rect(r.x + pad, y, bw, row), "호스트", button)) Host();
            if (GUI.Button(new Rect(r.x + pad * 2f + bw, y, bw, row), "참가", button)) Join();
        }
        else
        {
            string now = NetworkServer.active ? "호스트 (접속 " + NetworkServer.connections.Count + "명)"
                : NetworkClient.isConnected ? "접속됨" : "접속 중...";
            GUI.Label(new Rect(r.x, y, r.width, row), now, label);
            y += row + 6f * scale;
            if (GUI.Button(new Rect(r.x + pad, y, r.width - pad * 2f, row), "연결 끊기", button)) Stop();
        }

        if (!string.IsNullOrEmpty(status) && !Connected)
            GUI.Label(new Rect(r.x, r.yMax - row * 0.9f, r.width, row * 0.9f), status, label);
    }
#endif
}
