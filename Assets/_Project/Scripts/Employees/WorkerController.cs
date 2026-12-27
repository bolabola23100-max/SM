using UnityEngine;
using UnityEngine.AI;

[DisallowMultipleComponent]
[RequireComponent(typeof(NavMeshAgent))]
public class WorkerController : MonoBehaviour
{
    [SerializeField] private Transform handPoint;
    private Animator animator;
    private int speedHash, moveSpeedHash, walkingHash;
    private bool hasSpeed, hasMoveSpeed, hasWalking;

    public Transform HandPoint
    {
        get
        {
            if (handPoint == null)
            {
                handPoint = transform.Find("HandPoint");
                if (handPoint == null)
                {
                    GameObject point = new GameObject("HandPoint");
                    handPoint = point.transform;
                    handPoint.SetParent(transform, false);
                    handPoint.localPosition = new Vector3(0f, 1.05f, 0.28f);
                }
            }
            return handPoint;
        }
    }

    public void Initialize()
    {
        animator = GetComponentInChildren<Animator>(true);
        if (animator == null) return;
        animator.applyRootMotion = false;
        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Float && p.name == "Speed")
            { speedHash = Animator.StringToHash(p.name); hasSpeed = true; }
            else if (p.type == AnimatorControllerParameterType.Float && p.name == "MoveSpeed")
            { moveSpeedHash = Animator.StringToHash(p.name); hasMoveSpeed = true; }
            else if (p.type == AnimatorControllerParameterType.Bool && (p.name == "IsWalking" || p.name == "Moving"))
            { walkingHash = Animator.StringToHash(p.name); hasWalking = true; }
        }
    }

    private void Awake() { Initialize(); }

    private void Update()
    {
        NavMeshAgent agent = GetComponent<NavMeshAgent>();
        bool moving = agent != null && agent.enabled && agent.isOnNavMesh && !agent.isStopped &&
                      agent.velocity.sqrMagnitude > 0.04f;
        SetMoving(moving);
        AudioManager.SetMovementLoop(gameObject, moving, false);
    }

    private void OnDisable()
    {
        AudioManager.StopMovementLoop(gameObject);
    }

    public void SetMoving(bool moving)
    {
        if (animator == null) Initialize();
        if (animator == null) return;
        NavMeshAgent agent = GetComponent<NavMeshAgent>();
        float speed = moving && agent != null ? agent.velocity.magnitude : 0f;
        if (hasSpeed) animator.SetFloat(speedHash, speed);
        if (hasMoveSpeed) animator.SetFloat(moveSpeedHash, speed);
        if (hasWalking) animator.SetBool(walkingHash, moving);
    }
}
