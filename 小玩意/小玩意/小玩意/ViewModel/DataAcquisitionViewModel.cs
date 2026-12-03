using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NLog;
using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using 小玩意.Comm;
using 小玩意.Model;

namespace 小玩意.ViewModel
{
    /// <summary>
    /// 数据采集页的视图模型。
    /// 作用：把配置里的点位整理成表格行，并定时从连接池读取实时值。
    /// 目的：采集页面要看的是"所有点位此刻是多少、有没有越界"，
    ///      与设备详情面板按单台设备展开的用法不同——
    ///      这里要平铺全部点位，按工艺段组织，便于整体巡视。
    /// </summary>
    public class DataAcquisitionViewModel : ObservableObject
    {
        private static readonly Logger logger = LogManager.GetCurrentClassLogger();

        private readonly PlcConnectionPool _pool;

        /// <summary>定时器：按固定间隔刷新读数</summary>
        private readonly DispatcherTimer _timer;

        /// <summary>正在刷新标志，防止上一次还没读完又发起下一次</summary>
        private bool _isRefreshing;

        public DataAcquisitionViewModel(PlcConnectionPool? pool = null)
        {
            // 连接池由外部注入，不传时用全局共享实例
            _pool = pool ?? PlcConnectionPool.Shared;

            // 采集页可能先于其他页面打开，这里确保配置已加载（幂等）
            InitDevice.EnsureLoaded();

            LoadRows();

            RefreshCommand = new AsyncRelayCommand(RefreshAsync);

            // 作用：每秒刷新一次。
            // 目的：PLC 采集本身是毫秒级的，但界面刷新太快既看不清数字变化，
            //      又会把 CPU 占在重绘上；一秒一次足够发现异常，也不至于让人眼跟不上。
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += async (_, _) =>
            {
                if (!AutoRefresh) return;
                await RefreshAsync();
            };
        }

        #region 数据

        /// <summary>表格数据源</summary>
        public ObservableCollection<AcquisitionRow> Rows { get; } = new();

        /// <summary>手动刷新</summary>
        public ICommand RefreshCommand { get; }

        private bool _autoRefresh = true;

        /// <summary>
        /// 是否自动刷新。
        /// 作用：关闭后定时器仍在跑但不再读取。
        /// 目的：现场排查时数字一直跳动不利于读数，能暂停一下更方便。
        /// </summary>
        public bool AutoRefresh
        {
            get => _autoRefresh;
            set => SetProperty(ref _autoRefresh, value);
        }

        private string _statusText = "准备中…";

        /// <summary>底部状态文字</summary>
        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        private int _outOfRangeCount;

        /// <summary>当前越界点位数</summary>
        public int OutOfRangeCount
        {
            get => _outOfRangeCount;
            private set
            {
                if (!SetProperty(ref _outOfRangeCount, value)) return;
                OnPropertyChanged(nameof(OutOfRangeText));
            }
        }

        /// <summary>越界数量的显示文字</summary>
        public string OutOfRangeText => OutOfRangeCount == 0 ? "无越界" : $"{OutOfRangeCount} 个越界";

        /// <summary>
        /// 从配置构建表格行。
        /// 作用：把 PointDefinitions 逐条转成表格行，并补上所属设备的 IP。
        /// 目的：读取时要按 IP 到连接池里找通讯对象，所以这里先把 IP 固化到行上，
        ///      刷新时不必每次都去设备清单里查。
        /// 说明：按工艺段排序，同段内按设备、地址排列——
        ///      这样同一工序的点位聚在一起，巡视时视线不用来回跳。
        /// </summary>
        private void LoadRows()
        {
            Rows.Clear();

            // 设备名 → IP。用分组去重：同名设备只取第一台的地址，
            // 直接 ToDictionary 遇到重名会抛异常
            var deviceIpMap = (InitDevice.DeviceModels ?? new List<S7Model>())
                .Where(d => !string.IsNullOrWhiteSpace(d.DeviceName))
                .GroupBy(d => d.DeviceName!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().S7Address ?? string.Empty, StringComparer.OrdinalIgnoreCase);

            var ordered = InitDevice.PointDefinitions
                .Select(point =>
                {
                    deviceIpMap.TryGetValue(point.DeviceName, out string? ip);

                    return new AcquisitionRow
                    {
                        Section = string.IsNullOrWhiteSpace(point.Section) ? "未分组" : point.Section,
                        DeviceName = point.DeviceName,
                        DeviceIp = ip ?? string.Empty,
                        Address = point.Address,
                        VariableName = point.VariableName,
                        DataType = point.DataType,
                        Max = point.Max,
                        Min = point.Min
                    };
                })
                .OrderBy(r => r.Section)
                .ThenBy(r => r.DeviceName)
                .ThenBy(r => r.Address)
                .ToList();

            foreach (AcquisitionRow row in ordered)
            {
                Rows.Add(row);
            }

            int sections = Rows.Select(r => r.Section).Distinct().Count();
            StatusText = $"共 {Rows.Count} 个点位，分布于 {sections} 个工艺段";
        }

