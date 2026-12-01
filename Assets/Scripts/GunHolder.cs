using System.Collections.Generic;
using UnityEngine;

// 무기를 가질 수 있는 플레이어. 탄은 무기마다 고정(소총 6, 권총 7), 재장전 없음.
// 무기는 Armory 규칙으로 지급된다: 술래는 판 시작에 랜덤 1개, 숨는 팀은 종이 6장을 모으면 전원 랜덤 1개.
// 로컬 플레이어는 좌클릭으로 쏜다(히트스캔). 수색 시간에만, 탄이 있을 때만.
public enum WeaponKind { None, Pistol, Rifle, Knife }

// 총소리: 맵 전체에서 들리고 방향이 있다. 거리에 따라 볼륨만 줄어든다(사거리로 끊기지 않음). 칼은 소리 없음.
public static class GunSound
{
    public const float MapWide = MatchRules.GunshotMapWide; // 총소리가 들리는 최대 거리. 값은 MatchRules에서 바꾼다
    public static float GunshotVolume = 1f; // 총소리 볼륨 (0~1, 1이 최대. 더 키우려면 아래 Layers를 늘린다)
    public static int Layers = 2;           // 같은 소리를 겹쳐 재생하는 수 (2겹이면 약 6dB 커짐)
    static AudioClip rifle, pistol;
    static AnimationCurve rolloff;

    public static void Play(Vector3 pos, WeaponKind kind)
    {
        if (kind != WeaponKind.Rifle && kind != WeaponKind.Pistol) return;
        if (rifle == null)
        {
            // 외부 녹음(Resources/Audio)이 있으면 쓰고, 없으면 코드로 만든 소리로 대신한다
            rifle = Resources.Load<AudioClip>("Audio/gunshot_rifle");
            pistol = Resources.Load<AudioClip>("Audio/gunshot_pistol");
            if (rifle == null) rifle = Make(0.35f, 14f, 1f);
            if (pistol == null) pistol = Make(0.28f, 18f, 0.9f);
        }
        if (rolloff == null) rolloff = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(MapWide * 0.2f, 0.55f), new Keyframe(MapWide, 0.2f));
        var go = new GameObject("Gunshot");
        go.transform.position = pos;
        var clip = kind == WeaponKind.Rifle ? rifle : pistol;
        for (int i = 0; i < Mathf.Max(1, Layers); i++) // 같은 소리를 겹쳐서 더 크게
        {
            var a = go.AddComponent<AudioSource>();
            a.clip = clip;
            a.spatialBlend = 1f; // 방향 있음
            a.rolloffMode = AudioRolloffMode.Custom;
            a.SetCustomCurve(AudioSourceCurveType.CustomRolloff, rolloff);
            a.minDistance = 6f;
            a.maxDistance = MapWide;
            a.volume = Mathf.Clamp01(GunshotVolume);
            a.Play();
        }
        Object.Destroy(go, clip.length + 0.2f);
    }

    static AudioClip Make(float len, float decay, float gain)
    {
        int rate = 22050, n = (int)(rate * len);
        var d = new float[n];
        var rng = new System.Random(3);
        float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / rate;
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp += (noise - lp) * 0.5f;
            float x = (lp + Mathf.Sin(2f * Mathf.PI * 90f * t) * 0.6f) * Mathf.Exp(-t * decay) * gain * 2.5f;
            d[i] = Mathf.Clamp(x / (1f + Mathf.Abs(x)) * 1.6f, -1f, 1f); // 부드럽게 눌러서(포화) 같은 최대 크기에서 훨씬 크게 들리게
        }
        var c = AudioClip.Create("Gunshot", n, 1, rate, false);
        c.SetData(d, 0);
        return c;
    }
}

[RequireComponent(typeof(Health))]
public class GunHolder : MonoBehaviour
{
    // 무기별 수치 (실제 특성에 맞춤). 팀과 상관없이 같은 무기는 같은 값.
    // 실제 값은 MatchRules에 있다 (서버가 정하는 규칙). 여기는 같은 값을 가리키기만 한다.
    public const int RifleRounds = MatchRules.RifleRounds;
    public const int PistolRounds = MatchRules.PistolRounds;
    public const float RifleDamage = MatchRules.RifleDamage;
    public const float PistolDamage = MatchRules.PistolDamage;
    public const float KnifeDamage = MatchRules.KnifeDamage;
    public const float RifleCooldown = MatchRules.RifleCooldown;
    public const float PistolCooldown = MatchRules.PistolCooldown;
    public const float KnifeCooldown = MatchRules.KnifeCooldown;
    public int MaxAmmo { get { return MatchRules.RoundsOf(Weapon); } }

