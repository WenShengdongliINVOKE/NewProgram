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
        /// 作用：生成四条形态各异的曲线，模拟一台设备的联动运行记录。
        /// 目的：纯正弦波看起来像信号发生器输出，不像现场采到的数据；
        ///      真实的运行曲线有上升段、平台期、突变和回落，还夹着测量噪声。
        ///      四条线分别对应温度、压力、流量、转速，便于用同一张图判断
        ///      各参数之间是否同步变化。
        /// 说明：总点数固定为十万，按比例分配；X 为采样点序号（代表时间）。
        /// </summary>
        private void Regenerate()
        {
            Stopwatch sw = Stopwatch.StartNew();

            // 整除会有余数（100000 % 4 = 0），这里仍做兜底，避免以后改总数时丢点
            int perSeries = TotalPointBudget / 4;
            int remainder = TotalPointBudget % 4;

            var generated = new List<ChartSeries>
            {
                CreateTemperature(perSeries + remainder),
                CreatePressure(perSeries),
                CreateFlow(perSeries),
                CreateSpeed(perSeries)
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
        /// 温度曲线：冷启动上升 → 长时间保温 → 末段轻微回落。
        /// 作用：用分段线性 + 平滑过渡还原一条典型的温控记录。
        /// 目的：这种"爬坡—平台—回落"的形状是现场最容易辨认的，
        ///      一眼就能看出设备处于哪个阶段，比均匀波动更有信息量。
        /// </summary>
        private static ChartSeries CreateTemperature(int count)
        {
            var points = new Point2[count];

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)count;

                float y;
                if (t < 0.28f)
                {
                    // 升温段：先快后慢，接近目标值时速率下降
                    float k = t / 0.28f;
                    y = 22f + 62f * (1f - MathF.Pow(1f - k, 2.2f));
                }
                else if (t < 0.82f)
                {
                    // 保温段：围绕 84 小幅波动
                    y = 84f + MathF.Sin(i * 0.004f) * 1.2f;
                }
                else
                {
                    // 回落段
                    float k = (t - 0.82f) / 0.18f;
                    y = 84f - 18f * k;
                }

                points[i] = new Point2(i, y + (Random.Shared.NextSingle() - 0.5f) * 0.7f);
            }

            return new ChartSeries
            {
                Name = "温度",
                Color = new SKColor(0xDC, 0x26, 0x26),
                Points = points
            };
        }

        /// <summary>
        /// 压力曲线：阶梯式升压。
        /// 作用：每到一个台阶就稳定一段时间，再跳到下一个台阶。
        /// 目的：阶梯形状与温度的平滑曲线形成对比，
        ///      用来检验图表能否同时表达"连续变化"与"突变"两种数据特征。
        /// </summary>
        private static ChartSeries CreatePressure(int count)
        {
            var points = new Point2[count];

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)count;

                // 六个台阶，每级升 14 左右
                int step = Math.Min((int)(t * 6f), 5);
                float y = 12f + step * 14f;

                points[i] = new Point2(i, y + (Random.Shared.NextSingle() - 0.5f) * 1.6f);
            }

            return new ChartSeries
            {
                Name = "压力",
                Color = new SKColor(0x25, 0x63, 0xEB),
                Points = points
            };
        }

        /// <summary>
        /// 流量曲线：随机游走 + 均值回归。
        /// 作用：每一步在上一步基础上随机偏移，同时被拉回基准值附近。
        /// 目的：真实流量既不会恒定也不该无限漂移，这种"抖动但围绕某个值"的形态
        ///      是现场仪表最常见的读数表现。
        /// </summary>
        private static ChartSeries CreateFlow(int count)
        {
            var points = new Point2[count];

            const float baseline = 48f;
            float current = baseline;

            for (int i = 0; i < count; i++)
            {
                // 随机步进 + 回归项：偏离基准越远，回拉越强
                current += (Random.Shared.NextSingle() - 0.5f) * 0.9f;
                current += (baseline - current) * 0.0008f;

                points[i] = new Point2(i, current);
            }

            return new ChartSeries
            {
                Name = "流量",
                Color = new SKColor(0x16, 0xA3, 0x4A),
                Points = points
            };
        }

        /// <summary>
        /// 转速曲线：多次平滑加减速。
        /// 作用：用多段 S 形过渡串起"加速—匀速—减速"的过程。
        /// 目的：转速不可能瞬间跳变，S 形过渡比直线更接近真实伺服或电机的响应，
        ///      同时这条线会覆盖很宽的纵向范围，用来检验刻度跨度较大时的可读性。
        /// </summary>
        private static ChartSeries CreateSpeed(int count)
        {
            var points = new Point2[count];

            // 每段的目标值，形成 0 → 95 → 30 → 80 → 10 的往复
            float[] targets = { 0f, 95f, 30f, 80f, 10f };
            int segments = targets.Length - 1;

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)count;
                float scaled = t * segments;
                int seg = Math.Min((int)scaled, segments - 1);
                float local = scaled - seg;

                // smoothstep 让段与段之间平滑衔接，而不是硬折角
                float eased = local * local * (3f - 2f * local);

                float y = targets[seg] + (targets[seg + 1] - targets[seg]) * eased;

                points[i] = new Point2(i, y + (Random.Shared.NextSingle() - 0.5f) * 1.2f);
            }

            return new ChartSeries
            {
                Name = "转速",
                Color = new SKColor(0xEA, 0x58, 0x0C),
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
        /// 说明：边界用 Math.Clamp 夹住，而不是超限就 return。
        ///      旧写法有两个问题：一是到了极限整个方法直接退出，滚轮表现为"滚了没反应"；
        ///      二是拉框放大（ZoomTo）没有下限，可以框出比旧下限更小的区域，
        ///      一旦进入那种状态，之后无论放大还是缩小都会被判定超限，视图彻底卡死。
        ///      现在的下限取「每条曲线只剩几个采样点」的量级，比拉框能达到的更小，
        ///      因此从任何状态都能继续缩放。
        /// </summary>
        /// <param name="anchorX">锚点的数据 X 坐标</param>
        /// <param name="anchorY">锚点的数据 Y 坐标</param>
        /// <param name="factor">缩放系数，大于 1 为放大</param>
        public void ZoomAt(float anchorX, float anchorY, float factor)
        {
            float currentWidth = ViewXMax - ViewXMin;
            float currentHeight = ViewYMax - ViewYMin;

            if (currentWidth <= 0 || currentHeight <= 0) return;

            float dataWidth = _dataXMax - _dataXMin;
            float dataHeight = _dataYMax - _dataYMin;

            float minWidth = dataWidth / 100_000f;
            float minHeight = dataHeight / 100_000f;

            // 夹住而不是退出：到边界时只停住超限的方向，另一个方向仍可继续缩放
            float newWidth = Math.Clamp(currentWidth / factor, minWidth, dataWidth);
            float newHeight = Math.Clamp(currentHeight / factor, minHeight, dataHeight);

            // 范围没有实际变化说明已经顶到上下界，不必重绘
            if (MathF.Abs(newWidth - currentWidth) < 1e-6f &&
                MathF.Abs(newHeight - currentHeight) < 1e-6f)
            {
                return;
            }

            // 保持锚点在视图中的相对位置不变
            float ratioX = (anchorX - ViewXMin) / currentWidth;
            float ratioY = (anchorY - ViewYMin) / currentHeight;

            ViewXMin = anchorX - newWidth * ratioX;
            ViewXMax = ViewXMin + newWidth;

            ViewYMin = anchorY - newHeight * ratioY;
            ViewYMax = ViewYMin + newHeight;

            ClampToData();
            RaiseViewChanged();
        }

        /// <summary>
        /// 缩放到指定数据范围。
        /// 作用：把视图直接设为给定矩形，用于"拉框放大"——框住哪块就放大到哪块。
        /// 目的：框选放大比滚轮更精准，尤其是想看某个尖峰或某段平台期的局部细节时，
        ///      滚轮要反复微调，框一下就能到位。
        /// 说明：调用方传入的两个角可能是任意顺序（从右下往左上拉框），这里先归一化；
        ///      范围过小（几乎框成一条线）时直接忽略，否则会把视图压成无效值。
        /// </summary>
        /// <param name="x1">框选一角的 X</param>
        /// <param name="y1">框选一角的 Y</param>
        /// <param name="x2">框选另一角的 X</param>
        /// <param name="y2">框选另一角的 Y</param>
        public void ZoomTo(float x1, float y1, float x2, float y2)
        {
            float xMin = MathF.Min(x1, x2);
            float xMax = MathF.Max(x1, x2);
            float yMin = MathF.Min(y1, y2);
            float yMax = MathF.Max(y1, y2);

            if (xMax - xMin <= 0.001f || yMax - yMin <= 0.001f) return;

            // 不放大到比全量更宽的范围（拉框比当前视图还大时等价于缩小）
            if (xMax - xMin > _dataXMax - _dataXMin || yMax - yMin > _dataYMax - _dataYMin) return;

            ViewXMin = xMin;
            ViewXMax = xMax;
            ViewYMin = yMin;
            ViewYMax = yMax;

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
