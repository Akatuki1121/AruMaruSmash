using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// リザルトの表彰台。台・アルマジロ・王冠・紙吹雪・ライト・文字は
/// Result シーンに置いてあり(Podium の下の Slot_1P〜4P)、このコードは
/// 置いてある物を順位に合わせて動かす役。位置・大きさ・色はエディタで直せる。
/// 登場は全員同時で、台は同じ時刻に同じ高さになるよう地面からせり上がる。
/// 低い台は自分の高さで止まって先に上がり切り、1位の台が一番長く伸び続ける。
/// アルマジロは上から降りてきて、自分の台が上がり切った少し後に着地する。
/// 台の色は伸びた高さに応じて灰(4位)→銅(3位)→銀(2位)→金(1位)と段階的に変わり、
/// 自分の順位の色で止まる。複数1位なら全員に紙吹雪とスポットライトと王冠が付く。
/// 紙吹雪は1位着地時の初回バーストの後、雨の分(Confetti の子 Rain)が
/// 一定の密度で降り続ける。雨の密度は Rain の Emission Rate で触れる。
/// </summary>
public class PodiumDisplay : MonoBehaviour
{
    /// <summary>シーンに置いてある1人分の部品への参照(要素番号 = プレイヤー番号。0 = 1P)</summary>
    [Serializable]
    public class SlotView
    {
        public Transform root;
        [Tooltip("台のグループ。縦に伸ばしてせり上がらせる")]
        public Transform blockGroup;
        [Tooltip("台本体の Renderer。順位の色マテリアルを差し替える")]
        public Renderer blockRenderer;
        public Transform topSlab;
        public Transform goldTrim;
        public Transform textGroup;
        public TMP_Text rankText;
        public TMP_Text scoreText;
        public TMP_Text killsText;
        public TMP_Text fallsText;
        public Transform character;
        public Transform crown;
        public Light[] spotLights;
        public Renderer[] spotConeRenderers;
        public ParticleSystem confetti;
        [Tooltip("シーンに置いた見本の台の高さ。実行時に順位の高さとの差だけキャラクター等をずらす")]
        public float sampleHeight;
    }

    [Header("シーンに置いてあるスロット(0 = 1P)")]
    [SerializeField] private SlotView[] slotViews;

    [Header("順位の色マテリアル(0 = 1位 金 / 1 = 2位 銀 / 2 = 3位 銅 / 3 = 4位 灰)")]
    [SerializeField] private Material[] rankMaterials;

    [Header("背景板(既定は消えた状態。オンにすると出す)")]
    [SerializeField] private GameObject backdrop;
    [SerializeField] private bool useBackdrop = false;

    [Header("演出")]
    [Tooltip("台がせり上がり始めるまでの時間(秒)。4つとも同じ時刻に始まる")]
    [SerializeField] private float revealDelay = 0.2f;

    [Tooltip("1位の台が地面からせり上がり切るまでの時間(秒)。他の台は同じ速さで伸び、自分の高さで止まる")]
    [SerializeField] private float riseDuration = 0.55f;

    [Tooltip("アルマジロが降りてくる高さ(ワールド単位)。台の天面からの高さ")]
    [SerializeField] private float characterDropHeight = 6.0f;

    [Tooltip("アルマジロが降りて台に乗るまでの時間(秒)")]
    [SerializeField] private float characterDropDuration = 0.5f;

    [Tooltip("台が上がり切ってからアルマジロが着地するまでの時間(秒)")]
    [SerializeField] private float characterLandDelay = 0.3f;

    [Tooltip("1位登場時に真上から降らせる紙吹雪の量")]
    [SerializeField] private int confettiBurstCount = 240;

    [Tooltip("1位の跳ねる高さ")]
    [SerializeField] private float hopHeightFirst = 0.55f;

    [Tooltip("2位・3位の跳ねる高さ")]
    [SerializeField] private float hopHeightOther = 0.22f;

    private const float TOP_SLAB_HEIGHT = 0.14f;
    private const float PODIUM_BASE_HEIGHT = 2.1f;
    private const float SPOTLIGHT_INTENSITY = 55f;
    private const float SPOT_CONE_ALPHA = 0.11f;

