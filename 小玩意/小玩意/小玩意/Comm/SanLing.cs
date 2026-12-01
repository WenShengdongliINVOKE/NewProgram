using HslCommunication;
using HslCommunication.Profinet.Melsec;

namespace 小玩意.Comm
{
    /// <summary>
    /// 三菱 PLC 通讯。
    /// 作用：基于 HslCommunication 的 MelsecMcNet 实现三菱 MC 协议的点位读写。
    /// 目的：原实现虽然类名叫 SanLing，内部用的却是松下驱动 PanasonicMcNet，
    ///      接真实三菱设备时地址解析和指令格式都对不上。这里改用三菱自家驱动，
    ///      并统一继承 HslPlcBase，与其他品牌共用同一套读写与错误处理。
    /// </summary>
    public sealed class SanLing : HslPlcBase
    {
        /// <summary>
        /// 点位数据类型。
        /// 作用：把配置表里的类型文字映射成枚举，读取时据此选择方法。
        /// 目的：与西门子类的同名枚举保持一致，配置解析层可以对两个品牌用同一套写法。
        /// </summary>
        public enum Type
        {
            Bool = 0,
            Int16 = 1,
            Int32 = 2,
            String = 3,
            Real = 4
        }

        private readonly MelsecMcNet _plc;

        /// <summary>
        /// 初始化三菱通讯对象。
        /// 作用：只创建驱动对象，不发起连接。
        /// 目的：连接是阻塞操作，由调用方在后台线程显式触发，避免构造时卡住界面。
        /// </summary>
        /// <param name="address">PLC 的 IP 地址</param>
        /// <param name="port">MC 协议端口，三菱常用 6000</param>
        public SanLing(string address, int port)
        {
            _plc = new MelsecMcNet(address, port);
        }

        protected override string DriverName => "三菱";

        /// <summary>连接 PLC</summary>
        public override bool Connect()
        {
            OperateResult result = _plc.ConnectServer();
            IsConnected = result.IsSuccess;
            return IsConnected;
        }

        protected override OperateResult<bool> ReadBoolCore(string address) => _plc.ReadBool(address);

        protected override OperateResult<short> ReadInt16Core(string address) => _plc.ReadInt16(address);

        protected override OperateResult<int> ReadInt32Core(string address) => _plc.ReadInt32(address);

        protected override OperateResult<float> ReadFloatCore(string address) => _plc.ReadFloat(address);

        protected override OperateResult<string> ReadStringCore(string address, ushort length)
            => _plc.ReadString(address, length);

        protected override OperateResult WriteInt16Core(string address, short value) => _plc.Write(address, value);

        protected override OperateResult WriteInt32Core(string address, int value) => _plc.Write(address, value);

        protected override OperateResult WriteStringCore(string address, string value) => _plc.Write(address, value);

        protected override void DisposeCore() => _plc.Dispose();
    }
}
