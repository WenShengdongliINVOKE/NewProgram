using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NLog;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using 小玩意.Comm;
using 小玩意.Model;
using 小玩意.PlcModel;

namespace 小玩意.ViewModel
{
    /// <summary>
    /// 连接设备页的视图模型。
    /// 作用：构建左侧导航树（PLC 品牌 / 机器人 / 通用通讯），并驱动右侧的品牌详情面板。
    /// 目的：让「有哪些设备可连」由代码里的品牌类决定，界面只负责展示；
    ///      这样新增一个 PLC 品牌时，界面完全不用改。
    /// </summary>
    public partial class ConnectDeviceViweModel : ObservableObject
    {
        private static readonly Logger logger = LogManager.GetCurrentClassLogger();

        /// <summary>
        /// 已建立的 PLC 连接实例。
        /// 作用：保存连接对象，供页面切换后继续使用。
        /// 目的：S7CommViweModel 会读取这个静态列表来刷新点位，改成实例字段会导致那边拿不到数据。
        ///      类型用接口而不是 Siemens：接三菱、松下时可以直接往同一个集合里加，
        ///      读取方按 Address 筛出目标对象即可，不必为每个品牌再复制一份集合与查找逻辑。
        /// </summary>
        public static List<IPlccommiunctionCommand>? _siemens = new List<IPlccommiunctionCommand>();

        /// <summary>
        /// 配置是否已加载。
        /// 作用：保证 InitDevice 只执行一次。
        /// 目的：InitDevice 是往静态列表里追加数据的，页面每打开一次就 new 一次，
        ///      设备数量会成倍膨胀（这也是原来界面里设备重复的根源）。
        /// </summary>
        private static bool _configLoaded;

        /// <summary>左侧导航的三个分组</summary>
        public ObservableCollection<DeviceNavItem> NavGroups { get; } = new();

        /// <summary>连接当前选中品牌的命令</summary>
        public ICommand ConnectCommand { get; }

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

