using UnityEngine;
#if MIRROR
using Mirror;
using kcp2k; // KcpTransport는 kcp2k 네임스페이스에 있다 (Mirror 96.6.4 소스 확인)
using Mirror.Discovery; // 같은 네트워크(LAN)에서 방 찾기 (UDP 방송)
using System.Collections.Generic;
#endif

#if MIRROR
// 방 찾기 응답: 방 이름을 실어 보낸다 (Mirror 기본 ServerResponse에는 이름이 없다). IP는 받은 주소에서 알아낸다.
public struct RoomResponse : NetworkMessage
{
    public long serverId;
    public string name;
}

// Mirror NetworkDiscovery와 같은 방식(UDP 방송)인데 방 이름을 같이 보낸다.
public class RoomDiscovery : NetworkDiscoveryBase<ServerRequest, RoomResponse>
{
    public string roomName = "";
    public System.Action<RoomResponse, System.Net.IPEndPoint> Found;
    public int recvCount;      // 받은 응답 수 (화면 진단용)
    public int sentCount;      // 보낸 탐색 수
    public string lastError = "";
    // 에디터와 빌드가 같은 값을 써야 서로 알아본다. (Mirror는 에디터에서만 무작위 값을 넣어서, 에디터<->빌드가 서로 못 찾을 수 있었다)
    public const long FixedHandshake = 0x4855534848554E54L;

    protected override RoomResponse ProcessRequest(ServerRequest request, System.Net.IPEndPoint endpoint)
    {
        return new RoomResponse { serverId = ServerId, name = roomName };
    }

    protected override ServerRequest GetRequest() { return new ServerRequest(); }

    // 기본 방송(255.255.255.255)은 어댑터가 여러 개면(VPN 등) 한 곳으로만 나가서 방을 못 찾을 수 있다.
    // 그래서 같은 PC(127.0.0.1)와 어댑터별 방송 주소로도 직접 보낸다. 주기적으로 불러 준다.
    // 윈도우에서는 아무도 안 듣는 주소로 UDP를 보내면 'SocketException: An existing connection was forcibly closed' 가 다음 받기에서 터진다.
    // (우리가 127.0.0.1 등으로 직접 보내기 때문) 이 반응을 꺼서 받기 반복이 멈추거나 빨간 오류가 뜨지 않게 한다.
    static void NoConnReset(System.Net.Sockets.UdpClient c)
    {
        try { if (c != null && c.Client != null) c.Client.IOControl(-1744830452, new byte[] { 0, 0, 0, 0 }, null); } // SIO_UDP_CONNRESET
        catch (System.Exception) { }
    }
    public void GuardSockets() { NoConnReset(clientUdpClient); NoConnReset(serverUdpClient); }

