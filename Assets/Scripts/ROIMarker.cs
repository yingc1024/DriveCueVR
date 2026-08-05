using UnityEngine;

public class ROIMarker : MonoBehaviour
{
    [HideInInspector] public Transform target;       // hazard vehicle transform (null in Phase 1)
    [HideInInspector] public Transform driver;       // player camera / vehicle transform
    [HideInInspector] public Vector3 fixedPosition;  // Phase 1 hover position

    public float heightOffset = 3f;                  // height above target vehicle

    private bool hasHadTarget = false;               // tracks if target was ever assigned

    void Update()
    {
        if (target != null)
        {
            // ── Phase 2: Dynamic tracking ──
            hasHadTarget = true;
            transform.position = target.position + Vector3.up * heightOffset;
        }
        else if (hasHadTarget)
        {
            // Target was assigned but is now null → vehicle destroyed → self-destruct
            Destroy(gameObject);
            return;
        }
        else
        {
            // ── Phase 1: Fixed position ──
            transform.position = fixedPosition;
        }

        // Billboard: always face the driver
        if (driver != null)
        {
            transform.LookAt(driver);
            transform.Rotate(0, 180f, 0);   // flip because Quad's visible side is -Z
        }
    }
}
