#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// 빌드(exe)에서 나무/바위 모델이 안 보이던 문제 대비: 모델이 쓰는 셰이더가 빌드에서 빠지지 않게
// 빌드 직전에 Project Settings > Graphics > Always Included Shaders 에 자동으로 넣는다 (이미 있으면 건너뜀).
// 1) glTFast 셰이더(이름으로 찾음) 2) 코드가 Shader.Find로 쓰는 셰이더 3) Resources 안 .glb 모델의 재질이 쓰는 셰이더
// ModelsToResources(복사)가 먼저 돌도록 callbackOrder를 더 크게 둔다.
// 수동 실행: 메뉴 HushHunt/모델 셰이더 포함.
public class IncludeModelShaders : IPreprocessBuildWithReport
{
    public int callbackOrder { get { return 10; } }

    static readonly string[] Names =
    {
        "glTF/PbrMetallicRoughness", "glTF/PbrSpecularGlossiness", "glTF/Unlit",
        "Shader Graphs/glTF-pbrMetallicRoughness", "Shader Graphs/glTF-pbrSpecularGlossiness", "Shader Graphs/glTF-unlit",
        "Unlit/Color", "Unlit/Texture", "Sprites/Default", "UI/Default",
    };

    public void OnPreprocessBuild(BuildReport report) { Run(); }

    [MenuItem("HushHunt/모델 셰이더 포함")]
    static void RunMenu() { Run(); }

    static void Run()
    {
        var shaders = new List<Shader>();
        void Add(Shader s) { if (s != null && !shaders.Contains(s)) shaders.Add(s); }
        foreach (var n in Names) Add(Shader.Find(n));
        // Resources 안 모델(복사본 포함)의 재질 셰이더
        int glbCount = 0;
        if (Directory.Exists("Assets/Resources"))
            foreach (var f in Directory.GetFiles("Assets/Resources", "*.glb", SearchOption.AllDirectories))
            {
                glbCount++;
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(f.Replace('\\', '/')))
                {
                    var m = o as Material;
                    if (m != null) Add(m.shader);
                }
            }

        var gs = AssetDatabase.LoadAssetAtPath<Object>("ProjectSettings/GraphicsSettings.asset");
        if (gs == null) { Debug.LogWarning("[HushHunt] GraphicsSettings를 못 열었다: 셰이더 자동 포함 건너뜀"); return; }
        var so = new SerializedObject(gs);
        var arr = so.FindProperty("m_AlwaysIncludedShaders");
        if (arr == null) { Debug.LogWarning("[HushHunt] Always Included Shaders 항목을 못 찾음"); return; }
        var have = new HashSet<Object>();
        for (int i = 0; i < arr.arraySize; i++) have.Add(arr.GetArrayElementAtIndex(i).objectReferenceValue);
        int added = 0;
        var names = new List<string>();
        foreach (var s in shaders)
        {
            if (have.Contains(s)) continue;
            arr.InsertArrayElementAtIndex(arr.arraySize);
            arr.GetArrayElementAtIndex(arr.arraySize - 1).objectReferenceValue = s;
            names.Add(s.name);
            added++;
        }
        if (added > 0) { so.ApplyModifiedPropertiesWithoutUndo(); AssetDatabase.SaveAssets(); }
        Debug.Log("[HushHunt] 셰이더 포함: 찾은 셰이더 " + shaders.Count + "개 중 새로 넣은 것 " + added + "개 (" + string.Join(", ", names.ToArray())
            + ") / Resources 안 .glb " + glbCount + "개");
        if (glbCount == 0) Debug.LogWarning("[HushHunt] Resources 안에 .glb가 0개: 모델이 빌드에 안 들어간다 (ModelsToResources 로그 확인)");
    }
}
#endif
