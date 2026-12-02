using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using 小玩意.Model;

namespace 小玩意.ViewModel
{
    /// <summary>
    /// 平面图表页的视图模型。
    /// 作用：生成多组模拟数据，并维护可视范围（缩放/平移）；真正的绘制在页面后台代码里完成。
    /// 目的：把"数据"和"怎么画"分开——坐标映射与 SkiaSharp 绘制属于渲染细节，
    ///      混进 ViewModel 会让数据层依赖具体绘图库，以后换渲染方案要动这里。
    /// 数据规模：四条曲线合计十万点，各自不同颜色。
    /// </summary>
    public class Chart2DViewModel : ObservableObject
    {
        /// <summary>点预算。十万级是本页的性能目标，改动它会直接影响缩放平移的流畅度。</summary>
        private const int TotalPointBudget = 100_000;

        public Chart2DViewModel()
        {
            RegenerateCommand = new RelayCommand(Regenerate);
            ResetViewCommand = new RelayCommand(ResetView);

            Regenerate();
        }

        #region 数据

        /// <summary>全部数据序列，图例直接绑定这个集合</summary>
        public ObservableCollection<ChartSeries> Series { get; } = new();

        private int _totalPoints;

        /// <summary>当前总点数</summary>
        public int TotalPoints
        {
            get => _totalPoints;
            private set
            {
                if (!SetProperty(ref _totalPoints, value)) return;
                OnPropertyChanged(nameof(TotalPointsText));
            }
        }

        /// <summary>总点数的显示文字，带千位分隔</summary>
        public string TotalPointsText => $"{TotalPoints:N0} 点";

        private string _statusText = "准备中…";

        /// <summary>底部状态文字</summary>
        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        public ICommand RegenerateCommand { get; }

        public ICommand ResetViewCommand { get; }

        /// <summary>
        /// 重新生成模拟数据。
        /// 作用：在二维平面上生成六组不同位置、不同离散度的散点。
        /// 目的：散点图看的是"分布"——哪里密、哪里疏、各组之间有没有分界。
        ///      六组点分布在平面的不同区域，靠颜色区分，正好检验十万点量级下
        ///      密集区的重叠程度与各组是否还能一眼分辨。
        /// 说明：总点数固定为十万，各组均分，
        ///      调整某一组时不会把整体性能基准带偏。
        /// </summary>
        private void Regenerate()
        {
            Stopwatch sw = Stopwatch.StartNew();

            // 整除会有余数（100000 % 6 = 4），把余数并入最后一组，
            // 否则总数永远差几个，状态栏显示的就不是整数万
            int perSeries = TotalPointBudget / 6;
            int remainder = TotalPointBudget % 6;

            var generated = new List<ChartSeries>
            {
                CreateCluster(perSeries, "组 A", new SKColor(0xFF, 0x4D, 0x6D), 32f, 68f, 9f, 6f),
                CreateCluster(perSeries, "组 B", new SKColor(0x4E, 0xA8, 0xFF), 74f, 30f, 7f, 11f),
                CreateCluster(perSeries, "组 C", new SKColor(0xFF, 0xC5, 0x3D), 50f, 82f, 12f, 5f),
                CreateCluster(perSeries, "组 D", new SKColor(0x52, 0xD2, 0x73), 22f, 26f, 8f, 14f),
                CreateCluster(perSeries, "组 E", new SKColor(0xB9, 0x8B, 0xFF), 86f, 72f, 6f, 16f),
                CreateCluster(perSeries + remainder, "组 F", new SKColor(0x4E, 0xD8, 0xD0), 58f, 48f, 14f, 9f)
            };

            Series.Clear();

            foreach (ChartSeries series in generated)
            {
                Series.Add(series);
            }

            TotalPoints = generated.Sum(s => s.Count);

            ComputeDataRange(generated);
            ResetView();

            StatusText = $"已生成 {TotalPoints:N0} 个点，共 {generated.Count} 组 · 耗时 {sw.ElapsedMilliseconds} ms";
        }

