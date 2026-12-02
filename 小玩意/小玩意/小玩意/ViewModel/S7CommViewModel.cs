using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NLog;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using 小玩意.Comm;
using 小玩意.Model;

namespace 小玩意.ViewModel
{
    public partial class S7CommViewModel : ObservableObject, INotifyPropertyChanged
    {

        //object obj;
        // 实现 INotifyPropertyChanged 接口
        public event PropertyChangedEventHandler PropertyChanged;
        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
        public ICommand ConnCommand { get; }
      


        private static readonly Logger logger = LogManager.GetCurrentClassLogger();

        /// <summary>
        /// 当前选中的设备行。
        /// 说明：类型是 PlcDeviceItem 而不是 S7Model——前者在配置对象外面包了一层，
        ///      额外承载连接状态与显示文字。配置本身不参与界面状态，两者分开更清楚。
        /// </summary>
        private PlcDeviceItem? _selectedSide;

        public PlcDeviceItem? SelectedSide
        {
            get => _selectedSide;
            set => SetProperty(ref _selectedSide, value);
        }

        /// <summary>
        /// 当前品牌的设备列表。
        /// 作用：绑定到界面的设备清单，配置了多少台就有多少行。
        /// 目的：集合类型用 PlcDeviceItem，界面可以直接读到连接状态；
        ///      直接用 S7Model 的话，连接状态就没地方存（配置对象不该承载运行时状态）。
        /// </summary>
        public ObservableCollection<PlcDeviceItem>? _myDevice;

        public ObservableCollection<PlcDeviceItem>? MyDevice
        {
            get => _myDevice;
            set
            {
                SetProperty(ref _myDevice, value);
                if (_myDevice != null && _myDevice.Count > 0)
                {
                    SelectedSide = _myDevice[0];
                }
            }
        }

        /// <summary>
        /// 注意！ 使用 ObservableCollection 这个集合时 需要先实例化 PLC数据集合 这里是用来绑定到界面的数据 里面包含了名称 地址  当前值
        /// </summary>
        public ObservableCollection<S7ValueModel>? _myDataValue;
        /// <summary>
        /// PLC数据集合 这里是用来绑定到界面的数据 里面包含了名称 地址  当前值
        /// </summary>
        public ObservableCollection<S7ValueModel>? MyDataValue { get => _myDataValue; set => SetProperty(ref _myDataValue, value); }
        /// <summary>
        /// PLC设备信息集合 这里配置了多少个就代表实际有多少个PLC设备
        /// </summary>
        public List<S7Model>? S7Models = new List<S7Model>();

        /// <summary>
        /// 连接池。
        /// 作用：所有已建立的通讯对象都放在这里，按地址查询。
        /// 目的：原来这些对象存在本类的一个 List 里，而读取循环读的却是
        ///      ConnectDeviceViewModel 的 public static 集合——两处不是同一份数据，
        ///      PlcMessagePage 上点「连接」写进本地列表，读取循环永远看不到，
        ///      表现为"点了连接但点位还是未连接"。
        ///      统一走连接池之后，写入与读取操作的是同一个集合，
        ///      依赖关系也从"读另一个视图模型的静态字段"变成构造参数。
        /// </summary>
        private readonly PlcConnectionPool _pool;

        /// <summary>
        /// 这里是一个二维集合 外层List代表PLC设备数量 内层List代表每个PLC设备下的所有的地址的 名称  数据类型 地址 当前值
        /// </summary>
        /// <remarks>
        /// 已废弃：点位定义改由 InitDevice.PlcValuePairs 按设备名称分组保存。
        /// 保留注释仅为说明原设计——它靠「子列表内所有元素的名称都等于设备地址」来定位分组，
        /// 而名称列实际存的是变量名，旧配置里恰好填成 IP 才碰巧能用。
        /// </remarks>
        // List<List<Tuple<string, PlcDataType, string>>> ValuePairs = new ...
        /// <summary>
        /// 当前选中PLC的索引值
        /// </summary>
        public int SelectedIndex { get; set; } = 0;

        private static S7CommViewModel s7CommViewModel;

        private static readonly object _obj = new object();



        /// <summary>
        /// 当前详情面板所属的品牌关键字（如 Siemens、SanLing）。
        /// 作用：只把配置里属于该品牌的设备装进 MyDevice。
        /// 目的：配置表现在同时有多台不同品牌的 PLC，不过滤的话选「西门子」时
        ///      设备列表里会同时出现三菱和松下的机器，操作员无法判断该点哪一台。
        /// 为空表示不过滤，列出全部设备（独立页面 PlcMessagePage 用这种模式）。
        /// </summary>
        private string? _category;

