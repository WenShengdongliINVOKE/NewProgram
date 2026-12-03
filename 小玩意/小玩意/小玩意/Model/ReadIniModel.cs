namespace 小玩意.Model
{
    /// <summary>
    /// 用于读取INI文件的模型类 此类为每一种配置项目单独创建一个属性 方便后续扩展
    /// </summary>
    public class ReadIniModel
    {

        /// <summary>
        /// 设备表（第 1 个工作表）。
        /// 作用：按列顺序保存每台设备的连接配置。
        /// 目的：从 5 列扩到 8 列，是为了容纳端口号、串口号与波特率——
        ///      不同协议需要的连接参数不一样（以太网要端口，串口要串口号和波特率），
        ///      只存 IP 无法区分这些，界面也就没法按协议显示正确的参数。
        ///      第 9 列「是否连接」用于控制页面打开时是否自动建立连接：
        ///      现场调试时往往只接了其中几台 PLC，全自动连接会让程序在没接的设备上空等超时。
        ///      第 2 列「设备类别」用于把设备按 PLC / 其他 分组显示，
        ///      这样界面按设备属性组织，不再按品牌拆导航。
        /// 列序：设备名称 / 设备类别 / 连接方式 / 设备IP / CPU 型号 / 品牌 / 端口号 / 串口号 / 波特率 / 是否连接
        /// </summary>
        public List<(string DeviceName, string Category, string ConnectionType, string Ip, string DeviceType,
                     string DeviceBrand, string Port, string SerialPort, string BaudRate,
                     string AutoConnect)> Sheet1 { get; set; } = new();
        /// <summary>
        /// 变量表（第 2 个工作表）。
        /// 作用：保存每个点位的设备归属、名称、类型、地址，以及工艺段与正常范围。
        /// 目的：前五列是读数必需的信息；后三列（工艺段、上限、下限）是采集页面用的——
        ///      采集页要按工序把点位分组，并对越界值做出提示，这些信息只能在配置里给。
        /// 兼容：旧版配置表只有前五列，后三列读到空串，对应点位只是不做工艺分组和越界判断，
        ///      不影响读取本身。
        /// 列序：设备名称 / 变量名称 / 数据类型 / DB地址 / 设备型号 / 工艺段 / 上限 / 下限
        /// </summary>
        public List<(string DeviceName, string VariableName, string DataType, string Address,
                     string DeviceBrand, string Section, string Max, string Min)> Sheet2 { get; set; } = new();
        public List<Tuple<string, string, string, string, string>> Sheet3 { get; set; } = new List<Tuple<string, string, string, string, string>>();
        public List<Tuple<string, string, string, string, string>> Sheet4 { get; set; } = new List<Tuple<string, string, string, string, string>>();
        public List<Tuple<string, string, string, string, string>> Sheet5 { get; set; } = new List<Tuple<string, string, string, string, string>>();
        public List<Tuple<string, string, string, string, string>> Sheet6 { get; set; } = new List<Tuple<string, string, string, string, string>>();
        public List<Tuple<string, string, string, string, string>> Sheet7 { get; set; } = new List<Tuple<string, string, string, string, string>>();
    }
}
