using HslCommunication;
using HslCommunication.Profinet.Panasonic;

namespace 小玩意.Comm
{
    /// <summary>
    /// 松下 PLC 通讯。
    /// 作用：基于 HslCommunication 的 PanasonicMcNet 实现点位读写。
    /// 目的：松下走的是自家的 MEWTOCOL / MC 协议，和三菱的 MC 指令格式不同，
    ///      不能混用同一个驱动；单独成类后，配置里型号写 Panasonic 就会走到这里。
    /// </summary>
    internal sealed class PanasonicComm : HslPlcBase
    {
        private readonly PanasonicMcNet _plc;

        /// <summary>
        /// 初始化松下通讯对象。
        /// 作用：只创建驱动对象，不发起连接。
        /// 目的：连接是阻塞操作，交给调用方在后台线程显式触发，
        ///      避免构造对象时界面假死。
        /// </summary>
        /// <param name="ip">PLC 的 IP 地址</param>
        /// <param name="port">端口号，松下常用 5007</param>
        public PanasonicComm(string ip, int port)
        {
            _plc = new PanasonicMcNet(ip, port);
            Address = ip;
        }

        protected override string DriverName => "松下";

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
