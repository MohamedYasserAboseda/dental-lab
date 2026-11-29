using DentalLab.Application.Documents;
using DentalLab.Application.Reports;
using DentalLab.Desktop.ViewModels;

namespace DentalLab.Desktop.Services;

public interface IDialogService
{
    /// <summary>Shows the modal doctor editor. Returns true when saved.</summary>
    bool? ShowDoctorEditor(DoctorEditorViewModel viewModel);

    /// <summary>Shows any of the shared-chrome dialogs. Returns true when saved.</summary>
    bool? ShowDialog(IDialogViewModel viewModel);

    /// <summary>Opens the print preview (paper size, language, print, save as PDF) for a stored record.</summary>
    void ShowPrintPreview(PrintKind kind, int id);

    /// <summary>Opens the print preview for the reports (paper size, language, print, save as PDF).</summary>
    void ShowReportPreview(ReportQuery query);

    /// <summary>Themed yes/no dialog for destructive or hard-to-undo actions. Returns true when confirmed.</summary>
    bool Confirm(string title, string message, string? confirmText = null, bool danger = false);
}
