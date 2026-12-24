
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

public class OptionUIManager : BaseUIManager
{
    [Header("遊び方ボタン")]
    [SerializeField] private Image howToPlayButtonImage;
    [SerializeField] private Sprite normalHowToPlaySprite;
    [SerializeField] private Sprite pressedHowToPlaySprite;

    [Header("SEボタン")]
    [SerializeField] private Image SEButtonImage;
    [SerializeField] private Sprite normalSESprite;
    [SerializeField] private Sprite pressedSESprite;

    [Header("SEスライダー")]
    [SerializeField] private SliderScript SESlider;

    [Header("BGMボタン")]
    [SerializeField] private Image BGMButtonImage;
    [SerializeField] private Sprite normalBGMSprite;
    [SerializeField] private Sprite pressedBGMSprite;

    [Header("BGMスライダー")]
    [SerializeField] private SliderScript BGMSlider;

    [Header("戻るボタン")]
    [SerializeField] private Image backButtonImage;
    [SerializeField] private Sprite normalBackSprite;
    [SerializeField] private Sprite pressedBackSprite;

    [Header("ボタン演出")]
    [SerializeField] private float selectedScale = 1.2f;
    [SerializeField] private float pressedScale = 0.95f;
    [SerializeField] private float pressDuration = 0.15f;
    [SerializeField] private float scaleSpeed = 12f;

    [Header("スライダー長押し")]
    [SerializeField] private float firstRepeatDelay = 0.4f;
    [SerializeField] private float repeatInterval = 0.1f;

    private float repeatTimer; // 長押し用

    private ButtonManager button;

    private const int MAX_V_SELECT = 3;
    private const int MIN_V_SELECT = 0;

    private int selectV = 0;

    private UIInputDirection previousDirection =
        UIInputDirection.None;

    private Vector3 howToPlayOriginalScale;
    private Vector3 SEOriginalScale;
    private Vector3 BGMOriginalScale;
    private Vector3 backOriginalScale;

    private bool isPressing = false;

    private void Start()
    {
        button = FindAnyObjectByType<ButtonManager>();

        if (howToPlayButtonImage != null)
        {
            howToPlayOriginalScale =
                howToPlayButtonImage.rectTransform.localScale;
        }

        if (SEButtonImage != null)
        {
            SEOriginalScale =
                SEButtonImage.rectTransform.localScale;
        }

        if (BGMButtonImage != null)
        {
            BGMOriginalScale =
                BGMButtonImage.rectTransform.localScale;
        }

        if (backButtonImage != null)
        {
            backOriginalScale =
                backButtonImage.rectTransform.localScale;
        }

        SyncVolumeSliders();

        UpdateButtonSprites();
    }

    private void OnEnable()
    {
        isPressing = false;
        previousDirection = UIInputDirection.None;

        SyncVolumeSliders();
    }

    private void Update()
    {
        if (button == null || isPressing) return;

        UIInputDirection direction = GetStick();

        // スティックを倒した瞬間だけ選択変更
        if (direction != UIInputDirection.None &&
            previousDirection == UIInputDirection.None)
        {
            switch (direction)
            {
                case UIInputDirection.Up:
                    selectV--;
                    break;

                case UIInputDirection.Down:
                    selectV++;
                    break;
            }

            selectV = Mathf.Clamp(
                selectV,
                MIN_V_SELECT,
                MAX_V_SELECT
            );

            PlaySelectSE();
        }

        // 選択中のボタンを拡大
        UpdateButtonScale();

        // スライダー操作
        if(selectV == 1 || selectV == 2)
        {
            ChangeSliderValue(selectV);
        }

        previousDirection = direction;

        // キャンセルで前の画面に戻る
        if (GetCancelButtonDown())
        {
            PlayCancelSE();
            button.OnBackTitleClicked();
        }

        if (!GetConfirmButtonDown()) return;

        StartCoroutine(PressButtonRoutine());

        if(selectV == 0)
        {
            PlayOKSE();
        }
        else if (selectV == 3)
        {
            PlayCancelSE();
        }

        Debug.Log($"Optionの選択は：{selectV}");
    }

