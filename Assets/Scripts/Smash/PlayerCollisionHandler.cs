using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// プレイヤー同士の衝突を解釈するクラス。同質量の弾性衝突として速度を解決し、結果をKnockbackControllerに要求する。
///
/// 役割：
/// - OnCollisionEnterでの衝突検知（相手にもPlayerCollisionHandlerがある場合のみ反応）
/// - 衝突法線・接線方向に速度を分解し、法線成分を交換する物理的な弾性衝突の計算
/// - speedの大小関係に応じて、強い方は法線速度の変化を抑える非対称調整（asymmetryFactor）
/// - ボタン加速中（IsAttack）の衝突は必ず勝敗を決め、勝者は反発せず敗者だけが吹っ飛ぶ
/// - 衝突の勢いに応じた上方向（Y軸）の吹っ飛び初速の計算
/// - 同じ相手との短時間での再衝突を無視する「ペアごとの無敵時間」管理
///   （壁・ギミック等、PlayerCollisionHandlerを持たない相手との衝突はこの対象外）
/// - 壁（ほぼ垂直な面）の判定と、壁に当たったときの上向き速度の制限の要求
///
/// </summary>
[RequireComponent(typeof(KnockbackController))]
public class PlayerCollisionHandler : MonoBehaviour
{
    // 参照（同じオブジェクトから自動取得する）
    private TopDownPlayerMove topDownMove;    // 実際の移動スクリプト
    private ChargeDashController chargeDash;  // チャージ→ダッシュ（無くても動く）
    private KnockbackController knockbackController;
    private GroundChecker ground;

    [Header("衝突反応（同質量の弾性衝突ベース）")]
    [Tooltip("0=完全に物理的な弾性衝突（法線成分を均等にSwap）/ 1=強い方は法線速度をほぼ変えず弱い方だけが強く飛ぶ（ゲーム的な非対称調整）。0〜1")]
    public float asymmetryFactor = 0f;

    [Tooltip("反発の勢い全体に対する倍率。上げるほど強く飛ばされる")]
    public float bounceForceMultiplier = 2.5f;

    [Tooltip("衝突のノックバックに加える速度。反発の向きはそのままで、この値の分だけ強くなる")]
    public float bonusKnockbackSpeed = 10f;

    [Tooltip("ボタン加速中の衝突で勝った側のノックバックが収まる速さ。大きいほど早く止まる")]
    public float winnerKnockbackDecaySpeed = 8f;

    [Header("吹っ飛び（上方向）")]
    [Tooltip("衝突の相対速度1あたりに加える上方向初速。上げるほど勢いのある衝突ほど高く浮く")]
    public float upwardForcePerSpeed = 0.6f;

    [Tooltip("法線方向の相対速度がこの値未満の接触では、上方向の吹っ飛びを入れない")]
    public float upwardBounceMinClosingSpeed = 5f;

    [Tooltip("上方向初速の最小値（衝突さえすれば必ずこれくらいは浮く）")]
    public float minUpwardForce = 1.5f;

    [Tooltip("上方向初速の最大値（暴れすぎ防止のクランプ）")]
    public float maxUpwardForce = 13.3f;

    [Header("同じ相手との再衝突防止")]
    [Tooltip("同じ相手と衝突した後、この時間内は同じ相手との衝突を無視する（秒）。" +
             "壁やギミックなど、PlayerCollisionHandlerを持たない相手との衝突には影響しない。")]
    public float sameTargetCooldown = 0.4f;

    [Header("壁との衝突")]
    [Tooltip("接触面の法線のY成分の絶対値がこの値未満なら「壁」とみなす。0=完全に垂直な面のみ、大きいほど傾いた面も壁扱い。0〜1")]
    public float wallNormalYThreshold = 0.5f;

    [Tooltip("壁に接触している間、上向きの速度をこの値までに制限する。0=壁に当たっても上へは飛ばない。上げるほど上へ飛びやすい")]
    public float wallMaxUpwardSpeed = 0f;

    [Tooltip("壁に当たったときの横方向の跳ね返りの強さ。1=速度をそのまま反射（勢いは変わらない）。上げるほど強く跳ね返る")]
    public float wallBounceMultiplier = 1.2f;

    [Tooltip("壁との接触で上向き速度を抑えたときにログを出す（原因調査用）")]
    public bool logWallContacts = false;

