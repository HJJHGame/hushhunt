using UnityEngine;

// 환경음: 끊김 없이 반복되는 바람 소리만 남긴다 (먼 소리 효과음은 제거).
// 런타임에 코드로 만들기 때문에 오디오 파일이 필요 없다.
public class AmbientSound : MonoBehaviour
{
    // 바람은 계속 불지 않고 아주 가끔 작게 한 번씩 분다 (오싹하게).
    // 바람 숫자는 MatchRules에서 바꾼다 (여기는 이름만 맞춘 것).
    float windVolume = MatchRules.WindVolume;
    const float GustMinGap = MatchRules.GustMinGap, GustMaxGap = MatchRules.GustMaxGap;
    const float FirstGustMin = MatchRules.FirstGustMin, FirstGustMax = MatchRules.FirstGustMax;
    const float GustMinLen = MatchRules.GustMinLen, GustMaxLen = MatchRules.GustMaxLen; // 앞뒤로 부드럽게 커졌다 작아진다
    float gustStart = -1f, gustLen, nextGust;
    // 빗소리는 전체 환경음에서 뺐다: 이제 종이(TreePaper)에서만 3D로 난다 (CreateRainClip을 쓴다).

    AudioClip wind;
    AudioSource windSource;

    void Start()
    {
        wind = MakeWind();

        windSource = gameObject.AddComponent<AudioSource>();
        windSource.clip = wind;
        windSource.loop = true;
        windSource.volume = 0f; // 평소엔 조용하고 바람이 올 때만 커진다
        windSource.spatialBlend = 0f;
        windSource.playOnAwake = false;
        windSource.Play();
        nextGust = Time.time + Random.Range(FirstGustMin, FirstGustMax);
    }

    void Update()
    {
        if (windSource == null) return;
        windSource.mute = GameManager.SeekerBlackout; // 술래 검은 화면 동안은 바람 소리도 막는다
        // 가끔 부는 바람: 시간이 되면 한 번 시작하고, 끝나면 MatchRules의 쉬는 시간 뒤 다음 바람.
        if (gustStart < 0f && Time.time >= nextGust)
        {
            gustStart = Time.time;
            gustLen = Random.Range(GustMinLen, GustMaxLen);
        }
        float v = 0f;
        if (gustStart >= 0f)
        {
            float t = (Time.time - gustStart) / gustLen;
            if (t >= 1f) { gustStart = -1f; nextGust = Time.time + Random.Range(GustMinGap, GustMaxGap); }
            else v = Mathf.Sin(t * Mathf.PI); // 0 -> 1 -> 0 으로 부드럽게 (앞뒤 페이드)
        }
        windSource.volume = windVolume * v * v; // 제곱해서 시작과 끝이 더 천천히 들리게
    }

    // 빗소리 클립: 외부 녹음이 있으면 쓰고, 없으면 코드로 만든다. 코드로 만든 것은 이름이 "Rain"이라 부른 쪽이 정리(Destroy)한다.
    public static AudioClip CreateRainClip()
    {
        var clip = Resources.Load<AudioClip>("Audio/rain_loop_v2"); // 저음/중음을 살린 새 파일 우선
        if (clip == null) clip = Resources.Load<AudioClip>("Audio/rain_loop");
        if (clip == null) clip = MakeRain();
        return clip;
    }

    void OnDestroy()
    {
        if (wind != null) Destroy(wind);
    }

    // 8초짜리 빗소리 루프: 고음 위주의 백색 소음 + 아주 느린 세기 변화 + 가끔 톡 떨어지는 소리. 앞뒤를 크로스페이드해서 끊기지 않는다.
    static AudioClip MakeRain()
    {
        const int rate = 22050;
        const int n = rate * 8;
        const int xf = rate / 2; // 0.5초 크로스페이드
        var buf = new float[n + xf];
        var r = new System.Random(321);
        float lp = 0f, drop = 0f;
        for (int i = 0; i < n + xf; i++)
        {
            float t = i / (float)rate;
            float noise = (float)r.NextDouble() * 2f - 1f;
            lp += (noise - lp) * 0.25f;
            float hiss = noise - lp; // 저음을 빼서 쉬익 하는 빗소리
            float flutter = 0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * t / 8f) + 0.1f * Mathf.Sin(2f * Mathf.PI * t * 5f / 8f + 0.7f);
            if (r.NextDouble() < 0.0006) drop = 0.6f + (float)r.NextDouble() * 0.4f; // 물방울 톡
            buf[i] = hiss * flutter + drop * noise * 0.8f;
            drop *= 0.985f;
        }
        var s = new float[n];
        for (int i = 0; i < n; i++) s[i] = buf[i];
        for (int i = 0; i < xf; i++)
            s[i] = Mathf.Lerp(buf[n + i], buf[i], i / (float)xf);
        float max = 0.001f;
        for (int i = 0; i < n; i++) max = Mathf.Max(max, Mathf.Abs(s[i]));
        float k = 0.7f / max;
        for (int i = 0; i < n; i++) s[i] *= k;
        var clip = AudioClip.Create("Rain", n, 1, rate, false);
        clip.SetData(s, 0);
        return clip;
    }

    // 12초짜리 바람. 앞뒤를 크로스페이드해서 반복해도 소리가 끊기지 않는다.
    static AudioClip MakeWind()
    {
        const int rate = 22050;
        const int n = rate * 12;
        const int xf = rate; // 1초 크로스페이드
        var buf = new float[n + xf];
        var r = new System.Random(99);
        float lo = 0f, mid = 0f;

        for (int i = 0; i < n + xf; i++)
        {
            float t = i / (float)rate;
            float noise = (float)r.NextDouble() * 2f - 1f;
            lo += (noise - lo) * 0.015f;
            mid += (noise - mid) * 0.10f;
            // 12초 주기의 세기 변화(돌풍). 주기가 12초라 이음매에서도 이어진다.
            float gust = 0.55f + 0.30f * Mathf.Sin(2f * Mathf.PI * t / 12f)
                       + 0.15f * Mathf.Sin(2f * Mathf.PI * t * 3f / 12f + 1.3f);
            buf[i] = (lo * 3.2f + (mid - lo) * 0.8f) * gust;
        }

        var s = new float[n];
        for (int i = 0; i < n; i++) s[i] = buf[i];
        for (int i = 0; i < xf; i++)
            s[i] = Mathf.Lerp(buf[n + i], buf[i], i / (float)xf);

        float max = 0.001f;
        for (int i = 0; i < n; i++) max = Mathf.Max(max, Mathf.Abs(s[i]));
        float k = 0.7f / max;
        for (int i = 0; i < n; i++) s[i] *= k;

        var clip = AudioClip.Create("Wind", n, 1, rate, false);
        clip.SetData(s, 0);
        return clip;
    }
}