        /// <summary>
        /// 生成一簇散点。
        /// 作用：以给定中心为均值、按高斯分布撒点。
        /// 目的：真实测量数据总是围绕某个值聚集、边缘稀疏，
        ///      均匀分布看起来像一块色块，高斯分布才能体现"密度往中心递增"。
        /// 说明：X 与 Y 的离散度分别可控，用不同的横纵比例形成椭圆形分布，
        ///      比正圆更像真实数据（两个方向的相关性通常不一样）。
        /// </summary>
        /// <param name="count">点数</param>
        /// <param name="name">组名</param>
        /// <param name="color">点的颜色</param>
        /// <param name="centerX">簇中心 X</param>
        /// <param name="centerY">簇中心 Y</param>
        /// <param name="spreadX">X 方向离散度（标准差）</param>
        /// <param name="spreadY">Y 方向离散度（标准差）</param>
        private static ChartSeries CreateCluster(int count, string name, SKColor color,
                                                 float centerX, float centerY, float spreadX, float spreadY)
        {
            var points = new Point2[count];

            for (int i = 0; i < count; i++)
            {
                points[i] = new Point2(
                    centerX + NextGaussian() * spreadX,
                    centerY + NextGaussian() * spreadY);
            }

            return new ChartSeries
            {
                Name = name,
                Color = color,
                Points = points
            };
        }