    private float AsymmetryFactor => Mathf.Clamp01(asymmetryFactor);
    private float BounceForceMultiplier => bounceForceMultiplier;
    private float BonusKnockbackSpeed => Mathf.Max(0f, bonusKnockbackSpeed);
    private float WinnerKnockbackDecaySpeed => Mathf.Max(0f, winnerKnockbackDecaySpeed);
    private float UpwardForcePerSpeed => upwardForcePerSpeed;
    private float UpwardBounceMinClosingSpeed => Mathf.Max(0f, upwardBounceMinClosingSpeed);
    private float MinUpwardForce => minUpwardForce;
    private float MaxUpwardForce => maxUpwardForce;
    private float SameTargetCooldown => sameTargetCooldown;
    private float WallNormalYThreshold => Mathf.Clamp01(wallNormalYThreshold);
    private float WallMaxUpwardSpeed => Mathf.Max(0f, wallMaxUpwardSpeed);

    // 相手ごとに記録する最終ヒット時刻（ペアごとの無敵時間判定に使用）。キーは相手のEntityId
    private readonly Dictionary<EntityId, float> lastHitTimes = new Dictionary<EntityId, float>();

    // 着地検知用：前フレームの接地状態を記憶しておき、非接地→接地に変わった瞬間を捉える
    private bool wasGroundedLastFrame = true;

    private bool IsGrounded => ground != null && ground.IsGrounded;

    // 撃墜の記録（MatchStats）に使うプレイヤー番号。RespawnManager と同じ joyconIndex
    private int PlayerId => topDownMove != null ? topDownMove.joyconIndex : -1;

    private void Awake()
    {
        topDownMove = GetComponent<TopDownPlayerMove>();
        chargeDash = GetComponent<ChargeDashController>();
        knockbackController = GetComponent<KnockbackController>();
        ground = GetComponent<GroundChecker>();
        wasGroundedLastFrame = IsGrounded;
    }

    private void Update()
    {
        // 着地検知：前フレームは空中で、今フレームで接地した瞬間に同じ相手との無敵情報をリセットする
        bool isGroundedNow = IsGrounded;
        if (isGroundedNow && !wasGroundedLastFrame)
        {
            lastHitTimes.Clear();
        }
        wasGroundedLastFrame = isGroundedNow;
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!collision.collider.TryGetComponent(out PlayerCollisionHandler other))
        {
            // 壁・ギミック等、プレイヤーでない相手：壁なら強く跳ね返し、上向き速度も抑える
            if (collision.rigidbody != null && !collision.rigidbody.isKinematic)
            {
                MatchStats.RegisterNonPlayerHit(PlayerId, collision.rigidbody.gameObject);
            }
            NotifyWallHitBreaker(collision);
            BounceOffWall(collision);
            SuppressUpwardVelocityAgainstWall(collision);
            return;
        }

        // 同じ相手と直前にぶつかっていて、まだ無敵時間内なら無視する
        if (lastHitTimes.TryGetValue(other.GetEntityId(), out float lastHitTime) && Time.time - lastHitTime < SameTargetCooldown) return;

        // 片方の処理だけで両者分を解決する（自分のEntityIdが小さい方が代表して処理）
        if (GetEntityId() > other.GetEntityId()) return;

        if (PlayerId >= 0 && other.PlayerId < 0)
        {
            MatchStats.RegisterNonPlayerHit(PlayerId, other.gameObject);
        }
        else if (PlayerId < 0 && other.PlayerId >= 0)
        {
            MatchStats.RegisterNonPlayerHit(other.PlayerId, gameObject);
        }

        Vector3 contactNormal = collision.GetContact(0).normal; // otherからthisへ向かう方向

        ResolvePlayerCollision(this, other, contactNormal);