    public static float DamageOf(WeaponKind k) { return MatchRules.DamageOf(k); }
    public static float CooldownOf(WeaponKind k) { return MatchRules.CooldownOf(k); }

    public bool HasGun { get; private set; }
    public int Ammo { get; private set; }
    public bool GotGunFromPaper { get; private set; } // 종이로 총을 받았는지 (사람당 한 번)
    public float GrantedAt { get; private set; } = -100f; // 총을 받은 시각 (안내 표시용)

    public event System.Action<GunHolder> Granted;

    public static readonly List<GunHolder> All = new List<GunHolder>();

    public const float RifleRange = MatchRules.RifleRange;
    public const float RifleSpreadDeg = MatchRules.RifleSpreadDeg;
    public const float PistolRange = MatchRules.PistolRange;
    public const float PistolSpreadDeg = MatchRules.PistolSpreadDeg;
    public const float KnifeRange = MatchRules.KnifeRange;

    public WeaponKind Weapon { get; private set; }
    public bool Escaped { get; set; } // 탈출에 성공한 사람: 이후 피해를 받지 않는다
    public bool GotStartWeapon { get; set; } // 판 시작 무기(술래)를 받았는지
    float nextFireAt; // 다음에 쏠 수 있는 시각 (연타 방지)
    public float LastShotAt { get; private set; } = -100f; // 마지막으로 쏜/휘두른 시각 (들고 있는 무기 연출용)

    public static string WeaponName(WeaponKind k)
    {
        switch (k) { case WeaponKind.Pistol: return Loc.T("Pistol", "권총"); case WeaponKind.Rifle: return Loc.T("Rifle", "소총"); case WeaponKind.Knife: return Loc.T("Knife", "칼"); }
        return "";
    }

    Health health;
    GameManager gm;
    float flashUntil, hitUntil;

    public bool IsSeeker { get { return health != null && health.team == Team.Seeker; } }
    public bool IsAlive { get { return health != null && !health.IsDead; } }

    void Awake() { health = GetComponent<Health>(); }
    void Start() { gm = FindFirstObjectByType<GameManager>(); }
    void OnEnable() { if (!All.Contains(this)) All.Add(this); }
    void OnDisable() { All.Remove(this); }

    void Update()
    {
        // 조작은 로컬 플레이어만.
        if (GetComponent<FirstPersonController>() == null) return;
        if (MainMenu.IsMenuOpen || !IsAlive) return;
        if (!Input.GetMouseButtonDown(0)) return;
        // 쏠 수 없는 이유를 화면에 알려 준다 (아무 반응이 없어 고장 난 것처럼 보이지 않게).
        // 쏠 수 있는지는 MatchRules.CheckFire가 판정한다. 여기서는 이유를 화면에 알려 주기만 한다.
        var phase = gm != null ? gm.CurrentPhase : GameManager.Phase.Waiting;
        switch (MatchRules.CheckFire(phase, HasGun, Weapon, Ammo, Time.unscaledTime, nextFireAt))
        {
            case MatchRules.FireBlock.NotSeeking: Say(Loc.T("You can only fire after the hunt begins", "수색이 시작된 뒤에 쏠 수 있다")); return;
            case MatchRules.FireBlock.NoWeapon: Say(IsSeeker ? Loc.T("No weapon", "무기가 없다") : Loc.T("No weapon: find the paper", "무기 없다: 종이를 찾아야 한다")); return;
            case MatchRules.FireBlock.NoAmmo: Say(Loc.T("Out of ammo", "탄이 없다")); return;
            case MatchRules.FireBlock.Cooldown: return; // 무기마다 정해진 간격이 지나야 다시 쏜다 (광클 방지)
        }
        if (Weapon != WeaponKind.Knife && !TryUseAmmo()) return;
        nextFireAt = Time.unscaledTime + CooldownOf(Weapon);
        Fire();
    }

