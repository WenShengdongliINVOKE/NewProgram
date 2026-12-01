using HslCommunication;
using HslCommunication.Profinet.Inovance;

namespace 小玩意.Comm
{
    /// <summary>
    /// 汇川 PLC 通讯。
    /// 作用：基于 HslCommunication 的 InovanceTcpNet 实现点位读写。
    /// 目的：汇川虽然底层也讲 Modbus，但地址写法是自家软元件（M127、D100 这类），
    ///      用通用 Modbus 驱动会解析不了地址；专用驱动负责这层地址翻译。
    /// </summary>
    internal sealed class InovanceComm : HslPlcBase
    {
        private readonly InovanceTcpNet _plc;

        /// <summary>
        /// 初始化汇川通讯对象。
        /// 作用：只创建驱动对象，不发起连接。
        /// 目的：与松下保持一致，连接由调用方在后台线程触发。
        /// </summary>
        /// <param name="ip">PLC 的 IP 地址</param>
        /// <param name="port">端口号，汇川常用 502</param>
        public InovanceComm(string ip, int port)
        {
            _plc = new InovanceTcpNet(ip, port);
            Address = ip;
        }

        protected override string DriverName => "汇川";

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
