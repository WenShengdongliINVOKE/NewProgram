using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using 小玩意.Model;
using 小玩意.ViewModel;

namespace 小玩意
{
    /// <summary>
    /// 平面数据图表页。
    /// 作用：把 Chart2DViewModel 里的多组散点绘制到画布，并处理缩放与平移。
    /// 目的：十万级数据点不能用 WPF 的形状对象来画——每个点一个 Ellipse 意味着十万个
    ///      可视元素，内存和布局开销都撑不住。这里改用 SkiaSharp 的批量 DrawPoints，
    ///      一组点一次调用画完，十万点仍在毫秒级。
    /// 坐标：X 轴为采样点序号，Y 轴为数值；映射关系由视图模型给出的可视范围决定。
    /// </summary>
    public partial class Chart2D : Page
    {
        /// <summary>绘图区四周留白：左侧留给 Y 轴刻度文字，底部留给 X 轴刻度</summary>
        private const float MarginLeft = 72f;
        private const float MarginRight = 24f;
        private const float MarginTop = 24f;
        private const float MarginBottom = 44f;

        private readonly Chart2DViewModel _viewModel;

        /// <summary>上一次绘制时的绘图区，鼠标换算数据坐标时要用，必须与绘制保持同步</summary>
        private SKRect _plotRect;

        /// <summary>屏幕坐标转数据坐标用的引用，避免每次换算都重新取</summary>
        private bool _isDragging;

        /// <summary>上一次鼠标位置，用于计算拖动增量</summary>
        private Point _lastMouse;

        public Chart2D()
        {
            InitializeComponent();

            _viewModel = new Chart2DViewModel();
            DataContext = _viewModel;

            // 作用：视图一变就重绘。
            // 目的：SKElement 是即时模式控件，不会自己感知数据变化，
            //      不主动 InvalidateVisual 的话滚轮和拖动画面完全不动。
            _viewModel.ViewChanged += (_, _) => Surface.InvalidateVisual();
        }

        #region 绘制

        private void OnPaintSurface(object sender, SKPaintSurfaceEventArgs e)
        {
            RenderFrame(e.Surface.Canvas, e.Info.Width, e.Info.Height);
        }

        /// <summary>
        /// 把当前数据渲染到指定画布。
        /// 作用：清屏 → 画网格与坐标轴刻度 → 按序列画折线。
        /// 目的：与控件解耦后，同一套逻辑既能画到屏幕，也能离屏渲染成图片用于验证或导出。
        /// </summary>
        public void RenderFrame(SKCanvas canvas, int width, int height)
        {
            canvas.Clear(SKColors.White);

            if (width <= 1 || height <= 1) return;

            _plotRect = new SKRect(
                MarginLeft,
                MarginTop,
                width - MarginRight,
                height - MarginBottom);

            if (_plotRect.Width <= 10 || _plotRect.Height <= 10) return;

            float viewWidth = _viewModel.ViewXMax - _viewModel.ViewXMin;
            float viewHeight = _viewModel.ViewYMax - _viewModel.ViewYMin;

            // 视图宽高为 0 说明数据还没准备好，画网格没有意义
            if (viewWidth <= 0 || viewHeight <= 0) return;

            DrawGrid(canvas, viewWidth, viewHeight);
            DrawSeries(canvas);
            DrawOverlay(canvas, width, height);
        }

        /// <summary>
        /// 画网格与坐标轴刻度。
        /// 作用：按固定的分割数画横纵网格线，并在边缘标注数值。
        /// 目的：没有刻度就只能看出曲线"有起伏"，无法读出具体数值与变化幅度。
        /// </summary>
        private void DrawGrid(SKCanvas canvas, float viewWidth, float viewHeight)
        {
            using var gridPaint = new SKPaint
            {
                Color = new SKColor(0xEE, 0xF0, 0xF3),
                StrokeWidth = 1f,
                IsAntialias = false,
                Style = SKPaintStyle.Stroke
            };

            using var axisPaint = new SKPaint
            {
                Color = new SKColor(0xD1, 0xD5, 0xDB),
                StrokeWidth = 1f,
                IsAntialias = false,
                Style = SKPaintStyle.Stroke
            };

            using var textPaint = new SKPaint
            {
                Color = new SKColor(0x6B, 0x72, 0x80),
                TextSize = 12f,
                IsAntialias = true,
                Typeface = SKTypeface.FromFamilyName("Microsoft YaHei")
            };

            const int yDivisions = 6;
            const int xDivisions = 8;

            // 横向网格 + Y 轴刻度
            for (int i = 0; i <= yDivisions; i++)
            {
                float ratio = i / (float)yDivisions;
                float y = _plotRect.Bottom - ratio * _plotRect.Height;

                canvas.DrawLine(_plotRect.Left, y, _plotRect.Right, y, gridPaint);

                float value = _viewModel.ViewYMin + ratio * viewHeight;
                string label = FormatTick(value, viewHeight);

                // 右对齐到绘图区左侧，留 8px 间隙
                float textWidth = textPaint.MeasureText(label);
                canvas.DrawText(label, _plotRect.Left - 8 - textWidth, y + 4, textPaint);
            }

            // 纵向网格 + X 轴刻度
            for (int i = 0; i <= xDivisions; i++)
            {
                float ratio = i / (float)xDivisions;
                float x = _plotRect.Left + ratio * _plotRect.Width;

                canvas.DrawLine(x, _plotRect.Top, x, _plotRect.Bottom, gridPaint);

                float value = _viewModel.ViewXMin + ratio * viewWidth;
                string label = FormatTick(value, viewWidth);

                // 居中对齐到刻度线，末位略微右移防裁切
                float textWidth = textPaint.MeasureText(label);
                float textX = Math.Clamp(x - textWidth / 2, _plotRect.Left, _plotRect.Right - textWidth);

                canvas.DrawText(label, textX, _plotRect.Bottom + 18, textPaint);
            }

            // 绘图区边框：让数据区域的边界更明确
            canvas.DrawRect(_plotRect, axisPaint);
        }

