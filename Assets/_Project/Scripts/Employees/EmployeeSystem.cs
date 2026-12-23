using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

public enum EmployeeRole
{
    Cashier,
    Stocker
}

[DisallowMultipleComponent]
public class EmployeeSystem : MonoBehaviour
{
    public static EmployeeSystem Instance { get; private set; }

    [Serializable]
    public class EmployeeSetup
    {
        public EmployeeRole role;
        public GameObject characterPrefab;
        public Transform workPoint;
        [Tooltip("Optional BoxCollider defining the exact area this employee may work inside. For a stocker, include the carton, shelf and warehouse locations they should serve.")]
        public BoxCollider workArea;
        [Min(0f)] public float dailyWage = 20f;
        [Min(1)] public int maximumEmployees = 3;
        [Min(0.1f)] public float movementSpeed = 3.5f;
        [Min(1f)] public float fallbackWorkRadius = 12f;
    }

    [Serializable]
    public class HiredEmployee
    {
        public string employeeName;
        public EmployeeRole role;
        public float dailyWage;
        public GameObject instance;
    }

    [Header("Available Jobs")]
    [SerializeField] private List<EmployeeSetup> availableJobs = new List<EmployeeSetup>();
    [Header("Hired Employees (runtime)")]
    [SerializeField] private List<HiredEmployee> hiredEmployees = new List<HiredEmployee>();

    public IReadOnlyList<HiredEmployee> HiredEmployees => hiredEmployees;
    public IReadOnlyList<EmployeeSetup> AvailableJobs => availableJobs;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    public bool Hire(EmployeeRole role, out string message)
    {
        EmployeeSetup setup = availableJobs.Find(x => x != null && x.role == role);
        if (setup == null || setup.characterPrefab == null || setup.workPoint == null)
        {
            message = "Assign a character prefab and work point for " + role + " in EmployeeSystem.";
            return false;
        }

        int count = hiredEmployees.FindAll(x => x != null && x.role == role && x.instance != null).Count;
        int employeeLimit = role == EmployeeRole.Cashier ? Mathf.Min(1, setup.maximumEmployees) : setup.maximumEmployees;
        if (count >= employeeLimit)
        {
            message = "Maximum employees reached for " + role + ".";
            return false;
        }

        if (setup.workArea != null && !setup.workArea.bounds.Contains(setup.workPoint.position))
        {
            message = "The " + role + " Work Point must be inside its Work Area.";
            return false;
        }

        NavMeshHit hit;
        if (!NavMesh.SamplePosition(setup.workPoint.position, out hit, 2f, NavMesh.AllAreas) ||
            (setup.workArea != null && (setup.workArea.ClosestPoint(hit.position) - hit.position).sqrMagnitude > 0.04f))
        {
            message = "Work point is not on the NavMesh inside the assigned work area.";
            return false;
        }
        Vector3 spawnPosition = hit.position;

        GameObject instance = Instantiate(setup.characterPrefab, spawnPosition, setup.workPoint.rotation);
        instance.name = role + " Employee " + (count + 1);

        NavMeshAgent agent = instance.GetComponent<NavMeshAgent>();
        if (agent == null) agent = instance.AddComponent<NavMeshAgent>();
        agent.speed = setup.movementSpeed;
        if (!agent.enabled || !agent.Warp(spawnPosition))
        {
            Destroy(instance);
            message = "Employee could not be placed on the NavMesh.";
            return false;
        }

        EmployeeAgent employeeAgent = instance.GetComponent<EmployeeAgent>();
        if (employeeAgent == null) employeeAgent = instance.AddComponent<EmployeeAgent>();
        employeeAgent.ConfigureWorkArea(setup.workArea, setup.workPoint.position, setup.fallbackWorkRadius);
        agent.isStopped = true;

        if (role == EmployeeRole.Cashier)
        {
            if (instance.GetComponent<CashierEmployee>() == null) instance.AddComponent<CashierEmployee>();
        }
        else if (instance.GetComponent<StockerEmployee>() == null)
            instance.AddComponent<StockerEmployee>();

        hiredEmployees.Add(new HiredEmployee
        {
            employeeName = instance.name,
            role = role,
            dailyWage = setup.dailyWage,
            instance = instance
        });

        message = instance.name + " hired successfully.";
        return true;
    }

    public bool Fire(GameObject employeeObject, out string message)
    {
        HiredEmployee employee = hiredEmployees.Find(x => x != null && x.instance == employeeObject);
        if (employee == null)
        {
            message = "Employee not found.";
            return false;
        }

        hiredEmployees.Remove(employee);
        if (employeeObject != null) Destroy(employeeObject);
        message = "Employee fired.";
        return true;
    }

    public float GetDailyWageTotal()
    {
        float total = 0f;
        foreach (HiredEmployee employee in hiredEmployees)
            if (employee != null && employee.instance != null) total += employee.dailyWage;
        return total;
    }

    public void FireAll()
    {
        for (int i = hiredEmployees.Count - 1; i >= 0; i--)
            if (hiredEmployees[i] != null && hiredEmployees[i].instance != null)
                Destroy(hiredEmployees[i].instance);
        hiredEmployees.Clear();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }
}