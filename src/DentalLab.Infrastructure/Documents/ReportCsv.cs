using System.Globalization;
using System.Text;
using DentalLab.Application.Reports;
using DentalLab.Shared;

namespace DentalLab.Infrastructure.Documents;

/// <summary>
/// The reports screen as a CSV file: one labelled block per section, UTF-8 with a BOM so Excel shows Arabic
/// correctly. Numbers are written without thousands separators so a spreadsheet reads them as numbers.
/// </summary>
public static class ReportCsv
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static byte[] Build(ReportData d, string doctorLabel, AppLanguage language)
    {
        var t = new DocText(language);
        var sb = new StringBuilder();

        void Line(params string[] cells) => sb.AppendLine(string.Join(",", cells.Select(Escape)));
        void Blank() => sb.AppendLine();
        void Title(string key) { Blank(); Line(t[key]); }
        string Num(decimal v) => v.ToString("0.00", Inv);
        string Date(DateTime v) => v.ToString("yyyy-MM-dd", Inv);

        Line(t["Rep_Title"]);
        Line(t["Rep_Period"], $"{Date(d.FromLocal)} - {Date(d.ToExclusiveLocal.AddDays(-1))}");
        if (!string.IsNullOrWhiteSpace(doctorLabel)) Line(t["Rep_Doctor"], doctorLabel);

        Title("Rep_Summary");
        Line(t["Rep_Card_Billed"], Num(d.Billed));
        Line(t["Rep_Card_Collected"], Num(d.Collected));
        Line(t["Rep_Card_Expenses"], Num(d.Expenses));
        Line(t["Rep_Card_MaterialCost"], Num(d.MaterialCost));
        if (d.ProfitAvailable) Line(t["Rep_Card_Profit"], Num(d.Profit));
        Line(t["Card_Outstanding"], Num(d.Outstanding));
        Line(t["Rep_Card_OpenInvoices"], d.OpenInvoiceCount.ToString(Inv));
        Line(t["Card_StockValue"], Num(d.Inventory.StockValue));

        Title("Rep_Doctors");
        Line(t["Col_Name"], t["Col_Cases"], t["Rep_Col_Billed"], t["Rep_Col_Collected"], t["Col_Balance"]);
        foreach (var r in d.Doctors)
            Line(r.Name, r.Cases.ToString(Inv), Num(r.Billed), Num(r.Collected), Num(r.Balance));

        Title("Rep_OpenInvoices");
        Line(t["Col_Invoice"], t["Col_Doctor"], t["Col_Date"], t["Col_Total"], t["Col_Paid"], t["Col_Remaining"], t["Rep_Col_Age"]);
        foreach (var r in d.OpenInvoices)
            Line(r.Number, r.DoctorName, Date(r.Date), Num(r.Total), Num(r.Paid), Num(r.Remaining), r.AgeDays.ToString(Inv));

        Title("Rep_Materials");
        Line(t["Col_Item"], t["Col_Unit"], t["Rep_Col_IssuedQty"], t["Rep_Col_IssuedCost"], t["Col_OnHand"], t["Col_StockValue"], t["Card_LowStock"]);
        foreach (var r in d.Materials)
            Line(r.Name, r.Unit ?? "", Num(r.IssuedQuantity), Num(r.IssuedCost), Num(r.OnHand), Num(r.StockValue),
                r.IsLowStock ? "1" : "0");

        Title("Rep_ExpensesByCategory");
        Line(t["Col_Category"], t["Rep_Col_Count"], t["Col_Amount"]);
        foreach (var r in d.ExpenseCategories)
            Line(t["Cat_" + r.Category], r.Count.ToString(Inv), Num(r.Amount));

        Title("Rep_Statuses");
        Line(t["Col_Status"], t["Col_Cases"], t["Rep_Col_Value"]);
        foreach (var r in d.Statuses.Where(s => s.Count > 0))
            Line(t["Status_" + r.Status], r.Count.ToString(Inv), Num(r.Value));

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static string Escape(string value)
    {
        if (value.Length == 0) return "";
        var needsQuotes = value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r');
        return needsQuotes ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}
