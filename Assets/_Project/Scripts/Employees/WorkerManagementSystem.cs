using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Standalone worker hiring and placement system. It does not use the legacy EmployeeSystem,
/// EmployeeAgent, CashierEmployee, or StockerEmployee components.
/// </summary>
[DisallowMultipleComponent]
public class WorkerManagementSystem : MonoBehaviour
{
    public enum WorkerRole { Cashier, Stocker, Other }

    [Serializable]
    public class WorkerJob
    {
        public string displayName = "Worker";
        public WorkerRole role;
        public GameObject characterPrefab;
        [Tooltip("Worker appears here after purchase. Place this outside the supermarket.")]
        public Transform spawnPoint;
        [Tooltip("Worker walks here after spawning, then stands facing this Transform's forward direction.")]
        public Transform standingPoint;
        [Min(0f)] public float purchasePrice = 100f;
        [Min(0f)] public float dailyWage = 20f;
        [Min(1)] public int maximumEmployees = 1;
        [Min(0.1f)] public float movementSpeed = 2f;
        [Min(0.1f)] public float stoppingDistance = 0.2f;
    }

    [Serializable]
    public class HiredWorker
    {
        public string workerName;
        public WorkerRole role;
        public float dailyWage;
        public GameObject instance;
    }

    public static WorkerManagementSystem Instance { get; private set; }

    [Header("Worker Types - Configure each type independently")]
    [SerializeField] private List<WorkerJob> availableWorkers = new List<WorkerJob>();

    [Header("Runtime - Read Only")]
    [SerializeField] private List<HiredWorker> hiredWorkers = new List<HiredWorker>();

