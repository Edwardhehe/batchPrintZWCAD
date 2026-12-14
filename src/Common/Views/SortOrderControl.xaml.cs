using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZwcadBatchPlot;

public sealed partial class SortOrderControl : UserControl
{
    public SpatialOrder Order { get; private set; }
    public bool PickRequested => ByPick.IsChecked == true;
    public TitleBlockSortMode SortMode => ByNumber.IsChecked == true
        ? TitleBlockSortMode.DrawingNumber : TitleBlockSortMode.Spatial;
    public event Action? OkRequested;

    public SortOrderControl(SpatialOrder order, TitleBlockSortMode mode, bool picking)
    {
        InitializeComponent();
        Order = order;
        (picking ? ByPick : mode == TitleBlockSortMode.DrawingNumber ? ByNumber : ByPosition).IsChecked = true;
        (order.HorizontalFirst ? (order.RightToLeft ? Left : Right) : (order.BottomToTop ? Up : Down)).IsChecked = true;
        foreach (var button in new[] { ByPick, ByPosition, ByNumber })
            button.Checked += (_, _) => UpdateMode();
        foreach (var button in new[] { Down, Up, Right, Left })
            button.Checked += (_, _) => UpdateDirections();
        Forward.Checked += (_, _) => UpdatePreview();
        Backward.Checked += (_, _) => UpdatePreview();
        UpdateMode();
        UpdateDirections();
    }

    private void UpdateMode()
    {
        NumberHint.Visibility = ByNumber.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PickPanel.Visibility = PickRequested ? Visibility.Visible : Visibility.Collapsed;
        DirectionPanel.Visibility = PickRequested ? Visibility.Collapsed : Visibility.Visible;
        Accept.Content = PickRequested ? "开始点选" : "确定";
    }

    private bool Columns => Right.IsChecked == true || Left.IsChecked == true;

    private void UpdateDirections()
    {
        SecondaryTitle.Text = Columns ? "第二步　选择列内排列方向" : "第二步　选择行内排列方向";
        Forward.Content = Columns ? "上 → 下" : "左 → 右";
        Backward.Content = Columns ? "下 → 上" : "右 → 左";
        var reverse = Columns ? Order.BottomToTop : Order.RightToLeft;
        (reverse ? Backward : Forward).IsChecked = true;
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        var reverse = Backward.IsChecked == true;
        Order = new SpatialOrder(Columns, Columns ? Left.IsChecked == true : reverse,
            Columns ? reverse : Up.IsChecked == true);
        Description.Text = Columns
            ? $"先按列（{Order.Horizontal}）\n列内{Order.Vertical}"
            : $"先按行（{Order.Vertical}）\n行内{Order.Horizontal}";

        // 预览与图纸清单使用同一个排序算法，坐标按 CAD 的 Y 轴向上生成。
        var jobs = Enumerable.Range(0, 6).Select(i => new PlotJob
        {
            MinX = i % 3, MaxX = i % 3 + 1, MinY = 1 - i / 3, MaxY = 2 - i / 3
        }).ToList();
        var sorted = SpatialSorter.Sort(jobs, Order);
        PreviewGrid.Children.Clear();
        foreach (var job in jobs)
        {
            var number = sorted.IndexOf(job) + 1;
            PreviewGrid.Children.Add(new Border
            {
                Margin = new Thickness(1),
                Background = number <= (Columns ? 2 : 3) ? Brushes.LightSteelBlue : Brushes.AliceBlue,
                Child = new TextBlock
                {
                    Text = number.ToString(), FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            });
        }
    }

    private void OnOkClick(object sender, RoutedEventArgs e) => OkRequested?.Invoke();
}
