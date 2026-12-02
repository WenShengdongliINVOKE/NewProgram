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
    /// 作用：把 Chart2DViewModel 里的多条曲线绘制到画布，并处理悬停、框选、缩放与平移。
    /// 目的：十万级数据点不能用 WPF 的形状对象来画——每个点一个 Ellipse 意味着十万个
    ///      可视元素，内存和布局开销都撑不住。这里改用 SkiaSharp 批量绘制，
    ///      十万点仍在毫秒级。
    /// 坐标：X 轴为采样点序号，Y 轴为数值；映射关系由视图模型给出的可视范围决定。
    /// </summary>
    public partial class Chart2D : Page
    {
        /// <summary>绘图区四周留白：左侧留给 Y 轴刻度文字，底部留给 X 轴刻度</summary>
        private const float MarginLeft = 72f;
        private const float MarginRight = 24f;
        private const float MarginTop = 24f;
        private const float MarginBottom = 44f;

        /// <summary>悬停判定的最大屏幕距离（像素）。超过这个距离不算选中某个点。</summary>
        private const float HoverThreshold = 14f;

        private readonly Chart2DViewModel _viewModel;

        /// <summary>上一次绘制时的绘图区，鼠标换算数据坐标时要用，必须与绘制保持同步</summary>
        private SKRect _plotRect;

        /// <summary>
        /// 绘制表面的像素宽度。
        /// 作用：把鼠标的 DIP 坐标换算成绘制坐标时作为分子。
        /// 目的：SKElement 的绘制表面按物理像素计，而鼠标事件给的是设备无关单位；
        ///      系统缩放不是 100% 时两者不相等，直接用原始鼠标坐标会让选区、
        ///      提示框整体偏移，缩放比例越大偏得越远。
        /// </summary>
        private float _pixelWidth = 1f;

        /// <summary>绘制表面的像素高度，用途同 _pixelWidth</summary>
        private float _pixelHeight = 1f;

        /// <summary>是否正在左键拉框。拉框期间不触发平移，也不更新悬停点。</summary>
        private bool _isSelecting;

        /// <summary>是否正在右键拖动平移</summary>
        private bool _isPanning;

        /// <summary>拉框起点（屏幕坐标）</summary>
        private Point _selectStart;

        /// <summary>拉框当前终点（屏幕坐标）</summary>
        private Point _selectEnd;

        /// <summary>上一次鼠标位置，用于计算拖动增量</summary>
        private Point _lastMouse;

        /// <summary>当前悬停命中的数据点；没有命中时为 null</summary>
        private HoverInfo? _hover;

        /// <summary>
        /// 悬停命中的点。
        /// 作用：打包"属于哪条曲线、原始数据、屏幕位置"，供绘制高亮与提示框使用。
        /// 目的：这三者必须一起传递——只给坐标的话不知道是哪条线，
        ///      绘制提示框时就没法显示曲线名和对应颜色。
        /// </summary>
        private readonly record struct HoverInfo(ChartSeries Series, Point2 Point, SKPoint Screen);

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
            // 记录本次绘制的像素尺寸：鼠标坐标换算成同一坐标系时要用
            _pixelWidth = width;
            _pixelHeight = height;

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

            // 作用：选区与提示框最后画。
            // 目的：它们必须盖在曲线之上，否则拉到密集区域时会被线条遮住。
            DrawSelectionRect(canvas);
            DrawHoverTooltip(canvas);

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
        /// 画拉框选区。
        /// 作用：把鼠标拖出的矩形画成半透明蓝底 + 虚线边框。
        /// 目的：没有实时预览的话，松手前完全不知道自己框了多大范围，
        ///      经常要重拉一次才能框准。
        /// </summary>
        private void DrawSelectionRect(SKCanvas canvas)
        {
            if (!_isSelecting) return;

            float left = (float)Math.Min(_selectStart.X, _selectEnd.X);
            float top = (float)Math.Min(_selectStart.Y, _selectEnd.Y);
            float right = (float)Math.Max(_selectStart.X, _selectEnd.X);
            float bottom = (float)Math.Max(_selectStart.Y, _selectEnd.Y);

            if (right - left < 1f || bottom - top < 1f) return;

            var rect = new SKRect(left, top, right, bottom);

            using var fillPaint = new SKPaint
            {
                Color = new SKColor(0x25, 0x63, 0xEB, 36),
                IsAntialias = true
            };

            using var borderPaint = new SKPaint
            {
                Color = new SKColor(0x25, 0x63, 0xEB),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.2f,
                IsAntialias = true,
                PathEffect = SKPathEffect.CreateDash(new[] { 5f, 4f }, 0f)
            };

            canvas.DrawRect(rect, fillPaint);
            canvas.DrawRect(rect, borderPaint);
        }

        /// <summary>
        /// 画悬停高亮与提示框。
        /// 作用：在命中的点位置画一个圆环，并在旁边浮出"曲线名 + X/Y 值"。
        /// 目的：十万点看不出单个点的准确读数，需要精确取值时靠这个提示；
        ///      提示框跟随点而不是固定位置，才能和曲线形成视觉对应。
        /// 说明：框默认浮在点的右上方，靠边时自动翻转到另一侧，避免被裁掉。
        /// </summary>
        private void DrawHoverTooltip(SKCanvas canvas)
        {
            if (_hover is not { } hover) return;

            // 高亮圆环：用曲线自身颜色，一眼能对上
            using var ringPaint = new SKPaint
            {
                Color = hover.Series.Color,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 2f,
                IsAntialias = true
            };

            using var dotPaint = new SKPaint
            {
                Color = hover.Series.Color,
                IsAntialias = true
            };

            canvas.DrawCircle(hover.Screen, 6f, ringPaint);
            canvas.DrawCircle(hover.Screen, 2.5f, dotPaint);

            string title = hover.Series.Name;
            string xText = $"X  {hover.Point.X:N0}";
            string yText = $"Y  {hover.Point.Y:F2}";

            using var titlePaint = new SKPaint
            {
                Color = new SKColor(0x11, 0x18, 0x27),
                TextSize = 13f,
                IsAntialias = true,
                Typeface = SKTypeface.FromFamilyName("Microsoft YaHei")
            };

            using var valuePaint = new SKPaint
            {
                Color = new SKColor(0x6B, 0x72, 0x80),
                TextSize = 12f,
                IsAntialias = true,
                Typeface = SKTypeface.FromFamilyName("Microsoft YaHei")
            };

            float contentWidth = MathF.Max(
                titlePaint.MeasureText(title),
                MathF.Max(valuePaint.MeasureText(xText), valuePaint.MeasureText(yText)));

            const float paddingX = 10f;
            const float paddingY = 8f;
            const float lineHeight = 19f;

            float boxWidth = contentWidth + paddingX * 2;
            float boxHeight = lineHeight * 3 + paddingY * 2 - 4;

            // 默认放在点的右上方
            float boxX = hover.Screen.X + 14f;
            float boxY = hover.Screen.Y - boxHeight - 12f;

            // 右边放不下就移到左侧；上面放不下就移到下方
            if (boxX + boxWidth > _plotRect.Right) boxX = hover.Screen.X - boxWidth - 14f;
            if (boxY < _plotRect.Top) boxY = hover.Screen.Y + 14f;

            var box = new SKRect(boxX, boxY, boxX + boxWidth, boxY + boxHeight);

            // 阴影：让提示框与曲线分离，否则白底上边界容易糊在一起
            using var shadowPaint = new SKPaint
            {
                Color = new SKColor(0x00, 0x00, 0x00, 22),
                IsAntialias = true
            };

            canvas.DrawRoundRect(
                new SKRect(box.Left + 1, box.Top + 2, box.Right + 1, box.Bottom + 2),
                6f, 6f, shadowPaint);

            using var backgroundPaint = new SKPaint
            {
                Color = SKColors.White,
                IsAntialias = true
            };

            using var borderPaint = new SKPaint
            {
                Color = new SKColor(0xE5, 0xE7, 0xEB),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1f,
                IsAntialias = true
            };

            canvas.DrawRoundRect(box, 6f, 6f, backgroundPaint);
            canvas.DrawRoundRect(box, 6f, 6f, borderPaint);

            canvas.DrawText(title, box.Left + paddingX, box.Top + paddingY + 11f, titlePaint);
            canvas.DrawText(xText, box.Left + paddingX, box.Top + paddingY + 11f + lineHeight, valuePaint);
            canvas.DrawText(yText, box.Left + paddingX, box.Top + paddingY + 11f + lineHeight * 2, valuePaint);
        }

        /// <summary>
        /// 找出屏幕距离鼠标最近的数据点。
        /// 作用：在可见范围内线性扫描所有曲线的点，返回距离在阈值内的最近一个。
        /// 目的：十万点每次鼠标移动都要查一次，看似开销大，但实际只做加减乘除，
        ///      单次约 1ms；先按 X 范围裁剪能再少算一大半。
        /// 说明：用线性扫描而不是建立空间索引，是因为缩放后可见点可能只剩几百个，
        ///      此时线性扫描比维护索引更快，也省掉索引失效的判断。
        /// </summary>
        private bool TryFindNearestPoint(Point screen, out HoverInfo hover)
        {
            hover = default;

            if (_plotRect.Width <= 0) return false;

            float viewWidth = _viewModel.ViewXMax - _viewModel.ViewXMin;
            float viewHeight = _viewModel.ViewYMax - _viewModel.ViewYMin;

            if (viewWidth <= 0 || viewHeight <= 0) return false;

            float bestDistance = HoverThreshold * HoverThreshold;

            float targetX = (float)screen.X;
            float targetY = (float)screen.Y;

            bool found = false;

            foreach (ChartSeries series in _viewModel.Series)
            {
                if (!series.IsVisible) continue;

                foreach (Point2 p in series.Points)
                {
                    // 先按数据 X 范围粗筛：视图外的点可以直接跳过
                    if (p.X < _viewModel.ViewXMin || p.X > _viewModel.ViewXMax) continue;

                    float screenX = _plotRect.Left + (p.X - _viewModel.ViewXMin) / viewWidth * _plotRect.Width;
                    float screenY = _plotRect.Bottom - (p.Y - _viewModel.ViewYMin) / viewHeight * _plotRect.Height;

                    float dx = screenX - targetX;
                    float dy = screenY - targetY;
                    float distance = dx * dx + dy * dy;

                    if (distance >= bestDistance) continue;

                    bestDistance = distance;
                    hover = new HoverInfo(series, p, new SKPoint(screenX, screenY));
                    found = true;
                }
            }

            return found;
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
        /// 把鼠标的 DIP 坐标换算成绘制表面的像素坐标。
        /// 作用：统一鼠标事件与绘制使用同一套坐标。
        /// 目的：SKElement 的绘制按物理像素进行，而 MouseEventArgs.GetPosition 返回的是
        ///      设备无关单位。系统缩放 125% / 150% 时，一个 DIP 对应 1.25 / 1.5 个像素，
        ///      不做换算就会出现"拉框和光标错开一段距离"的现象，且缩放越大偏得越多。
        /// 说明：用 ActualWidth/ActualHeight 而不是写死比例，是为了兼容窗口移动、
        ///      跨不同 DPI 显示器拖动后控件尺寸变化的情况。
        /// </summary>
        private Point ToPixel(Point dip)
        {
            double actualWidth = Surface.ActualWidth;
            double actualHeight = Surface.ActualHeight;

            // 控件尚未完成布局时拿不到实际尺寸，此时原样返回，避免除零
            if (actualWidth <= 0 || actualHeight <= 0) return dip;

            return new Point(
                dip.X * _pixelWidth / actualWidth,
                dip.Y * _pixelHeight / actualHeight);
        }

        /// <summary>
        /// 屏幕坐标转数据坐标。
        /// 作用：把鼠标位置换算成视图范围里的实际数值，缩放锚点、平移增量、框选范围都要用它。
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
        /// 按下鼠标：左键开始拉框，右键开始平移。
        /// 作用：按不同按钮进入不同模式，并捕获鼠标。
        /// 目的：拉框放大与平移是两种互斥操作，放在同一个键上会互相干扰；
        ///      分到左右键之后，操作时不必再按修饰键。
        ///      捕获鼠标是为了拖到画布外面时操作不中断。
        /// </summary>
        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_plotRect.Width <= 0) return;

            _lastMouse = ToPixel(e.GetPosition(Surface));

            if (e.ChangedButton == MouseButton.Left)
            {
                _isSelecting = true;
                _selectStart = _lastMouse;
                _selectEnd = _lastMouse;

                // 拉框期间隐藏提示框，否则框和提示叠在一起看不清
                _hover = null;
            }
            else if (e.ChangedButton == MouseButton.Right)
            {
                _isPanning = true;
                _hover = null;
            }
            else
            {
                return;
            }

            Surface.CaptureMouse();
            Surface.InvalidateVisual();
        }

        /// <summary>
        /// 松开鼠标：结束拉框或平移。
        /// 作用：左键松开时，如果框出的范围足够大就放大到该区域。
        /// 目的：轻微抖动只会产生几像素的框，这种框不是有意为之；
        ///      直接按它放大，视图会跳到极端倍数，看起来像画面失控。
        /// </summary>
        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_isSelecting)
            {
                _isSelecting = false;

                double width = Math.Abs(_selectEnd.X - _selectStart.X);
                double height = Math.Abs(_selectEnd.Y - _selectStart.Y);

                // 12 像素以下视为误触，不放大
                if (width > 12 && height > 12)
                {
                    (float x1, float y1) = ToData(_selectStart);
                    (float x2, float y2) = ToData(_selectEnd);

                    _viewModel.ZoomTo(x1, y1, x2, y2);
                }

                Surface.InvalidateVisual();
            }

            _isPanning = false;
            Surface.ReleaseMouseCapture();
        }

        /// <summary>
        /// 移动鼠标：拉框、平移或更新悬停点。
        /// 作用：按当前模式分派，只有静止状态才去查找最近的数据点。
        /// 目的：拖拽过程中查找悬停点既没必要，也会拖慢帧率；
        ///      鼠标停下来时找点才有意义。
        /// </summary>
        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (_plotRect.Width <= 0) return;

            Point current = ToPixel(e.GetPosition(Surface));

            // 1) 拉框：只更新终点
            if (_isSelecting)
            {
                _selectEnd = current;
                Surface.InvalidateVisual();
                return;
            }

            // 2) 平移：按位移量移动视图
            if (_isPanning)
            {
                double deltaXPixel = current.X - _lastMouse.X;
                double deltaYPixel = current.Y - _lastMouse.Y;

                _lastMouse = current;

                if (Math.Abs(deltaXPixel) < 0.5 && Math.Abs(deltaYPixel) < 0.5) return;

                float viewWidth = _viewModel.ViewXMax - _viewModel.ViewXMin;
                float viewHeight = _viewModel.ViewYMax - _viewModel.ViewYMin;

                float deltaX = (float)(-deltaXPixel / _plotRect.Width * viewWidth);
                float deltaY = (float)(deltaYPixel / _plotRect.Height * viewHeight);

                _viewModel.Pan(deltaX, deltaY);
                return;
            }

            // 3) 静止：查找悬停点
            bool hit = TryFindNearestPoint(current, out HoverInfo hover);

            // 只有命中的点真的变了才重绘，
            // 否则鼠标在同一点附近轻微移动时会每帧整幅重画，白白占 CPU
            bool changed = hit
                ? _hover is null
                  || !ReferenceEquals(_hover.Value.Series, hover.Series)
                  || MathF.Abs(_hover.Value.Point.X - hover.Point.X) > 0.5f
                : _hover is not null;

            if (!changed) return;

            _hover = hit ? hover : null;
            Surface.InvalidateVisual();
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

            (float anchorX, float anchorY) = ToData(ToPixel(e.GetPosition(Surface)));

            _viewModel.ZoomAt(anchorX, anchorY, e.Delta > 0 ? 1.25f : 0.8f);
            e.Handled = true;
        }

        /// <summary>
        /// 鼠标离开画布时清掉悬停提示。
        /// 作用：避免提示框停在边缘不消失。
        /// 目的：指针已经离开还留着提示框，会让人以为那个点被选中了。
        /// </summary>
        private void OnMouseLeave(object sender, MouseEventArgs e)
        {
            if (_hover is null) return;

            _hover = null;
            Surface.InvalidateVisual();
        }

                #endregion
    }
}
