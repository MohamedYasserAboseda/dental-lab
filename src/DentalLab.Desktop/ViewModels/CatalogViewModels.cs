using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalLab.Application;
using DentalLab.Application.Abstractions;
using DentalLab.Application.Backup;
using DentalLab.Application.Catalog;
using DentalLab.Desktop.Helpers;
using DentalLab.Desktop.Motion;
using DentalLab.Desktop.Services;
using FluentValidation;
using Microsoft.Extensions.Logging;
using System.Globalization;

namespace DentalLab.Desktop.ViewModels;

public sealed partial class CatalogItemEditorViewModel : DialogViewModelBase
{
    private readonly ICatalogService _catalog;
    private readonly ILogger _log;
    private readonly bool _isRestoration;
    private readonly int? _id;

    public bool ShowPrice => _isRestoration;
    public override string Title => Loc[(_id.HasValue ? "Catalog_Edit" : "Catalog_Add") + (_isRestoration ? "Type" : "Material")];

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _nameAr = string.Empty;
    [ObservableProperty] private string _priceText = "0.00";
    [ObservableProperty] private bool _isActive = true;
    [ObservableProperty] private string _errorText = string.Empty;

    public CatalogItemEditorViewModel(ICatalogService catalog, bool isRestoration, ILogger log, CatalogItem? existing = null)
    {
        _catalog = catalog; _isRestoration = isRestoration; _log = log;
        if (existing is null) return;
        _id = existing.Id;
        Name = existing.Name; NameAr = existing.NameAr ?? "";
        PriceText = existing.DefaultPrice.ToString("0.00", CultureInfo.InvariantCulture);
        IsActive = existing.IsActive;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        ErrorText = string.Empty;
        decimal price = 0;
        if (_isRestoration && !NumberParser.TryParseMoney(PriceText, out price)) { ErrorText = Loc["Val_NumberInvalid"]; return; }

        var input = new CatalogItemInput(Name, NameAr, price, IsActive);
        try
        {
            if (_isRestoration) await _catalog.SaveRestorationTypeAsync(_id, input);
            else await _catalog.SaveMaterialAsync(_id, input);
            RequestClose(true);
        }
        catch (ValidationException ex) { ErrorText = ErrorsToText(ex); }
        catch (Exception ex) { _log.LogError(ex, "Saving catalog item failed"); ErrorText = Loc["Error_Generic"]; }
    }

    [RelayCommand] private void Cancel() => RequestClose(false);
}

public sealed partial class CatalogViewModel : ObservableObject
{
    private readonly ICatalogService _catalog;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;
    private readonly ILogger _log;

    public LocalizationService Loc => LocalizationService.Instance;
    public ObservableCollection<CatalogItem> Items { get; } = [];

    [ObservableProperty] private bool _isRestoration = true;
    public bool IsMaterials { get => !IsRestoration; set { if (value) IsRestoration = false; } }

    public CatalogViewModel(ICatalogService catalog, IDialogService dialogs, ToastService toasts, ILogger log)
    { _catalog = catalog; _dialogs = dialogs; _toasts = toasts; _log = log; }

    partial void OnIsRestorationChanged(bool value)
    {
        OnPropertyChanged(nameof(IsMaterials));
        _ = LoadAsync();
    }

    public async Task LoadAsync()
    {
        try
        {
            var list = IsRestoration ? await _catalog.GetRestorationTypesAsync(false) : await _catalog.GetMaterialsAsync(false);
            Items.Clear();
            foreach (var i in list) Items.Add(i);
        }
        catch (Exception ex) { _log.LogError(ex, "Loading catalog failed"); }
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (_dialogs.ShowDialog(new CatalogItemEditorViewModel(_catalog, IsRestoration, _log)) == true) { await LoadAsync(); _toasts.Success(Loc["Toast_CatalogSaved"]); }
    }

    [RelayCommand]
    private async Task EditAsync(CatalogItem? item)
    {
        if (item is null) return;
        if (_dialogs.ShowDialog(new CatalogItemEditorViewModel(_catalog, IsRestoration, _log, item)) == true) { await LoadAsync(); _toasts.Success(Loc["Toast_CatalogSaved"]); }
    }
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly IBackupService _backup;
    private readonly IMaintenanceService _maintenance;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;
    private readonly ILogger _log;

    public LocalizationService Loc => LocalizationService.Instance;
    public CatalogViewModel Catalog { get; }
    public LabSettingsViewModel Lab { get; }
    public ObservableCollection<FormatOption> DateFormatOptions { get; } = [];

