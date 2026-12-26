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

    public bool IsAvailable { get; private set; } = true;

    public void SetInStore()
    {
        IsAvailable = false;
        if (agent != null && agent.enabled && agent.isOnNavMesh)
            agent.ResetPath();
    }

    public void Initialize(CustomerSystem system, List<Transform> streetPoints, float speed, float arrival, float sample)
    {
        owner = system;
        waypoints = streetPoints;
        moveSpeed = Mathf.Max(0.1f, speed);
        arrivalDistance = Mathf.Max(0.1f, arrival);
        sampleRadius = Mathf.Max(0.1f, sample);
        IsAvailable = true;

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
        if (!IsAvailable || agent == null || !agent.enabled || !agent.isOnNavMesh) return;

        if (!agent.pathPending && (!agent.hasPath || agent.remainingDistance <= Mathf.Max(arrivalDistance, agent.stoppingDistance + 0.1f)))
            ChooseNextWaypoint();

        if (animator != null)
        {
            Vector3 velocity = agent.velocity;
            velocity.y = 0f;
            SetAnimatorFloat("Speed", velocity.magnitude);
            SetAnimatorBool("HasBasket", false);
        }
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
