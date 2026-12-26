using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

[DisallowMultipleComponent]
[RequireComponent(typeof(UnityEngine.AI.NavMeshAgent))]
public class WorkerCashierAI : MonoBehaviour
{
    [FormerlySerializedAs("secondsPerProduct"), SerializeField, Min(1f)] private float scanDuration = 1f;
    [SerializeField, Min(0.1f)] private float retryDelay = 0.5f;
    private WorkerController workerController;
    private CheckoutManager checkout;
    private bool working;
    private CheckoutStation assignedStation;

    public void Configure(WorkerController controller, CheckoutStation station) { workerController = controller; assignedStation = station; }

    public void BeginWork()
    {
        if (working) return;
        working = true;
        checkout = assignedStation != null ? assignedStation.Manager : null;
        if (assignedStation != null) assignedStation.MarkWorkerArrived(this);
        if (checkout == null)
            Debug.LogError("[WorkerCashierAI] CheckoutManager is missing.", this);
        else
            StartCoroutine(CashierLoop());
    }

    private IEnumerator CashierLoop()
    {
        while (working)
        {
            if (checkout == null && assignedStation != null) checkout = assignedStation.Manager;
            if (checkout == null || checkout.IsActive || IsStoreClosed())
            {
                yield return new WaitForSeconds(retryDelay);
                continue;
            }

            CustomerSystem customers = checkout.Customers;
            CustomerAgent customer;
            if (customers == null || !customers.TryGetFrontCustomerForEmployee(checkout, out customer) ||
                customer == null || !customer.IsWaitingAtScanner)
            {
                yield return new WaitForSeconds(retryDelay);
                continue;
            }

            IReadOnlyList<ProductItem> belt = customer.ConveyorProducts;
            List<ProductItem> products = new List<ProductItem>();
            for (int i = 0; i < belt.Count; i++)
                if (belt[i] != null) products.Add(belt[i]);

            if (products.Count == 0)
            {
                yield return new WaitForSeconds(retryDelay);
                continue;
            }

            for (int i = 0; i < products.Count; i++)
            {
                if (!working || customer == null || !customer.IsWaitingAtScanner || checkout.IsActive) break;

                // Spend the configured scan time on each item BEFORE registering its scan,
                // so products are visibly processed one at a time instead of instantly.
                yield return new WaitForSeconds(scanDuration);

                if (!working || customer == null || !customer.IsWaitingAtScanner || checkout.IsActive) break;
                ProductItem product = products[i];
                if (product != null) checkout.TryScanProductForEmployee(product);
            }

            if (working && customer != null && customer.IsWaitingAtScanner && !checkout.IsActive)
            {
                // Give the customer a short payment pause after the final item is scanned.
                yield return new WaitForSeconds(2f);
                if (working && customer != null && customer.IsWaitingAtScanner && !checkout.IsActive)
                    checkout.CompleteEmployeeSale();
            }

            yield return new WaitForSeconds(retryDelay);
        }
    }

    public void ReleaseAssignedStation()
    {
        if (assignedStation != null) assignedStation.ReleaseWorker(this);
        assignedStation = null; checkout = null; working = false;
    }

    private bool IsStoreClosed()
    {
        DayNightCycle cycle = FindFirstObjectByType<DayNightCycle>();
        return cycle != null && !cycle.IsOpen();
    }

    private void OnDisable()
    {
        working = false;
        ReleaseAssignedStation();
    }
}
