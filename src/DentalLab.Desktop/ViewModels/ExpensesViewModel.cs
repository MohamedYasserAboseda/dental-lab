using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalLab.Application.Abstractions;
using DentalLab.Application.Expenses;
using DentalLab.Desktop.Helpers;
using DentalLab.Desktop.Services;
using DentalLab.Domain.Entities;
using DentalLab.Shared;
using FluentValidation;
using Microsoft.Extensions.Logging;

namespace DentalLab.Desktop.ViewModels;

public sealed record ExpensePeriodOption(string Id, string Name);

public sealed partial class ExpensesViewModel : ObservableObject
{
    private const int PageSize = 15;
    private readonly IExpenseService _expenses;
    private readonly ISupplierService _suppliers;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;
    private readonly ILogger _log;
    private CancellationTokenSource? _debounce;
    private int _loadVersion;

    public LocalizationService Loc => LocalizationService.Instance;
    public ObservableCollection<ExpenseRow> Items { get; } = [];
    public ObservableCollection<OptionItem> CategoryOptions { get; } = [];
    public ObservableCollection<ExpensePeriodOption> PeriodOptions { get; } = [];

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private int _selectedCategoryId;
    [ObservableProperty] private ExpensePeriodOption? _selectedPeriod;
    [ObservableProperty] private int _page = 1;
    [ObservableProperty] private int _totalPages = 1;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private ExpenseRow? _selectedExpense;
    [ObservableProperty] private string _totalText = "0.00";
    [ObservableProperty] private string _countText = "0";

    public bool IsEmpty => !IsLoading && Items.Count == 0;
    public string EmptyMessage => Loc[HasFilters ? "Expenses_NoResults" : "Expenses_Empty"];
    public string PageText => string.Format(Loc["Page_Of"], Page, TotalPages);
    public string PrevGlyph => Loc.Language == AppLanguage.Arabic ? "\uE76C" : "\uE76B";
    public string NextGlyph => Loc.Language == AppLanguage.Arabic ? "\uE76B" : "\uE76C";
    private bool HasFilters => SelectedCategoryId > 0 || !string.IsNullOrWhiteSpace(SearchText);

    public ExpensesViewModel(IExpenseService expenses, ISupplierService suppliers, IDialogService dialogs,
        ToastService toasts, ILoggerFactory loggers)
    {
        _expenses = expenses; _suppliers = suppliers; _dialogs = dialogs; _toasts = toasts;
        _log = loggers.CreateLogger<ExpensesViewModel>();

        PeriodOptions.Add(new ExpensePeriodOption("ThisMonth", Loc["Range_ThisMonth"]));
        PeriodOptions.Add(new ExpensePeriodOption("LastMonth", Loc["Period_LastMonth"]));
        PeriodOptions.Add(new ExpensePeriodOption("ThisYear", Loc["Range_ThisYear"]));
        PeriodOptions.Add(new ExpensePeriodOption("All", Loc["Range_AllTime"]));
        SelectedPeriod = PeriodOptions[0];

        Loc.PropertyChanged += (_, _) =>
        {
            CategoryOptions.Clear();
            CategoryOptions.Add(new OptionItem(0, Loc["Filter_All"]));
            foreach (var c in Enum.GetValues<ExpenseCategory>()) CategoryOptions.Add(new OptionItem((int)c, Loc["Cat_" + c]));
            foreach (var n in new[] { nameof(EmptyMessage), nameof(PageText), nameof(PrevGlyph), nameof(NextGlyph) }) OnPropertyChanged(n);
        };
        CategoryOptions.Add(new OptionItem(0, Loc["Filter_All"]));
        foreach (var c in Enum.GetValues<ExpenseCategory>()) CategoryOptions.Add(new OptionItem((int)c, Loc["Cat_" + c]));
    }