    [ObservableProperty] private bool _reduceMotion = MotionService.ReducedMotion;
    [ObservableProperty] private bool _isClearing;
    [ObservableProperty] private string _casePrefix = "C";
    [ObservableProperty] private string _invoicePrefix = "INV";
    [ObservableProperty] private string _receiptPrefix = "RC";
    [ObservableProperty] private string _dateFormatId = UiDateFormats.Default;
    [ObservableProperty] private string _numberingStatus = string.Empty;
    [ObservableProperty] private bool _numberingStatusIsError;

    public bool HasNumberingStatus => !string.IsNullOrEmpty(NumberingStatus);

    public SettingsViewModel(ISettingsService settings, ICatalogService catalog, IDialogService dialogs,
        ILabSettingsService labs, FileDialogService files, ToastService toasts, ILoggerFactory loggers,
        IBackupService backup, IMaintenanceService maintenance)
    {
        _settings = settings;
        _backup = backup; _maintenance = maintenance;
        _dialogs = dialogs;
        _toasts = toasts;
        _log = loggers.CreateLogger<SettingsViewModel>();
        Catalog = new CatalogViewModel(catalog, dialogs, toasts, _log);
        Lab = new LabSettingsViewModel(labs, files, toasts, _log);
        foreach (var (id, label) in UiDateFormats.Options) DateFormatOptions.Add(new FormatOption(id, label));
    }

    partial void OnNumberingStatusChanged(string value) => OnPropertyChanged(nameof(HasNumberingStatus));

    public async Task InitializeAsync()
    {
        await Task.WhenAll(Catalog.LoadAsync(), Lab.InitializeAsync());
        try
        {
            CasePrefix = await _settings.GetAsync(SettingKeys.CasePrefix) ?? "C";
            InvoicePrefix = await _settings.GetAsync(SettingKeys.InvoicePrefix) ?? "INV";
            ReceiptPrefix = await _settings.GetAsync(SettingKeys.ReceiptPrefix) ?? "RC";
            var df = await _settings.GetAsync(SettingKeys.DateFormat);
            DateFormatId = UiDateFormats.IsSupported(df) ? df! : UiDateFormats.Default;
        }
        catch (Exception ex) { _log.LogError(ex, "Loading the numbering settings failed"); }
    }

    [RelayCommand]
    private async Task SaveNumberingAsync()
    {
        if (!IsValidPrefix(CasePrefix) || !IsValidPrefix(InvoicePrefix) || !IsValidPrefix(ReceiptPrefix))
        { NumberingStatus = Loc["Val_PrefixInvalid"]; NumberingStatusIsError = true; return; }

        try
        {
            await _settings.SetAsync(SettingKeys.CasePrefix, CasePrefix.Trim());
            await _settings.SetAsync(SettingKeys.InvoicePrefix, InvoicePrefix.Trim());
            await _settings.SetAsync(SettingKeys.ReceiptPrefix, ReceiptPrefix.Trim());
            await _settings.SetAsync(SettingKeys.DateFormat, DateFormatId);
            UiDateFormats.Apply(DateFormatId);
            NumberingStatus = Loc["Settings_NumberingSaved"]; NumberingStatusIsError = false;
            _toasts.Success(Loc["Toast_SettingsSaved"]);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Saving the numbering settings failed");
            NumberingStatus = Loc["Error_Generic"]; NumberingStatusIsError = true;
        }
    }

    // A dash would clash with the "PREFIX-YEAR-000123" number layout, so prefixes are letters/digits only.
    private static bool IsValidPrefix(string? prefix)
        => !string.IsNullOrWhiteSpace(prefix) && prefix.Trim().Length <= 8 && prefix.Trim().All(char.IsLetterOrDigit);

    /// <summary>Wipes all operational data after a typed confirmation; a full backup is taken first.</summary>
    [RelayCommand]
    private async Task ClearTestDataAsync()
    {
        if (IsClearing) return;
        if (_dialogs.ShowDialog(new ResetDataViewModel()) != true) return;
        IsClearing = true;
        try
        {
            await _backup.CreateBackupAsync(BackupKind.Manual);
            await _maintenance.ClearTestDataAsync();
            _toasts.Success(Loc["Toast_DataCleared"]);
            _dialogs.Confirm(Loc["Reset_Title"], Loc["Reset_RestartHint"], Loc["Common_Close"]);
        }
        catch (Exception ex) { _log.LogError(ex, "Clearing test data failed"); _toasts.Error(Loc["Error_Generic"]); }
        finally { IsClearing = false; }
    }

    partial void OnReduceMotionChanged(bool value)
    {
        MotionService.ReducedMotion = value;
        _ = PersistAsync(value);
    }

    private async Task PersistAsync(bool value)
    {
        try { await _settings.SetAsync(SettingKeys.ReducedMotion, value.ToString()); }
        catch (Exception ex) { _log.LogError(ex, "Persisting reduced motion failed"); }
    }
}
