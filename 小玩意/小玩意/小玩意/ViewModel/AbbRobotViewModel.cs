using ABB.Robotics.Controllers;
using ABB.Robotics.Controllers.Discovery;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NLog;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using 小玩意.Comm;
using 小玩意.Model;

namespace 小玩意.ViewModel
{
    /// <summary>
    /// 机器人页的视图模型。
    /// 作用：驱动「扫描局域网 → 列出控制器 → 选一台 → 连接」这条流程。
    /// 目的：机器人和其他设备不一样——它不在配置表里，名称、IP、系统名只有扫描之后才知道。
    ///      所以这个页面必须由扫描开始，而不是像 PLC 那样直接读 Excel。
    /// 说明：原实现有三处问题，这次一并改掉：
    ///      1) 构造函数里 new 一个通讯对象就扫描全网并 ConnAllRobot 连接所有机器人，
    ///         操作员既没机会选，也看不到任何进度；
    ///      2) 常驻 while(true) 循环在后台空转，而它依赖的点位集合从来没有数据源；
    ///      3) 扫描结果没有默认选中项，列表摆在那里但右侧永远是空的。
    /// </summary>
    class AbbRobotViewModel : ObservableObject
    {
        private static readonly Logger logger = LogManager.GetCurrentClassLogger();

        /// <summary>机器人通讯对象，整个页面共用一个（内部持有当前连接会话）</summary>
        private readonly AbbRobotCommunication _robot = new();

        public AbbRobotViewModel()
        {
            ScanCommand = new RelayCommand(StartScan, () => !IsScanning);
            ConnectCommand = new RelayCommand(StartConnect,
                () => SelectedSide is not null && !IsConnected && !IsConnecting);

            // 作用：进页面就扫一次。
            // 目的：扫描本身要几百毫秒到几秒，等操作员先点一下才开始，页面会先空一阵；
            //      自动扫一次能让列表尽快出来，同时保留「重新扫描」按钮应对控制器后上电的情况。
            StartScan();
        }

        #region 集合

        /// <summary>扫描到的机器人列表</summary>
        public ObservableCollection<AbbRobotModel> RobotModels { get; } = new();

        /// <summary>
        /// 机器人点位。
        /// 说明：目前没有数据源——变量表第 3 张工作表的读取在 ReadExecl 里是被注释掉的，
        ///      所以这里会一直是空集合。等点位配置确定后在这里接入轮询即可。
        /// </summary>
        public ObservableCollection<AbbRobotValueModel> AbbRobotValueModels { get; } = new();

        #endregion

        #region 选中与状态

        private AbbRobotModel? _selectedSide;

        /// <summary>当前选中的机器人</summary>
        public AbbRobotModel? SelectedSide
        {
            get => _selectedSide;
            set
            {
                if (!SetProperty(ref _selectedSide, value)) return;

                // 换了一台就等于换了连接目标，之前的连接状态不再成立
                IsConnected = false;
                if (value is not null) StatusText = $"已选择 {value.Name}，点「连接」建立会话";

                OnPropertyChanged(nameof(ConnectedText));
                (ConnectCommand as RelayCommand)?.NotifyCanExecuteChanged();
            }
        }

        private bool _isScanning;

        /// <summary>是否正在扫描</summary>
        public bool IsScanning
        {
            get => _isScanning;
            private set
            {
                if (!SetProperty(ref _isScanning, value)) return;
                OnPropertyChanged(nameof(ScanButtonText));
                (ScanCommand as RelayCommand)?.NotifyCanExecuteChanged();
            }
        }

        private bool _isConnecting;

        /// <summary>是否正在连接</summary>
        public bool IsConnecting
        {
            get => _isConnecting;
            private set
            {
                if (!SetProperty(ref _isConnecting, value)) return;
                OnPropertyChanged(nameof(ConnectButtonText));
                (ConnectCommand as RelayCommand)?.NotifyCanExecuteChanged();
            }
        }

        private bool _isConnected;

