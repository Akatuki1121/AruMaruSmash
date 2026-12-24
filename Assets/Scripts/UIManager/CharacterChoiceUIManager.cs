using UnityEngine.UI;
using UnityEngine;

public class CharacterChoiceUIManager : BaseUIManager
{
    [Header("スタートボタン")]
    [SerializeField] private GameObject startButtonImage;
    [SerializeField] private Sprite normalStartSprite;
    [SerializeField] private Sprite pressedStartSprite;

    private ButtonManager button;
    private GameFlowManager flow;

    public GameObject[] selectPlayer;
    public GameObject[] readyImage;

    private void Start()
    {
        button = FindAnyObjectByType<ButtonManager>();
        flow = GameFlowManager.Instance;

        // 最初はスタートボタンを非表示
        startButtonImage.SetActive(false);

        // 最初は準備OK画像を非表示
        foreach (GameObject image in readyImage)
        {
            if (image != null)
                image.SetActive(false);
        }

        UpdateReadyImages();
    }

    private void Update()
    {
        if (flow == null) return;
        if (flow.State != GameState.CharacterSelect) return;
        if (flow.IsInputLocked) return;

        // 各Joy-Conの決定ボタンを個別に確認
        foreach (PlayerSlot player in flow.Players.ActivePlayers)
        {
            int slot = player.index;
            int deviceId = player.deviceId;

            // 準備OK　or ゲーム開始の判定
            if (GetConfirmButtonDown(deviceId))
            {
                if (player.hasConfirmedReady)
                {
                    if (flow.Players.AllConfirmed)
                    {
                        OnStartGame();
                        PlayOKSE();
                        return;
                    }
                }
                else
                {
                    // 準備OK状態にする
                    flow.ConfirmReady(slot);
                    PlaySelectSE();

                    Debug.Log($"{slot + 1}P 準備OK！");

                    if(flow.Players.AllConfirmed)
                    {
                        // 全員準備OKならスタートボタンを表示
                        startButtonImage.SetActive(true);
                    }
                }
            }

            // キャンセルで準備OK解除 誰も準備OKしていない状態でキャンセルを押すと、タイトル画面に戻る
            // キャンセルボタン
            if (GetCancelButtonDown(deviceId))
            {
                if (player.hasConfirmedReady)
                {
                    // 自分が準備OKなら解除
                    flow.CancelCharacter(slot);
                    PlayCancelSE();
                    Debug.Log($"{slot + 1}P 準備OK解除");

                    // 誰かが準備OKしている状態でキャンセルを押すと、スタートボタンを非表示にする
                    if (!flow.Players.AllConfirmed)
                    {
                        startButtonImage.SetActive(false);
                    }
                }
                else
                {
                    // 誰も準備OKしていなければタイトルへ戻る
                    bool anyoneReady = false;

                    foreach (PlayerSlot p in flow.Players.JoinedPlayers)
                    {
                        if (p.hasConfirmedReady)
                        {
                            anyoneReady = true;
                            break;
                        }
                    }

                    if (!anyoneReady)
                    {
                        OnBackTitle();
                        return;
                    }
                }
            }
        }

        UpdateReadyImages();
    }

    private void UpdateReadyImages()
    {
        if (flow == null) return;

        foreach (PlayerSlot player in flow.Players.slots)
        {
            int slot = player.index;

            if (slot >= readyImage.Length)
                continue;

            if (readyImage[slot] == null)
                continue;

            readyImage[slot].SetActive(player.IsActive && player.hasConfirmedReady);
        }
    }

    // ゲーム開始ボタンから呼ぶ
    public void OnStartGame()
    {
        if (flow == null || button == null)
            return;

        if (!flow.Players.AllConfirmed)
        {
            Debug.Log("まだ全員準備OKではありません");
            return;
        }

        Debug.Log("はじめましょう");
        button.OnStartGameClicked();
    }

    // タイトルに戻る処理
    public void OnBackTitle()
    {
        if (flow == null || button == null)
            return;
        Debug.Log("タイトルに戻ります");
        button.OnBackTitleClicked();
    }
}
