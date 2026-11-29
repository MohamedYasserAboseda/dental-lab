using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalLab.Application.Abstractions;
using DentalLab.Application.Suppliers;
using DentalLab.Desktop.Services;
using DentalLab.Shared;
using FluentValidation;
using Microsoft.Extensions.Logging;

namespace DentalLab.Desktop.ViewModels;

public sealed partial class SuppliersViewModel : ObservableObject
{
    private readonly ISupplierService _suppliers;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;
    private readonly ILogger _log;
    private CancellationTokenSource? _debounce;

    public LocalizationService Loc => LocalizationService.Instance;
    public ObservableCollection<SupplierRow> Items { get; } = [];

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private SupplierRow? _selectedSupplier;

    public bool IsEmpty => !IsLoading && Items.Count == 0;
    public string EmptyMessage => Loc[!string.IsNullOrWhiteSpace(SearchText) ? "Suppliers_NoResults" : "Suppliers_Empty"];

    public SuppliersViewModel(ISupplierService suppliers, IDialogService dialogs, ToastService toasts, ILoggerFactory loggers)
    {
        _suppliers = suppliers; _dialogs = dialogs; _toasts = toasts;
        _log = loggers.CreateLogger<SuppliersViewModel>();
        Loc.PropertyChanged += (_, _) => OnPropertyChanged(nameof(EmptyMessage));
    }

    public async Task InitializeAsync() => await LoadAsync();

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));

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
            var rows = await _suppliers.SearchAsync(SearchText, activeOnly: false);
            Items.Clear();
            foreach (var r in rows) Items.Add(r);
        }
        catch (Exception ex) { _log.LogError(ex, "Loading suppliers failed"); }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(EmptyMessage));
        }
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        var editor = new SupplierEditorViewModel(_suppliers, _log);
        if (_dialogs.ShowDialog(editor) == true) { await LoadAsync(); _toasts.Success(Loc["Toast_SupplierSaved"]); }
    }

    [RelayCommand]
    private async Task EditAsync(SupplierRow? row)
    {
        if (row is null) return;
        var editor = new SupplierEditorViewModel(_suppliers, _log, row);
        if (_dialogs.ShowDialog(editor) == true) { await LoadAsync(); _toasts.Success(Loc["Toast_SupplierSaved"]); }
    }
    [RelayCommand]
    private async Task DeleteAsync(SupplierRow? row)
    {
        if (row is null) return;
        if (!_dialogs.Confirm(Loc["Supplier_DeleteTitle"], string.Format(Loc["Supplier_DeleteHint"], row.Name),
                Loc["Common_Delete"], danger: true)) return;
        try
        {
            await _suppliers.DeleteAsync(row.Id);
            await LoadAsync();
            _toasts.Success(Loc["Toast_SupplierDeleted"]);
        }
        catch (ValidationException ex)
        {
            _dialogs.Confirm(Loc["Supplier_DeleteTitle"], DialogViewModelBase.ErrorsToText(ex), Loc["Common_Close"]);
        }
        catch (Exception ex) { _log.LogError(ex, "Deleting supplier failed"); _toasts.Error(Loc["Error_Generic"]); }
    }
}

public sealed partial class SupplierEditorViewModel : DialogViewModelBase
{
    private readonly ISupplierService _suppliers;
    private readonly ILogger _log;
    private readonly int? _id;

    public bool IsEditMode => _id.HasValue;
    public override string Title => Loc[IsEditMode ? "Supplier_EditTitle" : "Supplier_NewTitle"];

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _nameAr = string.Empty;
    [ObservableProperty] private string _phone = string.Empty;
    [ObservableProperty] private string _notes = string.Empty;
    [ObservableProperty] private bool _isActive = true;
    [ObservableProperty] private string _errorText = string.Empty;

    public SupplierEditorViewModel(ISupplierService suppliers, ILogger log, SupplierRow? existing = null)
    {
        _suppliers = suppliers; _log = log;
        if (existing is null) return;
        _id = existing.Id;
        Name = existing.Name;
        NameAr = existing.NameAr ?? "";
        Phone = existing.Phone ?? "";
        Notes = existing.Notes ?? "";
        IsActive = existing.IsActive;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        ErrorText = string.Empty;
        var input = new SupplierInput(Name, NameAr, Phone, Notes, IsActive);
        try
        {
            if (_id is int id) await _suppliers.UpdateAsync(id, input); else await _suppliers.CreateAsync(input);
            RequestClose(true);
        }
        catch (ValidationException ex) { ErrorText = ErrorsToText(ex); }
        catch (Exception ex) { _log.LogError(ex, "Saving supplier failed"); ErrorText = Loc["Error_Generic"]; }
    }

    [RelayCommand] private void Cancel() => RequestClose(false);
}
