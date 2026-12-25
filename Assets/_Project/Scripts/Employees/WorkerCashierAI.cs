using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

[DisallowMultipleComponent]
[RequireComponent(typeof(UnityEngine.AI.NavMeshAgent))]
public class WorkerCashierAI : MonoBehaviour
{
    [FormerlySerializedAs("secondsPerProduct"), SerializeField, Min(0.1f)] private float scanDuration = 0.65f;
    [SerializeField, Min(0.1f)] private float retryDelay = 0.5f;
    private WorkerController workerController;
    private CheckoutManager checkout;
    private bool working;
    private static WorkerCashierAI activeCashier;

    public void Configure(WorkerController controller) { workerController = controller; }

    public void BeginWork()
    {
        if (working) return;
        working = true;
        checkout = CheckoutManager.Instance;
        if (checkout == null)
            Debug.LogError("[WorkerCashierAI] CheckoutManager is missing.", this);
        else
            StartCoroutine(CashierLoop());
    }

    private IEnumerator CashierLoop()
    {
        while (working)
        {
            if (checkout == null) checkout = CheckoutManager.Instance;
            if (checkout == null || checkout.IsActive || (activeCashier != null && activeCashier != this) || IsStoreClosed())
            {
                yield return new WaitForSeconds(retryDelay);
                continue;
            }

            CustomerSystem customers = CustomerSystem.Instance;
            CustomerAgent customer;
            if (customers == null || !customers.TryGetFrontCustomerForEmployee(out customer) ||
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

            activeCashier = this;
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
                checkout.CompleteEmployeeSale();

            if (activeCashier == this) activeCashier = null;
            yield return new WaitForSeconds(retryDelay);
        }
    }

    private bool IsStoreClosed()
    {
        DayNightCycle cycle = FindFirstObjectByType<DayNightCycle>();
        return cycle != null && !cycle.IsOpen();
    }

    private void OnDisable()
    {
        working = false;
        if (activeCashier == this) activeCashier = null;
    }
}