    public void ExtraProbe()
    {
        if (clientUdpClient == null) return;
        GuardSockets();
        try
        {
            var targets = new List<System.Net.IPAddress> { System.Net.IPAddress.Loopback };
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                    byte[] ip = ua.Address.GetAddressBytes(), m = ua.IPv4Mask.GetAddressBytes();
                    for (int i = 0; i < 4; i++) ip[i] = (byte)(ip[i] | ~m[i]);
                    targets.Add(new System.Net.IPAddress(ip));
                }
            }
            using (var w = NetworkWriterPool.Get())
            {
                w.WriteLong(secretHandshake);
                w.Write(GetRequest());
                var seg = w.ToArraySegment();
                foreach (var t in targets)
                {
                    try { clientUdpClient.SendAsync(seg.Array, seg.Count, new System.Net.IPEndPoint(t, serverBroadcastListenPort)); sentCount++; }
                    catch (System.Exception e) { lastError = e.Message; }
                }
            }
        }
        catch (System.Exception e) { lastError = e.Message; }
    }

    protected override void ProcessResponse(RoomResponse response, System.Net.IPEndPoint endpoint)
    {
        recvCount++;
        if (Found != null) Found(response, endpoint);
    }
}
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

    // 방 목록: 같은 네트워크(같은 PC 포함)에서 방장이 UDP로 알리는 방을 찾는다. 서버 번호 -> (응답, 마지막으로 본 시각)
    RoomDiscovery disc;
    string roomName = "";
    static string DefaultRoomName { get { return Loc.T("My Room", "내 방"); } }
    struct RoomInfo { public string name, ip; }
    bool scanning, advertising;
    float nextProbe;
    // 같은 PC 대비 안전장치: 방장이 임시 폴더에 방 정보 파일을 쓰고, 같은 PC의 참가자가 그걸 읽는다 (UDP 방송이 막혀도 보인다).
    static string RoomDir { get { return System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hushhunt_rooms"); } }
    float nextFileWrite, nextFileScan;
    string myRoomFile = "";
    int fileRoomCount;
    string fileError = "";
    readonly Dictionary<long, RoomInfo> rooms = new Dictionary<long, RoomInfo>();
    readonly Dictionary<long, float> roomSeen = new Dictionary<long, float>();
    const float RoomTimeout = 8f; // 3초마다 방송하므로 8초 안 보이면 사라진 방으로 본다

    RoomDiscovery Disc()
    {
        if (disc == null)
        {
            disc = gameObject.AddComponent<RoomDiscovery>();
            disc.secretHandshake = RoomDiscovery.FixedHandshake; // 에디터/빌드가 같은 값
            disc.Found = OnRoomFound;
        }
        return disc;
    }

    // 이름에서 서식 태그 문자를 지우고 길이를 줄인다 (목록 글씨에 서식을 쓰기 때문).
    static string CleanName(string n)
    {
        n = (n ?? "").Replace("<", "").Replace(">", "").Trim();
        if (n.Length > 20) n = n.Substring(0, 20);
        return n.Length == 0 ? DefaultRoomName : n;
    }

    void OnRoomFound(RoomResponse r, System.Net.IPEndPoint ep)
    {
        rooms[r.serverId] = new RoomInfo { name = CleanName(r.name), ip = ep != null ? ep.Address.ToString() : "?" };
        roomSeen[r.serverId] = Time.unscaledTime;
    }

    void StopDisc()
    {
        if (disc != null) { try { disc.StopDiscovery(); } catch (System.Exception) { } }
        scanning = advertising = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        var go = new GameObject("NetLobby");
        instance = go.AddComponent<NetLobby>();
        DontDestroyOnLoad(go);
    }

    // 처음 호스트/참가를 누를 때만 NetworkManager를 만든다. (안 누르면 네트워크 객체가 전혀 없다)
    public static NetworkManager EnsureManager() // NetAvatars.StartOfflineHost(싱글 혼자 방장)에서도 쓴다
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

    // 로비 기준 접속 상태. 혼자 방장(싱글 오프라인 호스트)은 "방에 있는 것"으로 치지 않는다:
    // 싱글을 켰다가 멀티 메뉴를 열어도 방 만들기/참가 화면이 그대로 나오게.
    static bool Connected { get { return (NetworkServer.active || NetworkClient.active) && !NetAvatars.OfflineHost; } }

    void Host()
    {
        var nm = EnsureManager();
        StopDisc();
        if (NetAvatars.OfflineHost) { NetAvatars.OfflineHost = false; Stop(); } // 싱글 혼자 방장이 켜져 있으면 끄고 진짜 방을 연다
        nm.StartHost();
        if (!NetworkServer.active)
        {
            status = Loc.T("Could not open the room. Check whether a room is already open (port " + DefaultPort + " in use).", "방을 못 열었다. 이미 열린 방이 있는지(포트 " + DefaultPort + " 사용 중) 확인한다");
            return;
        }
        // 같은 맵을 쓰도록 방장이 시드를 정하고 장면을 다시 불러온다 (참가자는 접속하면 이 시드를 받는다).
        RandomizeLayout.SharedSeed = new System.Random().Next(1, int.MaxValue);
        SceneReloader.ReloadActive();
        // 같은 네트워크의 다른 PC가 이 방을 목록에서 찾을 수 있게 알린다.
        try { var d = Disc(); d.transport = nm.transport; d.roomName = CleanName(roomName); d.AdvertiseServer(); d.GuardSockets(); advertising = true; }
        catch (System.Exception e) { Debug.LogWarning("[HushHunt] 방 알리기 실패 (주소 직접 입력으로는 가능): " + e.Message); }
        myIp = LocalIp();
        status = Loc.T("Room opened. Give friends this address (port " + DefaultPort + ").", "방을 열었다. 친구에게 이 주소를 알려 준다 (포트 " + DefaultPort + ")");
    }

    void Join()
    {
        JoinAddress(string.IsNullOrWhiteSpace(address) ? "localhost" : address.Trim());
    }

    void JoinAddress(string addr)
    {
        StopDisc();
        if (NetAvatars.OfflineHost) { NetAvatars.OfflineHost = false; Stop(); } // 싱글 혼자 방장이 켜져 있으면 끄고 참가한다
        var nm = EnsureManager();
        nm.networkAddress = addr;
        nm.StartClient();
        joining = true;
        status = Loc.T("Joining " + nm.networkAddress + "...", nm.networkAddress + " 방에 들어가는 중...");
    }

    void Stop()
    {
        var nm = NetworkManager.singleton;
        if (nm == null) return;
        if (NetworkServer.active && NetworkClient.isConnected) nm.StopHost();
        else if (NetworkClient.active) nm.StopClient();
        else if (NetworkServer.active) nm.StopServer();
        StopDisc();
        DeleteRoomFile();
        rooms.Clear(); roomSeen.Clear();
        joining = false;
        myIp = "";
        status = Loc.T("Left the room.", "방에서 나왔다");
        MainMenu.InRoomScreen = false;
    }

    // 같은 네트워크(집/PC방) 안에서 친구가 입력할 내 주소. 가상 어댑터(VPN 등)보다 진짜 LAN 주소를 먼저 고른다. 못 찾으면 빈 문자열.
    static string LocalIp()
    {
        string best = "", fallback = "";
        int bestScore = -1;
        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                string desc = (ni.Name + " " + ni.Description).ToLowerInvariant();
                bool virt = desc.Contains("vpn") || desc.Contains("tailscale") || desc.Contains("virtual") || desc.Contains("vmware")
                    || desc.Contains("vethernet") || desc.Contains("hyper-v") || desc.Contains("zerotier") || desc.Contains("hamachi") || desc.Contains("tap");
                bool hasGw = ni.GetIPProperties().GatewayAddresses.Count > 0;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    var a = ua.Address;
                    if (a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || System.Net.IPAddress.IsLoopback(a)) continue;
                    byte[] b = a.GetAddressBytes();
                    if (b[0] == 169 && b[1] == 254) continue;               // 자동 할당 주소
                    bool cgnat = b[0] == 100 && b[1] >= 64 && b[1] <= 127;  // 100.64.0.0/10 = 보통 VPN(Tailscale 등)
                    bool priv = b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
                    int score = (priv ? 4 : 0) + (hasGw ? 2 : 0) + (virt || cgnat ? -5 : 1);
                    if (fallback.Length == 0) fallback = a.ToString();
                    if (score > bestScore) { bestScore = score; best = a.ToString(); }
                }
            }
        }
        catch (System.Exception) { }
        return best.Length > 0 ? best : fallback;
    }

    void WriteRoomFile()
    {
        try
        {
            if (disc == null) return;
            System.IO.Directory.CreateDirectory(RoomDir);
            myRoomFile = System.IO.Path.Combine(RoomDir, "room_" + System.Math.Abs(disc.ServerId) + ".txt");
            System.IO.File.WriteAllText(myRoomFile, disc.ServerId + "\n" + CleanName(roomName) + "\n" + DefaultPort);
        }
        catch (System.Exception e) { fileError = e.Message; }
    }

    void DeleteRoomFile()
    {
        try { if (myRoomFile.Length > 0 && System.IO.File.Exists(myRoomFile)) System.IO.File.Delete(myRoomFile); } catch (System.Exception) { }
        myRoomFile = "";
    }

    void ScanRoomFiles()
    {
        int n = 0;
        try
        {
            if (!System.IO.Directory.Exists(RoomDir)) { fileRoomCount = 0; return; }
            foreach (var f in System.IO.Directory.GetFiles(RoomDir, "room_*.txt"))
            {
                if ((System.DateTime.UtcNow - System.IO.File.GetLastWriteTimeUtc(f)).TotalSeconds > 7.0) continue; // 오래된 파일은 무시
                var parts = System.IO.File.ReadAllText(f).Split('\n');
                long id;
                if (parts.Length < 2 || !long.TryParse(parts[0].Trim(), out id)) continue;
                n++;
                if (!rooms.ContainsKey(id)) rooms[id] = new RoomInfo { name = CleanName(parts[1]), ip = "localhost" };
                roomSeen[id] = Time.unscaledTime;
            }
        }
        catch (System.Exception e) { fileError = e.Message; }
        fileRoomCount = n;
    }

    void OnDestroy() { DeleteRoomFile(); }
    void OnApplicationQuit() { DeleteRoomFile(); }

    void Update()
    {
        // 방장: 2초마다 방 정보 파일을 갱신한다.
        if (NetworkServer.active && advertising && disc != null && disc.ServerId != 0 && Time.unscaledTime >= nextFileWrite) { nextFileWrite = Time.unscaledTime + 2f; WriteRoomFile(); }
        if (!NetworkServer.active && myRoomFile.Length > 0) DeleteRoomFile();
        // 참가 대기 중: 1초마다 같은 PC의 방 파일을 읽는다.
        if (!Connected && scanning && Time.unscaledTime >= nextFileScan) { nextFileScan = Time.unscaledTime + 1f; ScanRoomFiles(); }
        // 방 찾기: 방에 없을 때(메뉴가 열려 있는 동안)만 켠다. 사라진 방은 목록에서 지운다.
        if (Connected) MainMenu.InRoomScreen = true; // 방에 있으면(장면을 다시 불러온 뒤에도) 방 화면을 유지한다
        if (!Connected && scanning && !MainMenu.InRoomScreen) StopDisc();
        if (!Connected && MainMenu.IsMenuOpen && MainMenu.InRoomScreen && !scanning)
        {
            try { Disc().StartDiscovery(); scanning = true; nextProbe = 0f; }
            catch (System.Exception e) { scanning = true; Debug.LogWarning("[HushHunt] 방 찾기 실패 (주소 직접 입력으로는 가능): " + e.Message); }
        }
        if (Connected && scanning) StopDisc();
        if (scanning && disc != null && Time.unscaledTime >= nextProbe) { nextProbe = Time.unscaledTime + 3f; disc.ExtraProbe(); }
        if (roomSeen.Count > 0)
        {
            List<long> gone = null;
            foreach (var kv in roomSeen) if (Time.unscaledTime - kv.Value > RoomTimeout) { if (gone == null) gone = new List<long>(); gone.Add(kv.Key); }
            if (gone != null) foreach (var k in gone) { rooms.Remove(k); roomSeen.Remove(k); }
        }

        // 참가 결과 표시: 들어갔으면 안내를 지우고, 시간이 지나 연결이 꺼졌으면 실패로 알린다.
        if (!joining) return;
        if (NetworkClient.isConnected) { joining = false; status = ""; }
        else if (!NetworkClient.active)
        {
            joining = false;
            status = NetAvatars.JoinError != null ? NetAvatars.JoinError
                : Loc.T("Could not join. Check the address and firewall (UDP 7777).", "방에 못 들어갔다. 주소와 방화벽(UDP 7777)을 확인한다");
            NetAvatars.JoinError = null;
        }
    }

    // 기본 회색 IMGUI 버튼/입력칸 대신 메뉴와 같은 어두운 테마 (색은 MainMenu와 같은 계열).
    static void ThemeStyles(GUIStyle label, GUIStyle field, GUIStyle button)
    {
        var ink = new Color(0.92f, 0.95f, 1f, 1f);
        var btn = UiTheme.Solid(new Color(0.07f, 0.07f, 0.08f, 0.94f));
        var hov = UiTheme.Solid(new Color(0.30f, 0.07f, 0.06f, 1f));
        var act = UiTheme.Solid(new Color(0.48f, 0.10f, 0.08f, 1f));
        var fld = UiTheme.Solid(new Color(0.02f, 0.02f, 0.03f, 0.95f));
        var fldOn = UiTheme.Solid(new Color(0.08f, 0.04f, 0.04f, 0.98f));
        label.normal.textColor = ink;
        button.border = new RectOffset(0, 0, 0, 0);
        button.normal.background = btn; button.focused.background = btn;
        button.hover.background = hov; button.active.background = act;
        button.normal.textColor = button.hover.textColor = button.active.textColor = button.focused.textColor = ink;
        field.border = new RectOffset(0, 0, 0, 0);
        field.normal.background = fld; field.hover.background = fld;
        field.focused.background = fldOn; field.active.background = fldOn;
        field.normal.textColor = field.hover.textColor = field.focused.textColor = field.active.textColor = ink;
    }

    void OnGUI()
    {
        GUI.depth = -20; // Layout 이벤트에서도 지정해야 정렬에 반영된다
        // 첫 화면에서 [멀티플레이어]를 누르거나 방에 들어가 있을 때만 보인다 (일시정지 메뉴 위에는 안 그린다).
        if (!MainMenu.IsMenuOpen || !MainMenu.InRoomScreen || MainMenu.Instance == null || !MainMenu.Instance.CurrentModeIsTitle()) return;

        float scale = Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.5f);
        if (label == null)
        {
            label = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            field = new GUIStyle(GUI.skin.textField) { alignment = TextAnchor.MiddleCenter };
            button = new GUIStyle(GUI.skin.button) { richText = true };
        }
        int fs = Mathf.RoundToInt(18f * scale); // 방 목록 버튼의 작은 IP 글씨 크기 계산에도 쓴다
        bool pix = !Loc.IsKorean; // 픽셀 글꼴은 넓고 높아서 줄 높이/폭을 글씨 크기에 맞춰 키운다
        if (pix) fs = Mathf.Max(9, Mathf.RoundToInt(fs / 9f) * 9); // 9의 배수로 또렷하게
        label.wordWrap = false; label.clipping = TextClipping.Overflow; field.clipping = TextClipping.Clip; button.clipping = TextClipping.Clip;
        label.fontSize = field.fontSize = button.fontSize = fs;
        UiTheme.Apply(label); UiTheme.Apply(field); UiTheme.Apply(button);
        ThemeStyles(label, field, button);

        int roomRows = Connected ? 0 : Mathf.Clamp(rooms.Count, 1, 4);
        float row0 = pix ? fs * 2.5f : 34f * scale, gap0 = pix ? fs * 0.4f : 4f * scale;
        float w = Mathf.Max(640f * scale, pix ? fs * 38f : 0f);
        // 줄 수: 제목 2 + 진단 1 + (방 목록 줄) + 방 이름/만들기/주소/참가/뒤로 5 (+여백). 방에 들어가 있으면 상태 + 시작 + 나가기
        float h = Connected ? (row0 + gap0) * 4f + fs : (row0 + gap0) * (3f + roomRows + 5f) + fs * 2f;
        if (!pix) { h = Connected ? 275f * scale : (335f + 38f * roomRows) * scale; }
        else if (!string.IsNullOrEmpty(status)) h += row0 * 1.8f; // 아래 안내 글씨 자리
        if (!pix && !Connected && !MainMenu.SinglePlayerEnabled) h += row0; // 안내 문구 줄
        // 전용 멀티플레이어 화면: 화면 전체를 어두운 배경으로 덮고(타이틀 글씨 가림), 가운데에 패널을 둔다.
        float top = Mathf.Max(90f * scale, (Screen.height - h) * 0.5f + 40f * scale);
        var r = new Rect((Screen.width - w) * 0.5f, top, w, h);
        if (Event.current.type == EventType.Repaint)
        {
            var oldCol = GUI.color;
            GUI.color = new Color(0.015f, 0.02f, 0.035f, 1f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = oldCol;
            UiTheme.Frame(r, 0.85f);
        }
        {
            int oldFs0 = label.fontSize; label.fontSize = pix ? fs * 2 : Mathf.RoundToInt(fs * 2.2f); // 영어는 9의 배수 유지
            GUI.Label(new Rect(r.x, r.y - 80f * scale, r.width, 70f * scale), Loc.T("MULTIPLAYER", "멀티플레이어"), label);
            label.fontSize = oldFs0;
        }

        float pad = pix ? fs * 0.7f : 12f * scale, row = row0, y = r.y + pad;
        float gap = gap0;
        GUI.Label(new Rect(r.x, y, r.width, row), Loc.T("Multiplayer (experimental)", "멀티플레이 (실험)"), label);
        y += row;
        if (!Connected && !MainMenu.SinglePlayerEnabled)
        {
            // 안내 문구는 제목과 겹치지 않게 따로 한 줄에 둔다
            GUI.Label(new Rect(r.x, y, r.width, row), Loc.T("Create a room to start", "방을 만들어야 시작할 수 있어요"), label);
            y += row;
        }
        y += gap;

        if (!Connected)
        {
            // 진단: 다음 테스트에서 왜 방이 안 보이는지 알 수 있게 숫자를 보여 준다.
            {
                int oldFs = label.fontSize; label.fontSize = pix ? 9 : Mathf.RoundToInt(fs * 0.6f);
                string err = disc != null && !string.IsNullOrEmpty(disc.lastError) ? disc.lastError : fileError;
                if (err.Length > 40) err = err.Substring(0, 40);
                float dh = pix ? 9f * 2.2f : 20f * scale;
                GUI.Label(new Rect(r.x + pad, y, r.width - pad * 2f, dh),
                    (scanning ? Loc.T("Searching", "찾는 중") : Loc.T("Idle", "대기")) + Loc.T(" | sent ", " | 보낸 ") + (disc != null ? disc.sentCount : 0) + Loc.T(" received ", " 받은 ") + (disc != null ? disc.recvCount : 0)
                    + Loc.T(" local rooms ", " 파일방 ") + fileRoomCount + (err.Length > 0 ? Loc.T(" | error: ", " | 오류: ") + err : ""), label);
                label.fontSize = oldFs;
                y += dh + gap;
            }
            // 찾은 방 목록 (누르면 바로 참가)
            if (rooms.Count == 0)
            {
                GUI.Label(new Rect(r.x + pad, y, r.width - pad * 2f, row), Loc.T("Searching for rooms on this network...", "같은 네트워크의 방을 찾는 중..."), label);
                y += row + gap;
            }
            else
            {
                int shown = 0;
                foreach (var kv in rooms)
                {
                    if (shown++ >= 4) break;
                    string ip = kv.Value.ip;
                    string cap = "<b>" + kv.Value.name + "</b>  <size=" + Mathf.RoundToInt(fs * 0.65f) + ">" + ip + "</size>";
                    UiTheme.ApplyFor(button, cap); // 방 이름에 한글이 있으면 영어 픽셀 글꼴 대신 한글 글꼴 (네모로 깨지지 않게)
                    if (GUI.Button(new Rect(r.x + pad, y, r.width - pad * 2f, row), cap, button)) JoinAddress(ip);
                    UiTheme.Apply(button);
                    y += row + gap;
                }
            }
            float nw = pix ? fs * 7f : 130f * scale;
            GUI.Label(new Rect(r.x + pad, y, nw, row), Loc.T("Room name", "방 이름"), label);
            UiTheme.ApplyFor(field, roomName); // 한글 방 이름을 입력하면 한글 글꼴로
            roomName = GUI.TextField(new Rect(r.x + pad + nw, y, r.width - pad * 2f - nw, row), roomName, 20, field);
            UiTheme.Apply(field);
            y += row + gap;
            if (GUI.Button(new Rect(r.x + pad, y, r.width - pad * 2f, row), Loc.T("Create Room", "방 만들기"), button)) Host();
            y += row + gap * 1.5f;
            // 방 목록이 안 될 때를 위한 직접 입력
            float lw = nw;
            GUI.Label(new Rect(r.x + pad, y, lw, row), Loc.T("Address", "주소 직접"), label);
            address = GUI.TextField(new Rect(r.x + pad + lw, y, r.width - pad * 2f - lw, row), address, field);
            y += row + gap * 1.5f;
            if (GUI.Button(new Rect(r.x + pad, y, r.width - pad * 2f, row), Loc.T("Join by Address", "주소로 참가"), button)) Join();
            y += row + gap * 1.5f;
            if (GUI.Button(new Rect(r.x + pad, y, r.width - pad * 2f, row), Loc.T("Back", "뒤로"), button)) { MainMenu.InRoomScreen = false; StopDisc(); }
        }
        else
        {
            string now = NetworkServer.active
                ? Loc.T("Your room '" + CleanName(roomName) + "' (" + NetworkServer.connections.Count + " players)", "내 방 '" + CleanName(roomName) + "' (" + NetworkServer.connections.Count + "명)") + (myIp.Length > 0 ? Loc.T("  Address: ", "  주소: ") + myIp : "")
                : NetworkClient.isConnected ? Loc.T("In room", "방에 들어옴") : Loc.T("Joining...", "방에 들어가는 중...");
            if (NetAvatars.ClientMustWait() && NetworkClient.isConnected)
            {
                if (gm == null) gm = FindFirstObjectByType<GameManager>();
                if (gm != null && gm.CurrentPhase == GameManager.Phase.Waiting) now = Loc.T("In room. Waiting for the host to start...", "방에 들어옴. 방장이 시작하길 기다리는 중...");
            }
            if (NetworkServer.active)
            {
                if (gm == null) gm = FindFirstObjectByType<GameManager>();
                if (gm != null && gm.CurrentPhase == GameManager.Phase.Waiting) now += Loc.T("  (press [Start Game] below)", "  (아래 [게임 시작]을 누르세요)");
            }
            UiTheme.ApplyFor(label, now); // 방 이름이 한글이어도 깨지지 않게
            GUI.Label(new Rect(r.x, y, r.width, row), now, label);
            UiTheme.Apply(label);
            y += row + gap * 1.5f;
            if (NetworkServer.active)
            {
                if (gm == null) gm = FindFirstObjectByType<GameManager>();
                if (gm != null && gm.CurrentPhase == GameManager.Phase.Waiting && MainMenu.Instance != null
                    && GUI.Button(new Rect(r.x + pad, y, r.width - pad * 2f, row), Loc.T("Start Game", "게임 시작"), button))
                    MainMenu.Instance.StartFromRoom();
                y += row + gap * 1.5f;
            }
            if (GUI.Button(new Rect(r.x + pad, y, r.width - pad * 2f, row), Loc.T("Leave Room", "방 나가기"), button)) Stop();
        }

        if (!string.IsNullOrEmpty(status))
        {
            label.wordWrap = true; // 안내 글씨는 길 수 있어서 줄바꿈 허용
            GUI.Label(new Rect(r.x + pad, r.yMax - row * 1.8f, r.width - pad * 2f, row * 1.7f), status, label);
            label.wordWrap = false;
        }
    }
#endif
}
