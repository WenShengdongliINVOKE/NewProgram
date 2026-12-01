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
        /// 列序：设备名称 / 连接方式 / 设备IP / 设备类型 / 设备型号 / 端口号 / 串口号 / 波特率
        /// </summary>
        public List<(string DeviceName, string ConnectionType, string Ip, string DeviceType,
                     string DeviceBrand, string Port, string SerialPort, string BaudRate)> Sheet1 { get; set; } = new();
        public List<Tuple<string, string, string, string, string>> Sheet2 { get; set; } = new List<Tuple<string, string, string, string, string>>();
        public List<Tuple<string, string, string, string, string>> Sheet3 { get; set; } = new List<Tuple<string, string, string, string, string>>();
        public List<Tuple<string, string, string, string, string>> Sheet4 { get; set; } = new List<Tuple<string, string, string, string, string>>();
        public List<Tuple<string, string, string, string, string>> Sheet5 { get; set; } = new List<Tuple<string, string, string, string, string>>();
        public List<Tuple<string, string, string, string, string>> Sheet6 { get; set; } = new List<Tuple<string, string, string, string, string>>();
        public List<Tuple<string, string, string, string, string>> Sheet7 { get; set; } = new List<Tuple<string, string, string, string, string>>();
    }
}
