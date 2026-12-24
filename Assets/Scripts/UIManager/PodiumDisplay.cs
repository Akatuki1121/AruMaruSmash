using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.TextCore.Text;

/// <summary>
/// リザルトの表彰台。1Pから4Pの順に並べ、台の高さで順位を見せる。
/// キャラクターは Game で使うプレイヤー用プレハブ(Arumajiro Prefab 0..3)を複製し、
/// 操作・物理まわりのコンポーネントを外して見た目だけにして使う。
/// 台やカメラ位置はコードで作る(シーンに置くのはこのコンポーネントだけ)
/// 登場は下位から順に台が上から落ちてきて、1位の登場で真上から紙吹雪が降り注ぐ。
/// 背景は暗い単色(ぼかし背景は useBackdrop をオンにすると出る)。
/// 柱は下の文字部分まで延ばし、成績はその前面に濃い色の文字で数行に分けて出す。
/// その後は順位に応じた喜ぶ動き(跳ねる・回る・揺れる)を続ける
/// </summary>
public class PodiumDisplay : MonoBehaviour
{
    [Header("キャラクター(要素番号 = プレイヤー番号。0 = 1P)")]
    [SerializeField] private GameObject[] characterPrefabs;

    [Header("表彰台プレハブ")]
    [SerializeField] private GameObject podiumPrefab;

    [Header("王冠")]
    [SerializeField] private GameObject crownPrefab;
    [SerializeField] private Vector3 crownOffset = new Vector3(0f, 0.1f, 0f);

    [Header("配置")]
    [Tooltip("台と台の間隔(ワールド単位)。台の幅もこれに合わせて連結する")]
    [SerializeField] private float podiumSpacing = 3.6f;

    [Tooltip("キャラクター(丸まった球の部分)の直径。元モデルの大きさに関係なく、この大きさに揃える")]
    [SerializeField] private float characterWorldHeight = 3.0f;

    [Tooltip("キャラクターのY回転。カメラの方を向かない場合はここを変える(0 / 90 / 180 / 270)")]
    [SerializeField] private float characterYaw = 180f;

    [Header("演出")]
    [Tooltip("下位から1つずつ発表する間隔(秒)")]
    [SerializeField] private float revealInterval = 0.7f;

    [Tooltip("台が落ちて着地するまでの時間(秒)。着地後の小さな弾みは含まない")]
    [SerializeField] private float dropDuration = 0.45f;

    [Tooltip("台が落ちてくる高さ(ワールド単位)")]
    [SerializeField] private float dropHeight = 2.6f;

    [Tooltip("1位登場時に真上から降らせる紙吹雪の量")]
    [FormerlySerializedAs("crackerBurstCount")]
    [SerializeField] private int confettiBurstCount = 240;

    [Tooltip("1位の跳ねる高さ")]
    [SerializeField] private float hopHeightFirst = 0.55f;

    [Tooltip("2位・3位の跳ねる高さ")]
    [SerializeField] private float hopHeightOther = 0.22f;

    [Header("背景")]
    [Tooltip("オンにすると、ステージ背景の画像をぼかした背景板を出す。オフの間は暗い単色の背景")]
    [SerializeField] private bool useBackdrop = false;

    [Tooltip("ステージ背景の画像(Assets/UI_Assets/ステージ背景.png)。ぼかして背景に使う")]
    [SerializeField] private Texture2D backdropTexture;

    [Tooltip("背景のぼかしの強さ。ぼかした画像の横幅で、小さいほど強くぼける")]
    [SerializeField] private int backdropBlurWidth = 128;

    [Tooltip("背景の暗さ。1で元の明るさ、小さいほど暗くして見出しや台を立たせる")]
    [SerializeField] private float backdropDarkness = 0.68f;

    [Header("カメラ")]
    [Tooltip("オンにすると、再生時にカメラを表彰台が収まる位置へ動かす")]
    [SerializeField] private bool setupCamera = true;

    // カメラ位置は固定値(台が高くなった分、以前より少し引いてある)
    private static readonly Vector3 CAMERA_POSITION = new Vector3(0f, 4.4f, -19.8f);
    private static readonly Vector3 CAMERA_LOOK_AT = new Vector3(0f, 4.0f, 0f);
    private const float CAMERA_FIELD_OF_VIEW = 40f;

    private const float PODIUM_DEPTH = 1.6f;
    private const float TOP_SLAB_HEIGHT = 0.14f;

    // 順位で高さが変わる台の上部の底の高さ。柱自体は成績の文字の下、地面まで延ばす
    private const float PODIUM_BASE_HEIGHT = 2.1f;

    // プレイヤーの色(1P赤 / 2P青 / 3P黄 / 4P緑)。名札と紙吹雪に使う
    private static readonly Color[] PLAYER_COLORS =
    {
        new Color(0.91f, 0.28f, 0.25f),
        new Color(0.25f, 0.44f, 0.91f),
        new Color(0.95f, 0.72f, 0.25f),
        new Color(0.31f, 0.75f, 0.35f),
    };

    /// <summary>1人分の台とキャラクターと演出の状態</summary>
    private class Slot
    {
        public MatchStats.Entry entry;
        public float x;
        public float height;
        public Transform blockGroup;
        public Transform character;
        public Vector3 characterBasePosition;
        public Vector3 characterBaseScale;
        public Transform crown;
        public Vector3 crownBaseScale;
        public TextMeshPro scoreText;
        public Transform textGroup;
        public float revealTime;   // Show開始からの秒数
    }

    private readonly List<GameObject> spawned = new List<GameObject>();
    private readonly List<Material> spawnedMaterials = new List<Material>();
    private readonly List<Mesh> spawnedMeshes = new List<Mesh>();
    private readonly List<Slot> slots = new List<Slot>();
    private RenderTexture backdropBlurred;
    private ParticleSystem confetti;
    private float showStartTime;
    private float confettiTime = -1f;
    private bool confettiBurstDone;
    private Vector3 confettiOrigin;
    private Vector3 winnerTarget;
    private readonly List<Light> spotLights = new List<Light>();
    private readonly List<Material> spotConeMaterials = new List<Material>();
    private Texture2D spotConeTexture;
    private float spotlightTime = -1f;   // スポットライトが点き始める時刻(Show開始からの秒数)

