using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using UChat.Desktop.Services;
using UChat.Desktop.ViewModels;
using UChat.Desktop.Views;

namespace UChat.Desktop;

/// <summary>Application coordinator: switches views and connects presentation events to the view model.</summary>
public sealed class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel = new(new UChatApiClient());
    private MessengerView? _messengerView;
    private PropertyChangedEventHandler? _messengerBindingHandler;

    public MainWindow()
    {
        Title = "uchat"; Width = 1120; Height = 740; MinWidth = 800; MinHeight = 550;
        Background = new SolidColorBrush(Color.Parse("#0D1118")); WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _viewModel.Authenticated += ShowMessengerView;
        _viewModel.LoggedOut += ShowAuthView;
        ShowAuthView();
        Closed += (_, _) => { DetachMessengerEvents(); _viewModel.Dispose(); };
    }

    private AuthView CreateAuthView()
    {
        var view = new AuthView(_viewModel.AuthenticateAsync);
        view.Authenticated += session => _ = _viewModel.OpenMessengerAsync(session);
        return view;
    }

    private void ShowAuthView()
    {
        DetachMessengerEvents();
        _messengerView = null;
        Content = CreateAuthView();
    }

    private void ShowMessengerView()
    {
        DetachMessengerEvents();
        var view = new MessengerView(_viewModel.Username, _viewModel.ServerAddress);
        view.PeerSelected += peer => _ = _viewModel.SelectPeerAsync(peer);
        view.SendRequested += _viewModel.SendMessageAsync;
        view.LogoutRequested += () => _ = _viewModel.SignOutAsync();

        _messengerBindingHandler = (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.Users)) view.SetUsers(_viewModel.Users);
            else if (e.PropertyName == nameof(MainWindowViewModel.CurrentPeer)) view.SelectPeer(_viewModel.CurrentPeer, notify: false);
            else if (e.PropertyName == nameof(MainWindowViewModel.Messages)) view.SetHistory(_viewModel.Messages, _viewModel.Username);
            else if (e.PropertyName is nameof(MainWindowViewModel.Status) or nameof(MainWindowViewModel.Connected))
                view.SetStatus(_viewModel.Status, _viewModel.Connected);
        };

        _viewModel.PropertyChanged += _messengerBindingHandler;
        _messengerView = view;
        Content = view;
    }

    private void DetachMessengerEvents()
    {
        if (_messengerBindingHandler is not null)
        {
            _viewModel.PropertyChanged -= _messengerBindingHandler;
            _messengerBindingHandler = null;
        }
    }
}