        // 両者に「相手とぶつかった時刻」を記録する
        RecordHit(other);
        other.RecordHit(this);
    }

    // 相手とぶつかった時刻を自分の記録へ残す。無敵時間を過ぎた古い記録はここで落とす
    private void RecordHit(PlayerCollisionHandler other)
    {
        float now = Time.time;
        lastHitTimes[other.GetEntityId()] = now;

        List<EntityId> expiredKeys = null;
        foreach (KeyValuePair<EntityId, float> entry in lastHitTimes)
        {
            if (now - entry.Value >= SameTargetCooldown)
            {
                (expiredKeys ??= new List<EntityId>()).Add(entry.Key);
            }
        }
        if (expiredKeys == null) return;
        foreach (EntityId key in expiredKeys) lastHitTimes.Remove(key);
    }

    // ぶつかった相手が回数で壊れる壁なら、ヒットを通知する
    private void NotifyWallHitBreaker(Collision collision)
    {
        if (collision.collider.TryGetComponent(out WallHitBreaker hitBreaker) && hitBreaker.isActiveAndEnabled)
        {
            hitBreaker.RegisterHit(collision.relativeVelocity.magnitude);
        }
    }

    private void BounceOffWall(Collision collision)
    {
        Vector3 velocity = knockbackController.PreStepVelocity;
        velocity.y = 0f;

        // 壁の角では複数の壁に同時に当たることがあるので、全ての接触を見てから決める。
        // 最初の接触だけで決めると、その接触が「離れる向き」だった時に、もう一方の壁への跳ね返りが抜けてしまう
        Vector3 bestNormal = Vector3.zero;
        float bestVelocityTowardWall = 0f;
        bool hasWallContact = false;

        for (int i = 0; i < collision.contactCount; i++)
        {
            Vector3 normal = collision.GetContact(i).normal;
            if (Mathf.Abs(normal.y) >= WallNormalYThreshold) continue;

            normal.y = 0f;
            if (normal.sqrMagnitude < 0.0001f) continue;
            normal.Normalize();

            float velocityTowardWall = Vector3.Dot(velocity, normal);
            if (velocityTowardWall > 0f)
            {
                normal = -normal;
                velocityTowardWall = -velocityTowardWall;
            }

            if (!hasWallContact || velocityTowardWall < bestVelocityTowardWall)
            {
                hasWallContact = true;
                bestNormal = normal;
                bestVelocityTowardWall = velocityTowardWall;
            }
        }

        if (!hasWallContact) return;
        if (bestVelocityTowardWall >= -0.01f) return;

        Vector3 reflectedVelocity = Vector3.Reflect(velocity, bestNormal);
        Vector3 bounceForce = (reflectedVelocity - velocity) * Mathf.Max(0f, wallBounceMultiplier);

        // チャージ中は、跳ね返りで入力ロックが掛かるとチャージまで消えてしまう（#119）。
        // 跳ね返りの速度だけを足し、チャージは続ける
        if (chargeDash != null && chargeDash.IsCharging)
        {
            knockbackController.ApplyWallBounce(bounceForce);
        }
        else
        {
            knockbackController.ApplyKnockback(bounceForce);
        }
    }

    // 壁に接触し続けている間も上向き速度を抑える（Enterだけだと、押し付け中に再び上へ押し出されるため）
    private void OnCollisionStay(Collision collision)
    {
        if (collision.collider.GetComponent<PlayerCollisionHandler>() != null) return;
        SuppressUpwardVelocityAgainstWall(collision);
    }

    // 壁（ほぼ垂直な面）に接触している間、上向きの速度を抑えるようKnockbackControllerに要求する。
    // 床や緩い坂（法線のYが大きい面）は対象外なので、通常の接地・坂の移動には影響しない。
    private void SuppressUpwardVelocityAgainstWall(Collision collision)
    {
        bool touchingWall = false;
        float threshold = WallNormalYThreshold;
        for (int i = 0; i < collision.contactCount; i++)
        {
            if (Mathf.Abs(collision.GetContact(i).normal.y) < threshold)
            {
                touchingWall = true;
                break;
            }
        }
        if (!touchingWall) return;

        float maxUpward = WallMaxUpwardSpeed;
        float before = knockbackController.LimitUpwardVelocity(maxUpward);

        if (logWallContacts && before > maxUpward)
        {
            Debug.Log($"{name}: 壁接触で上向き速度を抑制 y={before:F2} → {maxUpward:F2} / 相手={collision.collider.name} / 法線={collision.GetContact(0).normal}");
        }
    }

    // 衝突計算に使う「入力由来のXZ移動速度」。実際に動かしているTopDownPlayerMoveから取得する
    private Vector3 GetCurrentMoveVelocity()
    {
        if (topDownMove != null) return topDownMove.GetInputMoveVelocity();
        return Vector3.zero;
    }

    // 最大チャージのダッシュ中なら、最初の1回だけヒットストップの長さ（秒）を返す。それ以外は0
    private float ConsumeHitStopDuration()
    {
        return chargeDash != null ? chargeDash.ConsumeHitStopDuration() : 0f;
    }

    // ボタン加速中の勝敗判定。必ずどちらかを勝者にする。
    // 1. 実際の速さが大きい方が勝つ  2. 同速なら加速中の側が勝つ  3. それでも決まらなければ（両者加速中など）ランダム
    private static bool DecideAttackWinner(float speedA, float speedB, bool aAttack, bool bAttack)
    {
        const float TIE_EPSILON = 0.0001f;
        float diff = speedA - speedB;
        if (Mathf.Abs(diff) > TIE_EPSILON) return diff > 0f;
        if (aAttack != bAttack) return aAttack;
        return Random.value < 0.5f;
    }

    // ボタン加速中の衝突処理。法線方向の速度を交換して反発させ、敗者だけが上方向にも吹っ飛ぶ。
    private static void ResolveAttackCollision(PlayerCollisionHandler a, PlayerCollisionHandler b, Vector3 normal,
                                               Vector3 velA, Vector3 velB, bool aAttack, bool bAttack)
    {
        bool aWins = DecideAttackWinner(velA.magnitude, velB.magnitude, aAttack, bAttack);
        PlayerCollisionHandler loser = aWins ? b : a;
        PlayerCollisionHandler winner = aWins ? a : b;

        // 勝者が敗者を飛ばした（敗者が落ちたら勝者の「落とした」になる）
        MatchStats.RegisterHit(winner.PlayerId, loser.PlayerId);
        Vector3 winnerVel = aWins ? velA : velB;
        Vector3 loserVel = aWins ? velB : velA;

        float winnerN = Vector3.Dot(winnerVel, normal);
        float loserN = Vector3.Dot(loserVel, normal);

        // 法線方向の速度変化を両者に反対向きで与え、反発倍率をかける（接線方向はそのまま）
        float bounceMultiplier = a.BounceForceMultiplier;
        Vector3 winnerResult = winnerVel + (normal * ((loserN - winnerN) * bounceMultiplier));
        Vector3 loserResult = loserVel + (normal * ((winnerN - loserN) * bounceMultiplier));

        // 敗者の反発に、ボーナス分を足す
        Vector3 loserDelta = loserResult - loserVel;
        if (loserDelta.sqrMagnitude > 0.0001f) loserResult += loserDelta.normalized * a.BonusKnockbackSpeed;

        // 勝者は反転させず、相手へ向かう向きの速度を0までに止める
        Vector3 winnerToward = winner == b ? -normal : normal;
        float winnerTowardSpeed = Vector3.Dot(winnerResult, winnerToward);
        if (winnerTowardSpeed < 0f) winnerResult -= winnerToward * winnerTowardSpeed;

        winner.knockbackController.SetCollisionVelocity(winnerResult, a.WinnerKnockbackDecaySpeed);
        loser.knockbackController.SetCollisionVelocity(loserResult);

        float closingSpeed = Mathf.Abs(Vector3.Dot(velA, normal) - Vector3.Dot(velB, normal));
        if (closingSpeed >= a.UpwardBounceMinClosingSpeed)
        {
            float upForce = Mathf.Clamp(closingSpeed * a.UpwardForcePerSpeed, a.MinUpwardForce, a.MaxUpwardForce);
            loser.knockbackController.ApplyUpwardBounce(upForce);
        }
    }

    private static void ResolvePlayerCollision(PlayerCollisionHandler a, PlayerCollisionHandler b, Vector3 normalBtoA)
    {
        // 衝突法線（水平面のみで計算。立体的な乗り上げ等は無視する）
        Vector3 normal = -normalBtoA.normalized; // aからbへ向かう方向
        normal.y = 0f;
        if (normal.sqrMagnitude < 0.0001f) normal = Vector3.forward;
        normal.Normalize();

        // 各プレイヤーの現在のXZ速度（入力由来の移動 + 既存のノックバック）を取得
        Vector3 velA = a.GetCurrentMoveVelocity() + a.knockbackController.CurrentKnockbackVelocity;
        Vector3 velB = b.GetCurrentMoveVelocity() + b.knockbackController.CurrentKnockbackVelocity;

        // 最大チャージのダッシュでぶつかったときは、1回だけヒットストップを入れる
        float hitStopDuration = Mathf.Max(a.ConsumeHitStopDuration(), b.ConsumeHitStopDuration());
        if (hitStopDuration > 0f) HitStop.Request(hitStopDuration);

        // ボタン加速中の衝突は、必ず勝敗を決める（勝者は反発せず、敗者だけが吹っ飛ぶ）
        bool aAttack = a.topDownMove != null && a.topDownMove.IsAttack;
        bool bAttack = b.topDownMove != null && b.topDownMove.IsAttack;
        if (aAttack || bAttack)
        {
            ResolveAttackCollision(a, b, normal, velA, velB, aAttack, bAttack);
            return;
        }

        // 各速度を「法線方向の成分」と「接線方向の成分」に分解する
        float velA_n = Vector3.Dot(velA, normal);
        float velB_n = Vector3.Dot(velB, normal);

        // 同質量の1次元弾性衝突：法線方向の速度成分を完全に交換するのが物理的に正しい
        float newVelA_n = velB_n;
        float newVelB_n = velA_n;

        // ゲーム的な非対称調整：実際に今動いている速さが大きい方は法線速度の変化を抑え、
        // 弱い方（遅い方・止まっている方）だけが強く飛ばされるようにブレンドする
        // ※設定上のspeedではなく、実際の現在の速度の大きさを使う。
        //   設定値を使うと「止まっている相手」と「全力で動いている相手」が同じspeed設定の場合に
        //   誤って「互角」と判定されてしまうため。
        float speedA = velA.magnitude;
        float speedB = velB.magnitude;

        // 両者ともほぼ停止している場合は「互角」として扱う（0除算回避と誤判定防止を兼ねる）
        float weightAIsStronger;
        if (speedA + speedB < 0.0001f)
        {
            weightAIsStronger = 0.5f;
        }
        else
        {
            weightAIsStronger = speedA / (speedA + speedB); // 0.5なら互角、1に近いほどAが圧倒的に強い
        }

        // strongerSideほどasymmetryFactorの影響を強く受け、自分の法線速度を変えない（=元の値に近づける）
        float blendA = a.AsymmetryFactor * Mathf.Clamp01((weightAIsStronger - 0.5f) * 2f); // Aが強い時に効く
        float blendB = a.AsymmetryFactor * Mathf.Clamp01((0.5f - weightAIsStronger) * 2f); // Bが強い時に効く

        newVelA_n = Mathf.Lerp(newVelA_n, velA_n, blendA);
        newVelB_n = Mathf.Lerp(newVelB_n, velB_n, blendB);

        Vector3 velA_t = velA - (normal * velA_n);
        Vector3 velB_t = velB - (normal * velB_n);
        Vector3 resultVelA = velA_t + (normal * newVelA_n);
        Vector3 resultVelB = velB_t + (normal * newVelB_n);

        // 反発の向きに、そのままボーナス分を足す
        Vector3 knockbackA = (resultVelA - velA) * a.BounceForceMultiplier;
        Vector3 knockbackB = (resultVelB - velB) * a.BounceForceMultiplier;
        if (knockbackA.sqrMagnitude > 0.0001f) knockbackA += knockbackA.normalized * a.BonusKnockbackSpeed;
        if (knockbackB.sqrMagnitude > 0.0001f) knockbackB += knockbackB.normalized * a.BonusKnockbackSpeed;
        a.knockbackController.ApplyKnockback(knockbackA);
        b.knockbackController.ApplyKnockback(knockbackB);

        // お互いに押し合った扱い。どちらが先に落ちても、直前に触れた相手が「落とした」側になる
        MatchStats.RegisterHit(a.PlayerId, b.PlayerId);
        MatchStats.RegisterHit(b.PlayerId, a.PlayerId);

        // 吹っ飛び（上方向）：衝突の勢い＝法線方向の相対速度の大きさに応じて決める
        float closingSpeed = Mathf.Abs(velA_n - velB_n);
        if (closingSpeed >= a.UpwardBounceMinClosingSpeed)
        {
            float upForce = Mathf.Clamp(closingSpeed * a.UpwardForcePerSpeed, a.MinUpwardForce, a.MaxUpwardForce);

            // 強く飛ばされた側ほど高く浮くように、変化量の比率で上方向初速にも差をつける
            float changeA = Mathf.Abs(newVelA_n - velA_n);
            float changeB = Mathf.Abs(newVelB_n - velB_n);
            float changeTotal = Mathf.Max(changeA + changeB, 0.0001f);

            float upForceA = Mathf.Clamp(upForce * (changeA / changeTotal) * 2f, a.MinUpwardForce * 0.3f, a.MaxUpwardForce);
            float upForceB = Mathf.Clamp(upForce * (changeB / changeTotal) * 2f, a.MinUpwardForce * 0.3f, a.MaxUpwardForce);

            a.knockbackController.ApplyUpwardBounce(upForceA);
            b.knockbackController.ApplyUpwardBounce(upForceB);
        }
    }
}