        /// <summary>
        /// 按序列画折线。
        /// 作用：先把每条曲线的点按屏幕像素列聚合，再连成折线。
        /// 目的：十万点铺在一千多像素宽里，平均每个像素列压着二十多个点，
        ///      直接连线会让线条被反复覆盖、粗成一片色带，看起来像填充块而不是折线。
        ///      按列只保留该列的最高点和最低点，绘制量降到两千次左右，
        ///      既保住尖峰不丢，又让线条保持清晰。
        /// </summary>
        private void DrawSeries(SKCanvas canvas)
        {
            float viewWidth = _viewModel.ViewXMax - _viewModel.ViewXMin;
            float viewHeight = _viewModel.ViewYMax - _viewModel.ViewYMin;

            foreach (ChartSeries series in _viewModel.Series)
            {
                if (!series.IsVisible || series.Count == 0) continue;

                using SKPath path = BuildDownsampledPath(series, viewWidth, viewHeight);

                if (path.PointCount == 0) continue;

                using var linePaint = new SKPaint
                {
                    Color = series.Color,
                    StrokeWidth = 1.6f,
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke,
                    StrokeJoin = SKStrokeJoin.Round,
                    StrokeCap = SKStrokeCap.Round
                };

                canvas.DrawPath(path, linePaint);
            }
        }

        /// <summary>
        /// 把一条曲线降采样成折线路径。
        /// 作用：按屏幕像素列分组，每列只保留最高点和最低点，再按列顺序连起来。
        /// 目的：峰谷一定落在极值上，保留它们就不会丢掉毛刺与突变；
        ///      中间那些几乎重合的点丢掉也不影响走势判断。
        /// 说明：纵向超出绘图区的点不跳过——那些正是越界的尖峰，
        ///      跳过后曲线会在边界处被"削平"，看起来像数据被截断。
        /// </summary>
        private SKPath BuildDownsampledPath(ChartSeries series, float viewWidth, float viewHeight)
        {
            var path = new SKPath();

            int currentColumn = int.MinValue;
            float columnX = 0f;
            float columnMinY = 0f;
            float columnMaxY = 0f;
            bool started = false;

            // 把当前列的两个极值点接到路径上
            void FlushColumn()
            {
                if (currentColumn == int.MinValue) return;

                if (!started)
                {
                    path.MoveTo(columnX, columnMinY);
                    started = true;
                }
                else
                {
                    path.LineTo(columnX, columnMinY);
                }

                // 同一列内再连到最高点，画出这一列的纵向跨度；
                // 两者相等说明这列只有一个点或完全水平，不必重复画
                if (MathF.Abs(columnMaxY - columnMinY) > 0.5f)
                {
                    path.LineTo(columnX, columnMaxY);
                }
            }

            foreach (Point2 p in series.Points)
            {
                float screenX = _plotRect.Left + (p.X - _viewModel.ViewXMin) / viewWidth * _plotRect.Width;
                float screenY = _plotRect.Bottom - (p.Y - _viewModel.ViewYMin) / viewHeight * _plotRect.Height;

                // 完全在绘图区左右之外的点跳过
                if (screenX < _plotRect.Left - 1f || screenX > _plotRect.Right + 1f) continue;

                int column = (int)(screenX - _plotRect.Left);

                if (column != currentColumn)
                {
                    FlushColumn();

                    currentColumn = column;
                    columnX = screenX;
                    columnMinY = screenY;
                    columnMaxY = screenY;
                }
                else
                {
                    if (screenY < columnMinY) columnMinY = screenY;
                    if (screenY > columnMaxY) columnMaxY = screenY;
                }
            }

            FlushColumn();

            return path;
        }
        /// <summary>
        /// 画左下角信息叠层。
        /// 作用：提示当前可见几组数据，全部隐藏时给出说明。
        /// 目的：全部取消勾选后画面只剩网格，没有文字说明会让人以为程序卡住了。
        /// </summary>
        private void DrawOverlay(SKCanvas canvas, int width, int height)
        {
            int visible = _viewModel.Series.Count(s => s.IsVisible);

            using var paint = new SKPaint
            {
                Color = new SKColor(0x9C, 0xA3, 0xAF),
                TextSize = 13f,
                IsAntialias = true,
                Typeface = SKTypeface.FromFamilyName("Microsoft YaHei")
            };

            string hint = visible == 0
                ? "所有曲线均已隐藏，请在左侧勾选"
                : $"显示 {visible} 条曲线 · {_viewModel.TotalPointsText} · 滚轮缩放 / 拖拽平移";

            canvas.DrawText(hint, 16, height - 12, paint);
        }

