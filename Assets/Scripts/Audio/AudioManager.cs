using UnityEngine;
using UnityEngine.Audio;

public class AudioManager : MonoBehaviour
{

    [SerializeField] private AudioMixer audioMixer;

    private const float DECIBEL_FACTOR = 20f;

    public static AudioManager Instance { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    // ÉZÉbÉg
    public void SetBGM(float volume)
    {
        volume = Mathf.Clamp(volume, 0.0001f, 1f);
        audioMixer.SetFloat("BGMVolume", Mathf.Log10(volume) * DECIBEL_FACTOR);
    }

    public void SetSE(float volume)
    {
        volume = Mathf.Clamp(volume, 0.0001f, 1f);
        audioMixer.SetFloat("SEVolume", Mathf.Log10(volume) * DECIBEL_FACTOR);
    }

    // åªç›ÇÃâπó ÇÃéÊìæ
    public float GetBGM()
    {
        audioMixer.GetFloat("BGMVolume", out float db);
        return Mathf.Pow(10f, db / DECIBEL_FACTOR);
    }

    public float GetSE()
    {
        audioMixer.GetFloat("SEVolume", out float db);
        return Mathf.Pow(10f, db / DECIBEL_FACTOR);
    }
}