    // プレイヤーの色(1P赤 / 2P青 / 3P黄 / 4P緑)。名札と紙吹雪に使う
    private static readonly Color[] PLAYER_COLORS =
    {
        new Color(0.91f, 0.28f, 0.25f),
        new Color(0.25f, 0.44f, 0.91f),
        new Color(0.95f, 0.72f, 0.25f),
        new Color(0.31f, 0.75f, 0.35f),
    };

    private class Slot
    {
        public SlotView view;
        public MatchStats.Entry entry;
        public float height;
        public Vector3 characterBasePosition;
        public Vector3 characterBaseScale;
        public float characterYaw;
        public Vector3 crownBaseScale;
        public Vector3[] spotBasePositions;
        public MaterialPropertyBlock[] coneProperties;
        public int shownColorRank;
        public float revealTime;
        public float riseFinishTime;
        public float dropStartTime;
        public float dropEndTime;
        public bool confettiBurstDone;
        public ParticleSystem rainConfetti;
        public bool rainStarted;
    }

    private readonly List<Slot> slots = new List<Slot>();
    private float showStartTime;
    private float confettiTime = -1f;
    private float spotlightTime = -1f;
    private bool showing;

    /// <summary>1位のアルマジロが着地するまでの時間(秒)。Showの後に読む。1位がいない時は0</summary>
    public float WinnerLandingDelay => confettiTime >= 0f ? confettiTime : 0f;

    private void Awake()
    {
        // エディタで見える完成形のまま実行が始まって一瞬見えないよう、
        // 実行開始時に演出前の状態へ戻す
        CapturePlacedValues();
        if (backdrop != null) backdrop.SetActive(useBackdrop);
        if (slotViews == null) return;
        foreach (SlotView view in slotViews)
        {
            if (view == null) continue;
            ResetSlotView(view);
        }
    }

