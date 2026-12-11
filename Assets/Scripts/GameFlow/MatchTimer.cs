using System;
using TMPro;
using Unity.VisualScripting;
using UnityEngine;

/// <summary>
/// 試合時間の管理。Game シーンに1つ置く。
/// GameState が Playing の間だけ時間が進み(ポーズ中は止まる)、matchSeconds に達したら
/// GameEvent.MatchEnd を Request して Result へ遷移させる。
/// GameFlowManager が無い(Game シーンを単体で再生した)場合も時間は進み、終了時はイベントだけ飛ばす。
/// 壁の崩壊タイミングは WallTimeSequencer(startDelay / interval)側で決める
/// </summary>
public class MatchTimer : MonoBehaviour
{
    [Tooltip("カウントダウン時間(秒)。3秒")]
    [Min(1f)] public float countdownSeconds = 3f;

    [Tooltip("カウントダウンを表示するテキスト。未設定なら表示しない")]
    public TMP_Text countdownText;

    [Tooltip("試合時間(秒)。3分 = 180")]   // α・β発表時は1分
    [Min(1f)] public float matchSeconds = 60f;

    [Tooltip("残り時間を m:ss で表示するテキスト。未設定なら表示しない")]
    public TMP_Text timerText;

    [Header("SE")]
    [SerializeField] private AudioSource countdownPlayer;

    [Header("BGM")]
    [SerializeField] private AudioSource bgmPlayer;

    /// <summary>試合開始からの経過秒数(Playing 中のみ加算)</summary>
    public float ElapsedSeconds { get; private set; }

    /// <summary>カウントダウン開始からの経過秒数(Playing 中のみ加算)</summary>
    public float ElapsedCountdownSeconds { get; private set; }

    public float CountdownSeconds
    {
        get { return Mathf.Max(0f, countdownSeconds - ElapsedCountdownSeconds); }
    }
    public float RemainingSeconds
    {
        get { return Mathf.Max(0f, matchSeconds - ElapsedSeconds); }
    }

    public bool IsFinished { get; private set; }

    /// <summary>試合時間が尽きたときに1回だけ呼ばれる</summary>
    public event Action OnMatchFinished;

    private int m_shown_seconds = -1;
    private int m_shown_countdown_seconds = -1;

    private void Start()
    {
        bgmPlayer?.Stop();
        countdownPlayer?.Play();
        RefreshText();
    }

    private void Update()
    {
        if (IsFinished)
        {
            return;
        }

        if (IsCountdown())
        {
            ElapsedCountdownSeconds += Time.deltaTime;
            RefreshCountdownText();

            if (CountdownSeconds <= 0f)
            {
                GameFlowManager flow = GameFlowManager.Instance;

                if (flow != null &&
                    flow.Request(GameEvent.CountdownFinished))
                {
                    bgmPlayer?.Play();
                    //countdownPlayer?.Stop();
                }
            }

            return;
        }

        if (IsPlaying())
        {
            ElapsedSeconds += Time.deltaTime;
            RefreshText();
            if (ElapsedSeconds >= matchSeconds)
            {
                Finish();
            }
        }
    }

    private static bool IsStandalone()
    {
        // Game シーンを単体再生した場合、管理オブジェクトが無いか、
        // Title 状態で自動生成されたものしか無い。その場合はこちらで時間を進める
        GameFlowManager flow = GameFlowManager.Instance;
        return flow == null || flow.State == GameState.Title;
    }

    private bool IsPlaying()
    {
        // 単体再生の場合は、こちらのカウントダウンが終わっていれば試合中として扱う
        if (IsStandalone())
        {
            return CountdownSeconds <= 0f;
        }
        return GameFlowManager.Instance.State == GameState.Playing;
    }

    private bool IsCountdown()
    {
        // 単体再生の場合は、こちらのカウントダウンが残っている間をカウントダウン中として扱う
        if (IsStandalone())
        {
            return CountdownSeconds > 0f;
        }
        return GameFlowManager.Instance.State == GameState.Countdown;
    }

    private void Finish()
    {
        GameFlowManager flow = GameFlowManager.Instance;
        // Playing中、またはGameシーン単体再生で参加者がいる場合はResultへの遷移を要求する。
        // フェード中などで受け付けられなかった場合は、次フレームでもう一度試す。
        bool canRequestResult = flow != null &&
            (flow.State == GameState.Playing ||
             (flow.State == GameState.Title && flow.Players.ActiveCount > 0));
        if (canRequestResult && !flow.Request(GameEvent.MatchEnd))
        {
            return;
        }

        IsFinished = true;
        if (OnMatchFinished != null)
        {
            OnMatchFinished();
        }
    }

    private void RefreshText()
    {
        // 試合時間表示
        if (timerText == null)
        {
            return;
        }

        int seconds = Mathf.CeilToInt(RemainingSeconds);
        if (seconds == m_shown_seconds)
        {
            return;
        }
        m_shown_seconds = seconds;
        timerText.text = string.Format("{0}:{1:00}", seconds / 60, seconds % 60);
    }

    private void RefreshCountdownText()
{
    if (countdownText == null)
    {
        return;
    }

    int seconds = Mathf.CeilToInt(CountdownSeconds);

    if (seconds == m_shown_countdown_seconds)
    {
        return;
    }

    m_shown_countdown_seconds = seconds;

    if (seconds <= 0)
    {
        countdownText.text = string.Empty;
    }
    else
    {
        countdownText.text = seconds.ToString();
    }
}
}