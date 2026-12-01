using System.Collections.Generic;
using UnityEngine;

// 매 판마다 모든 것(집/나무/바위/통나무/그루터기/울타리)을 새 위치에 다시 배치하고,
// 스폰(네 모서리 중 하나 또는 정중앙)도 다시 고른다.
// 씬 파일의 배치는 초기값일 뿐이다. 플레이어는 고른 스폰으로 옮긴다.
[DefaultExecutionOrder(-100)] // TreeModels/HouseGlow/Minimap보다 먼저 위치를 잡는다
public class RandomizeLayout : MonoBehaviour
{
    // Awake 에서 바로 섞는다: GameSystems 가 씬 로드 직후 이 컴포넌트를 추가하면 Awake 는 즉시 실행돼
    // Minimap(지도 이미지 생성)/TreePaper(용지 부착) 같은 Start 들보다 항상 먼저 끝난다.
    // 멀티플레이: 방장이 정한 시드. 0이면 예전처럼 매번 다른 배치, 0이 아니면 같은 시드를 쓴 PC끼리 배치/스폰 구역이 똑같다.
    public static int SharedSeed = 0;
    const string ExtraSuffix = " (extra)"; // 복제한 집 표시

    // 숨는 팀 시작 위치 (이 판에서 고른 값). 팀이 나중에 정해져도 맞는 곳으로 옮길 때 쓴다.
    public static Vector3 HiderSpawn = Vector3.zero;
    // 싱글: 숨는 팀 3명이 각자 따로 서는 위치 3곳 (서로 10m 이상, 모든 구역에서 10m 이상). [0]은 HiderSpawn과 같다.
    // 멀티는 [1],[2]를 안 만든다(0): 숨는 팀 전원이 HiderSpawn 하나를 쓰는 예전 방식 그대로.
    public static Vector3[] HiderSpawns = new Vector3[3];

