using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Survivor
{
    /// <summary>
    /// 던전 서바이버: 탑다운 3D 생존 슈터.
    /// 씬에 아무것도 놓지 않아도 Play를 누르면 이 스크립트가 게임 전체(맵, 캐릭터, UI)를 코드로 만들어요.
    /// 캐릭터와 몬스터 모델은 Assets/Resources/Models 안의 FBX(블렌더 스크립트로 만든 것)를 쓰고,
    /// 파일이 없으면 기본 도형으로 대신 그려요.
    /// </summary>
    public class SurvivorGame : MonoBehaviour
    {
        // ===================== 밸런스 =====================
        float WinTime => StageTime(stage);    // 스테이지마다 버텨야 하는 시간

        // ---------- 스테이지 ----------
        // 지역 5개 × 스테이지 3개 = 15스테이지 (1-1 ~ 5-3)
        const int StageCount = 15;
        static readonly string[] AreaName = { "초원", "무덤", "동굴", "사막", "화산" };
        static readonly Color[] AreaColor = { Hex("#38b764"), Hex("#8b9bb4"), Hex("#41a6f6"), Hex("#ffcd75"), Hex("#e43b44") };
        static int Area(int s) => s / 3;
        static int Sub(int s) => s % 3;
        static string StageLabel(int s) => (Area(s) + 1) + "-" + (Sub(s) + 1);
        static string StageName(int s) => StageLabel(s) + " " + AreaName[Area(s)];
        static string StageDesc(int s) => Sub(s) == 2 ? "5분 해골왕, 7분 해골 기병, 10분 빨간 해골왕" : Sub(s) == 0 ? "보스가 2분 30초마다 나와요" : "보스가 2분마다 나와요";
        static float StageTime(int s) => Sub(s) == 0 ? 300f : Sub(s) == 1 ? 420f : 600f;       // x-3은 빨간 해골왕을 잡아야 클리어
        static float StageHp(int s) => 1f + Area(s) * 0.9f + Sub(s) * 0.25f;                   // 적 체력 배율
        static float StageDmg(int s) => 1f + Area(s) * 0.35f + Sub(s) * 0.1f;                  // 적 공격력 배율
        static float StageSpawn(int s) => Mathf.Max(0.6f, 1f - Area(s) * 0.06f - Sub(s) * 0.03f); // 출현 간격 배율
        static float StageGold(int s) => 1f + Area(s) * 0.6f + Sub(s) * 0.2f;                  // 골드 배율
        static float StageBoss(int s) => Sub(s) == 2 ? 300f : Sub(s) == 0 ? 150f : 120f;       // 보스 주기
        static float StageSky(int s) => 0f;
        static float StageClearBonus(int s) => 300f * (1 + Area(s)) * (1f + Sub(s) * 0.5f);
        static Color StageColor(int s) => AreaColor[Area(s)];
        bool BossStage => Sub(stage) == 2;   // x-3: 5분 해골왕(시간 멈춤) → 10분 빨간 해골왕
        int stage;          // 지금 고른 스테이지 (0, 1, 2)
        int stageCleared;   // 깬 스테이지 수 (이만큼 + 1 스테이지까지 열려요)
        readonly float[] stageBest = new float[StageCount];
        const float ArenaHalf = 38f;          // 맵 크기 (가운데에서 끝까지)
        const float BaseMoveSpeed = 5.5f;
        const float BaseMaxHp = 100f;
        const float BaseMagnet = 1f;          // 처음엔 아주 가까운 것만 끌어당겨요
        const int MaxEnemies = 220;
        const float BossEvery = 120f;         // 2분마다 보스
        const float ModelYaw = 0f;            // 블렌더 모델이 뒤를 보고 있으면 180으로 바꾸세요

        // ===================== 데이터 =====================
        class Enemy
        {
            public Transform tr, model;
            public int kind;
            public float hp, maxHp, speed, dmg, radius, xp;
            public float contactTimer, bladeTimer, punch, hop, slow, flash, atk = 2.5f;
            public int pattern;
            public float stun, burn, burnTick, burnDps;
            public int lastBlade = -1;
            public Renderer[] rends;
            public Material[][] orig;
            public bool flashing;
            public bool boss;
        }

        class Bullet { public Transform tr; public Vector3 dir; public float life, dmg, speed; public int pierce; public bool boom; public HashSet<Enemy> hit = new HashSet<Enemy>(); }
        class Pickup { public Transform tr; public float value; public bool coin; public bool pulled; public bool field; public Transform halo; public int tier; }
        class Floater { public TextMesh tm; public float life, maxLife; public Vector3 vel; public Color col; }
        class Fx { public Transform tr; public float life, maxLife; public Vector3 from, to; }
        class Fireball { public Transform tr; public Vector3 start, target; public float t, dmg, radius; }
        class Potion { public Transform tr; public Vector3 start, target; public float t; }
        class PoisonPool { public Transform tr; public Transform bubble; public Vector3 pos; public float radius, life, maxLife, tick, dmg; public bool slows, bomb, poison; public Color col; }
        readonly List<Potion> potions = new List<Potion>();
        readonly List<PoisonPool> pools = new List<PoisonPool>();
        float potionTimer, shieldCd, lastXpCost;
        // 검 조종술: 0 대기(주인공 곁), 1 추격, 2 귀환
        class FlySword { public Transform tr; public int mode; public Enemy target; public float wait; public int bounces; public HashSet<Enemy> pierced = new HashSet<Enemy>(); }
        readonly List<FlySword> swords = new List<FlySword>();
        static int SwordCount(int lv) => Mathf.Min(lv, AttackMax - 1);   // 레벨마다 1자루씩 (특성은 UpdateSwords에서)
        bool pendingReflect, finalBossDead, kingKilled;
        // 빨간 해골왕의 땅 가르기 검기
        class Slash { public Vector3 origin, dir; public float t, dmg, len; public Transform warn, wave; public bool hit, horse; }
        readonly List<Slash> slashes = new List<Slash>();
        Material warnMat;
        const float SlashWarn = 1.0f, SlashLen = 20f, GridLen = 34f, SlashSpeed = 26f, HorseSpeed = 22f, SlashWidth = 1.7f;
        // 보스 등장 연출
        float bossIntroT;
        const float BossIntroLen = 2.8f;
        Enemy bossIntroEnemy;
        GameObject introBars;
        TextMesh introName, introSub;
        Material flashMat;
        TextMesh skipLabel;
        Transform shieldFx;

        class UIButton
        {
            public Transform t;
            public Vector2 size;
            public Action click;
            public SpriteRenderer bg;
            public TextMesh label;
        }

        // 적 종류: 슬라임, 박쥐, 고블린, 해골, 해골 왕(보스)
        static readonly string[] EnemyModel = { "Slime", "Bat", "Goblin", "Skeleton", "SkeletonKing", "SkeletonKing", "SkeletonRider" };  // 5: 빨간 해골왕 (색만 다름), 6: 해골마 탄 스켈레톤 (엘리트)
        static readonly float[] EnemyHp = { 10, 8, 12, 22, 2000, 3900, 160 };
        static readonly float[] EnemySpeed = { 2.2f, 4.3f, 4.0f, 2.3f, 2.7f, 3.0f, 4.4f };
        static readonly float[] EnemyDmg = { 4, 4, 7, 11, 22, 30, 15 };
        static readonly float[] EnemyXp = { 1, 1, 2, 3, 40, 80, 12 };
        static readonly float[] EnemyRadius = { 0.55f, 0.45f, 0.5f, 0.5f, 1.4f, 1.7f, 0.9f };

        // 전투 중 레벨업 스킬
        // 0 마법 화살, 1 회전 칼날, 2 화염구, 3 번개, 4 공격력, 5 쿨타임, 6 이동 속도, 7 최대 체력, 8 자석, 9 독 포션, 10 무적 방패
        static readonly string[] SkillName = { "마법 화살", "회전 칼날", "화염구", "번개", "힘의 반지", "시간의 모래", "바람의 장화", "생명의 심장", "자석 목걸이", "독 포션", "무적 방패", "검 조종술" };
        static readonly string[] SkillDesc =
        {
            "가장 가까운 적에게 화살을 쏴요",
            "주변을 도는 칼날이 적을 베어요",
            "적에게 날아가 폭발해요",
            "하늘에서 번개가 떨어져요",
            "모든 공격 데미지 +15%",
            "모든 스킬 쿨타임 -8%",
            "이동 속도 +10%",
            "최대 체력 +20, 체력 회복",
            "경험치 끌어당기는 범위 +1.5칸",
            "가까운 적에게 포션을 던져 독 웅덩이를 만들어요",
            "공격을 한 번 막고 1초 무적",
            "떠다니는 검이 적을 쫓아가 베고 돌아와요",
        };
        static readonly Color[] SkillColor =
        {
            Hex("#73eff7"), Hex("#c0cbdc"), Hex("#ef7d57"), Hex("#ffcd75"),
            Hex("#e43b44"), Hex("#b55088"), Hex("#38b764"), Hex("#ff6b8b"), Hex("#41a6f6"), Hex("#8fdc4a"), Hex("#ffe9a0"), Hex("#9cdcff"),
        };
        // 5레벨(최대) 강화는 특성으로 바뀌어요
        static readonly string[] TraitName = { "속사", "칼날 폭풍", "유성우", "연쇄 번개", "광전사", "가속", "질풍", "재생의 심장", "블랙홀", "맹독", "반사 방패", "만검" };
        static readonly string[] TraitDesc =
        {
            "화살 발사 간격이 절반, 적 2마리 관통",
            "칼날 10개가 빨라졌다 느려졌다 하며 돌아요 (칼날 데미지는 조금 낮아져요)",
            "화염구를 한 번에 3개씩 던져요",
            "번개가 한 번에 12줄기 떨어져요",
            "체력이 절반 이하면 데미지 +50%",
            "모든 스킬 쿨타임 -20%",
            "이동 속도 +25%",
            "매초 최대 체력의 1%씩 회복",
            "끌어당기는 범위 +5칸",
            "독 데미지 2배, 웅덩이 위 적은 절반 속도",
            "막을 때 주변 적에게 큰 피해를 주고 밀쳐내요",
            "검 9자루가 빠르게 날며 지나가는 길의 모든 적을 찔러요",
        };
        static int SkillMaxOf(int skill) => IsAttackSkill(skill) ? AttackMax : skill == 5 ? 3 : SkillMax;   // 공격 기술 8레벨, 시간의 모래 3레벨, 나머지 5레벨
        static bool IsPassive(int skill) => skill >= 4 && skill <= 8;   // 패시브(힘의 반지~자석 목걸이)는 5레벨이 끝, 특성 없음
        // 공격 기술은 8레벨에 특성 A/B 중 하나를 골라요 (0 아직, 1 A, 2 B). 무적 방패는 5레벨에 특성 A 자동
        readonly int[] traitPick = new int[SkillName.Length];
        bool Trait(int skill) => !IsPassive(skill) && skillLv[skill] >= SkillMaxOf(skill) && (!IsAttackSkill(skill) || traitPick[skill] == 1);
        bool TraitB(int skill) => IsAttackSkill(skill) && skillLv[skill] >= SkillMaxOf(skill) && traitPick[skill] == 2;
        static readonly string[] TraitNameB = { "저격", "거대 칼날", "대폭발", "천둥", "", "", "", "", "", "독안개", "", "대검" };
        static readonly string[] TraitDescB =
        {
            "화살 1발, 데미지 3배, 적 5마리 관통",
            "칼날이 2배 크고 데미지 2배",
            "폭발 범위 2배, 데미지 1.5배",
            "번개 데미지 1.5배, 맞은 적 1초 기절",
            "", "", "", "", "",
            "웅덩이 크기 2배, 지속 시간 2배",
            "",
            "거대한 검 3자루, 데미지 3배, 맞으면 주변까지 베요",
        };
        bool TraitC(int skill) => IsAttackSkill(skill) && skillLv[skill] >= SkillMaxOf(skill) && traitPick[skill] == 3;
        static readonly string[] TraitNameC = { "확산", "흡혈 칼날", "불바다", "번개 사슬", "", "", "", "", "", "독 폭탄", "", "회오리 검" };
        static readonly string[] TraitDescC =
        {
            "8방향으로 화살을 한꺼번에 쏴요",
            "칼날로 벨 때마다 체력 1 회복",
            "폭발한 자리에 3초 동안 불바닥이 남아요",
            "번개가 주변 적 2마리에게 튕겨요",
            "", "", "", "", "",
            "웅덩이가 사라질 때 크게 폭발해요",
            "",
            "검이 3번 연달아 다른 적을 베고 돌아와요",
        };
        int traitPickSkill = -1;   // 특성 고르는 중인 기술
        static bool IsAttackSkill(int i) => i <= 3 || i == 9 || i == 11;
        const int SkillMax = 5;
        const int AttackMax = 8;   // 공격 기술 만렙 (만렙에 특성)

        // 영구 스킬트리 (골드로 강화, 게임이 끝나도 남아요)
        static readonly string[] TreeName =
        {
            "날카로운 칼날", "빠른 손", "치명 일격",
            "튼튼한 몸", "강철 피부", "재생",
            "바람 걸음", "자석", "황금 손", "지혜",
        };
        static readonly string[] TreeDesc =
        {
            "공격력 +10%", "쿨타임 -6%", "치명타 +5% (2배 피해)",
            "최대 체력 +10%", "받는 피해 -5%", "초당 체력 0.3 회복",
            "이동 속도 +5%", "시작 자석 범위 +0.5칸", "골드 획득 +15%", "경험치 획득 +10%",
        };
        static readonly int[] TreeMax = { 5, 5, 5, 5, 5, 5, 5, 5, 5, 5 };
        static readonly int[] TreeBaseCost = { 40, 60, 90, 40, 60, 90, 40, 60, 90, 120 };
        static readonly int[] TreeCol = { 0, 0, 0, 1, 1, 1, 2, 2, 2, 2 };   // 공격 / 방어 / 유틸
        static readonly int[] TreeRow = { 0, 1, 2, 0, 1, 2, 0, 1, 2, 3 };
        static readonly string[] TreeColName = { "공격", "방어", "유틸" };
        static readonly Color[] TreeColColor = { Hex("#e43b44"), Hex("#41a6f6"), Hex("#38b764") };

        enum State { Title, Tree, Stage, Gacha, Job, Playing, LevelUp, Paused, GameOver }
        bool MenuState() => state == State.Title || state == State.Tree || state == State.Stage || state == State.Gacha || state == State.Job;
        State state = State.Title;

        // ===================== 상태 =====================
        Camera cam;
        Transform uiRoot, topAnchor, bottomAnchor;
        float uiH = 8f, uiW = 4.6f;
        Font font;
        Material spriteMat;
        readonly Dictionary<Color, Material> mats = new Dictionary<Color, Material>();
        Shader litShader;

        Transform player, playerModel;
        float hp, maxHp, moveSpeed, magnet, dmgMul, cdMul, critChance, dmgTaken, regen;
        int level, kills;
        float xp, xpNeed, runTime, runGold, hurtFlash, invuln;
        int lastGained;
        bool reviveLeft;
        readonly int[] skillLv = new int[SkillName.Length];
        float arrowTimer, fireTimer, boltTimer, bladeAngle;
        readonly List<Transform> blades = new List<Transform>();
        float spawnTimer, nextBoss, gemTimer;
        bool won;

        readonly List<Enemy> enemies = new List<Enemy>();
        readonly List<Bullet> bullets = new List<Bullet>();
        readonly List<Pickup> pickups = new List<Pickup>();
        readonly List<Floater> floaters = new List<Floater>();
        readonly List<Fx> fxs = new List<Fx>();
        readonly List<Fireball> fireballs = new List<Fireball>();
        readonly Dictionary<string, GameObject> modelCache = new Dictionary<string, GameObject>();

        // 영구 데이터
        int bankGold;
        float bestTime;
        readonly int[] treeLv = new int[10];

        // 입력
        bool joyActive;
        Vector2 joyOrigin, joyNow;
        UIButton pressedButton;

        // UI
        readonly List<UIButton> buttons = new List<UIButton>();
        GameObject stageScreen;
        readonly UIButton[] stageBtn = new UIButton[StageCount];
        TextMesh stageInfo;
        GameObject titleScreen, treeScreen, hud, levelScreen, pauseScreen, overScreen, joyRoot;
        TextMesh titleBest, titleGold, treeGold, treeInfo;
        readonly UIButton[] treeBtn = new UIButton[10];
        SpriteRenderer xpFill, hpFill;
        TextMesh timerText, killText, goldText, levelText;
        readonly UIButton[] cardBtn = new UIButton[3];
        readonly TextMesh[] cardTitle = new TextMesh[3], cardDesc = new TextMesh[3], cardLv = new TextMesh[3];
        readonly SpriteRenderer[] cardIcon = new SpriteRenderer[3];
        readonly int[] cardSkill = new int[3];
        TextMesh overTitle, overStats;
        UIButton reviveBtn, nextStageBtn;
        SpriteRenderer joyBase, joyKnob, hurtVignette;

        // 소리 (코드로 만든 효과음)
        AudioSource audioSrc;
        AudioClip sndShoot, sndHit, sndPickup, sndLevel, sndHurt, sndBoom, sndCoin;
        float hitSoundCd;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ===================== 자동 시작 =====================
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindAnyObjectByType<SurvivorGame>() == null)
                new GameObject("SurvivorGame").AddComponent<SurvivorGame>();
        }

        void Start()
        {
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            try { font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
            if (font == null) { try { font = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { } }
#if UNITY_ANDROID && !UNITY_EDITOR
            // 폰에서는 한글 글꼴을 직접 골라요 (기본 글꼴엔 한글이 없어요)
            try
            {
                var names = Font.GetOSInstalledFontNames();
                var pick = new List<string>();
                foreach (var n in names)
                    if (n.Contains("CJK") || n.Contains("KR") || n.Contains("Korean") || n.Contains("SEC") || n.Contains("Samsung") || n.Contains("Droid Sans Fallback") || n.Contains("Noto Sans")) pick.Add(n);
                if (pick.Count > 0) { var osFont = Font.CreateDynamicFontFromOSFont(pick.ToArray(), 48); if (osFont != null) font = osFont; }
            }
            catch { }
#endif

            var litBase = Resources.Load<Material>("SurvivorMats/Lit");   // 빌드에 셰이더가 들어가게 재질 파일을 둬요
            litShader = litBase != null ? litBase.shader : Shader.Find("Universal Render Pipeline/Lit");
            if (litShader == null) litShader = Shader.Find("Standard");
            var ss = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
            if (ss == null) ss = Shader.Find("Sprites/Default");
            var spriteBase = Resources.Load<Material>("SurvivorMats/SpriteUnlit");
            if (spriteBase != null) spriteMat = new Material(spriteBase);
            else if (ss != null) spriteMat = new Material(ss);

            LoadMeta();
            SetupCamera();
            BuildWorld(Area(stage));
            BuildSounds();
            BuildUI();
            ShowTitle();
        }

        // ===================== 화면, 맵 만들기 =====================
        void SetupCamera()
        {
            cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
                go.AddComponent<AudioListener>();
            }
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Hex("#1a1c2c");
            cam.fieldOfView = 50f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 200f;
            cam.transform.position = new Vector3(0f, 15f, -10f);
            cam.transform.LookAt(Vector3.zero);
            audioSrc = cam.gameObject.AddComponent<AudioSource>();
            audioSrc.playOnAwake = false;

            // 조명
            var sun = FindAnyObjectByType<Light>();
            if (sun == null || sun.type != LightType.Directional) sun = new GameObject("Sun").AddComponent<Light>();
            var lightGo = sun.gameObject;
            sun.type = LightType.Directional;
            sun.intensity = 1.15f;
            sun.color = Hex("#fff4e0");
            sun.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Hex("#6a7590");
        }

        // ---------- 지역(초원·무덤·동굴·사막·화산)마다 다른 맵과 분위기 ----------
        // 시간이 지날수록 4단계 색으로 바뀌어요 (예: 초원은 낮 → 노을 → 밤)
        Light sunLight;
        readonly List<Transform> fireflies = new List<Transform>();
        readonly List<Vector3> fireflyHome = new List<Vector3>();
        static readonly Color[][] SkyCol =
        {
            new[] { Hex("#8fc9d9"), Hex("#e8a77a"), Hex("#2b2f55"), Hex("#141629") },   // 초원
            new[] { Hex("#6a6f8f"), Hex("#4a4470"), Hex("#2b2a4a"), Hex("#15142a") },   // 무덤
            new[] { Hex("#0c0f1a"), Hex("#0b0e18"), Hex("#0a0c16"), Hex("#080a12") },   // 동굴
            new[] { Hex("#9ed8f0"), Hex("#f0b070"), Hex("#6a4a7a"), Hex("#22203a") },   // 사막
            new[] { Hex("#5a2018"), Hex("#4a1812"), Hex("#36100c"), Hex("#220806") },   // 화산
        };
        static readonly Color[][] FogCol =
        {
            new[] { Hex("#9fd3c7"), Hex("#d9937a"), Hex("#30365e"), Hex("#161a30") },
            new[] { Hex("#7a7f99"), Hex("#55507a"), Hex("#2e2d50"), Hex("#17162e") },
            new[] { Hex("#161c2c"), Hex("#141a2a"), Hex("#121726"), Hex("#0e1220") },
            new[] { Hex("#f0dca0"), Hex("#e8a070"), Hex("#6a4a6a"), Hex("#2a2440") },
            new[] { Hex("#7a301c"), Hex("#6a2616"), Hex("#4a1a10"), Hex("#2e0e08") },
        };
        static readonly Color[][] SunCol =
        {
            new[] { Hex("#fff4e0"), Hex("#ffb070"), Hex("#8a9bff"), Hex("#6070c0") },
            new[] { Hex("#d0d8ff"), Hex("#b0a0ff"), Hex("#8a9bff"), Hex("#6070c0") },
            new[] { Hex("#8aa0ff"), Hex("#8a9cff"), Hex("#8098f0"), Hex("#7088e0") },
            new[] { Hex("#fff2d0"), Hex("#ffb060"), Hex("#a090ff"), Hex("#6070c0") },
            new[] { Hex("#ffb080"), Hex("#ff9060"), Hex("#ff7850"), Hex("#ff6040") },
        };
        static readonly Color[][] AmbCol =
        {
            new[] { Hex("#64758a"), Hex("#755e6c"), Hex("#555b8f"), Hex("#424a7c") },
            new[] { Hex("#5a6075"), Hex("#4d4a6a"), Hex("#424670"), Hex("#383e66") },
            new[] { Hex("#3e4a78"), Hex("#3b4672"), Hex("#38426c"), Hex("#343e66") },
            new[] { Hex("#8a8070"), Hex("#8a6a60"), Hex("#555a8f"), Hex("#424a7c") },
            new[] { Hex("#6a4040"), Hex("#634038"), Hex("#5a3832"), Hex("#50302a") },
        };
        static readonly float[][] SunPow =
        {
            new[] { 1.0f, 0.95f, 0.65f, 0.5f },
            new[] { 0.8f, 0.7f, 0.55f, 0.45f },
            new[] { 0.35f, 0.35f, 0.32f, 0.3f },
            new[] { 1.15f, 1.0f, 0.65f, 0.5f },
            new[] { 0.9f, 0.85f, 0.8f, 0.75f },
        };
        static readonly float[] FogStart = { 28f, 20f, 14f, 30f, 22f };
        static readonly float[] FogEnd = { 70f, 55f, 40f, 80f, 60f };
        static readonly Color[] MoteCol = { Hex("#ffe066"), Hex("#9fd0ff"), Hex("#73eff7"), Hex("#f0d090"), Hex("#ff8a3d") };
        int worldArea = -1;
        GameObject worldRoot;

        void ApplyAtmosphere(float t01)
        {
            int a = Mathf.Max(0, worldArea);
            float f = Mathf.Clamp01(t01) * 3f;
            int i = Mathf.Min(2, Mathf.FloorToInt(f));
            float k = Mathf.SmoothStep(0f, 1f, f - i);
            cam.backgroundColor = Color.Lerp(SkyCol[a][i], SkyCol[a][i + 1], k);
            RenderSettings.fogColor = Color.Lerp(FogCol[a][i], FogCol[a][i + 1], k);
            RenderSettings.ambientLight = Color.Lerp(AmbCol[a][i], AmbCol[a][i + 1], k);
            if (sunLight != null)
            {
                sunLight.color = Color.Lerp(SunCol[a][i], SunCol[a][i + 1], k);
                sunLight.intensity = Mathf.Lerp(SunPow[a][i], SunPow[a][i + 1], k);
                sunLight.transform.rotation = Quaternion.Euler(Mathf.Lerp(55f, 25f, t01), -35f + 40f * t01, 0f);
            }
            float glow = a == 2 || a == 4 ? 1f : Mathf.Clamp01((t01 - 0.25f) * 2f);   // 어두워질수록 반딧불이 밝아져요
            foreach (var ff in fireflies) ff.localScale = Vector3.one * (0.06f + 0.1f * glow);
        }

        void UpdateFireflies(float time)
        {
            for (int i = 0; i < fireflies.Count; i++)
            {
                Vector3 h = fireflyHome[i];
                if (worldArea == 4 || worldArea == 3)
                {
                    // 화산 불씨, 사막 모래먼지: 위로(옆으로) 흘러가요
                    float up = Mathf.Repeat(time * (worldArea == 4 ? 0.9f : 0.3f) + i * 0.37f, 4f);
                    fireflies[i].position = h + new Vector3(Mathf.Sin(time * 0.8f + i) * 0.6f + (worldArea == 3 ? up * 1.5f : 0f), worldArea == 4 ? up : 0.5f + Mathf.Sin(time + i) * 0.3f, 0f);
                }
                else fireflies[i].position = h + new Vector3(Mathf.Sin(time * 0.7f + i) * 1.2f, Mathf.Sin(time * 1.3f + i * 2.1f) * 0.4f, Mathf.Cos(time * 0.6f + i * 1.7f) * 1.2f);
            }
        }

        Transform Deco(string name, Transform parent, Vector3 pos, float scale, float yaw)
        {
            var t = MakeModel(name, parent);
            t.localPosition = pos;
            t.localScale = Vector3.one * scale;
            t.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return t;
        }

        Material GlowMat(Color c, float power)
        {
            var m = new Material(litShader) { color = c };
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", c * power);
            return m;
        }

        void NoShadow(Transform t) { foreach (var r in t.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = ShadowCastingMode.Off; }

        // 지역 전용 소품 (도형으로 만들어요)
        Transform Gravestone(Transform parent, Vector3 pos, float yaw, System.Random rnd)
        {
            var g = new GameObject("Grave").transform;
            g.SetParent(parent, false);
            g.localPosition = pos;
            g.localRotation = Quaternion.Euler((float)rnd.NextDouble() * 10f - 5f, yaw, (float)rnd.NextDouble() * 10f - 5f);
            if (rnd.NextDouble() < 0.6)
            {
                Prim(PrimitiveType.Cube, g, new Vector3(0f, 0.55f, 0f), new Vector3(0.75f, 1.1f, 0.22f), Hex("#8b9bb4"));
                Prim(PrimitiveType.Cylinder, g, new Vector3(0f, 1.1f, 0f), new Vector3(0.75f, 0.11f, 0.75f), Hex("#8b9bb4")).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                Prim(PrimitiveType.Cube, g, new Vector3(0f, 0.7f, -0.12f), new Vector3(0.35f, 0.06f, 0.02f), Hex("#5a6988"));
            }
            else
            {
                Prim(PrimitiveType.Cube, g, new Vector3(0f, 0.6f, 0f), new Vector3(0.16f, 1.2f, 0.16f), Hex("#73839b"));
                Prim(PrimitiveType.Cube, g, new Vector3(0f, 0.85f, 0f), new Vector3(0.7f, 0.16f, 0.16f), Hex("#73839b"));
            }
            Prim(PrimitiveType.Cube, g, new Vector3(0f, 0.03f, -0.6f), new Vector3(0.8f, 0.06f, 1.1f), Hex("#4a3a30"));   // 흙무덤
            return g;
        }

        Transform Cactus(Transform parent, Vector3 pos, float s, System.Random rnd)
        {
            var g = new GameObject("Cactus").transform;
            g.SetParent(parent, false);
            g.localPosition = pos;
            g.localScale = Vector3.one * s;
            Color c = Hex("#4f9a4a");
            Prim(PrimitiveType.Capsule, g, new Vector3(0f, 1.2f, 0f), new Vector3(0.55f, 1.2f, 0.55f), c);
            if (rnd.NextDouble() < 0.8)
            {
                Prim(PrimitiveType.Capsule, g, new Vector3(0.45f, 1.3f, 0f), new Vector3(0.32f, 0.45f, 0.32f), c);
                Prim(PrimitiveType.Capsule, g, new Vector3(0.6f, 1.7f, 0f), new Vector3(0.3f, 0.5f, 0.3f), c);
            }
            if (rnd.NextDouble() < 0.6)
            {
                Prim(PrimitiveType.Capsule, g, new Vector3(-0.45f, 1.0f, 0f), new Vector3(0.3f, 0.4f, 0.3f), c);
                Prim(PrimitiveType.Capsule, g, new Vector3(-0.6f, 1.35f, 0f), new Vector3(0.28f, 0.45f, 0.28f), c);
            }
            if (rnd.NextDouble() < 0.5) Prim(PrimitiveType.Sphere, g, new Vector3(0f, 2.45f, 0f), new Vector3(0.3f, 0.2f, 0.3f), Hex("#ff6b8b"));
            return g;
        }

        Transform Crystal(Transform parent, Vector3 pos, float s, Color c, System.Random rnd)
        {
            var g = new GameObject("Crystal").transform;
            g.SetParent(parent, false);
            g.localPosition = pos;
            g.localScale = Vector3.one * s;
            var mat = GlowMat(c, 1.6f);
            int n = 2 + rnd.Next(3);
            for (int i = 0; i < n; i++)
            {
                var p = Prim(PrimitiveType.Cube, g, new Vector3((float)rnd.NextDouble() - 0.5f, 0.5f, (float)rnd.NextDouble() - 0.5f), new Vector3(0.28f, 1f + (float)rnd.NextDouble(), 0.28f), c);
                p.transform.localRotation = Quaternion.Euler((float)rnd.NextDouble() * 40f - 20f, (float)rnd.NextDouble() * 90f, (float)rnd.NextDouble() * 40f - 20f);
                p.GetComponent<Renderer>().sharedMaterial = mat;
            }
            return g;
        }

        Transform Stalagmite(Transform parent, Vector3 pos, float s)
        {
            var g = new GameObject("Stalagmite").transform;
            g.SetParent(parent, false);
            g.localPosition = pos;
            g.localScale = Vector3.one * s;
            var c = Prim(PrimitiveType.Cylinder, g, new Vector3(0f, 0.8f, 0f), new Vector3(0.7f, 0.8f, 0.7f), Hex("#4a5068"));
            Prim(PrimitiveType.Capsule, g, new Vector3(0f, 1.9f, 0f), new Vector3(0.45f, 0.9f, 0.45f), Hex("#566080"));
            return g;
        }

        Transform Bones(Transform parent, Vector3 pos, float yaw)
        {
            var g = new GameObject("Bones").transform;
            g.SetParent(parent, false);
            g.localPosition = pos;
            g.localRotation = Quaternion.Euler(0f, yaw, 0f);
            Prim(PrimitiveType.Sphere, g, new Vector3(0f, 0.18f, 0f), new Vector3(0.36f, 0.32f, 0.4f), Hex("#e8e4d8"));
            Prim(PrimitiveType.Cube, g, new Vector3(0.45f, 0.06f, 0.1f), new Vector3(0.6f, 0.08f, 0.08f), Hex("#d6d0c0")).transform.localRotation = Quaternion.Euler(0f, 30f, 0f);
            Prim(PrimitiveType.Cube, g, new Vector3(-0.3f, 0.06f, -0.35f), new Vector3(0.5f, 0.08f, 0.08f), Hex("#d6d0c0")).transform.localRotation = Quaternion.Euler(0f, -50f, 0f);
            return g;
        }

        Transform LavaPool(Transform parent, Vector3 pos, float r)
        {
            var g = new GameObject("Lava").transform;
            g.SetParent(parent, false);
            g.localPosition = pos;
            var rim = Prim(PrimitiveType.Cylinder, g, new Vector3(0f, 0.02f, 0f), new Vector3(r * 2.3f, 0.03f, r * 2.3f), Hex("#2a1a18"));
            var lava = Prim(PrimitiveType.Cylinder, g, new Vector3(0f, 0.04f, 0f), new Vector3(r * 2f, 0.03f, r * 2f), Hex("#ff6a20"));
            lava.GetComponent<Renderer>().sharedMaterial = GlowMat(Hex("#ff6a20"), 2.2f);
            NoShadow(g);
            return g;
        }

        Transform Tinted(Transform t, Color c) { TintModel(t, c); return t; }

        void BuildWorld(int area)
        {
            if (worldArea == area && worldRoot != null) return;
            worldArea = area;
            if (worldRoot != null) Destroy(worldRoot);
            fireflies.Clear();
            fireflyHome.Clear();
            worldRoot = new GameObject("World");
            var world = worldRoot.transform;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = FogStart[area];
            RenderSettings.fogEndDistance = FogEnd[area];

            Color[][] groundShades =
            {
                new[] { Hex("#2f6a35"), Hex("#336f38"), Hex("#36743a"), Hex("#3a793d"), Hex("#3d7d3f") },   // 초원
                new[] { Hex("#2c3a32"), Hex("#303e35"), Hex("#344238"), Hex("#2a3530"), Hex("#38463b") },   // 무덤
                new[] { Hex("#262a36"), Hex("#2a2e3a"), Hex("#2e323f"), Hex("#232733"), Hex("#313645") },   // 동굴
                new[] { Hex("#d2a764"), Hex("#d8ae6a"), Hex("#ccA05e"), Hex("#deb672"), Hex("#c99c5a") },   // 사막
                new[] { Hex("#2a2224"), Hex("#2e2527"), Hex("#33292a"), Hex("#261f21"), Hex("#3a2c2a") },   // 화산
            };
            Color[] pathCol = { Hex("#8a6f4f"), Hex("#5a4a3e"), Hex("#3a3f52"), Hex("#e8c98a"), Hex("#4a2018") };
            var shades = groundShades[area];

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.SetParent(world);
            ground.transform.localScale = new Vector3(ArenaHalf * 0.4f, 1f, ArenaHalf * 0.4f);
            ground.GetComponent<Renderer>().sharedMaterial = Mat(shades[0]);
            Destroy(ground.GetComponent<Collider>());
            var rnd = new System.Random(3 + area * 17);
            for (int x = -10; x <= 10; x++)
                for (int z = -10; z <= 10; z++)
                {
                    float n = Mathf.PerlinNoise(x * 0.23f + 5f + area * 3f, z * 0.23f + 9f);
                    var col = shades[Mathf.Clamp(Mathf.FloorToInt(n * shades.Length), 0, shades.Length - 1)];
                    var tile = Prim(PrimitiveType.Cube, world, new Vector3(x * 4f, 0.005f, z * 4f), new Vector3(4.02f, 0.01f, 4.02f), col);
                    tile.name = "Tile";
                    tile.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                }
            // 길
            for (int i = 0; i < 40; i++)
            {
                float d = i * 1.1f;
                var pth = Prim(PrimitiveType.Cylinder, world, new Vector3(Mathf.Sin(d * 0.15f + area) * 4f + d * 0.3f, 0.015f, d - 4f), new Vector3(2.2f, 0.01f, 2.2f), pathCol[area]);
                pth.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            }

            float Rand(float lo, float hi) => lo + (float)rnd.NextDouble() * (hi - lo);
            Vector3 RandIn(float r) => new Vector3(Rand(-r, r), 0f, Rand(-r, r));
            Vector3 Inner() { for (int tries = 0; tries < 20; tries++) { var p = RandIn(ArenaHalf - 2f); if (p.magnitude >= 7f) return p; } return new Vector3(ArenaHalf - 3f, 0f, 0f); }

            Color sand = new Color(1.25f, 1.05f, 0.75f), burnt = new Color(0.35f, 0.3f, 0.3f), mossDark = new Color(0.7f, 0.8f, 0.75f);
            // 맵 안 큰 소품
            for (int i = 0; i < 60; i++)
            {
                var p = Inner();
                float yaw = Rand(0f, 360f);
                double r = rnd.NextDouble();
                switch (area)
                {
                    case 0:
                    {
                        string[] big = { "TreeRound", "TreeDead", "Rock", "Rock", "RockBig", "Bush", "Bush", "Bush", "Stump", "Log", "Ruin" };
                        string n = big[rnd.Next(big.Length)];
                        Deco(n, world, p, n.StartsWith("Tree") ? Rand(0.65f, 0.85f) : Rand(0.8f, 1.3f), yaw);
                        break;
                    }
                    case 1:
                        if (r < 0.45) Gravestone(world, p, yaw, rnd);
                        else if (r < 0.6) Tinted(Deco("TreeDead", world, p, Rand(0.7f, 0.95f), yaw), mossDark);
                        else if (r < 0.75) Deco("Rock", world, p, Rand(0.8f, 1.2f), yaw);
                        else if (r < 0.87) Deco("Ruin", world, p, Rand(0.8f, 1.1f), yaw);
                        else Bones(world, p, yaw);
                        break;
                    case 2:
                        if (r < 0.3) Crystal(world, p, Rand(0.8f, 1.4f), rnd.NextDouble() < 0.5 ? Hex("#73eff7") : Hex("#c08fff"), rnd);
                        else if (r < 0.55) Stalagmite(world, p, Rand(0.7f, 1.3f));
                        else if (r < 0.8) Tinted(Deco(r < 0.7 ? "Rock" : "RockBig", world, p, Rand(0.8f, 1.3f), yaw), new Color(0.7f, 0.72f, 0.85f));
                        else Deco("Mushrooms", world, p, Rand(1f, 1.6f), yaw);
                        break;
                    case 3:
                        if (r < 0.35) Cactus(world, p, Rand(0.8f, 1.2f), rnd);
                        else if (r < 0.6) Tinted(Deco(r < 0.5 ? "Rock" : "RockBig", world, p, Rand(0.8f, 1.3f), yaw), sand);
                        else if (r < 0.75) Tinted(Deco("TreeDead", world, p, Rand(0.65f, 0.85f), yaw), new Color(1.2f, 1.1f, 0.9f));
                        else if (r < 0.88) Bones(world, p, yaw);
                        else Deco("Ruin", world, p, Rand(0.8f, 1.1f), yaw);
                        break;
                    default:
                        if (r < 0.3) LavaPool(world, p, Rand(0.9f, 1.8f));
                        else if (r < 0.65) Tinted(Deco(r < 0.5 ? "Rock" : "RockBig", world, p, Rand(0.8f, 1.4f), yaw), burnt);
                        else if (r < 0.85) Tinted(Deco("TreeDead", world, p, Rand(0.65f, 0.9f), yaw), new Color(0.25f, 0.2f, 0.2f));
                        else Bones(world, p, yaw);
                        break;
                }
            }
            // 바닥 장식
            for (int i = 0; i < 140; i++)
            {
                var pos = RandIn(ArenaHalf);
                float yaw = Rand(0f, 360f);
                Transform t = null;
                double r = rnd.NextDouble();
                switch (area)
                {
                    case 0: { string[] small = { "Grass", "Grass", "Grass", "Flowers", "Mushrooms" }; t = Deco(small[rnd.Next(small.Length)], world, pos, Rand(0.8f, 1.4f), yaw); break; }
                    case 1: t = r < 0.7 ? Tinted(Deco("Grass", world, pos, Rand(0.8f, 1.3f), yaw), mossDark) : Deco("Mushrooms", world, pos, Rand(0.7f, 1.1f), yaw); break;
                    case 2: if (r < 0.15) t = Crystal(world, pos, Rand(0.3f, 0.5f), Hex("#73eff7"), rnd); else if (r < 0.5) t = Tinted(Deco("Rock", world, pos, Rand(0.2f, 0.35f), yaw), new Color(0.7f, 0.72f, 0.85f)); break;
                    case 3: if (r < 0.5) t = Tinted(Deco("Grass", world, pos, Rand(0.6f, 1.0f), yaw), new Color(1.6f, 1.3f, 0.5f)); else if (r < 0.65) t = Tinted(Deco("Rock", world, pos, Rand(0.2f, 0.35f), yaw), sand); break;
                    default: if (r < 0.2) t = LavaPool(world, pos, Rand(0.3f, 0.6f)); else if (r < 0.55) t = Tinted(Deco("Rock", world, pos, Rand(0.2f, 0.35f), yaw), burnt); break;
                }
                if (t != null) NoShadow(t);
            }
            // 맵 바깥 벽
            for (int ring = 0; ring < 3; ring++)
            {
                float dist = ArenaHalf + 2.5f + ring * 3.5f;
                int count = 46 + ring * 6;
                for (int i = 0; i < count; i++)
                {
                    float side = i / (float)count * 4f;
                    int sIdx = Mathf.FloorToInt(side);
                    float u = (side - sIdx) * 2f - 1f;
                    float along = u * dist + Rand(-1.2f, 1.2f);
                    Vector3 p = sIdx == 0 ? new Vector3(along, 0f, dist) : sIdx == 1 ? new Vector3(dist, 0f, -along)
                              : sIdx == 2 ? new Vector3(-along, 0f, -dist) : new Vector3(-dist, 0f, along);
                    p += new Vector3(Rand(-1f, 1f), 0f, Rand(-1f, 1f));
                    float yaw = Rand(0f, 360f);
                    switch (area)
                    {
                        case 0: Deco(rnd.NextDouble() < 0.55 ? "TreePine" : "TreeRound", world, p, Rand(1.2f, 1.9f), yaw); break;
                        case 1: Tinted(Deco(rnd.NextDouble() < 0.5 ? "TreeDead" : "TreePine", world, p, Rand(1.3f, 2.0f), yaw), new Color(0.55f, 0.6f, 0.7f)); break;
                        case 2: Tinted(Deco("RockBig", world, p, Rand(2.2f, 3.4f), yaw), new Color(0.6f, 0.62f, 0.78f)); break;
                        case 3: if (rnd.NextDouble() < 0.7) Tinted(Deco("RockBig", world, p, Rand(2.0f, 3.2f), yaw), sand); else Cactus(world, p, Rand(1.3f, 1.8f), rnd); break;
                        default: Tinted(Deco("RockBig", world, p, Rand(2.2f, 3.4f), yaw), burnt); break;
                    }
                }
            }
            // 떠다니는 빛 (반딧불 · 혼불 · 수정 빛 · 모래먼지 · 불씨)
            var ffMat = GlowMat(MoteCol[area], area == 3 ? 0.6f : 3f);
            for (int i = 0; i < 40; i++)
            {
                var ff = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(ff.GetComponent<Collider>());
                ff.transform.SetParent(world);
                ff.GetComponent<Renderer>().sharedMaterial = ffMat;
                ff.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                var home = RandIn(ArenaHalf) + Vector3.up * Rand(0.8f, 2.5f);
                if (area == 4 || area == 3) home.y = 0.1f;
                fireflies.Add(ff.transform);
                fireflyHome.Add(home);
            }
            if (sunLight == null) sunLight = FindAnyObjectByType<Light>();
            ApplyAtmosphere(0f);
        }

        GameObject Prim(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Color col)
        {
            var go = GameObject.CreatePrimitive(type);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = Mat(col);
            var c = go.GetComponent<Collider>();
            if (c != null) Destroy(c);
            return go;
        }

        Material Mat(Color col)
        {
            if (mats.TryGetValue(col, out var m)) return m;
            m = new Material(litShader) { color = col };
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.15f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.15f);
            mats[col] = m;
            return m;
        }

        // 블렌더 모델(FBX)이 있으면 그걸, 없으면 기본 도형으로 만든 모델을 돌려줘요
        Transform MakeModel(string name, Transform parent)
        {
            var holder = new GameObject(name + "Model").transform;
            holder.SetParent(parent, false);
            if (!modelCache.TryGetValue(name, out var prefab))
            {
                prefab = Resources.Load<GameObject>("Models/" + name);
                modelCache[name] = prefab;
            }
            if (prefab != null)
            {
                var inst = Instantiate(prefab, holder);
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.Euler(0f, ModelYaw, 0f);
                foreach (var col in inst.GetComponentsInChildren<Collider>()) Destroy(col);
                return holder;
            }

            // 기본 도형 모델 (블렌더 모델이 아직 없을 때)
            switch (name)
            {
                case "Hero":
                    Prim(PrimitiveType.Capsule, holder, new Vector3(0, 0.65f, 0), new Vector3(0.65f, 0.55f, 0.55f), Hex("#3b5dc9"));
                    Prim(PrimitiveType.Sphere, holder, new Vector3(0, 1.45f, 0), Vector3.one * 0.55f, Hex("#f4c39a"));
                    Prim(PrimitiveType.Sphere, holder, new Vector3(0, 1.6f, -0.02f), new Vector3(0.6f, 0.35f, 0.6f), Hex("#94b0c2"));
                    Prim(PrimitiveType.Cube, holder, new Vector3(0.45f, 0.9f, 0.35f), new Vector3(0.1f, 0.1f, 0.9f), Hex("#f4f4f4"));
                    Prim(PrimitiveType.Cube, holder, new Vector3(-0.1f, 1.48f, 0.26f), new Vector3(0.07f, 0.1f, 0.04f), Hex("#1a1c2c"));
                    Prim(PrimitiveType.Cube, holder, new Vector3(0.1f, 1.48f, 0.26f), new Vector3(0.07f, 0.1f, 0.04f), Hex("#1a1c2c"));
                    break;
                case "Slime":
                    Prim(PrimitiveType.Sphere, holder, new Vector3(0, 0.38f, 0), new Vector3(1f, 0.75f, 1f), Hex("#38b764"));
                    Prim(PrimitiveType.Sphere, holder, new Vector3(-0.18f, 0.5f, 0.42f), Vector3.one * 0.14f, Hex("#1a1c2c"));
                    Prim(PrimitiveType.Sphere, holder, new Vector3(0.18f, 0.5f, 0.42f), Vector3.one * 0.14f, Hex("#1a1c2c"));
                    break;
                case "Bat":
                    Prim(PrimitiveType.Sphere, holder, new Vector3(0, 1.1f, 0), Vector3.one * 0.55f, Hex("#5d275d"));
                    Prim(PrimitiveType.Cube, holder, new Vector3(-0.5f, 1.15f, 0), new Vector3(0.7f, 0.06f, 0.4f), Hex("#333c57"));
                    Prim(PrimitiveType.Cube, holder, new Vector3(0.5f, 1.15f, 0), new Vector3(0.7f, 0.06f, 0.4f), Hex("#333c57"));
                    Prim(PrimitiveType.Sphere, holder, new Vector3(-0.1f, 1.18f, 0.24f), Vector3.one * 0.09f, Hex("#e43b44"));
                    Prim(PrimitiveType.Sphere, holder, new Vector3(0.1f, 1.18f, 0.24f), Vector3.one * 0.09f, Hex("#e43b44"));
                    break;
                case "Goblin":
                    Prim(PrimitiveType.Capsule, holder, new Vector3(0, 0.5f, 0), new Vector3(0.55f, 0.45f, 0.5f), Hex("#6b4a3a"));
                    Prim(PrimitiveType.Sphere, holder, new Vector3(0, 1.15f, 0), Vector3.one * 0.55f, Hex("#38b764"));
                    Prim(PrimitiveType.Cube, holder, new Vector3(-0.38f, 1.25f, 0), new Vector3(0.3f, 0.08f, 0.12f), Hex("#38b764"));
                    Prim(PrimitiveType.Cube, holder, new Vector3(0.38f, 1.25f, 0), new Vector3(0.3f, 0.08f, 0.12f), Hex("#38b764"));
                    Prim(PrimitiveType.Sphere, holder, new Vector3(-0.12f, 1.2f, 0.24f), Vector3.one * 0.1f, Hex("#ffcd75"));
                    Prim(PrimitiveType.Sphere, holder, new Vector3(0.12f, 1.2f, 0.24f), Vector3.one * 0.1f, Hex("#ffcd75"));
                    break;
                case "TreeRound": case "TreePine": case "TreeDead":
                    Prim(PrimitiveType.Cylinder, holder, new Vector3(0, 0.6f, 0), new Vector3(0.35f, 0.6f, 0.35f), Hex("#6b4a3a"));
                    Prim(PrimitiveType.Sphere, holder, new Vector3(0, 1.8f, 0), new Vector3(1.7f, 1.5f, 1.7f), Hex("#257179"));
                    break;
                case "Rock": case "RockBig": case "Ruin": case "Stump": case "Log":
                    Prim(PrimitiveType.Cube, holder, new Vector3(0, 0.3f, 0), new Vector3(1.2f, 0.6f, 1f), Hex("#94b0c2"));
                    break;
                case "Bush":
                    Prim(PrimitiveType.Sphere, holder, new Vector3(0, 0.35f, 0), new Vector3(1.1f, 0.8f, 1.1f), Hex("#38b764"));
                    break;
                case "SkeletonHorse":
                    Prim(PrimitiveType.Capsule, holder, new Vector3(0, 1.15f, 0), new Vector3(0.6f, 0.75f, 0.6f), Hex("#e8e4d8")).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    Prim(PrimitiveType.Cube, holder, new Vector3(0, 1.75f, 0.95f), new Vector3(0.32f, 0.38f, 0.75f), Hex("#e8e4d8")).transform.localRotation = Quaternion.Euler(-35f, 0f, 0f);
                    Prim(PrimitiveType.Cube, holder, new Vector3(-0.1f, 1.9f, 1.15f), new Vector3(0.08f, 0.08f, 0.08f), Hex("#ff2d2d"));
                    Prim(PrimitiveType.Cube, holder, new Vector3(0.1f, 1.9f, 1.15f), new Vector3(0.08f, 0.08f, 0.08f), Hex("#ff2d2d"));
                    foreach (var lp in new[] { new Vector3(-0.22f, 0.45f, 0.55f), new Vector3(0.22f, 0.45f, 0.55f), new Vector3(-0.22f, 0.45f, -0.55f), new Vector3(0.22f, 0.45f, -0.55f) })
                        Prim(PrimitiveType.Cube, holder, lp, new Vector3(0.12f, 0.9f, 0.12f), Hex("#d6d0c0"));
                    Prim(PrimitiveType.Cube, holder, new Vector3(0, 2.0f, 0.35f), new Vector3(0.12f, 0.5f, 0.6f), Hex("#7b3fb0"));
                    break;
                case "Grass": case "Flowers": case "Mushrooms":
                    break;
                default: // Skeleton, SkeletonKing
                    bool king = name == "SkeletonKing";
                    Prim(PrimitiveType.Capsule, holder, new Vector3(0, 0.6f, 0), new Vector3(0.45f, 0.55f, 0.35f), Hex("#e8e4d8"));
                    Prim(PrimitiveType.Sphere, holder, new Vector3(0, 1.4f, 0), Vector3.one * 0.5f, Hex("#f4f4f4"));
                    Prim(PrimitiveType.Cube, holder, new Vector3(-0.1f, 1.42f, 0.22f), new Vector3(0.1f, 0.1f, 0.05f), king ? Hex("#e43b44") : Hex("#1a1c2c"));
                    Prim(PrimitiveType.Cube, holder, new Vector3(0.1f, 1.42f, 0.22f), new Vector3(0.1f, 0.1f, 0.05f), king ? Hex("#e43b44") : Hex("#1a1c2c"));
                    if (king) Prim(PrimitiveType.Cylinder, holder, new Vector3(0, 1.72f, 0), new Vector3(0.45f, 0.1f, 0.45f), Hex("#ffcd75"));
                    break;
            }
            return holder;
        }

        // ===================== 효과음 (코드로 만든 짧은 소리) =====================
        // ===================== 배경 음악 =====================
        // 곡을 코드로 직접 만들어요 (베이스 + 아르페지오 + 멜로디 + 드럼). 0~4: 지역, 5: 타이틀, 6: 보스
        AudioSource bgmSrc;
        readonly Dictionary<int, AudioClip> bgmClips = new Dictionary<int, AudioClip>();
        int bgmNow = -1, bgmWant = -1;
        const float BgmVolume = 0.32f;
        bool musicOn = true;

        void UpdateMusic(float dt)
        {
            if (bgmSrc == null)
            {
                bgmSrc = cam.gameObject.AddComponent<AudioSource>();
                bgmSrc.loop = true;
                bgmSrc.playOnAwake = false;
                bgmSrc.volume = 0f;
            }
            int want = MenuState() ? 5 : state == State.GameOver ? -1 : AnyBossAlive() ? 6 : Area(stage);
            if (!musicOn) want = -1;
            bgmWant = want;
            if (bgmNow != bgmWant)
            {
                bgmSrc.volume = Mathf.MoveTowards(bgmSrc.volume, 0f, dt * 1.2f);   // 바꿀 땐 살짝 줄였다가
                if (bgmSrc.volume <= 0.001f)
                {
                    bgmNow = bgmWant;
                    if (bgmNow < 0) bgmSrc.Stop();
                    else { bgmSrc.clip = GetSong(bgmNow); bgmSrc.Play(); }
                }
            }
            else if (bgmNow >= 0)
            {
                float target = BgmVolume * (state == State.Paused || state == State.LevelUp ? 0.5f : 1f);
                bgmSrc.volume = Mathf.MoveTowards(bgmSrc.volume, target, dt * 0.8f);
            }
        }

        bool AnyBossAlive()
        {
            if (state != State.Playing && state != State.LevelUp && state != State.Paused) return false;
            foreach (var e in enemies) if (e.boss && e.hp > 0f) return true;
            return false;
        }

        AudioClip GetSong(int id)
        {
            if (bgmClips.TryGetValue(id, out var c)) return c;
            c = MakeSong(id);
            bgmClips[id] = c;
            return c;
        }

        static float Midi(int m) => 440f * Mathf.Pow(2f, (m - 69) / 12f);

        // 파형: 0 사인, 1 삼각, 2 사각, 3 얇은 사각, 4 잡음
        static void AddNote(float[] d, int sr, float start, float len, float freq, float vol, int wave, float decay, float vibrato = 0f, float slideTo = 0f)
        {
            int s0 = Mathf.Max(0, (int)(start * sr));
            int n = (int)(len * sr);
            if (s0 >= d.Length) return;
            n = Mathf.Min(n, d.Length - s0);
            float phase = 0f;
            uint seed = (uint)(s0 * 2654435761u + 12345u);
            float attack = 0.005f * sr;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)sr;
                float f = slideTo > 0f ? Mathf.Lerp(freq, slideTo, Mathf.Clamp01(t / len)) : freq;
                if (vibrato > 0f) f *= 1f + vibrato * Mathf.Sin(t * 33f);
                phase += f / sr;
                phase -= Mathf.Floor(phase);
                float v;
                switch (wave)
                {
                    case 0: v = Mathf.Sin(phase * 6.2831853f); break;
                    case 1: v = 4f * Mathf.Abs(phase - 0.5f) - 1f; break;
                    case 2: v = phase < 0.5f ? 0.6f : -0.6f; break;
                    case 3: v = phase < 0.25f ? 0.5f : -0.5f; break;
                    default: seed = seed * 1664525u + 1013904223u; v = ((seed >> 9) / 4194304f) - 1f; break;
                }
                float env = Mathf.Exp(-t / Mathf.Max(0.001f, decay)) * Mathf.Min(1f, i / attack);
                float release = Mathf.Min(1f, (n - i) / (0.01f * sr));
                d[s0 + i] += v * vol * env * release;
            }
        }

        AudioClip MakeSong(int id)
        {
            // 곡 설정: 빠르기, 으뜸음, 음계, 화음 진행(음계 몇 번째 음), 분위기
            int[] major = { 0, 2, 4, 5, 7, 9, 11 }, minor = { 0, 2, 3, 5, 7, 8, 10 }, harm = { 0, 1, 4, 5, 7, 8, 10 };
            float bpm; int root; int[] scale; int[] prog; int seed; bool hats = true, echo = false, fourKick = false; float leadVol = 0.11f; int leadWave = 2;
            switch (id)
            {
                case 0: bpm = 116; root = 60; scale = major; prog = new[] { 0, 4, 5, 3 }; seed = 11; break;                                        // 초원: 밝고 경쾌
                case 1: bpm = 92; root = 57; scale = minor; prog = new[] { 0, 5, 2, 6 }; seed = 23; hats = false; echo = true; leadWave = 1; break;  // 무덤: 으스스
                case 2: bpm = 84; root = 62; scale = minor; prog = new[] { 0, 3, 5, 4 }; seed = 37; hats = false; echo = true; leadWave = 0; leadVol = 0.14f; break; // 동굴: 울리는 소리
                case 3: bpm = 108; root = 64; scale = harm; prog = new[] { 0, 1, 0, 6 }; seed = 41; break;                                         // 사막: 이국적
                case 4: bpm = 144; root = 57; scale = minor; prog = new[] { 0, 5, 6, 4 }; seed = 53; fourKick = true; break;                       // 화산: 몰아치는
                case 5: bpm = 96; root = 65; scale = major; prog = new[] { 0, 5, 3, 4 }; seed = 7; hats = false; leadWave = 1; break;              // 타이틀: 잔잔
                default: bpm = 156; root = 52; scale = harm; prog = new[] { 0, 5, 1, 4 }; seed = 99; fourKick = true; leadVol = 0.12f; break;      // 보스: 긴박
            }
            const int sr = 22050;
            float spb = 60f / bpm;
            int bars = 16;
            float songLen = bars * 4 * spb;
            var d = new float[(int)(songLen * sr)];
            var rnd = new System.Random(seed);
            int Note(int degree, int octave)
            {
                int o = Mathf.FloorToInt(degree / 7f);
                int idx = degree - o * 7;
                return root + scale[idx] + 12 * (o + octave);
            }
            // 멜로디 두 마디 묶음 A, B를 만들어 A A B A 로 반복
            int[][] phrase = new int[2][];
            for (int ph = 0; ph < 2; ph++)
            {
                phrase[ph] = new int[32];
                int cur = 7 + rnd.Next(3);
                for (int k = 0; k < 32; k++)
                {
                    bool strong = k % 4 == 0;
                    if (!strong && rnd.NextDouble() < 0.35) { phrase[ph][k] = -999; continue; }      // 쉼표
                    cur += rnd.Next(5) - 2;
                    cur = Mathf.Clamp(cur, 4, 13);
                    if (strong)
                    {
                        // 강박엔 화음 음으로
                        int chord = prog[(k / 8) % prog.Length];
                        int best = cur, bd = 99;
                        foreach (int ct in new[] { chord, chord + 2, chord + 4, chord + 7, chord + 9, chord + 11 })
                            if (Mathf.Abs(ct - cur) < bd) { bd = Mathf.Abs(ct - cur); best = ct; }
                        cur = best;
                    }
                    phrase[ph][k] = cur;
                }
            }
            int[] order = { 0, 0, 1, 0 };
            for (int bar = 0; bar < bars; bar++)
            {
                float barT = bar * 4 * spb;
                int chord = prog[bar % prog.Length];
                // 베이스 (8분음표)
                for (int e8 = 0; e8 < 8; e8++)
                {
                    int bn = Note(chord + (e8 % 4 == 3 ? 4 : 0), -2);
                    AddNote(d, sr, barT + e8 * spb / 2f, spb / 2f, Midi(bn), 0.16f, 1, spb * 0.6f);
                }
                // 아르페지오 (16분음표)
                int[] arp = { chord, chord + 2, chord + 4, chord + 7 };
                for (int e16 = 0; e16 < 16; e16++)
                    AddNote(d, sr, barT + e16 * spb / 4f, spb / 4f, Midi(Note(arp[e16 % 4], 0)), 0.035f, 3, spb * 0.25f);
                // 화음 깔개 (부드러운 사인)
                foreach (int deg in new[] { chord, chord + 2, chord + 4 })
                    AddNote(d, sr, barT, 4 * spb, Midi(Note(deg, 0)), 0.025f, 0, 4 * spb);
                // 멜로디: 4마디 중 앞 2마디 = 묶음 절반씩
                if (bar >= 2 || id == 6)
                {
                    int ph = order[(bar / 2) % 4];
                    int half = bar % 2;
                    for (int e8 = 0; e8 < 8; e8++)
                    {
                        int k = half * 8 + e8 + (bar / 2 % 2) * 16;
                        int deg = phrase[ph][k % 32];
                        if (deg == -999) continue;
                        AddNote(d, sr, barT + e8 * spb / 2f, spb * 0.5f, Midi(Note(deg, 0)), leadVol, leadWave, spb * 0.45f, 0.006f);
                    }
                }
                // 드럼
                for (int beat = 0; beat < 4; beat++)
                {
                    float bt = barT + beat * spb;
                    if (fourKick || beat % 2 == 0) AddNote(d, sr, bt, 0.18f, 95f, 0.42f, 0, 0.09f, 0f, 38f);
                    if (beat % 2 == 1) AddNote(d, sr, bt, 0.14f, 1f, id == 2 || id == 5 ? 0.06f : 0.14f, 4, 0.05f);
                    if (hats) { AddNote(d, sr, bt + spb * 0.5f, 0.04f, 1f, 0.045f, 4, 0.012f); if (fourKick) AddNote(d, sr, bt, 0.04f, 1f, 0.03f, 4, 0.01f); }
                }
            }
            if (echo)
            {
                int dl = (int)(spb * 0.75f * sr);
                for (int i = dl; i < d.Length; i++) d[i] += d[i - dl] * 0.35f;
            }
            // 소리 크기 맞추고 부드럽게 눌러 주기
            float peak = 0.001f;
            for (int i = 0; i < d.Length; i++) peak = Mathf.Max(peak, Mathf.Abs(d[i]));
            float g = 0.9f / peak;
            for (int i = 0; i < d.Length; i++) d[i] = (float)System.Math.Tanh(d[i] * g * 1.2f) * 0.85f;
            var clip = AudioClip.Create("bgm" + id, d.Length, 1, sr, false);
            clip.SetData(d, 0);
            return clip;
        }

        void BuildSounds()
        {
            sndShoot = Tone("shoot", 880f, 1320f, 0.07f, 0.12f, false);
            sndHit = Tone("hit", 220f, 110f, 0.06f, 0.12f, true);
            sndPickup = Tone("pickup", 900f, 1500f, 0.06f, 0.08f, false);
            sndCoin = Tone("coin", 1300f, 1900f, 0.08f, 0.1f, false);
            sndLevel = Tone("level", 520f, 1560f, 0.4f, 0.2f, false);
            sndHurt = Tone("hurt", 200f, 70f, 0.18f, 0.25f, true);
            sndBoom = Tone("boom", 140f, 40f, 0.3f, 0.3f, true);
        }

        static AudioClip Tone(string name, float f0, float f1, float len, float vol, bool noise)
        {
            int rate = 22050, n = (int)(rate * len);
            var data = new float[n];
            var r = new System.Random(name.GetHashCode());
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / n;
                float f = Mathf.Lerp(f0, f1, t);
                phase += f / rate;
                float sq = (phase % 1f) < 0.5f ? 1f : -1f;
                float s = noise ? Mathf.Lerp(sq, (float)r.NextDouble() * 2f - 1f, 0.6f) : sq;
                data[i] = s * vol * (1f - t) * Mathf.Min(1f, i / 80f);
            }
            var clip = AudioClip.Create(name, n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        void Play(AudioClip c, float vol = 1f)
        {
            if (c != null && audioSrc != null) audioSrc.PlayOneShot(c, vol);
        }

        // ===================== 영구 데이터 =====================
        void LoadMeta()
        {
            bankGold = PlayerPrefs.GetInt("DS.gold", 0);
            bestTime = PlayerPrefs.GetFloat("DS.best", 0f);
            stageCleared = PlayerPrefs.GetInt("DS.cleared", 0);
            for (int i = 0; i < StageCount; i++) stageBest[i] = PlayerPrefs.GetFloat("DS.sbest." + i, 0f);
            stage = Mathf.Clamp(PlayerPrefs.GetInt("DS.stage", 0), 0, Mathf.Min(StageCount - 1, stageCleared));
            job = Mathf.Clamp(PlayerPrefs.GetInt("DS.job", 0), 0, JobName.Length - 1);
            for (int i = 0; i < treeLv.Length; i++) treeLv[i] = PlayerPrefs.GetInt("DS.tree." + i, 0);
            for (int i = 0; i < owned.Length; i++) owned[i] = PlayerPrefs.GetInt("DS.own." + i, -1);
            for (int i = 0; i < 3; i++) equipSel[i] = PlayerPrefs.GetInt("DS.eq." + i, -1);
        }

        void SaveMeta()
        {
            PlayerPrefs.SetInt("DS.gold", bankGold);
            PlayerPrefs.SetFloat("DS.best", bestTime);
            PlayerPrefs.SetInt("DS.cleared", stageCleared);
            PlayerPrefs.SetInt("DS.stage", stage);
            PlayerPrefs.SetInt("DS.job", job);
            for (int i = 0; i < StageCount; i++) PlayerPrefs.SetFloat("DS.sbest." + i, stageBest[i]);
            for (int i = 0; i < treeLv.Length; i++) PlayerPrefs.SetInt("DS.tree." + i, treeLv[i]);
            for (int i = 0; i < owned.Length; i++) PlayerPrefs.SetInt("DS.own." + i, owned[i]);
            for (int i = 0; i < 3; i++) PlayerPrefs.SetInt("DS.eq." + i, equipSel[i]);
            PlayerPrefs.Save();
        }

        int TreeCost(int i) => TreeBaseCost[i] * (treeLv[i] + 1) * (treeLv[i] + 1);
        bool TreeUnlocked(int i) => true; // 스킬 트리는 처음부터 다 열려 있어요

        static int PrevNode(int i)
        {
            for (int j = 0; j < TreeName.Length; j++)
                if (TreeCol[j] == TreeCol[i] && TreeRow[j] == TreeRow[i] - 1) return j;
            return i;
        }

        // ===================== UI 만들기 =====================
        // UI는 카메라 바로 앞에 붙어 있는 판이에요. 좌표는 화면 가운데가 (0,0), 위아래 끝이 ±uiH 예요.
        void BuildUI()
        {
            uiRoot = new GameObject("UI").transform;
            uiRoot.SetParent(cam.transform, false);
            topAnchor = new GameObject("Top").transform;
            topAnchor.SetParent(uiRoot, false);
            bottomAnchor = new GameObject("Bottom").transform;
            bottomAnchor.SetParent(uiRoot, false);
            FitUI();

            BuildTitle();
            BuildTree();
            BuildStageSelect();
            BuildGacha();
            BuildJobSelect();
            BuildHud();
            BuildLevelUp();
            BuildPause();
            BuildGameOver();
        }

        // 글씨 선명하게: 폰트 크기를 화면에 실제로 보이는 픽셀 크기에 맞춰요
        // (큰 폰트를 작게 줄여 그리면 글자가 깨져 보여요)
        readonly List<TextMesh> uiTexts = new List<TextMesh>();
        readonly List<float> uiTextH = new List<float>();
        float textPx = -1f;

        void SizeText(TextMesh tm, float h)
        {
            float px = Screen.height / (2f * uiH);                 // UI 1칸이 화면에서 몇 픽셀인지
            int size = Mathf.Clamp(Mathf.RoundToInt(h * px * 1.15f), 8, 200);
            tm.fontSize = size;
            tm.characterSize = 10f * h / size;
        }

        void FitUI()
        {
            float aspect = (float)Screen.width / Mathf.Max(1, Screen.height);
            uiH = Mathf.Max(8f, 4.7f / aspect);
            uiW = uiH * aspect;
            const float d = 1f;
            float viewH = 2f * d * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            uiRoot.localPosition = new Vector3(0f, 0f, d);
            uiRoot.localRotation = Quaternion.identity;
            uiRoot.localScale = Vector3.one * (viewH / (2f * uiH));
            topAnchor.localPosition = new Vector3(0f, uiH, 0f);
            bottomAnchor.localPosition = new Vector3(0f, -uiH, 0f);
            float px = Screen.height / (2f * uiH);
            if (Mathf.Abs(px - textPx) > 0.5f)
            {
                textPx = px;
                for (int i = 0; i < uiTexts.Count; i++) if (uiTexts[i] != null) SizeText(uiTexts[i], uiTextH[i]);
            }
        }

        Vector2 ScreenToUI(Vector2 s) =>
            new Vector2((s.x / Screen.width - 0.5f) * 2f * uiW, (s.y / Screen.height - 0.5f) * 2f * uiH);

        Transform Group(string n, Transform parent)
        {
            var t = new GameObject(n).transform;
            t.SetParent(parent, false);
            return t;
        }

        SpriteRenderer Box(Transform parent, Vector2 pos, Vector2 size, Color col, int order, Sprite sprite = null)
        {
            var go = new GameObject("Box");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(pos.x, pos.y, 0f);
            go.transform.localScale = new Vector3(size.x, size.y, 1f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite != null ? sprite : WhiteSprite;
            sr.color = col;
            sr.sortingOrder = 1000 + order;
            sr.shadowCastingMode = ShadowCastingMode.Off;
            if (spriteMat != null) sr.sharedMaterial = spriteMat;
            return sr;
        }

        TextMesh Text(Transform parent, string s, Vector2 pos, float h, Color col, TextAnchor anchor, int order)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(pos.x, pos.y, 0f);
            var tm = go.AddComponent<TextMesh>();
            if (font != null) tm.font = font;
            SizeText(tm, h);
            uiTexts.Add(tm);
            uiTextH.Add(h);
            tm.anchor = anchor;
            tm.alignment = anchor == TextAnchor.MiddleLeft || anchor == TextAnchor.UpperLeft ? TextAlignment.Left
                : anchor == TextAnchor.MiddleRight || anchor == TextAnchor.UpperRight ? TextAlignment.Right : TextAlignment.Center;
            tm.color = col;
            tm.text = s;
            var mr = go.GetComponent<MeshRenderer>();
            if (font != null) mr.sharedMaterial = font.material;
            mr.sortingOrder = 1000 + order;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            return tm;
        }

        UIButton Button(Transform parent, Vector2 pos, Vector2 size, Color col, string label, float h, Action click, int order = 20)
        {
            var b = new UIButton { size = size, click = click };
            b.t = Group("Button", parent);
            b.t.localPosition = new Vector3(pos.x, pos.y, 0f);
            b.bg = Box(b.t, Vector2.zero, size, col, order);
            Box(b.t, new Vector2(0f, -size.y / 2f + 0.05f), new Vector2(size.x, 0.1f), new Color(0f, 0f, 0f, 0.25f), order + 1);
            b.label = Text(b.t, label, Vector2.zero, h, Color.white, TextAnchor.MiddleCenter, order + 2);
            buttons.Add(b);
            return b;
        }

        bool ButtonHit(UIButton b, Vector2 ui)
        {
            if (!b.t.gameObject.activeInHierarchy) return false;
            Vector3 c = uiRoot.InverseTransformPoint(b.t.position);
            return Mathf.Abs(ui.x - c.x) <= b.size.x / 2f && Mathf.Abs(ui.y - c.y) <= b.size.y / 2f;
        }

        void BuildTitle()
        {
            titleScreen = Group("Title", uiRoot).gameObject;
            var t = titleScreen.transform;
            Box(t, Vector2.zero, new Vector2(40f, 40f), new Color(0.05f, 0.06f, 0.1f, 0.45f), 0);
            Text(t, "던전 서바이버", new Vector2(0f, 4.6f), 1.0f, Hex("#ffcd75"), TextAnchor.MiddleCenter, 5);
            Text(t, "몰려오는 몬스터를 피해 끝까지 살아남아라", new Vector2(0f, 3.6f), 0.3f, Hex("#c0cbdc"), TextAnchor.MiddleCenter, 5);
            titleBest = Text(t, "", new Vector2(0f, -2.6f), 0.32f, Color.white, TextAnchor.MiddleCenter, 5);
            titleGold = Text(t, "", new Vector2(0f, -3.1f), 0.32f, Hex("#ffcd75"), TextAnchor.MiddleCenter, 5);
            Button(t, new Vector2(0f, -4.4f), new Vector2(5.2f, 1.1f), Hex("#38b764"), "게임 시작", 0.5f, ShowStageSelect);
            Button(t, new Vector2(-1.35f, -5.8f), new Vector2(2.5f, 1.0f), Hex("#3b5dc9"), "스킬 트리", 0.36f, ShowTree);
            Button(t, new Vector2(1.35f, -5.8f), new Vector2(2.5f, 1.0f), Hex("#b55088"), "장비 뽑기", 0.36f, ShowGacha);
            titleJobBtn = Button(t, new Vector2(0f, -7.0f), new Vector2(5.2f, 1.0f), Hex("#7a5a2e"), "", 0.36f, ShowJobSelect);
        }

        // ===================== 장비 뽑기 =====================
        // 기술 세트 6개 × 부위 3개(무기·갑옷·반지) × 등급 5개(일반~전설)
        // 무기: 그 기술 데미지, 갑옷: 그 기술 범위·크기, 반지: 그 기술 쿨타임·속도
        // 같은 세트 2개 / 3개를 끼면 세트 효과 (그 기술을 판에서 배웠을 때만)
        static readonly int[] SetSkill = { 0, 1, 2, 3, 9, 11 };
        static readonly string[] SetName = { "사냥꾼", "칼날 무희", "화염술사", "폭풍 사제", "역병 의사", "검성" };
        static readonly string[] SlotName = { "무기", "갑옷", "반지" };
        static readonly string[,] WeaponName =
        {
            { "나무 활", "사냥꾼의 활", "엘프의 장궁", "바람의 석궁", "천궁 아르테미스" },
            { "철 차크람", "쌍날 차크람", "회오리 원반", "폭풍의 고리", "무한의 윤회" },
            { "불씨 지팡이", "화염 지팡이", "용암 홀", "불사조의 지팡이", "태양의 핵" },
            { "구리 막대", "전격봉", "뇌운의 홀", "천둥 망치", "뇌신의 창" },
            { "낡은 플라스크", "독 단지", "연금술사의 플라스크", "역병의 향로", "마녀의 대가마솥" },
            { "낡은 검집", "비검", "영혼의 검집", "천검의 부적", "만검의 왕관" },
        };
        static readonly string[] ArmorName = { "레인저의 가죽 망토", "칼날 무희의 경갑", "화염술사의 로브", "폭풍 사제의 갑주", "역병 의사의 외투", "검성의 도포" };
        static readonly string[] RingName = { "매의 눈 반지", "회오리 반지", "불꽃 심장 반지", "뇌전 반지", "연금술사의 반지", "비검 반지" };
        static readonly string[] Set2Desc = { "화살 +1발", "칼날 +1개", "화염구에 맞은 적이 2초 동안 불타요", "번개 +1줄기", "독 웅덩이에서 죽은 적이 작은 웅덩이를 남겨요", "검 +1자루" };
        static readonly string[] Set3Desc = { "폭발 화살: 맞은 자리에서 작게 터져요", "칼날 회오리: 5초마다 칼날이 크게 퍼져요", "연쇄 폭발: 화염구로 잡은 적이 한 번 더 터져요", "폭풍의 눈: 8초마다 번개가 쏟아져요", "역병 확산: 독이 근처 적에게 옮아가요", "검의 비: 10초마다 하늘에서 검이 떨어져요" };
        static readonly string[] GradeName = { "일반", "고급", "희귀", "영웅", "전설" };
        static readonly Color[] GradeColor = { Hex("#c0cbdc"), Hex("#38b764"), Hex("#41a6f6"), Hex("#b55088"), Hex("#ffa02e") };
        static readonly float[] GradeChance = { 0.55f, 0.27f, 0.12f, 0.05f, 0.01f };
        static readonly float[] WeaponBonus = { 0.10f, 0.20f, 0.35f, 0.60f, 1.00f };   // 데미지 +
        static readonly float[] ArmorBonus = { 0.10f, 0.20f, 0.30f, 0.45f, 0.70f };    // 범위·크기 +
        static readonly float[] RingBonus = { 0.05f, 0.10f, 0.15f, 0.22f, 0.30f };     // 쿨타임 -
        const int GachaCost = 100, GachaCost10 = 900;
        readonly int[] owned = new int[18];               // 장비마다 가진 가장 높은 등급 (-1 없음). 번호 = 세트*3 + 부위
        readonly int[] equipSel = { -1, -1, -1 };          // 부위마다 장착한 세트 번호 (-1 없음)
        readonly float[] setTimer = new float[6];
        GameObject gachaScreen;
        TextMesh gachaGold, gachaResult, gachaSetInfo;
        readonly UIButton[] invBtn = new UIButton[18];

        static string ItemName(int set, int slot, int grade) => slot == 0 ? WeaponName[set, grade] : slot == 1 ? ArmorName[set] : RingName[set];
        int SetOfSkill(int skill) { for (int i = 0; i < SetSkill.Length; i++) if (SetSkill[i] == skill) return i; return -1; }
        int EquipGrade(int skill, int slot)
        {
            int set = SetOfSkill(skill);
            if (set < 0 || equipSel[slot] != set) return -1;
            return owned[set * 3 + slot];
        }
        float WMul(int skill) { int g = EquipGrade(skill, 0); return g >= 0 ? 1f + WeaponBonus[g] : 1f; }   // 데미지 배율
        float AMul(int skill) { int g = EquipGrade(skill, 1); return g >= 0 ? 1f + ArmorBonus[g] : 1f; }    // 범위 배율
        float RMul(int skill) { int g = EquipGrade(skill, 2); return g >= 0 ? 1f - RingBonus[g] : 1f; }      // 쿨타임 배율 (작을수록 빠름)
        int SetCount(int skill)
        {
            int set = SetOfSkill(skill);
            if (set < 0 || skillLv[skill] <= 0) return 0;
            int n = 0;
            for (int s = 0; s < 3; s++) if (equipSel[s] == set && owned[set * 3 + s] >= 0) n++;
            return n;
        }

        void BuildGacha()
        {
            gachaScreen = Group("Gacha", uiRoot).gameObject;
            var t = gachaScreen.transform;
            Box(t, Vector2.zero, new Vector2(40f, 40f), new Color(0.07f, 0.06f, 0.12f, 0.97f), 0);
            Text(t, "장비", new Vector2(0f, 6.7f), 0.7f, Hex("#ffcd75"), TextAnchor.MiddleCenter, 5);
            gachaGold = Text(t, "", new Vector2(0f, 5.95f), 0.32f, Hex("#ffcd75"), TextAnchor.MiddleCenter, 5);
            Text(t, "칸을 누르면 장착 / 해제해요. 같은 세트를 2개, 3개 끼면 세트 효과!", new Vector2(0f, 5.4f), 0.2f, Hex("#94b0c2"), TextAnchor.MiddleCenter, 5);
            for (int s = 0; s < 3; s++) Text(t, SlotName[s], new Vector2(-1.55f + s * 2.5f, 4.85f), 0.3f, Color.white, TextAnchor.MiddleCenter, 5);
            for (int set = 0; set < 6; set++)
            {
                float y = 4.15f - set * 1.0f;
                Text(t, SetName[set], new Vector2(-4.4f, y), 0.24f, SkillColor[SetSkill[set]], TextAnchor.MiddleLeft, 5);
                for (int s = 0; s < 3; s++)
                {
                    int id = set * 3 + s;
                    invBtn[id] = Button(t, new Vector2(-1.55f + s * 2.5f, y), new Vector2(2.4f, 0.9f), Hex("#1d2033"), "", 0.2f, () => ToggleEquip(id), 10);
                }
            }
            gachaSetInfo = Text(t, "", new Vector2(0f, -2.25f), 0.22f, Hex("#ffcd75"), TextAnchor.MiddleCenter, 5);
            gachaResult = Text(t, "", new Vector2(0f, -3.9f), 0.22f, Color.white, TextAnchor.MiddleCenter, 5);
            Button(t, new Vector2(-2.2f, -5.6f), new Vector2(4.0f, 1.0f), Hex("#b55088"), "1회 뽑기  " + GachaCost + " G", 0.3f, () => Pull(1), 10);
            Button(t, new Vector2(2.2f, -5.6f), new Vector2(4.0f, 1.0f), Hex("#5d275d"), "10회 뽑기  " + GachaCost10 + " G", 0.3f, () => Pull(10), 10);
            Button(t, new Vector2(0f, -6.85f), new Vector2(4.4f, 0.9f), Hex("#566c86"), "돌아가기", 0.38f, ShowTitle);
            gachaScreen.SetActive(false);
        }

        void ShowGacha()
        {
            gachaResult.text = "";
            SetState(State.Gacha);
            RefreshGacha();
        }

        void ToggleEquip(int id)
        {
            int set = id / 3, slot = id % 3;
            if (owned[id] < 0) { gachaResult.text = "아직 없는 장비예요"; gachaResult.color = Hex("#566c86"); return; }
            equipSel[slot] = equipSel[slot] == set ? -1 : set;
            SaveMeta();
            Play(sndPickup, 0.5f);
            RefreshGacha();
        }

        void RefreshGacha()
        {
            gachaGold.text = "보유 골드 " + bankGold;
            for (int id = 0; id < 18; id++)
            {
                int set = id / 3, slot = id % 3, g = owned[id];
                var b = invBtn[id];
                bool on = g >= 0 && equipSel[slot] == set;
                b.bg.color = g < 0 ? Hex("#1d2033") : on ? Color.Lerp(GradeColor[g], Color.white, 0.15f) : Color.Lerp(Hex("#262b44"), GradeColor[g], 0.35f);
                b.label.text = g < 0 ? "없음" : (on ? "장착 · " : "") + GradeName[g] + "\n" + ItemName(set, slot, g);
                b.label.color = g < 0 ? Hex("#566c86") : on ? Hex("#1a1c2c") : Color.white;
            }
            // 장착한 세트 정보
            var sb = new System.Text.StringBuilder();
            for (int set = 0; set < 6; set++)
            {
                int n = 0;
                for (int s = 0; s < 3; s++) if (equipSel[s] == set) n++;
                if (n >= 2) sb.Append(SetName[set] + " 세트 " + n + "/3: " + Set2Desc[set] + (n >= 3 ? "\n완성! " + Set3Desc[set] : "") + "\n");
            }
            gachaSetInfo.text = sb.Length > 0 ? sb.ToString().TrimEnd() : "세트 효과 없음";
        }

        void Pull(int times)
        {
            int cost = times == 10 ? GachaCost10 : GachaCost * times;
            if (bankGold < cost) { gachaResult.text = "골드가 " + (cost - bankGold) + " 부족해요"; gachaResult.color = Hex("#e43b44"); Play(sndHurt, 0.3f); return; }
            bankGold -= cost;
            var lines = new List<string>();
            int refund = 0, bestGrade = 0;
            for (int n = 0; n < times; n++)
            {
                int set = UnityEngine.Random.Range(0, 6), slot = UnityEngine.Random.Range(0, 3), id = set * 3 + slot;
                float r = UnityEngine.Random.value, acc = 0f;
                int grade = 0;
                for (int g = GradeChance.Length - 1; g >= 0; g--) { acc += GradeChance[g]; if (r < acc) { grade = g; break; } }
                bestGrade = Mathf.Max(bestGrade, grade);
                if (grade > owned[id])
                {
                    bool isNew = owned[id] < 0;
                    owned[id] = grade;
                    if (equipSel[slot] < 0) equipSel[slot] = set;   // 빈 칸이면 바로 장착
                    lines.Add("[" + GradeName[grade] + "] " + ItemName(set, slot, grade) + (isNew ? "  NEW!" : "  등급 업!"));
                }
                else
                {
                    refund += Mathf.RoundToInt(GachaCost * 0.2f);
                    if (times == 1) lines.Add("[" + GradeName[grade] + "] " + ItemName(set, slot, grade) + "  (이미 있어요)");
                }
            }
            bankGold += refund;
            if (lines.Count > 6) { int more = lines.Count - 5; lines.RemoveRange(5, lines.Count - 5); lines.Add("…그리고 " + more + "개 더"); }
            if (refund > 0) lines.Add("겹친 장비 → " + refund + " G 돌려받음");
            gachaResult.text = string.Join("\n", lines);
            gachaResult.color = GradeColor[bestGrade];
            SaveMeta();
            Play(bestGrade >= 3 ? sndLevel : sndCoin, 0.7f);
            if (bestGrade >= 4) ShowBanner("전설 등장!", GradeColor[4]);
            RefreshGacha();
        }

        // ---------- 세트 효과: 주기적으로 터지는 것들 ----------
        readonly List<Enemy> burnList = new List<Enemy>();
        void UpdateSetEffects(float dt)
        {
            // 화염술사 2세트: 불타는 적
            burnList.Clear();
            foreach (var e in enemies) if (e.burn > 0f) burnList.Add(e);
            foreach (var e in burnList)
            {
                if (e.hp <= 0f) continue;
                e.burn -= dt;
                e.burnTick -= dt;
                if (e.burnTick <= 0f) { e.burnTick = 0.5f; DamageEnemy(e, e.burnDps * 0.5f, Hex("#ff8a3d")); }
            }
            // 칼날 무희 3세트: 5초마다 칼날이 크게 퍼짐
            if (SetCount(1) >= 3) { setTimer[1] -= dt; if (setTimer[1] <= 0f) { setTimer[1] = 5f; bladePulse = 1f; } }
            bladePulse = Mathf.Max(0f, bladePulse - dt);
            // 폭풍 사제 3세트: 8초마다 번개 폭풍
            if (SetCount(3) >= 3)
            {
                setTimer[3] -= dt;
                if (setTimer[3] <= 0f)
                {
                    setTimer[3] = 8f;
                    var list = NearestList(14f, 20);
                    float dmg = (18f + 9f * skillLv[3]) * WMul(3);
                    foreach (var e in list)
                    {
                        var bolt = Prim(PrimitiveType.Cube, null, e.tr.position + Vector3.up * 4f, new Vector3(0.25f, 8f, 0.25f), Hex("#fff4a0")).transform;
                        fxs.Add(new Fx { tr = bolt, life = 0.2f, maxLife = 0.2f, from = bolt.localScale, to = new Vector3(0.02f, 8f, 0.02f) });
                        DamageEnemy(e, dmg, Hex("#ffcd75"));
                    }
                    if (list.Count > 0) { ShowBanner("폭풍의 눈!", Hex("#fff4a0")); Play(sndBoom, 0.6f); }
                }
            }
            // 검성 3세트: 10초마다 검의 비
            if (SetCount(5) >= 3)
            {
                setTimer[5] -= dt;
                if (setTimer[5] <= 0f)
                {
                    setTimer[5] = 10f;
                    var list = NearestList(10f, 12);
                    float dmg = (14f + 6f * skillLv[11]) * 2f * WMul(11);
                    foreach (var e in list)
                    {
                        var sword = Prim(PrimitiveType.Cube, null, e.tr.position + Vector3.up * 2.5f, new Vector3(0.15f, 2.2f, 0.06f), Hex("#e6f6ff")).transform;
                        fxs.Add(new Fx { tr = sword, life = 0.3f, maxLife = 0.3f, from = sword.localScale, to = new Vector3(0.02f, 0.4f, 0.02f) });
                        DamageEnemy(e, dmg, Hex("#9cdcff"));
                    }
                    if (list.Count > 0) { ShowBanner("검의 비!", Hex("#9cdcff")); Play(sndBoom, 0.5f); }
                }
            }
        }
        float bladePulse;


        void BuildStageSelect()
        {
            stageScreen = Group("StageSelect", uiRoot).gameObject;
            var t = stageScreen.transform;
            Box(t, Vector2.zero, new Vector2(40f, 40f), new Color(0.05f, 0.06f, 0.1f, 0.85f), 0);
            Text(t, "스테이지 선택", new Vector2(0f, 6.5f), 0.75f, Hex("#ffcd75"), TextAnchor.MiddleCenter, 5);
            Text(t, "스테이지를 깨면 다음 스테이지가 열려요", new Vector2(0f, 5.7f), 0.24f, Hex("#94b0c2"), TextAnchor.MiddleCenter, 5);
            for (int ar = 0; ar < 5; ar++)
            {
                float y = 4.6f - ar * 1.75f;
                Box(t, new Vector2(0f, y), new Vector2(9.2f, 1.6f), new Color(AreaColor[ar].r, AreaColor[ar].g, AreaColor[ar].b, 0.12f), 2);
                Text(t, (ar + 1) + ". " + AreaName[ar], new Vector2(-4.3f, y), 0.32f, AreaColor[ar], TextAnchor.MiddleLeft, 5);
                for (int sub = 0; sub < 3; sub++)
                {
                    int i = ar * 3 + sub;
                    stageBtn[i] = Button(t, new Vector2(-1.0f + sub * 2.3f, y), new Vector2(2.1f, 1.3f), Hex("#262b44"), "", 0.24f, () => PickStage(i), 10);
                }
            }
            stageInfo = Text(t, "", new Vector2(0f, -4.5f), 0.24f, Color.white, TextAnchor.MiddleCenter, 5);
            Button(t, new Vector2(0f, -6.4f), new Vector2(4.4f, 1.0f), Hex("#566c86"), "돌아가기", 0.42f, ShowTitle);
            stageScreen.SetActive(false);
        }

        bool StageOpen(int i) => i <= stageCleared;

        void ShowStageSelect()
        {
            SetState(State.Stage);
            stageInfo.text = "";
            for (int i = 0; i < StageCount; i++)
            {
                var b = stageBtn[i];
                bool open = StageOpen(i);
                bool clear = i < stageCleared;
                b.label.text = StageLabel(i) + (Sub(i) == 2 ? " 보스" : "") + "\n" + (open ? (clear ? "★ 클리어" : stageBest[i] > 0 ? "최고 " + FormatTime(stageBest[i]) : "도전!") : "잠김");
                b.label.color = open ? Color.white : Hex("#566c86");
                b.bg.color = open ? Color.Lerp(Hex("#262b44"), AreaColor[Area(i)], clear ? 0.35f : 0.6f) : Hex("#1d2033");
            }
        }

        void PickStage(int i)
        {
            if (!StageOpen(i)) { stageInfo.text = StageLabel(Mathf.Max(0, i - 1)) + " 스테이지를 먼저 깨야 열려요"; Play(sndHurt, 0.3f); return; }
            stage = i;
            SaveMeta();
            StartRun();
            ShowBanner(StageName(stage) + "  /  " + JobName[job], StageColor(stage));
        }

        // ===================== 직업 =====================
        static readonly string[] JobName = { "궁수", "칼날 무희", "화염 마법사", "뇌전 마법사", "연금술사", "검객" };
        static readonly int[] JobSkill = { 0, 1, 2, 3, 9, 11 };   // 처음에 배우는 전투 기술
        static readonly string[] JobDesc =
        {
            "멀리서 마법 화살을 쏴요. 처음이라면 추천!",
            "몸 주위를 도는 칼날로 가까운 적을 베요",
            "화염구를 던져 몰려든 적을 한꺼번에 태워요",
            "가까운 적에게 번개를 내리꽂아요",
            "독 포션으로 바닥에 독 웅덩이를 깔아요",
            "떠다니는 검이 적을 쫓아가 베고 돌아와요",
        };
        int job;
        GameObject jobScreen;
        readonly UIButton[] jobBtn = new UIButton[6];

        void BuildJobSelect()
        {
            jobScreen = Group("JobSelect", uiRoot).gameObject;
            var t = jobScreen.transform;
            Box(t, Vector2.zero, new Vector2(40f, 40f), new Color(0.05f, 0.06f, 0.1f, 0.8f), 0);
            Text(t, "직업 선택", new Vector2(0f, 6.4f), 0.8f, Hex("#ffcd75"), TextAnchor.MiddleCenter, 5);
            Text(t, "직업에 따라 처음 배우는 전투 기술이 달라요", new Vector2(0f, 5.5f), 0.26f, Hex("#94b0c2"), TextAnchor.MiddleCenter, 5);
            for (int k = 0; k < 6; k++)
            {
                int i = k;
                float y = 4.1f - i * 1.55f;
                jobBtn[i] = Button(t, new Vector2(0f, y), new Vector2(8.4f, 1.35f), Hex("#262b44"), "", 0.26f, () => PickJob(i), 10);
            }
            Button(t, new Vector2(0f, -6.6f), new Vector2(4.4f, 1.0f), Hex("#566c86"), "돌아가기", 0.42f, ShowTitle);
            jobScreen.SetActive(false);
        }

        void ShowJobSelect()
        {
            SetState(State.Job);
            for (int i = 0; i < JobName.Length; i++)
            {
                var b = jobBtn[i];
                int sk = JobSkill[i];
                b.label.text = JobName[i] + "  ·  " + SkillName[sk] + (i == job ? "   (선택됨)" : "") + "\n" + JobDesc[i];
                b.bg.color = Color.Lerp(Hex("#262b44"), SkillColor[sk], i == job ? 0.55f : 0.3f);
            }
        }

        void PickJob(int i)
        {
            job = i;
            SaveMeta();
            Play(sndPickup, 0.5f);
            ShowTitle();   // 직업을 고르면 시작 화면으로 돌아가요
        }

        void BuildTree()
        {
            treeScreen = Group("Tree", uiRoot).gameObject;
            var t = treeScreen.transform;
            Box(t, Vector2.zero, new Vector2(40f, 40f), new Color(0.07f, 0.08f, 0.13f, 0.97f), 0);
            Text(t, "스킬 트리", new Vector2(0f, 6.6f), 0.8f, Hex("#ffcd75"), TextAnchor.MiddleCenter, 5);
            treeGold = Text(t, "", new Vector2(0f, 5.7f), 0.36f, Hex("#ffcd75"), TextAnchor.MiddleCenter, 5);
            Text(t, "게임에서 모은 골드로 영구 강화해요. 원하는 칸부터 배울 수 있어요.", new Vector2(0f, 5.1f), 0.22f, Hex("#94b0c2"), TextAnchor.MiddleCenter, 5);
            for (int c = 0; c < 3; c++)
            {
                float x = -3.0f + c * 3.0f;
                Text(t, TreeColName[c], new Vector2(x, 4.3f), 0.4f, TreeColColor[c], TextAnchor.MiddleCenter, 5);
                Box(t, new Vector2(x, 0.2f), new Vector2(0.08f, 7.2f), new Color(1f, 1f, 1f, 0.15f), 2);
            }
            for (int k = 0; k < TreeName.Length; k++)
            {
                int i = k;
                float x = -3.0f + TreeCol[i] * 3.0f;
                float y = 3.0f - TreeRow[i] * 2.0f;
                treeBtn[i] = Button(t, new Vector2(x, y), new Vector2(2.8f, 1.6f), Hex("#262b44"), "", 0.22f, () => BuyTree(i), 10);
            }
            treeInfo = Text(t, "", new Vector2(0f, -4.6f), 0.28f, Color.white, TextAnchor.MiddleCenter, 5);
            treeResetBtn = Button(t, new Vector2(-2.4f, -6.7f), new Vector2(4.2f, 1.0f), Hex("#8a2f3a"), "초기화", 0.42f, ResetTree);
            Button(t, new Vector2(2.4f, -6.7f), new Vector2(4.2f, 1.0f), Hex("#566c86"), "돌아가기", 0.42f, ShowTitle);
        }

        Transform hudTop;
        UIButton pauseBtn;
        GameObject bossBar;
        SpriteRenderer bossFill;
        TextMesh bossName;

        void BuildHud()
        {
            hud = Group("Hud", uiRoot).gameObject;
            hudTop = Group("HudTop", hud.transform); // 화면 위쪽 끝이 y = 0 이에요
            Box(hudTop, new Vector2(0f, -0.22f), new Vector2(40f, 0.44f), Hex("#1a1c2c"), 1);
            xpFill = Box(hudTop, new Vector2(-4.6f, -0.22f), new Vector2(0f, 0.44f), Hex("#41a6f6"), 2, WhiteLeft);
            levelText = Text(hudTop, "", new Vector2(0f, -0.22f), 0.3f, Color.white, TextAnchor.MiddleCenter, 3);
            timerText = Text(hudTop, "", new Vector2(0f, -1.05f), 0.7f, Color.white, TextAnchor.MiddleCenter, 3);
            killText = Text(hudTop, "", new Vector2(-4.3f, -0.95f), 0.32f, Hex("#c0cbdc"), TextAnchor.MiddleLeft, 3);
            goldText = Text(hudTop, "", new Vector2(-4.3f, -1.45f), 0.32f, Hex("#ffcd75"), TextAnchor.MiddleLeft, 3);
            Box(hudTop, new Vector2(0f, -1.75f), new Vector2(3.4f, 0.28f), Hex("#333c57"), 1);
            hpFill = Box(hudTop, new Vector2(-1.7f, -1.75f), new Vector2(3.4f, 0.28f), Hex("#e43b44"), 2, WhiteLeft);
            // 보스 체력바 (보스가 있을 때만 보여요)
            bossBar = Group("BossBar", hudTop).gameObject;
            Box(bossBar.transform, new Vector2(0f, -2.6f), new Vector2(6.8f, 0.56f), Hex("#1a1c2c"), 4);
            Box(bossBar.transform, new Vector2(0f, -2.6f), new Vector2(6.6f, 0.4f), Hex("#333c57"), 5);
            bossFill = Box(bossBar.transform, new Vector2(-3.3f, -2.6f), new Vector2(6.6f, 0.4f), Hex("#e43b44"), 6, WhiteLeft);
            bossName = Text(bossBar.transform, "", new Vector2(0f, -2.6f), 0.28f, Color.white, TextAnchor.MiddleCenter, 7);
            bossBar.SetActive(false);
            pauseBtn = Button(hudTop, new Vector2(3.9f, -1.1f), new Vector2(0.9f, 0.9f), Hex("#333c57"), "II", 0.4f, () => { if (state == State.Playing) ShowPause(); });

            // 조이스틱 (누른 곳에 나타나요)
            joyRoot = Group("Joystick", hud.transform).gameObject;
            joyBase = Box(joyRoot.transform, Vector2.zero, new Vector2(2.6f, 2.6f), new Color(1f, 1f, 1f, 0.18f), 30, CircleSprite);
            joyKnob = Box(joyRoot.transform, Vector2.zero, new Vector2(1.1f, 1.1f), new Color(1f, 1f, 1f, 0.55f), 31, CircleSprite);
            joyRoot.SetActive(false);

            hurtVignette = Box(hud.transform, Vector2.zero, new Vector2(40f, 40f), new Color(0.9f, 0.1f, 0.1f, 0f), 0);
        }

        void BuildLevelUp()
        {
            levelScreen = Group("LevelUp", uiRoot).gameObject;
            var t = levelScreen.transform;
            Box(t, Vector2.zero, new Vector2(40f, 40f), new Color(0f, 0f, 0f, 0.72f), 50);
            Text(t, "레벨 업!", new Vector2(0f, 5.2f), 0.9f, Hex("#ffcd75"), TextAnchor.MiddleCenter, 55);
            Text(t, "능력 하나를 고르세요", new Vector2(0f, 4.4f), 0.3f, Hex("#c0cbdc"), TextAnchor.MiddleCenter, 55);
            for (int k = 0; k < 3; k++)
            {
                int i = k;
                float y = 2.6f - k * 2.6f;
                cardBtn[i] = Button(t, new Vector2(0f, y), new Vector2(8.2f, 2.3f), Hex("#262b44"), "", 0.3f, () => PickSkill(i), 56);
                cardIcon[i] = Box(t, new Vector2(-3.3f, y), new Vector2(1.3f, 1.3f), Color.white, 60);
                cardTitle[i] = Text(t, "", new Vector2(-2.3f, y + 0.45f), 0.45f, Color.white, TextAnchor.MiddleLeft, 60);
                cardLv[i] = Text(t, "", new Vector2(3.8f, y + 0.45f), 0.3f, Hex("#ffcd75"), TextAnchor.MiddleRight, 60);
                cardDesc[i] = Text(t, "", new Vector2(-2.3f, y - 0.35f), 0.28f, Hex("#c0cbdc"), TextAnchor.MiddleLeft, 60);
            }
            // 보류: 고르지 않고 경험치 20% 돌려받기
            skipLabel = Button(t, new Vector2(0f, -5.0f), new Vector2(6.4f, 1.1f), Hex("#566c86"), "보류하기 (경험치 20% 돌려받기)", 0.3f, SkipLevelUp, 56).label;
            levelScreen.SetActive(false);
        }

        void BuildPause()
        {
            pauseScreen = Group("Pause", uiRoot).gameObject;
            var t = pauseScreen.transform;
            Box(t, Vector2.zero, new Vector2(40f, 40f), new Color(0f, 0f, 0f, 0.7f), 50);
            Text(t, "일시정지", new Vector2(0f, 2.6f), 0.9f, Color.white, TextAnchor.MiddleCenter, 55);
            Button(t, new Vector2(0f, 0.6f), new Vector2(5.2f, 1.1f), Hex("#38b764"), "계속하기", 0.45f, ResumeWithCountdown, 56);
            Button(t, new Vector2(0f, -0.9f), new Vector2(5.2f, 1.0f), Hex("#b13e53"), "포기하기", 0.42f, () => EndRun(false), 56);
            pauseScreen.SetActive(false);
        }

        void BuildGameOver()
        {
            overScreen = Group("GameOver", uiRoot).gameObject;
            var t = overScreen.transform;
            Box(t, Vector2.zero, new Vector2(40f, 40f), new Color(0f, 0f, 0f, 0.78f), 50);
            overTitle = Text(t, "", new Vector2(0f, 4.6f), 0.95f, Color.white, TextAnchor.MiddleCenter, 55);
            overStats = Text(t, "", new Vector2(0f, 2.2f), 0.38f, Hex("#c0cbdc"), TextAnchor.MiddleCenter, 55);
            reviveBtn = Button(t, new Vector2(0f, -0.6f), new Vector2(7.4f, 1.0f), Hex("#ff6b8b"), "부활하기 (레벨업 3번 + 3초 무적)", 0.34f, Revive, 56);
            nextStageBtn = Button(t, new Vector2(0f, -0.6f), new Vector2(7.4f, 1.0f), Hex("#ffcd75"), "", 0.38f, GoNextStage, 56);
            nextStageBtn.label.color = Hex("#1a1c2c");
            Button(t, new Vector2(0f, -2.0f), new Vector2(5.2f, 1.0f), Hex("#38b764"), "다시 하기", 0.42f, StartRun, 56);
            Button(t, new Vector2(0f, -3.4f), new Vector2(5.2f, 1.0f), Hex("#566c86"), "타이틀로", 0.42f, ShowTitle, 56);
            overScreen.SetActive(false);
        }

        // ===================== 화면 전환 =====================
        void SetState(State s)
        {
            state = s;
            titleScreen.SetActive(s == State.Title);
            treeScreen.SetActive(s == State.Tree);
            stageScreen.SetActive(s == State.Stage);
            gachaScreen.SetActive(s == State.Gacha);
            jobScreen.SetActive(s == State.Job);
            hud.SetActive(s == State.Playing || s == State.LevelUp || s == State.Paused || s == State.GameOver);
            levelScreen.SetActive(s == State.LevelUp);
            pauseScreen.SetActive(s == State.Paused);
            overScreen.SetActive(s == State.GameOver);
            joyActive = false;
            joyRoot.SetActive(false);
        }

        void ShowTitle()
        {
            ClearRun();
            // 타이틀 뒤에는 주인공이 서 있어요
            player = new GameObject("Player").transform;
            playerModel = MakeModel("Hero", player);
            titleBest.text = "클리어한 스테이지 " + stageCleared + " / " + StageCount;
            titleGold.text = "보유 골드 " + bankGold;
            if (titleJobBtn != null) titleJobBtn.label.text = "직업: " + JobName[job] + "  (바꾸기)";
            SetState(State.Title);
        }

        UIButton treeResetBtn, titleJobBtn;
        bool resetArmed;

        // 스킬 트리 초기화: 쓴 골드를 전부 돌려받아요 (실수 방지로 두 번 눌러야 해요)
        void ResetTree()
        {
            int refund = 0;
            for (int i = 0; i < treeLv.Length; i++)
                for (int k = 0; k < treeLv[i]; k++) refund += TreeBaseCost[i] * (k + 1) * (k + 1);
            if (refund == 0) { treeInfo.text = "초기화할 게 없어요"; return; }
            if (!resetArmed)
            {
                resetArmed = true;
                treeResetBtn.label.text = "정말 초기화?";
                treeInfo.text = "한 번 더 누르면 초기화하고 " + refund + " G를 돌려받아요";
                return;
            }
            resetArmed = false;
            treeResetBtn.label.text = "초기화";
            Array.Clear(treeLv, 0, treeLv.Length);
            bankGold += refund;
            SaveMeta();
            Play(sndCoin, 0.6f);
            RefreshTree();
            treeInfo.text = "초기화했어요! " + refund + " G를 돌려받았어요";
        }

        void ShowTree()
        {
            resetArmed = false;
            if (treeResetBtn != null) treeResetBtn.label.text = "초기화";
            treeInfo.text = "";
            SetState(State.Tree);
            RefreshTree();
        }

        void ShowPause() => SetState(State.Paused);

        void RefreshTree()
        {
            treeGold.text = "보유 골드 " + bankGold;
            for (int i = 0; i < TreeName.Length; i++)
            {
                var b = treeBtn[i];
                bool open = TreeUnlocked(i);
                bool max = treeLv[i] >= TreeMax[i];
                string cost = max ? "최대" : !open ? "잠김" : TreeCost(i) + " G";
                b.label.text = TreeName[i] + "\n" + TreeDesc[i] + "\nLv." + treeLv[i] + "/" + TreeMax[i] + "  " + cost;
                b.label.color = open ? Color.white : Hex("#566c86");
                b.bg.color = max ? Hex("#5d4a1f") : !open ? Hex("#1d2033") : bankGold >= TreeCost(i) ? Color.Lerp(Hex("#262b44"), TreeColColor[TreeCol[i]], 0.45f) : Hex("#262b44");
            }
        }

        void BuyTree(int i)
        {
            resetArmed = false;
            treeResetBtn.label.text = "초기화";
            if (treeLv[i] >= TreeMax[i]) { treeInfo.text = TreeName[i] + "은(는) 이미 최대예요"; return; }
            if (!TreeUnlocked(i)) { treeInfo.text = "위 칸(" + TreeName[PrevNode(i)] + ")을 먼저 배워야 해요"; return; }
            int c = TreeCost(i);
            if (bankGold < c) { treeInfo.text = "골드가 " + (c - bankGold) + " 부족해요"; return; }
            bankGold -= c;
            treeLv[i]++;
            SaveMeta();
            Play(sndLevel, 0.6f);
            treeInfo.text = TreeName[i] + " Lv." + treeLv[i] + " 배웠어요!";
            RefreshTree();
        }

        // ===================== 한 판 시작, 끝 =====================
        void ClearRun()
        {
            foreach (var e in enemies) Destroy(e.tr.gameObject);
            enemies.Clear();
            foreach (var b in bullets) Destroy(b.tr.gameObject);
            bullets.Clear();
            foreach (var p in pickups) { Destroy(p.tr.gameObject); if (p.halo != null) Destroy(p.halo.gameObject); }
            pickups.Clear();
            foreach (var f in floaters) Destroy(f.tm.gameObject);
            floaters.Clear();
            foreach (var f in fxs) Destroy(f.tr.gameObject);
            fxs.Clear();
            foreach (var f in fireballs) Destroy(f.tr.gameObject);
            fireballs.Clear();
            foreach (var pt in potions) Destroy(pt.tr.gameObject);
            potions.Clear();
            foreach (var sw in swords) if (sw.tr != null) Destroy(sw.tr.gameObject);
            swords.Clear();
            if (shieldFx != null) Destroy(shieldFx.gameObject);
            shieldFx = null;
            shieldCd = 0f;
            pendingReflect = false;
            finalBossDead = false;
            resumeT = 0f;
            if (countText != null) countText.gameObject.SetActive(false);
            kingKilled = false;
            foreach (var sl in slashes) { if (sl.warn != null) Destroy(sl.warn.gameObject); if (sl.wave != null) Destroy(sl.wave.gameObject); }
            slashes.Clear();
            EndBossIntro();
            foreach (var pl in pools) Destroy(pl.tr.gameObject);
            pools.Clear();
            foreach (var b in blades) if (b != null) Destroy(b.gameObject);
            blades.Clear();
            if (player != null) Destroy(player.gameObject);
            player = null;
        }

        void StartRun()
        {
            ClearRun();
            BuildWorld(Area(stage));   // 지역이 바뀌면 맵을 새로 지어요
            player = new GameObject("Player").transform;
            playerModel = MakeModel("Hero", player);

            // 영구 스킬트리 효과
            maxHp = BaseMaxHp * (1f + 0.1f * treeLv[3]);
            hp = maxHp;
            moveSpeed = BaseMoveSpeed * (1f + 0.05f * treeLv[6]);
            magnet = BaseMagnet + 0.5f * treeLv[7];
            dmgMul = 1f + 0.1f * treeLv[0];
            cdMul = 1f / (1f + 0.06f * treeLv[1]);
            critChance = 0.05f * treeLv[2];
            dmgTaken = 1f - 0.05f * treeLv[4];
            regen = 0.3f * treeLv[5];
            reviveLeft = true; // 한 판에 한 번 부활할 수 있어요

            Array.Clear(skillLv, 0, skillLv.Length);
            Array.Clear(traitPick, 0, traitPick.Length);
            Array.Clear(setTimer, 0, setTimer.Length);
            bladePulse = 0f;
            traitPickSkill = -1;
            skillLv[JobSkill[job]] = 1; // 직업마다 시작 전투 기술이 달라요
            level = 1;
            xp = 0f;
            xpNeed = 5f;
            kills = 0;
            runTime = 0f;
            runGold = 0f;
            won = false;
            invuln = 0f;
            arrowTimer = fireTimer = boltTimer = potionTimer = 0f;
            spawnTimer = 0f;
            gemTimer = 1f;
            nextBoss = StageBoss(stage);
            SetState(State.Playing);
            startLevelUps = 0;   // 부활 보너스 레벨업에서 써요
        }

        bool BossHoldsTime()
        {
            if (!BossStage) return false;
            foreach (var e in enemies) if (e.kind == 4 && e.hp > 0f) return true;
            return false;
        }

        // 일시정지 풀면 3초 세고 다시 시작 (마음의 준비 시간)
        float resumeT;
        TextMesh countText;
        void ResumeWithCountdown()
        {
            SetState(State.Playing);
            resumeT = 3f;
            if (countText == null) countText = Text(uiRoot, "", new Vector2(0f, 1.5f), 2.4f, Color.white, TextAnchor.MiddleCenter, 80);
            countText.gameObject.SetActive(true);
            joyActive = false;
            joyRoot.SetActive(false);
            Play(sndPickup, 0.6f);
        }

        void UpdateResumeCountdown(float dt)
        {
            int before = Mathf.CeilToInt(resumeT);
            resumeT -= dt;
            int now = Mathf.CeilToInt(resumeT);
            if (now != before && now > 0) Play(sndPickup, 0.6f);
            if (resumeT <= 0f)
            {
                countText.gameObject.SetActive(false);
                Play(sndLevel, 0.4f);
                return;
            }
            float frac = resumeT - Mathf.Floor(resumeT);
            countText.text = now.ToString();
            countText.transform.localScale = Vector3.one * (1f + 0.5f * frac);   // 숫자가 툭 튀어나왔다 작아져요
            var c = now == 1 ? Hex("#ffcd75") : Color.white;
            c.a = Mathf.Clamp01(0.3f + frac);
            countText.color = c;
        }

        int startLevelUps;
        bool NextStartLevelUp()
        {
            if (startLevelUps <= 0 || state != State.Playing) return false;
            startLevelUps--;
            lastXpCost = xpNeed;
            level++;
            xpNeed = Mathf.Round(5f + level * 3.5f + level * level * 0.35f);
            OpenLevelUp();
            return true;
        }

        void EndRun(bool survived)
        {
            won = survived;
            int bonus = Mathf.RoundToInt((kills / 5 + Mathf.FloorToInt(runTime / 10f)) * StageGold(stage)) + (survived ? (int)StageClearBonus(stage) : 0);
            int gained = Mathf.RoundToInt(runGold) + bonus;
            lastGained = gained;
            bankGold += gained;
            if (runTime > bestTime) bestTime = runTime;
            if (runTime > stageBest[stage]) stageBest[stage] = runTime;
            bool newUnlock = survived && stage == stageCleared && stageCleared < StageCount;
            if (newUnlock) stageCleared++;
            SaveMeta();
            overTitle.text = survived ? StageLabel(stage) + " 클리어!" : "쓰러졌다...";
            overTitle.color = survived ? Hex("#ffcd75") : Hex("#e43b44");
            overStats.text = "생존 시간  " + FormatTime(runTime) + "\n처치  " + kills + "마리\n레벨  " + level + "\n획득 골드  " + gained + " G  (보너스 " + bonus + ")"
                + (newUnlock && stageCleared < StageCount ? "\n\n" + StageName(stageCleared) + " 스테이지가 열렸어요!" : newUnlock ? "\n\n모든 스테이지를 깼어요!" : "");
            SetReviveVisible(!survived && reviveLeft && state == State.Playing);
            bool hasNext = survived && stage + 1 < StageCount && StageOpen(stage + 1);
            nextStageBtn.t.gameObject.SetActive(hasNext);
            if (hasNext) nextStageBtn.label.text = "다음 스테이지로 >  " + StageName(stage + 1);
            Play(survived ? sndLevel : sndHurt);
            SetState(State.GameOver);
        }

        void SetReviveVisible(bool v) => reviveBtn.t.gameObject.SetActive(v);

        void GoNextStage()
        {
            if (stage + 1 >= StageCount || !StageOpen(stage + 1)) return;
            stage++;
            SaveMeta();
            StartRun();
            ShowBanner(StageName(stage) + "  /  " + JobName[job], StageColor(stage));
        }

        void Revive()
        {
            if (!reviveLeft) return;
            reviveLeft = false;
            hp = maxHp;
            invuln = 3f;
            bankGold -= lastGained; // 이어서 하니까 골드는 끝날 때 한 번만
            // 주변 적 밀어내기
            foreach (var e in enemies)
            {
                var d = e.tr.position - player.position;
                if (d.magnitude < 6f) e.tr.position = player.position + d.normalized * 6f;
            }
            Burst(player.position, 6f, Hex("#ff6b8b"));
            SetState(State.Playing);
            ShowBanner("부활!", Hex("#ff6b8b"));
            // 부활 보너스: 레벨업 3번 (고르는 동안은 시간이 멈춰서 무적 3초는 그대로 남아요)
            startLevelUps += 3;
            NextStartLevelUp();
        }

        // ===================== 매 프레임 =====================
        void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            FitUI();
            HandleInput();

            if (state == State.Playing && resumeT > 0f) UpdateResumeCountdown(dt);
            else if (state == State.Playing && bossIntroT > 0f) UpdateBossIntro(dt);
            else if (state == State.Playing) UpdateRun(dt);
            else if ((state == State.Title || state == State.Stage) && playerModel != null)
                player.rotation = Quaternion.Euler(0f, Time.time * 30f, 0f);

            UpdateEffects(state == State.Playing ? dt : 0f, dt);
            UpdateFireflies(Time.time);
            UpdateMusic(dt);
            if (state == State.Playing) ApplyAtmosphere(StageSky(stage) + (1f - StageSky(stage)) * runTime / WinTime);
            else if (MenuState()) ApplyAtmosphere(0.3f); // 타이틀은 노을빛
            UpdateCamera(dt);
            if (!MenuState()) RefreshHud();
            hitSoundCd -= dt;
        }

        void UpdateCamera(float dt)
        {
            Vector3 focus = player != null ? player.position : Vector3.zero;
            if (bossIntroT > 0f && bossIntroEnemy != null && bossIntroEnemy.tr != null)
            {
                // 보스를 비추고, 땅이 흔들려요
                Vector3 bf = bossIntroEnemy.tr.position;
                Vector3 bw = bf + new Vector3(0f, 6.5f, -9f) + UnityEngine.Random.insideUnitSphere * 0.25f * Mathf.Clamp01(bossIntroT / BossIntroLen);
                cam.transform.position = Vector3.Lerp(cam.transform.position, bw, 1f - Mathf.Exp(-dt * 5f));
                cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, Quaternion.LookRotation(bf + Vector3.up * 2.5f - cam.transform.position), 1f - Mathf.Exp(-dt * 6f));
                return;
            }
            Vector3 want = MenuState()
                ? focus + new Vector3(0f, 4.5f, -7f)
                : focus + new Vector3(0f, 15f, -10f);
            cam.transform.position = Vector3.Lerp(cam.transform.position, want, 1f - Mathf.Exp(-dt * 6f));
            var look = Quaternion.LookRotation(focus + Vector3.up * (MenuState() ? 1.6f : 0f) - cam.transform.position);
            cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, look, 1f - Mathf.Exp(-dt * 8f));
        }

        // ---------- 입력 ----------
        void HandleInput()
        {
            bool has = GetPointer(out var sp, out bool down, out bool held, out bool up);
            Vector2 ui = has ? ScreenToUI(sp) : Vector2.zero;

            if (down)
            {
                pressedButton = null;
                for (int i = buttons.Count - 1; i >= 0; i--)
                    if (ButtonHit(buttons[i], ui)) { pressedButton = buttons[i]; break; }
                if (pressedButton != null) pressedButton.t.localScale = Vector3.one * 0.94f;
                else if (state == State.Playing)
                {
                    joyActive = true;
                    joyOrigin = ui;
                    joyNow = ui;
                }
            }
            if (joyActive && held) joyNow = ui;
            if (up || (!held && !down))
            {
                if (pressedButton != null)
                {
                    var b = pressedButton;
                    pressedButton = null;
                    b.t.localScale = Vector3.one;
                    if (up && ButtonHit(b, ui)) b.click();
                }
                joyActive = false;
            }

            joyRoot.SetActive(joyActive && state == State.Playing);
            if (joyActive)
            {
                Vector2 d = Vector2.ClampMagnitude(joyNow - joyOrigin, 1.1f);
                joyBase.transform.localPosition = joyOrigin;
                joyKnob.transform.localPosition = joyOrigin + d;
            }
        }

        Vector3 MoveInput()
        {
            Vector2 v = Vector2.zero;
            if (joyActive)
            {
                Vector2 d = joyNow - joyOrigin;
                if (d.magnitude > 0.12f) v = Vector2.ClampMagnitude(d / 1.1f, 1f);
            }
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) v.y += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) v.y -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) v.x += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) v.x -= 1f;
            }
