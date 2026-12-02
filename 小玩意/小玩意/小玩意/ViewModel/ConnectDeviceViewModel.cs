using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NLog;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.IO.Ports;
using 小玩意.Comm;
using 小玩意.Model;

namespace 小玩意.ViewModel
{
    /// <summary>
    /// 连接设备页的视图模型。
    /// 作用：构建左侧导航树（PLC 品牌 / 机器人 / 通用通讯），并驱动右侧的品牌详情面板。
    /// 目的：让「有哪些设备可连」由代码里的品牌类决定，界面只负责展示；
    ///      这样新增一个 PLC 品牌时，界面完全不用改。
    /// </summary>
    public partial class ConnectDeviceViewModel : ObservableObject
    {
        private static readonly Logger logger = LogManager.GetCurrentClassLogger();

        /// <summary>
        /// 已建立的 PLC 连接实例，由连接池统一持有。
        /// 作用：保存连接对象，供页面切换后继续使用。
        /// 目的：这里原来是一个 public static 字段，S7CommViewModel 直接读它来刷新点位——
        ///      两个视图模型靠一个可写的静态字段通信，既没有归属（谁创建、谁释放不清楚），
        ///      也让"必须先打开本页"成了隐式前提。
        ///      改成显式服务后，依赖通过构造参数传给详情模型，读写都在同一个受锁保护的集合里。
        /// </summary>
        private readonly PlcConnectionPool _pool;

        /// <summary>左侧导航的三个分组</summary>
        public ObservableCollection<DeviceNavItem> NavGroups { get; } = new();

        private DeviceNavItem? _selectedItem;

        /// <summary>
        /// 当前选中的导航项。
        /// 作用：右侧面板的所有内容都跟着它变。
        /// 目的：把「选中了什么」保存在视图模型里，界面切换、刷新时才不会丢失当前上下文。
        /// </summary>
        public DeviceNavItem? SelectedItem
        {
            get => _selectedItem;
            set
            {
                if (!SetProperty(ref _selectedItem, value)) return;

                RaiseSelectionChanged();
                RefreshProtocolPanel();
                WakeUpPlcDetail();
            }
        }

        public ConnectDeviceViewModel()
        {
            // 作用：确保配置已加载（幂等，内部加锁）。
            // 目的：加载责任已移到 InitDevice.EnsureLoaded，
            //      这样其他页面（如 PLC 信息页）先打开时也能拿到设备，不再依赖本页先被创建。
            InitDevice.EnsureLoaded();

            // 作用：取全局共享的连接池。
            // 目的：连接设备页建好的连接，详情面板要能按地址查到；
            //      两处用同一个池实例，读写的才是同一份数据。
            _pool = PlcConnectionPool.Shared;

            BuildNavigation();

            // 作用：页面初始化完成后立即按配置自动连接。
            // 目的：界面上的「连接选中设备」按钮已移除，改为进页面即连；
            //      只连设备表「是否连接」列为 TRUE 的设备，避免为没接线的设备白等驱动超时。
            AutoConnectAll();

            // 作用：默认选中第一个 PLC 品牌。
            // 目的：原来打开页面时没有任何选中项，详情模型为 null，
            //      整块「PLC 详细信息」区域处于 Collapsed 状态，看到的就是一片空白，
            //      很容易误以为点位没有加载——实际上要先点一下左侧品牌才会出现。
            //      连接已经改为后台自动进行，这里同步选中默认品牌，进页面就能看到设备与点位。
            SelectDefaultCategory();

            logger.Info("连接设备页初始化完成");
        }

        /// <summary>
        /// 默认选中导航里的第一个 PLC 品牌。
        /// 作用：把右侧详情面板直接撑开，省掉用户先去左侧点一下的动作。
        /// 目的：默认项必须落在「带设备类别的分组」上——机器人节点不携带类别，
        ///      选中它不会创建详情模型，右侧只会显示一句提示。
        /// </summary>
        private void SelectDefaultCategory()
        {
            DeviceNavItem? first = NavGroups.FirstOrDefault(n => n.Category is not null);

            if (first is not null) SelectedItem = first;
        }

        #region 右侧面板的派生属性

        /// <summary>是否有选中项，用来在「空状态提示」和「详情面板」之间切换</summary>
        public bool HasSelection => SelectedItem is not null;

