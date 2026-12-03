using NLog;
using S7.Net;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;
using 小玩意.Comm;
using 小玩意.Model;

namespace 小玩意
{
    /// <summary>
    /// 这个类是加载外部设备信息的 ABB机器人的加载比较特殊，
    /// 它是通过自己的SDK去扫描环境内的机器人的 
    /// 所以不在这里加载直接在机器人的通讯类里面加载
    /// 这个类负责加载所有外部设备和配置文件信息 每一种信息都有一个静态变量存储
    /// </summary>
    public class InitDevice
    {
        private static readonly Logger logger = LogManager.GetCurrentClassLogger();

        /// <summary>加载锁，保证并发的 EnsureLoaded 只真正执行一次</summary>
        private static readonly object _loadLock = new();

        /// <summary>配置是否已加载完成</summary>
        private static bool _loaded;

        /// <summary>
        /// 确保配置只加载一次。
        /// 作用：把「是否已加载」的判断和加载动作收在 InitDevice 内部，并加锁防并发重入。
        /// 目的：原来这件事由 ConnectDeviceViewModel 的一个静态标志负责，
        ///      但 S7CommViewModel 等地方会直接读 InitDevice.DeviceModels——
        ///      如果它们先被创建（比如直接打开 PLC 信息页），读到的就是空列表，
        ///      界面一片空白却没有任何报错，很难判断是没配置还是没加载。
        ///      收敛到此处之后，任何要用配置的代码先调一次 EnsureLoaded 即可，不再依赖打开顺序。
        /// 说明：加载失败时不置位 _loaded，下次调用会重试；
        ///      否则一次文件占用就会让本次运行永远拿不到设备。
        /// </summary>
        public static void EnsureLoaded()
        {
            lock (_loadLock)
            {
                if (_loaded) return;

                try
                {
                    _ = new InitDevice();
                    _loaded = true;
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "加载配置失败，下次访问时会重试");
                }
            }
        }
        /// <summary>
        /// 设备信息 包含通讯参数
        /// </summary>
        public static List<S7Model>? DeviceModels= new List<S7Model>();

        /// <summary>
        /// 所有ABB机器人数据点信息
        /// </summary>
        public static List<Tuple<string, string, string, string>> AbbValuePairs = new List<Tuple<string, string, string, string>>();

        /// <summary>
        /// 全部 PLC 的点位定义，按设备名称分组。
        /// 作用：一次读全配置表的变量表，用「设备名称」作键，值是这台设备的点位列表（变量名 / 类型 / 地址）。
        /// 目的：原来按品牌拆成 SiemensValuePairs 和 SanLingValuePairs 两个列表，
        ///      每加一个品牌就要再多一个静态字段和一段解析分支；而且上层拿到的是
        ///      「一串子列表」，只能靠猜哪一组属于哪台设备——原代码甚至拿变量名称去比设备 IP，
        ///      旧配置里 A 列恰好填的是 IP 才碰巧能用。改成以设备名称为键之后，
        ///      「当前选中的是哪台设备」和「这台设备有哪些点位」直接对得上。
        /// </summary>
        public static Dictionary<string, List<Tuple<string, PlcDataType, string>>> PlcValuePairs { get; }
            = new Dictionary<string, List<Tuple<string, PlcDataType, string>>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 全部采集点位的完整定义，按变量表行序保存。
        /// 作用：提供比 PlcValuePairs 更完整的信息——除了设备、名称、类型、地址，
        ///      还带着工艺段与正常范围，供采集页面分组和越界判断。
        /// 目的：PlcValuePairs 是为"读数"服务的，只保留读数必需的三项；
        ///      采集页面还要工艺段和上下限，如果为此改造 PlcValuePairs，
        ///      详情面板那边的元组结构也要跟着动，会牵连一大片。
        ///      单独存一份，两边各取所需。
        /// </summary>
        public static List<PointDefinition> PointDefinitions { get; } = new();

        /// <summary>
        /// 按设备名称取点位定义。
        /// 作用：查不到时返回空列表，不返回 null。
        /// 目的：调用方会直接把这个结果交给批量读取方法，返回 null 会让每个调用处都得写一次判空；
        ///      空列表的语义也正确——这台设备在变量表里确实没有配点位。
        /// </summary>
        /// <param name="deviceName">设备名称，对应设备表第一列</param>
        /// <returns>点位定义列表，未配置时为空列表</returns>
        public static List<Tuple<string, PlcDataType, string>> GetValuePairs(string? deviceName)
        {
            if (string.IsNullOrWhiteSpace(deviceName)) return new List<Tuple<string, PlcDataType, string>>();

            return PlcValuePairs.TryGetValue(deviceName, out var pairs)
                ? pairs
                : new List<Tuple<string, PlcDataType, string>>();
        }

