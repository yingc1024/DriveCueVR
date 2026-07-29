using UnityEngine;
using UnityEngine.UI;
using System.Collections;

public class FadeScreen : MonoBehaviour
{
    [Header("UI")]
    public Image fadeImage;                    // full-screen black Image, alpha starts at 0

    [Header("Timing")]
    public float holdTime = 1.5f;              // seconds to stay black
    public float fadeInTime = 1.0f;            // seconds to fade back in

    [Header("Post-Collision Repositioning")]
    public float repositionOffsetZ = 30f;      // move player this far past the junction

    private bool isFading = false;

    public void TriggerFade(Transform player, GameObject npcRoot, VehicleController vehicleController)
    {
        if (isFading) return;
        StartCoroutine(FadeSequence(player, npcRoot, vehicleController));
    }

    IEnumerator FadeSequence(Transform player, GameObject npcRoot, VehicleController vehicleController)
    {
        isFading = true;

        // ── Phase 1: INSTANT black ──
        // No gradual fade — snap alpha to 1 in a single frame.
        // The collision trigger fires when colliders touch; at that instant
        // the visual models have at most 1 frame of overlap, which at 90fps
        // (11ms) is below human perceptual threshold.
        SetAlpha(1f);

        // Stop the player vehicle
        if (vehicleController != null)
            vehicleController.ForceStop();

        // Wait one frame to ensure the black screen renders before cleanup
        yield return null;

        // ── Phase 2: Black screen — clean up ──
        if (npcRoot != null)
            Destroy(npcRoot);

        if (player != null)
            player.position += Vector3.forward * repositionOffsetZ;

        yield return new WaitForSeconds(holdTime);

        // ── Phase 3: Gradual fade back in ──
        float timer = 0f;
        while (timer < fadeInTime)
        {
            timer += Time.deltaTime;
            float alpha = 1f - Mathf.Clamp01(timer / fadeInTime);
            SetAlpha(alpha);
            yield return null;
        }
        SetAlpha(0f);

        isFading = false;
    }

    void SetAlpha(float alpha)
    {
        if (fadeImage != null)
        {
            Color c = fadeImage.color;
            c.a = alpha;
            fadeImage.color = c;
        }
    }

    public bool IsFading()
    {
        return isFading;
    }
}