        public string SelectedTitle => SelectedItem?.Title ?? "未选择设备";

        public string SelectedSubtitle => SelectedItem?.Subtitle ?? string.Empty;

        public string SelectedProtocol => SelectedItem?.Protocol ?? string.Empty;

        public string SelectedDescription => SelectedItem?.Description ?? "从左侧选择一项，查看它的通讯方式和设备清单。";

        /// <summary>导航徽标文字，右侧面板顶部也复用一个，保持视觉一致</summary>
        public string SelectedBadge => SelectedItem?.Badge ?? "--";

        /// <summary>
        /// 选中的是不是一个带设备类别的分组（PLC 设备 / 其他设备）。
        /// 作用：决定右侧是否展开设备清单与点位。
        /// 目的：导航改成按类别组织之后，"选中项"就是类别分组本身；
        ///      原来判断的是"选中了某个 PLC 品牌"，那个维度已经不存在了。
        /// </summary>
        public bool IsDeviceCategorySelected => SelectedItem is { Kind: DeviceNavKind.Group, Category: not null };

        /// <summary>选中的是分组标题</summary>
        public bool IsGroupSelected => SelectedItem?.Kind == DeviceNavKind.Group;

        private string _connectionStateText = "未连接";

        /// <summary>连接状态文字，连接动作结束后更新</summary>
        public string ConnectionStateText
        {
            get => _connectionStateText;
            private set => SetProperty(ref _connectionStateText, value);
        }

        /// <summary>导航栏底部的统计文字</summary>
        public string NavSummary
        {
            get
            {
                int brandCount = NavGroups.Where(g => g.Kind == DeviceNavKind.Group)
                                          .SelectMany(g => g.Children)
                                          .Count();
                return $"{brandCount} 个品牌 / {NavGroups.Count} 类设备";
            }
        }

        #endregion

        #region 通讯协议与连接参数

        /// <summary>
        /// 当前品牌可选的协议列表。
        /// 作用：供界面下拉框绑定，内容随选中的品牌变化。
        /// 目的：初始为空是刻意为之——没选品牌前无从判断该用哪些协议；
        ///      选中品牌后由 ApplyProtocolFilter 填入「专属协议 + 公有协议」。
        /// </summary>
        public ObservableCollection<ProtocolOption> Protocols { get; } = new();

        private ProtocolOption? _currentProtocol;

        /// <summary>
        /// 当前选中的协议选项。
        /// 作用：默认取配置文件识别出的结果，也允许操作员手动改。
        /// 目的：配置表里的「连接方式」一栏往往写得含糊（例如只写"以太网"），
        ///      识别不准时需要一个能人工指定的入口。
        /// 注意：与上面那个只读的 SelectedProtocol（协议名文字，用于顶部标签）区分开，
        ///      这里是完整的选项对象，供下拉框绑定。
        /// </summary>
        public ProtocolOption? CurrentProtocol
        {
            get => _currentProtocol;
            set
            {
                if (!SetProperty(ref _currentProtocol, value)) return;

                OnPropertyChanged(nameof(CurrentProtocolDescription));
            }
        }

        /// <summary>选中协议的说明文字，显示在协议下拉框下方</summary>
        public string CurrentProtocolDescription => CurrentProtocol?.Description ?? string.Empty;

        private string _detectedProtocolText = "未选择 PLC 设备";

        /// <summary>配置文件识别结果的一句话说明</summary>
        public string DetectedProtocolText
        {
            get => _detectedProtocolText;
            private set => SetProperty(ref _detectedProtocolText, value);
        }

        private S7Model? _currentDevice;

        /// <summary>
        /// 当前品牌对应的设备配置。
        /// 作用：界面上展示的 IP、端口、串口号都从它取值。
        /// 目的：一个品牌可能配了多台设备，这里取第一台作为代表并注明总数，
        ///      避免让人误以为该品牌只配了一台。
        /// </summary>
        public S7Model? CurrentDevice
        {
            get => _currentDevice;
            private set
            {
                if (!SetProperty(ref _currentDevice, value)) return;

                OnPropertyChanged(nameof(HasCurrentDevice));
                OnPropertyChanged(nameof(ParamDeviceName));
                OnPropertyChanged(nameof(ParamIp));
                OnPropertyChanged(nameof(ParamPort));
                OnPropertyChanged(nameof(ParamSerialPort));
                OnPropertyChanged(nameof(ParamBaudRate));
            }
        }

