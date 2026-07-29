using UnityEngine;

public class HazardMover : MonoBehaviour
{
    [HideInInspector] public Vector3 targetPosition;
    [HideInInspector] public float speed = 6f;          // m/s, set dynamically at spawn

    private bool passed = false;

    void Update()
    {
        if (passed) return;

        Vector3 direction = (targetPosition - transform.position).normalized;
        float step = speed * Time.deltaTime;

        // Face movement direction
        if (direction.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.LookRotation(direction);

        if (Vector3.Distance(transform.position, targetPosition) <= step)
        {
            transform.position = targetPosition;
            passed = true;

            // Notify DataLogger that this trial's NPC has finished
            NotifyTrialEnd();

            Destroy(gameObject, 3f);
        }
        else
        {
            transform.position += direction * step;
        }
    }

    void NotifyTrialEnd()
    {
        DataLogger logger = FindAnyObjectByType<DataLogger>();
        if (logger != null)
            logger.OnTrialEnd(gameObject.name);
    }
}
