#if UNITY_EDITOR
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

// 빌드(exe)에서 손전등 켬/끔에 따라 시야 거리가 안 바뀌던 문제 대비.
// 시야 거리는 실행 중에 선형 안개(Linear Fog)로 조절한다. 그런데 빌드는 장면 파일에 저장된 안개 모드(지금은 Exponential)만 보고
// 쓰지 않는 안개 셰이더 변형을 빼 버린다 (Project Settings > Graphics > Fog Modes = Automatic). 에디터는 전부 있어서 되고 빌드만 안 됐다.
// 그래서 Fog Modes를 직접 지정으로 바꿔 Linear를 항상 포함한다 (빌드 직전 + 에디터가 열릴 때 자동). 수동 실행: 메뉴 HushHunt/선형 안개 포함.
public class FogKeepLinear : IPreprocessBuildWithReport
{
    public int callbackOrder { get { return 5; } }

    public void OnPreprocessBuild(BuildReport report) { Run(); }

    [InitializeOnLoadMethod]
    static void OnLoad() { EditorApplication.delayCall += Run; }

    [MenuItem("HushHunt/선형 안개 포함")]
    static void RunMenu() { Run(); }

    // Graphics 설정 객체 찾기: 1) 프로젝트 설정 파일을 직접 읽기 2) 유니티 내부 함수(이름이 버전마다 달라 여러 후보)
    static Object FindGraphicsSettings()
    {
        try
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset"))
                if (o != null && o.GetType().Name == "GraphicsSettings") return o;
        }
        catch (System.Exception) { }
        try
        {
            foreach (var o in Resources.FindObjectsOfTypeAll<Object>())
                if (o != null && o.GetType().FullName == "UnityEngine.Rendering.GraphicsSettings") return o;
        }
        catch (System.Exception) { }
        foreach (var name in new[] { "GetGraphicsSettings", "GetGraphicsSettingsObject" })
        {
            try
            {
                var m = typeof(GraphicsSettings).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
                if (m != null) { var o = m.Invoke(null, null) as Object; if (o != null) return o; }
            }
            catch (System.Exception) { }
        }
        return null;
    }

    static void Run()
    {
        try
        {
            var obj = FindGraphicsSettings();
            if (obj == null) { Debug.LogWarning("[HushHunt] 선형 안개 포함 실패: GraphicsSettings 접근 불가. Project Settings > Graphics > Fog Modes를 직접 Linear 포함으로 바꾼다."); return; }
            var so = new SerializedObject(obj);
            var strip = so.FindProperty("m_FogStripping");
            var keepLinear = so.FindProperty("m_FogKeepLinear");
            if (strip == null || keepLinear == null)
            {
                string names = "";
                var it = so.GetIterator();
                while (it.NextVisible(true)) if (it.propertyPath.ToLowerInvariant().Contains("fog")) names += it.propertyPath + " ";
                Debug.LogWarning("[HushHunt] 선형 안개 포함 실패: 설정 항목 이름을 못 찾음 (Fog 관련 항목: " + names + "). Project Settings > Graphics > Fog Modes를 직접 바꾼다.");
                return;
            }
            bool changed = false;
            if (strip.intValue != 1) { strip.intValue = 1; changed = true; }          // 1 = Custom (직접 지정)
            if (!keepLinear.boolValue) { keepLinear.boolValue = true; changed = true; }
            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssets();
                Debug.Log("[HushHunt] 빌드에 선형 안개(Linear Fog) 셰이더를 포함하도록 Graphics 설정을 바꿨다. 손전등 시야 거리가 빌드에서도 적용된다.");
            }
        }
        catch (System.Exception e) { Debug.LogWarning("[HushHunt] 선형 안개 포함 실패: " + e.Message); }
    }
}
#endif