    /// <summary>順位表(スコア降順)を受け取って表彰台を組み立てる</summary>
    public void Show(List<MatchStats.Entry> ranking, TMP_Text[] playerTexts)
    {
        Clear();
        showStartTime = Time.time;

        Camera cam = Camera.main;
        if (setupCamera && cam != null)
        {
            cam.transform.position = CAMERA_POSITION;
            cam.transform.LookAt(CAMERA_LOOK_AT);
            cam.fieldOfView = CAMERA_FIELD_OF_VIEW;
        }

        // 成績は台の下に3Dテキストで出すので、UIテキストは隠す
        TMP_FontAsset font = null;
        if (playerTexts != null)
        {
            foreach (TMP_Text text in playerTexts)
            {
                if (text == null) continue;
                if (font == null) font = text.font;
                text.gameObject.SetActive(false);
            }
        }
        if (font == null) font = TMP_Settings.defaultFontAsset;

        List<MatchStats.Entry> order = new List<MatchStats.Entry>(ranking);
        AddMissingCharacters(order);
        // 並びは1Pから4Pの固定。高さだけ順位で変わる
        order.Sort((a, b) => a.playerIndex.CompareTo(b.playerIndex));
        int n = order.Count;
        if (n == 0) return;

        if (useBackdrop) CreateBackdrop();
        CreateConfetti();

        // 発表は下位から。同順位は同じタイミング
        int worstRank = 1;
        foreach (MatchStats.Entry e in order) worstRank = Mathf.Max(worstRank, e.rank);

        for (int i = 0; i < n; i++)
        {
            MatchStats.Entry e = order[i];
            float x = (i - (n - 1) * 0.5f) * podiumSpacing;
            float height = PodiumHeight(e.rank);

            Slot slot = new Slot
            {
                entry = e,
                x = x,
                height = height,
                revealTime = 0.2f + (worstRank - e.rank) * revealInterval,
            };
            CreatePodiumBlock(slot, font);
            CreateCharacter(slot);
            slots.Add(slot);

            if (e.rank == 1)
            {
                confettiTime = slot.revealTime + 0.8f;
                spotlightTime = slot.revealTime + 0.35f;
                confettiOrigin = new Vector3(x, PODIUM_BASE_HEIGHT + height + TOP_SLAB_HEIGHT + characterWorldHeight * 0.9f, -0.5f);
                winnerTarget = new Vector3(x, PODIUM_BASE_HEIGHT + height + TOP_SLAB_HEIGHT + characterWorldHeight * 0.55f, -0.5f);
            }
        }
        confettiBurstDone = false;
        if (confettiTime >= 0f)
        {
            CreateSpotlights();
        }

        // 登場前の姿にしておく(最初のUpdateまでの1フレームで全部見えないように)
        UpdateAnimation(0f);
    }

    /// <summary>
    /// 確認用: Inspector のこのコンポーネントを右クリック > Preview 4 Ranks(再生中のみ)。
    /// 順位とスコアがばらばらの並びを表示して、台の高さと前面表示を確認できる
    /// </summary>
    [ContextMenu("Preview 4 Ranks")]
    private void PreviewFourRanks()
    {
        if (!Application.isPlaying) return;
        List<MatchStats.Entry> fake = new List<MatchStats.Entry>
        {
            new MatchStats.Entry { playerIndex = 0, rank = 2, score = 5, kills = 7, falls = 2 },
            new MatchStats.Entry { playerIndex = 1, rank = 1, score = 8, kills = 9, falls = 1 },
            new MatchStats.Entry { playerIndex = 2, rank = 4, score = -2, kills = 2, falls = 4 },
            new MatchStats.Entry { playerIndex = 3, rank = 3, score = 1, kills = 4, falls = 3 },
        };
        Show(fake, null);
    }

    private void Clear()
    {
        foreach (GameObject go in spawned)
        {
            if (go != null) Destroy(go);
        }
        spawned.Clear();
        slots.Clear();
        confetti = null;
        confettiTime = -1f;
        spotlightTime = -1f;
        spotLights.Clear();
        spotConeMaterials.Clear();
        if (spotConeTexture != null)
        {
            Destroy(spotConeTexture);
            spotConeTexture = null;
        }

        foreach (Material m in spawnedMaterials)
        {
            if (m != null) Destroy(m);
        }
        spawnedMaterials.Clear();

        foreach (Mesh mesh in spawnedMeshes)
        {
            if (mesh != null) Destroy(mesh);
        }
        spawnedMeshes.Clear();

        if (backdropBlurred != null)
        {
            backdropBlurred.Release();
            Destroy(backdropBlurred);
            backdropBlurred = null;
        }
    }

    private void Update()
    {
        if (slots.Count == 0) return;
        UpdateAnimation(Time.time - showStartTime);
    }

