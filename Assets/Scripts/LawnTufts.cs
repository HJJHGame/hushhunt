using System.Collections.Generic;
using UnityEngine;

// 바닥 잔디 (tevy.dev lawn-tufts, CC0). Assets/Models/lawn-tufts/lod0.glb, lod1.glb, lod2.glb 가 있으면
// 플레이어 주변에만 1.6m 격자 칸마다 한 덩이씩 GPU 인스턴싱으로 그린다. 파일이 없으면 로그 한 줄만 남기고 아무것도 안 한다.
// 장식일 뿐이다: 충돌체 없음, 그림자 없음, 숨는 데 도움 안 됨 (15~20cm 높이). 칸마다 모양은 칸 좌표로만 정해져서
// 모든 PC에서 똑같다. 집/나무/바위가 있는 칸은 건너뛴다 (칸별로 한 번만 검사해 기억해 둔다).
public class LawnTufts : MonoBehaviour
{
    const float Cell = 1.6f;          // 격자 칸 크기(m)
    const float TileScale = 1.6f;     // 원본 5~12cm -> 약 8~19cm
    const float Lod0Dist = 6f;        // 이 안은 정밀 모델
    const float Lod1Dist = 12f;       // 이 안은 중간, 그 너머는 가장 단순
    const float SeekerRadius = 60f;   // 그리는 범위 = Flashlight.BeamVision: 손전등 불빛이 60m까지 보이니 거기까지 잔디도 그린다. 예전 20/15 (옛 시야 값이라 끊겨 보였다)
    const float HiderRadius = 60f;
    const float GrassTint = 0.2f;     // 잔디 색 배율 (예전 0.5, 처음 1.0 = 원본)
    const string Folder = "lawn-tufts";

    class Lod
    {
        public Mesh mesh;
        public Material[] mats;
        public Matrix4x4 local; // 모델 안에서 메시의 위치 (바닥을 0에 맞춘 것 포함)
        public readonly List<Matrix4x4> batch = new List<Matrix4x4>();
    }

    readonly Lod[] lods = new Lod[3];
    readonly Dictionary<long, bool> free = new Dictionary<long, bool>(); // 칸 -> 잔디를 놓아도 되는지
    readonly Matrix4x4[] buf = new Matrix4x4[1023];
    GunHolder holder;
    GameManager gm;
    GameManager.Phase lastPhase = GameManager.Phase.Waiting;

    void Start()
    {
        for (int i = 0; i < 3; i++) lods[i] = Load(i);
        if (lods[0] == null)
        {
            Debug.Log("[HushHunt] 잔디 모델 없음 (Assets/Models/" + Folder + "/lod0.glb): 잔디 건너뜀");
            enabled = false;
            return;
        }
        for (int i = 1; i < 3; i++) if (lods[i] == null) lods[i] = lods[i - 1]; // 없으면 위 단계로 대신
        Debug.Log("[HushHunt] 잔디 켜짐");
    }

    static Lod Load(int level)
    {
        string name = "lod" + level;
        GameObject prefab = null;
#if UNITY_EDITOR
        string path = "Assets/Models/" + Folder + "/" + name + ".glb";
        prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            foreach (var o in UnityEditor.AssetDatabase.LoadAllAssetsAtPath(path))
            {
                var go = o as GameObject;
                if (go != null && go.transform.parent == null) { prefab = go; break; }
            }
        }
#endif
        if (prefab == null) prefab = Resources.Load<GameObject>("Models/" + Folder + "/" + name);
        if (prefab == null) return null;

        var mf = prefab.GetComponentInChildren<MeshFilter>();
        var mr = prefab.GetComponentInChildren<MeshRenderer>();
        if (mf == null || mf.sharedMesh == null || mr == null) return null;