    void Awake()
    {
        var rand = SharedSeed != 0 ? new System.Random(SharedSeed) : new System.Random(); // 시드 0이면 고정 없음: 매번 다른 배치
        if (SharedSeed != 0) Random.InitState(SharedSeed); // Zones의 스폰 구역 선택(UnityEngine.Random)도 같게

        float corner = WorldConfig.Half - 15f;
        // 숨는 팀 시작 위치: 봉쇄 구역 밖 아무 곳. 구역(5곳)은 나무/소품도 비운다.
        Zones.Init();
        var spawn = Vector2.zero;
        for (int tries = 0; tries < 200; tries++)
        {
            float lim0 = WorldConfig.Half - 20f;
            spawn = new Vector2((float)(rand.NextDouble() * 2 - 1) * lim0, (float)(rand.NextDouble() * 2 - 1) * lim0);
            if (!Zones.Contains(spawn.x, spawn.y, 10f)) break;
        }
        HiderSpawn = new Vector3(spawn.x, 1.1f, spawn.y);
        HiderSpawns[0] = HiderSpawn; HiderSpawns[1] = Vector3.zero; HiderSpawns[2] = Vector3.zero;
        var extra = new List<Vector2>();
        if (!NetAvatars.RealMulti)
        {
            // 싱글: 나머지 숨는 팀 둘도 각자 따로 랜덤 위치 (구역 밖). 맵 배치용 난수(rand)는 건드리지 않게 따로 만든 난수를 쓴다.
            var rand2 = SharedSeed != 0 ? new System.Random(SharedSeed + 11) : new System.Random();
            float limE = WorldConfig.Half - 20f;
            for (int n = 0; n < 2; n++)
            {
                bool found = false; Vector2 sp = Vector2.zero;
                for (int tries = 0; tries < 300 && !found; tries++)
                {
                    sp = new Vector2((float)(rand2.NextDouble() * 2 - 1) * limE, (float)(rand2.NextDouble() * 2 - 1) * limE);
                    if (Zones.Contains(sp.x, sp.y, 10f)) continue;
                    if ((sp - spawn).magnitude < 10f) continue;
                    bool close = false;
                    foreach (var e0 in extra) if ((sp - e0).magnitude < 10f) { close = true; break; }
                    if (!close) found = true;
                }
                if (!found) break;
                extra.Add(sp);
                HiderSpawns[n + 1] = new Vector3(sp.x, 1.1f, sp.y);
            }
        }
        PropLayout.ExtraSpawns = extra;
        bool NearSpawn(float x, float z, float r)
        {
            if (new Vector2(x - spawn.x, z - spawn.y).magnitude < r) return true;
            foreach (var e1 in extra) if (new Vector2(x - e1.x, z - e1.y).magnitude < r) return true;
            return Zones.Contains(x, z, 1f);
        }

        // 플레이어를 스폰으로 옮긴다 (CharacterController를 잠시 꺼야 충돌 상태가 꼬이지 않는다).
        var fpc = FindFirstObjectByType<FirstPersonController>();
        if (fpc != null)
        {
            var cc = fpc.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            var fh = fpc.GetComponent<Health>();
            // 잡는 팀은 처음부터 봉쇄 구역 안에서 시작한다. 숨는 팀은 구역 밖 랜덤 스폰.
            fpc.transform.position = (fh != null && fh.team == Team.Seeker) ? Zones.SeekerSpawnPoint(0) : new Vector3(spawn.x, 1.1f, spawn.y);
            if (cc != null) cc.enabled = true;
        }

        float spread = WorldConfig.Half - 6f;

        // 집부터: 서로/스폰과 겹치지 않게 다시 놓는다 (소품은 뒤에서 같이 옮긴다).
        var houses = FindObjectsByType<HouseFootprint>(FindObjectsSortMode.None);
        // 집 늘리기: 씬에 있는 집을 복제해 ExtraHouses채를 더한다. 원본 순서/개수가 모든 PC에서 같아 결과도 같다.
        // 이미 복제했으면(이름 끝이 ExtraSuffix) 다시 하지 않는다.
        bool cloned = false;
        foreach (var h0 in houses) if (h0.name.EndsWith(ExtraSuffix)) { cloned = true; break; }
        if (!cloned && houses.Length > 0 && WorldConfig.ExtraHouses > 0)
        {
            var origs = (HouseFootprint[])houses.Clone();
            System.Array.Sort(origs, (x, y) =>
            {
                int c1 = string.CompareOrdinal(x.name, y.name); if (c1 != 0) return c1;
                c1 = x.transform.position.x.CompareTo(y.transform.position.x); if (c1 != 0) return c1;
                return x.transform.position.z.CompareTo(y.transform.position.z);
            });
            for (int i = 0; i < WorldConfig.ExtraHouses; i++)
            {
                var src = origs[i % origs.Length];
                // 집 하나가 통째로 한 루트면 루트를, 아니면 발자국이 붙은 오브젝트를 복제한다.
                var root = src.transform.root;
                var srcGo = root.GetComponentsInChildren<HouseFootprint>(true).Length == 1 ? root.gameObject : src.gameObject;
                var copy = Instantiate(srcGo, srcGo.transform.parent);
                copy.name = srcGo.name + ExtraSuffix;
            }
            houses = FindObjectsByType<HouseFootprint>(FindObjectsSortMode.None);
        }
        // 검색 순서가 PC마다 달라도 같은 배치가 나오도록 이름/위치로 정렬한다.
        System.Array.Sort(houses, (a, b) =>
        {
            int c0 = string.CompareOrdinal(a.name, b.name); if (c0 != 0) return c0;
            c0 = a.transform.position.x.CompareTo(b.transform.position.x); if (c0 != 0) return c0;
            return a.transform.position.z.CompareTo(b.transform.position.z);
        });
        var placed = new List<Vector4>(); // x, z, 반폭, 반깊이
        foreach (var fp in houses)
        {
            float hw = fp.size.x * 0.5f, hd = fp.size.y * 0.5f;
            for (int tries = 0; tries < 60; tries++)
            {
                float range = WorldConfig.Half - 14f - Mathf.Max(hw, hd);
                float hx = (float)(rand.NextDouble() * 2.0) * range - range;
                float hz = (float)(rand.NextDouble() * 2.0) * range - range;
                if (NearSpawn(hx, hz, 9f + Mathf.Max(hw, hd))) continue;
                bool overlaps = false;
                foreach (var r in placed)
                    if (Mathf.Abs(hx - r.x) < hw + r.z + 3f && Mathf.Abs(hz - r.y) < hd + r.w + 3f) { overlaps = true; break; }
                if (overlaps) continue;
                fp.transform.position = new Vector3(hx, 0f, hz);
                placed.Add(new Vector4(hx, hz, hw, hd));
                break;
            }
        }

        // 나무가 아닌 소품(돌, 통나무 더미, 상자, 묘비, 목책 등): 고정 시드 배치. 집/구역/시작 위치와 겹치지 않게 정하고, 나무는 이걸 피해서 심는다.
        PropLayout.Generate(placed, spawn);
        const float TreePropClear = 1.2f; // 나무 줄기 + 여유 반경(m): 소품 직사각형에서 이만큼 떨어져 심는다

        // 나무: 총 TreeLayout.Total그루 위치를 한 번에 만든다 (봉쇄 구역 5곳/스폰/집을 피하고, 너무 가깝거나 멀지 않게).
        // 씬의 기존 나무 자리(슬롯)가 앞쪽 위치를 가져가 움직이고, 남은 위치는 SpruceForest가 추가 나무로 심는다.
        var pineSlots = new List<Transform>();
        foreach (var t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
            if (t.parent == null && t.name == WorldConfig.Names.PineTree) pineSlots.Add(t);
        pineSlots.Sort((a, b) =>
        {
            int c0 = a.position.x.CompareTo(b.position.x); if (c0 != 0) return c0;
            return a.position.z.CompareTo(b.position.z);
        });
        bool TreeBlocked(float x, float z)
        {
            if (NearSpawn(x, z, 6f)) return true;
            if (PropLayout.BlocksCircle(x, z, TreePropClear)) return true;
            foreach (var r in placed)
                if (Mathf.Abs(x - r.x) < r.z + 1.5f && Mathf.Abs(z - r.y) < r.w + 1.5f) return true;
            return false;
        }
        var treePositions = TreeLayout.Generate(TreeLayout.Total, TreeBlocked, null, rand);
        int movedTrees = 0;
        var treePos = new List<Vector2>(treePositions); // 소품이 나무를 피하도록 위치 기록
        for (int i = 0; i < pineSlots.Count && i < treePositions.Count; i++)
        {
            var q = treePositions[i];
            pineSlots[i].position = new Vector3(q.x, pineSlots[i].position.y, q.y);
            movedTrees++;
        }
        TreeLayout.Extra = treePositions.Count > pineSlots.Count
            ? treePositions.GetRange(pineSlots.Count, treePositions.Count - pineSlots.Count)
            : new List<Vector2>();

        // 맵 비교용: 두 PC의 이 값이 같으면 집/나무 배치가 같다.
        long mapHash = 17;
        foreach (var r in placed) mapHash = mapHash * 31 + Mathf.RoundToInt(r.x * 10f) * 7 + Mathf.RoundToInt(r.y * 10f);
        foreach (var q in treePositions) mapHash = mapHash * 31 + Mathf.RoundToInt(q.x * 10f) * 7 + Mathf.RoundToInt(q.y * 10f);
        Debug.Log("[HushHunt] 맵 해시 " + (mapHash & 0xFFFFFF).ToString("X6") + " (시드 " + SharedSeed + ", 구역 " + Zones.SpawnZone + ", 집 " + placed.Count + ", 나무 " + treePositions.Count + ", 스폰 " + spawn.x.ToString("0.0") + "," + spawn.y.ToString("0.0") + ")");

        // 옛 소품(씬의 Rock, Fallen Log, Stump, Old Fence)은 쓰지 않는다: 허용된 tevy 모델(PropLayout)이 대신한다.
        int hiddenProps = 0;
        foreach (var t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
        {
            if (t.parent != null) continue;
            string n = t.name;
            if (n == WorldConfig.Names.Rock || n == WorldConfig.Names.FallenLog || n == WorldConfig.Names.Stump || n == WorldConfig.Names.OldFence)
            {
                t.gameObject.SetActive(false);
                hiddenProps++;
            }
        }
        // 겹침 검사: 나무와 소품, 나무와 집이 겹친 수 (0이어야 한다)
        int treeHitProps = PropLayout.CountTreeHits(treePos, TreePropClear - 0.01f), treeHitHouses = 0;
        foreach (var tp in treePos)
            foreach (var r in placed)
                if (Mathf.Abs(tp.x - r.x) < r.z && Mathf.Abs(tp.y - r.y) < r.w) treeHitHouses++;
        Debug.Log("[HushHunt] 랜덤 배치 완료: 스폰 (" + spawn.x.ToString("0") + ", " + spawn.y.ToString("0")
            + "), 집 " + placed.Count + "/" + houses.Length + "채, 나무 " + movedTrees + "그루, 소품 " + PropLayout.Items.Count + "개, 옛 소품 " + hiddenProps + "개 숨김 / 나무-소품 겹침 " + treeHitProps + "건, 나무-집 겹침 " + treeHitHouses + "건");
    }
}
