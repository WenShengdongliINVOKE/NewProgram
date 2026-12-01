using HslCommunication;
using HslCommunication.Profinet.Siemens;
using S7.Net;

namespace 小玩意.Comm
{
    /// <summary>
    /// 西门子 PLC 通讯。
    /// 作用：基于 HslCommunication 的 SiemensS7Net 实现 S7 协议的点位读写。
    /// 目的：原实现用的是 S7netplus，与三菱、松下等品牌的通讯类在写法上完全不同
    ///      （一个同步连接、一个靠返回码，异常处理各写一套）。统一到 HslPlcBase 之后，
    ///      所有品牌共用同一套读写、日志与容错逻辑，排查问题时不必再分辨是哪个驱动。
    /// 注意：连接参数仍沿用 CpuType / 机架 / 槽号，内部翻译成 Hsl 的 SiemensPLCS 枚举，
    ///      调用方（品牌层与视图模型）不需要改动。
    /// </summary>
    public sealed class Siemens : HslPlcBase
    {
        private readonly SiemensS7Net _plc;

        /// <summary>
        /// 连接状态。
        /// 作用：对外暴露一个可读字段。
        /// 目的：视图模型与品牌层一直在读这个字段判断设备是否在线；
        ///      基类已用 IsConnected 表达同一件事，这里保留是为了不改动既有调用方。
        /// </summary>
        public bool iSconn;

        /// <summary>CPU 型号，保留供调用方读取</summary>
        public CpuType _cpuType;

        /// <summary>机架号</summary>
        public short _rack;

        /// <summary>槽号</summary>
        public short _slot;

        /// <summary>
        /// 初始化并连接西门子 PLC。
        /// 作用：创建 S7 驱动并立即尝试建立连接。
        /// 目的：保留了原实现的「构造即连接」行为——品牌层的 GetPlcModels 依赖这一语义，
        ///      返回的对象即为可用对象。连接失败不抛异常，只把状态置为未连接，
        ///      由调用方读取状态决定后续动作。
        /// </summary>
        /// <param name="cpuType">CPU 型号</param>
        /// <param name="address">PLC 的 IP 地址</param>
        /// <param name="rack">机架号</param>
        /// <param name="slot">槽号</param>
        public Siemens(CpuType cpuType, string address, short rack, short slot)
        {
            _cpuType = cpuType;
            _rack = rack;
            _slot = slot;

            // 地址存到基类属性上：上层用 LINQ 按地址找设备时读的是 Address，
            // 各品牌的字段名不一样，只有提到基类才能统一筛选
            Address = address;

            _plc = new SiemensS7Net(ToPlcsSeries(cpuType), address)
            {
                Rack = (byte)rack,
                Slot = (byte)slot
            };

            Connect();
        }

        protected override string DriverName => "西门子";

        /// <summary>
        /// 连接 PLC。
        /// 作用：建立 S7 连接并同步两个状态字段。
        /// 目的：基类用 IsConnected，外部读 iSconn，两处必须一起更新，
        ///      否则会出现"界面显示已连接、实际读写全失败"的错位。
        /// </summary>
        public override bool Connect()
        {
            OperateResult result = _plc.ConnectServer();
            IsConnected = result.IsSuccess;
            iSconn = result.IsSuccess;
            return IsConnected;
        }

        /// <summary>
        /// 把 S7netplus 的 CPU 型号翻译成 HslCommunication 的型号枚举。
        /// 作用：屏蔽两套库对同一批 PLC 的不同命名。
        /// 目的：调用方传的仍是原来的 CpuType，不必因为换驱动而修改上层代码；
        ///      未识别的型号按 1200 处理，与项目原本的默认值一致。
        /// </summary>
        private static SiemensPLCS ToPlcsSeries(CpuType cpuType) => cpuType switch
        {
            CpuType.S7200 => SiemensPLCS.S200,
            CpuType.S7200Smart => SiemensPLCS.S200Smart,
            CpuType.S7300 => SiemensPLCS.S300,
            CpuType.S7400 => SiemensPLCS.S400,
            CpuType.S71500 => SiemensPLCS.S1500,
            _ => SiemensPLCS.S1200
        };

        protected override OperateResult<bool> ReadBoolCore(string address) => _plc.ReadBool(address);

        protected override OperateResult<short> ReadInt16Core(string address) => _plc.ReadInt16(address);

        protected override OperateResult<int> ReadInt32Core(string address) => _plc.ReadInt32(address);

        protected override OperateResult<float> ReadFloatCore(string address) => _plc.ReadFloat(address);

        protected override OperateResult<string> ReadStringCore(string address, ushort length)
            => _plc.ReadString(address, length);

        protected override OperateResult WriteInt16Core(string address, short value) => _plc.Write(address, value);

        protected override OperateResult WriteInt32Core(string address, int value) => _plc.Write(address, value);

        protected override OperateResult WriteStringCore(string address, string value) => _plc.Write(address, value);

        /// <summary>
        /// 释放驱动对象。
        /// 作用：关闭连接并同步 iSconn。
        /// 目的：基类的 Dispose 已把 IsConnected 置为 false，这里补上对外字段，
        ///      避免界面继续显示"已连接"。
        /// </summary>
        protected override void DisposeCore()
        {
            _plc.Dispose();
            iSconn = false;
        }
    }
}
