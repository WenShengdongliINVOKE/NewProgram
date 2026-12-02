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
    /// 三维散点图表页的视图模型。
    /// 作用：生成多组模拟数据，并维护观察角度；真正的绘制在页面后台代码里完成。
    /// 目的：把"数据"和"怎么画"分开——投影与 SkiaSharp 绘制属于渲染细节，
    ///      放在这里会让 ViewModel 依赖具体绘图库，以后换渲染方案要改数据层。
    /// 数据规模：合计十万点，分四个序列，各自不同颜色。
    /// </summary>
    public class Chart3DViewModel : ObservableObject
    {
        /// <summary>点预算。十万级是本页的性能目标，改动它会直接影响旋转流畅度。</summary>
        private const int TotalPointBudget = 100_000;

        public Chart3DViewModel()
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
        /// 作用：按固定配比生成四个不同形状、不同颜色的点云。
        /// 目的：四种分布覆盖了常见的多维数据形态——曲线、球面、团簇、曲面，
        ///      用来验证"多组数据同时存在且可分辨"这个核心诉求。
        /// 说明：用固定总量而不是每组固定点数，是为了保证总规模稳定在十万级，
        ///      调整某一组时不会把性能基准带偏。
        /// </summary>
        private void Regenerate()
        {
            Stopwatch sw = Stopwatch.StartNew();

            var generated = new List<ChartSeries>
            {
                CreateHelix(TotalPointBudget * 30 / 100),
                CreateSphere(TotalPointBudget * 25 / 100),
                CreateClusters(TotalPointBudget * 25 / 100),
                CreateRipple(TotalPointBudget * 20 / 100)
            };

            Series.Clear();

            foreach (ChartSeries series in generated)
            {
                Series.Add(series);
            }

            TotalPoints = generated.Sum(s => s.Count);
            StatusText = $"已生成 {TotalPoints:N0} 个点，共 {generated.Count} 组 · 耗时 {sw.ElapsedMilliseconds} ms";
        }

        /// <summary>螺旋线：沿 Y 轴上升的弹簧形状，用来检验纵向密集点的可读性</summary>
        private static ChartSeries CreateHelix(int count)
        {
            var points = new Point3[count];

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)count * MathF.PI * 12f;
                float radius = 18f + 6f * MathF.Sin(t * 0.35f);
                points[i] = new Point3(
                    radius * MathF.Cos(t),
                    i / (float)count * 60f - 30f,
                    radius * MathF.Sin(t));
            }

            return new ChartSeries { Name = "螺旋线", Color = new SKColor(0xFF, 0x4D, 0x6D), Points = points };
        }

        /// <summary>球面点云：均匀分布在球壳上，用来看背面的遮挡与深度感</summary>
        private static ChartSeries CreateSphere(int count)
        {
            var points = new Point3[count];
            float radius = 26f;

            for (int i = 0; i < count; i++)
            {
                // 用余弦分布取极角，避免点在高纬度堆积（球面均匀采样的标准做法）
                float u = Random.Shared.NextSingle() * 2f - 1f;
                float theta = Random.Shared.NextSingle() * MathF.PI * 2f;
                float r = MathF.Sqrt(1f - u * u);

                points[i] = new Point3(
                    radius * r * MathF.Cos(theta),
                    radius * u,
                    radius * r * MathF.Sin(theta));
            }

            return new ChartSeries { Name = "球面", Color = new SKColor(0x4E, 0xA8, 0xFF), Points = points };
        }

        /// <summary>高斯团簇：三个位置不同的密集簇，用来检验局部密集区域是否还能分辨</summary>
        private static ChartSeries CreateClusters(int count)
        {
            var points = new Point3[count];

            Point3[] centers =
            {
                new(-35f, 10f, 15f),
                new(30f, -20f, -10f),
                new(5f, 25f, -30f)
            };

            for (int i = 0; i < count; i++)
            {
                Point3 c = centers[i % centers.Length];

                points[i] = new Point3(
                    c.X + NextGaussian() * 7f,
                    c.Y + NextGaussian() * 7f,
                    c.Z + NextGaussian() * 7f);
            }

            return new ChartSeries { Name = "团簇", Color = new SKColor(0xFF, 0xC5, 0x3D), Points = points };
        }

        /// <summary>波纹曲面：以原点为中心的同心波，用来检验规则网格状密集点的渲染</summary>
        private static ChartSeries CreateRipple(int count)
        {
            var points = new Point3[count];

            // 取最接近正方形的边长，保证近似均匀铺满平面
            int side = (int)MathF.Sqrt(count);
            float step = 60f / side;

            int index = 0;

            for (int i = 0; i < side && index < count; i++)
            {
                for (int j = 0; j < side && index < count; j++)
                {
                    float x = i * step - 30f;
                    float z = j * step - 30f;
                    float distance = MathF.Sqrt(x * x + z * z);

                    points[index++] = new Point3(x, MathF.Sin(distance * 0.4f) * 8f, z);
                }
            }

            // side*side 可能小于 count（浮点取整），余下的用末尾点补齐，避免数组里留下零点
            while (index < count)
            {
                points[index] = points[index - 1];
                index++;
            }

            return new ChartSeries { Name = "波纹曲面", Color = new SKColor(0x52, 0xD2, 0x73), Points = points };
        }

        /// <summary>
        /// 标准正态分布随机数（Box-Muller）。
        /// 作用：让团簇内的点围绕中心呈高斯分布，而不是均匀铺满一个立方体。
        /// 目的：均匀分布看不出"密度渐变"，高斯团簇能更好地检验深度与遮挡的视觉效果。
        /// </summary>
        private static float NextGaussian()
        {
            double u1 = 1.0 - Random.Shared.NextDouble();
            double u2 = Random.Shared.NextDouble();

            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2));
        }

        #endregion

        #region 视角

        /// <summary>视角变化时通知界面重绘。渲染在页面后台代码里，这里只负责喊一声。</summary>
        public event EventHandler? ViewChanged;

        /// <summary>绕 Y 轴的旋转角（弧度）</summary>
        public float Yaw { get; private set; } = 0.6f;

        /// <summary>绕 X 轴的俯仰角（弧度）</summary>
        public float Pitch { get; private set; } = 0.45f;

        /// <summary>缩放系数</summary>
        public float Zoom { get; private set; } = 1f;

        /// <summary>视角的显示文字</summary>
        public string ViewText =>
            $"旋转 {Yaw * 180f / MathF.PI:F0}° / 俯仰 {Pitch * 180f / MathF.PI:F0}° / 缩放 {Zoom:F2}×";

        /// <summary>
        /// 按鼠标拖动量旋转视角。
        /// 作用：横向拖动改变 Yaw，纵向拖动改变 Pitch。
        /// 目的：这是三维视图最基本的操作方式，没有它就只能看一个固定角度，
        ///      而点云的重叠关系必须在转动中才能看清。
        /// 说明：Pitch 限制在 ±85°，避免转到正上/正下方时视线与 Y 轴共线导致画面翻转。
        /// </summary>
        /// <param name="deltaX">横向拖动像素</param>
        /// <param name="deltaY">纵向拖动像素</param>
        public void Rotate(float deltaX, float deltaY)
        {
            Yaw += deltaX * 0.008f;
            Pitch = Math.Clamp(Pitch + deltaY * 0.008f, -1.48f, 1.48f);

            RaiseViewChanged();
        }

        /// <summary>
        /// 按滚轮缩放。
        /// 作用：放大或缩小整个点云。
        /// 目的：十万点挤在一起时，需要放大才能看清局部结构。
        /// 说明：缩放范围限制在 0.2~8 倍，超出后点会糊成一片或整个视图缩成一个点。
        /// </summary>
        public void ZoomBy(float factor)
        {
            Zoom = Math.Clamp(Zoom * factor, 0.2f, 8f);

            RaiseViewChanged();
        }

        /// <summary>恢复默认视角</summary>
        private void ResetView()
        {
            Yaw = 0.6f;
            Pitch = 0.45f;
            Zoom = 1f;

            RaiseViewChanged();
        }

        private void RaiseViewChanged()
        {
            OnPropertyChanged(nameof(ViewText));
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }

        #endregion
    }
}
