namespace ZwcadBatchPlot;

public sealed partial class SortOrderDialog : System.Windows.Window
{
    private readonly SortOrderControl _control;

    public SpatialOrder Order => _control.Order;
    public bool PickRequested => _control.PickRequested;
    public TitleBlockSortMode SortMode => _control.SortMode;

    public SortOrderDialog(SpatialOrder order, TitleBlockSortMode mode, bool picking)
    {
        InitializeComponent();
        _control = new SortOrderControl(order, mode, picking);
        _control.OkRequested += () => DialogResult = true;
        Content = _control;
    }
}
