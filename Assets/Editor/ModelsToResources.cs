#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// 빌드(exe)에서 모델이 안 보이던 문제 해결.
// 원인: 모델은 Assets/Models/**.glb 에 있는데, 게임 코드는 빌드에서 Resources.Load("Models/...")로만 찾는다.
//       Resources 폴더 밖의 파일은 빌드에 안 들어가므로 에디터에서는 보여도 exe에서는 없었다.
// 해결: 빌드 직전에 Assets/Models 의 .glb를 Assets/Resources/Models 로 복사해서 빌드에 넣고,
//       빌드가 끝나면 이 스크립트가 복사한 파일만 지운다 (원본은 그대로, 용량 두 배로 남지 않음).
// 수동 실행: 메뉴 HushHunt/Models 를 Resources로 복사 (확인용).
public class ModelsToResources : IPreprocessBuildWithReport, IPostprocessBuildWithReport
{
    const string Src = "Assets/Models";
    const string Dst = "Assets/Resources/Models";
    const string Key = "HushHunt.ModelsToResources.copied";

    public int callbackOrder { get { return 0; } }

    public void OnPreprocessBuild(BuildReport report)
    {
        Log("[HushHunt] 빌드 전 모델 복사 시작 (ModelsToResources 실행됨)");
        try { Copy(); }
        catch (System.Exception e) { Log("[HushHunt] 빌드 전 모델 복사 실패: " + e); }
    }

    public void OnPostprocessBuild(BuildReport report)
    {
        Log("[HushHunt] 빌드 끝: 복사해 둔 모델 정리");
        Cleanup();
    }

    // 콘솔은 빌드 때 자동으로 비워질 수 있다(Console 위쪽 Clear > Clear on Build). 그래서 파일에도 남긴다: 프로젝트 폴더/Logs/HushHunt_build.txt
    static void Log(string msg)
    {
        Debug.Log(msg);
        try
        {
            Directory.CreateDirectory("Logs");
            File.AppendAllText("Logs/HushHunt_build.txt", System.DateTime.Now.ToString("HH:mm:ss") + " " + msg + "\n");
        }
        catch (System.Exception) { }
    }

    [MenuItem("HushHunt/지금 빌드용 모델 복사 확인")]
    static void CheckMenu()
    {
        Log("[HushHunt] (수동 확인) 모델 복사 시작");
        Copy();
        int n = Directory.Exists(Dst) ? Directory.GetFiles(Dst, "*.glb", SearchOption.AllDirectories).Length : 0;
        Log("[HushHunt] (수동 확인) 지금 Resources/Models 안 .glb 개수: " + n + " (확인 후 'HushHunt/복사한 Models 지우기'로 정리)");
    }

    [MenuItem("HushHunt/Models 를 Resources로 복사")]
    static void CopyMenu() { Copy(); }

    [MenuItem("HushHunt/복사한 Models 지우기")]
    static void CleanupMenu() { Cleanup(); }

    static void Copy()
    {
        // Assets 전체에서 .glb를 찾는다 (에디터 코드는 이름으로도 찾아서, 나무 모델이 Assets/Models 밖에 있어도 에디터에선 보였다).
        // 이미 Resources 안에 있는 것은 건너뛴다.
        var created = new List<string>();
        foreach (var file in Directory.GetFiles("Assets", "*.glb", SearchOption.AllDirectories))
        {
            if (file.Replace('\\', '/').StartsWith("Assets/Resources/")) continue;
            // 코드는 Resources.Load("Models/<폴더이름>/lod0")처럼 "바로 위 폴더 이름 + 파일 이름"으로 찾는다.
            // 원본이 Assets/Models 아래 더 깊은 폴더(예: trees/young-spruce/)에 있어도 맞게 폴더 한 단계만 남긴다.
            string unified = file.Replace('\\', '/');
            string folder = Path.GetFileName(Path.GetDirectoryName(unified));
            string dst = Dst + "/" + folder + "/" + Path.GetFileName(unified);
            if (File.Exists(dst)) continue; // 이미 있으면(직접 둔 것) 건드리지 않는다
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            File.Copy(file, dst);
            created.Add(dst);
        }
        if (created.Count > 0)
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (var p in created) AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceSynchronousImport);
        }
        // 이전에 지우지 못한 목록이 있으면 합쳐 둔다
        string prev = EditorPrefs.GetString(Key, "");
        if (prev.Length > 0) created.AddRange(prev.Split('|'));
        EditorPrefs.SetString(Key, string.Join("|", created.ToArray()));
        if (created.Count == 0) Log("[HushHunt] 새로 복사한 .glb 0개 (이미 Resources에 있거나, Assets 안에 .glb가 없다)");
        Log("[HushHunt] 빌드용 모델 복사: " + created.Count + "개 -> " + Dst + "\n" + string.Join("\n", created.ToArray()));
    }

    static void Cleanup()
    {
        string list = EditorPrefs.GetString(Key, "");
        EditorPrefs.DeleteKey(Key);
        if (list.Length == 0) return;
        foreach (var p in list.Split('|'))
            if (p.Length > 0) AssetDatabase.DeleteAsset(p);
        // 우리가 만든 빈 폴더만 정리 (안에 다른 파일이 남아 있으면 그대로 둔다)
        if (Directory.Exists(Dst))
        {
            bool any = false;
            foreach (var f in Directory.GetFiles(Dst, "*", SearchOption.AllDirectories))
                if (!f.EndsWith(".meta")) { any = true; break; }
            if (!any) AssetDatabase.DeleteAsset(Dst);
        }
        AssetDatabase.Refresh();
    }
}
#endif