    private static void ResetSlotView(SlotView view)
    {
        if (view.blockGroup != null)
        {
            view.blockGroup.localScale = new Vector3(1f, 0.0001f, 1f);
            view.blockGroup.localPosition = Vector3.zero;
        }
        if (view.character != null) view.character.localScale = Vector3.zero;
        if (view.crown != null) view.crown.gameObject.SetActive(false);
        if (view.textGroup != null) view.textGroup.localScale = Vector3.zero;
        if (view.spotLights != null)
        {
            foreach (Light light in view.spotLights)
            {
                if (light == null) continue;
                light.intensity = 0f;
                light.gameObject.SetActive(false);
            }
        }
        if (view.confetti != null)
        {
            view.confetti.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }

    /// <summary>順位表(スコア降順)を受け取って、置いてある表彰台を順位に合わせて動かす</summary>
    public void Show(List<MatchStats.Entry> ranking, TMP_Text[] playerTexts)
    {
        CapturePlacedValues();
        showStartTime = Time.time;
        showing = true;
        slots.Clear();
        confettiTime = -1f;
        spotlightTime = -1f;

        if (backdrop != null) backdrop.SetActive(useBackdrop);

        // 成績は台の下に3Dテキストで出すので、UIテキストは隠す
        if (playerTexts != null)
        {
            foreach (TMP_Text text in playerTexts)
            {
                if (text != null) text.gameObject.SetActive(false);
            }
        }

        List<MatchStats.Entry> order = new List<MatchStats.Entry>(ranking);
        AddMissingCharacters(order);
        order.Sort((a, b) => a.playerIndex.CompareTo(b.playerIndex));

        foreach (MatchStats.Entry e in order)
        {
            if (slotViews == null || e.playerIndex < 0 || e.playerIndex >= slotViews.Length) continue;
            SlotView view = slotViews[e.playerIndex];
            if (view == null) continue;

            float height = PodiumHeight(e.rank);
            float riseFinishTime = RiseFinishTime(height);
            float dropEndTime = riseFinishTime + characterLandDelay;
            float heightDiff = height - view.sampleHeight;

            Slot slot = new Slot
            {
                view = view,
                entry = e,
                height = height,
                revealTime = revealDelay,
                riseFinishTime = riseFinishTime,
                dropStartTime = Mathf.Max(0f, dropEndTime - characterDropDuration),
                dropEndTime = dropEndTime,
                shownColorRank = 0,
            };

            // 台の形を順位の高さに合わせる(幅・奥行きはシーン配置のまま)
            if (view.blockRenderer != null)
            {
                Transform block = view.blockRenderer.transform;
                Vector3 scale = block.localScale;
                block.localScale = new Vector3(scale.x, height + PODIUM_BASE_HEIGHT, scale.z);
                Vector3 pos = block.localPosition;
                block.localPosition = new Vector3(pos.x, (height - PODIUM_BASE_HEIGHT) * 0.5f, pos.z);
            }
            if (view.topSlab != null)
            {
                Vector3 pos = view.topSlab.localPosition;
                view.topSlab.localPosition = new Vector3(pos.x, height + TOP_SLAB_HEIGHT * 0.5f, pos.z);
            }
            if (view.goldTrim != null)
            {
                Vector3 pos = view.goldTrim.localPosition;
                view.goldTrim.localPosition = new Vector3(pos.x, height - 0.16f, pos.z);
            }

            // キャラクターの基準位置は、シーン配置時の値から見本の高さとの差だけずらす
            if (view.character != null && placedCharacterPositions != null
                && e.playerIndex < placedCharacterPositions.Length)
            {
                slot.characterBasePosition = placedCharacterPositions[e.playerIndex]
                    + new Vector3(0f, heightDiff, 0f);
                slot.characterBaseScale = placedCharacterScales[e.playerIndex];
                slot.characterYaw = placedCharacterYaws[e.playerIndex];
            }

            if (view.crown != null)
            {
                slot.crownBaseScale = placedCrownScales != null
                    && e.playerIndex < placedCrownScales.Length
                    ? placedCrownScales[e.playerIndex]
                    : view.crown.localScale;
                view.crown.gameObject.SetActive(e.rank == 1);
                view.crown.localScale = Vector3.zero;
            }

            // スポットライトは1位だけ。見本の高さからの差だけ上下させる
            if (view.spotLights != null)
            {
                slot.spotBasePositions = new Vector3[view.spotLights.Length];
                for (int i = 0; i < view.spotLights.Length; i++)
                {
                    Light light = view.spotLights[i];
                    if (light == null) continue;
                    Vector3 basePos = placedSpotPositions != null
                        && e.playerIndex < placedSpotPositions.Length
                        && placedSpotPositions[e.playerIndex] != null
                        && i < placedSpotPositions[e.playerIndex].Length
                        ? placedSpotPositions[e.playerIndex][i]
                        : light.transform.localPosition;
                    slot.spotBasePositions[i] = basePos + new Vector3(0f, heightDiff, 0f);
                    light.transform.localPosition = slot.spotBasePositions[i];
                    light.intensity = 0f;
                    light.gameObject.SetActive(e.rank == 1);
                }
            }
            if (view.spotConeRenderers != null)
            {
                slot.coneProperties = new MaterialPropertyBlock[view.spotConeRenderers.Length];
                for (int i = 0; i < slot.coneProperties.Length; i++)
                {
                    slot.coneProperties[i] = new MaterialPropertyBlock();
                }
            }

            if (view.confetti != null)
            {
                // 前の粒を残さない。再生は1位着地の時までしない
                // (子の Rain まで一緒に始まってしまうため)
                view.confetti.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                Transform rain = view.confetti.transform.Find("Rain");
                if (rain != null)
                {
                    slot.rainConfetti = rain.GetComponent<ParticleSystem>();
                    // 雨の降り始めは台の天面から一定の高さに合わせる
                    rain.localPosition = new Vector3(0f,
                        PODIUM_BASE_HEIGHT + height + TOP_SLAB_HEIGHT + 4.1f, -0.8f);
                }
            }

            // 文字を書き換える
            Color playerColor = PLAYER_COLORS[Mathf.Clamp(e.playerIndex, 0, PLAYER_COLORS.Length - 1)];
            if (view.rankText != null)
            {
                view.rankText.text = $"{e.playerIndex + 1}P  {e.rank}位";
                view.rankText.color = Color.Lerp(playerColor, Color.black, 0.55f);
            }
            if (view.scoreText != null) view.scoreText.text = "0点";
            if (view.killsText != null) view.killsText.text = $"落とした {e.kills}";
            if (view.fallsText != null) view.fallsText.text = $"落ちた {e.falls}";
            if (view.textGroup != null) view.textGroup.localScale = Vector3.zero;

            if (e.rank == 1)
            {
                confettiTime = slot.revealTime + slot.dropEndTime;
                spotlightTime = slot.revealTime + 0.35f;
            }

            slots.Add(slot);
        }

        // 登場前の姿にしておく(最初のUpdateまでの1フレームで全部見えないように)
        UpdateAnimation(0f);
    }

    // シーン配置時の値を控える場所(Awakeで一度だけ読む)
    private Vector3[] placedCharacterPositions;
    private Vector3[] placedCharacterScales;
    private float[] placedCharacterYaws;
    private Vector3[] placedCrownScales;
    private Vector3[][] placedSpotPositions;

    private void CapturePlacedValues()
    {
        if (slotViews == null || placedCharacterPositions != null) return;
        int n = slotViews.Length;
        placedCharacterPositions = new Vector3[n];
        placedCharacterScales = new Vector3[n];
        placedCharacterYaws = new float[n];
        placedCrownScales = new Vector3[n];
        placedSpotPositions = new Vector3[n][];
        for (int i = 0; i < n; i++)
        {
            SlotView view = slotViews[i];
            if (view == null) continue;
            if (view.character != null)
            {
                placedCharacterPositions[i] = view.character.localPosition;
                placedCharacterScales[i] = view.character.localScale;
                placedCharacterYaws[i] = view.character.localEulerAngles.y;
                Animator anim = view.character.GetComponentInChildren<Animator>(true);
                if (anim != null)
                {
                    anim.applyRootMotion = false;
                    anim.speed = 0f;
                }
            }
            if (view.crown != null) placedCrownScales[i] = view.crown.localScale;
            if (view.spotLights != null)
            {
                placedSpotPositions[i] = new Vector3[view.spotLights.Length];
                for (int j = 0; j < view.spotLights.Length; j++)
                {
                    if (view.spotLights[j] != null)
                    {
                        placedSpotPositions[i][j] = view.spotLights[j].transform.localPosition;
                    }
                }
            }
        }
    }

    private void Update()
    {
        if (!showing || slots.Count == 0) return;
        UpdateAnimation(Time.time - showStartTime);
    }

    /// <summary>台のせり上がり・アルマジロの降下・スコア数え上げ・喜ぶ動き・紙吹雪をまとめて進める</summary>
    private void UpdateAnimation(float t)
    {
        foreach (Slot slot in slots)
        {
            SlotView view = slot.view;
            float local = t - slot.revealTime;

            if (view.blockGroup != null)
            {
                float topHeight = (PODIUM_BASE_HEIGHT + PodiumHeight(1))
                    * EaseOutCubic(Mathf.Clamp01(local / riseDuration));
                float rise = Mathf.Clamp01(topHeight / (PODIUM_BASE_HEIGHT + slot.height));
                view.blockGroup.localScale = new Vector3(1f, Mathf.Max(rise, 0.0001f), 1f);
                view.blockGroup.localPosition = new Vector3(0f, PODIUM_BASE_HEIGHT * rise, 0f);
                UpdateBlockColor(slot, topHeight - PODIUM_BASE_HEIGHT);
            }

            if (view.scoreText != null)
            {
                float count = Mathf.Clamp01((local - slot.riseFinishTime) / 0.8f);
                int shown = Mathf.RoundToInt(Mathf.Lerp(0f, slot.entry.score, EaseOutCubic(count)));
                view.scoreText.text = $"{shown}点";
            }

            if (view.textGroup != null)
            {
                float textPop = EaseOutBack(Mathf.Clamp01((local - slot.riseFinishTime) / 0.35f));
                view.textGroup.localScale = Vector3.one * Mathf.Max(0f, textPop);
            }

            if (view.character == null) continue;

            float dropStart = slot.dropStartTime;
            float dropEnd = slot.dropEndTime;
            if (local < dropStart)
            {
                view.character.localScale = Vector3.zero;
                continue;
            }

            float joyTime = local - (dropEnd + 0.25f);
            Vector3 pos = slot.characterBasePosition;
            Vector3 scale = slot.characterBaseScale;
            Quaternion rot = Quaternion.Euler(0f, slot.characterYaw, 0f);

            if (local < dropEnd)
            {
                float p = (local - dropStart) / Mathf.Max(dropEnd - dropStart, 0.0001f);
                pos.y += characterDropHeight * (1f - p * p);
            }
            else if (joyTime <= 0f)
            {
                float landTime = local - dropEnd;
                float settle = Mathf.Exp(-5f * landTime);
                pos.y += 0.16f * settle * Mathf.Abs(Mathf.Sin(landTime * 10f));
                float squashY = 1f - 0.22f * settle * Mathf.Abs(Mathf.Cos(landTime * 10f));
                scale.y *= squashY;
                float spread = 1f + (1f - squashY) * 0.6f;
                scale.x *= spread;
                scale.z *= spread;
            }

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

                    float squashY = 1f - 0.20f * Mathf.Pow(Mathf.Abs(Mathf.Cos(Mathf.PI * phase)), 3f)
                                      + 0.08f * air;
                    scale.y *= squashY;
                    float spread = 1f + (1f - squashY) * 0.6f;
                    scale.x *= spread;
                    scale.z *= spread;

                    if (rank == 1)
                    {
                        float spin = EaseOutCubic(Mathf.Clamp01(joyTime / 2.2f));
                        rot = Quaternion.Euler(0f, slot.characterYaw + 720f * spin, 0f);
                    }
                    else
                    {
                        float wiggle = Mathf.Sin(joyTime * 2.4f + slot.entry.playerIndex) * 8f;
                        rot = Quaternion.Euler(0f, slot.characterYaw + wiggle, 0f);
                    }
                }
                else
                {
                    float sway = Mathf.Sin(joyTime * 1.4f + slot.entry.playerIndex) * 7f;
                    rot = Quaternion.Euler(0f, slot.characterYaw, 0f) * Quaternion.Euler(10f, 0f, sway);
                }
            }

            view.character.localPosition = pos;
            view.character.localScale = scale;
            view.character.localRotation = rot;

            if (view.crown != null && slot.entry.rank == 1)
            {
                float crownPop = EaseOutBack(Mathf.Clamp01((local - (dropEnd + 0.05f)) / 0.4f));
                view.crown.localScale = slot.crownBaseScale * Mathf.Max(0f, crownPop);
            }
        }

