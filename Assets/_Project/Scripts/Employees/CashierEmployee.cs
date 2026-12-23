using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(EmployeeAgent))]
public class CashierEmployee : MonoBehaviour
{
    [SerializeField, Min(0.1f)] private float secondsPerProduct = 0.65f;
    [SerializeField, Min(0.1f)] private float retryDelay = 0.5f;
    private EmployeeAgent employee;
    private CheckoutManager checkout;
    private bool processing;
    private static CashierEmployee activeCashier;

    private void Awake()
    {
        employee = GetComponent<EmployeeAgent>();
    }

    private void Start()
    {
        checkout = CheckoutManager.Instance;
        if (checkout == null)
            Debug.LogError("[CashierEmployee] CheckoutManager was not found.", this);
    }

    private void Update()
    {
        if (processing || checkout == null || checkout.IsActive || (activeCashier != null && activeCashier != this)) return;
        if (DayNightCycleIsClosed()) return;
        StartCoroutine(ProcessQueue());
    }

    private bool DayNightCycleIsClosed()
    {
        DayNightCycle cycle = FindFirstObjectByType<DayNightCycle>();
        return cycle != null && !cycle.IsOpen();
    }

    private IEnumerator ProcessQueue()
    {
        processing = true;
        activeCashier = this;
        CustomerAgent customer = null;
        CustomerSystem customers = CustomerSystem.Instance;
        if (customers == null || !customers.TryGetFrontCustomerForEmployee(out customer) || customer == null)
        {
            yield return new WaitForSeconds(retryDelay);
            ReleaseCashierLock();
            yield break;
        }

        if (!customer.IsWaitingAtScanner)
        {
            yield return new WaitForSeconds(retryDelay);
            ReleaseCashierLock();
            yield break;
        }

        IReadOnlyList<ProductItem> products = customer.ConveyorProducts;
        List<ProductItem> toScan = new List<ProductItem>();
        for (int i = 0; i < products.Count; i++)
            if (products[i] != null) toScan.Add(products[i]);

        if (toScan.Count == 0)
        {
            yield return new WaitForSeconds(retryDelay);
            ReleaseCashierLock();
            yield break;
        }

        for (int i = 0; i < toScan.Count; i++)
        {
            if (customer == null || !customer.IsWaitingAtScanner || checkout.IsActive) break;
            ProductItem product = toScan[i];
            if (product != null)
                checkout.TryScanProductForEmployee(product);
            yield return new WaitForSeconds(secondsPerProduct);
        }

        if (!checkout.IsActive && customer != null && customer.IsWaitingAtScanner)
            checkout.CompleteEmployeeSale();

        yield return new WaitForSeconds(retryDelay);
        ReleaseCashierLock();
    }

    private void ReleaseCashierLock()
    {
        processing = false;
        if (activeCashier == this) activeCashier = null;
    }

    private void OnDisable() { ReleaseCashierLock(); }
}