        /// <summary>当前选中的机器人是否已连接</summary>
        public bool IsConnected
        {
            get => _isConnected;
            private set
            {
                if (!SetProperty(ref _isConnected, value)) return;
                OnPropertyChanged(nameof(ConnectedText));
                OnPropertyChanged(nameof(ConnectButtonText));
                (ConnectCommand as RelayCommand)?.NotifyCanExecuteChanged();
            }
        }

        private string _statusText = "准备就绪";

        /// <summary>底部状态栏文字</summary>
        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        /// <summary>扫描按钮上的文字，扫描期间变成「扫描中…」</summary>
        public string ScanButtonText => IsScanning ? "扫描中…" : "重新扫描";

        /// <summary>连接按钮上的文字</summary>
        public string ConnectButtonText => IsConnecting ? "连接中…" : IsConnected ? "已连接" : "连接选中机器人";

        /// <summary>连接状态文字，显示在列表卡片标题旁</summary>
        public string ConnectedText => SelectedSide is null
            ? "未选择机器人"
            : IsConnected ? $"{SelectedSide.Name} 已连接" : $"{SelectedSide.Name} 未连接";

        #endregion

        #region 命令

        public ICommand ScanCommand { get; }

        public ICommand ConnectCommand { get; }

        /// <summary>
        /// 扫描局域网内的机器人。
        /// 作用：后台执行扫描，完成后回到界面线程刷新列表并默认选中第一台。
        /// 目的：扫描是阻塞的网络操作，放界面线程会直接假死；
        ///      而刷新列表必须回界面线程，ObservableCollection 跨线程修改会抛异常。
        /// </summary>
        private void StartScan()
        {
            if (IsScanning) return;

            IsScanning = true;
            StatusText = "正在扫描局域网内的 ABB 控制器…";

            Task.Run(() =>
            {
                // 作用：扫描异常不往外抛。
                // 目的：Scan() 内部已经把异常收口成空数组，这里再兜一层是为了防止
                //      Task 里的异常没人观察、直接变成"进程无声退出"。
                ControllerInfo[] found;
                try
                {
                    found = _robot.Scan();
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "扫描机器人时发生未预期异常");
                    found = Array.Empty<ControllerInfo>();
                }

                Application.Current?.Dispatcher.Invoke(() =>
                {
                    RobotModels.Clear();

                    int index = 1;
                    foreach (ControllerInfo info in found)
                    {
                        RobotModels.Add(new AbbRobotModel
                        {
                            Id = (index++).ToString(),
                            Name = info.Name,
                            IPAddress = info.IPAddress?.ToString() ?? string.Empty,
                            SystemVersion = info.Version?.ToString() ?? string.Empty,
                            IsVirtual = info.IsVirtual
                        });
                    }

                    // 作用：默认选中第一台。
                    // 目的：扫描完列表是满的但右侧一片空白，操作员还得再点一下才知道有没有选中；
                    //      预选第一台能让「连接」按钮立刻可用。
                    SelectedSide = RobotModels.FirstOrDefault();

                    IsScanning = false;
                    StatusText = found.Length > 0
                        ? $"扫描到 {found.Length} 台机器人，确认后点「连接」"
                        : "未扫描到机器人：请检查控制器是否上电、与上位机是否在同一网段";
                });
            });
        }

        /// <summary>
        /// 连接当前选中的机器人。
        /// 作用：后台建立会话并登录，完成后把结果写回状态。
        /// 目的：连接同样是阻塞操作（含登录与取任务），放界面线程会卡住整个窗口。
        /// </summary>
        private void StartConnect()
        {
            AbbRobotModel? target = SelectedSide;

            if (target is null || IsConnecting || IsConnected) return;

            IsConnecting = true;
            StatusText = $"正在连接 {target.Name}…";

            Task.Run(() =>
            {
                bool ok = false;

                try
                {
                    ok = _robot.ConnRobot(target.Name);
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"连接机器人 {target.Name} 时发生未预期异常");
                }

                Application.Current?.Dispatcher.Invoke(() =>
                {
                    IsConnecting = false;
                    IsConnected = ok;
                    StatusText = ok
                        ? $"已连接 {target.Name}，可以开始读写 RAPID 变量"
                        : $"连接 {target.Name} 失败：请确认控制器在线、且上位机有访问权限（详见日志）";
                });
            });
        }

        #endregion
    }
}
