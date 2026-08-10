using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Renders a peripheral vignette overlay to reduce motion sickness during braking.
///
/// Reads VehicleController.currentVignetteIntensity each frame and adjusts
/// a radial gradient Image that darkens the edges of vision.
///
/// Attach to the same GameObject as VehicleController.
/// Auto-creates the overlay Canvas (World Space for VR, Screen Space for editor).
///
/// Reference: Fernandes & Feiner (2016) "Combating VR sickness through
/// subtle dynamic field-of-view modification" — dynamically restricting
/// peripheral vision during visually-induced motion significantly reduces
/// simulator sickness without impairing task performance.
/// </summary>
public class VignetteOverlay : MonoBehaviour
{
    private VehicleController vehicleController;
    private Image vignetteImage;
    private Material vignetteMaterial;

    void Start()
    {
        vehicleController = GetComponent<VehicleController>();
        if (vehicleController == null || !vehicleController.enableVignette)
        {
            enabled = false;
            return;
        }

        CreateVignetteUI();
    }

    void Update()
    {
        if (vehicleController == null || vignetteImage == null) return;

        float intensity = vehicleController.currentVignetteIntensity;
        if (intensity < 0.01f)
        {
            vignetteImage.enabled = false;
            return;
        }

        vignetteImage.enabled = true;
        Color c = vignetteImage.color;
        c.a = intensity;
        vignetteImage.color = c;
    }

    void CreateVignetteUI()
    {
        bool isVR = false;
#if !UNITY_EDITOR
        try { isVR = UnityEngine.XR.XRSettings.isDeviceActive; } catch { }
#endif
        GameObject centerEye = GameObject.Find("CenterEyeAnchor");

        GameObject canvasObj = new GameObject("VignetteCanvas");
        Canvas canvas = canvasObj.AddComponent<Canvas>();

        if (centerEye != null && isVR)
        {
            // VR: World Space under CenterEyeAnchor
            canvasObj.transform.SetParent(centerEye.transform, false);
            Camera cam = centerEye.GetComponent<Camera>();
            float dist = (cam != null) ? cam.nearClipPlane * 1.5f : 0.5f;
            dist = Mathf.Max(dist, 0.3f);   // Quest 3 near clip ~0.1m, stay well outside
            canvasObj.transform.localPosition = new Vector3(0, 0, dist);
            canvasObj.transform.localScale = new Vector3(0.001f, 0.001f, 0.001f);
            canvas.renderMode = RenderMode.WorldSpace;
            RectTransform canvasRect = canvasObj.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(3000, 3000);
        }
        else
        {
            // Editor: Screen Space Overlay
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        }

        canvas.sortingOrder = 900; // below FadeScreen (999) but above everything else
        canvasObj.AddComponent<CanvasScaler>();

        // Vignette image with radial gradient
        GameObject imgObj = new GameObject("VignetteImage");
        imgObj.transform.SetParent(canvasObj.transform, false);

        vignetteImage = imgObj.AddComponent<Image>();
        vignetteImage.sprite = CreateVignetteSprite();
        vignetteImage.color = new Color(0, 0, 0, 0);
        vignetteImage.raycastTarget = false;

        RectTransform rect = imgObj.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.sizeDelta = Vector2.zero;

        vignetteImage.enabled = false;
    }

    /// <summary>
    /// Creates a radial gradient texture: transparent center → black edges.
    /// </summary>
    Sprite CreateVignetteSprite()
    {
        int size = 256;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        float center = size / 2f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - center) / center;
                float dy = (y - center) / center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);

                // Smooth gradient: transparent inside 0.5, fully opaque outside 1.0
                float alpha = Mathf.SmoothStep(0f, 1f, (dist - 0.4f) / 0.6f);
                tex.SetPixel(x, y, new Color(0, 0, 0, alpha));
            }
        }

        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }
}
