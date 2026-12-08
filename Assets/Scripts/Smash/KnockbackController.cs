using UnityEngine;

/// <summary>
/// プレイヤーのノックバック状態（衝突による吹っ飛び）を管理するクラス。
///
/// 役割：
/// - TopDownPlayerMoveから通常移動・ダッシュ速度を取得し、重力・ノックバック速度と合成してRigidbodyに反映
/// - 衝突で受けたXZ方向のノックバック速度の保持と時間減衰
/// - 入力ロック期間、吹っ飛び状態、吹っ飛び中の重力倍率の管理
/// - Y方向の吹っ飛び初速と、上向き速度の制限
///
/// MoveManagerTest（旧移動）はこのクラスが公開する状態（CurrentKnockbackVelocity, IsLocked,
/// IsAirControlWeakened, AirControlMultiplier）を参照する。
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class KnockbackController : MonoBehaviour
{
    [Header("参照")]
    [Tooltip("接地判定。未設定の場合は同じオブジェクトから自動取得する")]
    public GroundChecker groundChecker;

    [Header("衝突後の制御不能時間")]
    [Tooltip("吹っ飛び・押し負け直後、プレイヤー入力での移動を完全に無効化する時間（秒）。上げるほど長く操作できない")]
    public float knockbackLockDuration = 1f;

    [Header("ノックバックの減衰")]
    [Tooltip("ノックバック速度が時間経過で0に近づく早さ。上げるほど早く収まる。下げるほど長く滑る")]
    public float knockbackDecaySpeed = 4f;

    [Header("吹っ飛び中の落下")]
    [Tooltip("吹っ飛ばされて着地するまでの間、重力を何倍にするか。1=通常の重力。上げるほど速く落ちる")]
    public float knockbackGravityMultiplier = 3f;

    [Header("ステージより下での落下")]
    [Tooltip("ステージより下にいる間の落下の重力を何倍にするか。1=通常の重力。吹っ飛び中かどうかによらず効く")]
    public float belowStageGravityMultiplier = 3f;

    [Tooltip("中心がこの高さより下にいる間を「ステージより下」とみなす。床に立っている時の中心の高さに合わせる")]
    public float belowStageCenterHeight = 2.55f;

    [Header("旧移動スクリプト用（MoveManagerTest）")]
    [Tooltip("この値以上のノックバック速度が残っている間だけ「空中制御弱体化」とみなす")]
    public float airControlKnockbackThreshold = 0.5f;

    [Header("効果音")]
    public AudioClip HitSound;

    private float KnockbackLockDuration => knockbackLockDuration;
    private float KnockbackDecaySpeed => knockbackDecaySpeed;
    private float KnockbackGravityMultiplier => knockbackGravityMultiplier;
    private float BelowStageGravityMultiplier => belowStageGravityMultiplier;
    private float BelowStageCenterHeight => belowStageCenterHeight;
    private float AirControlKnockbackThreshold => airControlKnockbackThreshold;

    private Rigidbody rb;
    private AudioSource audioSource;
    private TopDownPlayerMove topDownMove;
    private bool applyGravity;

    // 現在保持しているXZ方向のノックバック速度
    private Vector3 knockbackVelocity = Vector3.zero;
    private float upwardKnockbackVelocity;
    private Vector3 gravityVelocity = Vector3.zero;
    private Vector3 movementVelocity = Vector3.zero;
    private Vector3 finalVelocity = Vector3.zero;
    private float knockbackLockTimer = 0f;
    // 一時的に使う減衰速度の上書き。0なら通常の減衰速度を使う
    private float decaySpeedOverride = 0f;
    private bool hasUpwardVelocityLimit;
    private float requestedMaxUpwardVelocity;

    // 吹っ飛び状態：最低限の時間が過ぎたうえで着地するまで継続する
    private const float KNOCKED_BACK_DURATION = 0.3f;
    private const float KNOCKED_BACK_MAX_AIR_TIME = 3f;   // 着地を検知できなかった場合の安全弁（秒）
    private float knockedBackTimer = 0f;
    private bool knockedAirborne = false;

    // 物理ステップ直前（＝衝突前）のRigidbody速度。ボタン加速中の勝者が「反発しなかった」ことにするために使う
    private Vector3 preStepVelocity = Vector3.zero;

    public Vector3 CurrentKnockbackVelocity => knockbackVelocity;
    public Vector3 PreStepVelocity => preStepVelocity;

    // 接地状態をPlayerCollisionHandler等の外部クラスからも参照できるように公開する
    public bool IsGrounded => groundChecker != null && groundChecker.IsGrounded;

    // 吹っ飛び中（着地するまで）かどうか。TopDownPlayerMoveはこれがtrueの間、入力による移動を止める
    public bool IsKnockedBack => knockedBackTimer > 0f || knockedAirborne;

    // 衝突直後、入力を完全に無視すべき期間中かどうか
    public bool IsLocked => knockbackLockTimer > 0f;

    // ロックは終わっているが、空中にいて、まだ知覚できる程度のノックバックが残っている間
    public bool IsAirControlWeakened =>
        !IsLocked &&
        groundChecker != null &&
        !groundChecker.IsGrounded &&
        knockbackVelocity.sqrMagnitude > AirControlKnockbackThreshold * AirControlKnockbackThreshold;

    // 旧移動スクリプト用。TopDownPlayerMoveの空中制御はTopDownPlayerMove側のairControlMultiplierを使う
    public float AirControlMultiplier => 0f;

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        topDownMove = GetComponent<TopDownPlayerMove>();
        applyGravity = rb.useGravity;
        rb.useGravity = false;

        Vector3 initialVelocity = rb.linearVelocity;
        knockbackVelocity = new Vector3(initialVelocity.x, 0f, initialVelocity.z);
        gravityVelocity.y = initialVelocity.y;
        finalVelocity = initialVelocity;

        if (groundChecker == null)
        {
            groundChecker = GetComponent<GroundChecker>();
        }

        audioSource = GetComponent<AudioSource>();
    }

    private void Update()
    {
        if (knockbackLockTimer > 0f)
        {
            knockbackLockTimer -= Time.deltaTime;
        }

        // 入力ロックは着地しても解除しない（knockbackLockDurationの秒数ぶん、確実に入力を無効にする）
        bool isGroundedNow = IsGrounded;

        // 吹っ飛び状態：最低限の時間が過ぎたうえで着地したら終了する
        // （着地を検知できない場合でも、安全弁の時間を超えたら終了する）
        if (knockedAirborne && knockedBackTimer <= 0f &&
            (isGroundedNow || knockedBackTimer < -KNOCKED_BACK_MAX_AIR_TIME))
        {
            knockedAirborne = false;
        }

        if (IsKnockedBack)
        {
            knockedBackTimer -= Time.deltaTime;
        }
    }

    private void FixedUpdate()
    {
        preStepVelocity = finalVelocity;

        bool isGrounded = IsGrounded;
        Vector3 targetMovementVelocity = topDownMove != null
            ? topDownMove.GetNormalMoveVelocity() + topDownMove.GetDashVelocity()
            : Vector3.zero;

        if (IsLocked || IsKnockedBack)
        {
            movementVelocity = Vector3.zero;
        }
        else if (isGrounded)
        {
            movementVelocity = targetMovementVelocity;
        }
        else
        {
            float airControl = topDownMove != null
                ? topDownMove.AirControlMultiplier
                : AirControlMultiplier;
            movementVelocity = Vector3.Lerp(movementVelocity, targetMovementVelocity, Mathf.Clamp01(airControl));
        }

        // 中心が、床に立っている時の高さより下にいる間は、ステージ外へ落ちている最中とみなす
        bool isBelowStage = transform.position.y < BelowStageCenterHeight;

        if (applyGravity)
        {
            float gravityMultiplier = IsKnockedBack && !isGrounded ? KnockbackGravityMultiplier : 1f;
            if (isBelowStage)
            {
                // ステージより下では、吹っ飛び中でなくても落下を速くする。
                // 壁の淵で接地扱いになっている間も、落下速度が溜まっていくようにする
                gravityMultiplier = Mathf.Max(gravityMultiplier, BelowStageGravityMultiplier);
            }
            gravityVelocity += Physics.gravity * (gravityMultiplier * Time.fixedDeltaTime);
        }

        // 接地中の縦速度のリセット。ただしステージより下では、淵の上面接触で落下速度が
        // 消え続けないよう対象外にする（壁の天面に乗った時は従来どおり着地が成立する）
        if (isGrounded && !isBelowStage && upwardKnockbackVelocity + gravityVelocity.y <= 0f)
        {
            upwardKnockbackVelocity = 0f;
            gravityVelocity.y = 0f;
        }

        // ノックバック速度の時間減衰（XZ方向のみ。Y方向の落下は重力に任せる）
        float decaySpeed = decaySpeedOverride > 0f ? decaySpeedOverride : KnockbackDecaySpeed;
        if (knockbackVelocity.sqrMagnitude > 0.01f)
        {
            knockbackVelocity = Vector3.Lerp(knockbackVelocity, Vector3.zero, Time.fixedDeltaTime * decaySpeed);
        }
        else
        {
            knockbackVelocity = Vector3.zero;
            decaySpeedOverride = 0f;
        }

        Vector3 velocity = movementVelocity + knockbackVelocity + gravityVelocity;
        velocity.y += upwardKnockbackVelocity;

        if (hasUpwardVelocityLimit && velocity.y > requestedMaxUpwardVelocity)
        {
            upwardKnockbackVelocity -= velocity.y - requestedMaxUpwardVelocity;
            velocity.y = requestedMaxUpwardVelocity;
        }

        rb.linearVelocity = velocity;
        finalVelocity = velocity;
        hasUpwardVelocityLimit = false;
    }

    /// <summary>
    /// XZ方向の外力をノックバック速度に加算し、入力ロック時間をリセットする。
    /// </summary>
    public void ApplyKnockback(Vector3 horizontalForce)
    {
        horizontalForce.y = 0f;
        knockbackVelocity += horizontalForce;
        knockbackLockTimer = KnockbackLockDuration;
        decaySpeedOverride = 0f;
    }

    /// <summary>
    /// 壁の跳ね返り専用。XZ方向の速度を加算するだけで、入力ロックは掛けない。
    /// ロックが掛かるとChargeDashControllerが吹っ飛びとみなしてチャージを中断してしまうため、
    /// チャージ中に壁へ当たったときは、跳ね返ってもチャージが続くようこちらを使う。
    /// </summary>
    public void ApplyWallBounce(Vector3 horizontalForce)
    {
        horizontalForce.y = 0f;
        knockbackVelocity += horizontalForce;
    }

    /// <summary>
    /// 衝突後の水平速度を設定し、入力移動をロックする。
    /// </summary>
    public void SetCollisionVelocity(Vector3 horizontalVelocity)
    {
        horizontalVelocity.y = 0f;
        knockbackVelocity = horizontalVelocity;
        knockbackLockTimer = KnockbackLockDuration;
        decaySpeedOverride = 0f;
    }

    /// <summary>
    /// 衝突後の水平速度と、そのノックバック専用の減衰速度を設定する。
    /// </summary>
    public void SetCollisionVelocity(Vector3 horizontalVelocity, float decaySpeed)
    {
        SetCollisionVelocity(horizontalVelocity);
        decaySpeedOverride = Mathf.Max(0f, decaySpeed);
    }

    /// <summary>
    /// Y方向（上向き）の吹っ飛び初速を与え、吹っ飛び状態（着地まで継続）にする。
    /// 落下は重力に任せるため、ここでは初速の代入のみ行う。
    /// </summary>
    public void ApplyUpwardBounce(float upForce)
    {
        PlayHitSound();
        // 落下で蓄積した縦速度を引き継ぐと、発射直後の縦速度が初速とずれて放物線にならない。
        // 吹っ飛びの開始時点で縦の落下分をリセットし、初速どおりの弾道にする
        gravityVelocity.y = 0f;
        upwardKnockbackVelocity = upForce;

        knockedBackTimer = KNOCKED_BACK_DURATION;
        knockedAirborne = true;
    }

    /// <summary>
    /// 壁接触時の上向き速度上限を次の物理ステップで適用する。
    /// </summary>
    public float LimitUpwardVelocity(float maxUpwardSpeed)
    {
        float currentUpwardVelocity = finalVelocity.y;
        requestedMaxUpwardVelocity = hasUpwardVelocityLimit
            ? Mathf.Min(requestedMaxUpwardVelocity, maxUpwardSpeed)
            : maxUpwardSpeed;
        hasUpwardVelocityLimit = true;
        return currentUpwardVelocity;
    }

    /// <summary>
    /// 衝突音
    /// </summary>
    public void PlayHitSound()
    {
        if (audioSource != null && HitSound != null)
        {
            audioSource.PlayOneShot(HitSound);
        }
    }
}