    public async Task InitializeAsync() => await LoadAsync();

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));
    partial void OnSelectedCategoryIdChanged(int value) { Page = 1; _ = LoadAsync(); }
    partial void OnSelectedPeriodChanged(ExpensePeriodOption? value) { Page = 1; _ = LoadAsync(); }

    partial void OnSearchTextChanged(string value)
    {
        _debounce?.Cancel();
        _debounce = new CancellationTokenSource();
        _ = DebouncedAsync(_debounce.Token);
    }

    private async Task DebouncedAsync(CancellationToken ct)
    {
        try { await Task.Delay(250, ct); Page = 1; await LoadAsync(); }
        catch (OperationCanceledException) { }
    }

    private (DateTime From, DateTime To) Range()
    {
        var today = DateTime.Today;
        return SelectedPeriod?.Id switch
        {
            "LastMonth" => (new DateTime(today.Year, today.Month, 1).AddMonths(-1), new DateTime(today.Year, today.Month, 1).AddDays(-1)),
            "ThisYear" => (new DateTime(today.Year, 1, 1), new DateTime(today.Year, 12, 31)),
            "All" => (new DateTime(2000, 1, 1), new DateTime(2100, 12, 31)),
            _ => (new DateTime(today.Year, today.Month, 1), new DateTime(today.Year, today.Month, 1).AddMonths(1).AddDays(-1))
        };
    }

    private async Task LoadAsync()
    {
        var version = ++_loadVersion;
        IsLoading = true;
        try
        {
            var (from, to) = Range();
            var category = SelectedCategoryId > 0 ? (ExpenseCategory)SelectedCategoryId : (ExpenseCategory?)null;
            var result = await _expenses.SearchAsync(new ExpenseQuery(SearchText, category, from, to, Page, PageSize));
            if (version != _loadVersion) return;

            Items.Clear();
            foreach (var e in result.Items) Items.Add(e);
            TotalPages = Math.Max(1, (int)Math.Ceiling(result.TotalCount / (double)PageSize));

            var summary = await _expenses.GetSummaryAsync(from, to);
            TotalText = summary.Total.ToString("N2", CultureInfo.CurrentCulture);
            CountText = summary.Count.ToString(CultureInfo.CurrentCulture);
        }
        catch (Exception ex) { _log.LogError(ex, "Loading expenses failed"); }
        finally
        {
            if (version == _loadVersion) IsLoading = false;
            foreach (var n in new[] { nameof(IsEmpty), nameof(EmptyMessage), nameof(PageText) }) OnPropertyChanged(n);
        }
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        var editor = new ExpenseEditorViewModel(_expenses, await SupplierOptionsAsync(), _log);
        if (_dialogs.ShowDialog(editor) == true) { Page = 1; await LoadAsync(); _toasts.Success(Loc["Toast_ExpenseSaved"]); }
    }

    [RelayCommand]
    private async Task EditAsync(ExpenseRow? row)
    {
        if (row is null) return;
        var editor = new ExpenseEditorViewModel(_expenses, await SupplierOptionsAsync(), _log, row);
        if (_dialogs.ShowDialog(editor) == true) { await LoadAsync(); _toasts.Success(Loc["Toast_ExpenseSaved"]); }
    }

    [RelayCommand]
    private async Task DeleteAsync(ExpenseRow? row)
    {
        if (row is null) return;
        if (!_dialogs.Confirm(Loc["Expense_DeleteTitle"], string.Format(Loc["Expense_DeleteHint"], row.Number, row.Amount.ToString("N2", CultureInfo.CurrentCulture)),
                Loc["Common_Delete"], danger: true)) return;
        try
        {
            await _expenses.DeleteAsync(row.Id);
            await LoadAsync();
            _toasts.Success(Loc["Toast_ExpenseDeleted"]);
        }
        catch (Exception ex) { _log.LogError(ex, "Deleting expense failed"); _toasts.Error(Loc["Error_Generic"]); }
    }

    [RelayCommand] private async Task NextPageAsync() { if (Page < TotalPages) { Page++; await LoadAsync(); } }
    [RelayCommand] private async Task PreviousPageAsync() { if (Page > 1) { Page--; await LoadAsync(); } }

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
}

public sealed partial class ExpenseEditorViewModel : DialogViewModelBase
{
    private readonly IExpenseService _expenses;
    private readonly ILogger _log;
    private readonly int? _id;

    public bool IsEditMode => _id.HasValue;
    public override string Title => Loc[IsEditMode ? "Expense_EditTitle" : "Expense_NewTitle"];
    public ObservableCollection<OptionItem> Categories { get; } = [];
    public ObservableCollection<OptionItem> Methods { get; } = [];
    public ObservableCollection<OptionItem> Suppliers { get; } = [];

    [ObservableProperty] private DateTime? _date = DateTime.Today;
    [ObservableProperty] private int _selectedCategoryId;
    [ObservableProperty] private string _amountText = string.Empty;
    [ObservableProperty] private int _selectedMethodId;
    [ObservableProperty] private int _selectedSupplierId;
    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private string _notes = string.Empty;
    [ObservableProperty] private string _errorText = string.Empty;

    public ExpenseEditorViewModel(IExpenseService expenses, IReadOnlyList<OptionItem> suppliers, ILogger log,
        ExpenseRow? existing = null)
    {
        _expenses = expenses; _log = log;

        foreach (var c in Enum.GetValues<ExpenseCategory>()) Categories.Add(new OptionItem((int)c, Loc["Cat_" + c]));
        foreach (var m in Enum.GetValues<PaymentMethod>()) Methods.Add(new OptionItem((int)m, Loc["Method_" + m]));
        foreach (var s in suppliers) Suppliers.Add(s);

        SelectedCategoryId = (int)ExpenseCategory.Materials;
        SelectedMethodId = (int)PaymentMethod.Cash;

        if (existing is null) return;
        _id = existing.Id;
        Date = existing.Date;
        SelectedCategoryId = (int)existing.Category;
        AmountText = existing.Amount.ToString("0.00", CultureInfo.InvariantCulture);
        SelectedMethodId = (int)existing.Method;
        SelectedSupplierId = existing.SupplierId ?? 0;
        Description = existing.Description;
        Notes = existing.Notes ?? "";
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        ErrorText = string.Empty;
        if (!NumberParser.TryParseMoney(AmountText, out var amount))
        {
            ErrorText = Loc["Val_NumberInvalid"];
            return;
        }

        var input = new ExpenseInput(Date ?? DateTime.Today, (ExpenseCategory)SelectedCategoryId, amount,
            (PaymentMethod)SelectedMethodId, SelectedSupplierId > 0 ? SelectedSupplierId : null, Description, Notes);
        try
        {
            if (_id is int id) await _expenses.UpdateAsync(id, input); else await _expenses.CreateAsync(input);
            RequestClose(true);
        }
        catch (ValidationException ex) { ErrorText = ErrorsToText(ex); }
        catch (Exception ex) { _log.LogError(ex, "Saving expense failed"); ErrorText = Loc["Error_Generic"]; }
    }

    [RelayCommand] private void Cancel() => RequestClose(false);
}
