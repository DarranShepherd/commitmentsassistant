using System.Windows;

namespace CommitmentsAssistant.App.Services;

/// <summary>Marshals work onto the WPF UI thread from background callbacks.</summary>
public sealed class UiThread
{
    public void Post(Action action)
    {
        var app = Application.Current;
        if (app is null) { action(); return; }
        app.Dispatcher.BeginInvoke(action);
    }

    public void Send(Action action)
    {
        var app = Application.Current;
        if (app is null) { action(); return; }
        if (app.Dispatcher.CheckAccess()) action();
        else app.Dispatcher.Invoke(action);
    }
}