#else
            v.x += Input.GetAxisRaw("Horizontal");
            v.y += Input.GetAxisRaw("Vertical");
#endif
            v = Vector2.ClampMagnitude(v, 1f);
            return new Vector3(v.x, 0f, v.y);
        }

        bool GetPointer(out Vector2 pos, out bool down, out bool held, out bool up)
        {
#if ENABLE_INPUT_SYSTEM
            var ts = Touchscreen.current;
            if (ts != null && (ts.primaryTouch.press.isPressed || ts.primaryTouch.press.wasReleasedThisFrame))
            {
                pos = ts.primaryTouch.position.ReadValue();
                down = ts.primaryTouch.press.wasPressedThisFrame;
                held = ts.primaryTouch.press.isPressed;
                up = ts.primaryTouch.press.wasReleasedThisFrame;
                return true;
            }
            var ms = Mouse.current;
            if (ms != null)
            {
                pos = ms.position.ReadValue();
                down = ms.leftButton.wasPressedThisFrame;
                held = ms.leftButton.isPressed;
                up = ms.leftButton.wasReleasedThisFrame;
                return true;
            }
#else
            if (Input.touchCount > 0)
            {
                var t = Input.GetTouch(0);
                pos = t.position;
                down = t.phase == TouchPhase.Began;
                up = t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled;
                held = !up;
                return true;
            }
            pos = Input.mousePosition;
            down = Input.GetMouseButtonDown(0);
            held = Input.GetMouseButton(0);
            up = Input.GetMouseButtonUp(0);
            return true;
#endif
#if ENABLE_INPUT_SYSTEM
            pos = Vector2.zero;
            down = held = up = false;
            return false;
#endif
        }

        // ---------- 전투 ----------
        void UpdateRun(float dt)
        {
            if (!BossHoldsTime()) runTime += dt;   // 1스테이지 해골왕이 살아 있는 동안 시간이 멈춰요
            invuln -= dt;
            hurtFlash -= dt;
            hp = Mathf.Min(maxHp, hp + (regen + (Trait(7) ? maxHp * 0.01f : 0f)) * dt);

            // 이동
            Vector3 mv = MoveInput();
            Vector3 pos = player.position + mv * moveSpeed * dt;
            pos.x = Mathf.Clamp(pos.x, -ArenaHalf, ArenaHalf);
            pos.z = Mathf.Clamp(pos.z, -ArenaHalf, ArenaHalf);
            player.position = pos;
            Enemy near = Nearest(player.position, 30f);
            Vector3 face = mv.sqrMagnitude > 0.01f ? mv : near != null ? (near.tr.position - player.position) : Vector3.zero;
            face.y = 0f;
            if (face.sqrMagnitude > 0.001f)
                player.rotation = Quaternion.Slerp(player.rotation, Quaternion.LookRotation(face), 1f - Mathf.Exp(-dt * 14f));
            float hop = mv.sqrMagnitude > 0.01f ? Mathf.Abs(Mathf.Sin(runTime * 12f)) * 0.18f : 0f;
            playerModel.localPosition = new Vector3(0f, hop, 0f);
            bool blink = invuln > 0f && Mathf.Repeat(runTime * 10f, 1f) < 0.5f;
            playerModel.gameObject.SetActive(!blink);

            UpdateShield(dt);
            SpawnEnemies(dt);
            SpawnFieldGems(dt);
            UpdateWeapons(dt);
            UpdateEnemies(dt);
            UpdateBullets(dt);
            UpdateSlashes(dt);
            UpdateSetEffects(dt);
            if (pendingReflect)
            {
                pendingReflect = false;
                var reflectList = new List<Enemy>();
                foreach (var re in enemies)
                {
                    Vector3 rd = re.tr.position - player.position;
                    rd.y = 0f;
                    if (rd.magnitude > 4.5f) continue;
                    if (!re.boss) re.tr.position = player.position + (rd.sqrMagnitude > 0.01f ? rd.normalized : Vector3.forward) * 4.5f;
                    reflectList.Add(re);
                }
                foreach (var re in reflectList) DamageEnemy(re, 60f, Hex("#ffe9a0"));
            }
            UpdatePickups(dt);

            if (BossStage ? finalBossDead : runTime >= WinTime) EndRun(true);
        }

        void SpawnEnemies(float dt)
        {
            if (runTime >= nextBoss)
            {
                if (BossStage)
                {
                    if (nextBoss < 599f) { nextBoss = 600f; StartBossIntro(SpawnEnemy(4), "해골 왕", "숲의 무덤에서 깨어났다"); }
                    else { nextBoss = float.MaxValue; StartBossIntro(SpawnEnemy(5), "빨간 해골왕", "쓰러뜨리면 스테이지 클리어!"); }
                }
                else
                {
                    nextBoss += StageBoss(stage);
                    StartBossIntro(SpawnEnemy(4), "해골 왕", "");
                }
            }
            spawnTimer -= dt;
            if (spawnTimer > 0f) return;
            float k = Mathf.Clamp01(runTime / WinTime);
            spawnTimer = Mathf.Lerp(1.5f, 0.18f, k * k * 0.6f + k * 0.4f) * StageSpawn(stage); // 처음엔 천천히, 갈수록 빠르게
            int count = 1 + (int)(runTime / 120f);
            for (int i = 0; i < count && enemies.Count < MaxEnemies; i++)
            {
                int kind;
                float r = UnityEngine.Random.value;
                int ar = Area(stage);
                if (ar == 1) kind = runTime < 30f ? (r < 0.6f ? 0 : 3) : r < 0.25f ? 0 : r < 0.45f ? 1 : r < 0.65f ? 2 : 3;        // 무덤: 해골이 일찍
                else if (ar == 2) kind = runTime < 30f ? (r < 0.5f ? 0 : 1) : r < 0.2f ? 0 : r < 0.65f ? 1 : r < 0.8f ? 2 : 3;     // 동굴: 박쥐가 많아요
                else if (ar == 3) kind = runTime < 30f ? (r < 0.5f ? 0 : 2) : r < 0.15f ? 0 : r < 0.3f ? 1 : r < 0.7f ? 2 : 3;     // 사막: 고블린이 많아요
                else if (ar == 4) kind = r < 0.15f ? 0 : r < 0.4f ? 1 : r < 0.7f ? 2 : 3;                                          // 화산: 처음부터 다 나와요
                else if (runTime < 45f) kind = 0;
                else if (runTime < 120f) kind = r < 0.65f ? 0 : 1;
                else if (runTime < 240f) kind = r < 0.35f ? 0 : r < 0.6f ? 1 : 2;
                else kind = r < 0.2f ? 0 : r < 0.4f ? 1 : r < 0.7f ? 2 : 3;
                // x-3 스테이지 7분부터: 해골마 탄 스켈레톤(엘리트)이 섞여 나와요
                if (BossStage && runTime >= 420f && UnityEngine.Random.value < 0.07f)
                {
                    int riders = 0;
                    foreach (var en in enemies) if (en.kind == 6) riders++;
                    if (riders < 5) kind = 6;
                }
                SpawnEnemy(kind);
            }
        }

        Enemy SpawnEnemy(int kind)
        {
            float ang = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            Vector3 p = player.position + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * UnityEngine.Random.Range(15f, 19f);
            p.x = Mathf.Clamp(p.x, -ArenaHalf, ArenaHalf);
            p.z = Mathf.Clamp(p.z, -ArenaHalf, ArenaHalf);
            // 시간이 지날수록 단단해져요. 쫄몹은 한두 대에 죽게 천천히, 보스는 조금 더 빠르게
            bool isBoss = kind == 4 || kind == 5;
            float scale = isBoss ? (1f + runTime / 300f) * StageHp(stage)
                                 : (1f + runTime / 240f) * Mathf.Lerp(1f, StageHp(stage), 0.5f);
            var tr = new GameObject("Enemy").transform;
            tr.position = p;
            var e = new Enemy
            {
                tr = tr,
                kind = kind,
                boss = kind == 4 || kind == 5,
                maxHp = EnemyHp[kind] * scale,
                speed = EnemySpeed[kind] * UnityEngine.Random.Range(0.9f, 1.1f),
                dmg = EnemyDmg[kind] * (1f + runTime / 300f) * StageDmg(stage),
                radius = EnemyRadius[kind],
                xp = EnemyXp[kind],
            };
            e.hp = e.maxHp;
            if (kind == 6)
            {
                // 해골마 위에 스켈레톤이 올라타요
                e.model = new GameObject("SkeletonRiderModel").transform;
                e.model.SetParent(tr, false);
                MakeModel("SkeletonHorse", e.model);
                var rider = MakeModel("Skeleton", e.model);
                rider.localPosition = new Vector3(0f, 1.0f, -0.15f);
                rider.localScale = Vector3.one * 0.85f;
            }
            else e.model = MakeModel(EnemyModel[kind], tr);
            if (kind == 5) TintModel(e.model, new Color(1f, 0.35f, 0.4f));   // 빨간 해골왕
            e.rends = e.model.GetComponentsInChildren<Renderer>();
            e.orig = new Material[e.rends.Length][];
            for (int r = 0; r < e.rends.Length; r++) e.orig[r] = e.rends[r].sharedMaterials;
            if (e.boss) e.model.localScale = Vector3.one * BossScale(kind);

            enemies.Add(e);
            return e;
        }

        void UpdateEnemies(float dt)
        {
            Vector3 pp = player.position;
            for (int i = enemies.Count - 1; i >= 0; i--)
            {
                var e = enemies[i];
                Vector3 to = pp - e.tr.position;
                to.y = 0f;
                float dist = to.magnitude;
                Vector3 dir = dist > 0.01f ? to / dist : Vector3.zero;
                e.slow -= dt;
                e.flash -= dt;
                SetFlash(e, e.flash > 0f);
                if (e.kind == 5)
                {
                    e.atk -= dt;
                    if (e.atk <= 0f)
                    {
                        bool rage = e.hp < e.maxHp * 0.5f;
                        e.pattern++;
                        if (e.pattern % 3 == 0)
                        {
                            // 해골마 돌격: 해골마들이 위→아래 3줄, 오른쪽→왼쪽 3줄로 화면을 가로질러 달려요 (# 모양). 줄 사이 빈칸으로 피해요
                            e.atk = rage ? 3.6f : 4.6f;
                            CastGrid(e, pp);
                        }
                        else
                        {
                            e.atk = rage ? 2.6f : 3.6f;
                            Vector3 aim = dir.sqrMagnitude > 0f ? dir : Vector3.forward;
                            if (rage) { for (int sIdx = -1; sIdx <= 1; sIdx++) CastSlash(e, Quaternion.Euler(0f, sIdx * 28f, 0f) * aim); }
                            else CastSlash(e, aim);
                        }
                    }
                }
                e.stun -= dt;
                e.tr.position += dir * e.speed * (e.slow > 0f ? 0.5f : 1f) * (e.stun > 0f ? 0f : 1f) * dt;
                if (dir.sqrMagnitude > 0f) e.tr.rotation = Quaternion.LookRotation(dir);
                e.contactTimer -= dt;
                e.bladeTimer -= dt;

                // 서로 겹치지 않게 살짝 밀어내기
                for (int j = i - 1; j >= 0 && j > i - 12; j--)
                {
                    var o = enemies[j];
                    Vector3 d = e.tr.position - o.tr.position;
                    d.y = 0f;
                    float min = e.radius + o.radius;
                    float m = d.magnitude;
                    if (m < min && m > 0.001f)
                    {
                        Vector3 push = d / m * (min - m) * 0.5f;
                        e.tr.position += push;
                        o.tr.position -= push;
                    }
                }

                // 부딪히면 피해
                if (dist < e.radius + 0.5f && e.contactTimer <= 0f)
                {
                    e.contactTimer = 0.6f;
                    HurtPlayer(e.dmg);
                }

                // 통통 튀는 움직임, 맞았을 때 찌그러짐
                e.hop += dt * (e.kind == 1 ? 14f : 8f);
                e.punch = Mathf.MoveTowards(e.punch, 0f, dt * 6f);
                float baseS = e.boss ? BossScale(e.kind) : 1f;
                float squash = 1f + e.punch * 0.3f;
                e.model.localScale = new Vector3(baseS * squash, baseS / squash, baseS * squash);
                e.model.localPosition = new Vector3(0f, e.kind == 1 ? Mathf.Sin(e.hop) * 0.2f : Mathf.Abs(Mathf.Sin(e.hop)) * 0.12f, 0f);
            }
        }

        void UpdateShield(float dt)
        {
            bool has = skillLv[10] > 0;
            if (has) shieldCd -= dt;
            bool ready = has && shieldCd <= 0f;
            if (shieldFx == null && has)
            {
                shieldFx = Prim(PrimitiveType.Sphere, null, Vector3.zero, Vector3.one * 2.4f, Hex("#ffe9a0")).transform;
                shieldFx.name = "ShieldFx";
                var r = shieldFx.GetComponent<Renderer>();
                r.shadowCastingMode = ShadowCastingMode.Off;
                // 반투명 재질
                var m = new Material(spriteMat != null ? spriteMat.shader : litShader) { color = new Color(1f, 0.92f, 0.55f, 0.22f) };
                r.sharedMaterial = m;
            }
            if (shieldFx != null)
            {
                shieldFx.gameObject.SetActive(ready);
                shieldFx.position = player.position + Vector3.up * 0.9f;
                shieldFx.localScale = Vector3.one * (2.3f + 0.1f * Mathf.Sin(runTime * 5f));
            }
        }

        void HurtPlayer(float dmg)
        {
            if (invuln > 0f || state != State.Playing) return;
            // 무적 방패: 준비돼 있으면 공격을 막고 1초 무적
            if (skillLv[10] > 0 && shieldCd <= 0f)
            {
                shieldCd = Mathf.Max(8f, 20f - 2f * (skillLv[10] - 1));
                invuln = 1f;
                Burst(player.position + Vector3.up, 2.2f, Hex("#ffe9a0"));
                Play(sndLevel, 0.35f);
                SpawnFloater(player.position + Vector3.up * 2.2f, "막음!", Hex("#ffe9a0"), 0.45f);
                if (Trait(10)) pendingReflect = true; // 적 목록을 도는 중일 수 있어서 다음 단계에서 처리해요
                return;
            }
            float d = dmg * dmgTaken;
            hp -= d;
            hurtFlash = 0.25f;
            invuln = 0.6f;
            Play(sndHurt, 0.5f);
            SpawnFloater(player.position + Vector3.up * 2.2f, "-" + Mathf.CeilToInt(d), Hex("#ff6b6b"), 0.45f);
            if (hp <= 0f)
            {
                hp = 0f;
                EndRun(false);
            }
        }

        Enemy Nearest(Vector3 p, float range)
        {
            Enemy best = null;
            float bd = range * range;
            foreach (var e in enemies)
            {
                float d = (e.tr.position - p).sqrMagnitude;
                if (d < bd) { bd = d; best = e; }
            }
            return best;
        }

        void CastGrid(Enemy boss, Vector3 center)
        {
            const float gap = 4.6f;
            float half = GridLen / 2f;
            for (int k = -1; k <= 1; k++)
            {
                // 세로 3줄: 화면 위에서 아래로 (−Z 방향)
                CastSlashAt(new Vector3(center.x + k * gap, 0f, center.z + half), Vector3.back, 0f, true);
                // 가로 3줄: 화면 오른쪽에서 왼쪽으로 (−X 방향), 세로 3줄이 지나간 뒤 시간차로
                CastSlashAt(new Vector3(center.x + half, 0f, center.z + k * gap), Vector3.left, 1.4f, true);
            }
            boss.punch = 1f;
            Play(sndHurt, 0.3f);
            ShowBanner("해골마 돌격!", Hex("#ff4d6d"));
        }

        void CastSlash(Enemy boss, Vector3 dir)
        {
            dir.y = 0f;
            dir.Normalize();
            CastSlashAt(boss.tr.position, dir, 0f);
            boss.punch = 1f;
            Play(sndHurt, 0.25f);
        }

        void CastSlashAt(Vector3 o, Vector3 dir, float extraWarn, bool horse = false)
        {
            float len = horse ? GridLen : SlashLen;
            // 경고선은 독 웅덩이·용암보다 위에 떠서, 스스로 빛나게 해서 잘 보이게
            var warn = Prim(PrimitiveType.Cube, null, o + dir * (len / 2f) + Vector3.up * 0.12f, new Vector3(SlashWidth, 0.02f, len), Hex("#e43b44")).transform;
            if (warnMat == null) warnMat = GlowMat(Hex("#ff2d3d"), 1.6f);
            warn.GetComponent<Renderer>().sharedMaterial = warnMat;
            warn.rotation = Quaternion.LookRotation(dir);
            warn.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            slashes.Add(new Slash { origin = o, dir = dir, warn = warn, dmg = (horse ? 28f : 34f) * StageDmg(stage), t = -extraWarn, len = len, horse = horse });
        }

        void UpdateSlashes(float dt)
        {
            for (int i = slashes.Count - 1; i >= 0; i--)
            {
                var sl = slashes[i];
                sl.t += dt;
                if (sl.t < SlashWarn)
                {
                    // 경고: 바닥의 빨간 줄이 깜빡여요
                    float blink = 0.5f + 0.5f * Mathf.Sin(sl.t * 30f);
                    sl.warn.localScale = new Vector3(SlashWidth * (0.6f + 0.4f * Mathf.Clamp01(sl.t / SlashWarn)) * (0.85f + 0.15f * blink), 0.02f, sl.len);
                    continue;
                }
                if (sl.wave == null)
                {
                    if (sl.horse)
                    {
                        sl.wave = MakeModel("SkeletonHorse", null);
                        sl.wave.localScale = Vector3.one * 1.2f;
                    }
                    else
                    {
                        sl.wave = Prim(PrimitiveType.Cube, null, sl.origin, new Vector3(SlashWidth * 1.3f, 1.6f, 0.5f), Hex("#ffd0d0")).transform;
                        sl.wave.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                    }
                    sl.wave.rotation = Quaternion.LookRotation(sl.dir);
                    Play(sndBoom, sl.horse ? 0.35f : 0.6f);
                }
                float dist = (sl.t - SlashWarn) * (sl.horse ? HorseSpeed : SlashSpeed);
                Vector3 wp = sl.origin + sl.dir * dist;
                if (sl.horse) sl.wave.position = wp + Vector3.up * Mathf.Abs(Mathf.Sin(sl.t * 16f)) * 0.35f;   // 달리며 들썩들썩
                else sl.wave.position = wp + Vector3.up * 0.8f;
                if ((int)(dist / 1.5f) != (int)((dist - (sl.horse ? HorseSpeed : SlashSpeed) * dt) / 1.5f)) Burst(wp + Vector3.up * 0.2f, 0.9f, Hex("#e43b44")); // 갈라지는 바닥
                if (!sl.hit && player != null)
                {
                    Vector3 rel = player.position - sl.origin;
                    rel.y = 0f;
                    float along = Vector3.Dot(rel, sl.dir);
                    float side = Mathf.Abs(Vector3.Dot(rel, new Vector3(sl.dir.z, 0f, -sl.dir.x)));
                    if (side < SlashWidth * 0.6f && along > dist - 1.4f && along < dist + 1.0f && along < sl.len)
                    {
                        sl.hit = true;
                        HurtPlayer(sl.dmg);
                    }
                }
                if (dist >= sl.len)
                {
                    Destroy(sl.warn.gameObject);
                    Destroy(sl.wave.gameObject);
                    slashes.RemoveAt(i);
                }
            }
        }

        static float BossScale(int kind) => kind == 5 ? 2.9f : 2.4f;

        void TintModel(Transform model, Color tint)
        {
            foreach (var r in model.GetComponentsInChildren<Renderer>())
            {
                var mats = r.materials; // 복사본이라 원래 모델은 그대로
                foreach (var m in mats) m.color = new Color(m.color.r * tint.r, m.color.g * tint.g, m.color.b * tint.b, m.color.a);
                r.materials = mats;
            }
        }

        void StartBossIntro(Enemy boss, string name, string sub)
        {
            bossIntroEnemy = boss;
            bossIntroT = BossIntroLen;
            boss.model.localPosition = new Vector3(0f, -4f, 0f);
            Play(sndBoom, 0.9f);
            Play(sndHurt, 0.6f);
            if (introBars == null)
            {
                introBars = Group("BossIntro", uiRoot).gameObject;
                var t = introBars.transform;
                Box(t, new Vector2(0f, 0f), new Vector2(40f, 40f), new Color(0.3f, 0f, 0.02f, 0.18f), 70);
                var top = Box(t, Vector2.zero, new Vector2(40f, 1.6f), Color.black, 71);
                top.name = "TopBar";
                var bot = Box(t, Vector2.zero, new Vector2(40f, 1.6f), Color.black, 71);
                bot.name = "BottomBar";
                introName = Text(t, "", new Vector2(0f, -3.2f), 1.0f, Hex("#e43b44"), TextAnchor.MiddleCenter, 72);
                introSub = Text(t, "", new Vector2(0f, -4.2f), 0.34f, Hex("#f4f4f4"), TextAnchor.MiddleCenter, 72);
            }
            introBars.SetActive(true);
            introName.text = name;
            introName.color = boss.kind == 5 ? Hex("#ff4d6d") : Hex("#e43b44");
            introSub.text = sub;
            joyActive = false;
            joyRoot.SetActive(false);
        }

        void UpdateBossIntro(float dt)
        {
            bossIntroT -= dt;
            float k = 1f - Mathf.Clamp01(bossIntroT / BossIntroLen);   // 0 → 1
            if (bossIntroEnemy != null && bossIntroEnemy.model != null)
            {
                // 땅속에서 솟아올라요
                float rise = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(k / 0.55f));
                bossIntroEnemy.model.localPosition = new Vector3(0f, Mathf.Lerp(-4f, 0f, rise), 0f);
                if (bossIntroEnemy.tr != null && player != null)
                {
                    Vector3 to = player.position - bossIntroEnemy.tr.position;
                    to.y = 0f;
                    if (to.sqrMagnitude > 0.01f) bossIntroEnemy.tr.rotation = Quaternion.LookRotation(to);
                }
                if (k > 0.55f && k - dt / BossIntroLen <= 0.55f) { Burst(bossIntroEnemy.tr.position + Vector3.up, 4f, Hex("#c0cbdc")); Play(sndBoom, 1f); }
            }
            if (introBars != null)
            {
                float bar = Mathf.Min(Mathf.Clamp01(k / 0.15f), Mathf.Clamp01((1f - k) / 0.12f));
                foreach (Transform c in introBars.transform)
                {
                    if (c.name == "TopBar") c.localPosition = new Vector3(0f, uiH + 0.8f - 1.6f * bar, 0f);
                    else if (c.name == "BottomBar") c.localPosition = new Vector3(0f, -uiH - 0.8f + 1.6f * bar, 0f);
                }
                float txt = Mathf.Clamp01((k - 0.35f) / 0.15f) * Mathf.Clamp01((1f - k) / 0.12f);
                introName.transform.localScale = Vector3.one * (1f + 0.4f * (1f - Mathf.Clamp01((k - 0.35f) / 0.1f)));
                var c1 = introName.color; c1.a = txt; introName.color = c1;
                var c2 = introSub.color; c2.a = txt; introSub.color = c2;
            }
            if (bossIntroT <= 0f) EndBossIntro();
        }

        void EndBossIntro()
        {
            bossIntroT = 0f;
            if (bossIntroEnemy != null && bossIntroEnemy.model != null) bossIntroEnemy.model.localPosition = Vector3.zero;
            bossIntroEnemy = null;
            if (introBars != null) introBars.SetActive(false);
        }

        void SetFlash(Enemy e, bool on)
        {
            if (e.flashing == on || e.rends == null) return;
            e.flashing = on;
            if (flashMat == null)
            {
                flashMat = new Material(spriteMat != null ? spriteMat.shader : litShader) { color = Color.white };
                if (spriteMat == null) { flashMat.EnableKeyword("_EMISSION"); flashMat.SetColor("_EmissionColor", Color.white); }
            }
            for (int r = 0; r < e.rends.Length; r++)
            {
                if (e.rends[r] == null) continue;
                if (on)
                {
                    var arr = new Material[e.orig[r].Length];
                    for (int m = 0; m < arr.Length; m++) arr[m] = flashMat;
                    e.rends[r].sharedMaterials = arr;
                }
                else e.rends[r].sharedMaterials = e.orig[r];
            }
        }

        void DamageEnemy(Enemy e, float dmg, Color col)
        {
            if (e.hp <= 0f) return;
            bool crit = UnityEngine.Random.value < critChance;
            float d = dmg * dmgMul * (crit ? 2f : 1f) * (Trait(4) && hp <= maxHp * 0.5f ? 1.5f : 1f);
            if (e.kind == 5 && e.hp <= e.maxHp * 0.5f) d *= 0.75f;   // 빨간 해골왕: 체력 절반 이하면 받는 피해 25% 감소
            e.hp -= d;
            e.punch = 1f;
            e.flash = 0.09f; // 맞으면 몸이 하얗게 번쩍
            SpawnFloater(e.tr.position + Vector3.up * (e.boss ? 4.2f : 1.9f), (crit ? "치명! " : "") + Mathf.CeilToInt(d), crit ? Hex("#ff4d4d") : col, crit ? 0.6f : 0.42f);
            if (hitSoundCd <= 0f) { Play(sndHit, 0.35f); hitSoundCd = 0.06f; }
            if (e.hp <= 0f) KillEnemy(e);
        }

        void KillEnemy(Enemy e)
        {
            if (e.kind == 4) kingKilled = true;
            if (e.kind == 5) { finalBossDead = true; ShowBanner("빨간 해골왕 처치!", Hex("#ffcd75")); }
            enemies.Remove(e);
            kills++;
            Vector3 p = e.tr.position;
            Burst(p + Vector3.up * 0.6f, e.boss ? 3.5f : 1.2f, e.boss ? Hex("#ffcd75") : Hex("#c0cbdc"));
            // 처치 경험치: 잡는 순간 바로 조금 들어와요
            GainXp(e.xp * 0.5f);
            // 경험치 보석
            if (pickups.Count < 350) SpawnPickup(p, e.xp, false);
            else GainXp(e.xp);
            // 골드
            if (e.boss)
            {
                for (int i = 0; i < 25; i++)
                    SpawnPickup(p + new Vector3(UnityEngine.Random.Range(-2f, 2f), 0f, UnityEngine.Random.Range(-2f, 2f)), 3f, true);
                Play(sndBoom);
                foreach (var g in pickups) g.pulled = true; // 보스 처치 보상: 맵의 보석 전부 끌어오기
            }
            else if (UnityEngine.Random.value < 0.08f) SpawnPickup(p + Vector3.right * 0.4f, 1f, true);
            Destroy(e.tr.gameObject);
        }

        // ---------- 무기 ----------
        void UpdateWeapons(float dt)
        {
            // 0. 마법 화살
            int lv = skillLv[0];
            if (lv > 0)
            {
                arrowTimer -= dt;
                if (arrowTimer <= 0f)
                {
                    var target = Nearest(player.position, 16f * AMul(0));
                    if (target != null)
                    {
                        arrowTimer = (Trait(0) ? 0.35f : 0.7f) * cdMul * RMul(0);
                        bool snipe = TraitB(0);
                        int shots = (snipe ? 1 : 1 + (lv >= 2 ? 1 : 0) + (lv >= 4 ? 1 : 0) + (lv >= 6 ? 1 : 0)) + (SetCount(0) >= 2 ? 1 : 0);
                        Vector3 baseDir = target.tr.position - player.position;
                        baseDir.y = 0f;
                        baseDir.Normalize();
                        bool fan = TraitC(0);
                        if (fan) shots = 8;
                        for (int s = 0; s < shots; s++)
                        {
                            float spread = fan ? s * 45f : (s - (shots - 1) / 2f) * 12f;
                            FireArrow(Quaternion.Euler(0f, spread, 0f) * baseDir, (10f + 5f * lv) * (snipe ? 3f : 1f) * WMul(0), snipe ? 5 : lv >= 5 ? 2 : lv >= 3 ? 1 : 0);
                        }
                        Play(sndShoot, 0.25f);
                    }
                }
            }

            // 1. 회전 칼날
            lv = skillLv[1];
            int bladeCount = (Trait(1) ? 10 : lv > 0 ? Mathf.Min(lv, AttackMax - 1) + 1 : 0) + (lv > 0 && SetCount(1) >= 2 ? 1 : 0);
            bool bigBlade = TraitB(1);
            while (blades.Count < bladeCount)
            {
                var b = Prim(PrimitiveType.Cube, null, Vector3.zero, new Vector3(0.18f, 0.12f, 1.1f), Hex("#f4f4f4")).transform;
                b.name = "Blade";
                blades.Add(b);
            }
            if (bladeCount > 0)
            {
                // 칼날 폭풍: 빨라졌다 느려졌다 해요 (0.6배 ~ 1.8배)
                float stormSpeed = Trait(1) ? 0.6f + 1.2f * (0.5f + 0.5f * Mathf.Sin(runTime * 1.1f)) : 1f;
                bladeAngle += dt * (2.6f + 0.2f * lv) * stormSpeed / RMul(1);
                float radius = (2.1f + 0.15f * lv + (Trait(1) ? 0.8f : bigBlade ? 0.6f : 0f)) * AMul(1) * (1f + Mathf.Sin(Mathf.Clamp01(bladePulse) * Mathf.PI) * 1.2f);
                for (int i = 0; i < blades.Count; i++)
                {
                    float a = bladeAngle + i * Mathf.PI * 2f / blades.Count;
                    Vector3 bp = player.position + new Vector3(Mathf.Cos(a) * radius, 0.9f, Mathf.Sin(a) * radius);
                    blades[i].position = bp;
                    blades[i].rotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f);
                    blades[i].localScale = bigBlade ? new Vector3(0.36f, 0.24f, 2.2f) : new Vector3(0.18f, 0.12f, 1.1f);
                    for (int j = enemies.Count - 1; j >= 0; j--)
                    {
                        var e = enemies[j];
                        if (e.lastBlade == i && e.bladeTimer > 0f) continue;   // 같은 칼날은 한 번 지나갈 때 한 번만
                        Vector3 d = e.tr.position - bp;
                        d.y = 0f;
                        if (d.magnitude < e.radius + (bigBlade ? 1.2f : 0.6f))
                        {
                            e.bladeTimer = 0.3f;
                            e.lastBlade = i;
                            DamageEnemy(e, (7f + 3f * lv) * (bigBlade ? 2f : 1f) * (Trait(1) ? 0.55f : 1f) * WMul(1), Hex("#f4f4f4"));
                            if (TraitC(1)) hp = Mathf.Min(maxHp, hp + 1f);
                        }
                    }
                }
            }

            // 2. 화염구
            lv = skillLv[2];
            if (lv > 0)
            {
                fireTimer -= dt;
                if (fireTimer <= 0f)
                {
                    var target = Nearest(player.position, 10f);
                    if (target != null)
                    {
                        fireTimer = Mathf.Max(0.9f, 3.2f - 0.28f * lv) * cdMul * RMul(2);
                        int balls = Trait(2) ? 3 : 1;
                        bool bigBoom = TraitB(2);
                        var fbTargets = NearestList(10f, balls);
                        for (int fb = 0; fb < balls; fb++)
                        {
                            var tgt = fbTargets.Count > 0 ? fbTargets[fb % fbTargets.Count] : target;
                            var ball = Prim(PrimitiveType.Sphere, null, player.position + Vector3.up, Vector3.one * 0.5f, Hex("#ef7d57")).transform;
                            fireballs.Add(new Fireball { tr = ball, start = player.position + Vector3.up, target = tgt.tr.position, dmg = (22f + 10f * lv) * (bigBoom ? 1.5f : 1f) * WMul(2), radius = (1.9f + 0.3f * lv) * (bigBoom ? 2f : 1f) * AMul(2) });
                        }
                    }
                }
            }

            // 3. 번개
            lv = skillLv[3];
            if (lv > 0)
            {
                boltTimer -= dt;
                if (boltTimer <= 0f && enemies.Count > 0)
                {
                    boltTimer = Mathf.Max(0.8f, 2.4f - 0.18f * lv) * cdMul * RMul(3);
                    int strikes = (Trait(3) ? 12 : lv) + (SetCount(3) >= 2 ? 1 : 0);
                    bool thunder = TraitB(3);
                    var boltTargets = NearestList(11f * AMul(3), strikes);   // 가까운 적부터
                    for (int s = 0; s < strikes && boltTargets.Count > 0; s++)
                    {
                        var e = boltTargets[s % boltTargets.Count];
                        if (e.hp <= 0f) continue;
                        var bolt = Prim(PrimitiveType.Cube, null, e.tr.position + Vector3.up * 4f, new Vector3(0.25f, 8f, 0.25f), Hex("#fff4a0")).transform;
                        fxs.Add(new Fx { tr = bolt, life = 0.18f, maxLife = 0.18f, from = bolt.localScale, to = new Vector3(0.02f, 8f, 0.02f) });
                        if (thunder) e.stun = 1f;
                        Vector3 hitPos = e.tr.position;
                        float boltDmg = (18f + 9f * lv) * (thunder ? 1.5f : 1f) * WMul(3);
                        DamageEnemy(e, boltDmg, Hex("#ffcd75"));
                        if (TraitC(3))
                        {
                            // 번개 사슬: 주변 적 2마리에게 튕겨요
                            var chain = new List<Enemy>();
                            foreach (var en in enemies)
                            {
                                if (en == e || en.hp <= 0f) continue;
                                if ((en.tr.position - hitPos).sqrMagnitude < 16f) chain.Add(en);
                            }
                            chain.Sort((x, y) => (x.tr.position - hitPos).sqrMagnitude.CompareTo((y.tr.position - hitPos).sqrMagnitude));
                            for (int c = 0; c < chain.Count && c < 2; c++)
                            {
                                var link = Prim(PrimitiveType.Cube, null, (hitPos + chain[c].tr.position) / 2f + Vector3.up, new Vector3(0.12f, 0.12f, (chain[c].tr.position - hitPos).magnitude), Hex("#fff4a0")).transform;
                                link.rotation = Quaternion.LookRotation(chain[c].tr.position - hitPos);
                                fxs.Add(new Fx { tr = link, life = 0.15f, maxLife = 0.15f, from = link.localScale, to = new Vector3(0.01f, 0.01f, link.localScale.z) });
                                DamageEnemy(chain[c], boltDmg * 0.7f, Hex("#ffcd75"));
                            }
                        }
                    }
                    Play(sndBoom, 0.3f);
                }
            }

            // 11. 검 조종술: 가까운 적을 쫓아가 한 번 베고 주인공에게 돌아와요
            UpdateSwords(dt, skillLv[11]);

            // 9. 독 포션: 던지면 땅에 독 웅덩이가 생겨요
            lv = skillLv[9];
            if (lv > 0)
            {
                potionTimer -= dt;
                if (potionTimer <= 0f)
                {
                    // 쿨타임마다 가까운 적에게 던져요
                    potionTimer = Mathf.Max(1.5f, 4.2f - 0.3f * lv) * cdMul * RMul(9);
                    int count = 1; // 포션은 항상 1개 (레벨업하면 웅덩이가 커져요)
                    for (int c = 0; c < count; c++)
                    {
                        // 가장 가까운 적에게 던져요 (근처에 적이 없으면 주변 아무 곳에)
                        var near = Nearest(player.position, 11f);
                        float ang = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                        Vector3 tp = near != null ? near.tr.position : player.position + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * UnityEngine.Random.Range(2.5f, 8f);
                        tp.x = Mathf.Clamp(tp.x, -ArenaHalf, ArenaHalf);
                        tp.z = Mathf.Clamp(tp.z, -ArenaHalf, ArenaHalf);
                        var bottle = Prim(PrimitiveType.Capsule, null, player.position + Vector3.up, new Vector3(0.25f, 0.2f, 0.25f), Hex("#8fdc4a")).transform;
                        bottle.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                        potions.Add(new Potion { tr = bottle, start = player.position + Vector3.up, target = new Vector3(tp.x, 0f, tp.z) });
                    }
                    Play(sndShoot, 0.2f);
                }
            }
            for (int i = potions.Count - 1; i >= 0; i--)
            {
                var pt = potions[i];
                pt.t += dt / 0.5f;
                pt.tr.position = Vector3.Lerp(pt.start, pt.target, pt.t) + Vector3.up * Mathf.Sin(Mathf.Clamp01(pt.t) * Mathf.PI) * 2.5f;
                pt.tr.Rotate(400f * dt, 0f, 250f * dt);
                if (pt.t < 1f) continue;
                int plv = Mathf.Max(1, skillLv[9]);
                float rad = (1.6f + 0.2f * plv) * (TraitB(9) ? 2f : 1f) * AMul(9);
                float life = (3f + 0.4f * plv) * (TraitB(9) ? 2f : 1f) * AMul(9);
                SpawnPool(pt.target, rad, life, (4f + 2.5f * plv) * (Trait(9) ? 2f : 1f) * WMul(9), Hex("#5aa83a"), Hex("#a8f060"), Trait(9), TraitC(9));
                Burst(pt.target + Vector3.up * 0.3f, 1.2f, Hex("#8fdc4a"));
                Destroy(pt.tr.gameObject);
                potions.RemoveAt(i);
            }
            for (int i = pools.Count - 1; i >= 0; i--)
            {
                var pl = pools[i];
                pl.life -= dt;
                float fade = Mathf.Clamp01(pl.life / 0.4f) * Mathf.Clamp01((pl.maxLife - pl.life) / 0.2f);
                pl.tr.localScale = new Vector3(pl.radius * 2f * fade, 0.02f, pl.radius * 2f * fade);
                pl.bubble.localScale = new Vector3(0.7f, 1f, 0.7f) * (0.85f + 0.15f * Mathf.Sin(runTime * 6f + i));
                pl.tick -= dt;
                if (pl.tick <= 0f)
                {
                    pl.tick = 0.5f;
                    var inPool = new List<Enemy>();
                    foreach (var e in enemies)
                    {
                        Vector3 d = e.tr.position - pl.pos;
                        d.y = 0f;
                        if (d.magnitude < pl.radius + e.radius * 0.5f) inPool.Add(e);
                    }
                    var spread = new List<Enemy>();
                    var deaths = new List<Vector3>();
                    foreach (var e in inPool)
                    {
                        if (e.hp <= 0f) continue;
                        if (pl.slows) e.slow = 0.6f;
                        Vector3 at = e.tr.position;
                        DamageEnemy(e, pl.dmg, pl.col);
                        if (pl.poison && SetCount(4) >= 2 && e.hp <= 0f && deaths.Count < 3) deaths.Add(at);   // 역병 의사 2세트: 작은 웅덩이
                        if (pl.poison && SetCount(4) >= 3)                                                     // 역병 의사 3세트: 근처로 옮아가요
                            foreach (var en in enemies)
                                if (en.hp > 0f && !inPool.Contains(en) && !spread.Contains(en) && (en.tr.position - at).sqrMagnitude < 6.25f) { spread.Add(en); if (spread.Count >= 8) break; }
                    }
                    foreach (var en in spread) DamageEnemy(en, pl.dmg * 0.6f, pl.col);
                    foreach (var at in deaths) if (pools.Count < 40) SpawnPool(at, 0.9f, 2f, pl.dmg * 0.5f, Hex("#5aa83a"), Hex("#a8f060"), false, false);
                }
                if (pl.life <= 0f)
                {
                    if (pl.bomb)
                    {
                        // 독 폭탄: 사라질 때 크게 터져요
                        var boomList = new List<Enemy>();
                        foreach (var en in enemies)
                        {
                            Vector3 dd = en.tr.position - pl.pos;
                            dd.y = 0f;
                            if (en.hp > 0f && dd.magnitude < pl.radius * 1.3f + en.radius) boomList.Add(en);
                        }
                        foreach (var en in boomList) DamageEnemy(en, pl.dmg * 8f, Hex("#a8f060"));
                        Burst(pl.pos + Vector3.up * 0.4f, pl.radius * 1.3f, Hex("#8fdc4a"));
                        Play(sndBoom, 0.5f);
                    }
                    Destroy(pl.tr.gameObject);
                    pools.RemoveAt(i);
                }
            }

            // 화염구 날아가기, 폭발
            for (int i = fireballs.Count - 1; i >= 0; i--)
            {
                var f = fireballs[i];
                f.t += dt / 0.35f;
                Vector3 p = Vector3.Lerp(f.start, f.target + Vector3.up * 0.5f, f.t) + Vector3.up * Mathf.Sin(f.t * Mathf.PI) * 2f;
                f.tr.position = p;
                if (f.t < 1f) continue;
                Burst(f.target + Vector3.up * 0.3f, f.radius, Hex("#ef7d57"));
                Play(sndBoom, 0.4f);
                if (TraitC(2)) SpawnPool(f.target, f.radius * 0.8f, 3f, f.dmg * 0.15f, Hex("#c0402a"), Hex("#ffb060"), false, false);
                var fbHits = new List<Enemy>();
                foreach (var e in enemies)
                {
                    Vector3 d = e.tr.position - f.target;
                    d.y = 0f;
                    if (d.magnitude < f.radius + e.radius) fbHits.Add(e);
                }
                var chainBooms = new List<Vector3>();
                foreach (var e in fbHits)
                {
                    if (e.hp <= 0f) continue;
                    Vector3 at = e.tr.position;
                    DamageEnemy(e, f.dmg, Hex("#ef7d57"));
                    if (SetCount(2) >= 2 && e.hp > 0f) { e.burn = 2f; e.burnDps = f.dmg * 0.25f; }    // 화염술사 2세트: 불타요
                    if (SetCount(2) >= 3 && e.hp <= 0f && chainBooms.Count < 6) chainBooms.Add(at);    // 화염술사 3세트: 연쇄 폭발
                }
                foreach (var at in chainBooms)
                {
                    Burst(at + Vector3.up * 0.3f, 1.8f, Hex("#ff8a3d"));
                    var around = new List<Enemy>();
                    foreach (var en in enemies) { Vector3 dd = en.tr.position - at; dd.y = 0f; if (en.hp > 0f && dd.magnitude < 1.8f + en.radius) around.Add(en); }
                    foreach (var en in around) DamageEnemy(en, f.dmg * 0.5f, Hex("#ff8a3d"));
                }
                Destroy(f.tr.gameObject);
                fireballs.RemoveAt(i);
            }
        }

        void SpawnPool(Vector3 pos, float rad, float life, float dmg, Color col, Color inner, bool slows, bool bomb)
        {
            var puddle = Prim(PrimitiveType.Cylinder, null, pos + Vector3.up * 0.03f, new Vector3(rad * 2f, 0.02f, rad * 2f), col).transform;
            puddle.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            var bub = Prim(PrimitiveType.Cylinder, puddle, new Vector3(0f, 0.6f, 0f), new Vector3(0.7f, 1f, 0.7f), inner).transform;
            bub.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            pools.Add(new PoisonPool { tr = puddle, bubble = bub, pos = pos, radius = rad, life = life, maxLife = life, tick = 0f, dmg = dmg, slows = slows, bomb = bomb, col = inner, poison = inner == Hex("#a8f060") });
        }

        void UpdateSwords(float dt, int lv)
        {
            bool giant = TraitB(11);
            int want = (Trait(11) ? 9 : giant ? 3 : SwordCount(lv)) + (lv > 0 && SetCount(5) >= 2 ? 1 : 0);
            while (swords.Count > want)
            {
                var last = swords[swords.Count - 1];
                if (last.tr != null) Destroy(last.tr.gameObject);
                swords.RemoveAt(swords.Count - 1);
            }
            while (swords.Count < want)
            {
                var g = new GameObject("FlySword").transform;
                Prim(PrimitiveType.Cube, g, new Vector3(0f, 0f, 0.35f), new Vector3(0.12f, 0.04f, 0.9f), Hex("#e6f6ff"));
                Prim(PrimitiveType.Cube, g, new Vector3(0f, 0f, -0.12f), new Vector3(0.36f, 0.06f, 0.08f), Hex("#ffcd75"));
                Prim(PrimitiveType.Cube, g, new Vector3(0f, 0f, -0.25f), new Vector3(0.07f, 0.07f, 0.22f), Hex("#6b4a3a"));
                foreach (var r in g.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = ShadowCastingMode.Off;
                g.position = player.position + Vector3.up * 1.6f;
                swords.Add(new FlySword { tr = g, wait = 0.2f * swords.Count });
            }
            if (want == 0) return;
            bool trait = Trait(11);
            float speed = (11f + 2f * lv) * (trait ? 1.6f : 1f) / RMul(11);
            float dmg = (14f + 6f * lv) * (giant ? 3f : 1f) * WMul(11);
            for (int i = 0; i < swords.Count; i++)
            {
                var sw = swords[i];
                sw.tr.localScale = Vector3.one * (giant ? 3f : 1f);
                // 주인공 곁에 둥둥 떠 있는 자리
                float a = runTime * 1.5f + i * Mathf.PI * 2f / swords.Count;
                Vector3 home = player.position + new Vector3(Mathf.Cos(a) * 0.9f, 1.7f + 0.15f * Mathf.Sin(runTime * 3f + i), Mathf.Sin(a) * 0.9f);
                if (sw.mode == 0)
                {
                    sw.tr.position = Vector3.Lerp(sw.tr.position, home, 1f - Mathf.Exp(-dt * 10f));
                    sw.tr.rotation = Quaternion.Slerp(sw.tr.rotation, Quaternion.Euler(-80f, a * Mathf.Rad2Deg, 0f), 1f - Mathf.Exp(-dt * 8f));
                    sw.wait -= dt;
                    if (sw.wait <= 0f)
                    {
                        // 가까운 적부터, 다른 검이 노리는 적은 되도록 피해요
                        // 검마다 서로 다른 적을 노려요: 다른 검이 쫓고 있는 적은 건너뛰고, 남은 적이 없으면 잠깐 기다려요
                        var list = NearestList(11f * AMul(11), 64);
                        Enemy pick = null;
                        foreach (var cand in list)
                        {
                            bool taken = false;
                            foreach (var o in swords) if (o != sw && o.target == cand) { taken = true; break; }
                            if (!taken) { pick = cand; break; }
                        }
                        if (pick != null) { sw.target = pick; sw.mode = 1; sw.pierced.Clear(); sw.bounces = 0; }
                        else sw.wait = 0.05f;
                    }
                }
                // 돌아오는 길에도 부딪히는 적을 베요. 특성이면 가는 길의 적도 모두 찔러요
                if (sw.mode == 2 || (trait && sw.mode == 1)) SwordPierce(sw, dmg);
                if (sw.mode == 0) { }
                else if (sw.mode == 1)
                {
                    if (sw.target == null || sw.target.hp <= 0f || sw.target.tr == null) { sw.target = null; sw.mode = 2; continue; }
                    Vector3 tp = sw.target.tr.position + Vector3.up * (sw.target.boss ? 2f : 0.8f);
                    Vector3 to = tp - sw.tr.position;
                    sw.tr.position += to.normalized * Mathf.Min(to.magnitude, speed * dt);
                    if (to.sqrMagnitude > 0.01f) sw.tr.rotation = Quaternion.LookRotation(to);
                    if (to.magnitude < (giant ? 1.2f : 0.5f) + sw.target.radius * 0.6f)
                    {
                        var hitTarget = sw.target;
                        sw.target = null;
                        sw.mode = 2;
                        Burst(sw.tr.position, 0.7f, Hex("#e6f6ff"));
                        if (!sw.pierced.Contains(hitTarget)) { sw.pierced.Add(hitTarget); DamageEnemy(hitTarget, dmg, Hex("#9cdcff")); }
                        if (giant)
                        {
                            // 대검: 맞은 자리 주변도 베요
                            Vector3 hp0 = sw.tr.position;
                            var around = new List<Enemy>();
                            foreach (var en in enemies)
                            {
                                Vector3 dd = en.tr.position - hp0;
                                dd.y = 0f;
                                if (en.hp > 0f && !sw.pierced.Contains(en) && dd.magnitude < 2.2f + en.radius) around.Add(en);
                            }
                            foreach (var en in around) { sw.pierced.Add(en); DamageEnemy(en, dmg * 0.6f, Hex("#9cdcff")); }
                            Burst(hp0, 2.2f, Hex("#9cdcff"));
                        }
                        if (TraitC(11) && sw.bounces < 2)
                        {
                            // 회오리 검: 근처의 다른 적에게 바로 튕겨 가요
                            Enemy next = null;
                            float best = 36f;
                            foreach (var en in enemies)
                            {
                                if (en.hp <= 0f || sw.pierced.Contains(en)) continue;
                                float dd = (en.tr.position - sw.tr.position).sqrMagnitude;
                                if (dd < best) { best = dd; next = en; }
                            }
                            if (next != null) { sw.bounces++; sw.target = next; sw.mode = 1; }
                        }
                    }
                }
                else
                {
                    Vector3 to = home - sw.tr.position;
                    sw.tr.position += to.normalized * Mathf.Min(to.magnitude, speed * 1.4f * dt);
                    if (to.sqrMagnitude > 0.01f) sw.tr.rotation = Quaternion.LookRotation(to);
                    if (to.magnitude < 0.6f) { sw.mode = 0; sw.wait = (trait ? 0.1f : Mathf.Max(0.2f, 0.7f - 0.07f * lv)) * RMul(11); }
                }
            }
        }

        void SwordPierce(FlySword sw, float dmg)
        {
            Vector3 sp = sw.tr.position;
            sp.y = 0f;
            List<Enemy> hits = null;
            foreach (var e in enemies)
            {
                if (e.hp <= 0f || sw.pierced.Contains(e)) continue;
                Vector3 d = e.tr.position - sp;
                d.y = 0f;
                if (d.magnitude < e.radius + 0.55f) (hits ??= new List<Enemy>()).Add(e);
            }
            if (hits == null) return;
            foreach (var e in hits)
            {
                sw.pierced.Add(e);
                DamageEnemy(e, dmg, Hex("#9cdcff"));
            }
        }

        // 가까운 적부터 n마리 (범위 안)
        List<Enemy> NearestList(float range, int n)
        {
            var list = new List<Enemy>();
            Vector3 p = player.position;
            foreach (var e in enemies)
            {
                Vector3 d = e.tr.position - p;
                d.y = 0f;
                if (d.sqrMagnitude <= range * range && e.hp > 0f) list.Add(e);
            }
            list.Sort((x, y) => (x.tr.position - p).sqrMagnitude.CompareTo((y.tr.position - p).sqrMagnitude));
            if (list.Count > n) list.RemoveRange(n, list.Count - n);
            return list;
        }

        Enemy RandomEnemy(float range)
        {
            int start = UnityEngine.Random.Range(0, Mathf.Max(1, enemies.Count));
            for (int k = 0; k < enemies.Count; k++)
            {
                var e = enemies[(start + k) % enemies.Count];
                if ((e.tr.position - player.position).sqrMagnitude < range * range) return e;
            }
            return null;
        }

        void FireArrow(Vector3 dir, float dmg, int pierce)
        {
            var tr = Prim(PrimitiveType.Capsule, null, player.position + Vector3.up * 0.9f + dir * 0.6f, new Vector3(0.18f, 0.35f, 0.18f), Hex("#73eff7")).transform;
            tr.rotation = Quaternion.LookRotation(dir) * Quaternion.Euler(90f, 0f, 0f);
            tr.localScale = new Vector3(0.18f, 0.35f, 0.18f) * Mathf.Sqrt(AMul(0));
            bullets.Add(new Bullet { tr = tr, dir = dir, life = 1.3f * AMul(0), dmg = dmg, speed = 15f, pierce = pierce, boom = SetCount(0) >= 3 });
        }

        void UpdateBullets(float dt)
        {
            for (int i = bullets.Count - 1; i >= 0; i--)
            {
                var b = bullets[i];
                b.tr.position += b.dir * b.speed * dt;
                b.life -= dt;
                bool dead = b.life <= 0f;
                if (!dead)
                {
                    for (int j = enemies.Count - 1; j >= 0; j--)
                    {
                        if (j >= enemies.Count) continue;   // 폭발 화살로 여러 마리가 한꺼번에 죽었을 때
                        var e = enemies[j];
                        if (b.hit.Contains(e)) continue;
                        Vector3 d = e.tr.position - b.tr.position;
                        d.y = 0f;
                        if (d.magnitude < e.radius + 0.25f)
                        {
                            b.hit.Add(e);
                            Vector3 hitAt = e.tr.position;
                            DamageEnemy(e, b.dmg, Hex("#73eff7"));
                            if (b.boom)
                            {
                                // 사냥꾼 3세트: 폭발 화살
                                Burst(hitAt + Vector3.up * 0.5f, 1.6f, Hex("#73eff7"));
                                var near = new List<Enemy>();
                                foreach (var en in enemies) { Vector3 dd = en.tr.position - hitAt; dd.y = 0f; if (en != e && en.hp > 0f && dd.magnitude < 1.6f + en.radius) near.Add(en); }
                                foreach (var en in near) DamageEnemy(en, b.dmg * 0.5f, Hex("#73eff7"));
                            }
                            if (b.pierce-- <= 0) { dead = true; break; }
                        }
                    }
                }
                if (dead)
                {
                    Destroy(b.tr.gameObject);
                    bullets.RemoveAt(i);
                }
            }
        }

        // ---------- 보석, 골드 ----------
        // 경험치 구슬 등급: 파랑(작음) < 노랑 < 핑크(큼)
        static readonly float[] GemXp = { 1f, 5f, 20f };
        static readonly Color[] GemCol = { Hex("#41a6f6"), Hex("#f7e26b"), Hex("#ff6b8b") };
        static readonly float[] GemSize = { 0.16f, 0.21f, 0.28f };   // 작게
        static int GemTier(float value) => value >= 10f ? 2 : value >= 3f ? 1 : 0;

        Pickup SpawnPickup(Vector3 p, float value, bool coin)
        {
            int tier = GemTier(value);
            var tr = coin
                ? Prim(PrimitiveType.Cylinder, null, p + Vector3.up * 0.3f, new Vector3(0.38f, 0.04f, 0.38f), Hex("#ffcd75")).transform
                : Prim(PrimitiveType.Cube, null, p + Vector3.up * 0.3f, Vector3.one * GemSize[tier], GemCol[tier]).transform;
            if (coin) tr.rotation = Quaternion.Euler(90f, 0f, 0f);
            Transform halo = null;
            if (!coin)
            {
                // 네온처럼: 스스로 빛나는 재질 + 주위의 은은한 빛 번짐
                var r = tr.GetComponent<Renderer>();
                r.sharedMaterial = GemMat(tier);
                r.shadowCastingMode = ShadowCastingMode.Off;
                var hg = new GameObject("GemGlow");
                halo = hg.transform;
                halo.position = tr.position;
                var sr = hg.AddComponent<SpriteRenderer>();
                sr.sprite = GlowSprite;
                Color hc = GemCol[tier];
                hc.a = 0.55f;
                sr.color = hc;
                halo.localScale = Vector3.one * (GemSize[tier] * 4.2f);
            }
            var pk = new Pickup { tr = tr, value = value, coin = coin, halo = halo, tier = tier };
            pickups.Add(pk);
            return pk;
        }

        // 필드 곳곳에 경험치 구슬이 저절로 생겨요 (파랑이 흔하고, 노랑, 핑크 순으로 귀해요)
        void SpawnFieldGems(float dt)
        {
            gemTimer -= dt;
            if (gemTimer > 0f) return;
            gemTimer = 1.2f;
            int fieldCount = 0;
            foreach (var g in pickups) if (g.field) fieldCount++;
            if (fieldCount >= 45 || pickups.Count >= 340) return;
            float r = UnityEngine.Random.value;
            int tier = r < 0.05f ? 2 : r < 0.25f ? 1 : 0;
            float ang = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            Vector3 p = player.position + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * UnityEngine.Random.Range(6f, 22f);
            p.x = Mathf.Clamp(p.x, -ArenaHalf + 1f, ArenaHalf - 1f);
            p.z = Mathf.Clamp(p.z, -ArenaHalf + 1f, ArenaHalf - 1f);
            SpawnPickup(p, GemXp[tier], false).field = true;
        }

        void UpdatePickups(float dt)
        {
            Vector3 pp = player.position + Vector3.up * 0.3f;
            for (int i = pickups.Count - 1; i >= 0; i--)
            {
                var g = pickups[i];
                Vector3 d = pp - g.tr.position;
                float dist = d.magnitude;
                if (!g.pulled && dist < magnet) g.pulled = true;
                if (!g.pulled && magnet > 0f && dist < magnet * 2.5f) g.tr.position += d.normalized * 0.6f * dt; // 멀리 있는 보석도 천천히 다가옴
                if (g.pulled) g.tr.position += d.normalized * Mathf.Min(dist, Mathf.Max(12f, 10f + (magnet - dist) * 3f) * dt);
                if (g.coin) g.tr.Rotate(0f, 0f, 180f * dt, Space.Self);
                else
                {
                    g.tr.rotation = Quaternion.Euler(45f, runTime * 120f, 45f);
                    var gp = g.tr.position;
                    gp.y = 0.35f + 0.08f * Mathf.Sin(runTime * 4f + i);   // 둥실둥실
                    g.tr.position = gp;
                    if (g.halo != null)
                    {
                        g.halo.position = gp;
                        g.halo.rotation = cam.transform.rotation;      // 늘 카메라를 보게
                        float pulse = 1f + 0.18f * Mathf.Sin(runTime * 6f + i * 1.3f);
                        g.halo.localScale = Vector3.one * (GemSize[g.tier] * 4.2f * pulse);
                    }
                }
                if (dist < 0.8f)
                {
                    if (g.coin)
                    {
                        float gain = g.value * (1f + runTime / 120f) * (1f + 0.15f * treeLv[8]) * StageGold(stage);
                        runGold += gain;
                        Play(sndCoin, 0.3f);
                    }
                    else
                    {
                        GainXp(g.value);
                        Play(sndPickup, 0.18f);
                    }
                    Destroy(g.tr.gameObject);
                    if (g.halo != null) Destroy(g.halo.gameObject);
                    pickups.RemoveAt(i);
                }
            }
        }

        void GainXp(float v)
        {
            xp += v * (1f + 0.1f * treeLv[9]);   // 스킬 트리: 지혜
            if (xp >= xpNeed && state == State.Playing)
            {
                xp -= xpNeed;
                lastXpCost = xpNeed;
                level++;
                xpNeed = Mathf.Round(5f + level * 3.5f + level * level * 0.35f);
                OpenLevelUp();
            }
        }

        // ---------- 레벨업 ----------
        float CardWeight(int skill) => (IsAttackSkill(skill) ? 3f : 1f) * (skillLv[skill] > 0 ? 2.5f : 1f);

        void OpenLevelUp()
        {
            var pool = new List<int>();
            for (int i = 0; i < SkillName.Length; i++)
                if (skillLv[i] < SkillMaxOf(i)) pool.Add(i);
            for (int k = 0; k < 3; k++)
            {
                int pick = -1;
                if (pool.Count > 0)
                {
                    // 공격 기술은 3배, 이미 찍은 기술은 2.5배 더 잘 나와요
                    float total = 0f;
                    foreach (int c in pool) total += CardWeight(c);
                    float roll = UnityEngine.Random.value * total;
                    int idx = pool.Count - 1;
                    for (int j = 0; j < pool.Count; j++)
                    {
                        roll -= CardWeight(pool[j]);
                        if (roll <= 0f) { idx = j; break; }
                    }
                    pick = pool[idx];
                    pool.RemoveAt(idx);
                }
                cardSkill[k] = pick;
                bool show = pick >= 0 || k == 0;
                cardBtn[k].t.gameObject.SetActive(show);
                cardIcon[k].gameObject.SetActive(show);
                cardTitle[k].gameObject.SetActive(show);
                cardDesc[k].gameObject.SetActive(show);
                cardLv[k].gameObject.SetActive(show);
                if (pick < 0)
                {
                    cardIcon[k].color = Hex("#ff6b8b");
                    cardTitle[k].text = "회복 물약";
                    cardDesc[k].text = "체력을 모두 회복해요";
                    cardLv[k].text = "";
                    continue;
                }
                cardIcon[k].color = SkillColor[pick];
                cardTitle[k].text = SkillName[pick];
                bool trait = skillLv[pick] == SkillMaxOf(pick) - 1 && !IsPassive(pick);
                bool choose = trait && IsAttackSkill(pick);
                if (trait) cardTitle[k].text = SkillName[pick] + " ★ " + (choose ? "특성 선택" : TraitName[pick]);
                cardDesc[k].text = skillLv[pick] == 0 ? SkillDesc[pick] : choose ? "특성 3개 중 하나를 골라요" : trait ? TraitDesc[pick] : UpgradeDesc(pick, skillLv[pick] + 1);
                cardLv[k].text = skillLv[pick] == 0 ? "new!" : trait ? "특성!" : "Lv." + skillLv[pick] + " → " + (skillLv[pick] + 1);
            }
            skipLabel.transform.parent.gameObject.SetActive(true);
            Play(sndLevel, 0.7f);
            SetState(State.LevelUp);
        }

        // 8레벨: 특성 두 개 중 하나 고르기
        void OpenTraitPick(int skill)
        {
            traitPickSkill = skill;
            for (int k = 0; k < 3; k++)
            {
                bool show = true;
                cardBtn[k].t.gameObject.SetActive(show);
                cardIcon[k].gameObject.SetActive(show);
                cardTitle[k].gameObject.SetActive(show);
                cardDesc[k].gameObject.SetActive(show);
                cardLv[k].gameObject.SetActive(show);
                if (!show) continue;
                cardIcon[k].color = k == 0 ? SkillColor[skill] : Color.Lerp(SkillColor[skill], k == 1 ? Hex("#ff6b8b") : Hex("#ffcd75"), 0.5f);
                cardTitle[k].text = "★ " + (k == 0 ? TraitName[skill] : k == 1 ? TraitNameB[skill] : TraitNameC[skill]);
                cardDesc[k].text = k == 0 ? TraitDesc[skill] : k == 1 ? TraitDescB[skill] : TraitDescC[skill];
                cardLv[k].text = SkillName[skill] + " 특성";
            }
            skipLabel.transform.parent.gameObject.SetActive(false);
            Play(sndLevel, 0.8f);
            SetState(State.LevelUp);
        }

        // 이미 가진 기술을 올릴 때 무엇이 좋아지는지 (to = 올라갈 레벨)
        static string UpgradeDesc(int s, int to)
        {
            int from = to - 1;
            switch (s)
            {
                case 0:
                {
                    string extra = to == 2 || to == 4 || to == 6 ? ", 화살 +1발" : to == 3 ? ", 적 1마리 관통" : to == 5 ? ", 적 2마리 관통" : "";
                    return "데미지 " + (10 + 5 * from) + " → " + (10 + 5 * to) + extra;
                }
                case 1: return "칼날 " + (from + 1) + " → " + (to + 1) + "개, 데미지 " + (7 + 3 * from) + " → " + (7 + 3 * to) + ", 더 넓고 빠르게";
                case 2: return "데미지 " + (22 + 10 * from) + " → " + (22 + 10 * to) + ", 폭발 범위 증가, 쿨타임 -0.3초";
                case 3: return "번개 " + from + " → " + to + "줄기, 데미지 " + (18 + 9 * from) + " → " + (18 + 9 * to) + ", 쿨타임 -0.2초";
                case 4: return "모든 공격 데미지 +15% 더";
                case 5: return "모든 스킬 쿨타임 -8% 더";
                case 6: return "이동 속도 +10% 더";
                case 7: return "최대 체력 +20 더, 체력 회복";
                case 8: return "끌어당기는 범위 +1.5칸 더";
                case 9:
                {
                    string extra = "";
                    return "독 데미지 " + (4 + 2.5f * from).ToString("0.#", CultureInfo.InvariantCulture) + " → " + (4 + 2.5f * to).ToString("0.#", CultureInfo.InvariantCulture)
                        + ", 웅덩이 더 넓고 오래" + extra;
                }
                case 11: return "검 " + SwordCount(from) + " → " + SwordCount(to) + "자루, 데미지 " + (14 + 6 * from) + " → " + (14 + 6 * to);
                case 10: return "쿨타임 " + Mathf.Max(8, 20 - 2 * (from - 1)) + "초 → " + Mathf.Max(8, 20 - 2 * (to - 1)) + "초";
            }
            return SkillDesc[s];
        }

        void SkipLevelUp()
        {
            float back = Mathf.Max(1f, Mathf.Round(lastXpCost * 0.2f));
            SetState(State.Playing);
            SpawnFloater(player.position + Vector3.up * 2.2f, "경험치 +" + back, Hex("#41a6f6"), 0.4f);
            xp += back;
            if (NextStartLevelUp()) return;
            if (xp >= xpNeed) GainXp(0f);
        }

        void PickSkill(int card)
        {
            if (traitPickSkill >= 0)
            {
                int ts = traitPickSkill;
                traitPickSkill = -1;
                traitPick[ts] = card + 1;
                ShowBanner("특성 획득! " + (card == 0 ? TraitName[ts] : card == 1 ? TraitNameB[ts] : TraitNameC[ts]), Hex("#ffcd75"));
                skipLabel.transform.parent.gameObject.SetActive(true);
                SetState(State.Playing);
                if (NextStartLevelUp()) return;
                if (xp >= xpNeed) GainXp(0f);
                return;
            }
            int s = cardSkill[card];
            if (s < 0) hp = maxHp;
            else
            {
                skillLv[s]++;
                bool trait = skillLv[s] == SkillMaxOf(s) && !IsPassive(s);
                switch (s)
                {
                    case 4: if (!trait) dmgMul += 0.15f; break;               // 특성: 광전사 (DamageEnemy에서)
                    case 5: cdMul *= trait ? 0.8f : 0.92f; break;
                    case 6: moveSpeed *= trait ? 1.25f : 1.1f; break;
                    case 7: if (!trait) maxHp += 20f; hp = Mathf.Min(maxHp, hp + maxHp * 0.3f); break;  // 특성: 재생 (UpdateRun에서)
                    case 8: magnet += trait ? 5f : 1.5f; break;
                }
                if (trait && IsAttackSkill(s)) { OpenTraitPick(s); return; }   // 공격 기술 8레벨: 특성 고르기 화면으로
                if (trait) ShowBanner("특성 획득! " + TraitName[s], Hex("#ffcd75"));
            }
            SetState(State.Playing);
            // 한 번에 여러 레벨이 오르면 이어서 고르기
            if (NextStartLevelUp()) return;
            if (xp >= xpNeed) GainXp(0f);
        }

        // ---------- 연출 ----------
        void SpawnFloater(Vector3 p, string s, Color col, float h)
        {
            if (floaters.Count > 80) return;
            var go = new GameObject("Dmg");
            go.transform.position = p + new Vector3(UnityEngine.Random.Range(-0.3f, 0.3f), 0f, 0f);
            var tm = go.AddComponent<TextMesh>();
            if (font != null) tm.font = font;
            tm.fontSize = 48;
            tm.characterSize = h / 4.8f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = col;
            tm.text = s;
            var mr = go.GetComponent<MeshRenderer>();
            if (font != null) mr.sharedMaterial = font.material;
            mr.sortingOrder = 500;
            floaters.Add(new Floater { tm = tm, life = 0.7f, maxLife = 0.7f, vel = new Vector3(0f, 2.2f, 0f), col = col });
        }

        void Burst(Vector3 p, float size, Color col)
        {
            var tr = Prim(PrimitiveType.Sphere, null, p, Vector3.one * 0.2f, col).transform;
            tr.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            fxs.Add(new Fx { tr = tr, life = 0.25f, maxLife = 0.25f, from = Vector3.one * size * 0.6f, to = Vector3.one * 0.01f });
        }

        void ShowBanner(string s, Color col)
        {
            var go = new GameObject("Banner");
            go.transform.SetParent(uiRoot, false);
            var tm = Text(go.transform, s, new Vector2(0f, 3.2f), 0.7f, col, TextAnchor.MiddleCenter, 40);
            floaters.Add(new Floater { tm = tm, life = 2.2f, maxLife = 2.2f, vel = Vector3.zero, col = col });
        }

        void UpdateEffects(float gameDt, float realDt)
        {
            Quaternion face = cam.transform.rotation;
            for (int i = floaters.Count - 1; i >= 0; i--)
            {
                var f = floaters[i];
                f.life -= realDt;
                if (f.life <= 0f)
                {
                    Destroy(f.tm.transform.parent != null && f.tm.transform.parent.name == "Banner" ? f.tm.transform.parent.gameObject : f.tm.gameObject);
                    floaters.RemoveAt(i);
                    continue;
                }
                if (f.tm.transform.parent == null)
                {
                    f.tm.transform.position += f.vel * realDt;
                    f.tm.transform.rotation = face;
                }
                var c = f.col;
                c.a = Mathf.Clamp01(f.life / f.maxLife * 2f);
                f.tm.color = c;
            }
            for (int i = fxs.Count - 1; i >= 0; i--)
            {
                var f = fxs[i];
                f.life -= realDt;
                if (f.life <= 0f)
                {
                    Destroy(f.tr.gameObject);
                    fxs.RemoveAt(i);
                    continue;
                }
                f.tr.localScale = Vector3.Lerp(f.to, f.from, f.life / f.maxLife);
            }
        }

        void RefreshHud()
        {
            hudTop.localPosition = new Vector3(0f, uiH, 0f);
            xpFill.transform.localPosition = new Vector3(-uiW, -0.22f, 0f);
            xpFill.transform.localScale = new Vector3(2f * uiW * Mathf.Clamp01(xp / xpNeed), 0.44f, 1f);
            levelText.text = "Lv." + level;
            timerText.text = FormatTime(runTime);
            timerText.color = state == State.Playing && BossHoldsTime() ? Hex("#e43b44") : Color.white;   // 시간이 멈추면 빨간 글씨
            killText.text = "처치 " + kills;
            killText.transform.localPosition = new Vector3(-uiW + 0.3f, -0.95f, 0f);
            goldText.text = "골드 " + Mathf.RoundToInt(runGold);
            goldText.transform.localPosition = new Vector3(-uiW + 0.3f, -1.45f, 0f);
            pauseBtn.t.localPosition = new Vector3(uiW - 0.65f, -1.1f, 0f);
            hpFill.transform.localScale = new Vector3(3.4f * Mathf.Clamp01(hp / maxHp), 0.28f, 1f);
            Enemy boss = null;
            foreach (var en in enemies) if (en.boss && en.hp > 0f && (boss == null || en.kind > boss.kind)) boss = en;
            bossBar.SetActive(boss != null && bossIntroT <= 0f);
            if (boss != null)
            {
                bossFill.transform.localScale = new Vector3(6.6f * Mathf.Clamp01(boss.hp / boss.maxHp), 0.4f, 1f);
                bossName.text = (boss.kind == 5 ? "빨간 해골왕" : "해골 왕") + "  " + Mathf.CeilToInt(boss.hp) + " / " + Mathf.CeilToInt(boss.maxHp);
            }
            float v = Mathf.Clamp01(hurtFlash / 0.25f) * 0.35f + (hp < maxHp * 0.25f ? 0.08f + 0.06f * Mathf.Sin(Time.time * 6f) : 0f);
            hurtVignette.color = new Color(0.9f, 0.1f, 0.1f, state == State.Playing ? v : 0f);
        }

        // ===================== 도우미 =====================
        static string FormatTime(float s)
        {
            int t = Mathf.FloorToInt(s);
            return (t / 60).ToString("00", Inv) + ":" + (t % 60).ToString("00", Inv);
        }

        static Color Hex(string h)
        {
            ColorUtility.TryParseHtmlString(h, out var c);
            return c;
        }

        static Sprite white, whiteLeft, circle;

        static Sprite WhiteSprite => white != null ? white : (white = MakeSolid(new Vector2(0.5f, 0.5f)));
        static Sprite WhiteLeft => whiteLeft != null ? whiteLeft : (whiteLeft = MakeSolid(new Vector2(0f, 0.5f)));

        static Sprite MakeSolid(Vector2 pivot)
        {
            var t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            var px = new Color32[16];
            for (int i = 0; i < 16; i++) px[i] = new Color32(255, 255, 255, 255);
            t.SetPixels32(px);
            t.Apply();
            return Sprite.Create(t, new Rect(0, 0, 4, 4), pivot, 4);
        }

        static Sprite glow;
        static Sprite GlowSprite
        {
            get
            {
                if (glow != null) return glow;
                const int n = 64;
                var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
                var px = new Color32[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                        float r = Mathf.Sqrt(dx * dx + dy * dy);
                        float a = Mathf.Clamp01(1f - r);
                        a = a * a;
                        px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                    }
                t.SetPixels32(px);
                t.Apply();
                glow = Sprite.Create(t, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
                return glow;
            }
        }

        readonly Material[] gemMats = new Material[3];
        Material GemMat(int tier)
        {
            if (gemMats[tier] == null) gemMats[tier] = GlowMat(Color.Lerp(GemCol[tier], Color.white, 0.25f), 2.5f);
            return gemMats[tier];
        }

        static Sprite CircleSprite
        {
            get
            {
                if (circle != null) return circle;
                const int n = 64;
                var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
                var px = new Color32[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = x + 0.5f - n / 2f, dy = y + 0.5f - n / 2f;
                        float a = Mathf.Clamp01(n / 2f - Mathf.Sqrt(dx * dx + dy * dy));
                        px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                    }
                t.SetPixels32(px);
                t.Apply();
                circle = Sprite.Create(t, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
                return circle;
            }
        }

        void OnApplicationPause(bool paused)
        {
            if (paused && state == State.Playing) ShowPause();
        }
    }
}