    /// <summary>登場の落下・ポップ・スコア数え上げ・喜ぶ動き・紙吹雪をまとめて進める</summary>
    private void UpdateAnimation(float t)
    {
        foreach (Slot slot in slots)
        {
            float local = t - slot.revealTime;

            // 台の登場。上から落ちてきて小さく弾む。
            // 床下からせり上がる形だと、途中で前面が見切れるため
            if (slot.blockGroup != null)
            {
                if (local < 0f)
                {
                    slot.blockGroup.localScale = Vector3.zero;
                    slot.blockGroup.localPosition = new Vector3(slot.x, PODIUM_BASE_HEIGHT + dropHeight, 0f);
                }
                else
                {
                    slot.blockGroup.localScale = Vector3.one;
                    float y;
                    if (local < dropDuration)
                    {
                        // 加速しながら落ちる
                        float p = local / dropDuration;
                        y = dropHeight * (1f - p * p);
                    }
                    else
                    {
                        // 着地後は小さく弾んで止まる
                        float bounceTime = local - dropDuration;
                        y = 0.22f * Mathf.Exp(-5f * bounceTime) * Mathf.Abs(Mathf.Sin(bounceTime * 12f));
                    }
                    slot.blockGroup.localPosition = new Vector3(slot.x, PODIUM_BASE_HEIGHT + y, 0f);
                }
            }

            // スコアの数え上げ(台が着地した頃から)
            if (slot.scoreText != null)
            {
                float count = Mathf.Clamp01((local - 0.5f) / 0.8f);
                int shown = Mathf.RoundToInt(Mathf.Lerp(0f, slot.entry.score, EaseOutCubic(count)));
                slot.scoreText.text = $"{shown}点";
            }

            // 成績の文字は台が着地した頃にポンと出す
            if (slot.textGroup != null)
            {
                float textPop = EaseOutBack(Mathf.Clamp01((local - dropDuration) / 0.35f));
                slot.textGroup.localScale = Vector3.one * Mathf.Max(0f, textPop);
            }

            if (slot.character == null) continue;

            // キャラクターのポップ登場(潰れて伸びる)。台の着地に合わせる
            float pop = Mathf.Clamp01((local - 0.45f) / 0.45f);
            if (pop <= 0f)
            {
                slot.character.localScale = Vector3.zero;
                continue;
            }
            float popScale = EaseOutBack(pop);

            // 登場が済んだら喜ぶ動きへ
            float joyTime = local - 1.05f;
            Vector3 pos = slot.characterBasePosition;
            Vector3 scale = slot.characterBaseScale * popScale;
            Quaternion rot = Quaternion.Euler(0f, characterYaw, 0f);

            if (joyTime > 0f)
            {
                int rank = slot.entry.rank;
                if (rank <= 3)
                {
                    float period = rank == 1 ? 0.9f : 1.1f;
                    float hopHeight = rank == 1 ? hopHeightFirst : hopHeightOther;
                    float phase = Mathf.Repeat(joyTime / period + slot.entry.playerIndex * 0.37f, 1f);
                    float air = Mathf.Sin(Mathf.PI * phase);
                    pos.y += hopHeight * air;

                    // 着地で潰れて、空中で少し伸びる
                    float squashY = 1f - 0.20f * Mathf.Pow(Mathf.Abs(Mathf.Cos(Mathf.PI * phase)), 3f)
                                      + 0.08f * air;
                    scale.y *= squashY;
                    float spread = 1f + (1f - squashY) * 0.6f;
                    scale.x *= spread;
                    scale.z *= spread;

                    if (rank == 1)
                    {
                        // 喜びの回転は最初の2回転だけ。終わると正面に戻る
                        float spin = EaseOutCubic(Mathf.Clamp01(joyTime / 2.2f));
                        rot = Quaternion.Euler(0f, characterYaw + 720f * spin, 0f);
                    }
                    else
                    {
                        float wiggle = Mathf.Sin(joyTime * 2.4f + slot.entry.playerIndex) * 8f;
                        rot = Quaternion.Euler(0f, characterYaw + wiggle, 0f);
                    }
                }
                else
                {
                    // 4位は跳ねずに、うつむいてゆっくり揺れる
                    float sway = Mathf.Sin(joyTime * 1.4f + slot.entry.playerIndex) * 7f;
                    rot = Quaternion.Euler(0f, characterYaw, 0f) * Quaternion.Euler(10f, 0f, sway);
                }
            }

            slot.character.localPosition = pos;
            slot.character.localScale = scale;
            slot.character.localRotation = rot;

            // 王冠は1位の登場の少し後にポンと出る
            if (slot.crown != null)
            {
                float crownPop = EaseOutBack(Mathf.Clamp01((local - 0.8f) / 0.4f));
                slot.crown.localScale = slot.crownBaseScale * Mathf.Max(0f, crownPop);
            }
        }

        UpdateConfetti(t);
        UpdateSpotlights(t);
    }

    /// <summary>スポットライトは1位の登場に合わせてふわっと点き、そのまま照らし続ける</summary>
    private void UpdateSpotlights(float t)
    {
        if (spotlightTime < 0f) return;
        float fade = EaseOutCubic(Mathf.Clamp01((t - spotlightTime) / 0.45f));
        foreach (Light light in spotLights)
        {
            if (light != null) light.intensity = SPOTLIGHT_INTENSITY * fade;
        }
        foreach (Material material in spotConeMaterials)
        {
            if (material == null) continue;
            Color color = material.GetColor("_BaseColor");
            color.a = SPOT_CONE_ALPHA * fade;
            material.SetColor("_BaseColor", color);
        }
    }

    private const float SPOTLIGHT_INTENSITY = 55f;
    private const float SPOT_CONE_ALPHA = 0.11f;