        UpdateConfetti(t);
        UpdateSpotlights(t);
    }

    /// <summary>
    /// 台の色を、今伸びている高さで決める。各順位の最終高さを超えるたびに
    /// 灰(4位)→銅(3位)→銀(2位)→金(1位)と変わり、自分の順位の色より先へは行かない
    /// </summary>
    private void UpdateBlockColor(Slot slot, float currentHeight)
    {
        if (slot.view.blockRenderer == null || rankMaterials == null) return;

        int colorRank = 4;
        if (currentHeight > PodiumHeight(4)) colorRank = 3;
        if (currentHeight > PodiumHeight(3)) colorRank = 2;
        if (currentHeight > PodiumHeight(2)) colorRank = 1;
        colorRank = Mathf.Max(colorRank, slot.entry.rank);
        if (colorRank == slot.shownColorRank) return;
        slot.shownColorRank = colorRank;

        int index = Mathf.Clamp(colorRank - 1, 0, rankMaterials.Length - 1);
        if (rankMaterials[index] != null)
        {
            slot.view.blockRenderer.sharedMaterial = rankMaterials[index];
        }
    }

    private void UpdateSpotlights(float t)
    {
        if (spotlightTime < 0f) return;
        float fade = EaseOutCubic(Mathf.Clamp01((t - spotlightTime) / 0.45f));
        foreach (Slot slot in slots)
        {
            if (slot.entry.rank != 1) continue;
            if (slot.view.spotLights != null)
            {
                foreach (Light light in slot.view.spotLights)
                {
                    if (light != null) light.intensity = SPOTLIGHT_INTENSITY * fade;
                }
            }
            if (slot.view.spotConeRenderers != null && slot.coneProperties != null)
            {
                for (int i = 0; i < slot.view.spotConeRenderers.Length; i++)
                {
                    Renderer renderer = slot.view.spotConeRenderers[i];
                    if (renderer == null) continue;
                    renderer.GetPropertyBlock(slot.coneProperties[i]);
                    Color color = new Color(1f, 0.95f, 0.84f, SPOT_CONE_ALPHA * fade);
                    slot.coneProperties[i].SetColor("_BaseColor", color);
                    renderer.SetPropertyBlock(slot.coneProperties[i]);
                }
            }
        }
    }

    private void UpdateConfetti(float t)
    {
        if (confettiTime < 0f || t < confettiTime) return;

        foreach (Slot slot in slots)
        {
            if (slot.entry.rank != 1 || slot.view.confetti == null) continue;
            ParticleSystem confetti = slot.view.confetti;
            float originX = slot.view.root != null ? slot.view.root.position.x : 0f;
            float originY = PODIUM_BASE_HEIGHT + slot.height + TOP_SLAB_HEIGHT;

            if (!slot.confettiBurstDone)
            {
                slot.confettiBurstDone = true;
                // 子の Rain は別に始めるので、ここでは本体だけ再生する
                confetti.Play(false);
                for (int i = 0; i < confettiBurstCount; i++)
                {
                    Vector3 pos = new Vector3(
                        originX + UnityEngine.Random.Range(-2.2f, 2.2f),
                        originY + UnityEngine.Random.Range(4.36f, 5.96f),
                        UnityEngine.Random.Range(-1.8f, 0.2f));
                    Vector3 velocity = new Vector3(
                        UnityEngine.Random.Range(-0.35f, 0.35f),
                        UnityEngine.Random.Range(-0.8f, -0.2f),
                        0f);
                    EmitRibbonConfetti(confetti, pos, velocity, UnityEngine.Random.Range(2.5f, 4f));
                }
            }

            // 雨は looping + 一定の emission rate で、リザルトにいる間ずっと降り続ける
            if (!slot.rainStarted && slot.rainConfetti != null)
            {
                slot.rainStarted = true;
                slot.rainConfetti.Play(false);
            }
        }
    }

    private static void EmitRibbonConfetti(ParticleSystem confetti, Vector3 position, Vector3 velocity, float lifetime)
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
            startSize3D = new Vector3(
                UnityEngine.Random.Range(0.05f, 0.09f),
                UnityEngine.Random.Range(0.22f, 0.36f), 0.05f),
            startColor = colors[UnityEngine.Random.Range(0, colors.Length)],
            rotation = UnityEngine.Random.Range(0f, 360f),
            angularVelocity = UnityEngine.Random.Range(-720f, 720f),
        };
        confetti.Emit(emit, 1);
    }

    private void AddMissingCharacters(List<MatchStats.Entry> order)
    {
        HashSet<int> included = new HashSet<int>();
        foreach (MatchStats.Entry entry in order)
        {
            included.Add(entry.playerIndex);
        }
        int count = slotViews != null ? Mathf.Min(slotViews.Length, MatchStats.MAX_PLAYERS) : 0;
        for (int playerIndex = 0; playerIndex < count; playerIndex++)
        {
            if (included.Contains(playerIndex)) continue;
            order.Add(new MatchStats.Entry
            {
                playerIndex = playerIndex,
                rank = MatchStats.MAX_PLAYERS
            });
        }
    }

    private static float PodiumHeight(int rank)
    {
        switch (rank)
        {
            case 1: return 2.85f;
            case 2: return 2.20f;
            case 3: return 1.55f;
            default: return 0.9f;
        }
    }

    private float RiseFinishTime(float height)
    {
        float p = (PODIUM_BASE_HEIGHT + height) / (PODIUM_BASE_HEIGHT + PodiumHeight(1));
        return riseDuration * (1f - Mathf.Pow(1f - Mathf.Clamp01(p), 1f / 3f));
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

    /// <summary>
    /// 確認用: Inspector のこのコンポーネントを右クリック > Preview 4 Ranks(再生中のみ)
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
}
