using UnityEngine;
using System.Collections;
using System.Collections.Generic;

// 나무마다 깨끗한 흰색 A4 용지를 붙인다 (슬렌더 페이지). 한 나무에 한 장, 맵에 PaperCount장. 매 판 무작위 나무/방향.
// 가까이 가면 용지가 어둠 속에서 환하게 빛나 눈에 띄고, 숨는 팀이 F를 3초 누르면 줍는다 (Armory 규칙).
// 잡는 팀은 용지를 못 줍는다. SpruceForest가 모델로 교체한 뒤에 실행되어야 보이는 줄기 크기를 잴 수 있다.
[DefaultExecutionOrder(50)]
public class TreePaper : MonoBehaviour
{
    // 종이 소리는 잠시 꺼둠. 다시 켜려면 false를 true로 바꾼다.
    static bool PAPER_SOUND = false;

    static readonly float RainHearDistance = MatchRules.RainHearDistance; // 종이 빗소리가 들리는 최대 거리(m). 값은 MatchRules에서 바꾼다
    static readonly int PaperCount = MatchRules.PaperCount; // 맵에 놓는 종이 수. 값은 MatchRules에서 바꾼다
    const float MinPaperSpacing = 30f; // 종이끼리 최소 거리(m). 자리가 모자라면 줄인다
    const float GlowDistance = 15f;    // 이 거리 안에 오면 용지가 환하게 빛난다(m). 멀리서도 눈에 띄게

    class Paper
    {
        public int id; // 판 안의 순번 (같은 시드로 같은 나무에 같은 순서로 붙어서 모든 PC에서 같다)
        public GameObject go;
        public Renderer renderer;
        public bool glowing;
        public AudioSource rain; // 종이에서 나는 3D 빗소리
    }

    readonly List<Paper> papers = new List<Paper>();
    Material litMat;
    Material glowMat;
    Transform playerT;
    GunHolder me;
    Armory armory;
    Paper prompt;     // 지금 줍기 안내를 띄우는 종이
    GUIStyle style;
    float takenAt = -100f;
    public const float HoldSeconds = 3f; // F를 이만큼 꾹 눌러야 줍는다
    float holdStart = -1f;
    Paper holdPaper;
    AudioClip rustle;
    AudioClip rainClip; // 종이에서 나는 빗소리 (모든 종이가 같이 쓴다)

    // 숲(SpruceForest)이 나무를 다 만든 뒤에 종이를 붙인다: 시작 순서에 기대지 않고 끝날 때까지 기다린다 (최대 15초).
    IEnumerator Start()
    {
        float t0 = Time.realtimeSinceStartup;
        while (FindFirstObjectByType<SpruceForest>() != null && !SpruceForest.Finished && Time.realtimeSinceStartup - t0 < 15f)
            yield return null;
        yield return null; // 실패해서 Destroy된 모델이 실제로 사라질 한 프레임
        Place();
    }