        /// <summary>
        /// 标准正态分布随机数（Box-Muller）。
        /// 作用：让簇内的点围绕中心呈高斯分布，而不是均匀铺满一个矩形。
        /// 目的：均匀分布看不出"密度渐变"，高斯分布才能体现中心密、边缘疏。
        /// </summary>
        private static float NextGaussian()
        {
            double u1 = 1.0 - Random.Shared.NextDouble();
            double u2 = Random.Shared.NextDouble();

            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2));
        }

        #endregion

        #region 可视范围

        /// <summary>视图变化时通知界面重绘。渲染在页面后台代码里，这里只负责喊一声。</summary>
        public event EventHandler? ViewChanged;

        /// <summary>全量数据的 X 下限</summary>
        private float _dataXMin;

        /// <summary>全量数据的 X 上限</summary>
        private float _dataXMax = 1f;

        /// <summary>全量数据的 Y 下限</summary>
        private float _dataYMin = -1f;

        /// <summary>全量数据的 Y 上限</summary>
        private float _dataYMax = 1f;

        /// <summary>当前视图 X 下限</summary>
        public float ViewXMin { get; private set; }

        /// <summary>当前视图 X 上限</summary>
        public float ViewXMax { get; private set; } = 1f;

        /// <summary>当前视图 Y 下限</summary>
        public float ViewYMin { get; private set; } = -1f;

        /// <summary>当前视图 Y 上限</summary>
        public float ViewYMax { get; private set; } = 1f;

        /// <summary>视图范围的显示文字</summary>
        public string ViewText =>
            $"X {ViewXMin:F0} ~ {ViewXMax:F0} · Y {ViewYMin:F1} ~ {ViewYMax:F1}";

        /// <summary>
        /// 计算全量数据的坐标范围。
        /// 作用：得到 X 与 Y 的极值，供"重置视图"和 Y 轴留白使用。
        /// 目的：Y 轴如果固定成某个猜测区间，换一批数据就会出现曲线贴边或压成一条线；
        ///      按实际数据取范围，任何数据都能完整呈现。
        /// </summary>
        private void ComputeDataRange(List<ChartSeries> series)
        {
            if (series.Count == 0 || series[0].Count == 0) return;

            _dataXMin = float.MaxValue;
            _dataXMax = float.MinValue;
            _dataYMin = float.MaxValue;
            _dataYMax = float.MinValue;

            foreach (ChartSeries s in series)
            {
                foreach (Point2 p in s.Points)
                {
                    if (p.X < _dataXMin) _dataXMin = p.X;
                    if (p.X > _dataXMax) _dataXMax = p.X;
                    if (p.Y < _dataYMin) _dataYMin = p.Y;
                    if (p.Y > _dataYMax) _dataYMax = p.Y;
                }
            }

            // 上下各留 8% 余量，避免曲线正好压在边框上。
            // X 方向刻意不加余量：采样点从 0 开始，加了负余量会让轴刻度出现 -250 这类值，
            // 而"第 -250 个采样点"是没有意义的。
            float padding = (_dataYMax - _dataYMin) * 0.08f;
            _dataYMin -= padding;
            _dataYMax += padding;
        }

        /// <summary>把视图恢复到全量范围</summary>
        private void ResetView()
        {
            ViewXMin = _dataXMin;
            ViewXMax = _dataXMax;
            ViewYMin = _dataYMin;
            ViewYMax = _dataYMax;

            RaiseViewChanged();
        }

        /// <summary>
        /// 以指定数据坐标为中心缩放视图。
        /// 作用：鼠标指哪里就以哪里为锚点放大或缩小，该点的位置保持不动。
        /// 目的：以视图中心缩放时，想看的位置会跑出画面，需要反复拖动才能追回来；
        ///      锚定鼠标位置是图表缩放的通用做法。
        /// 说明：缩小到全量范围就不再继续，放大上限为原范围的 1/200，
        ///      再放大就只剩几个采样点，连线失去意义。
        /// </summary>
        /// <param name="anchorX">锚点的数据 X 坐标</param>
        /// <param name="anchorY">锚点的数据 Y 坐标</param>
        /// <param name="factor">缩放系数，大于 1 为放大</param>
        public void ZoomAt(float anchorX, float anchorY, float factor)
        {
            float newWidth = (ViewXMax - ViewXMin) / factor;
            float newHeight = (ViewYMax - ViewYMin) / factor;

            float minWidth = (_dataXMax - _dataXMin) / 200f;
            float minHeight = (_dataYMax - _dataYMin) / 200f;

            // 已到极限就不再缩放，否则会变成"滚了没反应"的错觉
            if (newWidth < minWidth || newHeight < minHeight) return;

            // 不允许缩得比全量还大
            if (newWidth > _dataXMax - _dataXMin || newHeight > _dataYMax - _dataYMin) return;

            // 保持锚点在视图中的相对位置不变
            float ratioX = (anchorX - ViewXMin) / (ViewXMax - ViewXMin);
            float ratioY = (anchorY - ViewYMin) / (ViewYMax - ViewYMin);

            ViewXMin = anchorX - newWidth * ratioX;
            ViewXMax = ViewXMin + newWidth;

            ViewYMin = anchorY - newHeight * ratioY;
            ViewYMax = ViewYMin + newHeight;

            ClampToData();
            RaiseViewChanged();
        }

        /// <summary>
        /// 平移视图。
        /// 作用：按数据坐标的增量整体移动可视窗口。
        /// 目的：放大后需要沿时间轴前后查看，拖拽是最自然的方式。
        /// </summary>
        /// <param name="deltaX">X 方向增量（数据坐标）</param>
        /// <param name="deltaY">Y 方向增量（数据坐标）</param>
        public void Pan(float deltaX, float deltaY)
        {
            ViewXMin += deltaX;
            ViewXMax += deltaX;
            ViewYMin += deltaY;
            ViewYMax += deltaY;

            ClampToData();
            RaiseViewChanged();
        }

        /// <summary>
        /// 把视图限制在数据范围内。
        /// 作用：平移或缩放时不越过全量数据的边界。
        /// 目的：允许拖到数据之外会看到大片空白，用户容易以为数据丢了；
        ///      限制在范围内，画面任何时刻都有内容。
        /// </summary>
        private void ClampToData()
        {
            float width = ViewXMax - ViewXMin;
            float height = ViewYMax - ViewYMin;

            if (ViewXMin < _dataXMin) ViewXMin = _dataXMin;
            if (ViewXMin + width > _dataXMax) ViewXMin = _dataXMax - width;

            if (ViewYMin < _dataYMin) ViewYMin = _dataYMin;
            if (ViewYMin + height > _dataYMax) ViewYMin = _dataYMax - height;

            ViewXMax = ViewXMin + width;
            ViewYMax = ViewYMin + height;
        }

        private void RaiseViewChanged()
        {
            OnPropertyChanged(nameof(ViewText));
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }

        #endregion
    }
}
