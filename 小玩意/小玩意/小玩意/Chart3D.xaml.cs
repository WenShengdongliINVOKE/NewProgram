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
    /// 三维散点图表页。
    /// 作用：把 Chart3DViewModel 里的点云投影到二维画布并绘制，同时处理旋转与缩放。
    /// 目的：十万级数据点不能用 WPF 的形状对象来画——每个点一个 Ellipse 意味着十万个
    ///      可视元素，内存和布局开销都撑不住。这里改用 SkiaSharp 的批量 DrawPoints，
    ///      一组点一次调用画完，十万点仍在毫秒级。
    /// 投影方式：正交投影而不是透视。点云的目的是看清空间分布，
    ///      透视会让远处的点变小、近处的点变大，同一组数据看起来疏密不一；
    ///      正交投影保持平行关系，各组之间的相对位置更容易判断。
    /// </summary>
    public partial class Chart3D : Page
    {
        /// <summary>模型坐标的取值范围（点云大致落在 ±60 的立方体里）</summary>
        private const float ModelRange = 60f;

        /// <summary>深度分层数。层数越多立体感越强，但每组绘制次数也越多。</summary>
        private const int DepthLayers = 6;

        private readonly Chart3DViewModel _viewModel;

        /// <summary>是否正在拖拽旋转</summary>
        private bool _isDragging;

        /// <summary>上一次鼠标位置，用于计算拖动增量</summary>
        private Point _lastMouse;

        public Chart3D()
        {
            InitializeComponent();

            _viewModel = new Chart3DViewModel();
            DataContext = _viewModel;

            // 作用：视角一变就重绘。
            // 目的：SkiaSharp 的 SKElement 是即时模式控件，不会自己感知数据变化，
            //      不主动 InvalidateVisual 的话拖动鼠标画面完全不动。
            _viewModel.ViewChanged += (_, _) => Surface.InvalidateVisual();
        }

        #region 绘制

        /// <summary>
        /// 绘制一帧。
        /// 作用：清屏 → 画参考网格与坐标轴 → 按深度分层画点云。
        /// 目的：点是半透明叠加的，先画远后画近才能形成正确的遮挡关系；
        ///      如果一次性画完，近处的点会被远处的点盖住，看起来像"背面透不过来"。
        /// </summary>
        private void OnPaintSurface(object sender, SKPaintSurfaceEventArgs e)
        {
            RenderFrame(e.Surface.Canvas, e.Info.Width, e.Info.Height);
        }

        /// <summary>
        /// 把当前数据渲染到指定画布。
        /// 作用：清屏 → 画参考网格与坐标轴 → 按深度分层画点云。
        /// 目的：与控件解耦后，同一套逻辑既能画到屏幕，也能离屏渲染成图片用于验证或导出。
        /// 说明：点是半透明叠加的，先画远后画近才能形成正确的遮挡关系；
        ///      如果一次性画完，近处的点会被远处的点盖住，看起来像"背面透不过来"。
        /// </summary>
        public void RenderFrame(SKCanvas canvas, int width, int height)
        {
            canvas.Clear(new SKColor(0x1B, 0x1D, 0x24));

            if (width <= 1 || height <= 1) return;

            float centerX = width / 2f;
            float centerY = height / 2f;

            // 基础缩放：让 ±ModelRange 的范围大致铺满画布的 80%
            float scale = MathF.Min(width, height) / (ModelRange * 2.5f) * _viewModel.Zoom;

            // 预计算旋转所需的正余弦，循环里不再重复计算
            float cosYaw = MathF.Cos(_viewModel.Yaw);
            float sinYaw = MathF.Sin(_viewModel.Yaw);
            float cosPitch = MathF.Cos(_viewModel.Pitch);
            float sinPitch = MathF.Sin(_viewModel.Pitch);

            DrawGridAndAxes(canvas, centerX, centerY, scale, cosYaw, sinYaw, cosPitch, sinPitch);

            // 每个深度层一个点列表，按层批量绘制
            var layers = new SKPoint[DepthLayers][];
            var counters = new int[DepthLayers];

            for (int i = 0; i < DepthLayers; i++)
            {
                layers[i] = new SKPoint[0];
            }

            int visibleSeries = 0;

            foreach (ChartSeries series in _viewModel.Series)
            {
                if (!series.IsVisible || series.Count == 0) continue;

                visibleSeries++;

                // 先按层统计每层有多少点，再分配数组，避免用 List 反复扩容
                int[] layerCounts = new int[DepthLayers];
                var projected = new (SKPoint Point, int Layer)[series.Count];

                for (int i = 0; i < series.Count; i++)
                {
                    Point3 p = series.Points[i];

                    // 绕 Y 轴旋转
                    float x1 = p.X * cosYaw + p.Z * sinYaw;
                    float z1 = -p.X * sinYaw + p.Z * cosYaw;

                    // 绕 X 轴旋转
                    float y2 = p.Y * cosPitch - z1 * sinPitch;
                    float z2 = p.Y * sinPitch + z1 * cosPitch;

                    // 深度归一化到 0~1，0 表示最远
                    float depth = Math.Clamp((z2 + ModelRange * 1.5f) / (ModelRange * 3f), 0f, 0.999f);
                    int layer = (int)(depth * DepthLayers);

                    // 屏幕 Y 轴向下为正，模型 Y 轴向上为正，所以取负
                    projected[i] = (new SKPoint(centerX + x1 * scale, centerY - y2 * scale), layer);
                    layerCounts[layer]++;
                }

                for (int i = 0; i < DepthLayers; i++)
                {
                    if (layerCounts[i] > 0) layers[i] = layers[i].Length == 0
                        ? new SKPoint[layerCounts[i]]
                        : layers[i];
                }

                // 用各自的游标把点放进对应层
                var cursors = new int[DepthLayers];

                for (int i = 0; i < series.Count; i++)
                {
                    (SKPoint point, int layer) = projected[i];
                    layers[layer][cursors[layer]++] = point;
                }

                // 逐层绘制：层号越大越近，后画才能覆盖前面的
                for (int layer = 0; layer < DepthLayers; layer++)
                {
                    if (cursors[layer] == 0) continue;

                    using var paint = new SKPaint
                    {
                        Color = series.Color.WithAlpha((byte)(70 + layer * 34)),
                        StrokeWidth = 2.0f + layer * 0.25f,
                        IsAntialias = true,
                        StrokeCap = SKStrokeCap.Round
                    };

                    canvas.DrawPoints(SKPointMode.Points, layers[layer], paint);
                }

                // 重置本组占用的层，供下一组复用
                for (int i = 0; i < DepthLayers; i++)
                {
                    layers[i] = new SKPoint[0];
                }
            }

            DrawOverlay(canvas, width, height, visibleSeries);
        }

        /// <summary>
        /// 画地面网格与三条坐标轴。
        /// 作用：给出空间参照，否则纯点云无法判断"哪边是上、哪边是前"。
        /// 目的：没有参照物的三维点云看起来像是平面图形在缩放，
        ///      旋转时也感受不到方向变化。
        /// </summary>
        private static void DrawGridAndAxes(SKCanvas canvas, float centerX, float centerY, float scale,
                                            float cosYaw, float sinYaw, float cosPitch, float sinPitch)
        {
            // 作用：把三维点投到屏幕。
            // 目的：网格和坐标轴与点云必须用同一套变换，否则转动时会对不上。
            SKPoint Project(float x, float y, float z)
            {
                float x1 = x * cosYaw + z * sinYaw;
                float z1 = -x * sinYaw + z * cosYaw;
                float y2 = y * cosPitch - z1 * sinPitch;

                return new SKPoint(centerX + x1 * scale, centerY - y2 * scale);
            }

            using var gridPaint = new SKPaint
            {
                Color = new SKColor(0xFF, 0xFF, 0xFF, 0x18),
                StrokeWidth = 1f,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke
            };

            // 地面网格：Y 固定在最底部，沿 X / Z 两个方向各画若干条
            const float floorY = -ModelRange;
            const int gridLines = 6;
            const float gridStep = ModelRange * 2f / gridLines;

            for (int i = 0; i <= gridLines; i++)
            {
                float offset = -ModelRange + i * gridStep;

                canvas.DrawLine(Project(-ModelRange, floorY, offset), Project(ModelRange, floorY, offset), gridPaint);
                canvas.DrawLine(Project(offset, floorY, -ModelRange), Project(offset, floorY, ModelRange), gridPaint);
            }

            // 三条坐标轴：X 红、Y 绿、Z 蓝，端点写字母
            DrawAxis(canvas, Project, new SKColor(0xFF, 0x6B, 0x6B), "X",
                     new Point3(ModelRange, 0, 0));

            DrawAxis(canvas, Project, new SKColor(0x6B, 0xD9, 0x8A), "Y",
                     new Point3(0, ModelRange, 0));

            DrawAxis(canvas, Project, new SKColor(0x6B, 0xA8, 0xFF), "Z",
                     new Point3(0, 0, ModelRange));
        }

        /// <summary>画一条从原点到指定端点的坐标轴，并在端点标注字母</summary>
        private static void DrawAxis(SKCanvas canvas, Func<float, float, float, SKPoint> project,
                                     SKColor color, string label, Point3 end)
        {
            using var axisPaint = new SKPaint
            {
                Color = color,
                StrokeWidth = 1.6f,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke
            };

            canvas.DrawLine(project(0, 0, 0), project(end.X, end.Y, end.Z), axisPaint);

            using var textPaint = new SKPaint
            {
                Color = color,
                TextSize = 14f,
                IsAntialias = true,
                Typeface = SKTypeface.FromFamilyName("Segoe UI")
            };

            SKPoint tip = project(end.X, end.Y, end.Z);
            canvas.DrawText(label, tip.X + 4, tip.Y - 4, textPaint);
        }

        /// <summary>
        /// 画左下角的信息叠层。
        /// 作用：提示当前可见几组数据、以及操作方式。
        /// 目的：全部取消勾选后画面只剩网格，没有文字说明会让人以为程序卡住了。
        /// </summary>
        private void DrawOverlay(SKCanvas canvas, float width, float height, int visibleSeries)
        {
            using var paint = new SKPaint
            {
                Color = new SKColor(0xFF, 0xFF, 0xFF, 0x99),
                TextSize = 13f,
                IsAntialias = true,
                Typeface = SKTypeface.FromFamilyName("Microsoft YaHei")
            };

            string hint = visibleSeries == 0
                ? "所有序列均已隐藏，请在左侧勾选"
                : $"显示 {visibleSeries} 组 · {_viewModel.TotalPointsText} · 拖拽旋转 / 滚轮缩放";

            canvas.DrawText(hint, 16, height - 16, paint);
        }

        #endregion

        #region 交互

        /// <summary>
        /// 开始拖拽。
        /// 作用：记录起点并捕获鼠标。
        /// 目的：不捕获鼠标的话，拖动一旦移出画布就会中断，
        ///      而旋转操作经常需要把鼠标拖到画布外面。
        /// </summary>
        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            _isDragging = true;
            _lastMouse = e.GetPosition(Surface);
            Surface.CaptureMouse();
        }

        /// <summary>结束拖拽并释放鼠标捕获</summary>
        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            _isDragging = false;
            Surface.ReleaseMouseCapture();
        }

        /// <summary>拖动中：把位移量交给视图模型换算成旋转角</summary>
        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDragging) return;

            Point current = e.GetPosition(Surface);

            float deltaX = (float)(current.X - _lastMouse.X);
            float deltaY = (float)(current.Y - _lastMouse.Y);

            _lastMouse = current;

            // 位移为 0（例如鼠标刚按下还没动）时不重绘，避免无意义的整帧投影
            if (MathF.Abs(deltaX) < 0.01f && MathF.Abs(deltaY) < 0.01f) return;

            _viewModel.Rotate(deltaX, deltaY);
        }

        /// <summary>滚轮缩放</summary>
        private void OnMouseWheel(object sender, MouseWheelEventArgs e)
        {
            _viewModel.ZoomBy(e.Delta > 0 ? 1.12f : 0.89f);
            e.Handled = true;
        }

        #endregion
    }
}
