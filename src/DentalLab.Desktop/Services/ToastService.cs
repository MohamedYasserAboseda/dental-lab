using System.Collections.ObjectModel;
using System.Windows.Threading;

namespace DentalLab.Desktop.Services;

public enum ToastKind
{
    Success,
    Info,
    Error
}

public sealed class ToastItem
{
    public required string Message { get; init; }
    public required ToastKind Kind { get; init; }
    public bool IsSuccess => Kind == ToastKind.Success;
    public bool IsError => Kind == ToastKind.Error;

    // Segoe MDL2 Assets glyphs: checkmark, error badge, info.
    public string Glyph => Kind switch
    {
        ToastKind.Success => "\uE73E",
        ToastKind.Error => "\uEA39",
        _ => "\uE946"
    };
}

/// <summary>
/// Transient popup notifications. MainWindow hosts them in a bottom overlay; every call must
/// happen on the UI thread (view-model commands already run there).
/// </summary>
public sealed class ToastService
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(4);

    public ObservableCollection<ToastItem> Toasts { get; } = [];

    public void Success(string message) => Add(message, ToastKind.Success);
    public void Info(string message) => Add(message, ToastKind.Info);
    public void Error(string message) => Add(message, ToastKind.Error);

    private void Add(string message, ToastKind kind)
    {
        var item = new ToastItem { Message = message, Kind = kind };
        Toasts.Add(item);
        var timer = new DispatcherTimer { Interval = Lifetime };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Toasts.Remove(item);
        };
        timer.Start();
    }
}