    /// <summary>
    /// 1位を照らすスポットライトを左右2つ。実ライトと、光の筋に見える半透明コーンの組み合わせ。
    /// 素材ファイルは追加しない。点灯前は強さ0で置いておく
    /// </summary>
    private void CreateSpotlights()
    {
        Vector3 target = transform.TransformPoint(winnerTarget);

        // コーンの先へ行くほど薄くなるグラデーション(UVのv方向)
        spotConeTexture = new Texture2D(1, 64, TextureFormat.RGBA32, false);
        spotConeTexture.wrapMode = TextureWrapMode.Clamp;   // 端で反対側の濃さへ回り込まないように
        for (int y = 0; y < 64; y++)
        {
            float v = y / 63f;
            float alpha = Mathf.Pow(1f - v, 2.0f);
            spotConeTexture.SetPixel(0, y, new Color(1f, 1f, 1f, alpha));
        }
        spotConeTexture.Apply();

        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            GameObject spot = new GameObject(i == 0 ? "SpotlightLeft" : "SpotlightRight");
            spot.transform.SetParent(transform, false);
            spot.transform.position = transform.TransformPoint(
                new Vector3(winnerTarget.x + side * 4.4f, 11.4f, -3.6f));
            spot.transform.LookAt(target);
            spawned.Add(spot);

            Light light = spot.AddComponent<Light>();
            light.type = LightType.Spot;
            light.color = new Color(1f, 0.95f, 0.84f);
            light.intensity = 0f;
            light.range = 32f;
            light.spotAngle = 30f;
            light.innerSpotAngle = 18f;
            light.shadows = LightShadows.None;
            spotLights.Add(light);

            // 光の筋。細い方をライト側、広い方を1位側にして、少し手前で止める
            float length = Vector3.Distance(spot.transform.position, target) * 0.88f;
            GameObject cone = new GameObject("LightCone");
            cone.transform.SetParent(spot.transform, false);
            cone.transform.localPosition = new Vector3(0f, 0f, length * 0.5f);
            MeshFilter filter = cone.AddComponent<MeshFilter>();
            filter.sharedMesh = CreateSpotConeMesh(0.14f, 1.75f, length);
            MeshRenderer renderer = cone.AddComponent<MeshRenderer>();
            Material coneMaterial = MakeSpotConeMaterial();
            if (coneMaterial != null) renderer.sharedMaterial = coneMaterial;
            else renderer.enabled = false;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }

    private Material MakeSpotConeMaterial()
    {
        Shader shader = FindShader("Universal Render Pipeline/Unlit", "Unlit/Transparent");
        if (shader == null) return null;
        Material material = new Material(shader);
        // 透明・加算合成にして、背景や文字の上に光だけを重ねる。
        // プロパティを変えただけでは切り替わらないため、キーワードとブレンド係数も明示する
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 1f);
        material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        material.SetFloat("_ZWrite", 0f);
        material.SetFloat("_Cull", 0f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.SetOverrideTag("RenderType", "Transparent");
        material.SetTexture("_BaseMap", spotConeTexture);
        material.SetColor("_BaseColor", new Color(1f, 0.95f, 0.84f, 0f));
        material.renderQueue = 3100;
        spawnedMaterials.Add(material);
        spotConeMaterials.Add(material);
        return material;
    }

    /// <summary>Z方向へ伸びる開いた円錐台。UVのvが先へ行くほど大きくなる(グラデーション用)</summary>
    private Mesh CreateSpotConeMesh(float backRadius, float frontRadius, float length)
    {
        const int segments = 32;
        List<Vector3> vertices = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<int> triangles = new List<int>();

        for (int i = 0; i <= segments; i++)
        {
            float angle = i / (float)segments * Mathf.PI * 2f;
            float cos = Mathf.Cos(angle);
            float sin = Mathf.Sin(angle);
            vertices.Add(new Vector3(cos * backRadius, sin * backRadius, -length * 0.5f));
            uvs.Add(new Vector2(0f, 0f));
            vertices.Add(new Vector3(cos * frontRadius, sin * frontRadius, length * 0.5f));
            uvs.Add(new Vector2(0f, 1f));
        }

        for (int i = 0; i < segments; i++)
        {
            int back = i * 2;
            int front = back + 1;
            int nextBack = back + 2;
            int nextFront = back + 3;
            triangles.Add(back);
            triangles.Add(nextBack);
            triangles.Add(front);
            triangles.Add(front);
            triangles.Add(nextBack);
            triangles.Add(nextFront);
        }

        Mesh mesh = new Mesh
        {
            name = "SpotCone",
            vertices = vertices.ToArray(),
            uv = uvs.ToArray(),
            triangles = triangles.ToArray(),
        };
        mesh.RecalculateBounds();
        spawnedMeshes.Add(mesh);
        return mesh;
    }

    private void UpdateConfetti(float t)
    {
        if (confetti == null || confettiTime < 0f || t < confettiTime) return;

        if (!confettiBurstDone)
        {
            confettiBurstDone = true;

            // 1位の真上から、紙吹雪をまとめて降らせる。
            // 範囲は1位の周り(横±2.2)に絞り、画面全体には広げない
            for (int i = 0; i < confettiBurstCount; i++)
            {
                Vector3 pos = new Vector3(
                    confettiOrigin.x + Random.Range(-2.2f, 2.2f),
                    Random.Range(9.0f, 10.6f),
                    Random.Range(-1.8f, 0.2f));
                Vector3 velocity = new Vector3(
                    Random.Range(-0.35f, 0.35f),
                    Random.Range(-0.8f, -0.2f),
                    0f);
                EmitRibbonConfetti(transform.TransformPoint(pos), velocity, Random.Range(2.5f, 4f));
            }
        }

        // その後しばらく、真上から緩やかに降らせ続ける
        float rainTime = t - confettiTime;
        if (rainTime < 3.5f)
        {
            int count = Mathf.RoundToInt(70f * Time.deltaTime);
            for (int i = 0; i < count; i++)
            {
                // 画面全体ではなく、1位の周りにだけ降らせる
                Vector3 pos = new Vector3(
                    confettiOrigin.x + Random.Range(-2.2f, 2.2f),
                    8.6f,
                    Random.Range(-1.8f, 0.2f));
                Vector3 velocity = new Vector3(Random.Range(-0.4f, 0.4f), Random.Range(-0.6f, -0.2f), 0f);
                EmitConfetti(transform.TransformPoint(pos), velocity, Random.Range(3f, 4.5f));
            }
        }
    }

    private void EmitConfetti(Vector3 position, Vector3 velocity, float lifetime)
    {
        Color color = Random.value < 0.25f
            ? new Color(1f, 0.85f, 0.25f)   // 金
            : PLAYER_COLORS[Random.Range(0, PLAYER_COLORS.Length)];

        ParticleSystem.EmitParams emit = new ParticleSystem.EmitParams
        {
            position = position,
            velocity = velocity,
            startLifetime = lifetime,
            startSize = Random.Range(0.10f, 0.16f),
            startColor = color,
            rotation = Random.Range(0f, 360f),
            angularVelocity = Random.Range(-360f, 360f),
        };
        confetti.Emit(emit, 1);
    }

