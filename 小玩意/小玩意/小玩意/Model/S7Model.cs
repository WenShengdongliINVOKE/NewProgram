using S7.Net;
using System.ComponentModel;

namespace 小玩意.Model
{
    /// <summary>
    /// 一台 PLC 设备的连接配置。
    /// 作用：承载设备表里读出来的全部字段，供通讯层与界面共用。
    /// 目的：类名沿用 S7Model 是历史原因，实际已不局限于西门子——
    ///      三菱、Modbus 等设备也走这个模型，所以下面的字段都按「通用连接参数」命名。
    /// </summary>
    public class S7Model : INotifyPropertyChanged
    {
        /// <summary>属性变更通知，供界面绑定刷新</summary>
        public event PropertyChangedEventHandler? PropertyChanged;
        /// <summary>
        /// CPU 型号，默认 1200 系列。
        /// 作用：西门子建连时需要它来选握手参数。
        /// 目的：非西门子设备用不到，保留是为了不改动既有调用方的构造方式。
        /// </summary>
        [Browsable(true)]
        public CpuType CpuType { get; set; } = CpuType.S71200;

        /// <summary>设备 IP 地址（以太网类协议使用）</summary>
        public string? S7Address { get; set; }

        /// <summary>机架号，默认 0（仅西门子使用）</summary>
        public short S7Rack { get; set; } = 0;

        /// <summary>槽号，默认 0（仅西门子使用）</summary>
        public short S7Slot { get; set; } = 0;

        /// <summary>
        /// 设备名称，设备表 A 列原样保存，如「PLC1」。
        /// 作用：界面上标识是哪一台设备。
        /// 目的：只靠 IP 区分时，操作员很难对上现场贴在柜门上的设备标签。
        /// </summary>
        public string? DeviceName { get; set; }

        /// <summary>
        /// 连接方式，设备表 B 列原样保存，如「以太网」「串口」。
        /// 作用：判断该走网口还是串口，进而决定用哪种协议。
        /// 目的：协议不是单独一列，而是由「连接方式 + 设备型号」共同决定，
        ///      所以原样保留这一列，识别逻辑集中在视图模型里，不在这里做判断。
        /// </summary>
        public string? ConnectionType { get; set; }

        /// <summary>
        /// 设备型号，设备表 E 列原样保存，如「Siemens」「SanLing」。
        /// 作用：区分品牌，决定用厂商专属协议还是公有协议。
        /// </summary>
        public string? DeviceBrand { get; set; }

        /// <summary>
        /// 端口号（以太网类协议使用）。
        /// 作用：S7 默认 102、Modbus TCP 默认 502、MC 默认 6000。
        /// 目的：不同协议默认端口不同，写死任何一个都会让别的协议连不上，所以由配置提供。
        /// 为 0 表示配置里没填，界面显示为「未填写」而不是 0。
        /// </summary>
        public int Port { get; set; }

        /// <summary>
        /// 串口号（串口类协议使用），如 COM1。
        /// 作用：Modbus RTU 等串口协议需要用它在电脑上定位端口。
        /// 目的：与 IP、端口互斥——同一台设备要么走网口要么走串口，
        ///      两个字段并存是为了让配置表能同时容纳两类设备。
        /// </summary>
        public string? SerialPortName { get; set; }

        /// <summary>波特率，串口协议使用，默认 9600</summary>
        public int BaudRate { get; set; } = 9600;

        /// <summary>
        /// 是否在打开连接设备页时自动建立连接，对应设备表第 9 列。
        /// 作用：决定这台设备是否加入后台自动连接队列。
        /// 目的：现场调试阶段通常只接了其中几台 PLC，如果一律自动连接，
        ///      程序会在没接线的设备上逐台等驱动超时，界面长时间停在"连接中"，
        ///      还容易让人误以为程序卡死。用一列显式控制，接线到哪台就连哪台。
        /// 取值：配置里写 TRUE / FALSE（不区分大小写，读取时统一按大写判断）；
        ///      留空或其他值一律按 FALSE 处理——宁可不连，也不要在现场无谓地等超时。
        /// </summary>
        public bool AutoConnect { get; set; }

        private bool _isConnected;

        /// <summary>
        /// 当前是否已与该设备建立连接（运行时状态，不来自配置文件）。
        /// 作用：让设备列表能逐台显示「已连接 / 未连接」。
        /// 目的：连接改成后台自动发起之后，界面上没有手动连接按钮可按，
        ///      如果只看底部一个总台数，操作员无法判断到底哪一台没连上；
        ///      现场排查时"六台里有一台掉线"和"全部掉线"需要完全不同的处置。
        /// 说明：这是运行时状态，配置文件里没有这一列，写回时也会被排除
        ///      （见 Browsable(false)，InitDevice.Serialize 会跳过不可浏览的属性）。
        /// </summary>
        [Browsable(false)]
        public bool IsConnected
        {
            get => _isConnected;
            set
            {
                if (_isConnected == value) return;
                _isConnected = value;

                // 两个属性一起通知：界面既显示状态文字，也用 IsConnected 决定状态点的颜色，
                // 只通知其中一个会出现"点变绿了但文字还写着未连接"的错位
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsConnected)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StateText)));
            }
        }

        /// <summary>连接状态的显示文字，供设备列表直接绑定</summary>
        [Browsable(false)]
        public string StateText => IsConnected ? "已连接" : "未连接";

        public S7Model()
        {
        }
    }
}