        /// <summary>
        /// 按机器人名称取点位定义。
        /// 作用：从变量表第 3 张表的配置里筛出属于该机器人的点位。
        /// 目的：机器人点位按「机器人名称」归属，而名称只有扫描之后才知道，
        ///      所以不能像 PLC 那样在启动时一次分好组，只能连上之后再按名称筛。
        /// 说明：名称比较忽略大小写——扫描得到的控制器名与手填到 Excel 里的写法
        ///      经常在大小写上不一致（ABB_Robot1 / abb_robot1），严格比较会一条都匹配不上。
        /// </summary>
        /// <param name="robotName">机器人控制器名称</param>
        /// <returns>点位定义列表（机器人名称 / 数据名称 / 数据类型 / 所属程序），未配置时为空</returns>
        public static List<Tuple<string, string, string, string>> GetAbbValuePairs(string? robotName)
        {
            if (string.IsNullOrWhiteSpace(robotName))
            {
                return new List<Tuple<string, string, string, string>>();
            }

            return AbbValuePairs
                .Where(p => string.Equals(p.Item1, robotName, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        /// <summary>
        /// 初始化所有配置信息
        /// </summary>
        public InitDevice()
        {
            var Result = ReadExecl.ReadIniFile();

            if (Result is null)
            {
                // 作用：配置读不到时直接退出，不再往下解引用。
                // 目的：ReadIniFile 在文件缺失时会返回 null，原代码紧接着就访问 Result.Sheet1，
                //      会抛空引用；而那个异常被上层 catch 后只弹一句"读取失败"，
                //      看不出到底是文件不存在还是格式不对。
                logger.Error("配置文件未读取成功，设备清单为空");
                return;
            }

            // 作用：逐台读取设备表中的设备。
            // 目的：原来这里是 if(第一台是 Siemens){...} else if(第一台是 SanLing){...} 两段完全相同的副本，
            //      品牌判断没有产生任何差异；而且配置表为空时 FirstOrDefault 返回 null，取 .Item5 直接崩。
            //      合并成一个循环后，品牌只作为字段保存，协议由界面按型号识别。
            foreach (var item in Result.Sheet1)
            {
                // 作用：过滤掉 Excel 里因为残留格式而"看起来有内容"的空行。
                // 目的：设备名称和 IP 都空的行走下去，会生成一台没有名字也没有地址的设备，
                //      界面上多出一个点不动的空条目，而且分不清是配置错还是程序错。
                if (string.IsNullOrWhiteSpace(item.DeviceName) && string.IsNullOrWhiteSpace(item.Ip))
                {
                    continue;
                }

                // 设备名称是变量表分组的键，缺了它这台设备的点位永远挂不上，直接跳过
                if (string.IsNullOrWhiteSpace(item.DeviceName))
                {
                    logger.Warn($"设备表跳过一行：缺少设备名称（IP={item.Ip}，型号={item.DeviceBrand}）");
                    continue;
                }

                // 以下两种不阻断加载，只提示：配置写漏时设备仍可能连上（比如靠默认端口），
                // 但至少日志里要留下线索，免得现场只能看到"这台设备连不上"
                if (string.IsNullOrWhiteSpace(item.DeviceBrand))
                {
                    logger.Warn($"设备 {item.DeviceName} 没有填写型号，协议无法按品牌推断");
                }

                if (string.IsNullOrWhiteSpace(item.Ip) && string.IsNullOrWhiteSpace(item.SerialPort))
                {
                    logger.Warn($"设备 {item.DeviceName} 既没有 IP 也没有串口号，无法建立连接");
                }

                DeviceModels.Add(new S7Model()
                {
                    S7Address = item.Ip,
                    Category = NormalizeCategory(item.Category),
                    S7Rack = 0,
                    S7Slot = 0,
                    CpuType = CpuType.S71200,
                    DeviceName = item.DeviceName,
                    ConnectionType = item.ConnectionType,
                    DeviceBrand = item.DeviceBrand,
                    Port = int.TryParse(item.Port, out int port) ? port : 0,
                    SerialPortName = item.SerialPort,
                    BaudRate = int.TryParse(item.BaudRate, out int baud) ? baud : 9600,
                    AutoConnect = IsTrue(item.AutoConnect)
                });
            }

                // 作用：按第一列「设备名称」把变量表里的点位挂到对应设备下。
                // 目的：列顺序已调整为 设备名称 / 变量名称 / 数据类型 / DB地址 / 设备型号，
                //      之所以把设备名称放第一列，是因为它是分组的键——原来放在第 4 列时，
                //      上层只能拿到"一串子列表"，无法判断哪一组属于哪台设备。
                foreach (var item in Result.Sheet2)
                {
                    string deviceName = item.DeviceName;

                    // 设备名为空的行无法归属，跳过而不是塞进某个默认设备
                    if (string.IsNullOrWhiteSpace(deviceName)) continue;

                    if (!PlcValuePairs.TryGetValue(deviceName, out var pairs))
                    {
                        pairs = new List<Tuple<string, PlcDataType, string>>();
                        PlcValuePairs[deviceName] = pairs;
                    }

                    try
                    {
                        // 类型只解析一次：下面两处都要用，分别调用会在类型写错时
                        // 先抛一次、再被 catch 吞掉，日志里出现两条重复错误。
                        PlcDataType dataType = GetPlcDataType(item.DataType);

                        // 元组含义：变量名称 / 数据类型 / DB地址
                        pairs.Add(Tuple.Create(item.VariableName, dataType, item.Address));

                        // 采集页面用的完整定义：额外带上工艺段与上下限
                        PointDefinitions.Add(new PointDefinition
                        {
                            DeviceName = deviceName,
                            VariableName = item.VariableName,
                            Address = item.Address,
                            DataType = dataType,
                            Section = item.Section,
                            Max = ParseBound(item.Max),
                            Min = ParseBound(item.Min)
                        });
                    }
                    catch (ArgumentException ex)
                    {
                        // 作用：单个点位类型写错时跳过该行。
                        // 目的：GetPlcDataType 遇到不认识的字会抛异常，原来一路抛到构造函数，
                        //      结果是"配置表里有一格填错，整台设备的点位全加载不出来"，
                        //      而且错误信息只说是类型不支持，不说是哪一行。
                        logger.Error(ex, $"变量表第 {deviceName} 设备的点位「{item.VariableName}」类型无法识别，已跳过");
                    }
                }
            foreach (var item in Result.Sheet3)
            {
                AbbValuePairs.Add(new Tuple<string, string, string, string>(item.Item1,item.Item2,item.Item3,item.Item4) );
            }

            // 作用：把本次加载的规模写进日志。
            // 目的：配置问题最常见的表现是"界面上少了东西"，而看不出是哪一步丢的；
            //      有了这行汇总，对照 Excel 的行数就能判断是解析丢了还是界面没显示。
            logger.Info($"配置加载完成：设备 {DeviceModels.Count} 台，点位分组 {PlcValuePairs.Count} 组（{PlcValuePairs.Sum(p => p.Value.Count)} 个点位），机器人点位 {AbbValuePairs.Count} 条");

        }
        /// <summary>
        /// 加载界面PLC信息  这里同时去读取配置文件
        /// </summary>
        /// <returns> 第一个返回值List<S7Model>是用来实际通讯的PLC设备信息 这里配置了多少个就代表实际有多少个PLC设备 // 第二个返回值ObservableCollection<S7Model> 这个是用来绑定到界面的设备数量 配置了多少就new多少个  </returns>
        //public static Tuple<List<S7Model>, ObservableCollection<S7Model>, List<List<Tuple<string, Siemens.Type, string>>>> GetPlcDevice()
        //{
        //    ObservableCollection<S7Model> S7modes = new ObservableCollection<S7Model>();
        //    List<S7Model> S7modeslist = new List<S7Model>();
        //    List<List<Tuple<string, Siemens.Type, string>>> ValuePairs = new List<List<Tuple<string, Siemens.Type, string>>>();
        //    var Result = ReadExecl.ReadIniFile();

        //    foreach (var item in Result.Sheet1)
        //    {
        //        S7modes.Add(new S7Model()
        //        {
        //            S7Address = item.Item3,
        //            S7Rack = Convert.ToInt16(item.Item4),
        //            S7Slot = Convert.ToInt16(item.Item5),
        //            CpuType = CpuType.S71200
        //        });
        //        S7modeslist.Add(new S7Model()
        //        {
        //            S7Address = item.Item3,
        //            S7Rack = Convert.ToInt16(item.Item4),
        //            S7Slot = Convert.ToInt16(item.Item5),
        //            CpuType = CpuType.S71200
        //        });
        //    }

        //    foreach (var item in Result.Sheet2)
        //    {
        //        ValuePairs.Add(new List<Tuple<string, Siemens.Type, string>>() { new Tuple<string, Siemens.Type, string>(item.Item1, GetDataType(item.Item2), item.Item3) });
        //    }

        //    return Tuple.Create(S7modeslist, S7modes, ValuePairs);
        //}

        /// <summary>
        /// 获取点位数据类型。
        /// 作用：把配置表里的类型文字映射成通用枚举 PlcDataType。
        /// 目的：原来这里有两份完全一样的方法（GetSiemensDataType / GetSanLingDataType），
        ///      返回的却是各自品牌类里定义的嵌套枚举，内容一模一样却互不通用，
        ///      导致批量读取方法只能绑在某一个品牌上。类型提到通讯层之后，一份映射服务所有品牌。
        /// </summary>
        /// <param name="str">配置表里的类型文字，如 Bool / Int16</param>
        /// <returns>对应的通用数据类型</returns>
        /// <exception cref="ArgumentException">遇到未定义的类型文字时抛出</exception>
        private static PlcDataType GetPlcDataType(ReadOnlySpan<char> str) => str switch
        {
            var s when s.Equals("Bool", StringComparison.OrdinalIgnoreCase) => PlcDataType.Bool,
            var s when s.Equals("Int16", StringComparison.OrdinalIgnoreCase) => PlcDataType.Int16,
            var s when s.Equals("Int32", StringComparison.OrdinalIgnoreCase) => PlcDataType.Int32,
            var s when s.Equals("String", StringComparison.OrdinalIgnoreCase) => PlcDataType.String,
            var s when s.Equals("Real", StringComparison.OrdinalIgnoreCase) => PlcDataType.Real,
            _ => throw new ArgumentException($"不支持的数据类型: {str.ToString()}")
        };

        /// <summary>
        /// 解析配置里的开关列（如「是否连接」）。
        /// 作用：把配置文本转成布尔值，只有 TRUE 算真。
        /// 目的：这一列是人手填的，大小写和前后空格都可能不一致（"true"、"True "、"TRUE"），
        ///      统一去掉空格并转成大写再比较，避免因为多打一个空格导致整台设备不连接，
        ///      而界面上只会表现为"没反应"，很难反查到是配置多了一个空格。
        ///      留空或填其他值一律按 FALSE 处理——宁可不连，也不要在没接线的设备上空等超时。
        /// </summary>
        /// <param name="value">配置单元格原文</param>
        /// <returns>是否为 TRUE</returns>
        private static bool IsTrue(string? value)
            => !string.IsNullOrWhiteSpace(value) && value.Trim().ToUpperInvariant() == "TRUE";

        /// <summary>
        /// 解析上下限。
        /// 作用：把配置单元格转成可比较的数值，空值或非数字返回 null。
        /// 目的：null 表示"这个点位不做越界判断"，与 0 有本质区别——
        ///      若把空白当成 0，所有正值都会被误判成超上限，满屏飘红。
        /// </summary>
        private static float? ParseBound(string? value)
            => float.TryParse(value, out float result) ? result : null;

        /// <summary>
        /// 归一化设备类别。
        /// 作用：把配置里的类别文本收敛成「PLC」与「其他」两种取值。
        /// 目的：这一列是人手填的，写法不可控（plc / PLC / Plc 都见过），
        ///      直接按原值分组会在导航里分出好几个看起来一模一样的组。
        ///      无法识别或留空时归入「其他」——宁可归错组，也不能让设备从界面上消失，
        ///      否则现场只会看到"少了一台设备"，却看不出是类别没填。
        /// </summary>
        /// <param name="value">配置单元格原文</param>
        /// <returns>PLC 或 其他</returns>
        private static string NormalizeCategory(string? value)
        {
            string normalized = value?.Trim().ToUpperInvariant() ?? string.Empty;

            return normalized.Contains("PLC") ? "PLC" : "其他";
        }



        /// <summary>
        /// 这个是一个通用的对象属性序列化方法
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string Serialize(object obj)
        {
            var res = obj.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p =>
            {
                var attr = p.GetCustomAttribute<BrowsableAttribute>();
                if (attr is not null) return attr.Browsable;
                return true;
            }).Select(pp => new { Key = pp.Name, Value = pp.GetValue(obj) }).Select(o => $"{o.Key}:{o.Value}");
            return string.Join(Environment.NewLine, res);
        }
        public static ObservableCollection<TcpModel> GetTcpDevice()
        {

            ObservableCollection<TcpModel> tcpModels;
            //TODO:后续补充读取数据库或者配置文件代码
            if (true)
            {
                tcpModels = new ObservableCollection<TcpModel>()
               {
                new TcpModel() { TcpAddress = "192.168.0.11", TcpPort = 1 },
                 new TcpModel() { TcpAddress = "192.168.0.12", TcpPort = 1 },
                  new TcpModel() { TcpAddress = "192.168.0.13", TcpPort = 1 },
                   new TcpModel() { TcpAddress = "192.168.0.14", TcpPort = 1 },
                    new TcpModel() { TcpAddress = "192.168.0.15", TcpPort = 1 },
                      new TcpModel() { TcpAddress = "192.168.0.16", TcpPort = 1 }
               };
            }
            return tcpModels;
        }


    }
}
