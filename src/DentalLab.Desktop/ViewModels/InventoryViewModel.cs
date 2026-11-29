using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalLab.Application.Abstractions;
using DentalLab.Application.Inventory;
using DentalLab.Desktop.Helpers;
using DentalLab.Desktop.Services;
using DentalLab.Shared;
using FluentValidation;
using Microsoft.Extensions.Logging;

namespace DentalLab.Desktop.ViewModels;

public enum StockEntryMode { Receive, Issue, Adjust }

public sealed partial class InventoryViewModel : ObservableObject
{
    private readonly IInventoryService _inventory;
    private readonly ISupplierService _suppliers;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;
    private readonly ILogger _log;
    private CancellationTokenSource? _debounce;

    public LocalizationService Loc => LocalizationService.Instance;
    public ObservableCollection<InventoryItemRow> Items { get; } = [];

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _lowStockOnly;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private InventoryItemRow? _selectedItem;
    [ObservableProperty] private string _itemsCountText = "0";
    [ObservableProperty] private string _lowStockText = "0";
    [ObservableProperty] private string _stockValueText = "0.00";

    public bool IsEmpty => !IsLoading && Items.Count == 0;
    public string EmptyMessage => Loc[LowStockOnly || !string.IsNullOrWhiteSpace(SearchText) ? "Inventory_NoResults" : "Inventory_Empty"];

    public InventoryViewModel(IInventoryService inventory, ISupplierService suppliers, IDialogService dialogs,
        ToastService toasts, ILoggerFactory loggers)
    {
        _inventory = inventory; _suppliers = suppliers; _dialogs = dialogs; _toasts = toasts;
        _log = loggers.CreateLogger<InventoryViewModel>();
        Loc.PropertyChanged += (_, _) => OnPropertyChanged(nameof(EmptyMessage));
    }

    public async Task InitializeAsync() => await LoadAsync();

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));
    partial void OnLowStockOnlyChanged(bool value) => _ = LoadAsync();

    partial void OnSearchTextChanged(string value)
    {
        _debounce?.Cancel();
        _debounce = new CancellationTokenSource();
        _ = DebouncedAsync(_debounce.Token);
    }

    private async Task DebouncedAsync(CancellationToken ct)
    {
        try { await Task.Delay(250, ct); await LoadAsync(); }
        catch (OperationCanceledException) { }
    }

    private async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var items = await _inventory.SearchAsync(SearchText, LowStockOnly);
            Items.Clear();
            foreach (var i in items) Items.Add(i);

            var summary = await _inventory.GetSummaryAsync();
            ItemsCountText = summary.ItemCount.ToString(CultureInfo.CurrentCulture);
            LowStockText = summary.LowStockCount.ToString(CultureInfo.CurrentCulture);
            StockValueText = summary.TotalValue.ToString("N2", CultureInfo.CurrentCulture);
        }
        catch (Exception ex) { _log.LogError(ex, "Loading inventory failed"); }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(EmptyMessage));
        }
    }

    private async Task<IReadOnlyList<OptionItem>> SupplierOptionsAsync()
    {
        var options = new List<OptionItem> { new(0, Loc["Filter_All"]) };
        try
        {
            foreach (var s in await _suppliers.LookupAsync(activeOnly: true)) options.Add(new OptionItem(s.Id, s.Name));
        }
        catch (Exception ex) { _log.LogError(ex, "Loading suppliers failed"); }
        return options;
    }

    [RelayCommand]
    private async Task AddItemAsync()
    {
        var editor = new InventoryItemEditorViewModel(_inventory, await SupplierOptionsAsync(), _log);
        if (_dialogs.ShowDialog(editor) == true) { await LoadAsync(); _toasts.Success(Loc["Toast_InventorySaved"]); }
    }

    [RelayCommand]
    private async Task EditItemAsync(InventoryItemRow? row)
    {
        if (row is null) return;
        var editor = new InventoryItemEditorViewModel(_inventory, await SupplierOptionsAsync(), _log, row);
        if (_dialogs.ShowDialog(editor) == true) { await LoadAsync(); _toasts.Success(Loc["Toast_InventorySaved"]); }
    }

    [RelayCommand]
    private async Task ReceiveAsync(InventoryItemRow? row)
    {
        if (row is null) return;
        var dialog = new StockEntryViewModel(_inventory, row, StockEntryMode.Receive, _log);
        if (_dialogs.ShowDialog(dialog) == true) { await LoadAsync(); _toasts.Success(Loc["Toast_StockReceived"]); }
    }

    [RelayCommand]
    private async Task IssueAsync(InventoryItemRow? row)
    {
        if (row is null) return;
        var dialog = new StockEntryViewModel(_inventory, row, StockEntryMode.Issue, _log);
        if (_dialogs.ShowDialog(dialog) == true) { await LoadAsync(); _toasts.Success(Loc["Toast_StockIssued"]); }
    }

    [RelayCommand]
    private async Task AdjustAsync(InventoryItemRow? row)
    {
        if (row is null) return;
        var dialog = new StockEntryViewModel(_inventory, row, StockEntryMode.Adjust, _log);
        if (_dialogs.ShowDialog(dialog) == true) { await LoadAsync(); _toasts.Success(Loc["Toast_StockAdjusted"]); }
    }

    [RelayCommand]
    private async Task DeleteItemAsync(InventoryItemRow? row)
    {
        if (row is null) return;
        if (!_dialogs.Confirm(Loc["Inventory_DeleteTitle"],
                string.Format(Loc["Inventory_DeleteHint"], row.Display(Loc.Language == AppLanguage.Arabic)),
                Loc["Common_Delete"], danger: true)) return;
        try
        {
            await _inventory.DeleteItemAsync(row.Id);
            await LoadAsync();
            _toasts.Success(Loc["Toast_InventoryDeleted"]);
        }
        catch (ValidationException ex)
        {
            _dialogs.Confirm(Loc["Inventory_DeleteTitle"], DialogViewModelBase.ErrorsToText(ex), Loc["Common_Close"]);
        }
        catch (Exception ex) { _log.LogError(ex, "Deleting inventory item failed"); _toasts.Error(Loc["Error_Generic"]); }
    }

    [RelayCommand]
    private async Task HistoryAsync(InventoryItemRow? row)
    {
        if (row is null) return;
        var vm = new StockHistoryViewModel(_inventory, row, _log);
        await vm.LoadAsync();
        _dialogs.ShowDialog(vm);
    }
}