    void Place()
    {
        var trees = new List<Transform>();
        var deads = new List<Transform>();
        foreach (var t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
        {
            // 기존 소나무 자리 나무 + SpruceForest가 추가로 심은 나무("Spruce Extra") 둘 다 후보다.
            if (!((t.parent == null && t.name == WorldConfig.Names.PineTree) || t.name == "Spruce Extra")) continue;
            trees.Add(t);
            if (IsPaperTree(t)) deads.Add(t); // 은행나무만 후보 (80그루 중 PaperCount장)
        }
        if (trees.Count == 0) return;
        // 검색 순서가 PC마다 달라도 같은 나무에 종이가 붙도록 위치로 정렬한다 (온라인에서 종이 위치가 같게).
        System.Comparison<Transform> byPos = (a, b) =>
        {
            int c0 = a.position.x.CompareTo(b.position.x);
            return c0 != 0 ? c0 : a.position.z.CompareTo(b.position.z);
        };
        trees.Sort(byPos);
        deads.Sort(byPos);
        // 종이는 은행나무에만 붙인다. 은행나무 모델이 없으면 다른 나무로 대신하지 않고 로그만 남긴다.
        if (SpruceForest.PaperLabel == null || deads.Count == 0)
        {
            Debug.LogWarning("[HushHunt] 종이를 붙일 은행나무가 없어 종이를 만들지 않음 (은행나무 모델 확인: " + (SpruceForest.PaperLabel ?? "없음") + ")");
            return;
        }

        var rand = RandomizeLayout.SharedSeed != 0 ? new System.Random(RandomizeLayout.SharedSeed + 1) : new System.Random(); // 멀티플레이: 방장 시드로 같게
        // 종이는 은행나무(SpruceForest.PaperLabel)에만 붙인다. 종이끼리는 서로 멀리 떨어뜨린다.
        var order = new List<Transform>(Shuffled(deads, rand));

        var picks = new List<Transform>();
        for (float spacing = MinPaperSpacing; picks.Count < PaperCount && spacing >= 0f; spacing -= 10f)
        {
            foreach (var t in order)
            {
                if (picks.Count >= PaperCount) break;
                if (picks.Contains(t)) continue;
                bool close = false;
                foreach (var p in picks)
                    if ((p.position - t.position).magnitude < spacing) { close = true; break; }
                if (!close) picks.Add(t);
            }
        }

        // 무늬 없는 깨끗한 흰색. glowMat는 빛이 없어도 항상 밝은 흰색 (가까이 왔을 때 표시용).
        litMat = RuntimeMaterials.CreateLit("A4 Page", new Color(0.98f, 0.98f, 0.96f), 0.02f);
        glowMat = RuntimeMaterials.CreateUnlit("A4 Page Glow", Color.white); // 빌드에서 Unlit 셰이더가 빠져도 죽지 않게
        if (glowMat == null) glowMat = litMat;
        if (PAPER_SOUND) rustle = MakeRustle();
        rainClip = AmbientSound.CreateRainClip();

        foreach (var tree in picks) PlacePaper(tree, rand);
        // 어떤 나무에 붙었는지 전부 남긴다 (은행나무가 아닌 나무에 붙는지 확인용).
        var distinct = new HashSet<Transform>();
        foreach (var tree in picks)
        {
            distinct.Add(tree);
            var names = new System.Text.StringBuilder();
            foreach (Transform c in tree) if (c.name.StartsWith("TreeModel")) names.Append(c.name).Append(' ');
            Debug.Log("[HushHunt] 종이 나무: " + tree.name + " 위치 " + tree.position.ToString("0.0") + " 모델 [" + names + "]");
        }
        Debug.Log("[HushHunt] 종이 " + papers.Count + "개 / 은행나무 " + deads.Count + "그루 중 (서로 다른 나무 " + distinct.Count + "그루)");
        if (deads.Count < 80) Debug.LogWarning("[HushHunt] 은행나무가 80그루보다 적음: " + deads.Count + "그루");
        if (papers.Count != PaperCount || distinct.Count != PaperCount) Debug.LogWarning("[HushHunt] 종이 " + PaperCount + "개를 다 못 놓음: 종이 " + papers.Count + "개, 나무 " + distinct.Count + "그루");
    }

    // 은행나무인가: 모델 이름이 정확히 은행나무이고, 이미 지워지는 중이거나 꺼진 모델이 아니며, 줄기 모델이 하나뿐이어야 한다.
    // (BuildTree가 실패해 Destroy를 부른 모델은 그 프레임 끝까지 남아 있으므로 active/개수까지 확인한다.)
    static bool IsPaperTree(Transform t)
    {
        if (SpruceForest.PaperLabel == null) return false;
        string want = "TreeModel Spruce " + SpruceForest.PaperLabel;
        int models = 0;
        bool match = false;
        foreach (Transform c in t)
        {
            if (!c.name.StartsWith("TreeModel")) continue;
            if (!c.gameObject.activeInHierarchy) continue;
            models++;
            if (c.name == want && c.gameObject.activeInHierarchy && c.GetComponentInChildren<Renderer>() != null) match = true;
        }
        return match && models == 1;
    }

    static List<Transform> Shuffled(List<Transform> src, System.Random rand)
    {
        var list = new List<Transform>(src);
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rand.Next(i + 1);
            var tmp = list[i]; list[i] = list[j]; list[j] = tmp;
        }
        return list;
    }

