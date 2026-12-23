using System.Collections;
using UnityEngine;
using UnityEngine.AI;

[DisallowMultipleComponent]
[RequireComponent(typeof(NavMeshAgent))]
public class EmployeeAgent : MonoBehaviour
{
    [SerializeField] private Transform handPoint;
    [SerializeField, Min(0.1f)] private float arrivalDistance = 0.7f;
    private NavMeshAgent agent;
    public Transform HandPoint => handPoint != null ? handPoint : transform;
    public bool IsNavigationReady => agent != null && agent.enabled && agent.isOnNavMesh;

    private void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        if (handPoint == null)
        {
            Transform found = transform.Find("HandPoint");
            if (found != null) handPoint = found;
        }
    }

    public bool IsAt(Vector3 position)
    {
        if (agent == null || !agent.isOnNavMesh) return false;
        return !agent.pathPending && agent.remainingDistance <= Mathf.Max(arrivalDistance, agent.stoppingDistance);
    }

    public IEnumerator MoveTo(Vector3 position)
    {
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        if (agent == null || !agent.isOnNavMesh) yield break;
        agent.isStopped = false;
        agent.SetDestination(position);
        float timeout = 0f;
        while (agent != null && agent.enabled && agent.isOnNavMesh &&
               (agent.pathPending || agent.remainingDistance > Mathf.Max(arrivalDistance, agent.stoppingDistance)))
        {
            if (!agent.pathPending && agent.pathStatus == NavMeshPathStatus.PathInvalid) break;
            timeout += Time.deltaTime;
            if (timeout >= 30f) break;
            yield return null;
        }
        if (agent != null && agent.enabled && agent.isOnNavMesh) agent.isStopped = true;
    }

    public void SetCarrying(GameObject carried)
    {
        if (carried == null) return;
        carried.transform.SetParent(HandPoint, false);
        carried.transform.localPosition = Vector3.zero;
        carried.transform.localRotation = Quaternion.identity;
        Rigidbody[] bodies = carried.GetComponentsInChildren<Rigidbody>(true);
        foreach (Rigidbody body in bodies)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            body.useGravity = false;
        }
    }

    public void ReleaseCarried(GameObject carried)
    {
        if (carried != null) carried.transform.SetParent(null, true);
    }

    public void StopMoving()
    {
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.isStopped = true;
            agent.ResetPath();
        }
    }
}