public sealed partial class InventoryItemEditorViewModel : DialogViewModelBase
{
    private readonly IInventoryService _inventory;
    private readonly ILogger _log;
    private readonly int? _id;

    public bool IsEditMode => _id.HasValue;
    public override string Title => Loc[IsEditMode ? "Inventory_EditTitle" : "Inventory_NewTitle"];
    public ObservableCollection<OptionItem> Suppliers { get; } = [];

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _nameAr = string.Empty;
    [ObservableProperty] private string _unit = string.Empty;
    [ObservableProperty] private string _reorderLevelText = "0";
    [ObservableProperty] private int _selectedSupplierId;
    [ObservableProperty] private bool _isActive = true;
    [ObservableProperty] private string _errorText = string.Empty;

    public InventoryItemEditorViewModel(IInventoryService inventory, IReadOnlyList<OptionItem> suppliers, ILogger log,
        InventoryItemRow? existing = null)
    {
        _inventory = inventory; _log = log;
        foreach (var s in suppliers) Suppliers.Add(s);

        if (existing is null) return;
        _id = existing.Id;
        Name = existing.Name;
        NameAr = existing.NameAr ?? "";
        Unit = existing.Unit ?? "";
        ReorderLevelText = existing.ReorderLevel.ToString("0.##", CultureInfo.InvariantCulture);
        SelectedSupplierId = existing.SupplierId ?? 0;
        IsActive = existing.IsActive;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        ErrorText = string.Empty;
        if (!NumberParser.TryParseMoney(ReorderLevelText, out var reorder) || reorder < 0)
        {
            ErrorText = Loc["Val_ReorderRange"];
            return;
        }

        var input = new InventoryItemInput(Name, NameAr, Unit, reorder, SelectedSupplierId > 0 ? SelectedSupplierId : null, IsActive);
        try
        {
            if (_id is int id) await _inventory.UpdateItemAsync(id, input); else await _inventory.CreateItemAsync(input);
            RequestClose(true);
        }
        catch (ValidationException ex) { ErrorText = ErrorsToText(ex); }
        catch (Exception ex) { _log.LogError(ex, "Saving inventory item failed"); ErrorText = Loc["Error_Generic"]; }
    }

