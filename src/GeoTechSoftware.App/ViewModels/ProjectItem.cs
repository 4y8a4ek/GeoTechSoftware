using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace GeoTechSoftware.App.ViewModels;

public partial class ProjectItem : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _type = "";
    [ObservableProperty] private string _icon = "▪";
    [ObservableProperty] private string _iconColor = "#0d99ff";
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private bool _isExpanded = true;
    [ObservableProperty] private bool _isSelected;

    public ObservableCollection<ProjectItem> Children { get; } = new();
    public object? Tag { get; set; }
    public bool HasChildren => Children.Count > 0;
}