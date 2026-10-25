using AxisTune.App.Localization;
using AxisTune.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AxisTune.App.ViewModels;

/// <summary>One driver's status and its fixed official release page action.</summary>
public partial class DriverStatusViewModel : ObservableObject
{
    private readonly DriverKind _kind;
    private readonly Func<bool> _probe;
    private readonly Action<DriverKind> _openPage;
    private readonly string _descriptionKey;

    public string Name { get; }
    public string Description => Localizer.Instance.Get(_descriptionKey);

    [ObservableProperty] private bool isInstalled;
    [ObservableProperty] private string statusText = string.Empty;
    [ObservableProperty] private string statusColor = "#9AA0A6";
    public DriverStatusViewModel(
        DriverKind kind,
        string name,
        string descriptionKey,
        Func<bool> probe,
        Action<DriverKind>? openPage = null)
    {
        _kind = kind;
        _probe = probe;
        _openPage = openPage ?? DriverInstaller.OpenReleasesPage;
        _descriptionKey = descriptionKey;
        Name = name;
        Refresh();
    }

    public void Refresh()
    {
        IsInstalled = _probe();
        StatusText = Localizer.Instance.Get(IsInstalled ? "Drv_Installed" : "Drv_NotInstalled");
        StatusColor = IsInstalled ? "#34C759" : "#FF3B30";
    }

    public void RefreshLocalized()
    {
        Refresh();
        OnPropertyChanged(nameof(Description));
    }

    [RelayCommand]
    private void OpenPage() => _openPage(_kind);
}