    // 나무 하나에 종이를 붙인다.
    void PlacePaper(Transform tree, System.Random rand)
    {
        float yaw = (float)rand.NextDouble() * 360f;
        var dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;

        // 보이는 줄기 메시에 레이캐스트해 실제 표면 위치와 바깥 법선을 구한다.
        // (모델마다 굵기/기울기/면 방향이 달라 추정치를 쓰면 용지가 기둥 속에 묻히거나 옆을 보게 된다.)
        Vector3 surfacePos, outward;
        if (!TryTrunkSurface(tree, dir, tree.position.y + 1.5f, out surfacePos, out outward))
        {
            float surface = TrunkSurfaceDistance(tree, dir, tree.position.y + 1.5f);
            surfacePos = tree.position + Vector3.up * 1.5f + dir * surface;
            outward = dir;
        }

        // 얇은 상자: 어느 쪽에서 봐도 보인다 (Quad는 한쪽 면만 보임).
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "A4 Page";
        Destroy(go.GetComponent<Collider>()); // 걸리적거리지 않게
        // 표면에서 6mm + 두께의 절반만큼 바깥에 띄우고, 면이 바깥(법선)을 보게 세워 껍질에 붙인다.
        go.transform.position = surfacePos + outward * (0.006f + 0.0015f);
        go.transform.rotation = Quaternion.LookRotation(outward, Vector3.up);
        go.transform.localScale = new Vector3(0.21f, 0.297f, 0.003f); // A4 (m)
        go.transform.SetParent(tree, true); // 월드 위치/회전 유지

        var item = new Paper { go = go, renderer = go.GetComponent<Renderer>(), id = papers.Count };
        item.renderer.sharedMaterial = litMat;
        item.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        item.renderer.enabled = false; // 줍는 팀(술래)한테만 보인다: Update가 팀을 보고 켠다

        if (PAPER_SOUND)
        {
            // 종이 바스락 소리. 완전 3D라 멀리서도 어느 방향인지 들리고, 가까워질수록 커진다.
            var src = go.AddComponent<AudioSource>();
            src.clip = rustle;
            src.loop = true;
            src.spatialBlend = 1f; // 완전 3D
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 2f;  // 이 안에서는 최대 음량
            src.maxDistance = 30f; // 30m 밖에서는 들리지 않는다
            src.dopplerLevel = 0f;
            src.volume = 0.9f;
            src.Play();
        }
        // 종이에서만 빗소리가 난다: 완전 3D, RainHearDistance 안에서만 들린다 (가까울수록 크게). 종이를 주우면 오브젝트가 사라지며 소리도 멈춘다.
        if (rainClip != null)
        {
            var rainSrc = go.AddComponent<AudioSource>();
            rainSrc.clip = rainClip;
            rainSrc.loop = true;
            rainSrc.playOnAwake = false;
            rainSrc.spatialBlend = 1f;
            rainSrc.dopplerLevel = 0f;
            rainSrc.spread = 0f;
            rainSrc.minDistance = 0.01f;
            rainSrc.maxDistance = RainHearDistance;
            rainSrc.rolloffMode = AudioRolloffMode.Custom;
            // 거리(0~1 = 0~RainHearDistance)에 따른 음량: 바로 옆(0m) 1.0 -> 끝 거리에서 정확히 0 (직선으로 점점 작아진다). 그 밖은 아무것도 안 들린다.
            rainSrc.SetCustomCurve(AudioSourceCurveType.CustomRolloff, AnimationCurve.Linear(0f, 1f, 1f, 0f));
            rainSrc.volume = 1f;
            rainSrc.time = Random.value * rainClip.length; // 종이마다 시작 위치를 달리해서 소리가 겹쳐 울리지 않게
            rainSrc.mute = true; // 줍는 팀(술래)일 때만 Update에서 켠다
            rainSrc.Play();
            item.rain = rainSrc;
        }
        papers.Add(item);
        Debug.Log("[HushHunt] A4 용지 부착: " + tree.name + " 위치 (" + tree.position.x.ToString("0.0")
            + ", " + tree.position.z.ToString("0.0") + ")");
    }

