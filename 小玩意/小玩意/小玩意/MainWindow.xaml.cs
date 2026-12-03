using NLog;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using 小玩意.Model;
using 小玩意.ViewModel;

namespace 小玩意
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        // 定义全局Mutex名称（确保唯一性）
        private const string MutexName = "Global\\YourCompanyName_YourAppName_UniqueMutexIdentifier";

        // 静态Mutex变量
        //private static Mutex mutex;
        private readonly Dictionary<string, Page> _pageCache = new Dictionary<string, Page>();


        private static readonly Logger logger = LogManager.GetCurrentClassLogger();

        public static ReadIniModel readIniModel = new ReadIniModel();

        public MainWindow()
        {

            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            InitializeComponent();

            this.MaxHeight = SystemParameters.PrimaryScreenHeight;
            // 默认导航到首页
            NavigateToPage("ConnectDevice.xaml", null);

            logger.Info("程序启动成功！");
            //readIniModel = ReadExecl.ReadIniFile();

        }
        /// <summary>
        /// 绑定到按钮的导航事件
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void NavigateToPage(object sender, RoutedEventArgs e)
        {
            Button button = sender as Button;
            if (button.CommandParameter != null)
            {
                string pageName = $"{button.CommandParameter.ToString()}.xaml";
                NavigateToPage(pageName, button);
                logger.Info($"导航到页面: {pageName}");
            }
            else
            {
                ErrorViewModel.Errornotice("不存在的导航页面！", true, 1);
            }
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="pageName"></param>
        /// <param name="navButton"></param>
        private void NavigateToPage(string pageName, Button navButton)
        {
            // 高亮当前选中的导航按钮
            HighlightNavButton(navButton);




            // 从缓存中获取或创建页面
            if (!_pageCache.TryGetValue(pageName, out Page page))
            {
                try
                {
                    // 第一次创建
                    var uri = new Uri(pageName, UriKind.Relative);
                    page = (Page)Application.LoadComponent(uri); // 等价于 new Page()
                    _pageCache[pageName] = page;
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"加载页面失败: {pageName}");
                    ErrorViewModel.Errornotice($"页面加载失败: {ex.Message}", true, 1);
                    return;
                }
            }

            //// 使用动画过渡效果导航到页面
            //DoubleAnimation fadeOut = new DoubleAnimation
            //{
            //    From = 1,
            //    To = 0,
            //    Duration = TimeSpan.FromSeconds(0.2)
            //};

            // 使用动画过渡
            DoubleAnimation fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(0.2));
            fadeOut.Completed += (_, __) =>
            {
                MainFrame.Content = page; // 直接设置 Content，避免重新实例化

                DoubleAnimation fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.3));
                MainFrame.BeginAnimation(OpacityProperty, fadeIn);
            };

            MainFrame.BeginAnimation(OpacityProperty, fadeOut);


            //fadeOut.Completed += (_, _) =>
            //{
            //    MainFrame.Navigate(new System.Uri(pageName, System.UriKind.Relative));

            //    DoubleAnimation fadeIn = new DoubleAnimation
            //    {
            //        From = 0,
            //        To = 1,
            //        Duration = TimeSpan.FromSeconds(0.3)
            //    };
            //    MainFrame.BeginAnimation(OpacityProperty, fadeIn);
            //};

            //MainFrame.BeginAnimation(OpacityProperty, fadeOut);
        }
        /// <summary>
        /// 高亮当前选中的导航按钮。
        /// 作用：把其余按钮的文字恢复成黑色，再把当前按钮染成主题蓝。
        /// 目的：导航栏有多个入口，如果不复位，会同时有好几个按钮保持蓝色，
        ///      操作员就看不出当前停在哪一页了。
        /// 注意：这里逐个重置而不是遍历，是因为按钮不在同一个容器里，
        ///      遍历要额外做可视化树查找，反而更容易出错。
        /// </summary>
        /// <summary>
        /// 高亮当前导航按钮。
        /// 作用：把导航区所有按钮的文字恢复成黑色，再把选中的那个改成蓝色。
        /// 目的：原实现逐个写死按钮名（ConnectDevice、AxisNav……），每新增一个导航按钮
        ///      都必须记得在这里补一行，否则新按钮点过之后颜色不会被复位——
        ///      表现为"点过数据图表，再点别的页面，数据图表还是蓝的"。
        ///      改成按容器遍历后，新增按钮不需要再改动这里。
        /// 说明：虽然当前所有按钮都套了同一套模板，但样式里的 Foreground 是白色，
        ///      与这里的黑色复位不一致；统一按黑色复位，选中项用蓝色，视觉上才有明确区分。
        /// </summary>
        /// <param name="activeButton">当前选中的按钮；为空时只做复位</param>
        private void HighlightNavButton(Button? activeButton)
        {
            // 作用：逐个复位为黑色。
            // 目的：只处理按钮类型，容器里若以后混入分隔线之类的元素不受影响。
            foreach (object child in NavButtonPanel.Children)
            {
                if (child is Button button)
                {
                    button.Foreground = new SolidColorBrush(Colors.Black);
                }
            }

            // 高亮当前按钮
            if (activeButton is not null)
            {
                activeButton.Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5));
            }
        }

    }
}