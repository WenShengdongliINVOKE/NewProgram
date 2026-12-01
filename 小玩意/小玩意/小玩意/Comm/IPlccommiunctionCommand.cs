using 小玩意.Model;

namespace 小玩意.Comm
{
    /// <summary>
    /// PLC 通讯的统一契约。
    /// 作用：约束所有通讯协议（西门子 S7、三菱 MC、松下、汇川、欧姆龙、Modbus、裸 TCP）
    ///      必须提供同一套读写方法，让上层可以只声明一次 List&lt;IPlccommiunctionCommand&gt;，
    ///      之后用 LINQ 按地址或连接状态筛出目标对象，再调同一套方法——
    ///      不必为每个品牌各写一条分支。
    /// 目的：现场往往是多品牌、多台 PLC 混用。没有这层契约时，
    ///      要么上层持有 List&lt;Siemens&gt; 这种具体类型（换一个品牌就得改一遍调度代码），
    ///      要么在调用处写一堆 switch 判断运行时类型（每新增一个品牌都要回来改）。
    /// 说明：除原有的四个读写方法外，另外补了 Address / IsConnected / Connect 三个成员。
    ///      原因是要支持「用 LINQ 筛选需要的 PLC 对象」这个用法，就必须能按地址定位对象、
    ///      按状态过滤在线设备、并统一触发连接；这三件事原来散落在各品牌类的公开字段上
    ///      （Siemens._address、Siemens.iSconn），换成接口后无处可取，所以纳入契约。
    /// </summary>
    public interface IPlccommiunctionCommand
    {
        /// <summary>
        /// 设备地址（PLC 的 IP 或串口号）。
        /// 作用：作为 LINQ 筛选的键，从对象集合里定位到具体某一台设备。
        /// 目的：读取点位时要按当前选中的设备找到对应实例，
        ///      没有这个属性就只能逐个转回具体类型去比字段。
        /// </summary>
        string Address { get; }

        /// <summary>
        /// 当前是否已连接。
        /// 作用：供界面显示在线状态，也用于统计连接成功的台数。
        /// 目的：原来读的是 Siemens 的 iSconn 字段，换品牌就读不到；
        ///      放到契约上之后，任何品牌的在线判断写法都一致。
        /// </summary>
        bool IsConnected { get; }

        /// <summary>
        /// 建立连接。
        /// 作用：统一触发连接动作，不用关心底下是哪个驱动。
        /// 目的：各品牌的连接实现差异很大（有的构造即连、有的需要显式调用），
        ///      契约上提供一个入口，调度方就不必判断"这个对象是不是已经连过了"。
        /// </summary>
        /// <returns>连接是否成功</returns>
        bool Connect();

        /// <summary>写入 32 位整数，值为文本形式</summary>
        bool WritePlcInt32(string DBaddress, string value);

        /// <summary>写入 16 位整数，值为文本形式</summary>
        bool WritePlcInt16(string DBaddress, string value);

        /// <summary>写入字符串或自定义文本指令</summary>
        bool WritePlcByte(string DBaddress, string value);

        /// <summary>
        /// 读取单个点位。
        /// 作用：用类型示例值推断目标类型，转发到对应的强类型读取。
        /// 目的：各驱动把 ReadBool / ReadInt16 拆成不同方法，
        ///      泛型入口让调用方按配置里的类型动态取值，不必写 switch。
        /// </summary>
        /// <typeparam name="T">由示例值推断的类型</typeparam>
        /// <param name="type">类型示例值，只用于推断</param>
        /// <param name="address">点位地址</param>
        T ReadPlc<T>(T type, string address);

        /// <summary>
        /// 批量读取点位，组装成「名称 / 地址 / 当前值」的列表。
        /// 作用：一次性刷新点位表，供界面整表展示。
        /// 目的：各品牌的地址写法虽然不同（DB1.0.0 / D100 / CIO100），
        ///      但这一步只是把地址字符串原样交给驱动、再按类型分派读取，
        ///      没有任何品牌特有逻辑，所以由基类统一实现一次，全品牌共用。
        /// </summary>
        /// <param name="dataAddresss">点位定义：名称、类型、地址</param>
        /// <returns>点位值列表</returns>
        Task<List<S7ValueModel>> GetAllPlcDataAddress(List<Tuple<string, PlcDataType, string>> dataAddresss);
    }
}