    // 멀티플레이: 다른 PC가 주운 종이를 이 PC에서도 지운다 (NetAvatars가 부른다).
    public void RemovePaperById(int id)
    {
        for (int i = 0; i < papers.Count; i++)
            if (papers[i].id == id)
            {
                if (papers[i].go != null) Destroy(papers[i].go);
                papers.RemoveAt(i);
                return;
            }
    }

    // 가까이 가면 용지가 눈에 띄고, 숨는 팀이 2.2m 안에서 F를 3초 누르면 줍는다.
    void Update()
    {
        prompt = null;
        if (papers.Count == 0) return;
        if (playerT == null)
        {
            var f = FindFirstObjectByType<FirstPersonController>();
            if (f != null) { playerT = f.transform; me = f.GetComponent<GunHolder>(); }
            return;
        }
        if (armory == null) armory = FindFirstObjectByType<Armory>();
        // 빗소리는 종이를 줍는 팀(숨는 팀)한테만 들린다. 팀이 정해지거나 바뀔 때마다 매 프레임 다시 따진다.
        bool hear = me != null && !me.IsSeeker;
        foreach (var q in papers)
        {
            if (q.rain != null) q.rain.mute = !hear || GameManager.SeekerBlackout; // 술래 검은 화면(숨는 시간)에도 막는다
            if (q.renderer != null) q.renderer.enabled = hear; // 종이 모양도 숨는 팀만 본다
        }
        if (MainMenu.IsMenuOpen) return;

        Paper nearest = null;
        float nearestDist = 2.2f;
        foreach (var p in papers)
        {
            if (p.go == null) continue;
            Vector3 d = p.go.transform.position - playerT.position;
            d.y = 0f;
            float dist = d.magnitude;

            // 가까이 오면 용지만 환하게 빛나 어둠 속에서 눈에 띈다. 빛을 쏘지 않아 주변은 밝아지지 않는다.
            bool near = dist < GlowDistance;
            if (near != p.glowing)
            {
                p.glowing = near;
                p.renderer.sharedMaterial = near ? glowMat : litMat;
            }
            if (dist < nearestDist) { nearest = p; nearestDist = dist; }
        }

        if (nearest == null || armory == null || !armory.CanTakePaper(me)) { holdStart = -1f; return; }
        prompt = nearest;
        // 같은 종이에서 F를 계속 누르고 있어야 시간이 쌓인다. 떼거나 다른 종이로 옮기면 처음부터.
        if (!Input.GetKey(KeyCode.F) || holdPaper != nearest) holdStart = -1f;
        holdPaper = nearest;
        if (Input.GetKeyDown(KeyCode.F)) holdStart = Time.unscaledTime;
        if (holdStart >= 0f && Time.unscaledTime - holdStart >= HoldSeconds)
        {
            holdStart = -1f;
            takenAt = Time.unscaledTime;
            Destroy(nearest.go);
            papers.Remove(nearest);
            prompt = null;
            NetAvatars.NotifyPaperTaken(nearest.id); // 멀티플레이: 다른 PC에서도 이 종이를 지운다 (네트워크 없으면 아무 일 없음)
            armory.OnPaperTaken(me); // 종이 수를 센다 (6장이 되면 숨는 팀 전원 무장 + 탈출구 열림)
            Debug.Log("[HushHunt] A4 용지를 찾았다! 남은 용지 " + papers.Count + "장");
        }
    }