    [RelayCommand] private void Cancel() => RequestClose(false);
}

public sealed partial class StockEntryViewModel : DialogViewModelBase
{
    private readonly IInventoryService _inventory;
    private readonly InventoryItemRow _item;
    private readonly StockEntryMode _mode;
    private readonly ILogger _log;

    public bool IsReceive => _mode == StockEntryMode.Receive;
    public bool IsAdjust => _mode == StockEntryMode.Adjust;
    public bool ShowsQuantity => !IsAdjust;
    public string ItemName => _item.Display(Loc.Language == AppLanguage.Arabic);
    public string UnitLabel => string.IsNullOrWhiteSpace(_item.Unit) ? "" : _item.Unit!;
    public string OnHandText => _item.QuantityOnHand.ToString("0.##", CultureInfo.CurrentCulture);
    public string QuantityLabel => Loc[IsAdjust ? "Stock_CountedQuantity" : "Stock_Quantity"];
    public override string Title => Loc[_mode switch
    {
        StockEntryMode.Receive => "Stock_ReceiveTitle",
        StockEntryMode.Issue => "Stock_IssueTitle",
        _ => "Stock_AdjustTitle"
    }];

    [ObservableProperty] private string _quantityText = string.Empty;
    [ObservableProperty] private string _unitCostText = "0";
    [ObservableProperty] private DateTime? _date = DateTime.Today;
    [ObservableProperty] private string _note = string.Empty;
    [ObservableProperty] private string _errorText = string.Empty;

    public StockEntryViewModel(IInventoryService inventory, InventoryItemRow item, StockEntryMode mode, ILogger log)
    {
        _inventory = inventory; _item = item; _mode = mode; _log = log;
        if (mode == StockEntryMode.Adjust) QuantityText = item.QuantityOnHand.ToString("0.##", CultureInfo.InvariantCulture);
        if (mode == StockEntryMode.Receive) UnitCostText = item.AverageCost.ToString("0.##", CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        ErrorText = string.Empty;
        if (!NumberParser.TryParseMoney(QuantityText, out var quantity))
        {
            ErrorText = Loc["Val_NumberInvalid"];
            return;
        }

        try
        {
            if (IsAdjust)
            {
                await _inventory.AdjustAsync(_item.Id, quantity, Note);
            }
            else
            {
                if (!NumberParser.TryParseMoney(UnitCostText, out var cost)) { ErrorText = Loc["Val_NumberInvalid"]; return; }
                var input = new StockEntryInput(_item.Id, quantity, IsReceive ? cost : 0m, Date ?? DateTime.Today, Note);
                if (IsReceive) await _inventory.ReceiveAsync(input); else await _inventory.IssueAsync(input);
            }
            RequestClose(true);
        }
        catch (ValidationException ex) { ErrorText = ErrorsToText(ex); }
        catch (Exception ex) { _log.LogError(ex, "Saving stock movement failed"); ErrorText = Loc["Error_Generic"]; }
    }

    [RelayCommand] private void Cancel() => RequestClose(false);
}

public sealed partial class StockHistoryViewModel : DialogViewModelBase
{
    private readonly IInventoryService _inventory;
    private readonly InventoryItemRow _item;
    private readonly ILogger _log;

    public string ItemName => _item.Display(Loc.Language == AppLanguage.Arabic);
    public override string Title => string.Format(Loc["Stock_HistoryTitle"], ItemName);
    public ObservableCollection<StockMovementRow> Movements { get; } = [];

    [ObservableProperty] private bool _isLoading;
    public bool IsEmpty => !IsLoading && Movements.Count == 0;

    public StockHistoryViewModel(IInventoryService inventory, InventoryItemRow item, ILogger log)
    {
        _inventory = inventory; _item = item; _log = log;
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var rows = await _inventory.GetMovementsAsync(_item.Id);
            Movements.Clear();
            foreach (var r in rows) Movements.Add(r);
        }
        catch (Exception ex) { _log.LogError(ex, "Loading stock movements failed"); }
        finally { IsLoading = false; OnPropertyChanged(nameof(IsEmpty)); }
    }

    [RelayCommand] private void Close() => RequestClose(false);
}
