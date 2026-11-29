using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalLab.Application.Abstractions;
using DentalLab.Application.Reports;
using DentalLab.Desktop.Controls;
using DentalLab.Desktop.Services;
using DentalLab.Domain.Entities;
using DentalLab.Infrastructure.Documents;
using DentalLab.Shared;
using Microsoft.Extensions.Logging;

namespace DentalLab.Desktop.ViewModels;

public sealed record ReportPeriodOption(string Key, string Text);
public sealed record ReportCard(string Label, string Glyph, string ValueText, string? Hint, Brush Accent);
public sealed record ReportDoctorRowView(string Name, string Cases, string Billed, string Collected, string Balance, bool HasBalance);
public sealed record ReportInvoiceRowView(string Number, string Doctor, string Date, string Total, string Remaining, string Age, bool IsAged);
public sealed record ReportMaterialRowView(string Name, string Unit, string Issued, string Cost, string OnHand, string Value, bool IsLow)
{
    public string LowMark => IsLow ? "!" : "";
}

/// <summary>
/// The reports screen: one period (or a custom range) and optionally one doctor, then totals, a time series,
/// doctor performance, unpaid invoices, materials and expenses by category. Exports to PDF and CSV (Excel).
/// </summary>
public sealed partial class ReportsViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly string[] PeriodKeys =
        ["ThisMonth", "LastMonth", "Last3Months", "ThisYear", "LastYear", "AllTime", "Custom"];

    private readonly IReportService _reports;
    private readonly IDoctorService _doctors;
    private readonly IDialogService _dialogs;
    private readonly FileDialogService _files;
    private readonly ToastService _toasts;
    private readonly ILogger _log;
    private bool _building;
    private int _loadVersion;
    private ReportData? _data;

    public LocalizationService Loc => LocalizationService.Instance;
    public ObservableCollection<ReportPeriodOption> PeriodOptions { get; } = [];
    public ObservableCollection<OptionItem> DoctorOptions { get; } = [];
    public ObservableCollection<ReportCard> Cards { get; } = [];
    public ObservableCollection<ReportDoctorRowView> Doctors { get; } = [];
    public ObservableCollection<ReportInvoiceRowView> OpenInvoices { get; } = [];
    public ObservableCollection<ReportMaterialRowView> Materials { get; } = [];
    public ObservableCollection<BarRow> CategoryRows { get; } = [];
    public ObservableCollection<BarRow> StatusRows { get; } = [];

    [ObservableProperty] private ReportPeriodOption? _selectedPeriod;
    [ObservableProperty] private int _selectedDoctorId;
    [ObservableProperty] private DateTime? _fromDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] private DateTime? _toDate = DateTime.Today;
    [ObservableProperty] private bool _isCustom;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _hasData;
    [ObservableProperty] private bool _profitAvailable = true;
    [ObservableProperty] private string _periodText = string.Empty;
    [ObservableProperty] private string _inventoryText = string.Empty;
    [ObservableProperty] private string _agingText = string.Empty;
    [ObservableProperty] private BarChartData? _seriesChart;

    public string ProfitHint => ProfitAvailable ? Loc["Rep_ProfitHint"] : Loc["Rep_ProfitHidden"];

    public ReportsViewModel(IReportService reports, IDoctorService doctors, IDialogService dialogs,
        FileDialogService files, ToastService toasts, ILoggerFactory loggers)
    {
        _reports = reports; _doctors = doctors; _dialogs = dialogs; _files = files; _toasts = toasts;
        _log = loggers.CreateLogger<ReportsViewModel>();

        BuildPeriodOptions();
        DoctorOptions.Add(new OptionItem(0, Loc["Filter_AllDoctors"]));

        Loc.PropertyChanged += (_, _) =>
        {
            BuildPeriodOptions();
            OnPropertyChanged(nameof(ProfitHint));
            _ = ReloadDoctorsAsync();
        };
    }

    private void BuildPeriodOptions()
    {
        _building = true;
        try
        {
            var key = SelectedPeriod?.Key ?? "ThisMonth";
            PeriodOptions.Clear();
            foreach (var k in PeriodKeys) PeriodOptions.Add(new ReportPeriodOption(k, Loc[LabelKey(k)]));
            SelectedPeriod = PeriodOptions.First(o => o.Key == key);
        }
        finally { _building = false; }
    }

    private static string LabelKey(string key) => key switch
    {
        "LastMonth" => "Period_LastMonth",
        "Last3Months" => "Range_Last3Months",
        "ThisYear" => "Range_ThisYear",
        "LastYear" => "Rep_LastYear",
        "AllTime" => "Range_AllTime",
        "Custom" => "Rep_Custom",
        _ => "Range_ThisMonth"
    };

    public async Task InitializeAsync()
    {
        await ReloadDoctorsAsync();
        await LoadAsync();
    }

    private async Task ReloadDoctorsAsync()
    {
        var keep = SelectedDoctorId;
        try
        {
            var list = await _doctors.LookupAsync(activeOnly: false);
            DoctorOptions.Clear();
            DoctorOptions.Add(new OptionItem(0, Loc["Filter_AllDoctors"]));
            foreach (var d in list) DoctorOptions.Add(new OptionItem(d.Id, d.Name));
            SelectedDoctorId = DoctorOptions.Any(o => o.Id == keep) ? keep : 0;
        }
        catch (Exception ex) { _log.LogError(ex, "Loading doctors for the reports failed"); }
    }

    partial void OnSelectedPeriodChanged(ReportPeriodOption? value)
    {
        IsCustom = value?.Key == "Custom";
        if (IsCustom)
        {
            FromDate ??= new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            ToDate ??= DateTime.Today;
        }
        if (!_building) _ = LoadAsync();
    }

    partial void OnSelectedDoctorIdChanged(int value) { if (!_building) _ = LoadAsync(); }
    partial void OnFromDateChanged(DateTime? value) { if (!_building && IsCustom) _ = LoadAsync(); }
    partial void OnToDateChanged(DateTime? value) { if (!_building && IsCustom) _ = LoadAsync(); }

    [RelayCommand] private Task RefreshAsync() => LoadAsync();

    private (DateTime From, DateTime ToExclusive) Range()
    {
        var today = DateTime.Today;
        var tomorrow = today.AddDays(1);
        var monthStart = new DateTime(today.Year, today.Month, 1);
        switch (SelectedPeriod?.Key)
        {
            case "LastMonth": return (monthStart.AddMonths(-1), monthStart);
            case "Last3Months": return (monthStart.AddMonths(-2), tomorrow);
            case "ThisYear": return (new DateTime(today.Year, 1, 1), tomorrow);
            case "LastYear": return (new DateTime(today.Year - 1, 1, 1), new DateTime(today.Year, 1, 1));
            case "AllTime": return (new DateTime(2000, 1, 1), tomorrow);
            case "Custom":
                var from = (FromDate ?? monthStart).Date;
                var to = (ToDate ?? today).Date;
                if (to < from) to = from;
                return (from, to.AddDays(1));
            default: return (monthStart, tomorrow);
        }
    }

    private ReportQuery BuildQuery()
    {
        var (from, to) = Range();
        return new ReportQuery(from, to, SelectedDoctorId > 0 ? SelectedDoctorId : null);
    }

    private string DoctorLabel()
        => SelectedDoctorId <= 0 ? "" : DoctorOptions.FirstOrDefault(o => o.Id == SelectedDoctorId)?.Name ?? "";

    private async Task LoadAsync()
    {
        var version = ++_loadVersion;
        IsLoading = true;
        try
        {
            var data = await _reports.GetAsync(BuildQuery());
            if (version != _loadVersion) return;
            _data = data;
            Build(data);
        }
        catch (Exception ex) { _log.LogError(ex, "Loading the reports failed"); }
        finally { if (version == _loadVersion) IsLoading = false; }
    }

    private static Brush B(string key) => (Brush)System.Windows.Application.Current.FindResource(key);
    private static string N(decimal v) => v.ToString("N2", Inv);
    private static string I(int v) => v.ToString(Inv);

    private void Build(ReportData d)
    {
        var gold = B("GoldBrush"); var success = B("SuccessBrush"); var warning = B("WarningBrush"); var danger = B("DangerBrush");

        ProfitAvailable = d.ProfitAvailable;
        OnPropertyChanged(nameof(ProfitHint));
        PeriodText = $"{d.FromLocal:yyyy-MM-dd}  -  {d.ToExclusiveLocal.AddDays(-1):yyyy-MM-dd}";

        Cards.Clear();
        void Card(string key, string glyph, string value, Brush accent, string? hint = null)
            => Cards.Add(new ReportCard(Loc[key], glyph, value, hint, accent));

        Card("Rep_Card_Billed", "\uE9D2", N(d.Billed), gold);
        Card("Rep_Card_Collected", "\uE8C7", N(d.Collected), success);
        Card("Rep_Card_Expenses", "\uE1D0", N(d.Expenses), warning);
        Card("Rep_Card_MaterialCost", "\uE7B8", N(d.MaterialCost), danger);
        Card("Rep_Card_Profit", "\uE8C8", d.ProfitAvailable ? N(d.Profit) : "—",
            d.Profit < 0 ? danger : success, ProfitHint);
        Card("Card_Outstanding", "\uE825", N(d.Outstanding), warning);
        Card("Rep_Card_OpenInvoices", "\uE8A5", I(d.OpenInvoiceCount), gold);
        Card("Card_StockValue", "\uE719", N(d.Inventory.StockValue), success);

        SeriesChart = BuildChart(d);

        CategoryRows.Clear();
        var maxCategory = Math.Max(1m, d.ExpenseCategories.Select(c => c.Amount).DefaultIfEmpty(0m).Max());
        foreach (var c in d.ExpenseCategories)
            CategoryRows.Add(new BarRow(Loc["Cat_" + c.Category], N(c.Amount), (double)(c.Amount / maxCategory), warning));

        StatusRows.Clear();
        var maxStatus = Math.Max(1, d.Statuses.Select(s => s.Count).DefaultIfEmpty(0).Max());
        foreach (var s in d.Statuses.Where(s => s.Count > 0))
            StatusRows.Add(new BarRow(Loc["Status_" + s.Status], I(s.Count), s.Count / (double)maxStatus, StatusBrush(s.Status)));

        Doctors.Clear();
        foreach (var r in d.Doctors)
            Doctors.Add(new ReportDoctorRowView(r.Name, I(r.Cases), N(r.Billed), N(r.Collected), N(r.Balance), r.Balance > 0));

        OpenInvoices.Clear();
        foreach (var r in d.OpenInvoices)
            OpenInvoices.Add(new ReportInvoiceRowView(r.Number, r.DoctorName, UiDateFormats.Fmt(r.Date), N(r.Total), N(r.Remaining), I(r.AgeDays), r.IsAged));

        Materials.Clear();
        foreach (var r in d.Materials)
            Materials.Add(new ReportMaterialRowView(r.Name, r.Unit ?? "", N(r.IssuedQuantity), N(r.IssuedCost), N(r.OnHand), N(r.StockValue), r.IsLowStock));

        InventoryText = string.Format(Loc["Rep_InventoryLine"], I(d.Inventory.ItemCount), I(d.Inventory.LowStockCount), N(d.Inventory.StockValue));
        AgingText = string.Join("   ·   ", d.Aging.Select(b => $"{Loc[b.Key]}: {N(b.Amount)}"));
        HasData = d.Doctors.Count > 0 || d.Materials.Count > 0 || d.OpenInvoices.Count > 0 ||
                  d.Billed != 0 || d.Collected != 0 || d.Expenses != 0;
    }

    private BarChartData? BuildChart(ReportData d)
    {
        if (d.Series.Count == 0) return null;
        var spanDays = (d.ToExclusiveLocal - d.FromLocal).TotalDays;
        var labels = d.Series.Select(p => spanDays <= 62
            ? p.Start.ToString("dd/MM", Inv)
            : spanDays <= 731 ? p.Start.ToString("MMM yy", Inv) : p.Start.Year.ToString(Inv)).ToList();

        return new BarChartData(labels,
        [
            new ChartSeries(Loc["Chart_Billed"], "GoldBrush", d.Series.Select(p => (double)p.Billed).ToList()),
            new ChartSeries(Loc["Chart_Collected"], "SuccessBrush", d.Series.Select(p => (double)p.Collected).ToList()),
            new ChartSeries(Loc["Rep_Card_Expenses"], "DangerBrush", d.Series.Select(p => (double)p.Expenses).ToList())
        ]);
    }

    private static Brush StatusBrush(CaseStatus s) => B(s switch
    {
        CaseStatus.Cancelled => "DangerBrush",
        CaseStatus.Delivered or CaseStatus.Ready => "SuccessBrush",
        CaseStatus.Received => "WarningBrush",
        _ => "GoldBrush"
    });

    [RelayCommand]
    private void ExportPdf() => _dialogs.ShowReportPreview(BuildQuery());

    [RelayCommand]
    private async Task ExportExcelAsync()
    {
        try
        {
            await LoadAsync();
            if (_data is null) return;

            var (from, to) = Range();
            var path = _files.PickSaveCsv($"report-{from:yyyyMMdd}-{to.AddDays(-1):yyyyMMdd}.csv");
            if (path is null) return;

            await File.WriteAllBytesAsync(path, ReportCsv.Build(_data, DoctorLabel(), Loc.Language));
            _toasts.Success(Loc["Rep_Exported"]);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Exporting the report to CSV failed");
            _toasts.Error(Loc["Rep_ExportError"]);
        }
    }
}
