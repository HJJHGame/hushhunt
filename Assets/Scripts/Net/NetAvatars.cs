using System.Collections.Generic;
using UnityEngine;
#if MIRROR
using Mirror;
#endif

#if MIRROR
// 위치 메시지. Mirror 웨이버가 읽고 쓰는 코드를 만들어 주므로 최상위 타입으로 둔다.
public struct PoseMsg : NetworkMessage
{
    public int id;       // 보낸 사람 번호 (서버가 채운다)
    public Vector3 feet; // 발 위치
    public float yaw;    // 좌우 방향(도)
}
#endif

// 멀티플레이 2단계 두 번째 조각: 접속한 상대 플레이어를 임시 캡슐로 보여 주고 위치를 맞춘다.
// 설계(가장 안전한 쪽): 기존 플레이어에 NetworkIdentity를 붙이지 않는다. 대신 Mirror 메시지만 쓴다.
//  - 각 PC는 자기 플레이어의 위치/방향을 초당 15번 서버(호스트)에 보낸다.
//  - 서버는 받은 위치를 보낸 사람을 뺀 모두에게 다시 전달한다.
//  - 받는 쪽은 상대마다 캡슐을 코드로 만들고(프리팹/binary 없음) 부드럽게 따라가게 한다.
// 네트워크를 안 켜면 이 파일은 아무것도 하지 않아서 단독 플레이는 그대로다.
public class NetAvatars : MonoBehaviour
{
#if MIRROR
    class Remote
    {
        public GameObject go;
        public Vector3 target;
        public float yaw;
        public float lastSeen;
    }

    const float SendInterval = 1f / 15f;
    const float StaleSeconds = 3f; // 이만큼 소식이 없으면 나간 것으로 보고 캡슐을 지운다

    static NetAvatars instance;
    readonly Dictionary<int, Remote> remotes = new Dictionary<int, Remote>();
    bool serverReg, clientReg;
    float nextSend;
    FirstPersonController fpc;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        var go = new GameObject("NetAvatars");
        instance = go.AddComponent<NetAvatars>();
        DontDestroyOnLoad(go);
    }

    void Update()
    {
        // 핸들러는 서버/클라이언트가 꺼지면 Mirror가 비우므로, 켜진 뒤마다 한 번씩 다시 등록한다.
        if (NetworkServer.active && !serverReg)
        {
            NetworkServer.RegisterHandler<PoseMsg>(OnServerPose);
            serverReg = true;
        }
        else if (!NetworkServer.active) serverReg = false;

        if (NetworkClient.active && !clientReg)
        {
            NetworkClient.RegisterHandler<PoseMsg>(OnClientPose);
            clientReg = true;
        }
        else if (!NetworkClient.active) clientReg = false;

        if (!NetworkClient.active)
        {
            ClearRemotes();
            return;
        }

        SendMine();
        UpdateRemotes();
    }

    void SendMine()
    {
        if (!NetworkClient.isConnected || !clientReg || Time.unscaledTime < nextSend) return;
        if (fpc == null) fpc = FindFirstObjectByType<FirstPersonController>();
        if (fpc == null) return;
        nextSend = Time.unscaledTime + SendInterval;

        // 발 위치: CharacterController가 있으면 그 바닥, 없으면 transform 위치
        Vector3 feet = fpc.transform.position;
        var cc = fpc.GetComponent<CharacterController>();
        if (cc != null) feet = fpc.transform.TransformPoint(cc.center) - Vector3.up * (cc.height * 0.5f);

        NetworkClient.Send(new PoseMsg { id = 0, feet = feet, yaw = fpc.transform.eulerAngles.y }, Channels.Unreliable);
    }

    // 서버: 보낸 사람 번호를 채워서, 보낸 사람 빼고 모두에게 전달
    static void OnServerPose(NetworkConnectionToClient sender, PoseMsg msg)
    {
        msg.id = sender.connectionId;
        foreach (var kv in NetworkServer.connections)
        {
            var conn = kv.Value;
            if (conn == null || conn.connectionId == sender.connectionId) continue;
            conn.Send(msg, Channels.Unreliable);
        }
    }

    // 클라이언트(호스트 포함): 상대 위치 기록
    void OnClientPose(PoseMsg msg)
    {
        Remote r;
        if (!remotes.TryGetValue(msg.id, out r))
        {
            r = new Remote { go = MakeCapsule(msg.id), target = msg.feet };
            r.go.transform.position = msg.feet + Vector3.up * 0.9f;
            remotes[msg.id] = r;
        }
        r.target = msg.feet;
        r.yaw = msg.yaw;
        r.lastSeen = Time.unscaledTime;
    }

    void UpdateRemotes()
    {
        List<int> gone = null;
        foreach (var kv in remotes)
        {
            var r = kv.Value;
            if (Time.unscaledTime - r.lastSeen > StaleSeconds)
            {
                if (gone == null) gone = new List<int>();
                gone.Add(kv.Key);
                continue;
            }
            Vector3 want = r.target + Vector3.up * 0.9f;
            float k = 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime); // 프레임 속도와 무관한 부드러운 따라가기
            r.go.transform.position = Vector3.Lerp(r.go.transform.position, want, k);
            r.go.transform.rotation = Quaternion.Slerp(r.go.transform.rotation, Quaternion.Euler(0f, r.yaw, 0f), k);
        }
        if (gone != null)
            foreach (int id in gone)
            {
                if (remotes[id].go != null) Destroy(remotes[id].go);
                remotes.Remove(id);
            }
    }

    void ClearRemotes()
    {
        if (remotes.Count == 0) return;
        foreach (var r in remotes.Values)
            if (r.go != null) Destroy(r.go);
        remotes.Clear();
    }

    static GameObject MakeCapsule(int id)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        go.name = "RemotePlayer_" + id;
        go.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f); // 높이 1.8m
        var col = go.GetComponent<Collider>();
        if (col != null) Destroy(col); // 임시 표현이라 충돌은 없다
        var rend = go.GetComponent<Renderer>();
        if (rend != null)
        {
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            rend.material.color = Color.HSVToRGB((id * 0.23f) % 1f, 0.55f, 0.9f);
        }
        // 앞쪽을 알 수 있게 작은 코(큐브)를 붙인다
        var nose = GameObject.CreatePrimitive(PrimitiveType.Cube);
        nose.transform.SetParent(go.transform, false);
        nose.transform.localPosition = new Vector3(0f, 0.55f, 0.5f);
        nose.transform.localScale = new Vector3(0.3f, 0.2f, 0.4f);
        var nc = nose.GetComponent<Collider>();
        if (nc != null) Destroy(nc);
        return go;
    }

    void OnDestroy()
    {
        ClearRemotes();
    }
#endif
}