    // 화면 가운데로 광선을 쏴 처음 맞은 상대 팀에게 한 발 피해를 준다.
    void Fire()
    {
        GunSound.Play(transform.position + Vector3.up, Weapon);
        LastShotAt = Time.unscaledTime;
        NetAvatars.NotifyShot(transform.position + Vector3.up, Weapon); // 멀티플레이: 다른 PC에도 총소리/총구 섬광이 나게 (네트워크 없으면 아무 일 없음)
        if (Weapon != WeaponKind.Knife) flashUntil = Time.unscaledTime + 0.06f; // 총구 화면 번쩍임은 총만 (칼은 없음)
        var cam = Camera.main;
        if (cam == null) return;
        float range = MatchRules.RangeOf(Weapon);
        Vector3 dirF = cam.transform.forward;
        if (Weapon == WeaponKind.Rifle) dirF = Spread(cam.transform, RifleSpreadDeg);
        else if (Weapon == WeaponKind.Pistol) dirF = Spread(cam.transform, PistolSpreadDeg);
        int n = Physics.RaycastNonAlloc(cam.transform.position, dirF, hitBuf, range, ~0, QueryTriggerInteraction.Ignore);
        lastRemote = null;
        var target = FirstTarget(n);
        if (target != null)
        {
            target.TakeDamage(DamageOf(Weapon), gameObject);
            hitUntil = Time.unscaledTime + 0.25f;
        }
        else if (lastRemote != null && OnRemoteHit != null
            && MatchRules.IsValidTarget(health.team, lastRemote.team, lastRemote.dead))
        {
            // 멀티플레이: 다른 PC의 플레이어를 맞췄다. 피해는 방장이 확인한 뒤 그 사람 PC가 받는다.
            OnRemoteHit(lastRemote.id, Weapon);
            hitUntil = Time.unscaledTime + 0.25f;
        }
    }

    // 멀티플레이 연결 지점(NetAvatars가 채운다). 네트워크를 안 켜면 null이라 아무 일도 안 일어난다.
    public static System.Action<int, WeaponKind> OnRemoteHit;
    RemoteHitProxy lastRemote;

    // 광선 결과 버퍼: 매번 새로 만들지 않고 재사용한다 (발사마다 쓰레기가 쌓이지 않게).
    static readonly RaycastHit[] hitBuf = new RaycastHit[32];
    static readonly System.Comparison<RaycastHit> byDistance = (a, b) => a.distance.CompareTo(b.distance);

    // 광선에 처음 막힌 곳이 상대 팀이면 그 Health를 돌려준다 (자기 몸은 통과, 아군/물체는 막고 피해 없음).
    Health FirstTarget(int count)
    {
        System.Array.Sort(hitBuf, 0, count, System.Collections.Generic.Comparer<RaycastHit>.Create(byDistance));
        for (int i = 0; i < count; i++)
        {
            var hit = hitBuf[i];
            if (hit.collider.transform.IsChildOf(transform)) continue; // 자기 몸은 통과
            var remote = hit.collider.GetComponentInParent<RemoteHitProxy>();
            if (remote != null) { lastRemote = remote; return null; } // 다른 PC 플레이어: Fire가 이어서 처리
            var target = hit.collider.GetComponentInParent<Health>();
            if (target != null && target != health && MatchRules.IsValidTarget(health.team, target.team, target.IsDead)) return target;
            return null; // 처음 막힌 곳에서 끝
        }
        return null;
    }

    static Vector3 Spread(Transform cam, float deg)
    {
        var q = Quaternion.AngleAxis(Random.Range(0f, 360f), cam.forward) * Quaternion.AngleAxis(Random.Range(0f, deg), cam.right);
        return q * cam.forward;
    }

    string sayText; float sayUntil;
    GUIStyle sayStyle;
    void Say(string t) { sayText = t; sayUntil = Time.unscaledTime + 2f; }

    // 조종 이전(G): 두 몸이 서로의 캐릭터가 가진 무기/탄/종이/탈출 상태를 맞바꾼다. 캐릭터가 무기를 그대로 들고 간다는 뜻이다.
    public void SwapStateWith(GunHolder o)
    {
        bool b; int i; float f; WeaponKind w;
        b = HasGun; HasGun = o.HasGun; o.HasGun = b;
        i = Ammo; Ammo = o.Ammo; o.Ammo = i;
        b = GotGunFromPaper; GotGunFromPaper = o.GotGunFromPaper; o.GotGunFromPaper = b;
        f = GrantedAt; GrantedAt = o.GrantedAt; o.GrantedAt = f;
        w = Weapon; Weapon = o.Weapon; o.Weapon = w;
        b = Escaped; Escaped = o.Escaped; o.Escaped = b;
        b = GotStartWeapon; GotStartWeapon = o.GotStartWeapon; o.GotStartWeapon = b;
        f = nextFireAt; nextFireAt = o.nextFireAt; o.nextFireAt = f;
        f = LastShotAt; LastShotAt = o.LastShotAt; o.LastShotAt = f;
    }

