using System.Collections.ObjectModel;
using CostCraft.Domain.Models;

namespace CostCraft.App.ViewModels;

public enum TreeNodeKind
{
    Project,
    SingleProject,
    UnitProject
}

public sealed class ProjectTreeNode
{
    public TreeNodeKind Kind { get; init; }
    public string Title { get; init; } = string.Empty;
    public decimal TotalCost { get; init; }
    public CostProject? Project { get; init; }
    public SingleProject? SingleProject { get; init; }
    public UnitProject? UnitProject { get; init; }
    public ObservableCollection<ProjectTreeNode> Children { get; } = new();

    public string DisplayAmount => $"{TotalCost:#,##0.00} 元";
}
