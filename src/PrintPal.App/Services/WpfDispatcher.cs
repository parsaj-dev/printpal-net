using System.Windows;
using System.Windows.Threading;
using PrintPal.Presentation.Services;

namespace PrintPal.App.Services;

public sealed class WpfDispatcher : IDispatcher
{
    private readonly Dispatcher _dispatcher = Application.Current.Dispatcher;

    public void Post(Action action)
    {
        if (_dispatcher.CheckAccess()) action();
        else _dispatcher.BeginInvoke(action);
    }
}
