using System.Collections.ObjectModel;
using System.ComponentModel;
using CostCraft.Domain.Models;

namespace CostCraft.App.ViewModels;

/// <summary>
/// 分部分项左侧“分部工程”导航树节点。
/// </summary>
public sealed class SectionTreeNode : INotifyPropertyChanged
{
    private bool _isExpanded = true;
    private bool _isSelected;

    public bool IsRoot { get; init; }
    public BoqItem? SectionItem { get; init; }
    public string DisplayTitle { get; init; } = string.Empty;
    public int ItemCount { get; init; }
    public decimal TotalPrice { get; init; }
    public ObservableCollection<SectionTreeNode> Children { get; } = new();

    public string SummaryLabel => IsRoot
        ? $"({ItemCount}项)"
        : $"({ItemCount})";

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded != value)
            {
                _isExpanded = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
            }
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