        /// <summary>是否找到了可展示的设备配置</summary>
        public bool HasCurrentDevice => CurrentDevice is not null;

        /// <summary>设备名称</summary>
        public string ParamDeviceName => CurrentDevice?.DeviceName ?? "—";

        /// <summary>
        /// IP 地址。
        /// 作用：展示配置表里的地址。
        /// 目的：串口设备没有 IP，这里显示「未使用」而不是留空，
        ///      让操作员能区分「没配」和「这类设备本来就不需要」。
        /// </summary>
        public string ParamIp => string.IsNullOrWhiteSpace(CurrentDevice?.S7Address)
            ? "未使用" : CurrentDevice!.S7Address!;

        /// <summary>端口号</summary>
        public string ParamPort => CurrentDevice is { Port: > 0 } device ? device.Port.ToString() : "未使用";

        /// <summary>串口号</summary>
        public string ParamSerialPort => string.IsNullOrWhiteSpace(CurrentDevice?.SerialPortName)
            ? "未使用" : CurrentDevice!.SerialPortName!;

        /// <summary>
        /// 波特率。
        /// 作用：展示串口的波特率。
        /// 目的：只在使用串口时才有意义，所以串口号为空时统一显示「未使用」，
        ///      而不是把默认值 9600 显示出来误导人。
        /// </summary>
        public string ParamBaudRate => CurrentDevice is { BaudRate: > 0 } device
                                       && !string.IsNullOrWhiteSpace(CurrentDevice.SerialPortName)
            ? device.BaudRate.ToString() : "未使用";

        /// <summary>
        /// 刷新右侧的协议摘要。
        /// 作用：按当前选中的设备类别，统计该类别的设备台数与涉及到的协议。
        /// 目的：原来这里按"品牌"找设备、再把协议预填进下拉框，供操作员手动改。
        ///      现在连接方式已经在配置表里写明协议，且连接是自动发起的，手动选协议没有意义；
        ///      导航也不再按品牌组织，所以改成只做统计展示。
        /// 说明：一个类别下可能混着多种协议（例如 PLC 组里既有 S7 也有 ModbusTCP），
        ///      所以这里做去重统计，而不是取第一台设备代表整组——那会显示成"全组都是 S7"。
        /// </summary>
        private void RefreshProtocolPanel()
        {
            // 参数区不再指向某台具体设备：类别下有多台，用第一台代表会误导
            CurrentDevice = null;

            if (SelectedItem is not { Category: { } category })
            {
                ApplyProtocolFilter(null);
                DetectedProtocolText = "选择一个设备类别查看该类别下的设备";
                return;
            }

            ApplyProtocolFilter(null);

            List<S7Model> devices = (InitDevice.DeviceModels ?? new List<S7Model>())
                .Where(d => d.Category == category)
                .ToList();

            if (devices.Count == 0)
            {
                DetectedProtocolText = $"没有类别为「{category}」的设备";
                return;
            }

            string protocols = string.Join("、", devices
                .Select(d => ProtocolCatalog.GetDisplayName(ProtocolCatalog.Detect(d)))
                .Distinct());

            DetectedProtocolText = $"{devices.Count} 台设备 · 协议：{protocols}";
        }


        /// <summary>
        /// 按品牌重建协议下拉的内容。
        /// 作用：清空现有项，填入该品牌专属协议与公有协议。
        /// 目的：ComboBox 绑定的是这个集合实例，重建内容后下拉会立刻跟着变；
        ///      若改成"换一个新集合"则会丢失绑定。传 null 表示没选品牌，只剩公有协议。
        /// </summary>
        private void ApplyProtocolFilter(string? brandKey)
        {
            IReadOnlyList<ProtocolOption> allowed = ProtocolCatalog.ForBrand(brandKey);

            Protocols.Clear();
            foreach (ProtocolOption option in allowed)
            {
                Protocols.Add(option);
            }

            // 列表重建后原选中项已不在集合中，先清空，避免下拉框显示一个已不存在的协议
            CurrentProtocol = null;
        }