    public IReadOnlyList<WorkerJob> AvailableWorkers => availableWorkers;
    public IReadOnlyList<HiredWorker> HiredWorkers => hiredWorkers;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogError("[WorkerManagementSystem] More than one manager exists in the scene.", this);
            enabled = false;
            return;
        }
        Instance = this;
    }

    public int GetHiredCount(WorkerJob job)
    {
        if (job == null) return 0;
        int count = 0;
        for (int i = hiredWorkers.Count - 1; i >= 0; i--)
        {
            HiredWorker worker = hiredWorkers[i];
            if (worker == null || worker.instance == null)
            {
                hiredWorkers.RemoveAt(i);
                continue;
            }
            if (worker.role == job.role && worker.workerName.StartsWith(job.displayName, StringComparison.Ordinal))
                count++;
        }
        return count;
    }

    public bool Hire(WorkerJob job, out string message)
    {
        message = string.Empty;
        if (job == null || job.characterPrefab == null || job.spawnPoint == null || job.standingPoint == null)
        {
            message = "Assign the worker prefab, Spawn Point, and Standing Point in the Inspector.";
            return false;
        }

        int count = GetHiredCount(job);
        if (count >= job.maximumEmployees)
        {
            message = "You have reached the maximum number of this worker.";
            return false;
        }

        NavMeshHit spawnHit;
        NavMeshHit standHit;
        if (!NavMesh.SamplePosition(job.spawnPoint.position, out spawnHit, 2f, NavMesh.AllAreas))
        {
            message = "Spawn Point is not on a baked NavMesh.";
            return false;
        }
        if (!NavMesh.SamplePosition(job.standingPoint.position, out standHit, 2f, NavMesh.AllAreas))
        {
            message = "Standing Point is not on a baked NavMesh.";
            return false;
        }

        NavMeshPath path = new NavMeshPath();
        if (!NavMesh.CalculatePath(spawnHit.position, standHit.position, NavMesh.AllAreas, path) ||
            path.status != NavMeshPathStatus.PathComplete)
        {
            message = "There is no complete NavMesh path between Spawn Point and Standing Point.";
            return false;
        }

        MoneyManager money = MoneyManager.Instance;
        if (money == null)
        {
            message = "MoneyManager was not found in the scene.";
            return false;
        }
        if (money.Balance + 0.0001f < job.purchasePrice)
        {
            message = "Not enough money to hire this worker.";
            return false;
        }

        CheckoutStation reservedStation = null;
        if (job.role == WorkerRole.Cashier)
        {
            CheckoutStation[] stations = FindObjectsByType<CheckoutStation>(FindObjectsSortMode.None);
            float nearest = float.MaxValue;
            foreach (CheckoutStation candidate in stations)
            {
                if (candidate == null || candidate.IsReservedByWorker || candidate.Manager == null) continue;
                float distance = (candidate.StandPoint.position - standHit.position).sqrMagnitude;
                if (distance < nearest) { nearest = distance; reservedStation = candidate; }
            }
            if (reservedStation == null) { message = "No free checkout register is available for this cashier."; return false; }
        }
        GameObject instance = Instantiate(job.characterPrefab, spawnHit.position, job.spawnPoint.rotation);
        instance.name = job.displayName + " " + (count + 1);

        // The new worker system owns movement completely. Prefabs may still contain
        // legacy employee controllers that search for cartons/customers or issue their
        // own NavMesh destinations. Disable them before the first Update can run.
        DisableLegacyEmployeeControllers(instance);

        NavMeshAgent agent = instance.GetComponent<NavMeshAgent>();
        if (agent == null) agent = instance.AddComponent<NavMeshAgent>();
        agent.speed = job.movementSpeed;
        agent.stoppingDistance = job.stoppingDistance;
        agent.updatePosition = true;
        agent.updateRotation = true;
        agent.autoRepath = false;
        agent.isStopped = false;
        agent.ResetPath();

        if (!agent.enabled || !agent.Warp(spawnHit.position))
        {
            Destroy(instance);
            message = "The worker could not be placed on the NavMesh. No money was charged.";
            return false;
        }

        if (!money.TrySpend(job.purchasePrice, "Hire " + job.displayName, "Employee Purchase"))
        {
            Destroy(instance);
            message = "Not enough money to complete the purchase.";
            return false;
        }

        Animator[] animators = instance.GetComponentsInChildren<Animator>(true);
        Animator animator = animators.Length > 0 ? animators[0] : null;
        foreach (Animator workerAnimator in animators)
            if (workerAnimator != null) workerAnimator.applyRootMotion = false;

        WorkerController workerController = instance.GetComponent<WorkerController>();
        if (workerController == null) workerController = instance.AddComponent<WorkerController>();
        workerController.Initialize();

        // Attach only the selected job behaviour. These are new worker scripts;
        // no legacy EmployeeAgent/StockerEmployee/CashierEmployee is used.
        if (job.role == WorkerRole.Cashier)
        {
            WorkerCashierAI cashier = instance.GetComponent<WorkerCashierAI>();
            if (cashier == null) cashier = instance.AddComponent<WorkerCashierAI>();
            if (!reservedStation.ReserveForWorker(cashier)) { Destroy(instance); message = "Checkout register already assigned."; return false; }
            cashier.Configure(workerController, reservedStation);
        }
        else if (job.role == WorkerRole.Stocker)
        {
            WorkerStockerAI stocker = instance.GetComponent<WorkerStockerAI>();
            if (stocker == null) stocker = instance.AddComponent<WorkerStockerAI>();
            stocker.Configure(workerController);
        }

        hiredWorkers.Add(new HiredWorker
        {
            workerName = job.displayName + " " + (count + 1),
            role = job.role,
            dailyWage = job.dailyWage,
            instance = instance
        });

        StartCoroutine(MoveWorkerToStandingPoint(agent, instance.transform, animator, standHit.position, job.standingPoint.rotation));
        AudioManager.PlayEmployeeAssigned();
        message = job.displayName + " hired. The worker is walking to the assigned standing point.";
        return true;
    }

    private static void DisableLegacyEmployeeControllers(GameObject worker)
    {
        if (worker == null) return;

        EmployeeAgent[] employeeAgents = worker.GetComponentsInChildren<EmployeeAgent>(true);
        foreach (EmployeeAgent controller in employeeAgents)
            if (controller != null) controller.enabled = false;

        StockerEmployee[] stockerControllers = worker.GetComponentsInChildren<StockerEmployee>(true);
        foreach (StockerEmployee controller in stockerControllers)
            if (controller != null) controller.enabled = false;

        CashierEmployee[] cashierControllers = worker.GetComponentsInChildren<CashierEmployee>(true);
        foreach (CashierEmployee controller in cashierControllers)
            if (controller != null) controller.enabled = false;
    }

    private IEnumerator MoveWorkerToStandingPoint(NavMeshAgent agent, Transform worker, Animator animator, Vector3 destination, Quaternion finalRotation)
    {
        if (agent == null || worker == null || !agent.enabled || !agent.isOnNavMesh)
            yield break;

        if (!agent.SetDestination(destination))
        {
            Debug.LogError("[WorkerManagementSystem] Could not set worker destination.", worker);
            yield break;
        }

        float timeout = 0f;
        while (agent != null && worker != null && agent.enabled && agent.isOnNavMesh)
        {
            if (!agent.pathPending && agent.pathStatus != NavMeshPathStatus.PathComplete)
            {
                Debug.LogError("[WorkerManagementSystem] Worker path became invalid.", worker);
                yield break;
            }

            if (!agent.pathPending && agent.remainingDistance <= agent.stoppingDistance + 0.05f)
                break;

            UpdateWorkerAnimation(animator, agent.velocity.magnitude);
            timeout += Time.deltaTime;
            if (timeout >= 60f)
            {
                Debug.LogError("[WorkerManagementSystem] Worker could not reach the Standing Point within 60 seconds.", worker);
                yield break;
            }
            yield return null;
        }

        if (agent == null || worker == null || !agent.enabled || !agent.isOnNavMesh)
            yield break;

        agent.isStopped = true;
        agent.ResetPath();
        UpdateWorkerAnimation(animator, 0f);
        worker.SetPositionAndRotation(destination, finalRotation);

        WorkerController controller = worker.GetComponent<WorkerController>();
        if (controller != null) controller.SetMoving(false);

        WorkerCashierAI cashierJob = worker.GetComponent<WorkerCashierAI>();
        if (cashierJob != null) cashierJob.BeginWork();

        WorkerStockerAI stockerJob = worker.GetComponent<WorkerStockerAI>();
        if (stockerJob != null) stockerJob.BeginWork();
    }

    private static void UpdateWorkerAnimation(Animator animator, float speed)
    {
        if (animator == null) return;
        foreach (AnimatorControllerParameter parameter in animator.parameters)
        {
            if (parameter.type == AnimatorControllerParameterType.Float &&
                (parameter.name == "Speed" || parameter.name == "MoveSpeed"))
                animator.SetFloat(parameter.name, speed);
            else if (parameter.type == AnimatorControllerParameterType.Bool &&
                (parameter.name == "IsWalking" || parameter.name == "Moving"))
                animator.SetBool(parameter.name, speed > 0.08f);
        }
    }

    public bool Fire(GameObject workerObject, out string message)
    {
        HiredWorker worker = hiredWorkers.Find(x => x != null && x.instance == workerObject);
        if (worker == null)
        {
            message = "Worker was not found in the hired list.";
            return false;
        }

        hiredWorkers.Remove(worker);
        if (workerObject != null)
        {
            WorkerCashierAI cashier = workerObject.GetComponent<WorkerCashierAI>();
            if (cashier != null) cashier.ReleaseAssignedStation();
            Destroy(workerObject);
        }
        AudioManager.PlayEmployeeFired();
        message = worker.workerName + " has been dismissed.";
        return true;
    }

    public float GetDailyWageTotal()
    {
        float total = 0f;
        for (int i = hiredWorkers.Count - 1; i >= 0; i--)
        {
            HiredWorker worker = hiredWorkers[i];
            if (worker == null || worker.instance == null)
            {
                hiredWorkers.RemoveAt(i);
                continue;
            }
            total += worker.dailyWage;
        }
        return total;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (availableWorkers == null) return;
        foreach (WorkerJob job in availableWorkers)
        {
            if (job == null) continue;
            if (job.spawnPoint != null)
            {
                Gizmos.color = new Color(0.1f, 0.8f, 1f, 1f);
                Gizmos.DrawWireSphere(job.spawnPoint.position, 0.25f);
                Gizmos.DrawLine(job.spawnPoint.position, job.spawnPoint.position + job.spawnPoint.forward * 0.8f);
            }
            if (job.standingPoint != null)
            {
                Gizmos.color = new Color(0.2f, 1f, 0.25f, 1f);
                Gizmos.DrawWireSphere(job.standingPoint.position, 0.3f);
                Gizmos.DrawLine(job.standingPoint.position, job.standingPoint.position + job.standingPoint.forward * 0.8f);
            }
        }
    }
#endif
}
