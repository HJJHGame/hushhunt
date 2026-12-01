using System.Collections.Generic;
using UnityEngine;

// 다른 사람이 켠 손전등은 60m(Flashlight.BeamVision)까지 "빛의 점"으로 보인다. 몸이 안개에 가려도 빛은 보인다.
// 점은 화면 위에 직접 그린다(깊이 검사 없음): 나뭇잎/가지는 줄기 충돌체가 아니라서 줄기 사이로 불빛이 보이는데,
// 예전에는 3D 판을 세워서 앞에 있는 나뭇잎 모양에 가려져 보이지 않았다.
// 나와 불빛 사이를 줄기/벽/바위 같은 충돌체가 막으면 보이지 않는다.
// 로컬 플레이어 자신의 손전등은 해당 없음. (상대 플레이어가 생기면 자동으로 동작한다.)
// 상대 PC 플레이어(블록 인간형)의 손전등 표시. NetAvatars가 붙이고 켜진 동안 on이 true다. 빛의 점은 FlashlightBeacons가 그린다.
public class RemoteLamp : MonoBehaviour
{
    public static readonly List<RemoteLamp> All = new List<RemoteLamp>();
    public bool on;
    public Team team;
    void OnEnable() { if (!All.Contains(this)) All.Add(this); }
    void OnDisable() { All.Remove(this); }
}

public class FlashlightBeacons : MonoBehaviour
{
    public const float MinDistance = MatchRules.BeaconMinDistance; // 이보다 가까우면 진짜 빛이 보인다. 값은 MatchRules에서 바꾼다
    public const float DotMeters = 0.5f;    // 불빛의 실제 크기(m): 멀수록 작게 보인다
    public const float MinDotPixels = 4f;   // 너무 작아지지 않게

    struct Dot { public Vector2 pos; public float size; }
    readonly List<Dot> dots = new List<Dot>();
    GameManager gm;

    void LateUpdate()
    {
        dots.Clear();
        var cam = Camera.main;
        if (cam == null) return;
        Transform camT = cam.transform;
        float pxPerRad = Screen.height / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
        foreach (var f in Flashlight.All)
        {
            if (f == null || !f.IsOn || f.GetComponent<FirstPersonController>() != null) continue;
            // 숨는 시간 동안 잡는 팀은 맵 밖에 있는 것으로 친다: 손전등 빛도 보이면 안 된다.
            if (gm == null) gm = FindFirstObjectByType<GameManager>();
            var fhp = f.GetComponent<Health>();
            if (gm != null && gm.CurrentPhase == GameManager.Phase.Hiding && fhp != null && fhp.team == Team.Seeker) continue;

            AddDot(cam, camT, pxPerRad, f.LampPosition, f.transform);
        }
        // 상대 PC 플레이어의 손전등 (블록 인간형에 붙은 것). 안개 컷 너머에서도 점으로 보인다.
        foreach (var rl in RemoteLamp.All)
        {
            if (rl == null || !rl.on) continue;
            if (gm == null) gm = FindFirstObjectByType<GameManager>();
            if (gm != null && gm.CurrentPhase == GameManager.Phase.Hiding && rl.team == Team.Seeker) continue;
            AddDot(cam, camT, pxPerRad, rl.transform.position, rl.transform.root);
        }
    }

    void AddDot(Camera cam, Transform camT, float pxPerRad, Vector3 target, Transform owner)
    {
        Vector3 to = target - camT.position;
        float d = to.magnitude;
        if (d < MinDistance) return;
        if (d > Flashlight.BeamVision) return; // 불빛도 60m까지만 보인다
        if (Physics.Linecast(camT.position, target, out var hit, ~0, QueryTriggerInteraction.Ignore)
            && !hit.collider.transform.IsChildOf(owner)) return; // 막혔다
        Vector3 sp = cam.WorldToScreenPoint(target);
        if (sp.z <= 0f) return; // 카메라 뒤
        dots.Add(new Dot { pos = new Vector2(sp.x, Screen.height - sp.y), size = Mathf.Max(DotMeters / d * pxPerRad, MinDotPixels) });
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || dots.Count == 0 || MainMenu.IsMenuOpen) return;
        var prev = GUI.color;
        GUI.color = new Color(1f, 0.93f, 0.7f, 1f);
        foreach (var d in dots)
            GUI.DrawTexture(new Rect(d.pos.x - d.size * 0.5f, d.pos.y - d.size * 0.5f, d.size, d.size), Texture2D.whiteTexture);
        GUI.color = prev;
    }
}
