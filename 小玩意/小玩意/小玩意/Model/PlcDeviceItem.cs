using CommunityToolkit.Mvvm.ComponentModel;

namespace 小玩意.Model
{
    /// <summary>
    /// 设备列表里的一行。
    /// 作用：把配置模型 S7Model 与界面需要的连接状态、显示文字组合在一起。
    /// 目的：S7Model 是配置表映射出来的数据，本该只承载"配置里写了什么"。
    ///      之前把 IsConnected / StateText 直接塞进 S7Model，等于让配置对象同时承担运行时状态，
    ///      带来两个问题：配置对象被缓存或序列化时会把瞬时状态一起带出去；
    ///      而配置本来是不可变的输入，混进可变状态后很难判断某个值到底是配的还是连出来的。
    ///      拆开之后，S7Model 保持纯数据，本类专门负责界面这一层。
    /// </summary>
    public sealed class PlcDeviceItem : ObservableObject
    {
        public PlcDeviceItem(S7Model source)
        {
            Source = source;
        }

        /// <summary>原始配置对象，取地址、点位、协议时用</summary>
        public S7Model Source { get; }

        /// <summary>设备名称，对应设备表第一列，也是点位分组的键</summary>
        public string DeviceName => Source.DeviceName ?? string.Empty;

        /// <summary>品牌，对应设备表第五列</summary>
        public string Model => Source.DeviceBrand ?? string.Empty;

        /// <summary>IP 地址</summary>
        public string Ip => Source.S7Address ?? string.Empty;

        private bool _isConnected;

        /// <summary>
        /// 当前是否已连接。
        /// 作用：决定设备行上的状态点颜色与文字。
        /// 目的：连接由后台自动发起，列表需要逐台显示结果；
        ///      只看底部一个总台数，无法判断具体是哪一台没连上。
        /// </summary>
        public bool IsConnected
        {
            get => _isConnected;
            set
            {
                if (!SetProperty(ref _isConnected, value)) return;

                // 文字是从 IsConnected 算出来的，状态一变必须一起通知，
                // 否则会出现"点变绿了但文字还写着未连接"
                OnPropertyChanged(nameof(StateText));
            }
        }

        /// <summary>连接状态文字</summary>
        public string StateText => IsConnected ? "已连接" : "未连接";
    }
}
