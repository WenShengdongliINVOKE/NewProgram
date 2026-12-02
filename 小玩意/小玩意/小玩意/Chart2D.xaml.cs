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
    /// 作用：把 Chart2DViewModel 里的多条曲线绘制到画布，并处理缩放与平移。
    /// 目的：十万级数据点不能用 WPF 的形状对象来画——每个点一个 Ellipse 意味着十万个
    ///      可视元素，内存和布局开销都撑不住。这里改用 SkiaSharp 的批量 DrawPoints，
    ///      一条曲线一次调用画完，十万点仍在毫秒级。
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

        /// <summary>
        /// 复用的点缓冲。
        /// 作用：每帧把数据投影成 SKPoint 时不再新建数组。
        /// 目的：十万点每帧分配一次数组，拖动时每秒产生几十兆垃圾，
        ///      Gen0 回收虽然快，但频繁触发会造成可感知的卡顿。
        /// </summary>
        private SKPoint[] _pointBuffer = Array.Empty<SKPoint>();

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
            canvas.Clear(new SKColor(0x1B, 0x1D, 0x24));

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
                Color = new SKColor(0xFF, 0xFF, 0xFF, 0x14),
                StrokeWidth = 1f,
                IsAntialias = false,
                Style = SKPaintStyle.Stroke
            };

            using var axisPaint = new SKPaint
            {
                Color = new SKColor(0xFF, 0xFF, 0xFF, 0x3A),
                StrokeWidth = 1f,
                IsAntialias = false,
                Style = SKPaintStyle.Stroke
            };

            using var textPaint = new SKPaint
            {
                Color = new SKColor(0xFF, 0xFF, 0xFF, 0x8C),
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
                string label = value.ToString("N0");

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
        /// 作用：把每条曲线的点投影到屏幕后一次性连成折线。
        /// 目的：一条曲线一次 DrawPoints 调用，十万点也只是一次绘制指令；
        ///      逐段 LineTo 会产生同样多的绘制调用，速度差一个量级。
        /// </summary>
        private void DrawSeries(SKCanvas canvas)
        {
            float viewWidth = _viewModel.ViewXMax - _viewModel.ViewXMin;
            float viewHeight = _viewModel.ViewYMax - _viewModel.ViewYMin;

            foreach (ChartSeries series in _viewModel.Series)
            {
                if (!series.IsVisible || series.Count == 0) continue;

                // 缓冲长度必须与本次点数完全一致：DrawPoints 会画完整数组，
                // 多出来的元素会连到 (0,0)，画面出现一条莫名其妙的斜线。
                // 同一批曲线点数相同，因此只在首次或点数变化时分配，之后一直复用。
                if (_pointBuffer.Length != series.Count)
                {
                    _pointBuffer = new SKPoint[series.Count];
                }

                for (int i = 0; i < series.Count; i++)
                {
                    Point2 p = series.Points[i];

                    float screenX = _plotRect.Left + (p.X - _viewModel.ViewXMin) / viewWidth * _plotRect.Width;
                    float screenY = _plotRect.Bottom - (p.Y - _viewModel.ViewYMin) / viewHeight * _plotRect.Height;

                    _pointBuffer[i] = new SKPoint(screenX, screenY);
                }

                using var linePaint = new SKPaint
                {
                    Color = series.Color,
                    // 十万点挤在一千多像素宽里，线宽再细也会因相邻采样点重叠而显粗；
                    // 1.0 是"能看清单条走势"和"密集段不过度糊成一片"的平衡点
                    StrokeWidth = 1.0f,
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke,
                    StrokeJoin = SKStrokeJoin.Round,
                    StrokeCap = SKStrokeCap.Round
                };

                canvas.DrawPoints(SKPointMode.Polygon, _pointBuffer, linePaint);
            }
        }

        /// <summary>
        /// 画左下角信息叠层。
        /// 作用：提示当前可见几条曲线，全部隐藏时给出说明。
        /// 目的：全部取消勾选后画面只剩网格，没有文字说明会让人以为程序卡住了。
        /// </summary>
        private void DrawOverlay(SKCanvas canvas, int width, int height)
        {
            int visible = _viewModel.Series.Count(s => s.IsVisible);

            using var paint = new SKPaint
            {
                Color = new SKColor(0xFF, 0xFF, 0xFF, 0x99),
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