    // 테스트용 팀 전환 때 무기 상태를 새로 시작한다: 잡는 팀은 총 없음, 숨는 팀은 시작 무기를 다시 받는다.
    public void ResetForTeamSwitch()
    {
        HasGun = false; Ammo = 0; Weapon = WeaponKind.None;
        GotGunFromPaper = false; GotStartWeapon = false; Escaped = false;
        nextFireAt = 0f;
    }

    void OnGUI()
    {
        if (GetComponent<FirstPersonController>() == null) return;
        // 발사/휘두르기 대기 시간: 크로스헤어 아래에 작은 흰 바. 대기 시간 동안 줄어들고, 쏠 수 있으면 사라진다.
        if (HasGun && IsAlive && !MainMenu.IsMenuOpen && Event.current.type == EventType.Repaint && Time.unscaledTime < nextFireAt)
        {
            float total = Mathf.Max(0.05f, CooldownOf(Weapon));
            float left = Mathf.Clamp01((nextFireAt - Time.unscaledTime) / total);
            float sc = Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.5f);
            float w = 64f * sc, h = 3f * sc;
            float x = Screen.width / 2f - w / 2f, y = Screen.height / 2f + 22f * sc;
            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.25f);
            GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture);        // 바탕
            GUI.color = new Color(1f, 1f, 1f, 0.9f);
            GUI.DrawTexture(new Rect(x, y, w * left, h), Texture2D.whiteTexture); // 남은 대기 시간
            GUI.color = old;
        }
        if (Time.unscaledTime < sayUntil && !MainMenu.IsMenuOpen && Event.current.type == EventType.Repaint)
        {
            if (sayStyle == null) sayStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            var st = sayStyle;
            st.fontSize = Mathf.RoundToInt(24f * Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.5f));
            UiTheme.Toast(new Rect(0f, Screen.height * 0.7f, Screen.width, 40f * Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.5f)), sayText, st, UiTheme.Fade(sayUntil, 2f), Color.white); // 부드럽게 나타났다 사라짐
        }
        if (Time.unscaledTime < flashUntil)
        {
            var old = GUI.color;
            GUI.color = new Color(1f, 0.9f, 0.6f, 0.18f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;
        }
        if (Time.unscaledTime < hitUntil)
        {
            // 적중 표시: 가운데를 비운 X자 네 획. 시간이 지나며 서서히 사라진다.
            var old = GUI.color;
            var oldM = GUI.matrix;
            float t = Mathf.Clamp01((hitUntil - Time.unscaledTime) / 0.25f);
            float sc = Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.5f);
            var ctr = new Vector2(Screen.width / 2f, Screen.height / 2f);
            GUI.color = new Color(1f, 0.15f, 0.1f, 0.35f + 0.65f * t);
            float gap = (6f + 4f * (1f - t)) * sc, len = 9f * sc, th = 2f * sc;
            for (int k = 0; k < 4; k++)
            {
                GUI.matrix = oldM;
                GUIUtility.RotateAroundPivot(45f + 90f * k, ctr);
                GUI.DrawTexture(new Rect(ctr.x + gap, ctr.y - th * 0.5f, len, th), Texture2D.whiteTexture);
            }
            GUI.matrix = oldM;
            GUI.color = old;
        }
    }

    // 총을 지급한다. 이미 있으면 아무 일도 없다.
    public void Grant(bool fromPaper, WeaponKind kind = WeaponKind.Rifle)
    {
        if (HasGun) return;
        HasGun = true;
        Weapon = kind;
        Ammo = kind == WeaponKind.Knife ? 0 : MaxAmmo; // 칼은 탄이 없다
        nextFireAt = 0f;
        if (fromPaper) GotGunFromPaper = true;
        GrantedAt = Time.unscaledTime;
        if (Granted != null) Granted(this);
    }

    // 한 발 쓴다. 쏠 수 있으면 true. (쏘기 조각이 부른다)
    public bool TryUseAmmo()
    {
        if (!HasGun) return false;
        if (Weapon == WeaponKind.Knife) return true;
        if (Ammo <= 0) return false;
        Ammo--;
        return true;
    }
}
