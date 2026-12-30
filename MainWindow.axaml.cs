using System.ComponentModel;
using Avalonia.Controls;
using NetSpez.Models;
using NetSpez.ViewModels;

namespace NetSpez;

// Code-behind of the main window. It connects the view model to the custom map control.
// The table and the details panel are handled by data binding in XAML. This file only
// does what binding cannot: passing data to the map and passing map clicks back to the view model.
public partial class MainWindow : Window
{
    // The view model currently attached to this window.
    private MainViewModel? _vm;

    // Builds the UI from MainWindow.axaml and wires the map's click event.
    public MainWindow()
    {
        InitializeComponent();

        Map.NodeClicked += OnMapNodeClicked;
        DataContextChanged += OnDataContextChanged;
        Closed += OnClosed;
    }

    // Runs when the DataContext is set or replaced. It unsubscribes from the previous view model,
    // subscribes to the new one, and immediately gives the map the current data and selection.
    // Parameters:
    //   sender - the window (not used).
    //   e      - empty event arguments.
    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm != null)
        {
            _vm.Refreshed -= OnRefreshed;
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _vm = DataContext as MainViewModel;

        if (_vm != null)
        {
            _vm.Refreshed += OnRefreshed;
            _vm.PropertyChanged += OnViewModelPropertyChanged;
            Map.Update(_vm.Connections);
            Map.Selected = _vm.Selected;
        }
    }

    // Runs after every successful refresh of the view model. Sends the newest connection
    // list to the map so the drawing matches the table.
    // Parameters:
    //   sender - the view model (not used).
    //   e      - empty event arguments.
    private void OnRefreshed(object? sender, EventArgs e)
    {
        if (_vm != null)
            Map.Update(_vm.Connections);
    }

    // Runs when a property of the view model changes. When the selected connection changes
    // (for example, the user clicked a row in the table), the map highlights the same node.
    // Parameters:
    //   sender - the view model (not used).
    //   e      - the name of the property that changed.
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Selected) && _vm != null)
            Map.Selected = _vm.Selected;
    }

    // Runs when the user clicks a node on the map (or the empty background, which sends null).
    // It forwards the selection to the view model, which updates the details panel and the table.
    // Parameters:
    //   sender - the map control (not used).
    //   item   - the connection that was clicked, or null for a click on empty space.
    private void OnMapNodeClicked(object? sender, ConnectionInfo? item)
    {
        if (_vm != null)
            _vm.Selected = item;
    }

    // Runs when the window closes. Disposing the view model stops the timer and cancels
    // any background lookups, so the app exits cleanly.
    // Parameters:
    //   sender - the window (not used).
    //   e      - empty event arguments.
    private void OnClosed(object? sender, EventArgs e) => _vm?.Dispose();
}

// ============================================================
// MIT License | NetSpez
// Development: Speeziq & neyvex
// ============================================================
