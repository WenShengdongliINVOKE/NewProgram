using System.Windows.Controls;
using 小玩意.ViewModel;

namespace 小玩意
{
    /// <summary>
    /// AbbRobot.xaml 的交互逻辑
    /// </summary>
    public partial class AbbRobot : Page
    {



        public AbbRobot()
        {
            InitializeComponent();
            DataContext = new AbbRobotViewModel();

            // 作用：把页面显示状态与点位轮询绑定起来。
            // 目的：MainWindow 会缓存页面实例，切走时页面只是从可视树移除、并不会销毁；
            //      不停轮询的话，程序停在别的页面时仍在后台读机器人控制器。
            Loaded += (_, __) => (DataContext as AbbRobotViewModel)?.Resume();
            Unloaded += (_, __) => (DataContext as AbbRobotViewModel)?.Stop();
        }


    }

}