        public S7CommViewModel(string? category = null, PlcConnectionPool? pool = null)
        {
            // 作用：先保证配置已加载。
            // 目的：本页可能先于「连接设备」页被打开（例如直接进 PLC 信息页），
            //      那时 InitDevice 还没跑过，GetPlcDevice 会读到空列表，
            //      界面一片空白却没有任何提示。EnsureLoaded 是幂等的，重复调用无副作用。
            InitDevice.EnsureLoaded();

            // 连接池由外部注入；不传时用全局共享实例（PlcMessagePage 等独立入口走这条）
            _pool = pool ?? PlcConnectionPool.Shared;

            _category = category;

            ConnCommand = new RelayCommand(S7ConnCommand);
          
            // 作用：先把点位集合实例化出来。
            // 目的：界面点位列表直接绑这个集合，为 null 时列表永远是空的；
            //      读取循环里的 MyDataValue.Any() 也会抛空引用被 catch 吞掉，
            //      表现为"页面什么都读不出来，日志里也没有明显错误"。
            MyDataValue = new ObservableCollection<S7ValueModel>();

            GetPlcDevice();
            GetSelectPLCAllData();
        }
        /// <summary>
        /// 获取PLC设备信息 并加载到界面
        /// </summary>
        private void GetPlcDevice()
        {
            // 作用：按设备类别筛选配置里读出来的设备，再装进界面集合。
            // 目的：导航已从「按品牌」改成「按设备类别」，这里跟着改成类别匹配。
            //      用相等而不是包含，是因为类别只有 PLC / 其他 两种取值，
            //      包含匹配会把"非PLC"之类的写法也误判成 PLC。
            IEnumerable<S7Model> source = InitDevice.DeviceModels ?? new List<S7Model>();

            if (!string.IsNullOrWhiteSpace(_category))
            {
                source = source.Where(d => d.Category == _category);
            }

            MyDevice = new ObservableCollection<PlcDeviceItem>(source.Select(d => new PlcDeviceItem(d)));

            // 作用：默认选中第一台设备。
            // 目的：点位读取是围绕"当前选中设备"进行的，不预选的话打开面板后点位区一直空着，
            //      操作员会以为设备没读到数据，其实只是没选中设备。
            SelectedSide = MyDevice.FirstOrDefault();
        }

        /// <summary>
        /// 把通讯对象的在线状态回写到设备条目上。
        /// 作用：逐台按地址比对，更新 PlcDeviceItem.IsConnected，由它通知界面刷新状态点与文字。
        /// 目的：连接由后台自动完成，界面必须能逐台看到结果——只看底部的总台数，
        ///      没法判断具体是哪一台没连上，而"六台掉一台"和"全部掉线"的处置方式完全不同。
        /// 说明：先把两个集合都取成快照再遍历。自动连接是在并行线程里往通讯对象集合写入的，
        ///      设备集合也可能在切品牌时被整体替换，直接遍历有概率撞上"集合已被修改"异常。
        /// </summary>
        private void RefreshConnectionStates()
        {
            IPlccommiunctionCommand[] commands = _pool.Snapshot();

            PlcDeviceItem[] devices = MyDevice?.ToArray() ?? Array.Empty<PlcDeviceItem>();

            foreach (PlcDeviceItem device in devices)
            {
                device.IsConnected = commands.Any(o => o.Address == device.Ip && o.IsConnected);
            }
        }


        /// <summary>
        /// 与PLC建立通讯
        /// </summary>
        private void S7ConnCommand()
        {
            // 作用：把建连放到线程池，并显式丢弃返回的 Task。
            // 目的：原来写的是 Task.Factory.StartNew(async () => {...})，而 lambda 里根本没有 await，
            //      编译器会包成 Task<Task>——异常留在内层 Task 上，没有人观察，出错等于静默丢弃。
            // 说明：连接写入共享的连接池，因此本命令建立的连接同样能被读取循环看到，
            //      不再有"写本地列表、读另一个视图模型静态字段"的不一致。
            _ = Task.Run(() =>
            {
                try
                {
                    if (InitDevice.DeviceModels is { Count: > 0 })
                    {
                        foreach (var item in InitDevice.DeviceModels!)
                        {
                            // 构造函数已经把这些参数全部赋过值，原来的对象初始化器是在重复赋值；
                            // 其中 _address 已改为基类的 Address 属性，初始化器里不能再写。
                            // Replace 会先移除同地址的旧实例，避免反复连接堆出多条会话
                            _pool.Replace(item.S7Address, new Siemens(item.CpuType, item.S7Address, item.S7Rack, item.S7Slot));
                        }
                    }
                    else
                    {
                        logger.Info("初始化PLC出错！请检查配置清单！");
                        ErrorViewModel.Errornotice("PLC地址不能为空！", true, 1);
                    }
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "建立 PLC 连接时发生异常");
                }
            });
        }

