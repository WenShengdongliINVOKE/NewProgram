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
        /// 作用：按固定总量生成四条不同频率、不同幅值的波形，各配一种颜色。
        /// 目的：四条曲线覆盖了"慢变趋势 + 中频波动 + 高频毛刺"三种形态，
        ///      用来验证多序列同图时能否靠颜色区分、以及密集区域是否还看得清。
        /// 说明：总点数固定为十万，每条曲线的点数按比例分配，
        ///      这样调整某一条时不会把整体性能基准带偏。
        /// </summary>
        private void Regenerate()
        {
            Stopwatch sw = Stopwatch.StartNew();

            int perSeries = TotalPointBudget / 4;

            var generated = new List<ChartSeries>
            {
                CreateWave(perSeries, "通道 A · 慢变", new SKColor(0xFF, 0x4D, 0x6D),
                           frequency: 0.00018f, amplitude: 70f, noise: 2.0f, phase: 0f),

                CreateWave(perSeries, "通道 B · 中频", new SKColor(0x4E, 0xA8, 0xFF),
                           frequency: 0.0012f, amplitude: 42f, noise: 1.2f, phase: 1.7f),

                CreateWave(perSeries, "通道 C · 高频", new SKColor(0xFF, 0xC5, 0x3D),
                           frequency: 0.0065f, amplitude: 22f, noise: 0.8f, phase: 3.3f),

                CreateWave(perSeries, "通道 D · 带毛刺", new SKColor(0x52, 0xD2, 0x73),
                           frequency: 0.0004f, amplitude: 55f, noise: 8.0f, phase: 5.1f)
            };

            Series.Clear();

            foreach (ChartSeries series in generated)
            {
                Series.Add(series);
            }

            TotalPoints = generated.Sum(s => s.Count);

            ComputeDataRange(generated);
            ResetView();

            StatusText = $"已生成 {TotalPoints:N0} 个点，共 {generated.Count} 条曲线 · 耗时 {sw.ElapsedMilliseconds} ms";
        }

        /// <summary>
        /// 生成一条波形曲线。
        /// 作用：主频正弦叠加三次谐波，再混入随机噪声。
        /// 目的：纯正弦看起来太"教科书"，而现场数据总是带毛刺；
        ///      叠一层高频谐波和噪声，能更真实地检验密集点的绘制效果。
        /// </summary>
        /// <param name="count">点数</param>
        /// <param name="name">序列名</param>
        /// <param name="color">曲线颜色</param>
        /// <param name="frequency">主频（每采样点的弧度增量）</param>
        /// <param name="amplitude">主振幅</param>
        /// <param name="noise">噪声幅度</param>
        /// <param name="phase">初相位，用于错开各条曲线的波峰</param>
        private static ChartSeries CreateWave(int count, string name, SKColor color,
                                              float frequency, float amplitude, float noise, float phase)
        {
            var points = new Point2[count];

            for (int i = 0; i < count; i++)
            {
                float y = amplitude * MathF.Sin(i * frequency + phase)
                        + amplitude * 0.28f * MathF.Sin(i * frequency * 3.7f + phase)
                        + (Random.Shared.NextSingle() - 0.5f) * noise;

                points[i] = new Point2(i, y);
            }

            return new ChartSeries
            {
                Name = name,
                Color = color,
                Points = points
            };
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
