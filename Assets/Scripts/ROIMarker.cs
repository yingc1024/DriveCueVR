using UnityEngine;

public class ROIMarker : MonoBehaviour
{
    [HideInInspector] public Transform target;  // hazard vehicle
    [HideInInspector] public Transform driver; // camera
    public float heightOffset = 3f; // the floating height above the target

    void Update()
    {
        if (target == null)
        {
            Destroy(gameObject);
            return;
        }

        // follow the target position, floating above
        transform.position = target.position + Vector3.up * heightOffset;

        // always face the camera
        if (driver != null)
        {
            transform.LookAt(driver);
            transform.Rotate(0, 180f, 0);  // quad -z faces camera
        }
    }
}