        #endregion

        #region 导航构建

        /// <summary>
        /// 构建左侧导航树。
        /// 作用：把 PLC 品牌、机器人、通用通讯三类内容装进三个可展开的分组。
        /// 目的：分组来自配置表的「设备类别」列，所以这里不需要写死任何设备名，
        ///      新增品牌类后导航会自动多一项。
        /// </summary>
        private void BuildNavigation()
        {
            NavGroups.Clear();

            // 作用：按配置里的「设备类别」分组，一组一类设备。
            // 目的：原来按品牌建导航（西门子 / 三菱 / 松下…），等于把"厂商"当成了组织维度。
            //      但厂商并不决定怎么通讯——真正决定的是「连接方式」那一列写的协议；
            //      按品牌拆还会把同一类设备打散到多个节点，现场找一台机器得先想它是什么牌子。
            //      改成按类别分组后，结构与操作员的认知一致：这是 PLC，那是其他设备。
            var categories = (InitDevice.DeviceModels ?? new List<S7Model>())
                .GroupBy(d => d.Category)
                .OrderBy(g => string.Equals(g.Key, "PLC", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ToList();

            foreach (var categoryGroup in categories)
            {
                bool isPlc = string.Equals(categoryGroup.Key, "PLC", StringComparison.OrdinalIgnoreCase);

                NavGroups.Add(new DeviceNavItem
                {
                    Kind = DeviceNavKind.Group,
                    Title = isPlc ? "PLC 设备" : $"{categoryGroup.Key}设备",
                    Badge = isPlc ? "PLC" : "DEV",
                    Subtitle = $"{categoryGroup.Count()} 台",
                    Category = categoryGroup.Key,
                    Protocol = "按类别",
                    Description = isPlc
                        ? "配置表中类别为 PLC 的全部设备，选中后在右侧查看设备清单与实时点位。"
                        : $"配置表中类别为「{categoryGroup.Key}」的设备。",
                    IsExpanded = true
                });
            }

            // 机器人：不在配置表里——名称、IP、系统名只有扫描之后才知道，
            // 所以单独给一个固定入口，右侧提示去机器人页面发现控制器
            NavGroups.Add(new DeviceNavItem
            {
                Kind = DeviceNavKind.Robot,
                Title = "机器人",
                Badge = "ABB",
                Subtitle = "需扫描",
                Protocol = "RobotStudio SDK",
                Description = "机器人不在配置表中，需在「机器人」页面扫描局域网发现控制器后再连接。",
                IsExpanded = true
            });
        }

        #endregion

        #region 选中与连接

        private S7CommViewModel? _plcDetail;

        /// <summary>
        /// PLC 详细信息面板的视图模型。
        /// 作用：承载下方 PlcDetailPanel 要显示的设备列表与实时点位。
        /// 目的：只在选中 PLC 品牌时才创建——它内部会启动常驻读取循环，
        ///      提前创建等于让它在后台空转、白占一个 PLC 连接。
        /// </summary>
        /// <summary>
        /// 承载下方 PlcDetailPanel 要显示的设备列表与实时点位。
        /// 说明：这里刻意做成只读属性 + 手动发通知，而不是走 SetProperty。
        ///      原因是要支持「强制刷新」——从有详情切到无详情时值都是 null，
        ///      SetProperty 会判定为未变化而不通知，界面就会停在上一块面板上不收起。
        /// </summary>
        public S7CommViewModel? PlcDetail => _plcDetail;

        /// <summary>
        /// 当前选中项是否应当显示 PLC 详细信息面板。
        /// 作用：决定下方是显示设备清单与点位，还是显示"暂无数据"的提示。
        /// 目的：原来这里限定只有西门子才显示，其余品牌即使通讯类已经就绪也看不到设备清单；
        ///      现在六个品牌的通讯实现都已具备，凡是 PLC 品牌就应当能展开看设备和点位。
        /// </summary>
        public bool CanShowPlcDetail => SelectedItem is { Category: not null };

        /// <summary>
        /// 唤醒或收起 PLC 详细信息面板。
        /// 作用：每次选中 PLC 品牌都新建一个详情模型；切到非 PLC 项时停掉并清空。
        /// 目的：原先的实现是"复用同一个实例、只切换品牌过滤条件"，但切到分组节点时
        ///      旧实例已被 Stop()，再切回品牌会落到复用分支、用一个已经停掉的模型——
        ///      表现就是第一次点品牌能看到参数与点位，点一下分组再点回来就全空了。
        ///      直接重建最省心：状态全新，读取循环重新启动，不会残留上一次的选中设备与点位。
        /// 说明：非 PLC 项（分组节点、机器人、通用通讯）确实要清空，
        ///      否则面板会停留在上一个品牌的内容上，看起来像还选中着那个品牌。
        /// </summary>
        private void WakeUpPlcDetail()
        {
            OnPropertyChanged(nameof(CanShowPlcDetail));

            // 停掉旧模型的常驻读取循环。不停的话，每切一次类别就多一条循环，
            // 几条循环同时读同一批设备，值会来回跳，CPU 也被白占。
            _plcDetail?.Stop();

            if (SelectedItem is not { Category: { } category })
            {
                _plcDetail = null;

                // 作用：强制发一次属性变更通知。
                // 目的：PlcDetail 走的是 SetProperty，值相等时不通知；这里字段被直接置空，
                //      属性层察觉不到变化，界面会停在上一块面板上不收起。
                OnPropertyChanged(nameof(PlcDetail));
                return;
            }

            try
            {
                // 把连接池传进去：详情模型读的连接与本页建的是同一份；
                // 第一个参数是设备类别（PLC / 其他），由它筛选该类别下的设备
                _plcDetail = new S7CommViewModel(category, _pool);
                OnPropertyChanged(nameof(PlcDetail));
            }
            catch (Exception ex)
            {
                // 作用：把构造失败收口成"显示为空"。
                // 目的：构造里要读配置、起读取循环，任何一步抛异常都会中断整个选中流程，
                //      右侧变成没有任何提示的空白；这里至少留下日志并在状态栏说明原因。
                logger.Error(ex, $"创建「{category}」类别的详情模型失败");
                _plcDetail = null;
                OnPropertyChanged(nameof(PlcDetail));
                ConnectionStateText = "详情面板加载失败，详见日志";
            }
        }

        /// <summary>
        /// 页面被切走时挂起。
        /// 作用：停掉详情模型的常驻读取循环，并释放面板引用。
        /// 目的：页面实例由 MainWindow 缓存，切走并不会销毁它；
        ///      不停循环的话，程序停在「轴控制」页时后台仍在每 300ms 读一次 PLC，
        ///      既占着一个控制器连接，也白白烧 CPU。
        /// </summary>
        public void Suspend()
        {
            if (_plcDetail is null) return;

            _plcDetail.Stop();
            _plcDetail = null;
            OnPropertyChanged(nameof(PlcDetail));
        }

        /// <summary>
        /// 页面重新显示时恢复。
        /// 作用：按当前选中项重建详情模型。
        /// 目的：Suspend 已经把旧模型的循环停掉，那个实例不能再用（循环已退出）；
        ///      不重建的话回到本页会看到一个空面板，用户会以为设备全丢了。
        /// </summary>
        public void Resume()
        {
            // 面板还在说明本次是首次显示（构造时已经建好），不必再重建一次
            if (PlcDetail is not null) return;

            WakeUpPlcDetail();
        }

        /// <summary>
        /// 选中项变化后，通知所有派生属性刷新。
        /// 作用：一次性把右侧面板依赖的属性都标脏。
        /// 目的：派生属性是计算得到的，不会自动收到变更通知；
        ///      漏掉任何一个，界面就会出现「标题变了但说明还是上一个品牌」这种错位。
        /// </summary>
        private void RaiseSelectionChanged()
        {
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(SelectedTitle));
            OnPropertyChanged(nameof(SelectedSubtitle));
            OnPropertyChanged(nameof(SelectedProtocol));
            OnPropertyChanged(nameof(SelectedDescription));
            OnPropertyChanged(nameof(SelectedBadge));
            OnPropertyChanged(nameof(IsDeviceCategorySelected));
            OnPropertyChanged(nameof(IsGroupSelected));

            // 作用：不再在切换品牌时重置连接状态。
            // 目的：连接现在是进页面时按配置自动建立的，状态表达的是"全局有多少台已连上"，
            //      不是某个品牌的状态。切换品牌时把它改回"未连接"，会让已经连上的设备
            //      看起来像没连——而这个数字本来也不会因为换了个品牌就变化。
        }

        /// <summary>
        /// 按配置自动连接设备。
        /// 作用：把设备表里「是否连接」列为 TRUE 的设备并行建连，并统计成功台数。
        /// 目的：界面上的「连接选中设备」按钮已移除。现场上位机是无人值守运行的，
        ///      开机后还要人工点一次才连上，中途重启也没人补点；改成按配置自动连接后，
        ///      操作员只需要看状态。只连标记为 TRUE 的设备，是因为调试阶段往往只接了其中几台，
        ///      全量连接会在没接线的设备上逐台等驱动超时，状态栏长时间停在"连接中"，
        ///      看起来和程序卡死没有区别。
        /// </summary>
        private void AutoConnectAll()
        {
            List<S7Model> devices = (InitDevice.DeviceModels ?? new List<S7Model>())
                .Where(d => d.AutoConnect)
                .ToList();

            if (devices.Count == 0)
            {
                ConnectionStateText = "没有需要自动连接的设备";
                logger.Info("设备表中没有标记为 TRUE 的设备，跳过自动连接");
                return;
            }

            ConnectionStateText = $"后台连接中（{devices.Count} 台）…";

            // 作用：用 Task.Run 并显式丢弃返回的 Task。
            // 目的：Task.Factory.StartNew 返回的 Task 没有任何人观察，
            //      并行连接里若有未预料的异常（例如 Parallel 自身的聚合异常），只会静默消失。
            //      Task.Run 语义更明确，异常由 App 里注册的 UnobservedTaskException 兜底记录。
            _ = Task.Run(() =>
            {
                int okCount = 0;

                // 作用：并行连接各台设备。
                // 目的：驱动连接是同步阻塞且带超时的，串行执行时总耗时等于所有设备超时之和——
                //      六台没接线的设备足以让状态栏停在"连接中"半分钟以上。
                //      每台设备用的是各自独立的驱动对象，彼此没有共享状态，并行是安全的。
                Parallel.ForEach(devices, device =>
                {
                    try
                    {
                        IPlccommiunctionCommand? comm = CreateDevice(device);

                        if (comm is null)
                        {
                            logger.Warn($"设备 {device.DeviceName}（型号 {device.DeviceBrand}）没有对应的通讯实现，已跳过");
                            return;
                        }

                        // 西门子构造时已经连过，这里再连是空操作；
                        // 其余品牌构造只建对象，必须显式连接，否则读点位会全部返回默认值
                        if (!comm.IsConnected) comm.Connect();

                        // 连接池内部已加锁，并会在写入前移除同地址的旧实例，
                        // 这里不必再自己 lock 或做 RemoveAll
                        _pool.Replace(comm.Address, comm);

                        if (comm.IsConnected) Interlocked.Increment(ref okCount);
                    }
                    catch (Exception ex)
                    {
                        // 单台失败不中断其余设备，某台地址写错不该让整条线都连不上
                        logger.Error(ex, $"自动连接设备失败：{device.DeviceName} / {device.S7Address}");
                    }
                });

                // 回到 UI 线程刷新：这些属性绑定在界面上，跨线程赋值会抛异常
                Application.Current?.Dispatcher.Invoke(() =>
                {
                    ConnectionStateText = okCount > 0
                        ? $"已自动连接 {okCount} / {devices.Count} 台"
                        : "自动连接失败（设备可能未上电）";
                });

                logger.Info($"自动连接完成：成功 {okCount} / 共 {devices.Count} 台");
            });
        }

        /// <summary>
        /// 按设备型号创建对应品牌的通讯对象。
        /// 作用：把「型号文字 → 通讯类」的映射集中到一处。
        /// 目的：这是全项目唯一需要知道"哪个品牌用哪个类"的地方；
        ///      分散在各调用处的话，新增品牌必须把所有连接入口都改一遍，漏一处就是某个入口连不上。
        /// </summary>
        /// <param name="device">设备配置</param>
        /// <returns>通讯对象；型号无法识别或缺少地址时返回 null</returns>
        private static IPlccommiunctionCommand? CreateDevice(S7Model device)
        {
            // 作用：按配置里的协议创建驱动，不再按品牌。
            // 目的：品牌只说明"哪家的设备"，真正决定怎么通讯的是协议。
            //      按品牌分派时，"禾川"要单独一个类、"台达"又得再来一个，
            //      而它们本质都是 ModbusTcpNet——同一套逻辑按品牌复制了 N 份。
            //      改成按协议分派后，所有走同一协议的设备共用一个实现。
            CommProtocol protocol = ProtocolCatalog.Detect(device);

            // 端口优先用配置值；没填时按协议默认端口兜底。
            // 用 0 去连不是"使用默认端口"，驱动会直接判定连接失败
            int port = device.Port > 0 ? device.Port : DefaultPort(protocol);

            try
            {
                switch (protocol)
                {
                    case CommProtocol.SiemensS7:
                        return WithIp(device, ip => new Siemens(device.CpuType, ip, device.S7Rack, device.S7Slot));

                    case CommProtocol.MitsubishiMc:
                        return WithIp(device, ip => new SanLing(ip, port));

                    case CommProtocol.PanasonicMc:
                        return WithIp(device, ip => new PanasonicComm(ip, port));

                    case CommProtocol.InovanceAm:
                        return WithIp(device, ip => new InovanceComm(ip, port));

                    case CommProtocol.OmronFins:
                        return WithIp(device, ip => new OmronComm(ip, port));

                    case CommProtocol.ModbusTcp:
                        return WithIp(device, ip => new ModbusTcpComm(ip, port));

                    case CommProtocol.Tcp:
                        return WithIp(device, ip => new TcpClient(ip, port));

                    case CommProtocol.ModbusRtu:
                        return CreateSerial(device);

                    default:
                        logger.Warn($"设备 {device.DeviceName} 的协议 {protocol} 暂无对应驱动");
                        return null;
                }
            }
            catch (Exception ex)
            {
                // 单个驱动构造失败（参数不合法等）不该让整批设备都连不上
                logger.Error(ex, $"设备 {device.DeviceName}（协议 {protocol}）创建通讯对象失败");
                return null;
            }
        }

        /// <summary>
        /// 地址非空时才创建驱动。
        /// 作用：统一挡住"没有 IP 却去建连"的情况。
        /// 目的：各驱动构造时直接拿 IP 用，传空串不会当场报错，而是在连接阶段超时；
        ///      那种失败看起来像"设备没上电"，实际原因是配置漏填，排查方向完全不同。
        /// </summary>
        private static IPlccommiunctionCommand? WithIp(S7Model device, Func<string, IPlccommiunctionCommand> factory)
        {
            if (string.IsNullOrWhiteSpace(device.S7Address)) return null;

            return factory(device.S7Address);
        }

        /// <summary>
        /// 创建串口 Modbus 驱动。
        /// 作用：把配置里的串口号与波特率映射到驱动参数，其余串口参数取工业现场最常见的组合。
        /// 目的：配置表只有串口号和波特率两列，没有校验位/停止位/数据位；
        ///      这里按 8-N-1（8 数据位、无校验、1 停止位）补齐。
        ///      现场设备如果不是这个组合，需要先在配置表加列，再从这里传进去。
        /// </summary>
        private static IPlccommiunctionCommand? CreateSerial(S7Model device)
        {
            if (string.IsNullOrWhiteSpace(device.SerialPortName)) return null;

            return new ModbusComm(
                baudRate: device.BaudRate > 0 ? device.BaudRate : 9600,
                portName: device.SerialPortName,
                parity: Parity.None,
                stopBits: StopBits.One,
                dataBits: 8,
                readTimeout: 1000);
        }

        /// <summary>配置未填端口时各协议使用的默认端口</summary>
        private static int DefaultPort(CommProtocol protocol) => protocol switch
        {
            CommProtocol.SiemensS7 => 102,
            CommProtocol.MitsubishiMc => 6000,
            CommProtocol.PanasonicMc => 5007,
            CommProtocol.InovanceAm => 502,
            CommProtocol.OmronFins => 9600,
            CommProtocol.ModbusTcp => 502,
            CommProtocol.Tcp => 5000,
            _ => 0
        };

        #endregion
    }
}
