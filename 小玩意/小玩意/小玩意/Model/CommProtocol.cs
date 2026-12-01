namespace 小玩意.Model
{
    /// <summary>
    /// 通讯协议类型。
    /// 作用：把界面上可选的协议收敛成一个枚举。
    /// 目的：用字符串到处比较容易拼错且大小写敏感，枚举能在编译期挡住笔误；
    ///      新增协议时只要在这里加一项，界面与识别逻辑会一起覆盖到。
    /// </summary>
    public enum CommProtocol
    {
        /// <summary>裸 TCP 文本通讯</summary>
        Tcp = 0,

        /// <summary>Modbus TCP（以太网）</summary>
        ModbusTcp = 1,

        /// <summary>Modbus RTU（串口）</summary>
        ModbusRtu = 2,

        /// <summary>西门子 S7</summary>
        SiemensS7 = 3,

        /// <summary>三菱 MC</summary>
        MitsubishiMc = 4,

        /// <summary>ABB 机器人 SDK</summary>
        AbbSdk = 5
    }

    /// <summary>
    /// 界面上的一个协议选项。
    /// 作用：把枚举、显示名和一句说明打包，供下拉框直接绑定。
    /// 目的：界面上只显示名字的话，操作员看不出「Modbus TCP 和 Modbus RTU 差在哪」，
    ///      带一句说明能减少选错协议的概率。
    /// </summary>
    public sealed class ProtocolOption
    {
        public CommProtocol Protocol { get; init; }

        /// <summary>下拉框里显示的名称</summary>
        public string DisplayName { get; init; } = string.Empty;

        /// <summary>一句话说明，显示在协议名下方</summary>
        public string Description { get; init; } = string.Empty;
    }

    /// <summary>
    /// 协议目录。
    /// 作用：提供全部可选协议，并能从设备配置推断当前实际用的是哪一种。
    /// 目的：协议的判断依据分散在「连接方式」与「设备型号」两列，
    ///      如果让界面自己判断，每个页面都要重复写一遍规则，很容易出现两处不一致。
    /// </summary>
    public static class ProtocolCatalog
    {
        /// <summary>
        /// 全部可选协议，顺序即界面下拉框的顺序。
        /// 作用：供界面一次性取出协议清单。
        /// 目的：集中在一处定义，新增协议不必再去翻各个页面。
        /// </summary>
        public static IReadOnlyList<ProtocolOption> All { get; } = new List<ProtocolOption>
        {
            new() { Protocol = CommProtocol.SiemensS7, DisplayName = "西门子 S7", Description = "西门子 PLC 专用，默认端口 102" },
            new() { Protocol = CommProtocol.MitsubishiMc, DisplayName = "三菱 MC", Description = "三菱 PLC 专用，默认端口 6000" },
            new() { Protocol = CommProtocol.ModbusTcp, DisplayName = "Modbus TCP", Description = "以太网 Modbus，默认端口 502" },
            new() { Protocol = CommProtocol.ModbusRtu, DisplayName = "Modbus RTU", Description = "串口 Modbus，需要串口号与波特率" },
            new() { Protocol = CommProtocol.Tcp, DisplayName = "TCP", Description = "裸 TCP 文本收发，无协议格式" },
            new() { Protocol = CommProtocol.AbbSdk, DisplayName = "ABB 机器人 SDK", Description = "机器人专用，走 RobotStudio SDK" }
        };

        /// <summary>
        /// 按协议取显示名。
        /// 作用：把枚举翻译成中文名。
        /// 目的：日志与界面文案统一从这张表出，避免各处各写一套叫法。
        /// </summary>
        public static string GetDisplayName(CommProtocol protocol)
            => All.FirstOrDefault(o => o.Protocol == protocol)?.DisplayName ?? protocol.ToString();

        /// <summary>
        /// 从设备配置推断协议。
        /// 作用：按「型号 → 串口 → Modbus → 裸 TCP」的优先级判断。
        /// 目的：品牌型号是最确定的信号，优先用它；其余只能靠连接方式与串口字段推断。
        ///      顺序不能乱——一台走串口的西门子设备，如果先判串口就会被误判成 Modbus RTU。
        /// </summary>
        /// <param name="device">设备配置，可为 null</param>
        /// <returns>推断出的协议；无配置时默认 TCP</returns>
        public static CommProtocol Detect(S7Model? device)
        {
            if (device is null) return CommProtocol.Tcp;

            string brand = device.DeviceBrand ?? string.Empty;
            string connection = device.ConnectionType ?? string.Empty;

            // 品牌优先：型号直接说明了厂商专属协议
            if (brand.Contains("Siemens", StringComparison.OrdinalIgnoreCase)) return CommProtocol.SiemensS7;
            if (brand.Contains("SanLing", StringComparison.OrdinalIgnoreCase)
                || brand.Contains("Mitsubishi", StringComparison.OrdinalIgnoreCase)) return CommProtocol.MitsubishiMc;
            if (brand.Contains("ABB", StringComparison.OrdinalIgnoreCase)) return CommProtocol.AbbSdk;

            // 有串口号，或连接方式写明是串口，按 Modbus RTU 处理
            if (!string.IsNullOrWhiteSpace(device.SerialPortName)
                || connection.Contains("串口", StringComparison.Ordinal)) return CommProtocol.ModbusRtu;

            // 连接方式写明 Modbus，按以太网 Modbus 处理
            if (connection.Contains("Modbus", StringComparison.OrdinalIgnoreCase)) return CommProtocol.ModbusTcp;

            return CommProtocol.Tcp;
        }
    }
}
