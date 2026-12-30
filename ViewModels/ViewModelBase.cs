using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace NetSpez.ViewModels;

// Base class for all view models. It implements INotifyPropertyChanged,
// which is how Avalonia knows when to refresh a bound value on screen.
public abstract class ViewModelBase : INotifyPropertyChanged
{
    // Avalonia subscribes to this event for every binding it creates.
    // When it fires, the bound control re-reads the property's value.
    public event PropertyChangedEventHandler? PropertyChanged;

    // Helper that sets a backing field and notifies the UI, but only when the
    // value actually changed. This avoids useless redraws every refresh cycle.
    // Parameters:
    //   field        - reference to the private backing field to update.
    //   value        - the new value.
    //   propertyName - filled in automatically by the compiler (CallerMemberName).
    // Returns true when the value changed, so the caller can run extra logic.
    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        RaisePropertyChanged(propertyName);
        return true;
    }

    // Raises PropertyChanged for the given property name. Call this when a
    // property's result depends on other data, even if no backing field was set
    // directly. The name is filled in automatically when omitted.
    protected void RaisePropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

// ============================================================
// MIT License | NetSpez
// Development: Speeziq & neyvex
// ============================================================