    /// <summary>真上から降る紙片。細長いリボン状にして、舞い落ちる感じを見せる</summary>
    private void EmitRibbonConfetti(Vector3 position, Vector3 velocity, float lifetime)
    {
        Color[] colors =
        {
            new Color(0.95f, 0.25f, 0.30f),
            new Color(0.20f, 0.55f, 1.00f),
            new Color(1.00f, 0.82f, 0.20f),
            new Color(0.30f, 0.85f, 0.45f),
            new Color(1.00f, 0.45f, 0.75f),
            new Color(1.00f, 0.95f, 0.90f),
        };

        ParticleSystem.EmitParams emit = new ParticleSystem.EmitParams
        {
            position = position,
            velocity = velocity,
            startLifetime = lifetime,
            startSize3D = new Vector3(Random.Range(0.05f, 0.09f), Random.Range(0.22f, 0.36f), 0.05f),
            startColor = colors[Random.Range(0, colors.Length)],
            rotation = Random.Range(0f, 360f),
            angularVelocity = Random.Range(-720f, 720f),
        };
        confetti.Emit(emit, 1);
    }

    private void AddMissingCharacters(List<MatchStats.Entry> order)
    {
        if (characterPrefabs == null) return;

        HashSet<int> included = new HashSet<int>();
        foreach (MatchStats.Entry entry in order)
        {
            included.Add(entry.playerIndex);
        }

        int count = Mathf.Min(characterPrefabs.Length, MatchStats.MAX_PLAYERS);
        for (int playerIndex = 0; playerIndex < count; playerIndex++)
        {
            if (characterPrefabs[playerIndex] == null || included.Contains(playerIndex)) continue;

            order.Add(new MatchStats.Entry
            {
                playerIndex = playerIndex,
                rank = MatchStats.MAX_PLAYERS
            });
        }
    }

    private static float PodiumHeight(int rank)
    {
        // 同順位は同じ高さ。成績の文字は台の下に出すので、台自体は低めでよい
        switch (rank)
        {
            case 1: return 2.4f;
            case 2: return 1.9f;
            case 3: return 1.4f;
            default: return 0.9f;
        }
    }

    private static Color PodiumColor(int rank)
    {
        switch (rank)
        {
            case 1: return new Color(1.00f, 0.82f, 0.20f);   // 金
            case 2: return new Color(0.80f, 0.82f, 0.86f);   // 銀
            case 3: return new Color(0.80f, 0.50f, 0.25f);   // 銅
            default: return new Color(0.45f, 0.47f, 0.52f);
        }
    }

    private static float EaseOutCubic(float t)
    {
        t = Mathf.Clamp01(t);
        return 1f - Mathf.Pow(1f - t, 3f);
    }

    private static float EaseOutBack(float t)
    {
        t = Mathf.Clamp01(t);
        const float c = 1.70158f;
        float u = t - 1f;
        return 1f + (c + 1f) * u * u * u + c * u * u;
    }

    // ビルドに含まれていないシェーダーは Shader.Find で見つからない。
    // 見つからなくても演出全体が止まらないよう、null を返して呼び出し側でその部分だけ省く
    private static Shader FindShader(params string[] names)
    {
        foreach (string name in names)
        {
            Shader shader = Shader.Find(name);
            if (shader != null) return shader;
        }
        Debug.LogWarning("シェーダーが見つかりません: " + string.Join(", ", names));
        return null;
    }

    /// <summary>色だけのマテリアルを作る(台の天板・金色ライン等)</summary>
    private Material MakeMaterial(Color color)
    {
        Shader shader = FindShader("Universal Render Pipeline/Lit", "Standard");
        if (shader == null) return null;
        Material material = new Material(shader);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
        spawnedMaterials.Add(material);
        return material;
    }

