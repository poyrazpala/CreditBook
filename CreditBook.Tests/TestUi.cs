using CreditBook.UI.ViewModels;

/// <summary>The app opens on the Today screen, so a test that works on an account chooses it first.</summary>
public static class TestUi
{
    public static void Select(MainWindowViewModel vm, int customerId)
    {
        vm.SelectedCustomer = vm.Customers.Single(c => c.Id == customerId);
        if (!SpinWait.SpinUntil(() => !vm.IsBusy, TimeSpan.FromSeconds(10))) throw new Exception("Load timeout");
    }
}
