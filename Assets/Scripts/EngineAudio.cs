using UnityEngine;

public class EngineAudio : MonoBehaviour
{
    [Header("Audio Clips")]
    public AudioClip startupClip;
    public AudioClip idleClip;
    public AudioClip lowOnClip;
    public AudioClip lowOffClip;
    public AudioClip medOnClip;
    public AudioClip medOffClip;

    [Header("Speed Thresholds")]
    public float idleMaxSpeed = 1f;       // below this = idle
    public float lowMaxSpeed = 4.5f;      // below this = low, above = med

    [Header("Volume")]
    public float masterVolume = 0.5f;

    // Audio sources - created at runtime
    private AudioSource startupSource;
    private AudioSource idleSource;
    private AudioSource lowOnSource;
    private AudioSource lowOffSource;
    private AudioSource medOnSource;
    private AudioSource medOffSource;

    private VehicleController vc;
    private bool startupPlayed = false;

    void Start()
    {
        vc = GetComponent<VehicleController>();

        startupSource = CreateSource(startupClip, false);
        idleSource = CreateSource(idleClip, true);
        lowOnSource = CreateSource(lowOnClip, true);
        lowOffSource = CreateSource(lowOffClip, true);
        medOnSource = CreateSource(medOnClip, true);
        medOffSource = CreateSource(medOffClip, true);

        // Start with idle
        idleSource.volume = masterVolume;
        idleSource.Play();
    }

    void Update()
    {
        if (vc == null) return;

        float speed = vc.currentSpeed;
        bool throttle = UnityEngine.InputSystem.Keyboard.current != null &&
            (UnityEngine.InputSystem.Keyboard.current.wKey.isPressed ||
             UnityEngine.InputSystem.Keyboard.current.upArrowKey.isPressed);

        // Play startup once when first moving
        if (!startupPlayed && speed > 0.5f && startupClip != null)
        {
            startupSource.Play();
            startupPlayed = true;
        }

        // Calculate blend weights
        float idleWeight = 0f;
        float lowOnWeight = 0f;
        float lowOffWeight = 0f;
        float medOnWeight = 0f;
        float medOffWeight = 0f;

        if (speed < idleMaxSpeed)
        {
            // Idle zone
            float t = speed / idleMaxSpeed;
            idleWeight = 1f - t;

            if (throttle)
                lowOnWeight = t;
            else
                lowOffWeight = t;
        }
        else if (speed < lowMaxSpeed)
        {
            // Low zone
            float t = (speed - idleMaxSpeed) / (lowMaxSpeed - idleMaxSpeed);

            if (throttle)
            {
                lowOnWeight = 1f - t;
                medOnWeight = t;
            }
            else
            {
                lowOffWeight = 1f - t;
                medOffWeight = t;
            }
        }
        else
        {
            // Med zone (at or near max speed)
            if (throttle)
                medOnWeight = 1f;
            else
                medOffWeight = 1f;
        }

        // Apply volumes
        idleSource.volume = idleWeight * masterVolume;
        lowOnSource.volume = lowOnWeight * masterVolume;
        lowOffSource.volume = lowOffWeight * masterVolume;
        medOnSource.volume = medOnWeight * masterVolume;
        medOffSource.volume = medOffWeight * masterVolume;

        // Ensure playing
        EnsurePlaying(idleSource, idleWeight);
        EnsurePlaying(lowOnSource, lowOnWeight);
        EnsurePlaying(lowOffSource, lowOffWeight);
        EnsurePlaying(medOnSource, medOnWeight);
        EnsurePlaying(medOffSource, medOffWeight);
    }

    AudioSource CreateSource(AudioClip clip, bool loop)
    {
        AudioSource src = gameObject.AddComponent<AudioSource>();
        src.clip = clip;
        src.loop = loop;
        src.playOnAwake = false;
        src.volume = 0f;
        src.spatialBlend = 0f;  // 2D sound, no spatial falloff
        return src;
    }

    void EnsurePlaying(AudioSource src, float weight)
    {
        if (weight > 0.01f && !src.isPlaying)
            src.Play();
        else if (weight <= 0.01f && src.isPlaying)
            src.Pause();
    }
}