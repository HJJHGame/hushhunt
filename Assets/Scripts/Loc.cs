using UnityEngine;

// 언어 선택(영어/한국어). 기본은 영어. 설정 화면에서 바꾸고 PlayerPrefs에 저장한다.
// 쓰는 법: Loc.T("English text", "한국어 글씨") -> 지금 언어에 맞는 쪽을 돌려준다.
public static class Loc
{
    public enum Lang { English = 0, Korean = 1 }

    const string Key = "hh.lang";

    public static Lang Current { get; private set; }
    public static bool IsKorean { get { return Current == Lang.Korean; } }

    // 언어가 바뀌면 불린다 (메뉴가 다시 만들어진다).
    public static event System.Action Changed;

    static Loc()
    {
        Current = PlayerPrefs.GetInt(Key, 0) == 1 ? Lang.Korean : Lang.English;
    }

    public static string T(string en, string ko)
    {
        return Current == Lang.Korean ? ko : en;
    }

    public static void Set(Lang lang)
    {
        if (Current == lang) return;
        Current = lang;
        PlayerPrefs.SetInt(Key, (int)lang);
        PlayerPrefs.Save();
        if (Changed != null) Changed();
    }

    public static void Toggle()
    {
        Set(Current == Lang.English ? Lang.Korean : Lang.English);
    }
}
