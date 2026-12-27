using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Lightweight pooled street walker. It never enters the checkout or XP systems.</summary>
[DisallowMultipleComponent]
public class StreetPedestrian : MonoBehaviour
{
    private CustomerSystem owner;
    private NavMeshAgent agent;
    private Animator animator;
    private List<Transform> waypoints;
    private float moveSpeed = 1.25f;
    private float arrivalDistance = 0.6f;
    private float sampleRadius = 2f;
    private int targetIndex = -1;
    private bool enteringStore;

    public bool IsAvailable { get; private set; } = true;
    public bool IsEnteringStore => enteringStore;

    public void SetInStore()
    {
        IsAvailable = false;
        if (agent != null && agent.enabled && agent.isOnNavMesh)
            agent.ResetPath();
        AudioManager.StopMovementLoop(gameObject);
    }

    public void Initialize(CustomerSystem system, List<Transform> streetPoints, float speed, float arrival, float sample)
    {
        owner = system;
        waypoints = streetPoints;
        moveSpeed = Mathf.Max(0.1f, speed);
        arrivalDistance = Mathf.Max(0.1f, arrival);
        sampleRadius = Mathf.Max(0.1f, sample);
        IsAvailable = true;
        enteringStore = false;

        agent = GetComponent<NavMeshAgent>();
        if (agent == null) agent = gameObject.AddComponent<NavMeshAgent>();
        agent.speed = moveSpeed;
        agent.angularSpeed = 360f;
        agent.acceleration = 8f;
        agent.obstacleAvoidanceType = ObstacleAvoidanceType.LowQualityObstacleAvoidance;

        animator = GetComponentInChildren<Animator>(true);
        if (animator != null)
        {
            animator.applyRootMotion = false;
            animator.speed = 1f;
            SetAnimatorFloat("Speed", moveSpeed);
            SetAnimatorBool("HasBasket", false);
        }

        if (!agent.enabled) agent.enabled = true;
        if (!agent.isOnNavMesh)
        {
            if (NavMesh.SamplePosition(transform.position, out NavMeshHit current, sampleRadius, NavMesh.AllAreas))
                agent.Warp(current.position);
        }
        ChooseNextWaypoint();
    }

    private void Update()
    {
        if (agent == null || !agent.enabled || !agent.isOnNavMesh)
        {
            AudioManager.StopMovementLoop(gameObject);
            return;
        }

        if (enteringStore)
        {
            if (!agent.pathPending && (!agent.hasPath ||
                agent.remainingDistance <= Mathf.Max(arrivalDistance, agent.stoppingDistance + 0.1f)))
            {
                enteringStore = false;
                if (owner != null) owner.OnStreetPedestrianReachedEntrance(this);
            }
        }
        else if (IsAvailable && !agent.pathPending &&
            (!agent.hasPath || agent.remainingDistance <= Mathf.Max(arrivalDistance, agent.stoppingDistance + 0.1f)))
            ChooseNextWaypoint();

        Vector3 movementVelocity = agent.velocity;
        movementVelocity.y = 0f;
        AudioManager.SetMovementLoop(gameObject, movementVelocity.sqrMagnitude > 0.04f, false);

        if (animator != null)
        {
            SetAnimatorFloat("Speed", movementVelocity.magnitude);
            SetAnimatorBool("HasBasket", false);
        }
    }

    public bool BeginEnteringStore(List<Transform> entrances)
    {
        if (!IsAvailable || entrances == null || entrances.Count == 0 ||
            agent == null || !agent.enabled || !agent.isOnNavMesh)
            return false;

        Transform closest = null;
        float closestDistance = float.MaxValue;
        foreach (Transform entrance in entrances)
        {
            if (entrance == null) continue;
            float distance = (entrance.position - transform.position).sqrMagnitude;
            if (distance < closestDistance)
            {
                closestDistance = distance;
                closest = entrance;
            }
        }
        if (closest == null || !NavMesh.SamplePosition(closest.position, out NavMeshHit hit, sampleRadius, NavMesh.AllAreas))
            return false;

        IsAvailable = false;
        enteringStore = true;
        agent.SetDestination(hit.position);
        return true;
    }

    public void CancelEnteringStore()
    {
        enteringStore = false;
        IsAvailable = true;
        ChooseNextWaypoint();
    }

    private void ChooseNextWaypoint()
    {
        if (waypoints == null || waypoints.Count < 2 || agent == null || !agent.enabled || !agent.isOnNavMesh)
            return;

        List<int> candidates = new List<int>();
        for (int i = 0; i < waypoints.Count; i++)
            if (i != targetIndex && waypoints[i] != null) candidates.Add(i);
        if (candidates.Count == 0) return;

        int next = candidates[Random.Range(0, candidates.Count)];
        if (!NavMesh.SamplePosition(waypoints[next].position, out NavMeshHit hit, sampleRadius, NavMesh.AllAreas))
            return;

        targetIndex = next;
        agent.SetDestination(hit.position);
    }

    private void OnDisable()
    {
        AudioManager.StopMovementLoop(gameObject);
    }

    private void SetAnimatorFloat(string parameter, float value)
    {
        if (animator == null) return;
        foreach (AnimatorControllerParameter p in animator.parameters)
            if (p.name == parameter && p.type == AnimatorControllerParameterType.Float)
            {
                animator.SetFloat(parameter, value);
                return;
            }
    }

    private void SetAnimatorBool(string parameter, bool value)
    {
        if (animator == null) return;
        foreach (AnimatorControllerParameter p in animator.parameters)
            if (p.name == parameter && p.type == AnimatorControllerParameterType.Bool)
            {
                animator.SetBool(parameter, value);
                return;
            }
    }
}
