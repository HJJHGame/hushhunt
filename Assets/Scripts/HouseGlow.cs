using UnityEngine;

// 집 안에 희미한 불빛을 켠다. 창문과 문은 실제로 뚫려 있는 구멍이라
// 안쪽 점광원 하나만으로 빛이 밖으로 새어 나와 멀리서도 집이 보인다.
// 어두워진 맵에서 랜드마크 역할을 한다. 씬을 다시 만들지 않아도 시작할 때 적용된다.
public class HouseGlow : MonoBehaviour
{
    public Color lightColor = new Color(1f, 0.72f, 0.42f); // 촛불/랜턴 느낌
    public float intensity = 0.55f; // 랜드마크 역할은 유지하되 주변을 밝히지 않을 정도로
    public float range = 7f;

    void Start()
    {
        // 맵의 빛은 달빛 + 손전등뿐이라 집 창문 불빛은 켜지 않는다 (희재 지시, 2026-11-30).
        // 컴포넌트는 남겨 둔다: GameSystems가 이 클래스를 찾으므로 파일/클래스를 지우면 안 된다.
    }
}
