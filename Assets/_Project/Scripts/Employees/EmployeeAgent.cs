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
    private Animator animator;
    private BoxCollider workArea;
    private Vector3 workCenter;
    private float fallbackWorkRadius = 12f;
    private int speedHash;
    private int moveSpeedHash;
    private int movingHash;
    private bool hasSpeed, hasMoveSpeed, hasMoving;

    public Transform HandPoint => handPoint != null ? handPoint : transform;
    public bool IsNavigationReady => agent != null && agent.enabled && agent.isOnNavMesh;
    public bool IsMovingToWorkPoint { get; private set; }

    private void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        animator = GetComponentInChildren<Animator>();
        if (animator != null)
        {
            animator.applyRootMotion = false;
            foreach (AnimatorControllerParameter parameter in animator.parameters)
            {
                if (parameter.name == "Speed" && parameter.type == AnimatorControllerParameterType.Float) { speedHash = Animator.StringToHash(parameter.name); hasSpeed = true; }
                else if (parameter.name == "MoveSpeed" && parameter.type == AnimatorControllerParameterType.Float) { moveSpeedHash = Animator.StringToHash(parameter.name); hasMoveSpeed = true; }
                else if ((parameter.name == "IsWalking" || parameter.name == "Moving") && parameter.type == AnimatorControllerParameterType.Bool) { movingHash = Animator.StringToHash(parameter.name); hasMoving = true; }
            }
        }
        if (handPoint == null)
        {
            Transform found = transform.Find("HandPoint");
            if (found != null) handPoint = found;
            else
            {
                GameObject point = new GameObject("HandPoint");
                handPoint = point.transform;
                handPoint.SetParent(transform, false);
                handPoint.localPosition = new Vector3(0f, 1.05f, 0.28f);
            }
        }
    }

    public void ConfigureWorkArea(BoxCollider area, Vector3 center, float fallbackRadius)
    {
        workArea = area;
        workCenter = center;
        fallbackWorkRadius = Mathf.Max(1f, fallbackRadius);
    }

    public bool IsPositionAllowed(Vector3 position)
    {
        if (workArea != null)
        {
            Vector3 closest = workArea.ClosestPoint(position);
            return (closest - position).sqrMagnitude <= 0.04f;
        }
        return (position - workCenter).sqrMagnitude <= fallbackWorkRadius * fallbackWorkRadius;
    }

    private void Update()
    {
        float speed = agent != null && agent.enabled && agent.isOnNavMesh && !agent.isStopped
            ? agent.velocity.magnitude : 0f;
        AudioManager.SetMovementLoop(gameObject, speed > 0.2f, false);

        if (animator == null || agent == null) return;
        if (hasSpeed) animator.SetFloat(speedHash, speed);
        if (hasMoveSpeed) animator.SetFloat(moveSpeedHash, speed);
        if (hasMoving) animator.SetBool(movingHash, speed > 0.08f);
    }

    private void OnDisable()
    {
        AudioManager.StopMovementLoop(gameObject);
    }

    public bool IsAt(Vector3 position)
    {
        if (agent == null || !agent.isOnNavMesh) return false;
        return !agent.pathPending && agent.remainingDistance <= Mathf.Max(arrivalDistance, agent.stoppingDistance);
    }

    public IEnumerator MoveTo(Vector3 position)
    {
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        if (agent == null || !agent.enabled || !agent.isOnNavMesh || !IsPositionAllowed(position))
        {
            StopMoving();
            yield break;
        }

        NavMeshHit hit;
        if (!NavMesh.SamplePosition(position, out hit, 1.5f, agent.areaMask) || !IsPositionAllowed(hit.position))
        {
            StopMoving();
            yield break;
        }

        NavMeshPath path = new NavMeshPath();
        if (!agent.CalculatePath(hit.position, path) || path.status != NavMeshPathStatus.PathComplete)
        {
            StopMoving();
            yield break;
        }

        // Reject routes that would leave the employee's assigned work area.
        Vector3[] corners = path.corners;
        for (int i = 0; i < corners.Length; i++)
        {
            if (!IsPositionAllowed(corners[i]))
            {
                StopMoving();
                yield break;
            }
        }

        agent.isStopped = false;
        if (!agent.SetPath(path))
        {
            StopMoving();
            yield break;
        }

        float timeout = 0f;
        while (agent != null && agent.enabled && agent.isOnNavMesh &&
               (agent.pathPending || agent.remainingDistance > Mathf.Max(arrivalDistance, agent.stoppingDistance)))
        {
            if (!agent.pathPending && agent.pathStatus != NavMeshPathStatus.PathComplete) break;
            timeout += Time.deltaTime;
            if (timeout >= 30f) break;
            yield return null;
        }
        StopMoving();
    }

    public IEnumerator MoveToWorkPoint(Vector3 position, Quaternion rotation)
    {
        IsMovingToWorkPoint = true;
        yield return MoveTo(position);
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.isStopped = true;
            transform.rotation = rotation;
        }
        IsMovingToWorkPoint = false;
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