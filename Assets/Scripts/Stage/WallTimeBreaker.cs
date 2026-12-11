
using UnityEngine;

/// <summary>
/// 時間経過で壁を壊す。BreakableWall と同じ GameObject に付ける。
/// 四方の壁で timeToBreak をずらすと、順番に壁がなくなる。
/// </summary>
[RequireComponent(typeof(BreakableWall))]
public class WallTimeBreaker : MonoBehaviour, IWallBreakCondition
{
    [Tooltip("試合が始まってから消えるまでの秒数。四方の壁で値をずらすと順番に消える")]
    [Min(0.1f)] public float timeToBreak = 30f;

    private BreakableWall wall;
    private float activatedTime;
    private bool timerStarted;

    private void Awake()
    {
        TryGetComponent(out wall);
    }

    private void OnEnable()
    {
        activatedTime = Time.time;
        timerStarted = false;
    }

    private void Update()
    {
        if (!timerStarted)
        {
            // 試合開始までは数えない。開始した時点で時刻を取り直す
            if (!IsMatchStarted())
            {
                return;
            }
            activatedTime = Time.time;
            timerStarted = true;
        }

        float progress = (Time.time - activatedTime) / timeToBreak;
        if (progress >= 1f)
        {
            wall.Break();
            return;
        }
        wall.ApplyProgress(progress);
    }

    // 壁の復活時に BreakableWall.Revive から呼ばれる。開始時刻を取り直してタイマーを頭から数え直す
    public void ResetForRevive()
    {
        activatedTime = Time.time;
        timerStarted = true;
    }

    // 試合が始まっているか。管理オブジェクトが無い、または単体再生で自動生成された
    // ものしか無い場合は、試合開始を待たずに今までどおり有効化時点から進める
    private static bool IsMatchStarted()
    {
        GameFlowManager flow = GameFlowManager.Instance;
        if (flow == null || flow.State == GameState.Title)
        {
            return true;
        }
        return flow.State == GameState.Playing;
    }
}