        /// <summary>
        /// 停止标志。
        /// 作用：让常驻读取循环在面板关闭后退出。
        /// 目的：这个循环是 while(true)，本身没有退出条件；嵌入「连接设备」页之后，
        ///      每切换一次品牌就可能起一个循环，几个来回就会把 CPU 和一个 PLC 连接吃满，
        ///      而且新旧循环会抢同一个连接，读出来的值会来回跳。
        /// </summary>
        private volatile bool _stopped;

        /// <summary>
        /// 停止数据读取。
        /// 作用：置位停止标志，循环在下一轮检查时退出。
        /// 目的：宿主页面切走或切换品牌时必须调用，否则后台会一直空转读 PLC。
        /// </summary>
        public void Stop() => _stopped = true;
        /// <summary>
        /// 向界面加载当前选中PLC的所有数据 默认优先加载第一个
        /// 作用：起一条常驻循环，按当前选中设备刷新点位。
        /// 目的：改用 Task.Run 而不是 Task.Factory.StartNew(async ...)。
        ///      后者返回的是 Task&lt;Task&gt;，await 只等到"外层任务启动完成"就返回，
        ///      循环体里的异常留在内层 Task 上、没有人观察，后台出错等于无声无息。
        ///      Task.Run 对 Func&lt;Task&gt; 会自动解包，返回的 Task 才真正代表整段异步操作。
        /// </summary>
        private Task GetSelectPLCAllData()
        {
            return Task.Run(async () =>
        {
            while (!_stopped)
            {
                try
                {
                    // 作用：每轮同步一次各设备的在线状态。
                    // 目的：连接是由后台自动发起的，结果什么时候出来不确定；
                    //      不主动回写的话，设备列表上的状态点会永远停在初始的「未连接」，
                    //      操作员没法判断到底连上了没有。
                    RefreshConnectionStates();

                    // 作用：按当前选中设备取点位定义并刷新界面。
                    // 目的：原来这里要求「必须已有通讯对象」才进入，没连过的设备连点位的名称和地址
                    //      都看不到，界面一片空白；现在未连接时也先把点位定义列出来，
                    //      值一栏提示「未连接」，连上之后自然刷新成真实值。
                    if (SelectedSide is not null)
                    {
                        // 按设备名称取点位定义：配置文件变量表已按「设备名称 / 变量名称 / 类型 / 地址」组织
                        List<Tuple<string, PlcDataType, string>> pairs =
                            InitDevice.GetValuePairs(SelectedSide.DeviceName);

                        if (pairs.Count > 0)
                        {
                            // 作用：按地址从连接池里取当前设备对应的通讯实例。
                            // 目的：池内元素类型是 IPlccommiunctionCommand，用 Address 查询即可，
                            //      不必转回 Siemens 去读私有字段——这正是这层契约存在的意义。
                            IPlccommiunctionCommand? target = _pool.FindByAddress(SelectedSide.Ip);

                            List<S7ValueModel> readValues;

                            if (target is not null && target.IsConnected)
                            {
                                readValues = await target.GetAllPlcDataAddress(pairs);
                            }
                            else
                            {
                                // 未连接或尚无通讯对象时，只把点位定义展开，不当成读取结果
                                readValues = pairs
                                    .Select(p => new S7ValueModel
                                    {
                                        Name = p.Item1,
                                        Address = p.Item3,
                                        Value = target is null ? "未连接" : "连接中"
                                    })
                                    .ToList();
                            }

                            // 作用：整表重建而不是原地赋值。
                            // 目的：S7ValueModel 没有实现属性变更通知，给已有对象赋值界面不会刷新；
                            //      原来的「原地赋值给自己」那段代码实际什么也没做，所以点位值永远停在首帧。
                            //      重建的代价可以接受：单台设备通常只有几十个点位。
                            Application.Current.Dispatcher.Invoke(() =>
                            {
                                MyDataValue.Clear();
                                foreach (var item in readValues)
                                {
                                    MyDataValue.Add(item);
                                }
                            });
                        }
                        else if (MyDataValue.Count > 0)
                        {
                            // 作用：切到没有配置点位的设备时，清掉上一台留下的内容。
                            // 目的：点位表是跟着「当前选中设备」走的；不清空的话会残留上一台的变量，
                            //      而设备名已经换成了新的一台，看起来就像这台设备真有这些点位。
                            //      只在表非空时清，避免每轮循环都触发一次集合变更、界面一直闪。
                            Application.Current.Dispatcher.Invoke(() => MyDataValue.Clear());
                        }
                    }
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "读取PLC数据出错！");
                    //ErrorViewModel.Errornotice(ex.Message, true, 1);
                }

                // 作用：每轮读取之间停一下。
                // 目的：原循环没有任何等待，是一段同步死循环，会把一个 CPU 核跑满；
                //      同时高频请求会让 PLC 通讯模块的请求队列堆积，整机响应都跟着变慢。
                //      300ms 对界面刷新足够，也给了控制器喘息时间。
                await Task.Delay(300);
            }


        });
        }
       

    }
}