        #endregion

        #region 读取

        /// <summary>
        /// 刷新全部点位读数。
        /// 作用：按设备分组批量读取，再把结果回填到对应行并更新越界状态。
        /// 目的：逐点读数会产生"一个点位一次通讯往返"，几十个点位下来要好几秒；
        ///      按设备分组后，同一台设备的点位一次批量读，耗时取决于设备台数而不是点位数。
        /// 说明：未连接的设备整组标为"未连接"，不去尝试读取——
        ///      否则每次刷新都会在超时上耗掉好几秒，页面看起来像卡死。
        /// </summary>
        private async Task RefreshAsync()
        {
            if (_isRefreshing || Rows.Count == 0) return;

            _isRefreshing = true;

            try
            {
                int connectedDevices = 0;
                int outOfRange = 0;

                // 先固化分组，避免读取过程中集合被改动
                foreach (var group in Rows.GroupBy(r => r.DeviceIp).ToList())
                {
                    var connection = string.IsNullOrWhiteSpace(group.Key)
                        ? null
                        : _pool.FindByAddress(group.Key);

                    if (connection is null || !connection.IsConnected)
                    {
                        foreach (AcquisitionRow row in group)
                        {
                            row.Value = "未连接";
                            row.IsOutOfRange = false;
                        }

                        continue;
                    }

                    connectedDevices++;

                    var pairs = group
                        .Select(r => Tuple.Create(r.VariableName, r.DataType, r.Address))
                        .ToList();

                    List<S7ValueModel> values;

                    try
                    {
                        values = await connection.GetAllPlcDataAddress(pairs);
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, $"读取设备「{group.First().DeviceName}」的点位失败");

                        foreach (AcquisitionRow row in group)
                        {
                            row.Value = "读取失败";
                            row.IsOutOfRange = false;
                        }

                        continue;
                    }

                    // 按地址回填：驱动返回的顺序与请求顺序一致，但部分点位可能失败被跳过，
                    // 按地址匹配比按下标更稳妥
                    foreach (S7ValueModel value in values)
                    {
                        AcquisitionRow? row = group.FirstOrDefault(r =>
                            string.Equals(r.Address, value.Address, StringComparison.OrdinalIgnoreCase));

                        if (row is null) continue;

                        row.Value = value.Value;
                        row.IsOutOfRange = row.CheckOutOfRange(value.Value);

                        if (row.IsOutOfRange) outOfRange++;
                    }
                }

                OutOfRangeCount = outOfRange;

                StatusText = $"已连接 {connectedDevices} 台设备 · {Rows.Count} 个点位 · 越界 {outOfRange} 个 · {DateTime.Now:HH:mm:ss} 刷新";
            }
            finally
            {
                _isRefreshing = false;
            }
        }

        /// <summary>启动定时刷新。页面显示时调用。</summary>
        public void Start() => _timer.Start();

        /// <summary>
        /// 停止定时刷新。
        /// 作用：页面切走后停表。
        /// 目的：页面被缓存，不主动停就会在后台一直读 PLC，
        ///      既占通讯资源，也会让日志被刷新记录刷满。
        /// </summary>
        public void Stop() => _timer.Stop();

        #endregion
    }
}
