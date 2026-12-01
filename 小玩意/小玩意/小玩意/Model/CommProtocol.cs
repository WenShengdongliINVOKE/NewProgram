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
        AbbSdk = 5,

        /// <summary>松下 MEWTOCOL / MC</summary>
        PanasonicMc = 6,

        /// <summary>汇川 AM 系列</summary>
        InovanceAm = 7,

        /// <summary>欧姆龙 FINS</summary>
        OmronFins = 8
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
            new() { Protocol = CommProtocol.PanasonicMc, DisplayName = "松下 MEWTOCOL", Description = "松下 PLC 专用，默认端口 5007" },
            new() { Protocol = CommProtocol.InovanceAm, DisplayName = "汇川 AM", Description = "汇川 PLC 专用，默认端口 502" },
            new() { Protocol = CommProtocol.OmronFins, DisplayName = "欧姆龙 FINS", Description = "欧姆龙 PLC 专用，默认端口 9600" },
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
        /// 公有协议。
        /// 作用：不属于任何一家厂商、谁都能用的通讯方式。
        /// 目的：这些协议在筛协议时必须保留——现场经常用 Modbus 去读别家的表计、
        ///      或者用裸 TCP 对接第三方网关，把品牌筛成只剩专属协议反而用不了。
        /// </summary>
        private static readonly CommProtocol[] PublicProtocols =
        {
            CommProtocol.ModbusTcp,
            CommProtocol.ModbusRtu,
            CommProtocol.Tcp
        };

        /// <summary>
        /// 各品牌的专属协议。键是品牌类名去掉 Plc 后缀，与配置表里的型号写法一致。
        /// 作用：标明某品牌独有、别的品牌用不上的协议。
        /// 目的：西门子的 S7、三菱的 MC 都不可能用在对方设备上，
        ///      列在下拉里只会让人选错；表里没有的品牌说明暂无专属协议，只保留公有协议。
        /// 注意：松下、汇川、欧姆龙、禾川目前没有独立的协议枚举
        ///      （现有实现里松下是借用 MC、其余走 Modbus），所以这里不登记。
        /// </summary>
        private static readonly Dictionary<string, CommProtocol[]> BrandProtocols = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Siemens"] = new[] { CommProtocol.SiemensS7 },
            ["SanLing"] = new[] { CommProtocol.MitsubishiMc },
            ["Panasonic"] = new[] { CommProtocol.PanasonicMc },
            ["Inovance"] = new[] { CommProtocol.InovanceAm },
            ["Omron"] = new[] { CommProtocol.OmronFins },
            ["ABB"] = new[] { CommProtocol.AbbSdk }
        };

        /// <summary>
        /// 取某品牌可用的协议清单（专属协议 + 公有协议）。
        /// 作用：按品牌裁剪下拉框内容。
        /// 目的：让操作员在下拉里只看到「这台设备真正可能用到」的协议。
        ///      返回顺序沿用 All 的定义顺序，因此专属协议排在前、公有协议排在后。
        /// </summary>
        /// <param name="brandKey">品牌标识，如 Siemens；为空或未登记时只返回公有协议</param>
        public static IReadOnlyList<ProtocolOption> ForBrand(string? brandKey)
        {
            CommProtocol[] owned = brandKey is not null && BrandProtocols.TryGetValue(brandKey, out CommProtocol[]? protocols)
                ? protocols
                : Array.Empty<CommProtocol>();

            return All.Where(o => owned.Contains(o.Protocol) || PublicProtocols.Contains(o.Protocol)).ToList();
        }

        /// <summary>
        /// 把配置表「连接方式」一列的文本解析成协议。
        /// 作用：识别 S7 / MC / MEWTOCOL / AM / FINS / ModbusTCP / ModbusRTU / TCP / ABB 这些直接写协议名的写法。
        /// 目的：原先这一列写的是介质（以太网 / 串口），协议只能靠设备型号反推——
        ///      等于假设「型号等于协议」。可同一个厂商的设备也可能走别的协议
        ///      （例如西门子用 Modbus TCP 对接第三方），这时按型号推断必然出错。
        ///      改成让这一列直接声明协议，配置表达的就是"实际用哪一种"，不再依赖那个假设。
        /// 兼容：不区分大小写，忽略空格、连字符与下划线，
        ///      所以 S7 / s7 / ModbusTCP / modbus-tcp / Modbus TCP / ModBusRTU 都能识别。
        ///      仍然写着「以太网」「串口」或留空的老配置会返回 null，由调用方回退到按型号推断。
        /// </summary>
        /// <param name="text">连接方式列原文</param>
        /// <returns>识别出的协议；这一列不是协议名时返回 null</returns>
        public static CommProtocol? ParseConnectionType(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;

            // 统一转大写并去掉分隔符：配置是人手填的，大小写和空格都不可控
            string key = text.Trim().ToUpperInvariant()
                .Replace(" ", string.Empty)
                .Replace("-", string.Empty)
                .Replace("_", string.Empty);

            return key switch
            {
                // 西门子
                "S7" or "SIEMENSS7" or "SIEMENS" => CommProtocol.SiemensS7,

                // 三菱
                "MC" or "MELSEC" or "MITSUBISHI" => CommProtocol.MitsubishiMc,

                // 松下
                "MEWTOCOL" or "PANASONIC" => CommProtocol.PanasonicMc,

                // 汇川
                "AM" or "INOVANCE" => CommProtocol.InovanceAm,

                // 欧姆龙
                "FINS" or "OMRON" => CommProtocol.OmronFins,

                // 公有协议：禾川没有专属协议，也写 ModbusTCP
                "MODBUSTCP" => CommProtocol.ModbusTcp,
                "MODBUSRTU" => CommProtocol.ModbusRtu,
                "TCP" => CommProtocol.Tcp,

                // 机器人
                "ABB" or "ABBSDK" => CommProtocol.AbbSdk,

                _ => null
            };
        }

        /// <summary>
        /// 从设备配置推断协议。
        /// 作用：优先按「连接方式」列直接声明的协议走；没写协议名时再按型号与串口字段推断。
        /// 目的：连接方式是最贴近实际的表达，而型号只说明厂商。
        ///      保留回退分支是为了兼容仍写着「以太网」「串口」的旧配置，
        ///      不至于改个表头就让老现场识别不出协议。
        /// 顺序：型号那段回退逻辑不能乱——一台走串口的西门子设备，
        ///      如果先判串口就会被误判成 Modbus RTU。
        /// </summary>
        /// <param name="device">设备配置，可为 null</param>
        /// <returns>推断出的协议；无配置时默认 TCP</returns>
        public static CommProtocol Detect(S7Model? device)
        {
            if (device is null) return CommProtocol.Tcp;

            // 优先：连接方式列直接写了协议名（S7 / ModbusTCP / ModbusRTU ...）
            CommProtocol? declared = ParseConnectionType(device.ConnectionType);
            if (declared is not null) return declared.Value;

            // 回退：连接方式写的是介质或留空，改按型号与串口字段推断
            string brand = device.DeviceBrand ?? string.Empty;
            string connection = device.ConnectionType ?? string.Empty;

            // 品牌优先：型号直接说明了厂商专属协议
            if (brand.Contains("Siemens", StringComparison.OrdinalIgnoreCase)) return CommProtocol.SiemensS7;
            if (brand.Contains("SanLing", StringComparison.OrdinalIgnoreCase)
                || brand.Contains("Mitsubishi", StringComparison.OrdinalIgnoreCase)) return CommProtocol.MitsubishiMc;
            if (brand.Contains("Panasonic", StringComparison.OrdinalIgnoreCase)) return CommProtocol.PanasonicMc;
            if (brand.Contains("Inovance", StringComparison.OrdinalIgnoreCase)) return CommProtocol.InovanceAm;
            if (brand.Contains("Omron", StringComparison.OrdinalIgnoreCase)) return CommProtocol.OmronFins;
            if (brand.Contains("ABB", StringComparison.OrdinalIgnoreCase)) return CommProtocol.AbbSdk;

            // 禾川没有厂商专属协议，通讯层用的就是标准 Modbus TCP（默认 502），
            // 不单独识别的话会落到最后的 Tcp 分支，界面显示成「通用 TCP」，与实际驱动对不上。
            if (brand.Contains("Hechuan", StringComparison.OrdinalIgnoreCase)) return CommProtocol.ModbusTcp;

            // 有串口号，或连接方式写明是串口，按 Modbus RTU 处理
            if (!string.IsNullOrWhiteSpace(device.SerialPortName)
                || connection.Contains("串口", StringComparison.Ordinal)) return CommProtocol.ModbusRtu;

            // 连接方式写明 Modbus，按以太网 Modbus 处理
            if (connection.Contains("Modbus", StringComparison.OrdinalIgnoreCase)) return CommProtocol.ModbusTcp;

            return CommProtocol.Tcp;
        }
    }
}
