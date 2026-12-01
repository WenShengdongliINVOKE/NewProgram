using HslCommunication;
using HslCommunication.ModBus;

namespace 小玩意.Comm
{
    /// <summary>
    /// 禾川 PLC 通讯。
    /// 作用：基于 HslCommunication 的 ModbusTcpNet 实现点位读写。
    /// 目的：禾川没有专用驱动，走标准 Modbus TCP；单独成类是为了让它在品牌导航里
    ///      和其他品牌有统一的接入方式，上层不必区分"这家有专属协议、那家没有"。
    /// </summary>
    internal sealed class HechuanComm : HslPlcBase
    {
        private readonly ModbusTcpNet _plc;

        /// <summary>
        /// 初始化禾川通讯对象。
        /// 作用：创建 Modbus TCP 驱动并指定从站地址。
        /// 目的：同一网段下可能挂多台从站，站号不对会读到别的设备的数据，
        ///      所以站号必须由配置提供，不能用默认值蒙。
        /// </summary>
        /// <param name="ip">PLC 的 IP 地址</param>
        /// <param name="port">端口号，默认 502</param>
        /// <param name="station">从站地址，默认 1</param>
        public HechuanComm(string ip, int port, byte station = 1)
        {
            _plc = new ModbusTcpNet(ip, port, station);
            Address = ip;
        }

        protected override string DriverName => "禾川";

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