        var l = new Lod();
        l.mesh = mf.sharedMesh;
        // 프리팹 루트 기준 메시 위치. 가장 낮은 점이 땅(0)에 닿게 올린다.
        Matrix4x4 rel = prefab.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
        float minY = (rel.MultiplyPoint3x4(l.mesh.bounds.center - new Vector3(0f, l.mesh.bounds.extents.y, 0f))).y;
        l.local = Matrix4x4.Translate(new Vector3(0f, -minY * TileScale, 0f)) * Matrix4x4.Scale(Vector3.one * TileScale) * rel;
        var src = mr.sharedMaterials;
        l.mats = new Material[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            l.mats[i] = src[i] != null ? new Material(src[i]) : null;
            if (l.mats[i] != null)
            {
                l.mats[i].enableInstancing = true;
                Darken(l.mats[i]); // 잔디만 어둡게 (색 이름이 셰이더마다 달라 여러 이름을 다 시도한다)
            }
        }
        return l;
    }

    static readonly string[] ColorNames = { "_BaseColor", "_Color", "baseColorFactor" };
    static void Darken(Material m)
    {
        foreach (var n in ColorNames)
        {
            if (!m.HasProperty(n)) continue;
            Color c = m.GetColor(n);
            m.SetColor(n, new Color(c.r * GrassTint, c.g * GrassTint, c.b * GrassTint, c.a));
        }
        // 자체 발광은 끈다. 반짝임(금속/매끈함)도 줄여 손전등 빛이 번쩍이지 않게 한다.
        if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", Color.black);
        if (m.HasProperty("emissiveFactor")) m.SetColor("emissiveFactor", Color.black);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0f);
        if (m.HasProperty("metallicFactor")) m.SetFloat("metallicFactor", 0f);
        if (m.HasProperty("roughnessFactor")) m.SetFloat("roughnessFactor", 1f);
    }

    static float Hash01(int x, int z, int salt)
    {
        unchecked
        {
            uint h = (uint)(x * 73856093) ^ (uint)(z * 19349663) ^ (uint)(salt * 83492791);
            h ^= h >> 13; h *= 1274126177u; h ^= h >> 16;
            return (h & 0xFFFFFF) / (float)0x1000000;
        }
    }

    bool CellFree(int cx, int cz)
    {
        long key = ((long)cx << 32) ^ (uint)cz;
        bool ok;
        if (free.TryGetValue(key, out ok)) return ok;
        float x = cx * Cell, z = cz * Cell;
        ok = Mathf.Abs(x) < WorldConfig.Half - 2f && Mathf.Abs(z) < WorldConfig.Half - 2f
             && !Physics.CheckBox(new Vector3(x, 1f, z), new Vector3(0.7f, 0.5f, 0.7f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
        free[key] = ok;
        return ok;
    }

    void LateUpdate()
    {
        if (gm == null) gm = FindFirstObjectByType<GameManager>();
        if (gm != null && gm.CurrentPhase != lastPhase) { lastPhase = gm.CurrentPhase; free.Clear(); } // 판이 바뀌면 배치가 달라질 수 있다
        if (holder == null)
        {
            // 로컬 플레이어의 GunHolder만 쓴다. 예전엔 아무 GunHolder나 집어서, 싱글에서 봇이 먼저 잡히면
            // 잔디가 봇 주변에만 그려져 플레이어 눈에는 안 보였다.
            var me = FindFirstObjectByType<FirstPersonController>();
            if (me != null) holder = me.GetComponent<GunHolder>();
            if (holder == null) return;
        }
        if (GameManager.SeekerBlackout) return;

        Vector3 p = holder.transform.position;
        float radius = holder.IsSeeker ? SeekerRadius : HiderRadius;
        int r = Mathf.CeilToInt(radius / Cell);
        int pcx = Mathf.RoundToInt(p.x / Cell), pcz = Mathf.RoundToInt(p.z / Cell);
        foreach (var l in lods) l.batch.Clear();

        for (int dx = -r; dx <= r; dx++)
        for (int dz = -r; dz <= r; dz++)
        {
            int cx = pcx + dx, cz = pcz + dz;
            float x = cx * Cell + (Hash01(cx, cz, 1) - 0.5f) * Cell * 0.5f;
            float z = cz * Cell + (Hash01(cx, cz, 2) - 0.5f) * Cell * 0.5f;
            float ddx = x - p.x, ddz = z - p.z;
            float d2 = ddx * ddx + ddz * ddz;
            if (d2 > radius * radius) continue;
            if (!CellFree(cx, cz)) continue;
            float d = Mathf.Sqrt(d2);
            int level = d < Lod0Dist ? 0 : (d < Lod1Dist ? 1 : 2);
            var m = Matrix4x4.TRS(new Vector3(x, 0f, z), Quaternion.Euler(0f, Hash01(cx, cz, 3) * 360f, 0f), Vector3.one) * lods[level].local;
            lods[level].batch.Add(m);
        }

        var drawn = new HashSet<Lod>();
        foreach (var l in lods)
        {
            if (!drawn.Add(l)) continue; // 같은 모델을 두 단계가 같이 쓰면 한 번만 그린다
            // 없는 단계를 위 단계로 대신하면 같은 Lod라서 칸 목록도 이미 하나로 합쳐져 있다
            var all = l.batch;
            DrawAll(l, all);
        }
    }

    void DrawAll(Lod l, List<Matrix4x4> list)
    {
        for (int start = 0; start < list.Count; start += 1023)
        {
            int n = Mathf.Min(1023, list.Count - start);
            list.CopyTo(start, buf, 0, n);
            for (int s = 0; s < l.mats.Length; s++)
            {
                if (l.mats[s] == null || s >= l.mesh.subMeshCount) continue;
                Graphics.DrawMeshInstanced(l.mesh, s, l.mats[s], buf, n, null,
                    UnityEngine.Rendering.ShadowCastingMode.Off, false);
            }
        }
    }
}
