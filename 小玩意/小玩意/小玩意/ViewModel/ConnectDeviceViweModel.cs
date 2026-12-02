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

            // 作用：页面初始化完成后立即按配置自动连接。
            // 目的：界面上的「连接选中设备」按钮已移除，改为进页面即连；
            //      只连设备表「是否连接」列为 TRUE 的设备，避免为没接线的设备白等驱动超时。
            AutoConnectAll();

            // 作用：默认选中第一个 PLC 品牌。
            // 目的：原来打开页面时没有任何选中项，详情模型为 null，
            //      整块「PLC 详细信息」区域处于 Collapsed 状态，看到的就是一片空白，
            //      很容易误以为点位没有加载——实际上要先点一下左侧品牌才会出现。
            //      连接已经改为后台自动进行，这里同步选中默认品牌，进页面就能看到设备与点位。
            SelectDefaultBrand();

            logger.Info("连接设备页初始化完成");
        }

        /// <summary>
        /// 默认选中导航里的第一个 PLC 品牌。
        /// 作用：把右侧详情面板直接撑开，省掉用户先去左侧点一下的动作。
        /// 目的：默认项必须落在 PLC 品牌上而不是分组节点——分组节点只会显示一句说明，
        ///      不会创建详情模型，等于没选中。
        /// </summary>
        private void SelectDefaultBrand()
        {
            DeviceNavItem? firstPlc = NavGroups
                .SelectMany(group => group.Children)
                .FirstOrDefault(child => child.Kind == DeviceNavKind.Plc);

            if (firstPlc is not null) SelectedItem = firstPlc;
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
        /// <summary>
        /// 承载下方 PlcDetailPanel 要显示的设备列表与实时点位。
        /// 说明：这里刻意做成只读属性 + 手动发通知，而不是走 SetProperty。
        ///      原因是要支持「强制刷新」——从有详情切到无详情时值都是 null，
        ///      SetProperty 会判定为未变化而不通知，界面就会停在上一块面板上不收起。
        /// </summary>
        public S7CommViweModel? PlcDetail => _plcDetail;

        /// <summary>
        /// 当前选中项是否应当显示 PLC 详细信息面板。
        /// 作用：决定下方是显示设备清单与点位，还是显示"暂无数据"的提示。
        /// 目的：原来这里限定只有西门子才显示，其余品牌即使通讯类已经就绪也看不到设备清单；
        ///      现在六个品牌的通讯实现都已具备，凡是 PLC 品牌就应当能展开看设备和点位。
        /// </summary>
        public bool CanShowPlcDetail => SelectedItem is { Kind: DeviceNavKind.Plc, Brand: not null };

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

            // 停掉旧模型的常驻读取循环。不停的话，每点一次品牌就多一条循环，
            // 几条循环同时读同一个 PLC，值会来回跳，CPU 也被白占。
            _plcDetail?.Stop();

            if (SelectedItem is not { Kind: DeviceNavKind.Plc, Brand: { } brand })
            {
                _plcDetail = null;

                // 作用：强制发一次属性变更通知。
                // 目的：PlcDetail 走的是 SetProperty，值相等时不通知；这里字段被直接置空，
                //      属性层察觉不到变化，界面会停在上一块面板上不收起。
                OnPropertyChanged(nameof(PlcDetail));
                return;
            }

            // 品牌类名去掉 Plc 后缀正好等于配置表里的型号写法，如 SiemensPlc → Siemens
            string brandKey = brand.ModelType.Name.Replace("Plc", string.Empty, StringComparison.Ordinal);

            try
            {
                _plcDetail = new S7CommViweModel(brandKey);
                OnPropertyChanged(nameof(PlcDetail));
            }
            catch (Exception ex)
            {
                // 作用：把构造失败收口成"显示为空"。
                // 目的：构造里要读配置、起读取循环，任何一步抛异常都会中断整个选中流程，
                //      右侧变成没有任何提示的空白；这里至少留下日志并在状态栏说明原因。
                logger.Error(ex, $"创建「{brand.DisplayName}」的详情模型失败");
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
            OnPropertyChanged(nameof(IsPlcSelected));
            OnPropertyChanged(nameof(IsGroupSelected));
            OnPropertyChanged(nameof(HasCommunicationImpl));
            OnPropertyChanged(nameof(ImplementationText));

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
                _siemens ??= new List<IPlccommiunctionCommand>();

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

                        // Parallel 的回调跑在线程池上，多个线程会同时改这个集合；
                        // 不加锁会抛"集合已被修改"或悄悄丢元素
                        lock (_siemens)
                        {
                            _siemens.RemoveAll(p => p.Address == comm.Address);
                            _siemens.Add(comm);
                        }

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
