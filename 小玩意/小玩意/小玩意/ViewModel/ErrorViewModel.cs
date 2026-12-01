using CommunityToolkit.Mvvm.ComponentModel;
using System.IO;
using System.Windows.Media;

namespace 小玩意.ViewModel
{
    /// <summary>
    /// 报错弹窗。
    /// 作用：保存提示文字、文字颜色与两张配图，供 ErrorBox 绑定。
    /// 目的：字段都是静态的，是因为弹窗由任意线程、任意位置触发，
    ///      而每次都会 new 一个新的 ErrorBox 实例；用静态字段传值可以避免
    ///      每处调用都要把参数逐个塞进构造函数。
    /// </summary>
    internal class ErrorViewModel : ObservableObject
    {
        /// <summary>
        /// GIF 素材目录。
        /// 作用：统一以 exe 所在目录为基准定位图片。
        /// 目的：原实现用 Environment.CurrentDirectory 再截掉固定长度（Length - 24）反推程序目录，
        ///      目录名长度一变、或从别的位置启动，Substring 就会抛异常，
        ///      或者拼出一条不存在的路径——表现是弹窗里只有文字、配图位置一片空白。
        ///      改用 AppContext.BaseDirectory 后与启动方式无关，部署到哪都能找到素材。
        /// </summary>
        private static readonly string GifRoot = Path.Combine(AppContext.BaseDirectory, "GIF");

        private static string _path1 = string.Empty;

        /// <summary>主配图路径</summary>
        public string Path1 { get => _path1; set => SetProperty(ref _path1, value); }

        private static string _errorText = string.Empty;

        /// <summary>提示正文</summary>
        public string ErrorText { get => _errorText; set => SetProperty(ref _errorText, value); }

        private static Brush _colors = new SolidColorBrush(Colors.Red);

        /// <summary>
        /// 文字颜色。
        /// 作用：区分错误（红）与普通提示（黑）。
        /// 目的：同一个弹窗承载两种语义，靠颜色比靠加图标更快被识别。
        /// </summary>
        public Brush Color { get => _colors; set => SetProperty(ref _colors, value); }

        public ErrorViewModel()
        {
        }

        /// <summary>
        /// 弹出提示框。
        /// 作用：设置文字与配色、挑选配图，然后显示弹窗。
        /// 目的：全项目统一走这一个入口，避免各处自己 new 窗口导致样式和行为不一致。
        /// </summary>
        /// <param name="str">提示内容</param>
        /// <param name="b">true 为错误（红字），false 为普通提示（黑字）</param>
        /// <param name="number">错误等级，决定用哪一对配图</param>
        public static void Errornotice(string str, bool b, int number)
        {
            SetGIFWindow(number);
            _errorText = str;
            _colors = new SolidColorBrush(b ? Colors.Red : Colors.Black);

            ErrorBox errorBox = new ErrorBox();
            errorBox.Show();
        }

        /// <summary>
        /// 按等级挑选配图。
        /// 作用：给提示框选一张 GIF。
        /// 目的：1~4 级是"出问题"类的提示，用哭脸图更贴切；其余等级用轻松一些的图。
        ///      原实现给每个等级还配了第二张图，但两张动画同时循环会互相抢注意力，
        ///      界面已改为只显示一张，这里同步去掉多余的路径设置。
        /// </summary>
        private static void SetGIFWindow(int number)
        {
            _path1 = number is >= 1 and <= 4
                ? Gif("边哭边吃橘子.gif")
                : Gif("提可乐.gif");
        }

        /// <summary>拼出 GIF 的完整路径</summary>
        private static string Gif(string fileName) => Path.Combine(GifRoot, fileName);
    }
}
