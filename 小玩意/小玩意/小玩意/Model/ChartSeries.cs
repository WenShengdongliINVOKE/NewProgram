using CommunityToolkit.Mvvm.ComponentModel;
using SkiaSharp;

namespace 小玩意.Model
{
    /// <summary>
    /// 平面上的一个点。
    /// 作用：图表的最小数据单元，只存坐标，不带任何界面属性。
    /// 目的：十万级数据量下，每个点都做成引用类型会额外产生十万个头开销和 GC 压力；
    ///      用结构体连续存放在数组里，渲染时遍历没有指针追逐，坐标换算也更快。
    /// 说明：字段用 float 而不是 double——屏幕坐标本身只有几像素精度，
    ///      double 的计算优势体现不出来，内存却翻倍（十万点差 800KB）。
    /// </summary>
    public struct Point2
    {
        public float X;
        public float Y;

        public Point2(float x, float y)
        {
            X = x;
            Y = y;
        }
    }

    /// <summary>
    /// 图表中的一个数据序列。
    /// 作用：把一组同色点、名称和显示开关绑在一起。
    /// 目的：多序列同图是这张表的核心——多条曲线叠在一起时，颜色是区分它们最直接的手段。
    ///      把颜色与点集放在同一对象里，渲染时按序列整笔绘制（一次 DrawPoints 画完一组），
    ///      比逐点设置颜色快一个量级。
    /// </summary>
    public sealed class ChartSeries : ObservableObject
    {
        /// <summary>序列名称，显示在图例里</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>该序列所有点使用的颜色</summary>
        public SKColor Color { get; init; }

        /// <summary>点集，要求按 X 递增排列（绘制时按顺序连线）</summary>
        public Point2[] Points { get; init; } = Array.Empty<Point2>();

        /// <summary>点数，直接取数组长度</summary>
        public int Count => Points.Length;

        /// <summary>颜色的十六进制表示，供界面上的色块绑定</summary>
        public string ColorHex => $"#{Color.Red:X2}{Color.Green:X2}{Color.Blue:X2}";

        private bool _isVisible = true;

        /// <summary>
        /// 是否显示该序列。
        /// 作用：图例里勾选/取消后立即从画面中增删这条曲线。
        /// 目的：十万点、四条线叠在一起时很难看清单条走势，
        ///      能单独关掉其余序列是读图的基本操作。
        /// </summary>
        public bool IsVisible
        {
            get => _isVisible;
            set => SetProperty(ref _isVisible, value);
        }
    }
}