    /// <summary>薄い箱を1つ作って親に付ける</summary>
    private GameObject CreateBox(Transform parent, string name, Vector3 localPosition, Vector3 size, Color color)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        Collider collider = box.GetComponent<Collider>();
        if (collider != null) Destroy(collider);
        box.transform.SetParent(parent, false);
        box.transform.localPosition = localPosition;
        box.transform.localScale = size;
        Renderer r = box.GetComponent<Renderer>();
        Material material = MakeMaterial(color);
        if (r != null && material != null) r.sharedMaterial = material;
        return box;
    }

    private void CreatePodiumBlock(Slot slot, TMP_FontAsset font)
    {
        float height = slot.height;
        int rank = slot.entry.rank;

        GameObject group = new GameObject($"Podium_{slot.entry.playerIndex + 1}P_Rank{rank}");
        group.transform.SetParent(transform, false);
        group.transform.localPosition = new Vector3(slot.x, 0f, 0f);
        slot.blockGroup = group.transform;
        spawned.Add(group);

        if (podiumPrefab == null)
        {
            Debug.LogError("PodiumDisplay に表彰台プレハブが設定されていません。", this);
            return;
        }

        // 台本体。幅を間隔いっぱいにして隣と連結させ、柱は成績の文字の下、地面まで延ばす。
        // 台の上端は今までの高さのままなので、キャラクターの位置は変わらない
        GameObject block = Instantiate(podiumPrefab, group.transform, false);
        block.name = "Block";
        block.transform.localScale = new Vector3(podiumSpacing, height + PODIUM_BASE_HEIGHT, PODIUM_DEPTH);
        block.transform.localPosition = new Vector3(0f, (height - PODIUM_BASE_HEIGHT) * 0.5f, 0f);

        // このシーン専用の台。Ground タグがプロジェクトにあれば付ける(無ければ付けない)
        try { block.tag = "Ground"; } catch (UnityException) { }

        Renderer r = block.GetComponent<Renderer>();
        if (r != null)
        {
            Material material = r.sharedMaterial;
            string colorProperty = material != null && material.HasProperty("_BaseColor")
                ? "_BaseColor"
                : material != null && material.HasProperty("_Color") ? "_Color" : null;

            if (colorProperty != null)
            {
                MaterialPropertyBlock properties = new MaterialPropertyBlock();
                r.GetPropertyBlock(properties);
                properties.SetColor(colorProperty, PodiumColor(rank));
                r.SetPropertyBlock(properties);
            }
            else
            {
                Debug.LogError("表彰台プレハブのマテリアルに色プロパティ (_BaseColor / _Color) がありません。", block);
            }
        }
        else
        {
            Debug.LogError("表彰台プレハブに Renderer がありません。", block);
        }

        float frontZ = -PODIUM_DEPTH * 0.5f;

        // クリーム色の天板(少し張り出す)
        CreateBox(group.transform, "TopSlab",
            new Vector3(0f, height + TOP_SLAB_HEIGHT * 0.5f, 0f),
            new Vector3(podiumSpacing, TOP_SLAB_HEIGHT, PODIUM_DEPTH + 0.24f),
            new Color(1f, 0.96f, 0.90f));

        // 前面上部の金色ライン
        CreateBox(group.transform, "GoldTrim",
            new Vector3(0f, height - 0.16f, frontZ - 0.03f),
            new Vector3(podiumSpacing, 0.09f, 0.06f),
            new Color(0.91f, 0.76f, 0.35f));

        // 柱の下端にも金色ラインを入れて、地面で終わる所を見せる
        CreateBox(group.transform, "BaseTrim",
            new Vector3(0f, -PODIUM_BASE_HEIGHT + 0.10f, frontZ - 0.03f),
            new Vector3(podiumSpacing, 0.09f, 0.06f),
            new Color(0.91f, 0.76f, 0.35f));

        Color playerColor = PLAYER_COLORS[Mathf.Clamp(slot.entry.playerIndex, 0, PLAYER_COLORS.Length - 1)];

        // 成績は、地面まで延ばした柱の前面下部に数行に分けて出す。
        // 変更前の台下文字(3行に分けた形)が見やすかったため、それを目安にした形。
        // 点数は変更前に無かった分を1行足している。
        // 明るい順位色の柱の上なので、文字は黒枠を付けず濃い色で出す
        GameObject textGroup = new GameObject($"ResultText_{slot.entry.playerIndex + 1}P");
        textGroup.transform.SetParent(transform, false);
        textGroup.transform.localPosition = new Vector3(slot.x, 0f, 0f);
        textGroup.transform.localScale = Vector3.zero;
        slot.textGroup = textGroup.transform;
        spawned.Add(textGroup);

        float textZ = -(PODIUM_DEPTH + 0.3f) * 0.5f - 0.06f;
        // 行同士が詰まらないよう、柱前面の範囲で縦の間隔を空ける。
        // 4行目の下が柱下端の金ラインと被らないよう、全体を少し上げてある
        float lineTop = PODIUM_BASE_HEIGHT + 0.23f;
        float lineStep = 0.58f;

        // 2〜4行目の文字色。柱の順位色(金・銀・銅・灰)はどれも明るめなので、
        // 黒に近い濃色で統一する
        Color darkText = new Color(0.13f, 0.11f, 0.09f);

        // 1行目: プレイヤーと順位。色の区別が残る範囲で、プレイヤー色を濃くする
        CreateFrontText(textGroup.transform,
            $"{slot.entry.playerIndex + 1}P  {rank}位",
            new Vector3(0f, lineTop, textZ), 0.44f,
            Color.Lerp(playerColor, Color.black, 0.55f), font);

        // 2行目: スコア(数え上げは UpdateAnimation で書き換える)
        slot.scoreText = CreateFrontText(textGroup.transform, "0点",
            new Vector3(0f, lineTop - lineStep, textZ), 0.44f, darkText, font);

        // 3・4行目: 落とした回数と落ちた回数
        CreateFrontText(textGroup.transform,
            $"落とした {slot.entry.kills}",
            new Vector3(0f, lineTop - lineStep * 2f, textZ), 0.40f, darkText, font);
        CreateFrontText(textGroup.transform,
            $"落ちた {slot.entry.falls}",
            new Vector3(0f, lineTop - lineStep * 3f, textZ), 0.40f, darkText, font);
    }

    /// <summary>柱の前面に置く3Dテキスト。fontSize は文字の高さ(ワールド単位)で渡す</summary>
    private TextMeshPro CreateFrontText(Transform parent, string text, Vector3 localPosition,
        float fontSize, Color color, TMP_FontAsset font)
    {
        GameObject go = new GameObject("FrontText");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;

        TextMeshPro tmp = go.AddComponent<TextMeshPro>();
        if (font != null) tmp.font = font;
        tmp.text = text;
        // TextMeshPro の fontSize はそのままではワールド単位にならない。
        // このフォントでは fontSize の約1/13 が文字の高さになる
        tmp.fontSize = fontSize * 13f;
        tmp.color = color;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.rectTransform.sizeDelta = new Vector2(podiumSpacing, fontSize * 1.6f);
        return tmp;
    }

    /// <summary>
    /// 背景。ステージ背景の画像を小さく縮めてぼかし、少し暗くして板に貼る。
    /// 画像が設定されていない場合は、砂色の板だけを置く
    /// </summary>
    private void CreateBackdrop()
    {
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "Backdrop";
        Collider collider = quad.GetComponent<Collider>();
        if (collider != null) Destroy(collider);
        quad.transform.SetParent(transform, false);
        quad.transform.localPosition = new Vector3(0f, 6f, 5f);
        quad.transform.localScale = new Vector3(44f, 24f, 1f);
        spawned.Add(quad);

        Shader shader = FindShader("Universal Render Pipeline/Unlit", "Unlit/Texture");
        if (shader == null) { quad.SetActive(false); return; }
        Material material = new Material(shader);
        if (material.HasProperty("_Cull")) material.SetFloat("_Cull", 0f);   // 裏表どちらからでも見えるように
        spawnedMaterials.Add(material);

        if (backdropTexture != null)
        {
            backdropBlurred = BlurTexture(backdropTexture, 44f / 24f);
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", backdropBlurred);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", backdropBlurred);
            // 見出しや台が埋もれないよう、少し暗くする
            Color tint = new Color(backdropDarkness, backdropDarkness, backdropDarkness, 1f);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", tint);
            if (material.HasProperty("_Color")) material.SetColor("_Color", tint);
        }
        else
        {
            Color sand = new Color(0.85f, 0.68f, 0.42f) * backdropDarkness;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", sand);
            if (material.HasProperty("_Color")) material.SetColor("_Color", sand);
        }

        Renderer r = quad.GetComponent<Renderer>();
        if (r != null) r.sharedMaterial = material;
    }

    /// <summary>
    /// 画像を段階的に縮小してぼかす。最後の大きさは backdropBlurWidth で決まり、
    /// 小さいほど強くぼける。板の縦横比に合わせて中央を切り取る
    /// </summary>
    private RenderTexture BlurTexture(Texture2D source, float targetAspect)
    {
        int finalWidth = Mathf.Clamp(backdropBlurWidth, 16, 512);
        int finalHeight = Mathf.Max(8, Mathf.RoundToInt(finalWidth / targetAspect));

        // 切り取る範囲(板の縦横比に合わせる)
        float sourceAspect = (float)source.width / source.height;
        Vector2 scale = Vector2.one;
        Vector2 offset = Vector2.zero;
        if (sourceAspect > targetAspect)
        {
            scale.x = targetAspect / sourceAspect;
            offset.x = (1f - scale.x) * 0.5f;
        }
        else
        {
            scale.y = sourceAspect / targetAspect;
            offset.y = (1f - scale.y) * 0.5f;
        }

        // まず大きめに縮めてから、半分ずつ小さくしていく(縮小のたびにぼける)
        int width = 512;
        int height = Mathf.Max(8, Mathf.RoundToInt(width / targetAspect));
        RenderTexture current = NewBlurTarget(width, height);
        Graphics.Blit(source, current, scale, offset);

        while (width > finalWidth)
        {
            width = Mathf.Max(finalWidth, width / 2);
            height = Mathf.Max(finalHeight, height / 2);
            RenderTexture next = NewBlurTarget(width, height);
            Graphics.Blit(current, next);
            current.Release();
            Destroy(current);
            current = next;
        }
        return current;
    }

    private static RenderTexture NewBlurTarget(int width, int height)
    {
        RenderTexture rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
        rt.filterMode = FilterMode.Bilinear;
        rt.wrapMode = TextureWrapMode.Clamp;
        rt.Create();
        return rt;
    }

    private void CreateConfetti()
    {
        GameObject go = new GameObject("Confetti");
        go.transform.SetParent(transform, false);
        spawned.Add(go);

        confetti = go.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = confetti.main;
        main.loop = false;
        main.playOnAwake = false;
        main.maxParticles = 2000;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = 0.25f;
        main.startLifetime = 3f;
        main.startSpeed = 0f;
        main.startSize = 0.13f;

        ParticleSystem.EmissionModule emission = confetti.emission;
        emission.enabled = false;   // 出す量と色は EmitConfetti で決める

        // 飛んだ紙片はだんだん遅くなって、1位の周りで舞い落ちる
        ParticleSystem.LimitVelocityOverLifetimeModule limit = confetti.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.limit = 4.0f;
        limit.dampen = 0.05f;

        ParticleSystem.ShapeModule shape = confetti.shape;
        shape.enabled = false;

        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        Shader shader = FindShader("Universal Render Pipeline/Particles/Unlit", "Particles/Standard Unlit");
        if (shader != null)
        {
            Material material = new Material(shader);
            spawnedMaterials.Add(material);
            renderer.sharedMaterial = material;
        }
        renderer.renderMode = ParticleSystemRenderMode.Billboard;

        confetti.Play();
    }

    private void CreateCharacter(Slot slot)
    {
        int playerIndex = slot.entry.playerIndex;
        float podiumTop = PODIUM_BASE_HEIGHT + slot.height + TOP_SLAB_HEIGHT;
        int rank = slot.entry.rank;

        if (characterPrefabs == null || playerIndex < 0 || playerIndex >= characterPrefabs.Length) return;
        GameObject prefab = characterPrefabs[playerIndex];
        if (prefab == null) return;

        // 非アクティブな入れ物の中で複製すると Awake / OnEnable が走らない。
        // その間に操作・物理のコンポーネントを外し、見た目だけにしてから表に出す
        GameObject holder = new GameObject("CharacterHolder");
        holder.SetActive(false);
        GameObject character = Instantiate(prefab, holder.transform);
        character.name = $"Character_{playerIndex + 1}P";

        StripToVisual(character);
        Rigidbody anchor = character.AddComponent<Rigidbody>();
        anchor.isKinematic = true;
        anchor.useGravity = false;
        anchor.constraints = RigidbodyConstraints.FreezeAll;
        anchor.detectCollisions = false;

        character.transform.SetParent(transform, false);
        character.transform.localRotation = Quaternion.Euler(0f, characterYaw, 0f);
        character.transform.localPosition = Vector3.zero;
        Destroy(holder);

        // 初期ポーズを反映してから測る(移動量はアニメーションに任せない)
        Animator anim = character.GetComponentInChildren<Animator>();
        if (anim != null)
        {
            anim.applyRootMotion = false;
            anim.Update(0f);
            anim.speed = 0f;   // 初期ポーズのまま止める(回転などのアニメーションを再生しない)
        }

        Vector3 target = transform.TransformPoint(new Vector3(slot.x, podiumTop, 0f));

        // 見た目の高さを揃え、見た目の一番下を台の天面に合わせる。
        // 球コライダーは見た目より下まで伸びている(見た目の下端は原点付近、
        // 球の下端はその2.55下)ため、球に合わせると台から浮いて見える
        Bounds b;
        if (TryGetVisualBounds(character, out b) && b.size.y > 0.0001f)
        {
            character.transform.localScale *= characterWorldHeight / b.size.y;
            TryGetVisualBounds(character, out b);
            character.transform.position += new Vector3(
                target.x - b.center.x,
                target.y - b.min.y,
                target.z - b.center.z);
        }

        character.SetActive(true);

        // 演出の基準位置と大きさを控える
        slot.character = character.transform;
        slot.characterBasePosition = character.transform.localPosition;
        slot.characterBaseScale = character.transform.localScale;

        // 1位の場合だけ王冠を生成(キャラクターを潰す前に位置を測る)
        if (rank == 1 && crownPrefab != null)
        {
            slot.crown = CreateCrown(character);
            if (slot.crown != null)
            {
                slot.crownBaseScale = slot.crown.localScale;
                slot.crown.localScale = Vector3.zero;
            }
        }

        // 登場前は潰しておく
        character.transform.localScale = Vector3.zero;

        spawned.Add(character);
    }

    private static void StripToVisual(GameObject root)
    {
        // 「他のコンポーネントが RequireComponent で要求しているもの」は後回しにして、
        // 依存される側が残ったり、削除エラーが出たりしないようにする
        List<MonoBehaviour> behaviours = new List<MonoBehaviour>(root.GetComponentsInChildren<MonoBehaviour>(true));
        HashSet<System.Type> required = new HashSet<System.Type>();
        foreach (MonoBehaviour mb in behaviours)
        {
            if (mb == null) continue;
            foreach (RequireComponent attr in
                (RequireComponent[])System.Attribute.GetCustomAttributes(mb.GetType(), typeof(RequireComponent), true))
            {
                if (attr.m_Type0 != null) required.Add(attr.m_Type0);
                if (attr.m_Type1 != null) required.Add(attr.m_Type1);
                if (attr.m_Type2 != null) required.Add(attr.m_Type2);
            }
        }
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (MonoBehaviour mb in behaviours)
            {
                if (mb == null) continue;
                bool isRequired = required.Contains(mb.GetType());
                if (isRequired == (pass == 1)) DestroyImmediate(mb);
            }
        }

        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
        {
            DestroyImmediate(c);
        }
        foreach (AudioSource a in root.GetComponentsInChildren<AudioSource>(true))
        {
            DestroyImmediate(a);
        }
        foreach (Rigidbody rb in root.GetComponentsInChildren<Rigidbody>(true))
        {
            DestroyImmediate(rb);
        }

        // 念のため: 何かの理由で Rigidbody が残っても、落下しないように固定しておく
        foreach (Rigidbody rb in root.GetComponentsInChildren<Rigidbody>(true))
        {
            rb.useGravity = false;
            rb.isKinematic = true;
        }
    }

    /// <summary>
    /// 見た目の実際の大きさ(ワールド座標)を、メッシュの頂点から測る。
    /// Renderer.bounds はスキンメッシュだと余白が付いて足元が浮くので使わない。
    /// MeshRenderer / SkinnedMeshRenderer だけが対象(パーティクルやトレイルは無視)
    /// </summary>
    private static bool TryGetVisualBounds(GameObject root, out Bounds bounds)
    {
        bounds = new Bounds();
        bool found = false;
        List<Vector3> vertices = new List<Vector3>();

        foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
        {
            if (smr.sharedMesh == null || !smr.enabled) continue;
            Mesh baked = new Mesh();
            smr.BakeMesh(baked, false);
            baked.GetVertices(vertices);
            Matrix4x4 m = smr.transform.localToWorldMatrix;
            Encapsulate(vertices, m, ref bounds, ref found);
            Destroy(baked);
        }

        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(false))
        {
            if (mf.sharedMesh == null) continue;
            MeshRenderer meshRenderer = mf.GetComponent<MeshRenderer>();
            if (meshRenderer == null || !meshRenderer.enabled) continue;

            if (!mf.sharedMesh.isReadable)
            {
                // 頂点を読めない設定のメッシュ(ビルドで起こりうる)は、メッシュの外枠の8隅で代用する
                Bounds mb = mf.sharedMesh.bounds;
                vertices.Clear();
                for (int i = 0; i < 8; i++)
                {
                    vertices.Add(mb.center + Vector3.Scale(mb.extents,
                        new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f)));
                }
            }
            else
            {
                mf.sharedMesh.GetVertices(vertices);
            }
            Encapsulate(vertices, mf.transform.localToWorldMatrix, ref bounds, ref found);
        }
        return found;
    }

    private static void Encapsulate(List<Vector3> vertices, Matrix4x4 m, ref Bounds bounds, ref bool found)
    {
        foreach (Vector3 v in vertices)
        {
            Vector3 w = m.MultiplyPoint3x4(v);
            if (!found)
            {
                bounds = new Bounds(w, Vector3.zero);
                found = true;
            }
            else
            {
                bounds.Encapsulate(w);
            }
        }
    }

    // 王冠の生成
    private Transform CreateCrown(GameObject character)
    {
        if (!TryGetVisualBounds(character, out Bounds bounds))
            return null;

        GameObject crown = Instantiate(crownPrefab, character.transform);

        crown.transform.position = new Vector3(
            bounds.center.x,
            bounds.max.y,
            bounds.center.z
        ) + crownOffset;

        // 王冠の原点は見た目の下端ではないので、王冠自身の外枠を測って
        // 下端が頭の少し下に来るよう合わせる(沈みすぎ・浮きすぎを防ぐ)
        if (TryGetVisualBounds(crown, out Bounds crownBounds))
        {
            crown.transform.position += new Vector3(
                0f, bounds.max.y - 0.25f - crownBounds.min.y, 0f);
        }
        return crown.transform;
    }
}
