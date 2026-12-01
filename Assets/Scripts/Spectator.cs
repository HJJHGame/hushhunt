using System.Collections.Generic;
using UnityEngine;

// 사망 후 관전: 같은 팀 생존자의 1인칭 시점만 본다. 상대 팀에게는 아무 영향이 없다.
// 좌클릭으로 다음 생존자로 바꾼다. 관전 중 소리는 관전 대상 기준(카메라/AudioListener가 따라간다).
// 같은 팀 생존자가 없으면(예: 혼자 테스트) 죽은 자리에서 그대로 둔다.
public class Spectator : MonoBehaviour
{
    FirstPersonController fpc;
    Health me;
    Transform cam, originalParent;
    Vector3 originalLocalPos;
    Quaternion originalLocalRot;
    GunHolder target;
    GUIStyle style;
    // 죽은 뒤 쓰러지는 연출 (볼 생존자가 없을 때): 시점이 바닥 가까이로 내려가며 옆으로 기운다. 보이는 것만 바뀌고 규칙은 그대로.
    bool fell;
    Vector3 fallFromPos;
    Quaternion fallFromRot;

    void Update()
    {
        if (fpc == null)
        {
            fpc = FindFirstObjectByType<FirstPersonController>();
            if (fpc != null) me = fpc.GetComponent<Health>();
            return;
        }
        if (me == null) return;
        var c = Camera.main;
        if (c == null) return;

        if (!me.IsDead)
        {
            if (target != null || cam != null) Restore(c.transform); // 새 판 등으로 되살아난 경우
            if (fell) EndFall();
            return;
        }

        // 온라인: 같은 팀 생존자는 다른 PC의 플레이어다. 그 사람의 원격 모습에 카메라를 붙여 본다.
        if (NetAvatars.RealMulti) { UpdateRemoteSpectate(c); return; }

        if (target != null && !target.IsAlive) target = null;
        if (target == null) target = NextTarget(null);
        if (target == null) { Fall(); return; }

        if (cam == null)
        {
            cam = c.transform;
            originalParent = cam.parent; originalLocalPos = cam.localPosition; originalLocalRot = cam.localRotation;
        }
        // 생존자 눈 높이에 카메라를 붙인다 (생존자 시점의 시선 방향은 그 사람의 몸 방향을 따른다).
        // 카메라 피벗(눈)에 붙이면 좌우뿐 아니라 위아래 시선도 그 사람과 똑같이 따라간다.
        var tf = target.GetComponent<FirstPersonController>();
        Transform anchor = (tf != null && tf.cameraPivot != null) ? tf.cameraPivot : target.transform;
        if (cam.parent != anchor)
        {
            cam.SetParent(anchor, false);
            cam.localPosition = anchor == target.transform ? new Vector3(0f, 0.72f, 0.12f) : Vector3.zero;
            cam.localRotation = Quaternion.identity;
        }
        if (!MainMenu.IsMenuOpen && Input.GetMouseButtonDown(0))
        {
            var next = NextTarget(target);
            if (next != null) target = next;
        }
    }

    // 온라인 관전: 살아 있는 같은 팀 원격 플레이어의 시점. 좌클릭으로 다음 사람.
    Transform remoteTarget;
    readonly List<Transform> remoteList = new List<Transform>();

    void UpdateRemoteSpectate(Camera c)
    {
        NetAvatars.AliveRemoteBodies(me.team, remoteList);
        remoteList.RemoveAll(t => t == null);
        if (remoteTarget != null && !remoteList.Contains(remoteTarget)) remoteTarget = null; // 죽었거나 나갔다
        if (remoteTarget == null && remoteList.Count > 0) remoteTarget = remoteList[0];
        if (remoteTarget == null)
        {
            if (cam != null) Restore(c.transform); // 원격에 붙어 있던 카메라를 원래 자리로
            remoteList.Clear();
            Fall(); // 볼 사람이 없으면 죽은 자리에서 쓰러지는 연출
            return;
        }
        if (cam == null)
        {
            cam = c.transform;
            originalParent = cam.parent; originalLocalPos = cam.localPosition; originalLocalRot = cam.localRotation;
        }
        if (cam.parent != remoteTarget)
        {
            cam.SetParent(remoteTarget, false);
            cam.localPosition = new Vector3(0f, 1.62f, 0.12f); // 블록 인간형 눈 높이 (원점이 발바닥)
            cam.localRotation = Quaternion.identity;
        }
        if (!MainMenu.IsMenuOpen && Input.GetMouseButtonDown(0))
        {
            int i = remoteList.IndexOf(remoteTarget);
            remoteTarget = remoteList[(i + 1) % remoteList.Count];
        }
        remoteList.Clear();
    }

    void Fall()
    {
        var pivot = fpc != null ? fpc.cameraPivot : null;
        if (pivot == null) return;
        if (!fell)
        {
            fell = true;
            fallFromPos = pivot.localPosition;
            fallFromRot = pivot.localRotation;
        }
        float k = 1f - Mathf.Exp(-4f * Time.unscaledDeltaTime);
        var pos = pivot.localPosition;
        pos.y = Mathf.Lerp(pos.y, 0.15f, k); // 눈이 바닥 가까이로
        pivot.localPosition = pos;
        pivot.localRotation = Quaternion.Slerp(pivot.localRotation, Quaternion.Euler(20f, 0f, 80f), k); // 옆으로 쓰러짐
    }

    void EndFall()
    {
        fell = false;
        var pivot = fpc != null ? fpc.cameraPivot : null;
        if (pivot == null) return;
        pivot.localPosition = fallFromPos;
        pivot.localRotation = fallFromRot;
    }

    GunHolder NextTarget(GunHolder after)
    {
        var list = new List<GunHolder>();
        foreach (var g in GunHolder.All)
            if (g != null && g.IsAlive && g.transform != fpc.transform && g.GetComponent<Health>().team == me.team) list.Add(g);
        if (list.Count == 0) return null;
        int i = after == null ? -1 : list.IndexOf(after);
        return list[(i + 1) % list.Count];
    }

    void Restore(Transform c)
    {
        if (cam != null && originalParent != null)
        {
            cam.SetParent(originalParent, false);
            cam.localPosition = originalLocalPos;
            cam.localRotation = originalLocalRot;
        }
        target = null;
        remoteTarget = null;
    }

    void OnGUI()
    {
        if ((target == null && remoteTarget == null) || MainMenu.IsMenuOpen || Event.current.type != EventType.Repaint) return;
        if (style == null) style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        float sc = Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.5f);
        style.fontSize = Mathf.RoundToInt(24f * sc);
        UiTheme.Toast(new Rect(0f, Screen.height * 0.9f - 6f * sc, Screen.width, 48f * sc), Loc.T("Spectating (left click: next survivor)", "관전 중 (좌클릭: 다음 생존자)"), style, 1f, Color.white);
    }
}
