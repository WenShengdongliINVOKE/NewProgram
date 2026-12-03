using System.Windows.Controls;
using 小玩意.ViewModel;

namespace 小玩意
{
    /// <summary>
    /// 数据采集页。
    /// 作用：承载点位表格，并在页面可见期间定时刷新读数。
    /// 目的：页面本身只负责生命周期——何时开始读、何时停下；
    ///      读什么、怎么判越界都属于视图模型的职责，
    ///      放在这里会让界面代码和业务逻辑纠缠在一起。
    /// </summary>
    public partial class DataAcquisition : Page
    {
        private readonly DataAcquisitionViewModel _viewModel;

        public DataAcquisition()
        {
            InitializeComponent();

            _viewModel = new DataAcquisitionViewModel();
            DataContext = _viewModel;

            // 作用：把刷新定时器与页面可见状态绑定。
            // 目的：MainWindow 会缓存页面实例，切走时页面并不销毁；
            //      不停表的话，切到别的页面后仍在后台每秒读一遍 PLC，
            //      既占通讯资源，也会让日志被刷新记录刷满。
            Loaded += (_, _) => _viewModel.Start();
            Unloaded += (_, _) => _viewModel.Stop();
        }
    }
}