        public ConnectDeviceViweModel()
        {
            LoadConfigOnce();
            BuildNavigation();

            ConnectCommand = new RelayCommand(ConnectSelected, () => IsPlcSelected);

            logger.Info("连接设备页初始化完成");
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

        /// <summary>选中的是不是 PLC 品牌（决定「连接」按钮是否可用）</summary>
        public bool IsPlcSelected => SelectedItem?.Kind == DeviceNavKind.Plc;

        /// <summary>选中的是分组标题</summary>
        public bool IsGroupSelected => SelectedItem?.Kind == DeviceNavKind.Group;

        /// <summary>
        /// 该品牌是否已有通讯实现。
        /// 作用：控制右侧面板显示「可以连接」还是「通讯类待实现」。
        /// </summary>
        public bool HasCommunicationImpl => SelectedItem?.Brand?.HasCommunicationImpl == true;

        public string ImplementationText => SelectedItem switch
        {
            { Kind: DeviceNavKind.Group } => "分组",
            { Brand.HasCommunicationImpl: true } => "通讯类已实现",
            { Kind: DeviceNavKind.Plc } => "通讯类待实现",
            { Kind: DeviceNavKind.Robot } => "由 RobotStudio SDK 提供",
            _ => "通用通讯"
        };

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
        /// 刷新协议与连接参数。
        /// 作用：按当前选中的品牌找出对应设备，识别协议并填充参数。
        /// 目的：把「配置表里怎么写的」到「界面显示什么」这段映射收在一处，
        ///      选中项一变就重算；否则这段判断会散落在多个 Setter 里，容易不同步。
        /// </summary>
        private void RefreshProtocolPanel()
        {
            CurrentDevice = null;

            if (!IsPlcSelected || SelectedItem?.Brand is not { } brand)
            {
                ApplyProtocolFilter(null);
                DetectedProtocolText = IsPlcSelected ? "该品牌暂无设备配置" : "未选择 PLC 设备";
                return;
            }

            // 品牌类名去掉 Plc 后缀正好是配置表里的型号写法，如 SiemensPlc → Siemens
            string brandKey = brand.ModelType.Name.Replace("Plc", string.Empty, StringComparison.Ordinal);

            // 先把下拉收窄到本品牌：专属协议在前、公有协议在后
            ApplyProtocolFilter(brandKey);

            List<S7Model>? matched = InitDevice.DeviceModels?
                .Where(d => d.DeviceBrand?.Contains(brandKey, StringComparison.OrdinalIgnoreCase) == true)
                .ToList();

            if (matched is null || matched.Count == 0)
            {
                DetectedProtocolText = $"配置文件中没有「{brand.DisplayName}」的设备";
                return;
            }

            CurrentDevice = matched[0];

            CommProtocol detected = ProtocolCatalog.Detect(CurrentDevice);

            // 识别结果若不在本品牌可选范围内（例如配置里型号写错、品牌对不上），
            // 退回列表第一项，避免下拉框变成空白、让人以为没有可用协议
            CurrentProtocol = Protocols.FirstOrDefault(p => p.Protocol == detected)
                              ?? Protocols.FirstOrDefault();

            string detectedName = ProtocolCatalog.GetDisplayName(detected);
            DetectedProtocolText = matched.Count > 1
                ? $"配置文件识别：{detectedName}（共 {matched.Count} 台，显示第 1 台）"
                : $"配置文件识别：{detectedName}";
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
        /// 目的：品牌清单来自 PlcBrandCatalog 的反射结果，所以这里不需要写死任何品牌名，
        ///      新增品牌类后导航会自动多一项。
        /// </summary>
        private void BuildNavigation()
        {
            NavGroups.Clear();

            // PLC 分组：内容完全由实现了 IPlcCommunicationModel 的类决定
            // 先把品牌清单取出来，因为分组标题上的数量要在创建时一次性写进去（Subtitle 是 init-only）
            List<PlcBrandInfo> brands = PlcBrandCatalog.Discover();

            var plcGroup = new DeviceNavItem
            {
                Kind = DeviceNavKind.Group,
                Title = "PLC 设备",
                Badge = "PLC",
                Subtitle = $"{brands.Count} 个品牌",
                Protocol = "品牌导航",
                Description = "按品牌展开，选择具体 PLC 后可在右侧查看连接参数与设备清单。",
                IsExpanded = true
            };

            foreach (PlcBrandInfo brand in brands)
            {
                plcGroup.Children.Add(new DeviceNavItem
                {
                    Kind = DeviceNavKind.Plc,
                    Title = brand.DisplayName,
                    Subtitle = brand.Protocol,
                    Badge = brand.Badge,
                    Protocol = brand.Protocol,
                    Description = brand.Description,
                    Brand = brand
                });
            }

            // 机器人分组：机器人不是 PLC，走 RobotStudio SDK，单独归一类
            var robotGroup = new DeviceNavItem
            {
                Kind = DeviceNavKind.Group,
                Title = "机器人",
                Badge = "ABB",
                Subtitle = "1 台设备",
                Protocol = "RobotStudio SDK",
                Description = "ABB 机器人通过 RobotStudio SDK 通讯，不参与 PLC 的点位轮询。",
                IsExpanded = true
            };

            robotGroup.Children.Add(new DeviceNavItem
            {
                Kind = DeviceNavKind.Robot,
                Title = "ABB 机器人",
                Subtitle = "RobotStudio SDK",
                Badge = "ABB",
                Protocol = "RobotStudio SDK",
                Description = "支持连接控制器、读写 RAPID 变量与信号；具体点位在机器人页面配置。"
            });

            // 通用通讯分组：这类不是某个品牌，而是协议通道
            var transportGroup = new DeviceNavItem
            {
                Kind = DeviceNavKind.Group,
                Title = "通用通讯",
                Badge = "TCP",
                Subtitle = "2 种方式",
                Protocol = "协议通道",
                Description = "与具体品牌无关的通讯通道，用于对接自定义设备或第三方系统。",
                IsExpanded = true
            };

            transportGroup.Children.Add(new DeviceNavItem
            {
                Kind = DeviceNavKind.Transport,
                Title = "TCP 客户端",
                Subtitle = "文本帧 + 换行分隔",
                Badge = "TCP",
                Protocol = "TCP",
                Description = "以 UTF-8 文本按换行分隔收发，适合对接自定义上位机或 MES 网关。"
            });

            transportGroup.Children.Add(new DeviceNavItem
            {
                Kind = DeviceNavKind.Transport,
                Title = "Modbus RTU",
                Subtitle = "串口通讯",
                Badge = "485",
                Protocol = "Modbus RTU",
                Description = "基于串口的 Modbus 通讯，需指定串口号、波特率、校验位与停止位。"
            });

            NavGroups.Add(plcGroup);
            NavGroups.Add(robotGroup);
            NavGroups.Add(transportGroup);
        }

        #endregion

        #region 选中与连接

        private S7CommViweModel? _plcDetail;

        /// <summary>
        /// PLC 详细信息面板的视图模型。
        /// 作用：承载下方 PlcDetailPanel 要显示的设备列表与实时点位。
        /// 目的：只在选中 PLC 品牌时才创建——它内部会启动常驻读取循环，
        ///      提前创建等于让它在后台空转、白占一个 PLC 连接。
        /// </summary>
        public S7CommViweModel? PlcDetail
        {
            get => _plcDetail;
            private set => SetProperty(ref _plcDetail, value);
        }

        /// <summary>
        /// 当前选中项是否应当显示 PLC 详细信息面板。
        /// 作用：决定下方是显示设备清单与点位，还是显示"暂无数据"的提示。
        /// 目的：原来这里限定只有西门子才显示，其余品牌即使通讯类已经就绪也看不到设备清单；
        ///      现在六个品牌的通讯实现都已具备，凡是 PLC 品牌就应当能展开看设备和点位。
        /// </summary>
        public bool CanShowPlcDetail => SelectedItem is { Kind: DeviceNavKind.Plc, Brand: not null };

        /// <summary>
        /// 唤醒或收起 PLC 详细信息面板。
        /// 作用：选中 PLC 品牌时创建详情模型并按品牌过滤设备；切到非 PLC 项时停掉并释放。
        /// 目的：详情模型里有 while 常驻读取循环，必须在切走时停掉，
        ///      否则每切换一次品牌就多一个循环，互相抢同一个 PLC 连接，读出来的值会来回跳。
        /// </summary>
        private void WakeUpPlcDetail()
        {
            OnPropertyChanged(nameof(CanShowPlcDetail));

            if (SelectedItem is not { Kind: DeviceNavKind.Plc, Brand: { } brand })
            {
                _plcDetail?.Stop();
                PlcDetail = null;
                return;
            }

            // 品牌类名去掉 Plc 后缀正好等于配置表里的型号写法，如 SiemensPlc → Siemens
            string brandKey = brand.ModelType.Name.Replace("Plc", string.Empty, StringComparison.Ordinal);

            if (_plcDetail is null)
            {
                _plcDetail = new S7CommViweModel(brandKey);
                PlcDetail = _plcDetail;
            }
            else
            {
                // 复用同一个模型，只切换品牌过滤条件：
                // 每换一个品牌就新建的话，会不断起新的读取循环，几个来回就把连接和 CPU 吃满
                _plcDetail.SetBrand(brandKey);
                PlcDetail = _plcDetail;
            }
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
            OnPropertyChanged(nameof(IsPlcSelected));
            OnPropertyChanged(nameof(IsGroupSelected));
            OnPropertyChanged(nameof(HasCommunicationImpl));
            OnPropertyChanged(nameof(ImplementationText));
            // 切换品牌后状态归零，否则会显示上一个品牌的连接结果，容易误判
            ConnectionStateText = IsPlcSelected ? "未连接" : "—";

            (ConnectCommand as RelayCommand)?.NotifyCanExecuteChanged();
        }

        /// <summary>
        /// 连接当前选中的品牌。
        /// 作用：按品牌分派到各自的连接逻辑。
        /// 目的：界面上只有一个连接按钮，避免为每个品牌各做一个按钮；
        ///      新增品牌时只需要在这里加一条分支，界面不用动。
        /// </summary>
        private void ConnectSelected()
        {
            if (SelectedItem?.Brand is not { } brand) return;

            if (!brand.HasCommunicationImpl)
            {
                // 作用：没有通讯实现时明确告知，而不是让按钮静默无反应。
                // 目的：操作员点了没反应会以为程序卡死，进而反复点击或直接报修。
                ConnectionStateText = "通讯类尚未实现";
                ErrorViewModel.Errornotice($"{brand.DisplayName} 的通讯类尚未实现，暂时无法连接。", true, 1);
                return;
            }

            // 作用：按品牌名从配置里筛出属于该品牌的设备。
            // 目的：原来只认西门子、三菱两种品牌类型，其余品牌直接走到"该品牌无连接入口"，
            //      即使通讯类已经写好也连不上。现在品牌类名去掉 Plc 后缀正好等于配置表里
            //      的型号写法（SiemensPlc → Siemens），按这个关键字筛选即可覆盖全部品牌。
            string brandKey = brand.ModelType.Name.Replace("Plc", string.Empty, StringComparison.Ordinal);

            List<S7Model> devices = (InitDevice.DeviceModels ?? new List<S7Model>())
                .Where(d => d.DeviceBrand?.Contains(brandKey, StringComparison.OrdinalIgnoreCase) == true)
                .ToList();

            if (devices.Count == 0)
            {
                ConnectionStateText = "配置里没有该品牌的设备";
                ErrorViewModel.Errornotice($"配置清单里没有「{brand.DisplayName}」的设备，请检查 ini\\配置文件.xlsx。", true, 1);
                return;
            }

            ConnectDevices(devices, brand.DisplayName);
        }

        /// <summary>
        /// 连接指定的一批设备。
        /// 作用：为每台设备创建对应品牌的通讯对象、建立连接，并统计成功台数。
        /// 目的：原来这个方法是写死的西门子版本（ConnectSiemens），只能 new Siemens。
        ///      品牌一多就得为每个品牌复制一份几乎相同的循环，而且"连接"和"创建"的细节
        ///      在各品牌并不一致（西门子构造即连，三菱/松下要显式调 Connect），
        ///      复制代码时很容易漏掉某一步，表现为"某个品牌连不上"。
        ///      统一到一个循环里，由 CreateDevice 负责按型号分派，差异只存在于那一个方法内。
        /// </summary>
        /// <param name="devices">要连接的设备清单</param>
        /// <param name="brandName">品牌显示名，用于日志与提示</param>
        private void ConnectDevices(List<S7Model> devices, string brandName)
        {
            ConnectionStateText = "正在连接…";

            // 作用：把连接动作放到后台线程。
            // 目的：各驱动的 ConnectServer 都是同步阻塞调用，在界面线程执行会直接假死到超时。
            Task.Factory.StartNew(() =>
            {
                _siemens ??= new List<IPlccommiunctionCommand>();

                // 先清掉同地址的旧实例，避免反复点击连接后列表里堆出重复连接
                // 地址从契约的 Address 属性取：集合是接口类型，拿不到具体类型的私有字段
                _siemens.RemoveAll(p => devices.Any(d => d.S7Address == p.Address));

                int okCount = 0;

                foreach (S7Model device in devices)
                {
                    try
                    {
                        IPlccommiunctionCommand? comm = CreateDevice(device);

                        if (comm is null)
                        {
                            logger.Warn($"设备 {device.DeviceName}（型号 {device.DeviceBrand}）没有对应的通讯实现，已跳过");
                            continue;
                        }

                        // 西门子在构造时已经连过，这里再连一次是空操作；
                        // 其余品牌构造只建对象，必须显式连接，否则读点位会全部返回默认值
                        if (!comm.IsConnected) comm.Connect();

                        _siemens.Add(comm);
                        if (comm.IsConnected) okCount++;
                    }
                    catch (Exception ex)
                    {
                        // 单台失败不中断其余设备，配置里某一台地址写错不该让整条线都连不上
                        logger.Error(ex, $"连接{brandName}设备失败：{device.DeviceName} / {device.S7Address}");
                    }
                }

                // 回到 UI 线程刷新：这些属性绑定在界面上，跨线程赋值会抛异常
                Application.Current?.Dispatcher.Invoke(() =>
                {
                    ConnectionStateText = okCount > 0 ? $"已连接 {okCount} / {devices.Count} 台" : "连接失败";
                });

                logger.Info($"{brandName} 连接完成：成功 {okCount} / 共 {devices.Count} 台");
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
            // 没有地址就无从连接，直接返回 null 由调用方记日志跳过，
            // 而不是构造一个地址为空的驱动对象去撞库
            if (string.IsNullOrWhiteSpace(device.S7Address)) return null;

            string brand = device.DeviceBrand ?? string.Empty;

            // 端口优先用配置值；配置没填时按各协议默认端口兜底，
            // 避免用 0 去连（0 不是合法端口，驱动会直接报连接失败）
            int port = device.Port;

            if (brand.Contains("Siemens", StringComparison.OrdinalIgnoreCase))
            {
                return new Siemens(device.CpuType, device.S7Address, device.S7Rack, device.S7Slot);
            }

            if (brand.Contains("SanLing", StringComparison.OrdinalIgnoreCase)
                || brand.Contains("Mitsubishi", StringComparison.OrdinalIgnoreCase))
            {
                return new SanLing(device.S7Address, port > 0 ? port : 6000);
            }

            if (brand.Contains("Panasonic", StringComparison.OrdinalIgnoreCase))
            {
                return new PanasonicComm(device.S7Address, port > 0 ? port : 5007);
            }

            if (brand.Contains("Inovance", StringComparison.OrdinalIgnoreCase))
            {
                return new InovanceComm(device.S7Address, port > 0 ? port : 502);
            }

            if (brand.Contains("Omron", StringComparison.OrdinalIgnoreCase))
            {
                return new OmronComm(device.S7Address, port > 0 ? port : 9600);
            }

            if (brand.Contains("Hechuan", StringComparison.OrdinalIgnoreCase))
            {
                return new HechuanComm(device.S7Address, port > 0 ? port : 502);
            }

            return null;
        }

        #endregion

        /// <summary>
        /// 加载配置，仅执行一次。
        /// 作用：调用 InitDevice 读取 ini\配置文件.xlsx。
        /// 目的：InitDevice 会往静态列表里追加，重复执行会让设备数量翻倍；
        ///      同时把异常挡住，配置缺失时页面仍能打开，只是设备清单为空。
        /// </summary>
        private static void LoadConfigOnce()
        {
            if (_configLoaded) return;
            _configLoaded = true;

            try
            {
                _ = new InitDevice();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "读取设备配置失败");
                ErrorViewModel.Errornotice("读取设备配置失败，请检查 ini\\配置文件.xlsx。", true, 1);
            }
        }
    }
}
