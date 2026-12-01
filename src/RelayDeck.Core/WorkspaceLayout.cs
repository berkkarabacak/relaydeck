namespace RelayDeck.Core;

public enum WorkspaceLayout
{
    OneByOne = 0,
    OneByTwo = 1,
    TwoByOne = 2,
    TwoByTwo = 3,
    TwoByThree = 4,
    ThreeByThree = 5,
}

public readonly record struct LayoutDimensions(int Rows, int Columns)
{
    public int Capacity => Rows * Columns;
}

public static class WorkspaceLayoutExtensions
{
    public static LayoutDimensions Dimensions(this WorkspaceLayout layout) => layout switch
    {
        WorkspaceLayout.OneByOne => new LayoutDimensions(1, 1),
        WorkspaceLayout.OneByTwo => new LayoutDimensions(1, 2),
        WorkspaceLayout.TwoByOne => new LayoutDimensions(2, 1),
        WorkspaceLayout.TwoByTwo => new LayoutDimensions(2, 2),
        WorkspaceLayout.TwoByThree => new LayoutDimensions(2, 3),
        WorkspaceLayout.ThreeByThree => new LayoutDimensions(3, 3),
        _ => throw new ArgumentOutOfRangeException(nameof(layout)),
    };
}