    // 줍기 안내와, 주운 직후 "찾았다" 표시. 검정 화면에서도 읽히게 그림자를 깐다.
    void OnGUI()
    {
        if (MainMenu.IsMenuOpen) return;
        if (Event.current.type != EventType.Repaint) return;
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
            style.fontStyle = FontStyle.Bold;
        }
        // 창 크기를 바꿔도 따라가도록 매번 갱신한다
        style.fontSize = Mathf.RoundToInt(26f * Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.5f));
        if (Time.unscaledTime - takenAt < 6f) { ShadowText(Loc.T("Found the A4 paper!", "A4 용지를 찾았다!") + (armory != null ? Loc.T(" (paper ", " (종이 ") + armory.PapersTaken + "/" + MatchRules.PaperCount + ")" : "")); return; }
        if (prompt != null)
        {
            if (holdStart >= 0f)
            {
                float p01 = Mathf.Clamp01((Time.unscaledTime - holdStart) / HoldSeconds);
                ShadowText(Loc.T("Picking up... " + Mathf.RoundToInt(p01 * 100f) + "%  (keep holding F)", "줍는 중... " + Mathf.RoundToInt(p01 * 100f) + "%  (F를 계속 누르세요)"));
            }
            else ShadowText(Loc.T("Pick up paper: hold F for 3 seconds", "용지 줍기: F를 3초 꾹 누르세요"));
        }
    }

    void ShadowText(string msg)
    {
        float sc = Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.5f);
        UiTheme.Toast(new Rect(0f, Screen.height * 0.62f, Screen.width, 48f * sc), msg, style, 1f, Color.white);
    }

    void OnDestroy()
    {
        if (rustle != null) Destroy(rustle);
        if (rainClip != null && rainClip.name == "Rain") Destroy(rainClip); // 코드로 만든 것만 정리 (Resources 파일은 건드리지 않는다)
        if (glowMat != null) Destroy(glowMat);
    }

    // 보이는 줄기 메시에 레이캐스트해 dir 방향의 실제 표면 위치와 바깥 법선을 구한다.
    // 임시 MeshCollider를 전용 레이어(31)에 걸어 기존 충돌체는 무시하고, 끝나면 지운다.
    static bool TryTrunkSurface(Transform tree, Vector3 dir, float worldY, out Vector3 point, out Vector3 normal)
    {
        point = default;
        normal = default;
        Transform model = null; // "TreeModel Spruce Dead" 등
        foreach (Transform c in tree)
            if (c.name.StartsWith("TreeModel")) { model = c; break; }
        if (model == null) return false;

        // 1.5m 부근 띠에 닿는 줄기(나무 재질) 렌더러를 모은다. 재질명으로 못 찾으면 띠의 전체 메시를 쓴다.
        var meshes = new List<MeshRenderer>();
        foreach (var r in model.GetComponentsInChildren<MeshRenderer>())
        {
            var b = r.bounds;
            if (b.max.y < worldY - 0.3f || b.min.y > worldY + 0.3f) continue;
            var m = r.sharedMaterial;
            string n = m != null ? m.name.ToLowerInvariant() : "";
            if (r.name.EndsWith("_Branches")) continue; // 키트 나무의 가지 메시는 줄기가 아니다
            if (n.Contains("bark") || n.Contains("wood") || n.Contains("trunk")) meshes.Add(r);
        }
        if (meshes.Count == 0)
        {
            foreach (var r in model.GetComponentsInChildren<MeshRenderer>())
            {
                var b = r.bounds;
                if (b.max.y < worldY - 0.3f || b.min.y > worldY + 0.3f) continue;
                meshes.Add(r);
            }
        }
        if (meshes.Count == 0) return false;

        // 레이어와 임시 콜라이더를 동일한 Renderer 단위로 묶는다.
        // 일부 Renderer는 MeshFilter가 없거나 메시가 너무 커서 건너뛸 수 있으므로
        // 별도 리스트 인덱스를 맞춰 복구하면 잘못된 오브젝트의 레이어가 바뀔 수 있다.
        var temporary = new List<(MeshRenderer renderer, int oldLayer, MeshCollider collider)>();
        foreach (var r in meshes)
        {
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            if (mf.sharedMesh.vertexCount > 20000) continue;

            int oldLayer = r.gameObject.layer;
            r.gameObject.layer = 31;
            var mc = r.gameObject.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
            temporary.Add((r, oldLayer, mc));
        }

        if (temporary.Count == 0) return false;

        bool ok = false;
        var origin = new Vector3(tree.position.x, worldY, tree.position.z) + dir * 3f;
        if (Physics.Raycast(origin, -dir, out var hit, 6f, 1 << 31, QueryTriggerInteraction.Ignore))
        {
            point = hit.point;
            normal = hit.normal;
            if (Vector3.Dot(normal, dir) < 0f) normal = -normal; // 항상 바깥을 보게
            ok = true;
        }

        foreach (var item in temporary)
        {
            if (item.collider != null) Destroy(item.collider);
            if (item.renderer != null) item.renderer.gameObject.layer = item.oldLayer;
        }
        return ok;
    }

    // 나무 축에서 dir 방향으로, 지정 높이 부근(±0.3m)의 줄기 바깥 표면까지의 수평 거리.
    // 실제 모델(TreeModel)의 나무 재질 렌더러 경계상자로 재고, 모델이 없으면 옛 원뿔 기둥 크기로 추정한다.
    static float TrunkSurfaceDistance(Transform tree, Vector3 dir, float worldY)
    {
        var model = tree.Find("TreeModel");
        float best = -1f;
        if (model != null)
        {
            foreach (var r in model.GetComponentsInChildren<Renderer>())
            {
                var b = r.bounds;
                if (b.max.y < worldY - 0.3f || b.min.y > worldY + 0.3f) continue;
                // 줄기(나무 재질)만 잰다. 잎이 끼면 표면이 과대계산되어 용지가 붕 뜬다.
                var m = r.sharedMaterial;
                string n = m != null ? m.name.ToLowerInvariant() : "";
                bool wood = n.Contains("bark") || n.Contains("wood") || n.Contains("trunk");
                if (!wood) continue;
                // 경계상자의 dir 방향 표면: 중심의 방향 성분 + 방향별 반경의 합
                float along = dir.x * (b.center.x - tree.position.x) + dir.z * (b.center.z - tree.position.z);
                float extent = Mathf.Abs(dir.x) * b.extents.x + Mathf.Abs(dir.z) * b.extents.z;
                best = Mathf.Max(best, along + extent);
            }
        }
        if (best < 0f)
        {
            var trunk = tree.Find(WorldConfig.Names.PineTrunk);
            best = trunk != null ? trunk.localScale.x * 0.5f : 0.25f;
        }
        return best;
    }

    // 6초짜리 종이 바스락 소리. 바람에 펄럭이는 종이: 중역 노이즈 + 빠른 떨림 + 가끔 큰 펄럭임.
    // 모든 진동이 6초의 정수배 주기라 반복해도 자연스럽고, 앞뒤 크로스페이드로 이음매를 지운다
    // (AmbientSound.MakeWind 와 같은 방식).
    static AudioClip MakeRustle()
    {
        const int rate = 22050;
        const int n = rate * 6;
        const int xf = rate / 2;
        var buf = new float[n + xf];
        var r = new System.Random(7);
        float lo = 0f, mid = 0f, hi = 0f;

        for (int i = 0; i < n + xf; i++)
        {
            float t = i / (float)rate;
            float noise = (float)r.NextDouble() * 2f - 1f;
            lo += (noise - lo) * 0.02f;
            mid += (noise - mid) * 0.12f;
            hi += (noise - hi) * 0.45f;
            // 플러터: 초당 약 11번 떨림 (6초에 66주기 = 정수배)
            float flutter = 0.6f + 0.4f * Mathf.Sin(2f * Mathf.PI * 66f * t / 6f
                + Mathf.Sin(2f * Mathf.PI * 6f * t / 6f));
            // 펄럭임: 6초에 3번 살짝 더 크게 (정수배)
            float flap = 1f + 0.8f * Mathf.Max(0f, Mathf.Sin(2f * Mathf.PI * 3f * t / 6f + 0.7f));
            buf[i] = ((mid - lo) * 1.1f + hi * 0.5f) * flutter * flap;
        }

        var s = new float[n];
        for (int i = 0; i < n; i++) s[i] = buf[i];
        for (int i = 0; i < xf; i++)
            s[i] = Mathf.Lerp(buf[n + i], buf[i], i / (float)xf);

        float max = 0.001f;
        for (int i = 0; i < n; i++) max = Mathf.Max(max, Mathf.Abs(s[i]));
        float k = 0.8f / max;
        for (int i = 0; i < n; i++) s[i] *= k;

        var clip = AudioClip.Create("Paper Rustle", n, 1, rate, false);
        clip.SetData(s, 0);
        return clip;
    }
}