        /// <summary>
        /// 按数值范围决定刻度保留几位小数。
        /// 作用：大范围用整数、小范围保留小数。
        /// 目的：固定格式会出现"全都是 0"或"小数点后一长串"两种极端，
        ///      刻度就失去了读数的作用。
        /// </summary>
        private static string FormatTick(float value, float range)
        {
            if (range >= 200f) return value.ToString("F0");
            if (range >= 20f) return value.ToString("F1");
            if (range >= 2f) return value.ToString("F2");

            return value.ToString("F3");
        }

        #endregion

        #region 交互

        /// <summary>
        /// 屏幕坐标转数据坐标。
        /// 作用：把鼠标位置换算成视图范围里的实际数值，缩放锚点与拖动增量都要用它。
        /// 目的：缩放和拖动都以"数据"为单位而不是像素，换算一次之后逻辑才与画布尺寸无关。
        /// </summary>
        private (float DataX, float DataY) ToData(Point screen)
        {
            float viewWidth = _viewModel.ViewXMax - _viewModel.ViewXMin;
            float viewHeight = _viewModel.ViewYMax - _viewModel.ViewYMin;

            float ratioX = (float)((screen.X - _plotRect.Left) / _plotRect.Width);
            float ratioY = (float)((_plotRect.Bottom - screen.Y) / _plotRect.Height);

            return (
                _viewModel.ViewXMin + ratioX * viewWidth,
                _viewModel.ViewYMin + ratioY * viewHeight);
        }

        /// <summary>
        /// 开始拖动。
        /// 作用：记录起点并捕获鼠标。
        /// 目的：不捕获鼠标的话，拖动一旦移出画布就会中断，
        ///      而平移操作经常需要把鼠标拖到画布外面。
        /// </summary>
        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_plotRect.Width <= 0) return;

            _isDragging = true;
            _lastMouse = e.GetPosition(Surface);
            Surface.CaptureMouse();
        }

        /// <summary>结束拖动并释放鼠标捕获</summary>
        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            _isDragging = false;
            Surface.ReleaseMouseCapture();
        }

        /// <summary>
        /// 拖动中：按位移量平移视图。
        /// 作用：把屏幕位移换算成数据坐标增量，反向平移视图（拖动画布向右 = 视图向左）。
        /// 目的：让拖动方向与内容移动方向一致，符合"抓着图拖动"的直觉。
        /// </summary>
        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDragging || _plotRect.Width <= 0) return;

            Point current = e.GetPosition(Surface);

            double deltaXPixel = current.X - _lastMouse.X;
            double deltaYPixel = current.Y - _lastMouse.Y;

            _lastMouse = current;

            // 位移过小时不重绘，避免无意义的整帧投影
            if (Math.Abs(deltaXPixel) < 0.5 && Math.Abs(deltaYPixel) < 0.5) return;

            float viewWidth = _viewModel.ViewXMax - _viewModel.ViewXMin;
            float viewHeight = _viewModel.ViewYMax - _viewModel.ViewYMin;

            float deltaX = (float)(-deltaXPixel / _plotRect.Width * viewWidth);
            float deltaY = (float)(deltaYPixel / _plotRect.Height * viewHeight);

            _viewModel.Pan(deltaX, deltaY);
        }

        /// <summary>
        /// 滚轮缩放。
        /// 作用：以光标所在的数据位置为锚点放大或缩小。
        /// 目的：锚定光标是图表缩放的通用交互，想看哪里就放大哪里，
        ///      不用先缩放再拖动去找。
        /// </summary>
        private void OnMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_plotRect.Width <= 0) return;

            (float anchorX, float anchorY) = ToData(e.GetPosition(Surface));

            _viewModel.ZoomAt(anchorX, anchorY, e.Delta > 0 ? 1.25f : 0.8f);
            e.Handled = true;
        }

        #endregion
    }
}
