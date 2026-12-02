using S7.Net;
using System.ComponentModel;

namespace 小玩意.Model
{
    /// <summary>
    /// 一台 PLC 设备的连接配置。
    /// 作用：承载设备表里读出来的全部字段，供通讯层与界面共用。
    /// 目的：类名沿用 S7Model 是历史原因，实际已不局限于西门子——
    ///      三菱、Modbus 等设备也走这个模型，所以下面的字段都按「通用连接参数」命名。
    /// 说明：本类只表示「配置里写了什么」，不承载运行时状态。
    ///      连接状态、显示文字这类随运行变化的信息放在 PlcDeviceItem 里，
    ///      避免配置对象在缓存或序列化时把瞬时状态一起带出去。
    /// </summary>
    public class S7Model
    {
        /// <summary>
        /// CPU 型号，默认 1200 系列。
        /// 作用：西门子建连时需要它来选握手参数。
        /// 目的：非西门子设备用不到，保留是为了不改动既有调用方的构造方式。
        /// </summary>
        [Browsable(true)]
        public CpuType CpuType { get; set; } = CpuType.S71200;

        /// <summary>设备 IP 地址（以太网类协议使用）</summary>
        public string? S7Address { get; set; }

        /// <summary>
        /// 设备类别，对应设备表第 2 列，取值 PLC / 其他。
        /// 作用：界面左侧按这个字段把设备分组，不再按品牌拆导航。
        /// 目的：品牌只说明"哪家的设备"，真正决定怎么连的是协议；
        ///      按品牌分组会让同一类设备分散在多个节点下，现场找一台机器要先想它是什么牌子。
        ///      按类别分组则与操作员的实际认知一致：这是台 PLC，那是一台其他设备。
        /// 说明：留空或写无法识别的值时归入「其他」，不会因为漏填而让设备从界面消失。
        /// </summary>
        public string Category { get; set; } = "其他";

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

        public S7Model()
        {
        }
    }
}