    private void UpdateButtonScale()
    {
        SetButtonScale(
            howToPlayButtonImage,
            howToPlayOriginalScale,
            selectV == 0
        );

        SetButtonScale(
            SEButtonImage,
            SEOriginalScale,
            selectV == 1
        );

        SetButtonScale(
            BGMButtonImage,
            BGMOriginalScale,
            selectV == 2
        );

        SetButtonScale(
            backButtonImage,
            backOriginalScale,
            selectV == 3
        );
    }

    private void SetButtonScale(
        Image image,
        Vector3 originalScale,
        bool selected)
    {
        if (image == null) return;

        float multiplier =
            selected ? selectedScale : 1f;

        image.rectTransform.localScale = Vector3.Lerp(
            image.rectTransform.localScale,
            originalScale * multiplier,
            Time.unscaledDeltaTime * scaleSpeed
        );
    }

    private void UpdateButtonSprites()
    {
        if (howToPlayButtonImage != null &&
            normalHowToPlaySprite != null)
        {
            howToPlayButtonImage.sprite =
                normalHowToPlaySprite;
        }

        if (backButtonImage != null &&
            normalBackSprite != null)
        {
            backButtonImage.sprite =
                normalBackSprite;
        }
    }

    private IEnumerator PressButtonRoutine()
    {
        isPressing = true;

        int pressedSelection = selectV;

        Image selectedImage = null;
        Sprite pressedSprite = null;
        Vector3 originalScale = Vector3.one;

        if (pressedSelection == 0)
        {
            selectedImage = howToPlayButtonImage;
            pressedSprite = pressedHowToPlaySprite;
            originalScale = howToPlayOriginalScale;
        }
        else if (pressedSelection == 3)
        {
            selectedImage = backButtonImage;
            pressedSprite = pressedBackSprite;
            originalScale = backOriginalScale;
        }

        if (selectedImage != null)
        {
            if (pressedSprite != null)
            {
                selectedImage.sprite = pressedSprite;
            }

            selectedImage.rectTransform.localScale =
                originalScale * pressedScale;
        }

        // 押された画像を少しだけ表示
        yield return new WaitForSecondsRealtime(pressDuration);

        // 次に開いたときのために元に戻す
        if (selectedImage != null)
        {
            selectedImage.rectTransform.localScale =
                originalScale;
        }

        UpdateButtonSprites();

        // 画像演出後に画面遷移
        if (pressedSelection == 0)
        {
            button.OnHowToPlayClicked();
        }
        else if (pressedSelection == 3)
        {
            button.OnBackTitleClicked();
        }

        isPressing = false;
    }

    // スライダー操作
    public void ChangeSliderValue(int select)
    {
        UIInputDirection direction = GetStick();

        if (direction == UIInputDirection.None)
        {
            repeatTimer = 0f;
        }
        else
        {
            repeatTimer -= Time.unscaledDeltaTime;

            float amount = 0f;

            if (direction != previousDirection || repeatTimer <= 0f)
            {
                switch (direction)
                {
                    case UIInputDirection.Left:
                        amount = -1f;
                        break;

                    case UIInputDirection.Right:
                        amount = 1f;
                        break;
                }

                // 長押しの待機時間を設定
                repeatTimer = direction != previousDirection
                    ? firstRepeatDelay
                    : repeatInterval;
            }

            if (direction == UIInputDirection.None)
            {
                repeatTimer = 0f;
                previousDirection = UIInputDirection.None;
            }

            if (amount == 0f) return;

            // スライダーの値を前後で比較して、変化があった場合にSEを再生
            if (select == 1)
            {
                float before = SESlider.GetValue();

                SESlider.SliderUpdate(amount);
                float after = SESlider.GetValue();

                AudioManager.Instance.SetSE(after);
                if (after != before) PlaySelectSE();
            }
            else if (select == 2)
            {
                float before = BGMSlider.GetValue();

                BGMSlider.SliderUpdate(amount);
                float after = BGMSlider.GetValue();
                AudioManager.Instance.SetBGM(after);

                if (after != before) PlaySelectSE();
            }
        }
    }

    // スライダーの同期
    private void SyncVolumeSliders()
    {
        if (AudioManager.Instance == null) return;

        BGMSlider.SetValue(AudioManager.Instance.GetBGM());
        SESlider.SetValue(AudioManager.Instance.GetSE());
    }
}
