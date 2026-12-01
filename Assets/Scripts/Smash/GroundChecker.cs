using UnityEngine;

/// <summary>
/// 接地判定のみを担当するクラス。
/// 「Ground」タグを持つコライダーと接触している間はIsGroundedがtrueになる。
/// 加えて、壊れる壁（BreakableWall）の上面に乗っている間も接地として扱う。
/// 壁の上面は床と同じく立てる場所で、接地扱いにしないと、壁の上に吹っ飛ばされた
/// プレイヤーが操作を取り戻せず、内側へ戻れない（淵で固まってしまう）ため。
/// 壁の側面は接地にしない。接触法線のY成分が大きいものだけを上面とみなす。
///
/// 現時点では平面のみを想定しており、接触点の法線方向（上面か側面か）のチェックは行わない。
/// 将来、壁や斜面との区別が必要になった場合は、OnCollisionStay内で
/// collision.GetContact(0).normal のY成分をチェックする処理を追加すること。
/// </summary>
public class GroundChecker : MonoBehaviour
{
    // 接地判定の閾値
    private const int NO_GROUND_CONTACT = 0;

    // 壁の上面とみなす接触法線のY成分の下限。
    // PlayerCollisionHandler の壁判定（|normal.y| が wallNormalYThreshold = 0.5 未満なら壁）と対の値で、
    // 0.5以上なら側面ではなく上面として扱う
    private const float WALL_TOP_MIN_NORMAL_Y = 0.5f;

    // 壁の上面との接触が途切れてからも接地を保つ猶予（秒）。
    // 物理ステップの隙間で判定がちらつかないようにするためのもの
    private const float WALL_TOP_GROUND_GRACE = 0.05f;

    [Header("接地判定")]
    [Tooltip("地面と判定するオブジェクトのタグ名")]
    public string groundTag = "Ground";

    // 何個の地面コライダーと同時に接触しているかを数える。
    // 複数の地面オブジェクトに同時に触れている場合でも、
    // 1つでも触れていればIsGroundedはtrueになる。
    private int groundContactCount = 0;

    // 最後に壁の上面へ触れていた物理時刻
    private float lastWallTopContactTime = -999f;

    public bool IsGrounded => groundContactCount > NO_GROUND_CONTACT
        || Time.fixedTime - lastWallTopContactTime <= WALL_TOP_GROUND_GRACE;

    private void OnCollisionEnter(Collision collision)
    {
        if (collision.collider.CompareTag(groundTag))
        {
            groundContactCount++;
        }
    }

    private void OnCollisionExit(Collision collision)
    {
        if (collision.collider.CompareTag(groundTag))
        {
            groundContactCount = Mathf.Max(NO_GROUND_CONTACT, groundContactCount - 1);
        }
    }

    private void OnCollisionStay(Collision collision)
    {
        // 壊れる壁の上面に乗っている間は接地として扱い、操作で内側へ戻れるようにする。
        // 側面・下面への接触は対象外（法線のY成分が大きい接触だけを見る）
        if (!collision.collider.TryGetComponent(out BreakableWall _)) return;

        for (int i = 0; i < collision.contactCount; i++)
        {
            if (collision.GetContact(i).normal.y >= WALL_TOP_MIN_NORMAL_Y)
            {
                lastWallTopContactTime = Time.fixedTime;
                return;
            }
        }
    }
}
