using DentalLab.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using static DentalLab.Infrastructure.Documents.PdfCommon;

namespace DentalLab.Infrastructure.Documents;

/// <summary>The printable version of the reports screen: totals, then one table per section.</summary>
internal static class ReportPdf
{
    public static Document Build(ReportData d, string doctorLabel, DocContext c)
        => Document.Create(doc => doc.Page(page =>
        {
            ConfigurePage(page, c);
            page.Header().Element(h => Header(h, c, c.T["Rep_Title"],
                $"{c.Date(d.FromLocal)} - {c.Date(d.ToExclusiveLocal.AddDays(-1))}", doctorLabel));
            page.Content().PaddingTop(8).Column(col =>
            {
                col.Spacing(12);

                col.Item().Element(e => Totals(e, c, d));

                if (!string.IsNullOrWhiteSpace(doctorLabel))
                    col.Item().Text(c.T["Rep_ScopeNote"]).FontSize(c.BaseSize - 1).FontColor(Muted);

                col.Item().Element(e => Section(e, c, c.T["Rep_Doctors"], d.Doctors.Count > 0, d.Doctors.Count <= 12, x => Table(x, c,
                    [c.T["Col_Name"], c.T["Col_Cases"], c.T["Rep_Col_Billed"], c.T["Rep_Col_Collected"], c.T["Col_Balance"]],
                    [1.8f, 0.7f, 1.1f, 1.1f, 1.1f],
                    d.Doctors.Select(r => new[]
                    {
                        r.Name, r.Cases.ToString(), c.Number(r.Billed), c.Number(r.Collected), c.Number(r.Balance)
                    }).ToList(),
                    [false, true, true, true, true])));

                col.Item().Element(e => Section(e, c, c.T["Rep_OpenInvoices"], d.OpenInvoices.Count > 0, d.OpenInvoices.Count <= 12, x => Table(x, c,
                    [c.T["Col_Invoice"], c.T["Col_Doctor"], c.T["Col_Date"], c.T["Col_Total"], c.T["Col_Remaining"], c.T["Rep_Col_Age"]],
                    [1.3f, 1.6f, 0.9f, 1f, 1f, 0.7f],
                    d.OpenInvoices.Select(r => new[]
                    {
                        r.Number, r.DoctorName, c.Date(r.Date), c.Number(r.Total), c.Number(r.Remaining), r.AgeDays.ToString()
                    }).ToList(),
                    [false, false, false, true, true, true])));

                col.Item().Row(r =>
                {
                    foreach (var b in d.Aging)
                        r.RelativeItem().PaddingRight(6).Background(Soft).Padding(5).Column(x =>
                        {
                            x.Item().Text(c.T[b.Key]).FontSize(c.BaseSize - 2).FontColor(Muted);
                            x.Item().Text(c.Money(b.Amount)).SemiBold();
                        });
                });

                col.Item().Element(e => Section(e, c, c.T["Rep_Materials"], d.Materials.Count > 0, d.Materials.Count <= 12, x => Table(x, c,
                    [c.T["Col_Item"], c.T["Col_Unit"], c.T["Rep_Col_IssuedQty"], c.T["Rep_Col_IssuedCost"], c.T["Col_OnHand"], c.T["Col_StockValue"]],
                    [2f, 0.7f, 0.9f, 1f, 0.9f, 1f],
                    d.Materials.Select(r => new[]
                    {
                        r.IsLowStock ? "! " + r.Name : r.Name, r.Unit ?? "", c.Number(r.IssuedQuantity),
                        c.Number(r.IssuedCost), c.Number(r.OnHand), c.Number(r.StockValue)
                    }).ToList(),
                    [false, false, true, true, true, true])));

                col.Item().Element(e => Section(e, c, c.T["Rep_ExpensesByCategory"], d.ExpenseCategories.Count > 0, true, x => Table(x, c,
                    [c.T["Col_Category"], c.T["Rep_Col_Count"], c.T["Col_Amount"]],
                    [2.4f, 0.8f, 1.2f],
                    d.ExpenseCategories.Select(r => new[]
                    {
                        c.T["Cat_" + r.Category], r.Count.ToString(), c.Number(r.Amount)
                    }).ToList(),
                    [false, true, true])));

                col.Item().Element(e => Section(e, c, c.T["Rep_Statuses"], d.Statuses.Any(s => s.Count > 0), true, x => Table(x, c,
                    [c.T["Col_Status"], c.T["Col_Cases"], c.T["Rep_Col_Value"]],
                    [2.4f, 0.8f, 1.2f],
                    d.Statuses.Where(s => s.Count > 0).Select(s => new[]
                    {
                        c.T["Status_" + s.Status], s.Count.ToString(), c.Number(s.Value)
                    }).ToList(),
                    [false, true, true])));

                if (d.ProfitAvailable)
                    col.Item().Text(c.T["Rep_DoubleCountNote"]).FontSize(c.BaseSize - 2).FontColor(Muted);
            });
            Footer(page, c);
        }));

    private static void Totals(IContainer e, DocContext c, ReportData d)
    {
        var rows = new List<(string Label, string Value)>
        {
            (c.T["Rep_Card_Billed"], c.Money(d.Billed)),
            (c.T["Rep_Card_Collected"], c.Money(d.Collected)),
            (c.T["Rep_Card_Expenses"], c.Money(d.Expenses)),
            (c.T["Rep_Card_MaterialCost"], c.Money(d.MaterialCost))
        };
        if (d.ProfitAvailable) rows.Add((c.T["Rep_Card_Profit"], c.Money(d.Profit)));
        rows.Add((c.T["Card_Outstanding"], c.Money(d.Outstanding)));
        rows.Add((c.T["Rep_Card_OpenInvoices"], d.OpenInvoiceCount.ToString()));
        rows.Add((c.T["Card_StockValue"], c.Money(d.Inventory.StockValue)));

        e.Table(t =>
        {
            t.ColumnsDefinition(cd => { cd.RelativeColumn(); cd.RelativeColumn(); cd.RelativeColumn(); cd.RelativeColumn(); });
            foreach (var (label, value) in rows)
                t.Cell().Background(Soft).Border(0.5f).BorderColor(Line).Padding(6).Column(x =>
                {
                    x.Item().Text(label).FontSize(c.BaseSize - 2).FontColor(Muted);
                    x.Item().Text(value).Bold().FontSize(c.BaseSize + 2);
                });
        });
    }

    /// <summary>
    /// A section title with its table. Small sections are kept on one page (ShowEntire) so a heading never
    /// sits alone at the bottom of a page; long tables split normally and repeat their header.
    /// </summary>
    private static void Section(IContainer e, DocContext c, string title, bool hasRows, bool keepTogether, Action<IContainer> body)
    {
        if (keepTogether) e = e.ShowEntire();
        e.Column(col =>
        {
            col.Item().Text(title).SemiBold().FontSize(c.BaseSize + 1).FontColor(Gold);
            col.Item().PaddingTop(3).Element(x =>
            {
                if (hasRows) body(x);
                else x.Text(c.T["Rep_NoData"]).FontColor(Muted);
            });
        });
    }

    private static void Table(IContainer e, DocContext c, string[] headers, float[] widths,
        IReadOnlyList<string[]> rows, bool[] alignEnd)
        => e.Table(t =>
        {
            t.ColumnsDefinition(cd =>
            {
                for (var i = 0; i < widths.Length; i++) cd.RelativeColumn(widths[i]);
            });
            t.Header(h =>
            {
                for (var i = 0; i < headers.Length; i++)
                {
                    var cell = h.Cell().Element(HeaderCell);
                    cell = alignEnd[i] ? cell.AlignRight() : cell;
                    cell.Text(headers[i]);
                }
            });
            foreach (var row in rows)
                for (var i = 0; i < row.Length && i < headers.Length; i++)
                {
                    var cell = t.Cell().Element(BodyCell);
                    cell = alignEnd[i] ? cell.AlignRight() : cell;
                    cell.Text(row[i]);
                }
        });
}
